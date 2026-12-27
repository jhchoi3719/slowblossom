using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Data;
using RotationDating.Web.Models;
using RotationDating.Web.Services.ApplicationForm;

namespace RotationDating.Web.Services.LoveLibrary;

// 연애 서재 상품 결제 (토스페이먼츠). 상품 목록은 LoveProducts
public static class LovePayEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/love/pay/order", OrderAsync)
            .RequireRateLimiting(ApplicationFormEndpoints.SubmitRateLimitPolicy)
            .DisableAntiforgery();
        app.MapGet("/love/pay/success", PaySuccessAsync);
        app.MapGet("/love/pay/fail", PayFailAsync);
        app.MapGet("/love/ebook/{token}/file", EBookFileAsync);
        app.MapPost("/love/report/{token}/make", MakeReportAsync).DisableAntiforgery();
        app.MapPost("/admin/love/coach/refund/{id:int}", RefundAsync)
            .RequireAuthorization(p => p.RequireRole(AuthRoles.Admin)).DisableAntiforgery();
    }

    // 산 전자책·리포트 링크를 이 브라우저에 기억해 두는 쿠키
    public const string BuyCookie = "sb_buy";

    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    public static IReadOnlyList<string> ReadTokens(HttpContext context, string cookie) =>
        (context.Request.Cookies[cookie] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length == 32 && t.All(char.IsAsciiHexDigitLower)).Distinct().Take(20).ToList();

    private static void Remember(HttpContext context, string cookie, string token)
    {
        // 한 번에 여러 상품을 열 때 앞에서 기억한 것도 함께 남겨요
        var now = context.Items[cookie] as List<string> ?? [.. ReadTokens(context, cookie)];
        var tokens = now.Where(t => t != token).Prepend(token).Take(20).ToList();
        context.Items[cookie] = tokens;
        context.Response.Cookies.Append(cookie, string.Join(',', tokens), new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            MaxAge = TimeSpan.FromDays(365),
            Path = "/love"
        });
    }

    // 이 브라우저에서 코치 첫 이용(990원)을 이미 샀는지. 로그인이 없어 브라우저 기준으로만 막아요
    public static async Task<bool> UsedFirstAsync(HttpContext context, AppDbContext db)
    {
        var tokens = ReadTokens(context, LoveCoachEndpoints.PassCookie);
        if (tokens.Count == 0)
            return false;
        var ids = await db.CoachPasses.Where(p => tokens.Contains(p.Token)).Select(p => p.Id).ToListAsync();
        return await db.CoachOrders.AnyAsync(o => o.Status == "done" && o.Product == LoveProducts.CoachFirst.Key
                                                  && o.CoachPassId != null && ids.Contains(o.CoachPassId.Value));
    }

    // 지금 파는 유료 전자책 (관리자 화면에서 '유료'로 올린 책)
    public static async Task<EBook?> PaidBookAsync(AppDbContext db, EBookStore store)
    {
        var books = await db.EBooks.AsNoTracking().Where(b => b.IsPaid && b.IsVisible)
            .OrderBy(b => b.SortOrder).ThenBy(b => b.Id).ToListAsync();
        return books.FirstOrDefault(b => store.GetPath(b.FileName) is not null);
    }

    // 결제한 주문 (환불하면 열리지 않아요)
    public static async Task<CoachOrder?> OwnedAsync(AppDbContext db, string token, LoveProduct product) =>
        token.Length != 32 ? null : await db.CoachOrders
            .FirstOrDefaultAsync(o => o.AccessToken == token && o.Product == product.Key && o.Status == "done");

    private static string BuyPage(string product) => product switch
    {
        "ebook" => "/love/ebook",
        "report" => "/love/report",
        _ => "/love/coach"
    };

    // 결제를 취소하거나 실패했을 때 돌아갈 화면
    private static string RetryPage(string product) => product == "ebook" ? "/love/pay/ebook" : BuyPage(product);

    private static IResult Bad(string message, int status = 400) => Results.Json(new { error = message }, statusCode: status);

    // 결제창 열기 전에 주문을 먼저 저장해요 (금액은 서버가 정해요)
    private static async Task<IResult> OrderAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory,
        TossPaymentsClient toss, EBookStore store, LoveCoachService coach, IWebHostEnvironment env)
    {
        if (!toss.IsEnabled)
            return Bad("결제 준비 중이에요.", 503);
        // 공개 사이트에 테스트 키를 넣으면 돈을 안 내고 상품이 열리므로 운영자만 시험할 수 있어요
        if (toss.IsTestMode && !env.IsDevelopment() && !context.User.IsInRole(AuthRoles.Admin))
            return Bad("카드 결제는 아직 준비 중이에요. 곧 열게요!", 503);
        var form = await context.Request.ReadFormAsync();
        if (LoveProducts.Find(form["product"]) is not { } product)
            return Bad("상품을 찾을 수 없어요. 새로고침 후 다시 눌러 주세요.");
        if (form["agree"] != "1")
            return Bad("이용약관과 환불 규정에 동의해 주세요.");

        await using var db = await dbFactory.CreateDbContextAsync();
        var order = new CoachOrder { OrderId = "love-" + NewToken()[..24], Product = product.Key, Amount = product.Price };

        if (product == LoveProducts.CoachFirst)
        {
            if (await UsedFirstAsync(context, db))
                return Bad($"첫 이용은 한 번만 살 수 있어요. 이제 10회권({LoveProducts.CoachTen.PriceText})으로 이어서 물어보세요.", 409);
        }
        else if (product == LoveProducts.CoachTen)
        {
            var from = form["from"].ToString();
            if (from.Length == 32)
                order.FromPassId = await db.CoachPasses.Where(p => p.Token == from).Select(p => (int?)p.Id).FirstOrDefaultAsync();
        }
        else if (product == LoveProducts.EBook)
        {
            if (await PaidBookAsync(db, store) is not { } book)
                return Bad("전자책을 준비하고 있어요. 조금만 기다려 주세요.", 503);
            order.EBookId = book.Id;
        }
        else
        {
            var input = ReportInput.FromForm(form);
            if (input.Error() is { } error)
                return Bad(error);
            if (await coach.IsRiskyAsync(input.Worry, context.RequestAborted) == true)
                return Bad(LoveReportService.SafetyNotice);
            order.InputJson = JsonSerializer.Serialize(input);
        }

        db.CoachOrders.Add(order);
        await db.SaveChangesAsync();
        return Results.Json(new
        {
            orderId = order.OrderId,
            amount = order.Amount,
            orderName = product.OrderName,
            clientKey = toss.ClientKey,
            customerKey = "guest-" + NewToken()[..24]
        });
    }

    // 같은 주문이 동시에 두 번 승인되지 않게
    private static readonly SemaphoreSlim PayLock = new(1, 1);

    private static async Task<IResult> PaySuccessAsync(HttpContext context, string? paymentKey, string? orderId, int? amount,
        IDbContextFactory<AppDbContext> dbFactory, TossPaymentsClient toss)
    {
        if (string.IsNullOrEmpty(paymentKey) || string.IsNullOrEmpty(orderId) || amount is null)
            return Results.Redirect("/love/coach?error=pay");

        await PayLock.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var order = await db.CoachOrders.FirstOrDefaultAsync(o => o.OrderId == orderId);
            if (order is null || LoveProducts.Find(order.Product) is not { } product)
                return Results.Redirect("/love/coach?error=pay");
            var failed = Results.Redirect($"{RetryPage(order.Product)}?error=pay");

            // 새로고침·뒤로가기로 다시 들어온 경우
            if (order.Status == "done" && order.PaymentKey == paymentKey)
                return await OpenAsync(context, db, order, paid: false);
            if (order.Status != "ready")
                return failed;
            if (amount != order.Amount)
            {
                order.Status = "failed";
                order.Note = $"금액 불일치 {amount}";
                await db.SaveChangesAsync();
                return failed;
            }

            var result = await toss.ConfirmAsync(paymentKey, orderId, order.Amount, CancellationToken.None);
            if (!result.Ok || result.Status != "DONE" || result.TotalAmount != order.Amount)
            {
                order.Status = "failed";
                order.PaymentKey = paymentKey;
                order.Note = $"{result.ErrorCode ?? result.Status} {result.ErrorMessage}".Trim();
                await db.SaveChangesAsync();
                return failed;
            }

            if (product.Questions > 0)
            {
                var pass = new CoachPass
                {
                    Token = NewToken(),
                    Label = $"토스 결제 {product.PriceText}",
                    MaxQuestions = product.Questions,
                    ExpiresAt = DateTime.UtcNow.AddDays(product.Days),
                    ParentPassId = order.FromPassId
                };
                db.CoachPasses.Add(pass);
                await db.SaveChangesAsync();
                order.CoachPassId = pass.Id;
            }
            else
            {
                order.AccessToken = NewToken();
            }
            order.Status = "done";
            order.PaymentKey = paymentKey;
            order.Method = result.Method;
            order.ApprovedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return await OpenAsync(context, db, order, paid: true);
        }
        finally
        {
            PayLock.Release();
        }
    }

    // 산 상품 화면으로 보내고, 이 브라우저에 링크를 기억해 둬요
    private static async Task<IResult> OpenAsync(HttpContext context, AppDbContext db, CoachOrder order, bool paid)
    {
        return Results.Redirect(await RememberOrderAsync(context, db, order) + (paid ? "?paid=1" : ""));
    }

    // 산 상품을 이 브라우저에 기억하고 여는 주소를 돌려줘요
    public static async Task<string> RememberOrderAsync(HttpContext context, AppDbContext db, CoachOrder order)
    {
        if (order.CoachPassId is int passId)
        {
            var pass = await db.CoachPasses.AsNoTracking().FirstAsync(p => p.Id == passId);
            Remember(context, LoveCoachEndpoints.PassCookie, pass.Token);
            return LoveCoachEndpoints.PageUrl(pass.Token);
        }
        Remember(context, BuyCookie, order.AccessToken!);
        return $"{BuyPage(order.Product)}/{order.AccessToken}";
    }

    // 결제창에서 취소하거나 카드사가 거절한 경우
    private static async Task<IResult> PayFailAsync(string? code, string? orderId, string? product, IDbContextFactory<AppDbContext> dbFactory)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        // 손님이 취소하면 토스가 주문번호를 안 보내서, 주소에 붙여 둔 상품으로 찾아요
        var bought = string.IsNullOrEmpty(orderId) ? null
            : await db.CoachOrders.Where(o => o.OrderId == orderId).Select(o => o.Product).FirstOrDefaultAsync();
        return Results.Redirect($"{RetryPage(bought ?? LoveProducts.Find(product)?.Key ?? "")}?error={(code == "PAY_PROCESS_CANCELED" ? "cancel" : "pay")}");
    }

    private static async Task<IResult> EBookFileAsync(string token, HttpContext context,
        IDbContextFactory<AppDbContext> dbFactory, EBookStore store, EBookStamp stamp)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await OwnedAsync(db, token, LoveProducts.EBook) is not { } order)
            return Results.NotFound();
        var book = await db.EBooks.AsNoTracking().FirstOrDefaultAsync(b => b.Id == order.EBookId);
        var path = book is null ? null : store.GetPath(book.FileName);
        if (path is null)
        {
            // 책을 새로 올린 경우엔 지금 파는 책을 드려요
            book = await PaidBookAsync(db, store);
            path = book is null ? null : store.GetPath(book.FileName);
        }
        if (book is null || path is null)
            return Results.Redirect($"/love/ebook/{token}?error=file");

        // 쪽마다 누가 산 책인지 남겨요
        path = await stamp.MakeAsync(path, await BuyerMarkAsync(db, order));
        if (path is null)
            return Results.Redirect($"/love/ebook/{token}?error=file");

        if (order.OpenedAt is null)
        {
            order.OpenedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers.ContentDisposition =
            $"inline; filename=\"ebook.pdf\"; filename*=UTF-8''{Uri.EscapeDataString(book.Title + ".pdf")}";
        return Results.File(path, "application/pdf", enableRangeProcessing: true);
    }

    private static async Task<string> BuyerMarkAsync(AppDbContext db, CoachOrder order)
    {
        var row = await db.StoreOrders.AsNoTracking().FirstOrDefaultAsync(o => o.CoachOrderId == order.Id);
        var no = row?.OrderNo ?? order.OrderId;
        var phone = string.IsNullOrEmpty(row?.PhoneTail) ? "" : $" / phone {row.PhoneTail}";
        return $"SLOW BLOSSOM - licensed copy / order {no}{phone}";
    }

    private static readonly ConcurrentDictionary<int, bool> Making = new();

    // 결제한 리포트를 만들어요. 실패하면 무료로 다시 만들 수 있어요
    private static async Task<IResult> MakeReportAsync(string token, IDbContextFactory<AppDbContext> dbFactory, LoveReportService reports)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await OwnedAsync(db, token, LoveProducts.Report) is not { InputJson: not null } order)
            return Results.NotFound();
        return Results.Json(new { state = await RunReportAsync(order.Id, dbFactory, reports) });
    }

    // 손님이 기다릴 때와 운영자가 다시 만들 때 같이 써요. working / done / fail
    public static async Task<string> RunReportAsync(int orderId, IDbContextFactory<AppDbContext> dbFactory, LoveReportService reports)
    {
        if (!Making.TryAdd(orderId, true))
            return "working";
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var order = await db.CoachOrders.FirstOrDefaultAsync(o => o.Id == orderId && o.Status == "done");
            if (order?.InputJson is null)
                return "fail";
            if (order.ResultJson is not null)
                return "done";
            (order.GenState, order.GenNote, order.GenAt) = ("making", null, DateTime.UtcNow);
            order.GenTries++;
            await db.SaveChangesAsync();
            LoveReport? report = null;
            string? note = null;
            try
            {
                // 화면을 닫아도 끝까지 만들어요
                report = await reports.MakeAsync(JsonSerializer.Deserialize<ReportInput>(order.InputJson)!, CancellationToken.None);
            }
            catch (Exception ex)
            {
                note = ex.GetType().Name;
            }
            order.GenState = report is null ? "failed" : "done";
            order.GenAt = DateTime.UtcNow;
            if (report is null)
            {
                order.GenNote = note ?? "AI가 붐비거나 답이 모자랐어요";
            }
            else
            {
                order.ResultJson = JsonSerializer.Serialize(report);
                order.OpenedAt = DateTime.UtcNow;
            }
            await db.SaveChangesAsync();
            return report is null ? "fail" : "done";
        }
        finally
        {
            Making.TryRemove(orderId, out _);
        }
    }

    // 10회권은 쓴 만큼 빼고 돌려드려요. 나머지는 전액
    public static int RefundAmount(CoachOrder order, int used) =>
        order.Product == LoveProducts.CoachTen.Key
            ? order.Amount * Math.Max(0, LoveProducts.CoachTen.Questions - used) / LoveProducts.CoachTen.Questions
            : order.Amount;

    // 관리자 환불: 토스 결제 취소 후 질문권·전자책·리포트를 닫아요
    private static async Task<IResult> RefundAsync(int id, IDbContextFactory<AppDbContext> dbFactory, TossPaymentsClient toss)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var order = await db.CoachOrders.FirstOrDefaultAsync(o => o.Id == id);
        if (order is null || order.Status != "done" || order.PaymentKey is null)
            return Results.Redirect("/admin/love/coach?refund=fail");
        var pass = order.CoachPassId is int passId ? await db.CoachPasses.FirstOrDefaultAsync(p => p.Id == passId) : null;
        var used = pass is null ? 0 : await LoveCoachEndpoints.UsedAsync(db, pass.Id);
        var amount = RefundAmount(order, used);
        if (amount <= 0)
            return Results.Redirect("/admin/love/coach?refund=fail");

        var result = await toss.CancelAsync(order.PaymentKey, "고객 요청 환불", amount < order.Amount ? amount : null, CancellationToken.None);
        if (!result.Ok)
        {
            order.Note = $"환불 실패 {result.ErrorCode} {result.ErrorMessage}".Trim();
            await db.SaveChangesAsync();
            return Results.Redirect("/admin/love/coach?refund=fail");
        }
        order.Status = "canceled";
        order.Note = $"{amount:N0}원 환불";
        order.RefundedAmount = amount;
        order.CanceledAt = DateTime.UtcNow;
        if (pass is not null)
            pass.MaxQuestions = used;
        await db.SaveChangesAsync();
        return Results.Redirect("/admin/love/coach?refund=ok");
    }
}
