using System.Globalization;
using System.Text;
using DupeFinderPro.Application;

namespace DupeFinderPro.ViewModels.Tidy;

/// <summary>
/// 판정을 받은 파일의 목록을 CSV로 저장한다: 무엇을 Jev에 보냈고, Jev와 agy가 각각 뭐라고 답했고, 최종 판정이 뭔지.
/// 엑셀에서 한글이 깨지지 않도록 BOM을 붙인다. 파일 내용은 담지 않고 경로·크기·판정만 담는다.
/// </summary>
public static class TidyJudgementReport
{
    private static readonly string[] Header =
    [
        "경로", "크기(바이트)", "규칙 판정", "규칙 사유",
        "Jev 답", "Jev 확률(%)", "Jev 확신", "Jev 실패 사유",
        "agy로 넘김", "agy 답", "agy 확률(%)", "agy 확신", "agy 사유", "agy 실패 사유",
        "최종 판정", "최종 사유"
    ];

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "judgements");

    /// <summary>Jev나 agy에 물은 파일만 담아 저장한다. 담을 파일이 없으면 null.</summary>
    public static string? Save(IEnumerable<TidyItemViewModel> items, string path)
    {
        var rows = items.Where(i => i.JevAnswer is not null || i.AgyAnswer is not null).ToList();
        if (rows.Count == 0) return null;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', Header.Select(Cell)));
        foreach (var i in rows.OrderByDescending(r => r.File.SizeBytes))
        {
            var jev = i.JevAnswer;
            var agy = i.AgyAnswer;
            sb.AppendLine(string.Join(',', new[]
            {
                i.File.FullPath,
                i.File.SizeBytes.ToString(CultureInfo.InvariantCulture),
                VerdictName(i.Rule.Verdict),
                i.Rule.Reason,
                ChoiceName(jev), Pct(jev), Sureness(jev), jev?.Error ?? string.Empty,
                agy is null ? "아니오" : "예", ChoiceName(agy), Pct(agy), Sureness(agy), agy?.Note ?? string.Empty, agy?.Error ?? string.Empty,
                VerdictName(i.Verdict),
                i.Reason
            }.Select(Cell)));
        }

        // 쓰는 도중 멈춰도 앞의 목록이 깨지지 않도록 임시 파일에 쓰고 바꾼다.
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));
        File.Move(tmp, path, overwrite: true);
        return path;
    }

    private static string VerdictName(TidyVerdict v) => v switch
    {
        TidyVerdict.Delete => "지워도 됨",
        TidyVerdict.Keep => "남김",
        _ => "확인 필요"
    };

    private static string ChoiceName(TidyJudgement? j) => j?.Choice switch
    {
        "delete" => "지워도 됨",
        "keep" => "남김",
        _ => string.Empty
    };

    private static string Pct(TidyJudgement? j) =>
        j?.Verdict is null ? string.Empty : ((int)Math.Round(j.Probability * 100)).ToString(CultureInfo.InvariantCulture);

    private static string Sureness(TidyJudgement? j) => j?.Verdict switch
    {
        null => string.Empty,
        TidyVerdict.Review => "낮음(확인 필요)",
        _ => "충분"
    };

    /// <summary>쉼표·따옴표·줄바꿈을 감싸고, 엑셀이 수식으로 읽을 수 있는 첫 글자(= + - @)는 막는다.</summary>
    private static string Cell(string s)
    {
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@') s = "'" + s;
        return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
