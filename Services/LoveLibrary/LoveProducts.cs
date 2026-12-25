using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Data;
using RotationDating.Web.Models;

namespace RotationDating.Web.Services.LoveLibrary;

// 연애 서재에서 파는 상품. 여기 값은 처음 값이고, 운영자 화면에서 바꾸면 화면·결제·약관에 바로 반영돼요
public sealed class LoveProduct(string key, int price, string orderName, string copy, int questions = 0, int days = 0)
{
    public string Key { get; } = key;
    public int Price { get; set; } = price;
    public string OrderName { get; set; } = orderName;

    // 사이트에 보이는 한 줄 소개
    public string Copy { get; set; } = copy;

    // 스마트스토어 상품 주소 (비어 있으면 환경 변수 Store__{Key})
    public string? StoreUrl { get; set; }

    // 스마트스토어에서 읽어 온 판매가 (사이트 가격과 다르면 운영자 화면에 알림)
    public int? StorePrice { get; set; }

    public int Questions { get; } = questions;
    public int Days { get; } = days;

    public string PriceText => $"{Price:N0}원";
}

public static class LoveProducts
{
    // 코치 첫 이용: 질문 3번, 한 사람에 한 번
    public static readonly LoveProduct CoachFirst = new("coach3", 990, "AI 연애 고민 코치 첫 이용 (질문 3회)",
        "두 사람의 MBTI와 지금 관계를 알려 주시면, 마음을 먼저 알아주고 오늘 해 볼 행동과 건넬 한마디까지 알려드려요.", 3, 365);
    // 첫 이용 다음부터
    public static readonly LoveProduct CoachTen = new("coach10", 4900, "AI 연애 고민 코치 10회권 (30일)",
        "지금까지 나눈 이야기를 기억한 채로 이어서 물어볼 수 있어요.", 10, 30);
    public static readonly LoveProduct EBook = new("ebook", 2590, "MBTI 연애 가이드 전체본 (PDF 125쪽)",
        "16가지 유형과 조합 10가지, 연애 전·중·후와 결혼 준비, 결혼 후까지.");
    public static readonly LoveProduct Report = new("report", 2900, "우리 둘 상세 리포트",
        "두 사람의 MBTI와 고민을 넣으면 20~40초에 10쪽 맞춤 리포트를 써 드려요. 시기별로 많이 하는 고민 답도 담겨요.");

    public static readonly LoveProduct[] All = [CoachFirst, CoachTen, EBook, Report];

    public static LoveProduct? Find(string? key) => All.FirstOrDefault(p => p.Key == key);

    private sealed record Saved(int Price, string OrderName, string Copy, string? StoreUrl);

    private static string SettingKey(LoveProduct p) => "love.product." + p.Key;

    public static async Task LoadAsync(AppDbContext db)
    {
        var keys = All.Select(SettingKey).ToList();
        var rows = await db.SiteSettings.AsNoTracking().Where(s => keys.Contains(s.Key)).ToListAsync();
        foreach (var p in All)
            if (rows.FirstOrDefault(r => r.Key == SettingKey(p)) is { } row && JsonSerializer.Deserialize<Saved>(row.Value) is { } s)
                (p.Price, p.OrderName, p.Copy, p.StoreUrl) = (s.Price, s.OrderName, s.Copy, s.StoreUrl);
    }

    public static async Task SaveAsync(AppDbContext db, LoveProduct p, int price, string name, string copy, string? storeUrl)
    {
        var row = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == SettingKey(p));
        if (row is null)
            db.SiteSettings.Add(row = new SiteSetting { Key = SettingKey(p) });
        row.Value = JsonSerializer.Serialize(new Saved(price, name, copy, storeUrl));
        await db.SaveChangesAsync();
        if (p.StoreUrl != storeUrl)
            p.StorePrice = null;
        (p.Price, p.OrderName, p.Copy, p.StoreUrl) = (price, name, copy, storeUrl);
    }
}
