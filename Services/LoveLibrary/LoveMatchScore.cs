namespace RotationDating.Web.Services.LoveLibrary;

// 궁합 점수. wwwroot/mbti-match.js의 scores와 같은 규칙이에요 (한쪽을 고치면 둘 다 고쳐요)
public sealed record LoveScore(int Total, int Talk, int Conflict, int Rhythm)
{
    private static readonly double[] Weight = [15, 25, 20, 20];
    private static readonly double[] Same = [1.0, 1.0, 0.8, 0.8];
    private static readonly double[] Diff = [0.7, 0.5, 0.9, 0.75];

    private static double[] Stage(string stage) => stage switch
    {
        "before" or "some" => [1.3, 1.4, 0.8, 0.6],
        "prep" => [0.8, 0.8, 1.2, 1.6],
        _ => [1, 1, 1, 1]
    };

    public static LoveScore Of(string a, string b, string stage)
    {
        var mul = Stage(stage);
        var raw = Weight.Select((w, i) => w * mul[i]).ToArray();
        var sum = raw.Sum();
        var total = 20.0;
        for (var i = 0; i < 4; i++)
            total += raw[i] * 80 / sum * (a[i] == b[i] ? Same[i] : Diff[i]);
        int Sub(params (int Axis, double Weight, double Diff)[] parts)
        {
            var v = parts.Sum(p => p.Weight * (a[p.Axis] == b[p.Axis] ? 1 : p.Diff));
            var min = parts.Sum(p => p.Weight * p.Diff);
            return Round(62 + 36 * (v - min) / (1 - min));
        }
        return new LoveScore(Round(total),
            Sub((1, 0.55, 0.55), (0, 0.25, 0.7), (2, 0.2, 0.75)),
            Sub((2, 0.45, 0.6), (0, 0.35, 0.7), (3, 0.2, 0.75)),
            Sub((3, 0.5, 0.55), (0, 0.35, 0.65), (1, 0.15, 0.8)));
    }

    // 자바스크립트 Math.round와 같게
    private static int Round(double v) => (int)Math.Floor(v + 0.5);
}
