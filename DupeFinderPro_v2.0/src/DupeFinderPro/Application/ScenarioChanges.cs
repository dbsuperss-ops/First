using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Application;

internal static class ScenarioChanges
{
    // 등록 요청과 실제 등록을 구분한다. 예약을 끈 상태로 먼저 저장해야 예전 작업이 새 설정을 실행하지 않는다.
    public static (bool Saved, string? Problem) Save(Scenario scenario, IScenarioRepository repo,
        IWatcherService watcher, ISchedulerService scheduler)
    {
        var all = repo.GetAll().ToList();
        int index = all.FindIndex(s => s.Id == scenario.Id);
        bool wasScheduled = index >= 0 && all[index].IsScheduled;
        if (index < 0)
        {
            index = all.Count;
            all.Add(scenario);
        }
        all[index] = scenario with { IsScheduled = false };
        if (!repo.Save(all))
            return (false, "설정을 저장하지 못했습니다. 기존 감시와 예약 설정이 계속 적용됩니다. 파일 접근 권한을 확인하고 다시 저장하세요.");

        bool watchFailed = false;
        if (watcher.IsWatching(scenario.Id))
        {
            watcher.Stop(scenario.Id);
            watchFailed = scenario.IsActive && !watcher.Start(scenario);
        }

        if (scenario.IsScheduled)
        {
            if (!scheduler.RegisterTask(scenario))
                return (true, "설정은 저장했지만 Windows 예약 등록에 실패해 예약을 껐습니다. 작업 스케줄러를 확인한 뒤 다시 저장하세요.");
            all[index] = scenario;
            if (!repo.Save(all))
            {
                scheduler.DeleteTask(scenario.Name, scenario.Id);
                return (true, "예약 활성화 상태를 저장하지 못해 예약을 껐습니다. 다시 저장하세요.");
            }
        }
        else if (wasScheduled && !scheduler.DeleteTask(scenario.Name, scenario.Id))
        {
            return (true, "예약을 껐지만 Windows 작업 제거를 확인하지 못했습니다. 기존 작업은 파일을 옮기지 않습니다.");
        }

        return (true, watchFailed ? "설정은 저장했지만 감시를 다시 시작하지 못했습니다. 원본 폴더를 확인하세요." : null);
    }
}
