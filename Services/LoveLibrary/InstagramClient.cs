using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Data;
using RotationDating.Web.Models;

namespace RotationDating.Web.Services.LoveLibrary;

// 인스타그램 공식 API (Instagram Login 방식). 키는 환경 변수 Instagram__UserId, __AccessToken, __AppSecret, __VerifyToken
public class InstagramClient(IHttpClientFactory http, IConfiguration configuration, IDbContextFactory<AppDbContext> dbFactory, ILogger<InstagramClient> logger)
{
    private const string TokenKey = "ig.token";

    private string? Get(string key) => configuration[$"Instagram:{key}"] is { Length: > 0 } v ? v.Trim() : null;
    private string BaseUrl => (Get("BaseUrl") ?? "https://graph.instagram.com").TrimEnd('/');

    public bool IsEnabled => Get("UserId") is not null && Get("AccessToken") is not null && Get("AppSecret") is not null && Get("VerifyToken") is not null;
    public string? UserId => Get("UserId");

    public string[] Keywords => (Get("Keywords") ?? "궁합").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool IsVerifyToken(string? token) => Get("VerifyToken") is { } mine && token is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(mine), Encoding.UTF8.GetBytes(token));

    // 인스타가 보낸 것이 맞는지 서명으로 확인
    public bool IsSigned(byte[] body, string? header)
    {
        if (Get("AppSecret") is not { } secret || header is null || !header.StartsWith("sha256="))
            return false;
        var mine = "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(mine), Encoding.ASCII.GetBytes(header));
    }

    // 접속키는 60일짜리라 30일마다 새로 받아 둬요. 환경 변수의 키를 바꾸면 그 키부터 다시 써요
    private async Task<string> TokenAsync(CancellationToken ct)
    {
        var first = Get("AccessToken")!;
        var mark = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(first)))[..16];
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == TokenKey, ct);
        var parts = row?.Value.Split('|', 3);
        if (parts is not { Length: 3 } || parts[0] != mark)
        {
            if (row is null)
                db.SiteSettings.Add(row = new SiteSetting { Key = TokenKey });
            parts = [mark, DateTime.UtcNow.ToString("O"), first];
            row.Value = string.Join('|', parts);
            await db.SaveChangesAsync(ct);
        }
        if (DateTime.Parse(parts[1], null, System.Globalization.DateTimeStyles.RoundtripKind) > DateTime.UtcNow.AddDays(-30))
            return parts[2];
        try
        {
            var json = JsonNode.Parse(await http.CreateClient(nameof(InstagramClient)).GetStringAsync(
                $"{BaseUrl}/refresh_access_token?grant_type=ig_refresh_token&access_token={Uri.EscapeDataString(parts[2])}", ct));
            if ((string?)json?["access_token"] is { Length: > 0 } token)
            {
                row!.Value = $"{mark}|{DateTime.UtcNow:O}|{token}";
                await db.SaveChangesAsync(ct);
                return token;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning("인스타 접속키를 새로 받지 못했어요: {Type}", ex.GetType().Name);
        }
        return parts[2];
    }

    // 보냈으면 받는 사람 번호, 못 보냈으면 null
    public async Task<string?> SendAsync(object recipient, string text, string[]? choices, CancellationToken ct)
    {
        object message = choices is null ? new { text }
            : new { text, quick_replies = choices.Select(c => new { content_type = "text", title = c, payload = c }).ToArray() };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/{Get("ApiVersion") ?? "v24.0"}/{UserId}/messages");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
            request.Content = new StringContent(JsonSerializer.Serialize(new { recipient, message }), Encoding.UTF8, "application/json");
            using var response = await http.CreateClient(nameof(InstagramClient)).SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode)
                return (string?)JsonNode.Parse(body)?["recipient_id"] ?? "";
            logger.LogWarning("인스타 DM을 보내지 못했어요 {Status}: {Body}", (int)response.StatusCode, body.Length > 300 ? body[..300] : body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "인스타 DM을 보내지 못했어요");
        }
        return null;
    }
}
