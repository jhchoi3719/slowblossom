using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RotationDating.Web.Services.LoveLibrary;

// 문자 보내기 (솔라피). 키는 환경 변수 Solapi__ApiKey, Solapi__ApiSecret, 등록한 발신번호는 Solapi__From
public class SmsSender(IHttpClientFactory http, IConfiguration configuration, ILogger<SmsSender> logger)
{
    private string? Get(string key) => configuration[$"Solapi:{key}"] is { Length: > 0 } v ? v.Trim() : null;

    public bool IsEnabled => Get("ApiKey") is not null && Get("ApiSecret") is not null && Get("From") is not null;

    // 보냈으면 null, 못 보냈으면 이유
    public async Task<string?> SendAsync(string to, string text, CancellationToken ct = default)
    {
        if (!IsEnabled)
            return "문자 연결 전";
        var date = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Get("ApiSecret")!),
            Encoding.UTF8.GetBytes(date + salt))).ToLowerInvariant();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                (Get("BaseUrl") ?? "https://api.solapi.com") + "/messages/v4/send");
            request.Headers.Authorization = new AuthenticationHeaderValue("HMAC-SHA256",
                $"apiKey={Get("ApiKey")}, date={date}, salt={salt}, signature={signature}");
            request.Content = new StringContent(JsonSerializer.Serialize(new
            {
                message = new { to, from = Get("From")!.Replace("-", ""), text, subject = "슬로우블러썸" }
            }), Encoding.UTF8, "application/json");
            using var response = await http.CreateClient(nameof(SmsSender)).SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
                return null;
            var body = await response.Content.ReadAsStringAsync(ct);
            logger.LogWarning("문자를 보내지 못했어요: {Status}", (int)response.StatusCode);
            return $"{(int)response.StatusCode} {(body.Length > 150 ? body[..150] : body)}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "문자를 보내지 못했어요");
            return "연결 실패";
        }
    }
}
