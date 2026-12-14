using System.Globalization;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Application;

internal static class ScenarioChanges
{
    public static bool TrySchedule(Scenario scenario, out string time, out string days)
    {
        time = days = "";
        if (!TimeOnly.TryParseExact(scenario.ScheduleTime?.Trim(), ["H:mm", "HH:mm"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return false;
        var selected = scenario.ScheduleDays.Select(day => day switch
        {
            "월" => "MON", "화" => "TUE", "수" => "WED", "목" => "THU",
            "금" => "FRI", "토" => "SAT", "일" => "SUN", _ => ""
        }).Distinct().ToList();
        if (selected.Count == 0 || selected.Contains("")) return false;
        time = parsed.ToString("HH:mm", CultureInfo.InvariantCulture);
        days = string.Join(",", selected);
        return true;
    }

    public static (Scenario? Saved, string? Problem) Save(Scenario? previous, Scenario scenario,
        IScenarioRepository repo, IWatcherService watcher, ISchedulerService scheduler)
    {
        if (scenario.IsScheduled)
        {
            if (!TrySchedule(scenario, out var time, out _))
                return (null, "올바른 실행 시각을 입력하고 실행 요일을 하나 이상 선택하세요.");
            scenario = scenario with { ScheduleTime = time };
        }

        using var edit = repo.TryBeginEdit(scenario.Id);
        var saved = scenario with { IsScheduled = false };
        if (edit is null || !repo.TryChange(previous, saved))
            return (null, "다른 창에서 변경했거나 설정 파일을 쓸 수 없습니다. 기존 감시와 예약이 유지됩니다. 목록을 다시 확인하세요.");

        bool watching = watcher.IsWatching(scenario.Id);
        if (watching) watcher.Stop(scenario.Id);
        string? problem = null;
        if (scenario.IsScheduled)
        {
            if (!scheduler.RegisterTask(scenario))
                problem = "Windows 예약 등록에 실패해 예약을 껐습니다. 작업 스케줄러를 확인한 뒤 다시 저장하세요.";
            else if (!repo.TryChange(saved, scenario))
            {
                scheduler.DeleteTask(scenario.Name, scenario.Id);
                problem = "예약 활성화 상태를 저장하지 못해 예약을 껐습니다. 설정을 확인하세요.";
            }
            else saved = scenario;
        }
        else if (previous?.IsScheduled == true && !scheduler.DeleteTask(scenario.Name, scenario.Id))
            problem = "예약을 껐지만 Windows 작업 제거를 확인하지 못했습니다.";

        if (watching && saved.IsActive && !watcher.Start(saved))
            problem = (problem is null ? "" : problem + " ") + "감시를 다시 시작하지 못했습니다. 원본 폴더를 확인하세요.";
        return (saved, problem);
    }
}
