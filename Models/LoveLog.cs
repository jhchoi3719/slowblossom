namespace RotationDating.Web.Models;

// 운영 기록: 개인정보 열람(view), 생성 실패(fail), 이용 정지·회수(stop), 상품 수정(product)
public class LoveLog
{
    public int Id { get; set; }
    public string Kind { get; set; } = "";

    // 무엇을 (order:3, pass:5, lead:2, survey:9, export:0)
    public string Target { get; set; } = "";

    // 사유나 내용
    public string Note { get; set; } = "";
    public string? Actor { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
