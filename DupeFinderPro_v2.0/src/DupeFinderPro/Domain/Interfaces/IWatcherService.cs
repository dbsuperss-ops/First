using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Domain.Interfaces;

public interface IWatcherService : IDisposable
{
    bool Start(Scenario scenario);
    void Stop(Guid scenarioId);
    void StopAll();
    bool IsWatching(Guid scenarioId);

    /// <summary>감시가 옮기지 못했거나 오류가 난 파일(백그라운드 스레드에서 발생).</summary>
    event Action<string>? Problem;
}
