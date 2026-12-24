using System.Collections.Concurrent;

namespace RotationDating.Web.Services;

// 비밀번호를 계속 찍어 보는 것을 막아요. 같은 접속자가 같은 이름으로 10분에 10번 틀리면 잠깐 쉬게 해요
public static class LoginGuard
{
    private static readonly ConcurrentDictionary<string, (int Count, DateTime Until)> Fails = new();

    public static bool IsBlocked(string key) =>
        Fails.TryGetValue(key, out var f) && f.Until > DateTime.UtcNow && f.Count >= 10;

    public static void Fail(string key)
    {
        if (Fails.Count > 10_000)
            foreach (var old in Fails.Where(f => f.Value.Until < DateTime.UtcNow).Select(f => f.Key).ToList())
                Fails.TryRemove(old, out _);
        Fails.AddOrUpdate(key, _ => (1, DateTime.UtcNow.AddMinutes(10)),
            (_, f) => f.Until > DateTime.UtcNow ? (f.Count + 1, f.Until) : (1, DateTime.UtcNow.AddMinutes(10)));
    }
}
