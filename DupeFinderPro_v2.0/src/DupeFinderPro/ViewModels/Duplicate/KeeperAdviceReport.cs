using System.Globalization;
using System.Text;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.ViewModels.Tidy;

namespace DupeFinderPro.ViewModels.Duplicate;

/// <summary>
/// 중복 결과 화면의 "남길 파일 추천"을 CSV로 남긴다. 그룹마다 사본을 한 줄씩 적고, 추천한 사본에 표시한다.
/// 파일 내용은 담지 않고 경로·크기·날짜와 추천 결과만 담는다. 엑셀에서 한글이 깨지지 않도록 BOM을 붙인다.
/// </summary>
public sealed class KeeperAdviceReport
{
    // 같은 사본 묶음을 다시 추천받으면 그 묶음의 줄만 새 결과로 바꾼다(같은 그룹이 두 번 적히지 않게).
    private readonly Dictionary<string, (int Group, List<string> Rows)> _byGroup = new(StringComparer.OrdinalIgnoreCase);
    private int _group;

    /// <summary>저장한 파일. 아직 저장한 적이 없으면 null.</summary>
    public string? FilePath { get; private set; }

    public int Groups => _group;

    /// <summary>추천 결과 한 그룹을 더한다. result가 실패면 사유만 적는다.</summary>
    public void Add(IReadOnlyList<FileEntry> files, KeeperAdviceResult result, AdvisorProvider provider)
    {
        var id = string.Join('|', files.Select(f => f.FullPath).Order(StringComparer.OrdinalIgnoreCase));
        var number = _byGroup.TryGetValue(id, out var old) ? old.Group : ++_group;
        var rows = new List<string>();
        _byGroup[id] = (number, rows);
        var advice = result.Advice;
        var by = advice is null ? ProviderName(provider)
            : advice.Reason.Contains("agy가 다시 판단", StringComparison.Ordinal) ? "Jev → agy" : ProviderName(provider);
        foreach (var f in files)
        {
            var isKeep = advice is not null && string.Equals(f.FullPath, advice.KeepPath, StringComparison.OrdinalIgnoreCase);
            rows.Add(string.Join(',', new[]
            {
                number.ToString(CultureInfo.InvariantCulture),
                f.FullPath,
                f.SizeBytes.ToString(CultureInfo.InvariantCulture),
                f.LastModified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                files.Count.ToString(CultureInfo.InvariantCulture),
                advice is null ? "실패" : isKeep ? "남길 사본" : "남기지 않을 사본",
                by,
                advice is null ? string.Empty : advice.Confident ? "충분" : "낮음(확인 필요)",
                advice?.Reason ?? string.Empty,
                result.Error ?? string.Empty,
            }.Select(TidyJudgementReport.Cell)));
        }
    }

    /// <summary>{root}\중복추천\추천-{stamp}.csv 로 쓴다. 쓸 것이 없으면 아무것도 하지 않는다.</summary>
    public string? Save(string root, string stamp)
    {
        if (_byGroup.Count == 0) return null;
        var dir = Path.Combine(root, "중복추천");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"추천-{stamp}.csv");
        var sb = new StringBuilder("그룹,경로,크기(바이트),수정일,그룹 사본 수,추천 결과,추천한 쪽,확신,이유,오류\r\n");
        foreach (var g in _byGroup.Values.OrderBy(g => g.Group))
            foreach (var r in g.Rows) sb.Append(r).Append("\r\n");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));
        File.Move(tmp, path, true);
        FilePath = path;
        return path;
    }

    private static string ProviderName(AdvisorProvider p) => p switch
    {
        AdvisorProvider.Jev => "Jev",
        AdvisorProvider.AgyCli => "agy",
        _ => "Anthropic API"
    };
}
