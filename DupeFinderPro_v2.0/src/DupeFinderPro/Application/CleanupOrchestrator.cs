using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Application;

/// <summary>
/// 동의한 <see cref="GroupPlan"/>을 실행한다. 모든 삭제·이동·격리는 여기를 지난다.
/// 최우선 규칙: 어떤 조작을 해도 그룹의 마지막 사본은 사라지지 않는다.
/// </summary>
public sealed class CleanupOrchestrator
{
    public const string LastCopyMessage = "남는 사본이 없어 삭제하지 않음";
    public const string UnknownIdentityMessage = "같은 파일인지 확인할 수 없어 삭제하지 않음";
    public const string ChangedMessage = "내용이 검사 때와 달라 삭제하지 않음";
    public const string NotRecyclableMessage = "휴지통에 넣을 수 없는 위치라 삭제하지 않음 (격리는 가능)";
    public const string ReferenceMessage = "기준 폴더의 파일이라 처리하지 않음";

    private readonly IFileOperationService _fileOp;
    private readonly IFileVerifier _verifier;
    private readonly ICleanupLog _log;
    private readonly IStagingStore _staging;

    /// <summary>중복 정리·파일 분류·폴더 감시가 한 번에 하나만 돌게 하는 문. 화면이 일괄·파일별 실행 동안 잡는다.</summary>
    public OperationGate Gate { get; }

    public CleanupOrchestrator(IFileOperationService fileOp, IFileVerifier verifier, ICleanupLog log, IStagingStore staging,
        OperationGate? gate = null)
    {
        _fileOp = fileOp;
        _verifier = verifier;
        _log = log;
        _staging = staging;
        Gate = gate ?? new OperationGate();
    }

    /// <summary>
    /// 실행하기 전에 동의한 계획들을 한 배치로 저장하고 배치 ID를 돌려준다. 앱이 중간에 꺼져도 무엇을 하려 했는지 남는다.
    /// 저장하지 못하면 예외가 나고, 호출부는 실행하지 않는다.
    /// </summary>
    public IReadOnlyList<GroupPlan> BeginBatch(IReadOnlyList<GroupPlan> plans)
    {
        var batchId = Guid.NewGuid();
        var stamped = plans.Select(p => p with { BatchId = batchId }).ToList();
        _log.BeginBatch(batchId, stamped);
        return stamped;
    }

    /// <summary>계획만 있고 결과가 덜 기록된 배치.</summary>
    public IReadOnlyList<UnfinishedBatch> FindUnfinishedBatches() => _log.FindUnfinished();

    /// <summary>계획의 작업마다 결과를 하나씩 돌려주고 작업 기록에 남긴다. 취소되면 남은 작업은 "취소됨"이다.</summary>
    public async Task<IReadOnlyList<ActionResult>> ExecuteAsync(GroupPlan plan, CancellationToken ct = default)
    {
        var results = await RunAsync(plan, ct);
        return results
            .Select(r => Record(r, plan.Actions.FirstOrDefault(a => a.File == r.File)?.Action.ToString() ?? "Unknown", plan.ContentHash, plan.BatchId))
            .ToList();
    }

    /// <summary>
    /// 옮겼던 파일(이동·격리)을 원래 경로로 되돌린다. 사본을 지우지 않으므로 남는 사본 검사는 필요 없다.
    /// 원래 경로에 다른 파일이 있으면 덮어쓰지 않는다.
    /// </summary>
    public async Task<ActionResult> RestoreAsync(FileEntry original, string currentPath, string contentHash, CancellationToken ct = default)
    {
        ActionResult result;
        try
        {
            result = await _fileOp.MoveToPathAsync(currentPath, original.FullPath, ct)
                ? new(original, ActionOutcome.Succeeded, "되돌림", original.FullPath)
                : new(original, ActionOutcome.Skipped, "건너뜀: 옮긴 위치에 파일이 없음");
        }
        catch (OperationCanceledException)
        {
            result = new(original, ActionOutcome.Cancelled, "취소됨");
        }
        catch (Exception ex)
        {
            result = new(original, ActionOutcome.Failed, $"실패: {ex.Message}");
        }
        return Record(result, "Restore", contentHash, null);
    }

    /// <summary>작업 기록에 남긴다. 기록하지 못해도 이미 한 작업은 되돌리지 않고, 결과 문구에 알린다.</summary>
    private ActionResult Record(ActionResult result, string action, string contentHash, Guid? batchId)
    {
        try
        {
            _log.Record(new CleanupLogEntry(DateTime.Now, action, result.File.FullPath, result.NewPath, contentHash,
                result.Outcome.ToString(), result.Message, result.SurvivorPath,
                Schema: 2, BatchId: batchId is { } b && b != Guid.Empty ? b : null, SizeBytes: result.File.SizeBytes,
                SurvivorId: result.SurvivorId));
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return result with { Message = $"{result.Message} (작업 기록 실패: {ex.Message})" };
        }
    }

    private async Task<List<ActionResult>> RunAsync(GroupPlan plan, CancellationToken ct)
    {
        // 기준 폴더의 파일은 화면을 거치지 않고 들어와도 처리하지 않는다. 남는 사본 후보로는 그대로 쓴다.
        var results = Hold(plan.Actions.Where(a => a.Action != FileAction.Keep && a.File.Class == PathClass.Reference), ReferenceMessage).ToList();
        var pending = plan.Actions.Where(a => a.Action != FileAction.Keep && a.File.Class != PathClass.Reference).ToList();
        var candidates = plan.Candidates.Where(c => !pending.Any(a => SamePath(a.File, c))).ToList();

        // 1. 이동: 원래 위치에 사본을 남기지 않아도 된다. 옮긴 파일은 옮긴 위치에서 다시 확인될 때만 남는 사본이 된다.
        foreach (var move in pending.Where(a => a.Action == FileAction.MoveToFolder))
        {
            var result = await TransferAsync(move, plan, quarantine: false, ct);
            results.Add(result);
            candidates.Add(result.NewPath is { } moved ? move.File with { FullPath = moved } : move.File);
        }

        // 2. 삭제·격리: 이 작업 밖에, 검사 때와 내용이 같은 사본이 남아 있어야 한다.
        var removals = pending.Where(a => a.Action is FileAction.Delete or FileAction.Quarantine).ToList();
        if (removals.Count == 0)
            return results;

        var present = new List<PlannedAction>();
        var removalIds = new HashSet<FileIdentity>();
        foreach (var removal in removals)
        {
            if (!_verifier.Exists(removal.File.FullPath))
            {
                results.Add(new(removal.File, ActionOutcome.Skipped, "건너뜀: 파일이 없음"));
                continue;
            }
            using var probe = _verifier.TryOpenLocked(removal.File.FullPath, allowDelete: true);
            if (probe?.Identity is not { } id)
            {
                // 같은 실제 파일인지 모르면 남는 사본을 셀 수 없다. 이 그룹의 삭제·격리를 모두 보류한다.
                var reported = results.Select(r => r.File).ToHashSet();
                return [.. results, .. Hold(removals.Where(r => !reported.Contains(r.File)), UnknownIdentityMessage)];
            }
            removalIds.Add(id);
            present.Add(removal);
        }
        if (present.Count == 0)
            return results;

        ILockedFile? keeper;
        string? survivorPath;
        try
        {
            (keeper, survivorPath) = await FindSurvivorAsync(candidates, removalIds, plan.ContentHash, ct);
        }
        catch (OperationCanceledException)
        {
            return [.. results, .. present.Select(Cancelled)];
        }

        using (keeper)
        {
            if (keeper is null)
                return [.. results, .. Hold(present, LastCopyMessage)];

            // 남는 사본은 이 블록이 끝날 때까지 쓰기·삭제를 막은 채 열려 있다.
            foreach (var removal in present)
            {
                var result = ct.IsCancellationRequested
                    ? Cancelled(removal)
                    : removal.Action == FileAction.Delete
                        ? await DeleteAsync(removal, plan, ct)
                        : await TransferAsync(removal, plan, quarantine: true, ct);
                results.Add(result with { SurvivorPath = survivorPath, SurvivorId = keeper.Identity });
            }
        }

        return results;
    }

    /// <summary>
    /// 쓰기·삭제를 막은 채 열고, 지울 파일과 다른 실제 파일이며 내용이 검사 때와 같은 후보를 찾는다.
    /// 후보는 계획의 순서(남길 파일이 먼저)대로 본다.
    /// </summary>
    private async Task<(ILockedFile? Locked, string? Path)> FindSurvivorAsync(
        IEnumerable<FileEntry> candidates, IReadOnlySet<FileIdentity> removalIds, string contentHash, CancellationToken ct)
    {
        foreach (var candidate in candidates)
        {
            var locked = _verifier.TryOpenLocked(candidate.FullPath, allowDelete: false);
            if (locked is null)
                continue;
            try
            {
                if (locked.Identity is { } id && !removalIds.Contains(id) &&
                    await Task.Run(() => locked.ComputeHash(ct), ct) == contentHash)
                    return (locked, candidate.FullPath);
            }
            catch
            {
                locked.Dispose();
                throw;
            }
            locked.Dispose();
        }
        return (null, null);
    }

    private async Task<ActionResult> DeleteAsync(PlannedAction removal, GroupPlan plan, CancellationToken ct)
    {
        var path = removal.File.FullPath;
        var contentHash = plan.ContentHash;
        // 대상도 쓰기를 막은 채 열고, 그 핸들로 내용을 확인한 뒤 연 채로 지운다. 확인한 파일과 지운 파일이 같아진다.
        using var target = _verifier.TryOpenLocked(path, allowDelete: true);
        if (target is null)
            return _verifier.Exists(path)
                ? new(removal.File, ActionOutcome.Held, "파일을 열 수 없어 삭제하지 않음")
                : new(removal.File, ActionOutcome.Skipped, "건너뜀: 파일이 없음");

        try
        {
            if (await Task.Run(() => target.ComputeHash(ct), ct) != contentHash)
                return new(removal.File, ActionOutcome.Held, ChangedMessage);

            if (plan.Mode == CleanupMode.Staging)
            {
                // 확인한 핸들(쓰기 막음, 삭제·이름 바꾸기 허용)을 연 채로 옮긴다. 옮긴 파일은 보관함에서 되돌릴 수 있다.
                var staged = await _staging.StageAsync(path, removal.File.SizeBytes, contentHash, plan.BatchId, ct: ct);
                return staged is null
                    ? new(removal.File, ActionOutcome.Skipped, "건너뜀: 파일이 없음")
                    : new(removal.File, ActionOutcome.Succeeded, "보관함으로 옮김", staged);
            }

            switch (await _fileOp.MoveToRecycleBinAsync(path, ct))
            {
                case RecycleOutcome.Missing:
                    return new(removal.File, ActionOutcome.Skipped, "건너뜀: 파일이 없음");
                case RecycleOutcome.NotRecyclable:
                    // 휴지통에 넣을 수 없으면 영구 삭제하지 않는다. 격리는 사용자가 따로 고른다.
                    return new(removal.File, ActionOutcome.Held, NotRecyclableMessage);
            }
        }
        catch (OperationCanceledException)
        {
            return new(removal.File, ActionOutcome.Cancelled, ct.IsCancellationRequested ? "취소됨" : "중단됨");
        }
        catch (Exception ex)
        {
            return new(removal.File, ActionOutcome.Failed, $"실패: {ex.Message}");
        }

        var now = target.CurrentPath();
        return now is not null && now.Contains(@"\$RECYCLE.BIN\", StringComparison.OrdinalIgnoreCase)
            ? new(removal.File, ActionOutcome.Succeeded, "완료")
            : new(removal.File, ActionOutcome.Succeeded, "완료 (휴지통에서 찾지 못함: 영구 삭제되었을 수 있음)");
    }

    private async Task<ActionResult> TransferAsync(PlannedAction action, GroupPlan plan, bool quarantine, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return Cancelled(action);

        var folder = quarantine ? plan.QuarantineFolder : action.Destination;
        if (DestinationProblem(action.File.FullPath, folder, quarantine ? null : plan.QuarantineFolder) is { } problem)
            return new(action.File, ActionOutcome.Failed, $"실패: {problem}");

        try
        {
            var newPath = await _fileOp.TransferAsync(action.File.FullPath, Path.GetFullPath(folder), quarantine, ct);
            return newPath is null
                ? new(action.File, ActionOutcome.Skipped, "건너뜀: 파일이 없음")
                : new(action.File, ActionOutcome.Succeeded, "완료", newPath);
        }
        catch (OperationCanceledException)
        {
            return new(action.File, ActionOutcome.Cancelled, ct.IsCancellationRequested ? "취소됨" : "중단됨");
        }
        catch (Exception ex)
        {
            return new(action.File, ActionOutcome.Failed, $"실패: {ex.Message}");
        }
    }

    private string? DestinationProblem(string filePath, string folder, string? quarantineFolder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return "옮길 폴더가 지정되지 않음";
        try
        {
            // 원본과 같은 폴더로 옮기면 이름만 바뀌고 중복은 그대로다.
            if (SameFolder(folder, Path.GetDirectoryName(filePath)!))
                return "원본과 같은 폴더로는 옮기지 않음";
            // 격리 폴더의 파일은 검사에서 빠지므로, 이동 목적지로 쓰면 이동한 파일이 보이지 않게 된다.
            if (!string.IsNullOrWhiteSpace(quarantineFolder) && SameFolder(folder, quarantineFolder))
                return "이동 폴더가 격리 폴더와 같음";
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"폴더 경로가 올바르지 않음 ({ex.Message})";
        }
    }

    /// <summary>경로 문자열이 같거나, 둘 다 있는 폴더이고 실제 ID가 같다(정션·매핑 드라이브·UNC로 가리킨 같은 폴더).</summary>
    private bool SameFolder(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase) ||
        (_verifier.IdentityOf(a) is { } idA && _verifier.IdentityOf(b) is { } idB && idA == idB);

    private static string Normalize(string folder) =>
        Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool SamePath(FileEntry a, FileEntry b) =>
        string.Equals(a.FullPath, b.FullPath, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<ActionResult> Hold(IEnumerable<PlannedAction> actions, string reason) =>
        actions.Select(a => new ActionResult(a.File, ActionOutcome.Held, reason));

    private static ActionResult Cancelled(PlannedAction action) =>
        new(action.File, ActionOutcome.Cancelled, "취소됨");
}
