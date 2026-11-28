namespace DupeFinderPro.Application;

/// <summary>
/// 파일을 옮기거나 지우는 작업(중복 정리, 파일 분류, 폴더 감시)이 한 번에 하나만 돌게 하는 앱 전체의 문.
/// 동시에 돌면 정리가 남는 사본으로 센 파일을 분류가 옮겨 갈 수 있다. 문을 얻지 못한 작업은 기다린다(감시는 대기열처럼 동작).
/// </summary>
public sealed class OperationGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public bool IsBusy => _semaphore.CurrentCount == 0;

    public async Task<IDisposable> EnterAsync(CancellationToken ct = default)
    {
        await _semaphore.WaitAsync(ct);
        return new Releaser(_semaphore);
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
                semaphore.Release();
        }
    }
}
