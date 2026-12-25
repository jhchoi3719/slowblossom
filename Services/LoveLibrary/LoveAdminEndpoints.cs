using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Data;
using RotationDating.Web.Models;

namespace RotationDating.Web.Services.LoveLibrary;

// 화면에는 개인정보를 가려서 보여줘요
public static class Mask
{
    public static string Name(string? v) => string.IsNullOrEmpty(v) ? "-" : v[0] == '@' ? "@" + Part(v[1..], 2) : Part(v, 1);
    private static string Part(string v, int show) => v.Length <= show ? v + "*" : v[..show] + new string('*', Math.Min(4, v.Length - show));
    public static string Phone(string? v) => v is { Length: >= 8 } ? $"{v[..3]}-****-{v[^4..]}" : "-";
    public static string Order(string v) => v.Length <= 6 ? v : $"…{v[^6..]}";
}

// 연애 서재 운영자 화면 (/admin/love/coach)에서 쓰는 기능
public static class LoveAdminEndpoints
{
    private const string Page = "/admin/love/coach";

    // 사유를 적은 뒤 이 시간 동안만 볼 수 있어요
    public static readonly TimeSpan ViewFor = TimeSpan.FromMinutes(10);

    public static void Map(WebApplication app)
    {
        var admin = app.MapGroup("/admin/love/ops").RequireAuthorization(p => p.RequireRole(AuthRoles.Admin)).DisableAntiforgery();
        admin.MapPost("/view", ViewAsync);
        admin.MapPost("/export", ExportAsync);
        admin.MapPost("/backup", BackupAsync);
        admin.MapPost("/product/{key}", ProductAsync);
        admin.MapPost("/pass", PassAsync);
        admin.MapPost("/pass/{id:int}/suspend", SuspendAsync);
        admin.MapPost("/report/{id:int}/retry", RetryAsync);
        admin.MapPost("/book", BookAsync);
    }

    // 전체 백업 내려받기. 개인정보가 모두 들어 있어서 사유를 남겨요
    private static async Task<IResult> BackupAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory, LoveHousekeeping keeper)
    {
        var reason = (await context.Request.ReadFormAsync())["reason"].ToString().Trim();
        if (reason.Length < 2)
            return Results.Redirect(Page + "?note=reason#links");
        await using var db = await dbFactory.CreateDbContextAsync();
        await LogAsync(db, context, "view", "backup", reason);
        var path = await keeper.BackupAsync();
        return Results.File(path, "application/octet-stream", Path.GetFileName(path));
    }

    public static async Task LogAsync(AppDbContext db, HttpContext? context, string kind, string target, string note)
    {
        db.LoveLogs.Add(new LoveLog
        {
            Kind = kind, Target = target, Note = note.Length > 200 ? note[..200] : note, Actor = context?.User.Identity?.Name
        });
        await db.SaveChangesAsync();
    }

    private static string? Reason(IFormCollection form) => form["reason"].ToString().Trim() is { Length: >= 2 } r ? r : null;

    private static async Task<IResult> ViewAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory)
    {
        var form = await context.Request.ReadFormAsync();
        var target = form["target"].ToString();
        if (Reason(form) is not { } reason || target.Length is 0 or > 30)
            return Results.Redirect(Page + "?note=reason");
        await using var db = await dbFactory.CreateDbContextAsync();
        await LogAsync(db, context, "view", target, reason);
        var id = await db.LoveLogs.Where(l => l.Kind == "view" && l.Target == target).MaxAsync(l => l.Id);
        return Results.Redirect("/admin/love/view/" + id);
    }

    private static async Task<IResult> ExportAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory)
    {
        if (Reason(await context.Request.ReadFormAsync()) is not { } reason)
            return Results.Redirect("/admin/love?error=reason");
        await using (var db = await dbFactory.CreateDbContextAsync())
            await LogAsync(db, context, "view", "export:0", "설문 엑셀 · " + reason);
        return await LoveLibraryEndpoints.ExportAsync(dbFactory);
    }

    private static async Task<IResult> ProductAsync(string key, HttpContext context, IDbContextFactory<AppDbContext> dbFactory, StoreSyncService sync)
    {
        var form = await context.Request.ReadFormAsync();
        var name = form["name"].ToString().Trim();
        var copy = form["copy"].ToString().Trim();
        var url = form["url"].ToString().Trim();
        if (LoveProducts.Find(key) is not { } p || !int.TryParse(form["price"].ToString().Replace(",", ""), out var price)
            || price is < 100 or > 1_000_000 || name.Length is 0 or > 60 || copy.Length is 0 or > 200
            || url.Length > 0 && !(Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.EndsWith("naver.com")))
            return Results.Redirect(Page + "?note=product-input#products");
        await using var db = await dbFactory.CreateDbContextAsync();
        var before = $"{p.OrderName} {p.PriceText}";
        await LoveProducts.SaveAsync(db, p, price, name, copy, url.Length == 0 ? null : url);
        sync.RecheckPrices();
        await LogAsync(db, context, "product", key, $"{before} → {p.OrderName} {p.PriceText}");
        return Results.Redirect(Page + "?note=product#products");
    }

    private static async Task<IResult> PassAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory)
    {
        var form = await context.Request.ReadFormAsync();
        var label = form["label"].ToString().Trim();
        var product = form["product"] == LoveProducts.CoachTen.Key ? LoveProducts.CoachTen : LoveProducts.CoachFirst;
        await using var db = await dbFactory.CreateDbContextAsync();
        var pass = new CoachPass
        {
            Token = LovePayEndpoints.NewToken(), Label = label.Length == 0 ? null : label.Length > 50 ? label[..50] : label,
            MaxQuestions = product.Questions, ExpiresAt = DateTime.UtcNow.AddDays(product.Days)
        };
        db.CoachPasses.Add(pass);
        await db.SaveChangesAsync();
        await LogAsync(db, context, "stop", $"pass:{pass.Id}", "이용권 직접 발급");
        return Results.Redirect(Page + $"?note=pass&made={pass.Id}#passes");
    }

    private static async Task<IResult> SuspendAsync(int id, HttpContext context, IDbContextFactory<AppDbContext> dbFactory)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.CoachPasses.FindAsync(id) is { } pass)
        {
            pass.SuspendedAt = pass.SuspendedAt is null ? DateTime.UtcNow : null;
            await db.SaveChangesAsync();
            await LogAsync(db, context, "stop", $"pass:{id}", pass.SuspendedAt is null ? "이용권 다시 켬" : "이용권 멈춤");
        }
        return Results.Redirect(Page + "#passes");
    }

    private static IResult RetryAsync(int id, IDbContextFactory<AppDbContext> dbFactory, LoveReportService reports)
    {
        // 20~40초 걸려서 뒤에서 만들어요. 목록에서 '만드는 중'으로 보여요
        _ = Task.Run(() => LovePayEndpoints.RunReportAsync(id, dbFactory, reports));
        return Results.Redirect(Page + "?note=retry#reports");
    }

    // 지금 파는 유료 전자책의 PDF만 바꿔요. 앞 파일은 보관 폴더로 옮겨요
    private static async Task<IResult> BookAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory, EBookStore store)
    {
        var form = await context.Request.ReadFormAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        if (form.Files.GetFile("file") is not { Length: > 0 } file || await store.SaveAsync(file) is not { } saved)
            return Results.Redirect(Page + "?note=book-input#products");
        var now = await LovePayEndpoints.PaidBookAsync(db, store);
        var book = now is null ? null : await db.EBooks.FindAsync(now.Id);
        if (book is null)
            db.EBooks.Add(book = new EBook { Title = "MBTI 연애 가이드 전체본", IsPaid = true, IsVisible = true, Audience = LoveSurveyOptions.Common });
        var old = book.FileName;
        book.FileName = saved;
        await db.SaveChangesAsync();
        if (!string.IsNullOrEmpty(old))
            store.Delete(old);
        await LogAsync(db, context, "product", "ebook", "전자책 PDF 교체: " + file.FileName);
        return Results.Redirect(Page + "?note=book#products");
    }
}
