using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RotationDating.Web.Services.LoveLibrary;

// 문자와 카카오 알림톡 보내기 (솔라피). 키는 환경 변수 Solapi__ApiKey, Solapi__ApiSecret, 등록한 발신번호는 Solapi__From
// 알림톡은 검수를 통과한 뒤 Solapi__KakaoPfId(채널), Solapi__KakaoTemplateId(템플릿)까지 넣으면 켜져요
public class SmsSender(IHttpClientFactory http, IConfiguration configuration, ILogger<SmsSender> logger)
{
    private string? Get(string key) => configuration[$"Solapi:{key}"] is { Length: > 0 } v ? v.Trim() : null;

    public bool IsEnabled => Get("ApiKey") is not null && Get("ApiSecret") is not null && Get("From") is not null;

    public bool KakaoEnabled => IsEnabled && Get("KakaoPfId") is not null && Get("KakaoTemplateId") is not null;

    // 카카오에 검수받는 문구. 솔라피에 등록한 템플릿과 변수 이름이 같아야 해요
    public const string KakaoTemplate = """
        [슬로우블러썸] 구매 상품 안내

        안녕하세요, 고객님.
        구매하신 상품을 여는 링크를 보내 드려요.

        ■ 상품: #{상품명}

        아래 버튼을 누르면 열려요.
        본인만 쓸 수 있는 링크이니 다른 분께 알려 주지 마세요.

        ※ 상품을 구매하신 분께만 보내는 안내 메시지예요.
        """;
    public const string KakaoButton = "상품 열기";

    // 보냈으면 null, 못 보냈으면 이유
    public async Task<string?> SendAsync(string to, string text, CancellationToken ct = default) =>
        (await PostAsync(new { to, from = From, text, subject = "슬로우블러썸" }, ct)).Error;

    // 상품 하나의 여는 링크를 알림톡으로. 카카오톡이 없는 번호면 솔라피가 같은 내용을 문자로 바꿔 보내요 (disableSms: false)
    // Refused: 솔라피가 접수를 거절해서 아무것도 안 나갔을 때만 true (이때는 문자로 바로 보내도 두 번 가지 않아요)
    public Task<(string? Error, bool Refused)> SendKakaoAsync(string to, string product, string token, CancellationToken ct = default) =>
        PostAsync(new
        {
            to,
            from = From,
            type = "ATA",
            subject = "슬로우블러썸",
            kakaoOptions = new
            {
                pfId = Get("KakaoPfId"),
                templateId = Get("KakaoTemplateId"),
                disableSms = false,
                variables = new Dictionary<string, string> { ["#{상품명}"] = product, ["#{링크번호}"] = token }
            }
        }, ct);

    private string From => Get("From")!.Replace("-", "");

    private async Task<(string? Error, bool Refused)> PostAsync(object message, CancellationToken ct)
    {
        if (!IsEnabled)
            return ("문자 연결 전", false);
        var date = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Get("ApiSecret")!),
            Encoding.UTF8.GetBytes(date + salt))).ToLowerInvariant();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                (Get("BaseUrl") ?? "https://api.solapi.com") + "/messages/v4/send-many/detail");
            request.Headers.Authorization = new AuthenticationHeaderValue("HMAC-SHA256",
                $"apiKey={Get("ApiKey")}, date={date}, salt={salt}, signature={signature}");
            request.Content = new StringContent(JsonSerializer.Serialize(new { messages = new[] { message } }), Encoding.UTF8, "application/json");
            using var response = await http.CreateClient(nameof(SmsSender)).SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            var status = (int)response.StatusCode;
            // 200이어도 접수에 실패한 메시지는 failedMessageList에 들어 있어요
            var failed = response.IsSuccessStatusCode ? FailedReason(body) : $"{status} {(body.Length > 150 ? body[..150] : body)}";
            if (failed is null)
                return (null, false);
            logger.LogWarning("메시지를 보내지 못했어요: {Status}", status);
            return (failed, status < 500);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "메시지를 보내지 못했어요");
            return ("연결 실패", false);
        }
    }

    private static string? FailedReason(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("failedMessageList", out var list)
                || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
                return null;
            string Text(string key) => list[0].ValueKind == JsonValueKind.Object && list[0].TryGetProperty(key, out var v) ? v.ToString() : "";
            return $"접수 실패 {Text("statusCode")} {Text("statusMessage")}".Trim();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
