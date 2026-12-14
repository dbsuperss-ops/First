using System.Text.Encodings.Web;
using System.Text.Json;

namespace DupeFinderPro.Domain.Models;

public sealed record FolderLine(string Folder, int Files, long Bytes);

/// <summary>
/// 확인 창에 보일 계획 요약. 숫자 하나만 보여 주던 이전 확인 창은 2026-11-26에 한 번의 동의로 29,454개를 지우게 했다.
/// </summary>
/// <param name="ByFolder">드라이브 아래 2단계 폴더별 건수·용량, 많은 순.</param>
public sealed record PlanSummary(
    int Groups, int Files, long Bytes,
    IReadOnlyList<FolderLine> ByFolder,
    IReadOnlyList<string> Warnings,
    CleanupMode Mode)
{
    /// <summary>이보다 많으면 확인 버튼을 누르기 전에 파일 수를 직접 입력해야 한다(제안값).</summary>
    public const int TypedConfirmFiles = 200;
    public const long TypedConfirmBytes = 5L << 30;

    /// <summary>한 번에 실행할 수 있는 작업 수(제안값). 넘으면 나눠서 실행하게 한다.</summary>
    public const int DefaultMaxActionsPerRun = 5000;

    public static bool NeedsTypedConfirmation(PlanSummary s) => s.Files > TypedConfirmFiles || s.Bytes > TypedConfirmBytes;

    public static PlanSummary From(IReadOnlyList<GroupPlan> plans, CleanupMode mode)
    {
        var actions = plans.SelectMany(p => p.Actions.Where(a => a.Action != FileAction.Keep)).ToList();
        var byFolder = actions
            .GroupBy(a => FolderKey(a.File.FullPath), StringComparer.OrdinalIgnoreCase)
            .Select(g => new FolderLine(g.Key, g.Count(), g.Sum(a => a.File.SizeBytes)))
            .OrderByDescending(l => l.Files).ThenByDescending(l => l.Bytes)
            .ToList();

        var warnings = byFolder.Where(l => l.Files >= 1000)
            .Select(l => $"한 폴더({l.Folder})에서 {l.Files:N0}개를 처리합니다. 프로그램이나 백업 폴더가 아닌지 확인하세요.")
            .ToList();
        if (mode == CleanupMode.RecycleBin)
            warnings.Add("휴지통은 Windows 설정에 따라 30일 뒤나 용량이 차면 자동으로 비워져 되돌릴 수 없게 됩니다.");

        return new PlanSummary(plans.Count, actions.Count, actions.Sum(a => a.File.SizeBytes), byFolder, warnings, mode);
    }

    /// <summary>F:\a\b\c\x.bin → F:\a\b. 더 얕으면 파일이 있는 폴더.</summary>
    private static string FolderKey(string path)
    {
        var folder = Path.GetDirectoryName(path) ?? path;
        var root = Path.GetPathRoot(folder) ?? string.Empty;
        var parts = folder[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 2 ? folder : Path.Combine(root, parts[0], parts[1]);
    }
}

/// <summary>동의하기 전에 계획을 파일로 남기고 다시 읽는다(fclones 보고서·rmlint JSON처럼 검토용).</summary>
public static class PlanExport
{
    private static readonly JsonSerializerOptions JsonOpt = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    public sealed record Line(string Path, string Action, string ContentHash, long SizeBytes, string? Destination);

    public static void Write(string path, IReadOnlyList<GroupPlan> plans)
    {
        var lines = plans.SelectMany(p => p.Actions
                .Where(a => a.Action != FileAction.Keep)
                .Select(a => new Line(a.File.FullPath, a.Action.ToString(), p.ContentHash, a.File.SizeBytes,
                    a.Action == FileAction.MoveToFolder ? a.Destination : null)))
            .ToList();
        File.WriteAllText(path, JsonSerializer.Serialize(lines, JsonOpt));
    }

    public static IReadOnlyList<Line> Read(string path) =>
        JsonSerializer.Deserialize<List<Line>>(File.ReadAllText(path), JsonOpt) ?? [];
}
