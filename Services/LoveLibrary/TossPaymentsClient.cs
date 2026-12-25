using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace RotationDating.Web.Services.LoveLibrary;

// 토스페이먼츠 결제창(API 개별 연동 키). 키는 설정의 Toss:ClientKey / Toss:SecretKey
// (Render 환경 변수 Toss__ClientKey, Toss__SecretKey)
public class TossPaymentsClient(IHttpClientFactory httpFactory, IConfiguration configuration, IWebHostEnvironment env, ILogger<TossPaymentsClient> logger)
{
    // 내 컴퓨터에서 시험할 때만 가짜 결제 서버 주소(Toss:TestApi)를 쓸 수 있어요
    private string Api => (env.IsDevelopment() ? Blank(configuration["Toss:TestApi"]) : null) ?? "https://api.tosspayments.com/v1/payments";

    public string? ClientKey => Blank(configuration["Toss:ClientKey"]);

    private string? SecretKey => Blank(configuration["Toss:SecretKey"]);

    public bool IsEnabled => ClientKey is not null && SecretKey is not null;

    public bool IsTestMode => ClientKey?.StartsWith("test_", StringComparison.Ordinal) == true;

    public record Result(bool Ok, string? Status, int TotalAmount, string? Method, string? OrderId, string? ErrorCode, string? ErrorMessage);

    public Task<Result> ConfirmAsync(string paymentKey, string orderId, int amount, CancellationToken ct) =>
        PostAsync($"{Api}/confirm", new { paymentKey, orderId, amount }, idempotencyKey: $"confirm-{orderId}", ct);

    public Task<Result> CancelAsync(string paymentKey, string reason, int? cancelAmount, CancellationToken ct) =>
        PostAsync($"{Api}/{Uri.EscapeDataString(paymentKey)}/cancel", cancelAmount is null ? new { cancelReason = reason } : new { cancelReason = reason, cancelAmount }, idempotencyKey: $"cancel-{paymentKey}", ct);

    private async Task<Result> PostAsync(string url, object body, string idempotencyKey, CancellationToken ct)
    {
        if (SecretKey is null)
            return new Result(false, null, 0, null, null, "NO_KEY", "결제 키가 설정되지 않았어요.");
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(SecretKey + ":")));
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        try
        {
            using var response = await httpFactory.CreateClient(nameof(TossPaymentsClient)).SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json.Length == 0 ? "{}" : json);
            var root = doc.RootElement;
            if (!response.IsSuccessStatusCode)
            {
                var code = Str(root, "code");
                logger.LogWarning("Toss {Url} failed: {Status} {Code}", url, (int)response.StatusCode, code);
                return new Result(false, null, 0, null, null, code ?? $"HTTP_{(int)response.StatusCode}", Str(root, "message"));
            }
            var total = root.TryGetProperty("totalAmount", out var t) && t.TryGetInt32(out var n) ? n : 0;
            return new Result(true, Str(root, "status"), total, Str(root, "method"), Str(root, "orderId"), null, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Toss {Url} request error", url);
            return new Result(false, null, 0, null, null, "NETWORK", "결제사와 연결하지 못했어요.");
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
