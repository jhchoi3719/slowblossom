namespace RotationDating.Web.Models;

// 연애 코치 개인 링크 (/love/coach/{Token}). 링크 하나에 질문 MaxQuestions번
public class CoachPass
{
    public int Id { get; set; }

    public string Token { get; set; } = "";

    // 관리자 메모 (누구에게 보냈는지 등)
    public string? Label { get; set; }

    public int MaxQuestions { get; set; } = 3;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class CoachQuestion
{
    public int Id { get; set; }

    public int CoachPassId { get; set; }

    public string MyName { get; set; } = "";

    public string MyMbti { get; set; } = "";

    public string PartnerName { get; set; } = "";

    public string PartnerMbti { get; set; } = "";

    // before / some / dating / prep
    public string Stage { get; set; } = "";

    public string Question { get; set; } = "";

    public string Answer { get; set; } = "";

    // 답변한 모델 이름, 안전 안내문이면 "safety"
    public string Model { get; set; } = "";

    // 안전 안내문은 질문 횟수에서 빼요
    public bool IsSafety { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
