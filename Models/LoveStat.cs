namespace RotationDating.Web.Models;

// 날짜·들어온 곳·한 일별 횟수만 세요. 누구인지 알 수 있는 정보는 넣지 않아요
public class LoveStat
{
    public int Id { get; set; }

    // 한국 날짜 yyyy-MM-dd
    public string Day { get; set; } = "";

    public string Event { get; set; } = "";

    // utm_source (없으면 direct)
    public string Source { get; set; } = "";

    public int Count { get; set; }
}
