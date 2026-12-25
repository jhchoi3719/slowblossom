using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RotationDating.Web.Services.LoveLibrary;

public sealed record CommerceOrder(string OrderNo, string ProductNo, string OriginProductNo, string Status, string Phone,
    int? Amount, DateTime? PaidAt, string? BuyerNo);

// 네이버 커머스API (스마트스토어 주문 읽기 전용). 키는 환경 변수 Commerce__ClientId, Commerce__ClientSecret
public class NaverCommerceClient(IHttpClientFactory http, IConfiguration configuration)
{
    private string? Get(string key) => configuration[$"Commerce:{key}"] is { Length: > 0 } v ? v.Trim() : null;
    private string BaseUrl => (Get("BaseUrl") ?? "https://api.commerce.naver.com").TrimEnd('/') + "/external";

    public bool IsEnabled => Get("ClientId") is not null && Get("ClientSecret") is not null;

    private string? _token;
    private DateTime _tokenUntil;

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (_token is not null && _tokenUntil > DateTime.UtcNow)
            return _token;
        var id = Get("ClientId")!;
        var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        // 비밀키를 소금으로 써서 서명하는 네이버 방식
        var sign = Convert.ToBase64String(Encoding.UTF8.GetBytes(BCrypt.Net.BCrypt.HashPassword($"{id}_{time}", Get("ClientSecret")!)));
        using var response = await http.CreateClient(nameof(NaverCommerceClient)).PostAsync(BaseUrl + "/v1/oauth2/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = id,
                ["timestamp"] = time,
                ["client_secret_sign"] = sign,
                ["grant_type"] = "client_credentials",
                ["type"] = "SELF"
            }), ct);
        var json = await ReadAsync(response, ct);
        _token = (string?)json["access_token"] ?? throw new InvalidOperationException("네이버 토큰이 비어 있어요");
        _tokenUntil = DateTime.UtcNow.AddSeconds(Math.Max(60, ((int?)json["expires_in"] ?? 600) - 300));
        return _token;
    }

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"네이버 응답 {(int)response.StatusCode}: {(body.Length > 200 ? body[..200] : body)}");
        return JsonNode.Parse(body) ?? throw new JsonException("빈 응답");
    }

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, BaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await http.CreateClient(nameof(NaverCommerceClient)).SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            _token = null;
        return await ReadAsync(response, ct);
    }

    private static string Time(DateTimeOffset t) =>
        Uri.EscapeDataString(t.ToOffset(TimeSpan.FromHours(9)).ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture));

    // from ~ to(최대 24시간) 사이에 상태가 바뀐 주문
    public async Task<List<CommerceOrder>> ChangedAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var ids = new HashSet<string>();
        var next = Time(from);
        string? sequence = null;
        for (var page = 0; page < 50; page++)
        {
            var root = await SendAsync(HttpMethod.Get, "/v1/pay-order/seller/product-orders/last-changed-statuses" +
                $"?lastChangedFrom={next}&lastChangedTo={Time(to)}" + (sequence is null ? "" : $"&moreSequence={Uri.EscapeDataString(sequence)}"), null, ct);
            foreach (var row in root["data"]?["lastChangeStatuses"]?.AsArray() ?? [])
                if (Text(row?["productOrderId"]) is { Length: > 0 } id)
                    ids.Add(id);
            if (root["data"]?["more"] is not JsonObject more)
                break;
            next = Uri.EscapeDataString(Text(more["moreFrom"]));
            sequence = Text(more["moreSequence"]);
        }

        var orders = new List<CommerceOrder>();
        foreach (var chunk in ids.Chunk(300))
        {
            var root = await SendAsync(HttpMethod.Post, "/v1/pay-order/seller/product-orders/query", new { productOrderIds = chunk }, ct);
            foreach (var row in root["data"]?.AsArray() ?? [])
            {
                var order = row?["order"];
                var item = row?["productOrder"];
                orders.Add(new CommerceOrder(Text(order?["orderId"]), Text(item?["productId"]), Text(item?["originalProductId"]),
                    Text(item?["productOrderStatus"]), Text(order?["ordererTel"]),
                    int.TryParse(Text(item?["totalPaymentAmount"]), out var amount) ? amount : null,
                    DateTimeOffset.TryParse(Text(order?["paymentDate"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out var paid) ? paid.UtcDateTime : null,
                    Text(order?["ordererNo"]) is { Length: > 0 } buyer ? buyer : null));
            }
        }
        return orders;
    }

    // 스마트스토어에 걸린 판매가 (즉시 할인 뺀 값). 읽지 못하면 null
    public async Task<int?> PriceAsync(string channelProductNo, CancellationToken ct)
    {
        var root = await SendAsync(HttpMethod.Get, "/v2/products/channel-products/" + Uri.EscapeDataString(channelProductNo), null, ct);
        var product = root["originProduct"];
        if (!int.TryParse(Text(product?["salePrice"]), out var price))
            return null;
        var off = product?["customerBenefit"]?["immediateDiscountPolicy"]?["discountMethod"];
        if (!int.TryParse(Text(off?["value"]), out var value))
            return price;
        return Text(off?["unitType"]) == "PERCENT" ? price - price * value / 100 : price - value;
    }

    private static string Text(JsonNode? node) => node is JsonValue v ? v.ToString() : "";
}
