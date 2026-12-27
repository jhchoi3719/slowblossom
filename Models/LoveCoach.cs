namespace RotationDating.Web.Models;

// 연애 코치 개인 링크 (/love/coach/{Token}). 링크 하나에 질문 MaxQuestions번
public class CoachPass
{
    public int Id { get; set; }

    public string Token { get; set; } = "";

    // 관리자 메모 (누구에게 보냈는지 등)
    public string? Label { get; set; }

    public int MaxQuestions { get; set; } = 3;

    // 이 시각이 지나면 질문할 수 없어요 (비어 있으면 기한 없음)
    public DateTime? ExpiresAt { get; set; }

    // 이어서 산 경우 앞 질문권
    public int? ParentPassId { get; set; }

    // 운영자가 멈춘 시각 (다시 켜면 비워요)
    public DateTime? SuspendedAt { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool IsExpired => SuspendedAt is not null || ExpiresAt is { } t && t < DateTime.UtcNow;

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

// 스마트스토어에서 팔린 주문. 자동으로(또는 관리자가) 등록하고, 손님이 열면 CoachOrder를 만들어 연결해요
public class StoreOrder
{
    public int Id { get; set; }

    // 숫자만
    public string OrderNo { get; set; } = "";

    public string PhoneTail { get; set; } = "";

    // LoveProducts의 Key
    public string Product { get; set; } = "";

    public int? CoachOrderId { get; set; }

    // 링크를 문자로 보낼 번호 (숫자만)
    public string? Phone { get; set; }

    // 문자로 보내는 여는 링크 (/love/o/{OpenToken})
    public string? OpenToken { get; set; }

    public DateTime? SmsSentAt { get; set; }

    public int SmsTries { get; set; }

    // 못 보낸 이유. 보냈으면 어떻게 보냈는지 (문자면 비어 있어요)
    public string? SmsNote { get; set; }

    // waiting(입금 전) / paid / canceled / returned(환불)
    public string Status { get; set; } = "paid";

    // 손님이 실제로 낸 돈 (모르면 상품 가격)
    public int? Amount { get; set; }

    public DateTime? PaidAt { get; set; }

    // 같은 사람인지 보는 네이버 구매자 번호
    public string? BuyerNo { get; set; }

    // 첫 이용을 또 산 주문: 열지 않고 환불을 기다려요
    public string? HoldReason { get; set; }

    // 운영자가 닫은 까닭
    public string? CloseReason { get; set; }

    // 예전 방식(뒷자리 확인)에서 쓰던 값
    public int FailCount { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? OpenedAt { get; set; }

    public DateTime? CanceledAt { get; set; }
}

// 손님이 "내 구매"에 넣은 번호. 아직 등록 전인 주문이면 운영자가 스마트스토어와 견줘 보고 승인해요
public class StoreClaim
{
    public int Id { get; set; }

    public string OrderNo { get; set; } = "";

    // 숫자만
    public string Phone { get; set; } = "";

    // 손님이 고른 상품 (LoveProducts의 Key)
    public string Product { get; set; } = "";

    // 기다리는 화면 주소 (/love/open?w={Token})
    public string Token { get; set; } = "";

    // asked / approved / rejected
    public string Status { get; set; } = "asked";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? DecidedAt { get; set; }
}

// 토스페이먼츠 결제 한 건 (연애 서재 상품 전부). 코치는 승인되면 CoachPass를 만들어 연결해요
public class CoachOrder
{
    public int Id { get; set; }

    // 토스에 보내는 주문번호 (영문·숫자, 10~64자)
    public string OrderId { get; set; } = "";

    // LoveProducts의 Key
    public string Product { get; set; } = "coach3";

    public int Amount { get; set; }

    // ready / done / failed / canceled
    public string Status { get; set; } = "ready";

    public string? PaymentKey { get; set; }

    // 카드, 간편결제 등 (토스 응답 그대로)
    public string? Method { get; set; }

    public int? CoachPassId { get; set; }

    // 10회권을 이어서 산 앞 질문권
    public int? FromPassId { get; set; }

    // 전자책·리포트를 여는 개인 링크
    public string? AccessToken { get; set; }

    public int? EBookId { get; set; }

    // 리포트에 넣은 내용과 만들어진 리포트 (JSON)
    public string? InputJson { get; set; }

    public string? ResultJson { get; set; }

    // 리포트 만들기: making / failed / done
    public string? GenState { get; set; }

    public string? GenNote { get; set; }

    public int GenTries { get; set; }

    public DateTime? GenAt { get; set; }

    // 전자책·리포트를 처음 연 시각 (환불 판단용)
    public DateTime? OpenedAt { get; set; }

    public int? RefundedAmount { get; set; }

    // 실패·취소 사유
    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ApprovedAt { get; set; }

    public DateTime? CanceledAt { get; set; }
}
