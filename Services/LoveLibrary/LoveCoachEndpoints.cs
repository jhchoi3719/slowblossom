using System.Security.Cryptography;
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
        app.MapPost("/admin/love/coach/create", CreateAsync)
            .RequireAuthorization(p => p.RequireRole(AuthRoles.Admin)).DisableAntiforgery();
    }

    public static string PageUrl(string token) => $"/love/coach/{token}";

    // 안전 안내문을 뺀 질문 수
    public static Task<int> UsedAsync(AppDbContext db, int passId) =>
        db.CoachQuestions.CountAsync(q => q.CoachPassId == passId && !q.IsSafety);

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
        if (await UsedAsync(db, pass.Id) >= pass.MaxQuestions)
            return Results.Redirect($"{page}?error=done#ask");

        if (LoveCoachService.IsSafetyRisk(q.Question))
        {
            q.Answer = LoveCoachService.SafetyAnswer;
            q.Model = "safety";
            q.IsSafety = true;
        }
        else
        {
            var history = await db.CoachQuestions.AsNoTracking()
                .Where(x => x.CoachPassId == pass.Id).OrderBy(x => x.Id).ToListAsync();
            var result = await coach.AskAsync(q, history, context.RequestAborted);
            if (result is null)
                return Results.Redirect($"{page}?error=busy#ask");
            (q.Answer, q.Model) = result.Value;
        }

        db.CoachQuestions.Add(q);
        await db.SaveChangesAsync();
        return Results.Redirect($"{page}#a{q.Id}");
    }

    private static async Task<IResult> CreateAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory)
    {
        var form = await context.Request.ReadFormAsync();
        var label = form["label"].ToString().Trim();
        await using var db = await dbFactory.CreateDbContextAsync();
        db.CoachPasses.Add(new CoachPass
        {
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            Label = label.Length == 0 ? null : label.Length > 50 ? label[..50] : label
        });
        await db.SaveChangesAsync();
        return Results.Redirect("/admin/love/coach?created=1");
    }
}
