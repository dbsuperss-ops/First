using System.Diagnostics;
using System.Text.RegularExpressions;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Infrastructure.Organize;

public sealed class WindowsSchedulerService(Func<string, bool>? run = null, Func<string>? executable = null) : ISchedulerService
{
    private const string TaskPrefix = "DupeFinderPro_";
    private readonly Func<string, bool> _run = run ?? Run;
    private readonly Func<string> _executable = executable ?? (() => Process.GetCurrentProcess().MainModule?.FileName ?? "");

    // 영문/한글/숫자/하이픈만 허용 — 인수 주입 방지
    private static string Sanitize(string name) =>
        Regex.Replace(name, @"[^\w가-힣\-]", "_");

    // HH:mm 형식, 범위 검증
    private static string ValidateTime(string t)
    {
        if (Regex.IsMatch(t, @"^\d{2}:\d{2}$"))
        {
            int h = int.Parse(t[..2]);
            int m = int.Parse(t[3..]);
            if (h is >= 0 and <= 23 && m is >= 0 and <= 59) return t;
        }
        return "09:00";
    }

    public bool RegisterTask(Scenario scenario)
    {
        try
        {
            var taskName = TaskPrefix + scenario.Id.ToString("N");
            var ep = _executable();
            if (string.IsNullOrEmpty(ep)) return false;

            // 예전 이름 기반 작업만 지운다. 새 작업은 ID가 같아 이름을 바꿔도 /F로 교체된다.
            _run($"/Delete /TN \"{TaskPrefix}{Sanitize(scenario.Name)}\" /F");

            var dayMap = new Dictionary<string, string>
            {
                ["월"] = "MON", ["화"] = "TUE", ["수"] = "WED", ["목"] = "THU",
                ["금"] = "FRI", ["토"] = "SAT", ["일"] = "SUN"
            };
            var days = string.Join(",", scenario.ScheduleDays
                .Where(d => dayMap.ContainsKey(d))
                .Select(d => dayMap[d]));
            if (string.IsNullOrEmpty(days)) days = "*";

            var time = ValidateTime(scenario.ScheduleTime);
            var safeEp = ep.Replace("\"", "");
            return _run($"/Create /TN \"{taskName}\" /TR \"\\\"{safeEp}\\\" --run-scenario {scenario.Id:D}\" /SC WEEKLY /D {days} /ST {time} /F");
        }
        catch { return false; }
    }

    public bool DeleteTask(string scenarioName, Guid? scenarioId = null)
    {
        try
        {
            var legacy = _run($"/Delete /TN \"{TaskPrefix}{Sanitize(scenarioName)}\" /F");
            var current = scenarioId is { } id && _run($"/Delete /TN \"{TaskPrefix}{id:N}\" /F");
            return legacy || current;
        }
        catch { return false; }
    }

    private static bool Run(string args)
    {
        var p = new Process
        {
            StartInfo = new()
            {
                FileName = "schtasks.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        p.Start();
        p.WaitForExit();
        return p.ExitCode == 0;
    }
}
