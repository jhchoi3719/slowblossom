namespace RotationDating.Web.Models;

// 릴스 댓글로 들어와 DM으로 궁합을 본 사람
public class IgLead
{
    public int Id { get; set; }

    // 우리 계정에서만 쓰는 상대 번호 (인스타가 줌)
    public string IgUserId { get; set; } = "";

    public string? Username { get; set; }

    public string? Comment { get; set; }

    public string? MediaId { get; set; }

    // names → stage → question → done / deleted
    public string Step { get; set; } = "names";

    public string? MyName { get; set; }
    public string? MyMbti { get; set; }
    public string? PartnerName { get; set; }
    public string? PartnerMbti { get; set; }
    public string? Stage { get; set; }
    public string? Question { get; set; }
    public string? Answer { get; set; }

    // 맛보기 전자책을 여는 링크
    public string Token { get; set; } = "";

    // 못 알아들었을 때 안내한 횟수
    public int Hints { get; set; }

    public DateTime? BookOpenedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// 인스타가 같은 알림을 여러 번 보내도 한 번만 답하게 적어 두는 표
public class IgSeen
{
    public string Id { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
