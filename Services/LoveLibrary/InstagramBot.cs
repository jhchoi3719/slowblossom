using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using RotationDating.Web.Data;
using RotationDating.Web.Models;

namespace RotationDating.Web.Services.LoveLibrary;

// 릴스에 '궁합' 댓글 → DM으로 이름·MBTI → 관계 → 무료 궁합 → 궁금한 것 답변 → 맛보기 전자책
public partial class InstagramBot(
    InstagramClient instagram,
    LoveCoachService coach,
    StoreSyncService site,
    IDbContextFactory<AppDbContext> dbFactory,
    ILogger<InstagramBot> logger) : BackgroundService
{
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropWrite });

    private static readonly (string Key, string Label, string[] Words)[] StageWords =
    [
        ("prep", "결혼 준비 중", ["결혼"]),
        ("some", "썸 타는 중", ["썸"]),
        ("before", "아직 모르는 사이", ["모르", "소개팅", "처음"]),
        ("dating", "연애 중", ["연애", "사귀", "커플", "애인"])
    ];

    public static void Map(WebApplication app)
    {
        app.MapGet("/ig/webhook", (HttpContext c, InstagramClient ig) =>
            c.Request.Query["hub.mode"] == "subscribe" && ig.IsVerifyToken(c.Request.Query["hub.verify_token"])
                ? Results.Text(c.Request.Query["hub.challenge"].ToString(), "text/plain") : Results.StatusCode(403));
        app.MapPost("/ig/webhook", async (HttpContext c, InstagramClient ig, InstagramBot bot) =>
        {
            if (c.Request.ContentLength is null or > 1_000_000)
                return Results.StatusCode(413);
            using var memory = new MemoryStream();
            await c.Request.Body.CopyToAsync(memory);
            var body = memory.ToArray();
            if (!ig.IsEnabled || !ig.IsSigned(body, c.Request.Headers["X-Hub-Signature-256"]))
                return Results.StatusCode(403);
            // 인스타에는 바로 답하고, DM은 뒤에서 보내요
            bot._queue.Writer.TryWrite(Encoding.UTF8.GetString(body));
            return Results.Ok();
        }).DisableAntiforgery();
        app.MapGet("/love/dm/{token}", OpenBookAsync);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await DatabaseInitializer.Ready.Task.WaitAsync(stoppingToken);
        await foreach (var body in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await HandleAsync(JsonNode.Parse(body), stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "인스타 알림을 처리하지 못했어요");
            }
        }
    }

    private async Task HandleAsync(JsonNode? root, CancellationToken ct)
    {
        foreach (var entry in root?["entry"]?.AsArray() ?? [])
        {
            foreach (var change in entry?["changes"]?.AsArray() ?? [])
                if ((string?)change?["field"] == "comments" && change!["value"] is { } value)
                    await CommentAsync(value, ct);
            foreach (var m in entry?["messaging"]?.AsArray() ?? [])
                if (m?["message"] is { } message && message["is_echo"]?.GetValue<bool>() != true)
                    await MessageAsync((string?)m["sender"]?["id"], (string?)message["mid"], (string?)message["text"], ct);
        }
    }

    private async Task<bool> IsNewAsync(AppDbContext db, string id, CancellationToken ct)
    {
        if (await db.IgSeen.AnyAsync(s => s.Id == id, ct))
            return false;
        db.IgSeen.Add(new IgSeen { Id = id });
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task CommentAsync(JsonNode value, CancellationToken ct)
    {
        var id = (string?)value["id"];
        var text = (string?)value["text"] ?? "";
        var from = (string?)value["from"]?["id"];
        if (string.IsNullOrEmpty(id) || from is null || from == instagram.UserId
            || !instagram.Keywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase)))
            return;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await IsNewAsync(db, "c:" + id, ct))
            return;

        var to = await instagram.SendAsync(new { comment_id = id },
            "댓글 고마워요! 슬로우블러썸 자동 안내예요 🌸\n두 사람 이름과 MBTI를 이렇게 답장해 주세요. 무료 궁합을 바로 보내 드려요.\n\n예) 지수 ISTP 현우 ESTP\n(내 이름을 먼저, 별명도 괜찮아요)\n\n" +
            "만 18세 이상만 이용해 주세요. 보내 주신 내용은 답변을 만들려고 Google Gemini(해외)로 보내지고 싱가포르 서버에 12개월 보관돼요. '삭제'라고 보내면 바로 지워 드려요.", null, ct);
        if (to is null)
            return;
        if (to.Length == 0)
            to = from;
        // 전에 해 본 사람이 다시 댓글을 달면 새로 시작해요
        db.IgLeads.Add(new IgLead
        {
            IgUserId = to, Username = (string?)value["from"]?["username"], Comment = Cut(text, 300),
            MediaId = (string?)value["media"]?["id"], Token = LovePayEndpoints.NewToken()
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task MessageAsync(string? from, string? mid, string? text, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(mid) || string.IsNullOrWhiteSpace(text))
            return;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // 댓글로 들어온 사람에게만 자동으로 답해요. 그냥 문의한 손님은 대표님이 직접 답하게 둬요
        var lead = await db.IgLeads.Where(l => l.IgUserId == from && l.Step != "deleted").OrderByDescending(l => l.Id).FirstOrDefaultAsync(ct);
        if (lead is null || !await IsNewAsync(db, "m:" + mid, ct))
            return;
        text = text.Trim();
        lead.UpdatedAt = DateTime.UtcNow;

        if (text is "삭제" or "'삭제'")
        {
            var tokens = await db.IgLeads.Where(l => l.IgUserId == from).Select(l => l.Token).ToListAsync(ct);
            await db.LoveSurveyResponses.Where(r => tokens.Contains(r.Token)).ExecuteDeleteAsync(ct);
            await db.IgLeads.Where(l => l.IgUserId == from).ExecuteDeleteAsync(ct);
            await Say(from, "보내 주신 내용을 모두 지웠어요. 고마워요!", null, ct);
            return;
        }

        switch (lead.Step)
        {
            case "names":
                if (ParseCouple(text) is not { } c)
                {
                    await HintAsync(db, lead, "이름과 MBTI 두 사람 것을 이렇게 보내 주세요.\n예) 지수 ISTP 현우 ESTP", null, ct);
                    return;
                }
                (lead.MyName, lead.MyMbti, lead.PartnerName, lead.PartnerMbti) = c;
                if (FindStage(text) is { } known)
                {
                    await ResultAsync(db, lead, known, ct);
                    return;
                }
                lead.Step = "stage";
                lead.Hints = 0;
                await db.SaveChangesAsync(ct);
                await Say(from, $"{lead.MyName}님과 {lead.PartnerName}님, 지금 어떤 사이예요?", StageWords.Select(s => s.Label).ToArray(), ct);
                return;

            case "stage":
                if (FindStage(text) is not { } stage)
                {
                    await HintAsync(db, lead, "아래에서 하나를 골라 주세요.", StageWords.Select(s => s.Label).ToArray(), ct);
                    return;
                }
                await ResultAsync(db, lead, stage, ct);
                return;

            case "question":
                if (text.Length < 5)
                {
                    await HintAsync(db, lead, "조금만 더 자세히 적어 주세요. 예) 제가 서운하다고 하면 자꾸 다음에 얘기하자고 해요.", null, ct);
                    return;
                }
                await AnswerAsync(db, lead, Cut(text, LoveCoachService.MaxQuestionLength), ct);
                return;
        }
    }

    // 못 알아들으면 두 번까지만 안내하고, 그 뒤엔 사람이 답하게 조용히 있어요
    private async Task HintAsync(AppDbContext db, IgLead lead, string text, string[]? choices, CancellationToken ct)
    {
        lead.Hints++;
        await db.SaveChangesAsync(ct);
        if (lead.Hints <= 2)
            await Say(lead.IgUserId, text, choices, ct);
    }

    private async Task ResultAsync(AppDbContext db, IgLead lead, string stage, CancellationToken ct)
    {
        lead.Stage = stage;
        lead.Step = "question";
        lead.Hints = 0;
        await db.SaveChangesAsync(ct);
        var s = LoveScore.Of(lead.MyMbti!, lead.PartnerMbti!, stage);
        var (title, pull, trap) = coach.Combo(lead.MyMbti!, lead.PartnerMbti!);
        await Say(lead.IgUserId,
            $"💜 {lead.MyName}({lead.MyMbti}) × {lead.PartnerName}({lead.PartnerMbti})\n무료 궁합 {s.Total}점\n\n대화 {s.Talk} · 갈등 해결 {s.Conflict} · 일상 리듬 {s.Rhythm}\n\n“{title}”\n끌리는 이유: {pull}\n조심할 점: {trap}", null, ct);
        await Say(lead.IgUserId,
            $"{lead.PartnerName}님과의 사이에서 지금 제일 궁금한 것 하나를 적어 보내 주세요. AI 코치가 무료로 한 번 답하고, 전자책 맛보기 5쪽도 열어 드려요.\n(실명·연락처는 적지 말아 주세요)", null, ct);
    }

    private async Task AnswerAsync(AppDbContext db, IgLead lead, string question, CancellationToken ct)
    {
        string answer;
        {
            var q = new CoachQuestion
            {
                MyName = lead.MyName!, MyMbti = lead.MyMbti!, PartnerName = lead.PartnerName!, PartnerMbti = lead.PartnerMbti!,
                Stage = lead.Stage!, Question = question
            };
            var risky = await coach.IsRiskyAsync(question, ct);
            var result = risky == true ? null : await coach.AskAsync(q, [], ct);
            if (risky == true || result is { } r && LoveCoachService.IsCrisisAnswer(r.Answer))
            {
                // 위기 안내만 보내고 상품 이야기는 하지 않아요. 다시 물으면 답할 수 있게 질문 단계에 그대로 둬요
                await LoveAdminEndpoints.LogAsync(db, null, "crisis", $"lead:{lead.Id}", "인스타 DM에 위기 표현");
                await Say(lead.IgUserId, LoveCoachService.SafetyAnswer.Replace(" 이 답변은 질문 횟수에서 빼 두었어요.", ""), null, ct);
                return;
            }
            if (result is null)
            {
                // 질문 단계에 그대로 둬서 다시 보내면 답할 수 있게
                await Say(lead.IgUserId, "지금 AI 코치가 붐벼서 답을 못 썼어요. 잠시 뒤 같은 내용을 한 번 더 보내 주세요.", null, ct);
                return;
            }
            answer = result.Value.Answer;
        }
        lead.Question = question;
        lead.Answer = answer;
        lead.Step = "done";
        // 맛보기를 여는 설문 답변으로도 남겨서 관리자 화면과 엑셀에서 함께 봐요
        db.LoveSurveyResponses.Add(new LoveSurveyResponse
        {
            Status = lead.Stage switch { "before" => LoveSurveyOptions.BeforeDating, "some" => LoveSurveyOptions.Situationship, _ => LoveSurveyOptions.Dating },
            Mbti = lead.MyMbti!, PartnerMbti = lead.PartnerMbti, Concern = question, Token = lead.Token,
            Source = "인스타 DM", Name = lead.Username is null ? lead.MyName : "@" + lead.Username
        });
        await db.SaveChangesAsync(ct);
        await Say(lead.IgUserId, answer + "\n\n※ 생성형 AI(Google Gemini)가 만든 답변이라 틀릴 수 있어요.", null, ct);
        await Say(lead.IgUserId,
            $"📖 전자책 맛보기 5쪽\n{site.SiteUrl}/love/dm/{lead.Token}", null, ct);
    }

    // 맛보기 링크: 설문을 마친 것으로 기억하고 맛보기 서재로 보내요
    private static async Task<IResult> OpenBookAsync(string token, HttpContext context, IDbContextFactory<AppDbContext> dbFactory)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (token.Length != 32 || !await db.LoveSurveyResponses.AnyAsync(r => r.Token == token))
            return Results.Redirect("/love#survey");
        await db.IgLeads.Where(l => l.Token == token && l.BookOpenedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.BookOpenedAt, (DateTime?)DateTime.UtcNow));
        LoveLibraryEndpoints.RememberResponse(context, token);
        return Results.Redirect("/love?opened=1#books");
    }

    // 인스타 DM은 한 번에 1000바이트까지라 문장 단위로 나눠 보내요
    private async Task Say(string to, string text, string[]? choices, CancellationToken ct)
    {
        var parts = Split(text, 900);
        for (var i = 0; i < parts.Count; i++)
            if (await instagram.SendAsync(new { id = to }, parts[i], i == parts.Count - 1 ? choices : null, ct) is null)
                return;
    }

    public static List<string> Split(string text, int maxBytes)
    {
        var parts = new List<string>();
        var now = new StringBuilder();
        foreach (var piece in Sentence().Split(text))
        {
            if (now.Length > 0 && Encoding.UTF8.GetByteCount(now.ToString() + piece) > maxBytes)
            {
                parts.Add(now.ToString().Trim());
                now.Clear();
            }
            foreach (var rune in piece.EnumerateRunes())
            {
                if (Encoding.UTF8.GetByteCount(now.ToString()) + rune.Utf8SequenceLength > maxBytes)
                {
                    parts.Add(now.ToString().Trim());
                    now.Clear();
                }
                now.Append(rune.ToString());
            }
        }
        if (now.ToString().Trim() is { Length: > 0 } last)
            parts.Add(last);
        return parts;
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    public static string? FindStage(string text) =>
        StageWords.Where(s => text == s.Label || s.Words.Any(text.Contains)).Select(s => s.Key).FirstOrDefault();

    // "저는 지수 ISTP이고 현우는 ESTP예요"처럼 써도 읽어요. MBTI가 두 개가 아니면 null
    public static (string, string, string, string)? ParseCouple(string text)
    {
        var found = Mbti().Matches(text);
        if (found.Count != 2)
            return null;
        string? NameIn(int from, int to, bool last)
        {
            var words = Words().Matches(text[from..to]).Select(m => m.Value)
                .Where(w => !Filler().IsMatch(w)).ToList();
            var word = words.Count == 0 ? null : last ? words[^1] : words[0];
            if (word is { Length: >= 3 } && "은는이가".Contains(word[^1]))
                word = word[..^1];
            return word is null ? null : Cut(word, LoveCoachService.MaxNameLength);
        }
        var (a, b) = (found[0], found[1]);
        var me = NameIn(0, a.Index, true);
        var you = NameIn(a.Index + a.Length, b.Index, true);
        // "ISTP 지수, ESTP 현우"처럼 MBTI를 먼저 쓴 경우
        if (me is null && you is not null && NameIn(b.Index + b.Length, text.Length, false) is { } after)
            (me, you) = (you, after);
        return (me ?? "나", a.Value.ToUpperInvariant(), you ?? "그 사람", b.Value.ToUpperInvariant());
    }

    [GeneratedRegex("(?<![A-Za-z])[EI][SN][TF][JP](?![A-Za-z])", RegexOptions.IgnoreCase)]
    private static partial Regex Mbti();

    [GeneratedRegex("[가-힣A-Za-z0-9_]+")]
    private static partial Regex Words();

    [GeneratedRegex("^(저|저는|저랑|나|나는|내|제|제가|이고|이구|고|이랑|랑|과|와|하고|그리고|상대|상대는|상대방|남친|남친은|여친|여친은|남자친구|남자친구는|여자친구|여자친구는|이름|이름은|예요|이에요|입니다|님|썸|연애|중|vs)$", RegexOptions.IgnoreCase)]
    private static partial Regex Filler();

    [GeneratedRegex(@"(?<=[.!?\n])")]
    private static partial Regex Sentence();
}
