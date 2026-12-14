using System.Text.RegularExpressions;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Domain.Models.Organize;
using DupeFinderPro.Infrastructure.FileSystem;

namespace DupeFinderPro.Infrastructure.Organize;

public sealed class ClassifyService : IClassifyService
{
    private readonly IOrganizeLogRepository _logRepo;
    private readonly IClassifyRecordRepository _recordRepo;
    private readonly IStagingStore _staging;
    private readonly FileVerifier _verifier = new();

    private static readonly string[] DatePatterns =
    [
        @"(?<!\d)((?:19|20)\d{2})(0[1-9]|1[0-2])(0[1-9]|[12]\d|3[01])(?!\d)",
        @"(?<!\d)((?:19|20)\d{2})[-._](0[1-9]|1[0-2])[-._](0[1-9]|[12]\d|3[01])(?!\d)"
    ];

    /// <param name="staging">덮어쓰기 전에 기존 파일을 옮겨 둘 보관함. 덮어쓰기로 파일을 영구 삭제하지 않는다.</param>
    public ClassifyService(IOrganizeLogRepository logRepo, IClassifyRecordRepository recordRepo, IStagingStore staging)
    {
        _logRepo = logRepo;
        _recordRepo = recordRepo;
        _staging = staging;
    }

    public Task<IReadOnlyList<ClassifyResult>> PreviewAsync(Scenario scenario, CancellationToken ct = default)
        => Task.Run(() => Preview(scenario, ct), ct);

    public Task<OrganizeRunResult> ExecuteAsync(IReadOnlyList<ClassifyResult> results, Scenario scenario,
        IProgress<int>? progress = null, CancellationToken ct = default, Func<bool>? stillAllowed = null)
        => Task.Run(() => Execute(results, scenario, progress, ct, stillAllowed), ct);

    public bool MatchesRule(FileInfo file, ClassifyRule rule)
    {
        if (rule.Conditions.Count == 0) return false;
        var evaluations = rule.Conditions.Select(c => Eval(file, c)).ToList();
        return rule.Logic == ConditionLogic.And ? evaluations.All(x => x) : evaluations.Any(x => x);
    }

    public string BuildTargetPath(FileInfo file, ClassifyRule rule, string baseTarget)
    {
        string baseDir = rule.DestinationMode switch
        {
            DestinationMode.Custom => rule.Destination,
            DestinationMode.Absolute => rule.Destination,
            _ => baseTarget
        };

        if (rule.DestinationMode == DestinationMode.Absolute)
            return Path.Combine(baseDir, file.Name);

        string path = rule.TargetPath;
        string nameNoExt = Path.GetFileNameWithoutExtension(file.Name);

        path = path.Replace("{ext}", file.Extension.TrimStart('.').ToUpper());

        if (TryExtractDate(nameNoExt, out int fy, out int fmo, out int fd))
        {
            string ys = fy.ToString(), ms = fmo.ToString("D2"), ds = fd.ToString("D2");
            path = path.Replace("{year}", ys).Replace("{년}", ys)
                       .Replace("{month}", ms).Replace("{day}", ds).Replace("{일}", ds);
            path = path.Replace("{monthname}", fmo + "월").Replace("{월}", fmo + "월");
        }
        else
        {
            var dt = file.LastWriteTime;
            path = path.Replace("{year}", dt.ToString("yyyy")).Replace("{년}", dt.ToString("yyyy"))
                       .Replace("{month}", dt.ToString("MM")).Replace("{day}", dt.ToString("dd")).Replace("{일}", dt.ToString("dd"));
            path = path.Replace("{monthname}", dt.Month + "월").Replace("{월}", dt.Month + "월");
        }

        var keyMatch = Regex.Match(nameNoExt, @"^([A-Za-z가-힣]+)");
        if (keyMatch.Success) path = path.Replace("{keyword}", keyMatch.Groups[1].Value);
        path = path.Replace("{size}", file.Length > 104857600 ? "대용량" : file.Length > 10485760 ? "중간" : "소용량");

        var result = Path.Combine(baseDir, path, file.Name);

        // 경로 이탈 방지: 대상이 기준 폴더 밖이면(..\ 등) 기준 폴더 바로 아래에 둔다. 폴더 경계로 비교한다.
        var normalizedResult = Path.GetFullPath(result);
        var normalizedBase = Path.GetFullPath(baseDir);
        if (!PathPolicy.IsUnder(normalizedResult, normalizedBase))
            return Path.Combine(normalizedBase, file.Name);

        return normalizedResult;
    }

    // ──────────────────────────────────────────────────────────────────────
    // Private helpers
    // ──────────────────────────────────────────────────────────────────────

    private IReadOnlyList<ClassifyResult> Preview(Scenario scenario, CancellationToken ct)
    {
        var results = new List<ClassifyResult>();
        var sources = scenario.SourceFolders.Where(Directory.Exists).ToList();
        if (sources.Count == 0)
            return results;

        // 정션·심볼릭 링크는 따라가지 않는다. 숨김·시스템 항목은 시나리오 설정을 따른다.
        var enumOpt = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = scenario.IncludeSubfolders,
            AttributesToSkip = FileAttributes.ReparsePoint |
                               (scenario.ExcludeSystemFiles ? FileAttributes.Hidden | FileAttributes.System : 0)
        };

        // 원본 폴더가 여럿이면 차례로 훑는다. 폴더가 겹쳐도 같은 파일은 한 번만 센다.
        var files = sources
            .SelectMany(src => Directory.EnumerateFiles(src, "*", enumOpt))
            .Where(file => !IsNestedOutput(file, scenario))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var policy = Policy(scenario);

        // 같은 일괄 안에서 두 파일이 같은 대상으로 가면, 덮어쓰기 모드여도 두 번째부터 이름을 바꾼다.
        // 그대로 두면 두 번째 파일이 방금 옮긴 첫 번째 파일을 덮어쓴다.
        var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            FileInfo fi;
            try
            {
                fi = new FileInfo(file);
                // 저장소·패키지·시스템 폴더 등 그 위치에 있어야 하는 파일은 고르지 않는다(중복 정리와 같은 규칙).
                if (policy.Classify(file, fi.Attributes).Class == PathClass.Excluded) continue;
            }
            catch (Exception ex) when (FileScanner.IsFileAccessError(ex))
            {
                results.Add(new ClassifyResult(Path.GetFileName(file), file, "", "", 0, $"읽을 수 없음: {ex.Message}"));
                continue;
            }

            foreach (var rule in scenario.Rules)
            {
                if (!MatchesRule(fi, rule)) continue;
                var ruleTarget = BuildTargetPath(fi, rule, scenario.TargetFolder);
                var target = ruleTarget;
                if (SamePath(file, target)) break;
                if (planned.Contains(target))
                    target = FreeName(target, planned);
                planned.Add(target);
                results.Add(Capture(fi, rule, target, ruleTarget, scenario, TargetProblem(target, scenario, policy), ct));
                break;
            }
        }

        return results;
    }

    // 미리보기와 폴더 감시 모두 최초로 확인한 파일에만 작업을 적용한다.
    internal static ClassifyResult Capture(FileInfo file, ClassifyRule rule, string target, string ruleTarget,
        Scenario scenario, string? problem, CancellationToken ct)
    {
        var result = new ClassifyResult(file.Name, file.FullName, target, rule.RuleName, 0, problem);
        try
        {
            result = result with { FileSize = file.Length };
            if (problem is not null) return result;
            var verifier = new FileVerifier();
            FileProof Read(string path)
            {
                using var handle = verifier.TryOpenLocked(path, allowDelete: false);
                if (handle?.Identity is not { } id) throw new IOException("파일을 확인할 수 없습니다.");
                return new FileProof(id, handle.ComputeHash(ct));
            }
            return result with
            {
                SourceProof = Read(file.FullName),
                RuleTarget = ruleTarget,
                OverwriteProof = scenario.ConflictMode == ConflictMode.Overwrite && File.Exists(target) ? Read(target) : null
            };
        }
        catch (Exception ex) when (FileScanner.IsFileAccessError(ex)) { return result with { Problem = ex.Message }; }
    }

    private OrganizeRunResult Execute(IReadOnlyList<ClassifyResult> results, Scenario scenario,
        IProgress<int>? progress, CancellationToken ct, Func<bool>? stillAllowed)
    {
        int count = 0;
        var failures = new List<OrganizeFailure>();
        var policy = Policy(scenario);
        var batchId = Guid.NewGuid();
        var logs = new List<OrganizeLogEntry>();
        var movedFrom = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fileMoves = new List<FileMove>();
        var movedTo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int processed = 0;
        bool canceled = false, historySaved = true;
        try
        {
            for (; processed < results.Count; processed++)
            {
                var r = results[processed];
                ct.ThrowIfCancellationRequested();
                // 미리보기를 거치지 않은 결과(폴더 감시)도 같은 규칙으로 다시 확인한다.
                var problem = r.Problem ?? SourceProblem(r.SourcePath, scenario, policy) ?? TargetProblem(r.TargetPath, scenario, policy);
                if (problem is not null)
                {
                    failures.Add(new OrganizeFailure(r.SourcePath, problem));
                    continue;
                }
                try
                {
                    if (SamePath(r.SourcePath, r.TargetPath)) continue;
                    if (!File.Exists(r.SourcePath)) throw new IOException("미리 본 파일이 없습니다.");

                    var dir = Path.GetDirectoryName(r.TargetPath);
                    if (dir == null) continue;

                    // 이번 실행에서 옮겨 놓은 파일은 덮어쓰지 않는다(이름 바꾸기).
                    var mode = movedTo.Contains(r.TargetPath) ? ConflictMode.Rename : scenario.ConflictMode;
                    string finalTarget = ResolveConflict(r.TargetPath, mode);
                    if (string.IsNullOrEmpty(finalTarget)) continue;

                    // 원본을 잠근 상태에서 지문을 만들고, 이동한 뒤에는 대상 볼륨의 ID를 기록한다.
                    using var source = _verifier.TryOpenLocked(r.SourcePath, allowDelete: true);
                    if (source?.Identity is not { } sourceId)
                        throw new IOException("원본 파일을 열거나 식별할 수 없습니다.");
                    if (File.Exists(finalTarget) && _verifier.IdentityOf(finalTarget) == sourceId) continue;
                    var info = new FileInfo(r.SourcePath);
                    var rule = scenario.Rules.FirstOrDefault(candidate => MatchesRule(info, candidate));
                    if (r.SourceProof?.Identity != sourceId || r.FileSize != info.Length || rule is null ||
                        rule.RuleName != r.RuleName || r.RuleTarget is null ||
                        !SamePath(BuildTargetPath(info, rule, scenario.TargetFolder), r.RuleTarget))
                        throw new IOException("파일 또는 분류 조건이 바뀌었습니다. 다시 미리보세요.");
                    var hash = source.ComputeHash(ct);
                    ct.ThrowIfCancellationRequested();
                    if (hash != r.SourceProof.Hash || _verifier.IdentityOf(r.SourcePath) != sourceId)
                        throw new IOException("미리 본 원본 파일이 변경되었습니다.");
                    if (stillAllowed?.Invoke() == false)
                    {
                        failures.Add(new OrganizeFailure(r.SourcePath, "설정이 바뀌어 실행을 중단했습니다."));
                        break;
                    }
                    Directory.CreateDirectory(dir);
                    MoveWithRollback(r, sourceId, finalTarget, mode, batchId, logs, stillAllowed, ct);
                    movedTo.Add(finalTarget);
                    count++;
                    movedFrom.Add(Path.GetDirectoryName(r.SourcePath) ?? "");

                    logs.Add(new OrganizeLogEntry(batchId, DateTime.Now, Path.GetFileName(finalTarget), r.SourcePath, finalTarget, "이동",
                        _verifier.IdentityOf(finalTarget), hash));
                    fileMoves.Add(new FileMove(r.SourcePath, finalTarget, r.FileName, r.RuleName));
                    progress?.Report(count);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                {
                    failures.Add(new OrganizeFailure(r.SourcePath, ex.Message));
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            canceled = true;
        }
        finally
        {
            // 취소 후에도 이미 완료한 이동은 되돌릴 수 있어야 한다.
            if (logs.Count > 0 && !_logRepo.AddRange(logs))
            {
                historySaved = false;
                failures.Add(new OrganizeFailure("", "이동 기록을 저장하지 못해 자동으로 되돌릴 수 없습니다."));
            }

            if (count > 0)
            {
                long totalBytes = fileMoves.Select(f =>
                {
                    try { return new FileInfo(f.NewPath).Length; } catch { return 0L; }
                }).Sum();

                if (!_recordRepo.Add(new ClassifyRecord(Guid.NewGuid(), DateTime.Now, scenario.Name,
                    scenario.SourceFolder, scenario.TargetFolder, count, totalBytes, fileMoves)))
                    failures.Add(new OrganizeFailure("", "정리 통계를 저장하지 못했습니다."));
            }
        }

        if (canceled) throw new OrganizeCanceledException(count, results.Count - processed, historySaved, ct);

        if (scenario.CleanupEmptyFolders && scenario.IncludeSubfolders)
        {
            foreach (var folder in movedFrom.Where(f => !string.IsNullOrEmpty(f)).OrderByDescending(f => f.Length))
            {
                try { DeleteIfEmpty(folder, scenario, policy); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failures.Add(new OrganizeFailure(folder, $"빈 폴더를 지우지 못함: {ex.Message}"));
                }
            }
        }

        return new OrganizeRunResult(count, failures);
    }

    private void MoveWithRollback(ClassifyResult result, FileIdentity sourceId, string target, ConflictMode mode,
        Guid batchId, List<OrganizeLogEntry> logs, Func<bool>? stillAllowed, CancellationToken ct)
    {
        string? staged = null;
        var proof = result.OverwriteProof;
        if (mode == ConflictMode.Overwrite && File.Exists(target))
        {
            using var old = _verifier.TryOpenLocked(target, allowDelete: true);
            if (proof is null || old?.Identity != proof.Identity)
                throw new IOException("미리보기 후 대상 파일이 생기거나 교체되었습니다.");
            // 보관함은 이동 전에 전달받은 해시와 기존 파일 내용을 대조한다.
            staged = _staging.StageAsync(target, new FileInfo(target).Length, proof.Hash, batchId, ct: ct)
                .GetAwaiter().GetResult() ?? throw new IOException("대상 파일을 보관하지 못했습니다.");
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            if (staged is not null && stillAllowed?.Invoke() == false)
                throw new IOException("자동 실행 설정이 바뀌었습니다.");
            if (_verifier.IdentityOf(result.SourcePath) != sourceId)
                throw new IOException("원본 파일이 교체되었습니다.");
            File.Move(result.SourcePath, target);
        }
        catch (Exception ex) when (staged is not null)
        {
            bool restored;
            try { restored = _staging.RollbackAsync(batchId, staged, target, proof!.Hash).GetAwaiter().GetResult(); }
            catch (Exception error) when (FileScanner.IsFileAccessError(error)) { restored = false; }
            if (restored) throw;
            logs.Add(new OrganizeLogEntry(batchId, DateTime.Now, Path.GetFileName(target), target, staged, "복구 보류"));
            throw new IOException($"이동 실패 후 기존 파일 복구를 보류했습니다. 보관 위치 {staged}", ex);
        }

        if (staged is not null)
            logs.Add(new OrganizeLogEntry(batchId, DateTime.Now, Path.GetFileName(target), target, staged, "덮어쓰기 전 보관함으로 옮김"));
    }

    /// <summary>대상 폴더에 없고 이번 계획에도 없는 이름(name_1.ext, name_2.ext …).</summary>
    private static string FreeName(string target, ISet<string> planned)
    {
        string dir = Path.GetDirectoryName(target) ?? "";
        string name = Path.GetFileNameWithoutExtension(target);
        string ext = Path.GetExtension(target);
        int i = 1;
        string result;
        do { result = Path.Combine(dir, $"{name}_{i++}{ext}"); } while (File.Exists(result) || planned.Contains(result));
        return result;
    }

    private static PathPolicy Policy(Scenario scenario) =>
        new(new PathPolicyOptions([], scenario.ExcludeSystemFiles), FileIdentityReader.TryGet);

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    internal static bool IsNestedOutput(string file, Scenario scenario) =>
        PathPolicy.IsUnder(file, scenario.TargetFolder) &&
        scenario.SourceFolders.Any(src => PathPolicy.IsUnder(scenario.TargetFolder, src));

    private static string? SourceProblem(string source, Scenario scenario, PathPolicy policy)
    {
        try
        {
            var parent = Path.GetDirectoryName(source);
            if (parent is null || !scenario.SourceFolders.Any(src =>
                    scenario.IncludeSubfolders ? PathPolicy.IsUnder(parent, src) : SamePath(parent, src)))
                return "선택한 원본 폴더 범위 밖입니다.";
            if (IsNestedOutput(source, scenario)) return "이미 정리된 대상 폴더 안의 파일입니다.";
            return policy.Classify(source, File.GetAttributes(source)) is { Class: PathClass.Excluded } v
                ? $"{v.Reason}의 파일이라 옮기지 않음"
                : null;
        }
        catch (Exception ex) when (FileScanner.IsFileAccessError(ex))
        {
            return null; // 없는 파일은 아래에서 건너뛴다.
        }
    }

    /// <summary>목적지가 보호 폴더 안이거나, 대상 폴더 밖에서 원본 폴더 안을 가리키면(절대·사용자 지정 목적지) 옮기지 않는다.</summary>
    private static string? TargetProblem(string target, Scenario scenario, PathPolicy policy)
    {
        var folder = Path.GetDirectoryName(target);
        if (string.IsNullOrEmpty(folder))
            return "목적지가 올바르지 않음";
        if (policy.ClassifyFolder(folder) is { Class: PathClass.Excluded } v)
            return $"목적지가 {v.Reason} 안이라 옮기지 않음";
        if (scenario.SourceFolders.Any(src => PathPolicy.IsUnder(folder, src)) && !PathPolicy.IsUnder(folder, scenario.TargetFolder))
            return "목적지가 원본 폴더 안이라 옮기지 않음";
        return null;
    }

    private static string ResolveConflict(string targetPath, ConflictMode mode)
    {
        if (!File.Exists(targetPath)) return targetPath;
        if (mode == ConflictMode.Overwrite) return targetPath;
        if (mode == ConflictMode.Skip) return "";

        string dir = Path.GetDirectoryName(targetPath) ?? "";
        string name = Path.GetFileNameWithoutExtension(targetPath);
        string ext = Path.GetExtension(targetPath);
        int i = 1;
        string result;
        do { result = Path.Combine(dir, $"{name}_{i++}{ext}"); } while (File.Exists(result));
        return result;
    }

    // 이번 작업으로 파일이 빠진 부모만 확인한다. 원본 루트와 다른 하위 트리는 건드리지 않는다.
    private static void DeleteIfEmpty(string path, Scenario scenario, PathPolicy policy)
    {
        if (!Directory.Exists(path) || scenario.SourceFolders.Any(src => SamePath(path, src)) ||
            !scenario.SourceFolders.Any(src => PathPolicy.IsUnder(path, src)) ||
            policy.ClassifyFolder(path).Class == PathClass.Excluded)
            return;
        for (var dir = new DirectoryInfo(path); dir is not null; dir = dir.Parent)
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        if (!Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path, recursive: false);
    }

    private static bool Eval(FileInfo f, FileCondition c) => c.Type switch
    {
        ConditionType.Extension => EvalExt(f, c),
        ConditionType.Keyword   => EvalKey(f, c),
        ConditionType.Size      => EvalSize(f, c),
        ConditionType.Date      => EvalDate(f, c),
        _                       => false
    };

    private static bool EvalExt(FileInfo f, FileCondition c)
    {
        var ext = f.Extension.ToLowerInvariant();
        var exts = c.Value.ToLowerInvariant().Split(',').Select(e => e.Trim()).ToList();
        return c.Operator switch
        {
            ConditionOperator.Equals or ConditionOperator.Contains
                => exts.Any(e => ext == e || ext == "." + e.TrimStart('.')),
            ConditionOperator.NotEquals or ConditionOperator.DoesNotContain
                => !exts.Any(e => ext == e || ext == "." + e.TrimStart('.')),
            _ => false
        };
    }

    private static bool EvalKey(FileInfo f, FileCondition c)
    {
        var name = Path.GetFileNameWithoutExtension(f.Name);
        return c.Operator switch
        {
            ConditionOperator.Contains      => name.Contains(c.Value, StringComparison.OrdinalIgnoreCase),
            ConditionOperator.DoesNotContain => !name.Contains(c.Value, StringComparison.OrdinalIgnoreCase),
            ConditionOperator.StartsWith    => name.StartsWith(c.Value, StringComparison.OrdinalIgnoreCase),
            ConditionOperator.EndsWith      => name.EndsWith(c.Value, StringComparison.OrdinalIgnoreCase),
            ConditionOperator.Equals        => name.Equals(c.Value, StringComparison.OrdinalIgnoreCase),
            ConditionOperator.Regex         => SafeRegex(name, c.Value),
            _ => false
        };
    }

    private static bool SafeRegex(string input, string pattern)
    {
        try { return Regex.IsMatch(input, pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100)); }
        catch { return false; }
    }

    private static bool EvalSize(FileInfo f, FileCondition c)
    {
        if (!double.TryParse(c.Value, out double threshold)) return false;
        double size = c.Unit switch
        {
            SizeUnit.KB => f.Length / 1024.0,
            SizeUnit.MB => f.Length / 1048576.0,
            SizeUnit.GB => f.Length / 1073741824.0,
            _           => f.Length
        };
        return c.Operator switch
        {
            ConditionOperator.GreaterThan => size > threshold,
            ConditionOperator.LessThan    => size < threshold,
            ConditionOperator.Equals      => Math.Abs(size - threshold) < 0.01,
            _ => false
        };
    }

    private static bool EvalDate(FileInfo f, FileCondition c)
    {
        var name = Path.GetFileNameWithoutExtension(f.Name);
        if (!TryExtractDate(name, out int year, out int month, out _)) return false;
        return c.Operator switch
        {
            ConditionOperator.Year  => year.ToString() == c.Value,
            ConditionOperator.Month => month.ToString() == c.Value || month.ToString("D2") == c.Value,
            _ => false
        };
    }

    private static bool TryExtractDate(string name, out int year, out int month, out int day)
    {
        year = month = day = 0;
        foreach (var pattern in DatePatterns)
        {
            var m = Regex.Match(name, pattern);
            if (!m.Success) continue;
            int y = int.Parse(m.Groups[1].Value);
            int mo = int.Parse(m.Groups[2].Value);
            int d = int.Parse(m.Groups[3].Value);
            try { _ = new DateTime(y, mo, d); }
            catch { continue; }
            year = y; month = mo; day = d;
            return true;
        }
        return false;
    }
}
