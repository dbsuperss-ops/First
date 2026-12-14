using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Application;

/// <param name="UserExcludedFolders">사용자가 지정한 제외 폴더. 그 폴더와 하위만 뺀다(C:\Data를 빼도 C:\Database는 남는다).</param>
/// <param name="ExcludeHiddenAndSystem">숨김·시스템 속성 파일과, 그런 속성의 폴더 안 파일을 뺀다("시스템 파일 제외").</param>
/// <param name="IncludeRiskyFolders">위험 폴더(패키지·빌드 출력·점 폴더·백업·설치된 프로그램)도 검사에 넣는다. 기본은 뺀다.</param>
/// <param name="ReferenceFolders">기준 폴더. 그 안의 파일은 비교만 하고 처리하지 않는다(dupeGuru·Czkawka의 Reference).</param>
public sealed record PathPolicyOptions(
    IReadOnlyList<string> UserExcludedFolders,
    bool ExcludeHiddenAndSystem,
    bool IncludeRiskyFolders = false,
    IReadOnlyList<string>? ReferenceFolders = null);

/// <summary>
/// 파일을 검사에 넣을지 정하는 경로 규칙. 사본이 있어도 그 위치에 있어야 하는 파일(프로그램·저장소·백업)은 빼야 한다.
/// 2026-11-26 실측: 이런 위치의 사본 2만여 개가 지워져 저장소·빌드·백업이 깨졌다.
/// 폴더 판정은 폴더마다 한 번만 하고, 상위 폴더가 빠지면 하위도 같은 이유로 빠진다.
/// </summary>
public sealed class PathPolicy
{
    public const string RecycleReason = "휴지통·시스템 볼륨 정보";
    public const string QuarantineReason = "격리 폴더";
    public const string SystemReason = "Windows·프로그램 폴더";
    public const string RepositoryReason = "Git 저장소";
    public const string PackageReason = "패키지·도구 폴더";
    public const string BuildReason = "빌드 출력 폴더";
    public const string DotFolderReason = "점(.) 폴더";
    public const string BackupReason = "백업 폴더";
    public const string InstalledAppReason = "설치된 프로그램 폴더";
    public const string UserExcludedReason = "제외 폴더";
    public const string HiddenReason = "숨김·시스템 파일";

    private static readonly HashSet<string> RecycleNames = Names("$RECYCLE.BIN", "System Volume Information");
    private const string StagingFolderName = ".DupeFinderPro-Staging";

    // "시스템 파일 제외"와 무관하게 뺀다. 이전에는 그 체크박스 하나로 모두 꺼졌다.
    private static readonly HashSet<string> SystemNames = Names(
        "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "AppData");

    private static readonly HashSet<string> PackageNames = Names(
        "node_modules", "venv", "site-packages", "__pycache__", "vendor");

    private static readonly HashSet<string> BuildNames = Names(
        "bin", "obj", "dist", "build", "out", "target", "Release", "Debug");

    // 임시로 두는 곳. 이런 곳의 사본만 남기면 폴더를 정리할 때 마지막 사본도 사라진다.
    private static readonly HashSet<string> DisposableNames = Names("scratch", "tmp", "temp", "Downloads");
    private static readonly string TempFolder = Normalize(Path.GetTempPath());

    private static readonly string QuarantineDefault = Normalize(QuarantineFolder.DefaultPath);

    private readonly PathPolicyOptions _options;
    private readonly Func<string, FileIdentity?> _identityOf;
    private readonly HashSet<string> _excludedPaths;
    private readonly HashSet<FileIdentity> _excludedIds;
    private readonly HashSet<string> _referencePaths;
    private readonly HashSet<FileIdentity> _referenceIds;
    private readonly Dictionary<string, PathVerdict> _folders = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="identityOf">폴더의 실제 ID. 정션·매핑 드라이브로 가리킨 제외·기준 폴더도 같은 폴더로 알아보는 데 쓴다.</param>
    public PathPolicy(PathPolicyOptions options, Func<string, FileIdentity?> identityOf)
    {
        _options = options;
        _identityOf = identityOf;
        (_excludedPaths, _excludedIds) = Folders(options.UserExcludedFolders, identityOf);
        (_referencePaths, _referenceIds) = Folders(options.ReferenceFolders ?? [], identityOf);
    }

    /// <summary>child가 parent 자신이거나 그 하위인지(폴더 경계로 비교: C:\T 기준에 C:\T2는 아니다).</summary>
    public static bool IsUnder(string child, string parent)
    {
        var c = Normalize(child);
        var p = Normalize(parent);
        return string.Equals(c, p, StringComparison.OrdinalIgnoreCase) ||
               c.StartsWith(p.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>검색 폴더가 모두 기준 폴더 안에 있으면 처리할 수 있는 파일이 없다. 그런 검사는 시작하지 않는다.</summary>
    public static bool AllInsideReference(IReadOnlyList<string> searchFolders, IReadOnlyList<string> referenceFolders)
    {
        var references = referenceFolders.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return searchFolders.All(folder => references.Any(r => IsUnder(folder, r)));
    }

    /// <summary>파일의 분류. 폴더 규칙이 먼저이고, 그다음 파일 자체의 숨김·시스템 속성을 본다(기준·임시 폴더 안이어도 뺀다).</summary>
    public PathVerdict Classify(string filePath, FileAttributes attributes)
    {
        var folder = Path.GetDirectoryName(filePath);
        var verdict = folder is null ? PathVerdict.Normal : ClassifyFolder(folder);
        if (verdict.Class == PathClass.Excluded)
            return verdict;
        if (_options.ExcludeHiddenAndSystem && (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
            return PathVerdict.Excluded(HiddenReason);
        return verdict;
    }

    /// <summary>
    /// 폴더의 분류. 상위 폴더가 빠지면 같은 이유로 빠진다. 기준·임시 폴더 아래의 폴더는, 그 폴더 자체에 다른 분류가 없으면 상위와 같다.
    /// </summary>
    public PathVerdict ClassifyFolder(string folder)
    {
        folder = Normalize(folder);
        if (_folders.TryGetValue(folder, out var cached))
            return cached;

        var parent = Path.GetDirectoryName(folder);
        var parentVerdict = parent is null ? PathVerdict.Normal : ClassifyFolder(parent);
        var own = parentVerdict.Class == PathClass.Excluded ? parentVerdict : OwnVerdict(folder);
        var verdict = own.Class == PathClass.Normal && parentVerdict.Class is PathClass.Reference or PathClass.Disposable ? parentVerdict : own;
        _folders[folder] = verdict;
        return verdict;
    }

    private PathVerdict OwnVerdict(string folder)
    {
        if (IsRoot(folder))
            return PathVerdict.Normal;

        var name = Path.GetFileName(folder);
        if (RecycleNames.Contains(name))
            return PathVerdict.Excluded(RecycleReason);
        if (string.Equals(folder, QuarantineDefault, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, StagingFolderName, StringComparison.OrdinalIgnoreCase) ||
            File.Exists(Path.Combine(folder, QuarantineFolder.MarkerFileName)))
            return PathVerdict.Excluded(QuarantineReason);
        if (SystemNames.Contains(name))
            return PathVerdict.Excluded(SystemReason);

        var git = Path.Combine(folder, ".git");
        if (Directory.Exists(git) || File.Exists(git))
            return PathVerdict.Excluded(RepositoryReason);

        if (!_options.IncludeRiskyFolders && RiskyReason(folder, name) is { } risky)
            return PathVerdict.Excluded(risky);

        if (_excludedPaths.Contains(folder) ||
            (_excludedIds.Count > 0 && _identityOf(folder) is { } id && _excludedIds.Contains(id)))
            return PathVerdict.Excluded(UserExcludedReason);

        if (_referencePaths.Contains(folder) ||
            (_referenceIds.Count > 0 && _identityOf(folder) is { } refId && _referenceIds.Contains(refId)))
            return PathVerdict.Reference;

        if (DisposableNames.Contains(name) || string.Equals(folder, TempFolder, StringComparison.OrdinalIgnoreCase))
            return PathVerdict.Disposable;

        if (_options.ExcludeHiddenAndSystem && IsHiddenOrSystem(folder))
            return PathVerdict.Excluded(HiddenReason);

        return PathVerdict.Normal;
    }

    private static string? RiskyReason(string folder, string name)
    {
        if (PackageNames.Contains(name))
            return PackageReason;
        if (BuildNames.Contains(name))
            return BuildReason;
        // .git·.venv·.next·.nuget·.cargo·.rustup·.claude 등. Windows에서는 숨김 속성이 없어 속성 검사에 걸리지 않는다.
        if (name.StartsWith('.'))
            return DotFolderReason;
        if (name.Contains("backup", StringComparison.OrdinalIgnoreCase) || name.Contains("백업") ||
            string.Equals(name, "FileHistory", StringComparison.OrdinalIgnoreCase))
            return BackupReason;
        if (HasFiles(folder, "*.exe") && HasFiles(folder, "*.dll"))
            return InstalledAppReason;
        return null;
    }

    private static bool HasFiles(string folder, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(folder, pattern, new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsHiddenOrSystem(string folder)
    {
        try
        {
            return (File.GetAttributes(folder) & (FileAttributes.Hidden | FileAttributes.System)) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsRoot(string folder) =>
        string.Equals(Normalize(Path.GetPathRoot(folder) ?? folder), folder, StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string folder)
    {
        try
        {
            folder = Path.GetFullPath(folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
        }
        var trimmed = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        // "C:"는 현재 폴더를 뜻하므로 드라이브 루트는 구분자를 남긴다.
        return trimmed.Length == 2 && trimmed[1] == ':' ? trimmed + Path.DirectorySeparatorChar : trimmed;
    }

    private static (HashSet<string> Paths, HashSet<FileIdentity> Ids) Folders(
        IReadOnlyList<string> folders, Func<string, FileIdentity?> identityOf)
    {
        var paths = folders.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Normalize).ToList();
        return (new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase), paths.Select(identityOf).OfType<FileIdentity>().ToHashSet());
    }

    private static HashSet<string> Names(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);
}
