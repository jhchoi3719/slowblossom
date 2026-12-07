# 질문 3회 코치: Gemini 모델끼리 답변 비교 (coach_compare.py와 같은 규칙·질문)
# 실행: python -I coach_compare_gemini.py  (GEMINI_API_KEY 필요)
# 결과: plans/03-코치-답변-비교-Gemini.md
import sys
from pathlib import Path
from google import genai
from google.genai import types

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from coach_compare import CASES, RULES, context

MODELS = ["gemini-flash-lite-latest", "gemini-flash-latest", "gemini-pro-latest"]


def main():
    client = genai.Client()
    out = ["# 질문 3회 코치: Gemini 답변 비교", "",
           f"같은 코치 규칙과 전자책 내용으로 질문 {len(CASES)}개를 Gemini 모델 {len(MODELS)}개에 보냈어요.", ""]
    usage = {m: [0, 0, 0] for m in MODELS}
    versions = {}
    for me, a, you, b, stage, q in CASES:
        system = RULES + "\n\n" + context(a, b)
        user = f"나: {me} ({a})\n상대: {you} ({b})\n관계: {stage}\n고민: {q}"
        out += [f"## {me}({a}) × {you}({b}) · {stage}", f"> {q}", ""]
        for model in MODELS:
            try:
                r = client.models.generate_content(
                    model=model, contents=user,
                    config=types.GenerateContentConfig(system_instruction=system, max_output_tokens=4000))
                text = (r.text or "").strip() or f"(빈 답변: {r.candidates[0].finish_reason if r.candidates else r.prompt_feedback})"
                u = r.usage_metadata
                tok = [u.prompt_token_count or 0, u.candidates_token_count or 0, u.thoughts_token_count or 0]
                versions[model] = r.model_version
            except Exception as e:  # 무료 사용량 초과 등은 기록만 하고 계속
                text, tok = f"(호출 실패: {type(e).__name__}: {str(e)[:200]})", [0, 0, 0]
            usage[model] = [x + y for x, y in zip(usage[model], tok)]
            out += [f"### {model}", f"입력 {tok[0]} · 답변 {tok[1]} · 생각 {tok[2]}토큰", "", text, ""]
            print(model, me, tok)
    out += ["## 토큰 합계", *[f"- {m} ({versions.get(m, '?')}): 입력 {u[0]} · 답변 {u[1]} · 생각 {u[2]}" for m, u in usage.items()]]
    dest = HERE / "plans" / "03-코치-답변-비교-Gemini.md"
    dest.write_text("\n".join(out) + "\n", encoding="utf-8")
    print("wrote", dest)
    print("versions", versions)


if __name__ == "__main__":
    main()
