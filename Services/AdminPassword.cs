using System.Security.Cryptography;
using System.Text;

namespace RotationDating.Web.Services;

// 운영 관리자(신청자·투표·결제 화면) 비밀번호. 코드에 두지 않고 환경 변수 ADMIN_PASSWORD로만 받아요.
// 비어 있거나 너무 짧으면 아무도 관리자로 들어갈 수 없어요.
public static class AdminPassword
{
    public const int MinLength = 8;

    private static string Value(IConfiguration configuration) => (configuration["ADMIN_PASSWORD"] ?? "").Trim();

    public static bool IsReady(IConfiguration configuration) => Value(configuration).Length >= MinLength;

    public static bool Verify(IConfiguration configuration, string? password) =>
        IsReady(configuration) && !string.IsNullOrEmpty(password)
        && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(Value(configuration))),
            SHA256.HashData(Encoding.UTF8.GetBytes(password.Trim())));
}
