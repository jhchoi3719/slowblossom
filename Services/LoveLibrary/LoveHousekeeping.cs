using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Data;
using RotationDating.Web.Services.ApplicationForm;

namespace RotationDating.Web.Services.LoveLibrary;

// 뒤에서 하는 살림: 방문·버튼 횟수 저장, 보관 기간이 지난 개인정보 지우기, 하루 한 번 백업
public partial class LoveHousekeeping(IDbContextFactory<AppDbContext> dbFactory, SiteStorageOptions storage, ILogger<LoveHousekeeping> logger)
    : BackgroundService
{
    // 개인정보 처리방침(/privacy)에 적은 기간과 같아야 해요
    public const int SurveyMonths = 12;
    public const int TalkMonths = 6;
    public const int ReportMonths = 12;
    public const int ClaimDays = 30;
    private const int KeepBackups = 7;

    // 화면이 보낼 수 있는 이름만 받아요
    public static readonly (string Key, string Label)[] Events =
    [
        ("visit", "방문"), ("match_start", "궁합 시작"), ("match_done", "궁합 완료"), ("share", "친구에게 보내기"), ("card", "결과 카드 저장"),
        ("survey", "설문 완료"), ("sample", "맛보기 열기"), ("buy_ebook", "전자책 구매 버튼"), ("buy_report", "리포트 구매 버튼"), ("buy_coach3", "첫 이용 구매 버튼"), ("buy_coach10", "10회권 구매 버튼")
    ];

    // 손님이 몰려도 저장소에 매번 쓰지 않게 모았다가 30초마다 한 번에 적어요
    private static readonly ConcurrentDictionary<(string Day, string Event, string Source), int> Waiting = new();

    [GeneratedRegex("^[a-z0-9_-]{1,20}$")]
    private static partial Regex SourceName();

    public static string Source(string? value) =>
        (value ?? "").Trim().ToLowerInvariant() is var s && SourceName().IsMatch(s) ? s : "direct";

    public static void Count(string name, string? source)
    {
        if (!Events.Any(e => e.Key == name) || Waiting.Count > 5000)
            return;
        Waiting.AddOrUpdate((DateTime.UtcNow.AddHours(9).ToString("yyyy-MM-dd"), name, Source(source)), 1, (_, n) => n + 1);
    }

    public static void Map(WebApplication app) =>
        app.MapPost("/love/hit", (string? e, string? s) =>
        {
            Count(e ?? "", s);
            return Results.NoContent();
        }).RequireRateLimiting(ApplicationFormEndpoints.SubmitRateLimitPolicy).DisableAntiforgery();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cleaned = DateTime.MinValue;
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                await Safely(FlushAsync);
                if (cleaned > DateTime.UtcNow.AddHours(-24))
                    continue;
                cleaned = DateTime.UtcNow;
                await Safely(BackupAsync);
                await Safely(CleanAsync);
            }
        }
        catch (OperationCanceledException)
        {
            await Safely(FlushAsync);
        }
    }

    private async Task Safely(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "연애 서재 살림 작업을 못 했어요");
        }
    }

    public async Task FlushAsync()
    {
        if (Waiting.IsEmpty)
            return;
        await using var db = await dbFactory.CreateDbContextAsync();
        foreach (var key in Waiting.Keys.ToList())
        {
            if (!Waiting.TryRemove(key, out var n))
                continue;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO LoveStats (Day, Event, Source, Count) VALUES ({key.Day}, {key.Event}, {key.Source}, {n})
                ON CONFLICT (Day, Event, Source) DO UPDATE SET Count = Count + excluded.Count
                """);
        }
    }

    public async Task CleanAsync()
    {
        var now = DateTime.UtcNow;
        await using var db = await dbFactory.CreateDbContextAsync();
        var survey = now.AddMonths(-SurveyMonths);
        // 콘텐츠 활용에 동의한 글은 누구인지 알 수 없게만 바꾸고, 아니면 지워요
        await db.LoveSurveyResponses.Where(r => r.CreatedAt < survey && !r.ContentAgreed).ExecuteDeleteAsync();
        await db.LoveSurveyResponses.Where(r => r.CreatedAt < survey && (r.Phone != null || r.Name != null || r.Token != ""))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Phone, (string?)null).SetProperty(r => r.Name, (string?)null).SetProperty(r => r.Token, ""));
        var claim = now.AddDays(-ClaimDays);
        await db.StoreClaims.Where(c => c.CreatedAt < claim).ExecuteDeleteAsync();
        await db.IgLeads.Where(l => l.UpdatedAt < survey).ExecuteDeleteAsync();
        var talk = now.AddMonths(-TalkMonths);
        // 이어서 쓰는 10회권이 있으면 앞 대화도 함께 남겨 둬요
        await db.CoachQuestions.Where(q => db.CoachPasses.Any(p => p.Id == q.CoachPassId && p.ExpiresAt < talk)
            && !db.CoachPasses.Any(p => p.ParentPassId == q.CoachPassId && (p.ExpiresAt == null || p.ExpiresAt >= talk))).ExecuteDeleteAsync();
        var report = now.AddMonths(-ReportMonths);
        await db.CoachOrders.Where(o => o.InputJson != null && o.CreatedAt < report)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.InputJson, (string?)null).SetProperty(o => o.ResultJson, (string?)null));
    }

    private string BackupDir => Path.Combine(storage.RootPath, "backups");

    // 서비스가 켜진 채로 안전하게 복사본을 만들어요
    public async Task<string> BackupAsync()
    {
        Directory.CreateDirectory(BackupDir);
        var path = Path.Combine(BackupDir, $"rotationdating-{DateTime.UtcNow.AddHours(9):yyyyMMdd-HHmmss}.db");
        await using (var db = await dbFactory.CreateDbContextAsync())
            await db.Database.ExecuteSqlAsync($"VACUUM INTO {path}");
        foreach (var old in Directory.GetFiles(BackupDir, "rotationdating-*.db").OrderDescending().Skip(KeepBackups))
            File.Delete(old);
        return path;
    }
}
