using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Infrastructure.FileSystem;

namespace DupeFinderPro.Application;

/// <summary>대상과 별개의 실제 사본을 스캔 해시와 비교하고, 작업 완료까지 두 핸들을 유지한다.</summary>
public sealed class DuplicateRemovalGuard(IFileVerifier? verifier = null)
{
    private readonly IFileVerifier _verifier = verifier ?? new FileVerifier();

    public async Task<IDisposable?> TryLockAsync(string targetPath, IEnumerable<string> survivorPaths,
        string scanHash, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(scanHash)) return null;
        var target = _verifier.TryOpenLocked(targetPath, allowDelete: true);
        if (target is null) return null;
        var keepTarget = false;
        try
        {
            if (target.Identity is not { } targetId ||
                !string.Equals(await Task.Run(() => target.ComputeHash(ct), ct), scanHash, StringComparison.OrdinalIgnoreCase))
                return null;
            foreach (var path in survivorPaths)
            {
                ct.ThrowIfCancellationRequested();
                var keeper = _verifier.TryOpenLocked(path, allowDelete: false);
                if (keeper is null) continue;
                var keepHandle = false;
                try
                {
                    if (keeper.Identity is { } id && id != targetId &&
                        string.Equals(await Task.Run(() => keeper.ComputeHash(ct), ct), scanHash, StringComparison.OrdinalIgnoreCase))
                    {
                        var lease = new Lease(target, keeper);
                        keepHandle = true;
                        keepTarget = true;
                        return lease;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                finally { if (!keepHandle) keeper.Dispose(); }
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        finally { if (!keepTarget) target.Dispose(); }
    }

    private sealed class Lease(ILockedFile target, ILockedFile keeper) : IDisposable
    {
        public void Dispose() { target.Dispose(); keeper.Dispose(); }
    }
}
