using System.Globalization;
using System.Text;
using DupeFinderPro.Application;

namespace DupeFinderPro.ViewModels.Tidy;

/// <summary>저장한 판정 목록: 만든 파일과 Jev·agy가 둘 다 답한 파일 수, 그중 같은 답을 낸 수.</summary>
public sealed record TidyReportResult(IReadOnlyList<string> Files, int Both, int Agree);

/// <summary>
/// Jev와 agy의 판정을 따로 CSV로 저장하고(루트\jev, 루트\agy), 둘이 얼마나 다른지 보도록 나란히 놓은 비교 파일도 만든다.
/// 엑셀에서 한글이 깨지지 않도록 BOM을 붙인다. 파일 내용은 담지 않고 경로·크기·판정만 담는다.
/// </summary>
public static class TidyJudgementReport
{
    /// <summary>D: 드라이브가 있으면 D:\판정결과, 없으면 %APPDATA%\DupeFinderPro\judgements.</summary>
    public static string DefaultRoot => Directory.Exists(@"D:\")
        ? @"D:\판정결과"
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "judgements");

    /// <summary>Jev나 agy에 물은 파일을 저장한다. 담을 파일이 없으면 null.</summary>
    public static TidyReportResult? Save(IEnumerable<TidyItemViewModel> items, string root, string stamp)
    {
        var all = items.Where(i => i.JevAnswer is not null || i.AgyAnswer is not null).OrderByDescending(i => i.File.SizeBytes).ToList();
        if (all.Count == 0) return null;
        var files = new List<string>();

        var jevRows = all.Where(i => i.JevAnswer is not null).ToList();
        if (jevRows.Count > 0)
        {
            var path = Path.Combine(root, "jev", $"jev-{stamp}.csv");
            WriteCsv(path,
                ["경로", "크기(바이트)", "규칙 판정", "규칙 사유", "Jev 답", "Jev 확률(%)", "Jev 확신", "Jev 실패 사유", "화면의 최종 판정", "화면의 최종 사유"],
                jevRows.Select(i => new[]
                {
                    i.File.FullPath, Bytes(i), VerdictName(i.Rule.Verdict), i.Rule.Reason,
                    ChoiceName(i.JevAnswer), Pct(i.JevAnswer), Sureness(i.JevAnswer), i.JevAnswer?.Error ?? string.Empty,
                    VerdictName(i.Verdict), i.Reason
                }));
            files.Add(path);
        }

        var agyRows = all.Where(i => i.AgyAnswer is not null).ToList();
        if (agyRows.Count > 0)
        {
            var path = Path.Combine(root, "agy", $"agy-{stamp}.csv");
            WriteCsv(path,
                ["경로", "크기(바이트)", "물은 이유", "agy 답", "agy 확률(%)", "agy 확신", "agy 사유", "agy 실패 사유"],
                agyRows.Select(i => new[]
                {
                    i.File.FullPath, Bytes(i),
                    i.JevUnsure ? "Jev 확신 낮아 재판정" : "비교용(Jev는 확신함)",
                    ChoiceName(i.AgyAnswer), Pct(i.AgyAnswer), Sureness(i.AgyAnswer), i.AgyAnswer?.Note ?? string.Empty, i.AgyAnswer?.Error ?? string.Empty
                }));
            files.Add(path);
        }

        // 둘 다 답한 파일을 나란히 놓는다. 불일치가 위로 오게 정렬한다.
        var both = all.Where(i => i.JevAnswer?.Choice is not null && i.AgyAnswer?.Choice is not null).ToList();
        var agree = both.Count(i => i.JevAnswer!.Choice == i.AgyAnswer!.Choice);
        if (both.Count > 0)
        {
            var path = Path.Combine(root, $"비교-{stamp}.csv");
            WriteCsv(path,
                ["결과", "경로", "크기(바이트)", "Jev 답", "Jev 확률(%)", "Jev 확신", "agy 답", "agy 확률(%)", "agy 확신", "agy 사유"],
                both.OrderBy(i => i.JevAnswer!.Choice == i.AgyAnswer!.Choice).Select(i => new[]
                {
                    i.JevAnswer!.Choice == i.AgyAnswer!.Choice ? "일치" : "불일치",
                    i.File.FullPath, Bytes(i),
                    ChoiceName(i.JevAnswer), Pct(i.JevAnswer), Sureness(i.JevAnswer),
                    ChoiceName(i.AgyAnswer), Pct(i.AgyAnswer), Sureness(i.AgyAnswer), i.AgyAnswer?.Note ?? string.Empty
                }));
            files.Add(path);
        }
        return new TidyReportResult(files, both.Count, agree);
    }

    private static void WriteCsv(string path, string[] header, IEnumerable<string[]> rows)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', header.Select(Cell)));
        foreach (var r in rows) sb.AppendLine(string.Join(',', r.Select(Cell)));
        // 쓰는 도중 멈춰도 앞의 목록이 깨지지 않도록 임시 파일에 쓰고 바꾼다.
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));
        File.Move(tmp, path, overwrite: true);
    }

    private static string Bytes(TidyItemViewModel i) => i.File.SizeBytes.ToString(CultureInfo.InvariantCulture);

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
    internal static string Cell(string s)
    {
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@') s = "'" + s;
        return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
