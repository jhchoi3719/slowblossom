using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Data;
using RotationDating.Web.Models;
using RotationDating.Web.Services.ApplicationForm;

namespace RotationDating.Web.Services.LoveLibrary;

public static class LoveCoachEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/love/coach/{token}/ask", AskAsync)
            .RequireRateLimiting(ApplicationFormEndpoints.SubmitRateLimitPolicy)
            .DisableAntiforgery();
    }

    // 결제한 질문권 링크를 이 브라우저에 기억해 두는 쿠키 (토큰 여러 개, 쉼표 구분)
    public const string PassCookie = "sb_coach";

    public static string PageUrl(string token) => $"/love/coach/{token}";

    // 안전 안내문을 뺀 질문 수
    public static Task<int> UsedAsync(AppDbContext db, int passId) =>
        db.CoachQuestions.CountAsync(q => q.CoachPassId == passId && !q.IsSafety);

    // 이 질문권과, 이어서 산 경우 앞 질문권들의 질문 (최근 12개, 오래된 순)
    public static async Task<List<CoachQuestion>> HistoryAsync(AppDbContext db, CoachPass pass)
    {
        var ids = new List<int> { pass.Id };
        var parent = pass.ParentPassId;
        while (parent is int id && !ids.Contains(id) && ids.Count < 6)
        {
            ids.Add(id);
            parent = await db.CoachPasses.Where(p => p.Id == id).Select(p => p.ParentPassId).FirstOrDefaultAsync();
        }
        var questions = await db.CoachQuestions.AsNoTracking().Where(q => ids.Contains(q.CoachPassId))
            .OrderByDescending(q => q.Id).Take(12).ToListAsync();
        questions.Reverse();
        return questions;
    }

    // 답을 쓰고 있는 질문권. 한꺼번에 여러 번 보내 횟수를 넘기지 못하게 한 번에 하나만
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> Asking = new();

    private static async Task<IResult> AskAsync(string token, HttpContext context,
        IDbContextFactory<AppDbContext> dbFactory, LoveCoachService coach)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var pass = await db.CoachPasses.AsNoTracking().FirstOrDefaultAsync(p => p.Token == token);
        if (pass is null)
            return Results.NotFound();
        var page = PageUrl(token);

        var form = await context.Request.ReadFormAsync();
        var q = new CoachQuestion
        {
            CoachPassId = pass.Id,
            MyName = form["myName"].ToString().Trim(),
            MyMbti = form["myMbti"].ToString().Trim().ToUpperInvariant(),
            PartnerName = form["partnerName"].ToString().Trim(),
            PartnerMbti = form["partnerMbti"].ToString().Trim().ToUpperInvariant(),
            Stage = form["stage"].ToString(),
            Question = form["question"].ToString().Trim()
        };
        if (q.MyName.Length is 0 or > LoveCoachService.MaxNameLength
            || q.PartnerName.Length is 0 or > LoveCoachService.MaxNameLength
            || !LoveCoachService.MbtiTypes.Contains(q.MyMbti)
            || !LoveCoachService.MbtiTypes.Contains(q.PartnerMbti)
            || !LoveCoachService.Stages.ContainsKey(q.Stage))
            return Results.Redirect($"{page}?error=input#ask");
        if (q.Question.Length is < 5 or > LoveCoachService.MaxQuestionLength)
            return Results.Redirect($"{page}?error=question#ask");
        if (pass.IsExpired)
            return Results.Redirect($"{page}#more");
        if (!Asking.TryAdd(pass.Id, true))
            return Results.Redirect($"{page}?error=busy#ask");
        try
        {
        if (await UsedAsync(db, pass.Id) >= pass.MaxQuestions)
            return Results.Redirect($"{page}#more");

        if (LoveCoachService.IsSafetyRisk(q.Question))
        {
            q.Answer = LoveCoachService.SafetyAnswer;
            q.Model = "safety";
            q.IsSafety = true;
        }
        else
        {
            var history = await HistoryAsync(db, pass);
            // 기다리는 시간이 늘지 않게 답변과 안전 확인을 함께 해요
            var risky = coach.IsRiskyAsync(q.Question, context.RequestAborted);
            var asking = coach.AskAsync(q, history, context.RequestAborted);
            await Task.WhenAll(risky, asking);
            var result = risky.Result == true ? (LoveCoachService.SafetyAnswer, "safety") : asking.Result;
            if (result is null)
            {
                await LoveAdminEndpoints.LogAsync(db, null, "fail", $"pass:{pass.Id}", "AI 코치가 답을 만들지 못했어요");
                return Results.Redirect($"{page}?error=busy#ask");
            }
            (q.Answer, q.Model) = result.Value;
            // 낱말로 못 걸러도 AI가 위험하다고 봤으면 위기로 다뤄요
            if (LoveCoachService.IsCrisisAnswer(q.Answer))
            {
                q.Answer = LoveCoachService.SafetyAnswer;
                q.Model = "safety";
                q.IsSafety = true;
            }
        }

        db.CoachQuestions.Add(q);
        await db.SaveChangesAsync();
        return Results.Redirect($"{page}#a{q.Id}");
        }
        finally
        {
            Asking.TryRemove(pass.Id, out _);
        }
    }
}
