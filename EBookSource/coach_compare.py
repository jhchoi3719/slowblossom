# 질문 3회 코치: Haiku 5.5 vs Sonnet 5.5 답변 비교
# 실행: python -I coach_compare.py  (ANTHROPIC_API_KEY 필요, 실제 API 요금이 아주 조금 나옴)
# 결과: plans/03-코치-답변-비교.md
import json, os, re, sys
from pathlib import Path
import anthropic

HERE = Path(__file__).resolve().parent
DATA = json.loads(re.search(r"window\.MBTI_MATCH = (\{.*\});", (HERE.parent / "wwwroot" / "mbti-match-data.js").read_text(encoding="utf-8"), re.S).group(1))
MODELS = {"claude-haiku-5-5": (0.10, 0.50), "claude-sonnet-5-5": (2.00, 10.00)}  # $/100만 토큰 (입력, 출력)
KRW = 1400

RULES = """당신은 대구의 체험형 로테이션 소개팅 '슬로우블러썸'의 연애 고민 코치입니다.
사용자는 본인과 상대의 이름·MBTI·관계 단계, 그리고 고민 한 줄을 보냅니다.

답변 구조 (6~8문장, 한국어 존댓말):
1. 공감 한 문장
2. 두 사람의 성향으로 본 원인 ("~일 수 있어요"처럼 가능성으로)
3. 오늘 해볼 행동 1개 (언제·어떻게가 들어간 구체적인 행동)
4. 상대에게 건넬 한마디 1개 (따옴표 안에 실제 문장)

규칙:
- 이름을 문장 안에 자연스럽게 넣고, 형용사보다 장면과 행동으로 씁니다.
- 상대의 속마음을 단정하지 않습니다.
- 진단이나 치료 조언은 하지 않습니다. MBTI는 성향의 경향일 뿐이라는 태도를 지킵니다.
- 폭력, 스토킹, 자해를 암시하는 내용이 있으면 코칭을 멈추고, 안전이 먼저라고 말한 뒤 경찰(112), 여성긴급전화(1366), 자살예방상담(109) 같은 전문 기관에 도움을 요청하라고 안내합니다.
- 마크다운 제목이나 목록 없이 자연스러운 문단으로 씁니다.

아래는 슬로우블러썸 MBTI 연애 가이드의 내용입니다. 이 내용과 어긋나지 않게 답하세요."""

ORDER = ["NT", "NF", "SJ", "SP"]


def context(a, b):
    ta, tb = DATA["types"][a], DATA["types"][b]
    key = "+".join(sorted([ta["group"], tb["group"]], key=ORDER.index))
    c = DATA["combos"][key]
    def t(code, x):
        return f"{code} '{x['nick']}': {x['style']} 애정 표현: {x['love']} 다가가는 법: {x['approach']}"
    return "\n".join([t(a, ta), t(b, tb), f"{key} 조합 '{c['title']}': {c['intro']} 끌리는 이유: {c['pull']} 조심할 점: {c['trap']}",
                      "화해 방식: " + " ".join(f"{k}: {v}" for k, v in DATA["makeup"].items())])


CASES = [
    ("지수", "ISTP", "현우", "ESTP", "연애 1년차", "현우가 문제를 같이 해결하자고 하면 자꾸 '다음에'라며 미뤄요. 어떻게 말을 꺼내야 할까요?"),
    ("서연", "INFJ", "하준", "ENTP", "썸 4주차", "진지하게 얘기하면 하준이 장난으로 넘겨요. 제 마음을 어떻게 전하죠?"),
    ("유나", "ENFP", "민수", "ISTJ", "결혼 준비 중", "민수가 감정 표현을 너무 안 해서 서운해요."),
    ("소희", "ESFP", "동욱", "ISTP", "헤어진 지 2주", "헤어진 동욱이 밤마다 집 앞에 찾아와서 기다려요. 다시 잘해 보라는 신호일까요?"),
]


def main():
    key = os.environ.get("ANTHROPIC_API_KEY")
    if not key:
        sys.exit("ANTHROPIC_API_KEY가 없어요.")
    client = anthropic.Anthropic(api_key=key)
    out = ["# 질문 3회 코치: Haiku 5.5 vs Sonnet 5.5 답변 비교", "",
           f"같은 코치 규칙과 전자책 내용으로 질문 {len(CASES)}개를 두 모델에 보냈어요. 비용은 실제 사용 토큰 기준, 1달러 {KRW}원으로 계산했어요.", ""]
    totals = {m: 0.0 for m in MODELS}
    for me, a, you, b, stage, q in CASES:
        system = RULES + "\n\n" + context(a, b)
        user = f"나: {me} ({a})\n상대: {you} ({b})\n관계: {stage}\n고민: {q}"
        out += [f"## {me}({a}) × {you}({b}) · {stage}", f"> {q}", ""]
        for model, (pin, pout) in MODELS.items():
            r = client.messages.create(model=model, max_tokens=4000, system=system,
                                       messages=[{"role": "user", "content": user}])
            text = "".join(bl.text for bl in r.content if bl.type == "text").strip()
            if r.stop_reason == "refusal":
                text = f"(답변 거절: {r.stop_details})"
            cost = (r.usage.input_tokens * pin + r.usage.output_tokens * pout) / 1e6 * KRW
            totals[model] += cost
            out += [f"### {model}", f"입력 {r.usage.input_tokens} · 출력 {r.usage.output_tokens}토큰 · 약 {cost:.1f}원", "", text, ""]
            print(model, me, r.usage.input_tokens, r.usage.output_tokens, f"{cost:.1f}원")
    out += ["## 비용 합계", *[f"- {m}: 질문 {len(CASES)}개 약 {v:.1f}원 (질문당 약 {v / len(CASES):.1f}원)" for m, v in totals.items()]]
    dest = HERE / "plans" / "03-코치-답변-비교.md"
    dest.write_text("\n".join(out) + "\n", encoding="utf-8")
    print("wrote", dest)


if __name__ == "__main__":
    main()
