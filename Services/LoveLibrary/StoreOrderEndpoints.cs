using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Data;
using RotationDating.Web.Models;
using RotationDating.Web.Services.ApplicationForm;
using RotationDating.Web.Services.MailNotification;

namespace RotationDating.Web.Services.LoveLibrary;

// 스마트스토어 주문: 결제하면 StoreSyncService가 등록하고 문자로 링크를 보내요. 손님은 링크만 누르면 열려요
public static class StoreOrderEndpoints
{
    public const string Method = "스마트스토어";

    public static void Map(WebApplication app)
    {
        app.MapGet("/love/o/{token}", LinkAsync);
        app.MapPost("/love/open/check", OpenAsync)
            .RequireRateLimiting(ApplicationFormEndpoints.SubmitRateLimitPolicy).DisableAntiforgery();
        app.MapPost("/love/open/order", OrderAsync)
            .RequireRateLimiting(ApplicationFormEndpoints.SubmitRateLimitPolicy).DisableAntiforgery();
        app.MapPost("/love/report/{token}/input", ReportInputAsync)
            .RequireRateLimiting(ApplicationFormEndpoints.SubmitRateLimitPolicy).DisableAntiforgery();
        app.MapPost("/admin/love/store/add", AddAsync)
            .RequireAuthorization(p => p.RequireRole(AuthRoles.Admin)).DisableAntiforgery();
        app.MapPost("/admin/love/claim/{id:int}/approve", ApproveAsync)
            .RequireAuthorization(p => p.RequireRole(AuthRoles.Admin)).DisableAntiforgery();
        app.MapPost("/admin/love/claim/{id:int}/reject", RejectAsync)
            .RequireAuthorization(p => p.RequireRole(AuthRoles.Admin)).DisableAntiforgery();
        app.MapPost("/admin/love/store/{id:int}/cancel", CancelAsync)
            .RequireAuthorization(p => p.RequireRole(AuthRoles.Admin)).DisableAntiforgery();
        app.MapPost("/admin/love/store/{id:int}/unhold", UnholdAsync)
            .RequireAuthorization(p => p.RequireRole(AuthRoles.Admin)).DisableAntiforgery();
        app.MapPost("/love/open/resend", ResendAsync)
            .RequireRateLimiting(ApplicationFormEndpoints.SubmitRateLimitPolicy).DisableAntiforgery();
        app.MapPost("/admin/love/store/sync", SyncAsync)
            .RequireAuthorization(p => p.RequireRole(AuthRoles.Admin)).DisableAntiforgery();
    }

    // 설정에 넣은 스마트스토어 상품 주소 (Render 환경 변수 Store__ebook 등). https 주소만 써요
    public static string? BuyUrl(IConfiguration configuration, LoveProduct product) =>
        Uri.TryCreate(product.StoreUrl is { Length: > 0 } saved ? saved : configuration[$"Store:{product.Key}"], UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri.ToString() : null;

    // 손님 화면의 구매 버튼 주소. 돈만 받고 상품을 못 주는 일이 없게, 줄 수 있을 때만 보여요
    public static string? SellUrl(IConfiguration configuration, LoveProduct product)
    {
        bool Has(string key) => !string.IsNullOrWhiteSpace(configuration[key]);
        // 주문을 등록할 길: 관리자가 직접 하거나 네이버에서 자동으로 읽거나
        var canOpen = AdminPassword.IsReady(configuration) || (Has("Commerce:ClientId") && Has("Commerce:ClientSecret"));
        var canMake = product == LoveProducts.EBook || Has("Gemini:ApiKey") || Has("GEMINI_API_KEY");
        return canOpen && canMake ? BuyUrl(configuration, product) : null;
    }

    private static string Digits(string? value) => new((value ?? "").Where(char.IsAsciiDigit).ToArray());

    // 2027년부터 주문번호 모양이 바뀐다고 해서 영문도 받아요
    private static string OrderNo(string? value) => new((value ?? "").Where(char.IsAsciiLetterOrDigit).ToArray());

    // 같은 주문을 동시에 두 번 열어도 이용권이 하나만 생기게
    private static readonly SemaphoreSlim OpenLock = new(1, 1);

    private static async Task<StoreOrder?> FindAsync(AppDbContext db, string token) =>
        token.Length != 32 ? null : await db.StoreOrders.FirstOrDefaultAsync(o => o.OpenToken == token && o.Status == "paid" && o.CanceledAt == null);

    // 문자로 받은 링크. 처음이면 환불 규정에 동의하는 화면으로, 이미 열었던 것이면 바로 상품으로
    private static async Task<IResult> LinkAsync(string token, HttpContext context, IDbContextFactory<AppDbContext> dbFactory, EBookStore store)
    {
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await FindAsync(db, token) is not { } row)
            return Results.Redirect("/love/open?error=none");
        if (row.CoachOrderId is null || row.HoldReason is not null || await OpenOneAsync(context, db, store, row) is not { } url)
            return Results.Redirect($"/love/open?t={token}");
        return Results.Redirect(url);
    }

    private static async Task<IResult> OpenAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory, EBookStore store)
    {
        var form = await context.Request.ReadFormAsync();
        var token = form["t"].ToString();
        await OpenLock.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            if (await FindAsync(db, token) is not { } row)
                return Results.Redirect("/love/open?error=none");
            if (row.HoldReason is not null)
                return Results.Redirect($"/love/open?t={token}");
            // 첫 이용은 이 브라우저에서도 한 번만
            if (row.Product == LoveProducts.CoachFirst.Key && row.CoachOrderId is null && await LovePayEndpoints.UsedFirstAsync(context, db))
            {
                row.HoldReason = "이 브라우저에서 첫 이용을 이미 썼어요";
                await db.SaveChangesAsync();
                return Results.Redirect($"/love/open?t={token}");
            }
            if (form["agree"] != "1")
                return Results.Redirect($"/love/open?t={token}&error=agree");
            return Results.Redirect(await OpenOneAsync(context, db, store, row) ?? $"/love/open?t={token}&error=file");
        }
        finally
        {
            OpenLock.Release();
        }
    }

    // 문자 없이 열기: 주문번호와 주문한 휴대폰 번호가 둘 다 맞으면 열어요. 어느 쪽이 틀렸는지는 알려 주지 않아요
    private static async Task<IResult> OrderAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory, StoreSyncService sync,
        TelegramNotifier telegram, ILogger<StoreSyncService> logger)
    {
        var form = await context.Request.ReadFormAsync();
        var (orderNo, phone) = (OrderNo(form["orderNo"]), Digits(form["phone"]));
        if (orderNo.Length is < 8 or > 40 || phone.Length is < 10 or > 12)
            return Results.Redirect("/love/open?error=input");
        await using var db = await dbFactory.CreateDbContextAsync();
        Task<List<StoreOrder>> Find() => db.StoreOrders.AsNoTracking()
            .Where(o => o.OrderNo == orderNo && o.Phone == phone && o.CanceledAt == null && o.OpenToken != null).OrderBy(o => o.Id).ToListAsync();
        var rows = await Find();
        // 방금 결제했으면 아직 못 읽었을 수 있어서 바로 한 번 읽어 봐요 (서버가 자고 있었어도 여기서 따라잡아요)
        if (sync.ReadsOrders && !rows.Any(o => o.Status == "paid"))
        {
            try
            {
                await sync.RunAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (TimeoutException)
            {
                logger.LogWarning("주문 읽기가 오래 걸려서 손님에게 다시 해 달라고 했어요");
            }
            rows = await Find();
        }
        var paid = rows.Where(o => o.Status == "paid").ToList();
        // 네이버에서 자동으로 못 읽을 때: 운영자에게 확인을 부탁하고 기다리는 화면으로
        if (rows.Count == 0 && !sync.ReadsOrders)
            return Results.Redirect(await ClaimAsync(db, orderNo, phone, form["product"], sync, telegram, logger));
        return Results.Redirect(paid.Count switch
        {
            0 => rows.Count > 0 ? "/love/open?error=wait" : "/love/open?error=order",
            1 => $"/love/o/{paid[0].OpenToken}",
            _ => "/love/open?pick=" + string.Join('.', paid.Select(o => o.OpenToken))
        });
    }

    private static async Task<string> ClaimAsync(AppDbContext db, string orderNo, string phone, string? productKey,
        StoreSyncService sync, TelegramNotifier telegram, ILogger logger)
    {
        await ClaimLock.WaitAsync();
        StoreClaim claim;
        int recent;
        LoveProduct product;
        try
        {
            if (await db.StoreClaims.AsNoTracking().FirstOrDefaultAsync(c => c.OrderNo == orderNo && c.Phone == phone && c.Status == "asked") is { } same)
                return "/love/open?w=" + same.Token;
            if (LoveProducts.Find(productKey) is not { } found)
                return "/love/open?error=product";
            product = found;
            var (day, hour) = (DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddHours(-1));
            // 장난으로 목록이 넘치지 않게
            if (await db.StoreClaims.CountAsync(c => c.CreatedAt > day && (c.Phone == phone || c.OrderNo == orderNo)) >= 5
                || await db.StoreClaims.CountAsync(c => c.Status == "asked") >= 200)
                return "/love/open?error=busy";
            recent = await db.StoreClaims.CountAsync(c => c.CreatedAt > hour);
            claim = new StoreClaim { OrderNo = orderNo, Phone = phone, Product = product.Key, Token = LovePayEndpoints.NewToken() };
            db.StoreClaims.Add(claim);
            await db.SaveChangesAsync();
        }
        finally
        {
            ClaimLock.Release();
        }
        // 알림에는 손님 번호를 넣지 않아요. 알림이 안 가도 요청은 남아 있어요
        if (recent < 20)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                if (await telegram.IsConfiguredAsync(timeout.Token))
                    await telegram.SendMessageAsync($"🛒 확인할 스마트스토어 주문이 있어요\n{product.OrderName} · {product.PriceText}\n스토어에서 주문을 확인하고 승인해 주세요.\n{sync.SiteUrl}/admin/love/coach#claims", timeout.Token);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                logger.LogWarning("주문 확인 알림을 보내지 못했어요: {Message}", ex.Message);
            }
        }
        return "/love/open?w=" + claim.Token;
    }

    private static readonly SemaphoreSlim ClaimLock = new(1, 1);

    // 스마트스토어에서 같은 주문을 확인한 뒤 누르는 승인. 고른 상품을 모두 등록해요
    private static async Task<IResult> ApproveAsync(int id, HttpContext context, IDbContextFactory<AppDbContext> dbFactory, StoreSyncService sync)
    {
        var form = await context.Request.ReadFormAsync();
        var products = form["product"].Select(LoveProducts.Find).OfType<LoveProduct>().Distinct().ToList();
        if (products.Count == 0)
            return Results.Redirect("/admin/love/coach?store=claim-input#claims");
        await ClaimLock.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            if (await db.StoreClaims.FirstOrDefaultAsync(c => c.Id == id && c.Status == "asked") is not { } claim)
                return Results.Redirect("/admin/love/coach?store=claim-gone#claims");
            // 같은 주문을 다른 번호로 이미 등록했다면 열어 주지 않아요
            if (await db.StoreOrders.AnyAsync(o => o.OrderNo == claim.OrderNo && o.Phone != claim.Phone && o.CanceledAt == null))
                return Results.Redirect("/admin/love/coach?store=claim-phone#claims");
            foreach (var product in products)
                await RegisterAsync(db, claim.OrderNo, claim.Phone, product, reopen: true);
            (claim.Status, claim.DecidedAt) = ("approved", DateTime.UtcNow);
            await db.SaveChangesAsync();
            await LoveAdminEndpoints.LogAsync(db, context, "claim", Mask.Order(claim.OrderNo), "승인 · " + string.Join(", ", products.Select(p => p.OrderName)));
        }
        finally
        {
            ClaimLock.Release();
        }
        await sync.RunAsync(CancellationToken.None);
        return Results.Redirect("/admin/love/coach?store=approved#claims");
    }

    private static async Task<IResult> RejectAsync(int id, HttpContext context, IDbContextFactory<AppDbContext> dbFactory)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.StoreClaims.Where(c => c.Id == id && c.Status == "asked")
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, "rejected").SetProperty(c => c.DecidedAt, DateTime.UtcNow)) == 0)
            return Results.Redirect("/admin/love/coach?store=claim-gone#claims");
        await LoveAdminEndpoints.LogAsync(db, context, "claim", $"claim:{id}", "거절");
        return Results.Redirect("/admin/love/coach?store=rejected#claims");
    }

    private static async Task<IResult> ResendAsync(HttpContext context, StoreSyncService sync)
    {
        var phone = Digits((await context.Request.ReadFormAsync())["phone"]);
        if (phone.Length is < 10 or > 11 || !phone.StartsWith("01"))
            return Results.Redirect("/love/open?error=phone");
        // 문자를 보냈는지에 따라 걸리는 시간이 달라 보이지 않게 뒤에서 해요
        _ = Task.Run(() => sync.ResendAsync(phone, CancellationToken.None));
        return Results.Redirect("/love/open?sent=1");
    }

    private static async Task<IResult> SyncAsync(StoreSyncService sync)
    {
        await sync.RunAsync(CancellationToken.None);
        return Results.Redirect("/admin/love/coach#store");
    }

    // 스마트스토어에서 읽은 주문
    public static Task<bool> RegisterAsync(AppDbContext db, CommerceOrder o, LoveProduct product) =>
        RegisterAsync(db, o.OrderNo, o.Phone, product, false, o.Status == "PAYMENT_WAITING" ? "waiting" : "paid", o.Amount, o.PaidAt, o.BuyerNo);

    // 주문을 적어 둬요. reopen: 닫았던 주문을 관리자가 다시 열 때만
    public static async Task<bool> RegisterAsync(AppDbContext db, string orderNo, string? phone, LoveProduct product, bool reopen,
        string status = "paid", int? amount = null, DateTime? paidAt = null, string? buyerNo = null)
    {
        orderNo = OrderNo(orderNo);
        var row = await db.StoreOrders.FirstOrDefaultAsync(o => o.OrderNo == orderNo && o.Product == product.Key);
        var nowPaid = row is { Status: "waiting", CanceledAt: null } && status == "paid";
        if (row is not null && !nowPaid && !(reopen && row.CanceledAt is not null))
            return false;
        if (row is null)
            db.StoreOrders.Add(row = new StoreOrder { OrderNo = orderNo, Product = product.Key });
        var digits = Digits(phone);
        row.Phone = digits.Length >= 10 ? digits : null;
        row.PhoneTail = digits.Length >= 4 ? digits[^4..] : "";
        row.OpenToken = LovePayEndpoints.NewToken();
        row.Status = status;
        row.Amount = amount ?? product.Price;
        row.PaidAt = status == "paid" ? paidAt ?? DateTime.UtcNow : null;
        row.BuyerNo = buyerNo;
        row.CoachOrderId = null;
        row.OpenedAt = null;
        row.CanceledAt = null;
        row.CloseReason = null;
        row.SmsSentAt = null;
        row.SmsTries = 0;
        row.SmsNote = null;
        row.HoldReason = null;
        // 첫 이용은 한 사람에 한 번: 같은 번호나 같은 네이버 구매자가 전에 샀으면 열지 않고 환불을 기다려요
        if (product == LoveProducts.CoachFirst && status == "paid")
        {
            var (mine, tel) = (row.Id, row.Phone);
            if (await db.StoreOrders.AnyAsync(o => o.Id != mine && o.Product == product.Key && o.Status == "paid" && o.CanceledAt == null
                    && o.HoldReason == null && (tel != null && o.Phone == tel || buyerNo != null && o.BuyerNo == buyerNo)))
                row.HoldReason = "첫 이용을 전에 산 손님이에요";
        }
        await db.SaveChangesAsync();
        return true;
    }

    private static async Task<string?> OpenOneAsync(HttpContext context, AppDbContext db, EBookStore store, StoreOrder row)
    {
        if (LoveProducts.Find(row.Product) is not { } product)
            return null;
        var order = row.CoachOrderId is int id ? await db.CoachOrders.FirstOrDefaultAsync(o => o.Id == id) : null;
        if (order is null)
        {
            order = new CoachOrder
            {
                OrderId = "store-" + LovePayEndpoints.NewToken()[..24],
                Product = product.Key,
                Amount = row.Amount ?? product.Price,
                Status = "done",
                Method = Method,
                Note = row.OrderNo,
                ApprovedAt = DateTime.UtcNow
            };
            if (product.Questions > 0)
            {
                // 이 브라우저에서 앞서 쓰던 질문권이 있으면 이야기를 이어 가요
                var before = LovePayEndpoints.ReadTokens(context, LoveCoachEndpoints.PassCookie);
                var parent = product == LoveProducts.CoachTen && before.Count > 0
                    ? await db.CoachPasses.Where(p => p.Token == before[0]).Select(p => (int?)p.Id).FirstOrDefaultAsync() : null;
                var pass = new CoachPass
                {
                    Token = LovePayEndpoints.NewToken(),
                    Label = $"{Method} {row.OrderNo}",
                    MaxQuestions = product.Questions,
                    ExpiresAt = DateTime.UtcNow.AddDays(product.Days),
                    ParentPassId = parent
                };
                db.CoachPasses.Add(pass);
                await db.SaveChangesAsync();
                order.CoachPassId = pass.Id;
            }
            else
            {
                if (product == LoveProducts.EBook)
                {
                    if (await LovePayEndpoints.PaidBookAsync(db, store) is not { } book)
                        return null;
                    order.EBookId = book.Id;
                }
                order.AccessToken = LovePayEndpoints.NewToken();
            }
            db.CoachOrders.Add(order);
            await db.SaveChangesAsync();
            row.CoachOrderId = order.Id;
            row.OpenedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        return await LovePayEndpoints.RememberOrderAsync(context, db, order);
    }

    // 스마트스토어에서 산 리포트: 열고 나서 두 사람 이야기를 적어요 (한 번만)
    private static async Task<IResult> ReportInputAsync(string token, HttpContext context, IDbContextFactory<AppDbContext> dbFactory, LoveCoachService coach)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await LovePayEndpoints.OwnedAsync(db, token, LoveProducts.Report) is not { } order)
            return Results.Json(new { error = "이용권을 찾지 못했어요. 주문 확인에서 다시 열어 주세요." }, statusCode: 404);
        if (order.InputJson is not null)
            return Results.Json(new { ok = true });
        var input = ReportInput.FromForm(await context.Request.ReadFormAsync());
        if (input.Error() is { } error)
            return Results.Json(new { error }, statusCode: 400);
        // AI가 답을 못 해도(붐빔) 낱말 확인은 이미 했으니 막지 않아요
        if (await coach.IsRiskyAsync(input.Worry, context.RequestAborted) == true)
            return Results.Json(new { error = LoveReportService.OpenedSafetyNotice }, statusCode: 400);
        var json = JsonSerializer.Serialize(input);
        await db.CoachOrders.Where(o => o.Id == order.Id && o.InputJson == null)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.InputJson, json));
        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> AddAsync(HttpContext context, IDbContextFactory<AppDbContext> dbFactory, StoreSyncService sync)
    {
        var form = await context.Request.ReadFormAsync();
        var orderNo = OrderNo(form["orderNo"]);
        if (orderNo.Length is < 8 or > 40 || Digits(form["phone"]).Length is < 10 or > 12 || LoveProducts.Find(form["product"]) is not { } product)
            return Results.Redirect("/admin/love/coach?store=input#store");
        await using var db = await dbFactory.CreateDbContextAsync();
        if (!await RegisterAsync(db, orderNo, form["phone"], product, reopen: true))
            return Results.Redirect("/admin/love/coach?store=dup#store");
        await sync.RunAsync(CancellationToken.None);
        return Results.Redirect("/admin/love/coach?store=ok#store");
    }

    // 운영자가 닫기: 환불 / 재배포 의심 / 기타
    private static async Task<IResult> CancelAsync(int id, HttpContext context, IDbContextFactory<AppDbContext> dbFactory)
    {
        var form = await context.Request.ReadFormAsync();
        var reason = form["reason"].ToString() switch { "refund" => "환불", "share" => "재배포 의심", _ => "기타" };
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.StoreOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id) is { } row)
        {
            await CloseAsync(db, row.OrderNo, row.Product, reason == "환불" ? "returned" : null, reason);
            await LoveAdminEndpoints.LogAsync(db, context, "stop", $"order:{id}", reason);
        }
        return Results.Redirect("/admin/love/coach?store=cancel#store");
    }

    // 첫 이용을 또 샀다고 멈춘 주문을 운영자가 그래도 열어 줄 때
    private static async Task<IResult> UnholdAsync(int id, HttpContext context, IDbContextFactory<AppDbContext> dbFactory, StoreSyncService sync)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.StoreOrders.FirstOrDefaultAsync(o => o.Id == id && o.HoldReason != null) is { } row)
        {
            row.HoldReason = null;
            row.SmsSentAt = null;
            row.SmsTries = 0;
            await db.SaveChangesAsync();
            await LoveAdminEndpoints.LogAsync(db, context, "stop", $"order:{id}", "멈춘 주문을 열어 줌");
            await sync.RunAsync(CancellationToken.None);
        }
        return Results.Redirect("/admin/love/coach?store=ok#store");
    }

    // 환불·취소한 주문을 여기서도 닫아요 (돈은 스마트스토어가 돌려줘요)
    public static async Task CloseAsync(AppDbContext db, string orderNo, string product, string? status, string? reason)
    {
        orderNo = OrderNo(orderNo);
        // 손님이 여는 도중에 취소해도 이용권이 남지 않게
        await OpenLock.WaitAsync();
        try
        {
            var row = await db.StoreOrders.FirstOrDefaultAsync(o => o.OrderNo == orderNo && o.Product == product);
            if (row is null)
                return;
            await db.Entry(row).ReloadAsync();
            // 운영자가 먼저 닫은 주문도 실제 환불되면 상태를 맞춰요
            if (row.CanceledAt is not null && (status is null || row.Status == status))
                return;
            row.Status = status ?? row.Status;
            row.CloseReason ??= reason;
            row.CanceledAt = DateTime.UtcNow;
            if (row.CoachOrderId is int orderId && await db.CoachOrders.FirstOrDefaultAsync(o => o.Id == orderId) is { } order)
            {
                order.Status = "canceled";
                order.CanceledAt = DateTime.UtcNow;
                if (order.CoachPassId is int passId && await db.CoachPasses.FirstOrDefaultAsync(p => p.Id == passId) is { } pass)
                    pass.MaxQuestions = await LoveCoachEndpoints.UsedAsync(db, pass.Id);
            }
            await db.SaveChangesAsync();
        }
        finally
        {
            OpenLock.Release();
        }
    }
}
