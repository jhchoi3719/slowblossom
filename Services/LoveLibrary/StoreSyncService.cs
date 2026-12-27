using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Data;
using RotationDating.Web.Models;

namespace RotationDating.Web.Services.LoveLibrary;

// 스마트스토어에서 결제된 주문을 1분마다 읽어 와서, 산 사람 휴대폰으로 여는 링크를 알림톡(없으면 문자)으로 보내요
public class StoreSyncService(
    NaverCommerceClient commerce,
    SmsSender sms,
    IDbContextFactory<AppDbContext> dbFactory,
    IConfiguration configuration,
    ILogger<StoreSyncService> logger) : BackgroundService
{
    private const string SinceKey = "store.sync.since";
    private const int MaxTries = 30;
    // 문자가 안 가면 1, 2, 4 … 60분 간격으로 하루쯤 다시 보내요
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> _nextTry = new();
    private volatile bool _reread;
    private static readonly string[] PaidStates = ["PAYED", "DELIVERING", "DELIVERED", "PURCHASE_DECIDED"];
    private static readonly string[] ClosedStates = ["CANCELED", "RETURNED", "CANCELED_BY_NOPAYMENT"];
    private DateTime _pricesAt;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool ReadsOrders => commerce.IsEnabled;
    public bool SendsSms => sms.IsEnabled;
    public bool SendsKakao => sms.KakaoEnabled;
    // 손님에게 보이는 말: "카카오톡으로" / "문자로"
    public string By => SendsKakao ? "카카오톡으로" : "문자로";
    public const string KakaoNote = "알림톡";
    // 결제하면 사람 손 없이 링크가 가는지
    public bool IsAutomatic => ReadsOrders && SendsSms;
    public DateTime? LastOkAt { get; private set; }
    public string? LastError { get; private set; }

    public string SiteUrl => (configuration["Site:BaseUrl"] is { Length: > 0 } v ? v : "https://slowblossom.onrender.com").TrimEnd('/');
    public string OpenUrl(StoreOrder row) => $"{SiteUrl}/love/o/{row.OpenToken}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await DatabaseInitializer.Ready.Task.WaitAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunAsync(stoppingToken);
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Commerce:PollSeconds", 60))), stoppingToken);
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (commerce.IsEnabled)
            {
                await ReadOrdersAsync(ct);
                await ReadPricesAsync(ct);
            }
            if (sms.IsEnabled)
                await SendWaitingAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LastError = $"{DateTime.UtcNow.AddHours(9):MM-dd HH:mm} {ex.Message}";
            logger.LogWarning(ex, "스마트스토어 주문을 읽지 못했어요");
        }
        finally
        {
            _gate.Release();
        }
    }

    // 상품 주소 끝의 번호로 어떤 상품인지 알아요
    private LoveProduct? ProductOf(CommerceOrder order) => LoveProducts.All.FirstOrDefault(p =>
        StoreOrderEndpoints.BuyUrl(configuration, p) is { } url
        && new Uri(url).Segments[^1].Trim('/') is { Length: > 0 } no && (no == order.ProductNo || no == order.OriginProductNo));

    private async Task ReadOrdersAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var setting = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == SinceKey, ct);
        if (setting is null)
            db.SiteSettings.Add(setting = new SiteSetting { Key = SinceKey, Value = DateTimeOffset.UtcNow.AddHours(-24).ToString("O") });
        var since = DateTimeOffset.Parse(setting.Value, CultureInfo.InvariantCulture);
        // 상품 주소를 나중에 넣었어도 그 사이 들어온 주문을 놓치지 않게 (같은 주문은 한 번만 등록돼요)
        if (_reread && since > DateTimeOffset.UtcNow.AddHours(-72))
            since = DateTimeOffset.UtcNow.AddHours(-72);
        _reread = false;
        while (true)
        {
            var now = DateTimeOffset.UtcNow;
            var to = since.AddHours(24) < now ? since.AddHours(24) : now;
            foreach (var order in await commerce.ChangedAsync(since, to, ct))
            {
                if (order.OrderNo.Length == 0 || ProductOf(order) is not { } product)
                    continue;
                if (PaidStates.Contains(order.Status) || order.Status == "PAYMENT_WAITING")
                    await StoreOrderEndpoints.RegisterAsync(db, order, product);
                else if (ClosedStates.Contains(order.Status))
                    await StoreOrderEndpoints.CloseAsync(db, order.OrderNo, product.Key, order.Status == "RETURNED" ? "returned" : "canceled", null);
            }
            // 늦게 도착하는 변경을 놓치지 않게 2분 겹쳐 읽어요 (같은 주문은 한 번만 등록)
            since = to;
            setting.Value = (to == now ? to.AddMinutes(-2) : to).ToString("O");
            await db.SaveChangesAsync(ct);
            if (to == now)
                break;
        }
        LastOkAt = DateTime.UtcNow;
        LastError = null;
    }

    // 한 시간에 한 번 스마트스토어 가격을 읽어, 사이트 가격과 다르면 운영자 화면에 알려요
    private async Task ReadPricesAsync(CancellationToken ct)
    {
        if (_pricesAt > DateTime.UtcNow.AddHours(-1))
            return;
        _pricesAt = DateTime.UtcNow;
        foreach (var p in LoveProducts.All)
        {
            if (StoreOrderEndpoints.BuyUrl(configuration, p) is not { } url)
                continue;
            try
            {
                p.StorePrice = await commerce.PriceAsync(new Uri(url).Segments[^1].Trim('/'), ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                p.StorePrice = null;
                logger.LogWarning("스마트스토어 가격을 읽지 못했어요 {Product}: {Message}", p.Key, ex.Message);
            }
        }
    }

    // 상품을 고친 뒤 다음 확인 때 가격을 바로 다시 비교하게
    public void RecheckPrices()
    {
        _pricesAt = default;
        _reread = true;
    }

    private async Task SendWaitingAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.StoreOrders.Where(o => o.Status == "paid" && o.CanceledAt == null && o.SmsSentAt == null && o.Phone != null
            && o.OpenToken != null && o.SmsTries < MaxTries).OrderBy(o => o.SmsTries).ThenBy(o => o.Id).Take(200).ToListAsync(ct);
        rows = rows.Where(o => !_nextTry.TryGetValue(o.Id, out var at) || at <= DateTime.UtcNow).ToList();
        foreach (var group in rows.GroupBy(o => o.Phone!))
            await SendAsync(db, group.Key, [.. group], ct);
    }

    public async Task SendAsync(AppDbContext db, string phone, List<StoreOrder> rows, CancellationToken ct)
    {
        var held = rows.Where(o => o.HoldReason is not null).ToList();
        if (held.Count > 0)
        {
            await MarkAsync(db, held, await sms.SendAsync(phone, "[슬로우블러썸] AI 코치 첫 이용은 한 사람에 한 번만 쓸 수 있어서 이번 주문은 열리지 않아요. 확인하고 환불해 드릴게요.", ct), ct);
            rows = rows.Except(held).ToList();
            if (rows.Count == 0)
                return;
        }
        if (sms.KakaoEnabled)
        {
            // 알림톡은 버튼이 상품 하나를 여니까 상품마다 하나씩 보내요
            var left = new List<StoreOrder>();
            foreach (var row in rows)
            {
                var (failed, refused) = await sms.SendKakaoAsync(phone, LoveProducts.Find(row.Product)?.OrderName ?? "구매 상품", row.OpenToken!, ct);
                if (refused)
                    left.Add(row);
                else
                    await MarkAsync(db, [row], failed, ct, KakaoNote);
                if (refused)
                    logger.LogWarning("알림톡이 거절돼 문자로 보내요: {Reason}", failed);
            }
            rows = left;
            if (rows.Count == 0)
                return;
        }
        var lines = rows.Select(o => $"{LoveProducts.Find(o.Product)?.OrderName}\n{OpenUrl(o)}");
        var error = await sms.SendAsync(phone, "[슬로우블러썸] 구매 고마워요!\n아래 링크를 누르면 바로 열려요.\n\n" + string.Join("\n\n", lines), ct);
        await MarkAsync(db, rows, error, ct, sms.KakaoEnabled ? "알림톡이 거절돼 문자로 보냄" : null);
    }

    private async Task MarkAsync(AppDbContext db, List<StoreOrder> rows, string? error, CancellationToken ct, string? sentNote = null)
    {
        foreach (var row in rows)
        {
            row.SmsTries++;
            row.SmsNote = error ?? sentNote;
            if (error is null)
            {
                row.SmsSentAt = DateTime.UtcNow;
                _nextTry.TryRemove(row.Id, out _);
            }
            else
            {
                _nextTry[row.Id] = DateTime.UtcNow.AddMinutes(Math.Min(60, Math.Pow(2, row.SmsTries - 1)));
            }
        }
        await db.SaveChangesAsync(ct);
    }

    // 링크를 잃어버린 손님: 주문한 번호로만 다시 보내요. 번호가 맞는지는 화면에 알려 주지 않아요
    public async Task ResendAsync(string phone, CancellationToken ct)
    {
        await RunAsync(ct);
        await _gate.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var rows = await db.StoreOrders.Where(o => o.Phone == phone && o.Status == "paid" && o.CanceledAt == null && o.HoldReason == null && o.OpenToken != null)
                .OrderByDescending(o => o.Id).Take(5).ToListAsync(ct);
            // 방금 보냈거나 하루에 많이 보냈으면 쉬어요
            if (rows.Count == 0 || rows.Any(o => o.SmsSentAt > DateTime.UtcNow.AddMinutes(-3))
                || rows.Any(o => o.SmsTries >= 10 && o.SmsSentAt > DateTime.UtcNow.AddDays(-1)))
                return;
            await SendAsync(db, phone, rows, ct);
        }
        finally
        {
            _gate.Release();
        }
    }
}
