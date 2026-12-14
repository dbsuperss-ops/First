using System.Text.Json;
using System.Text.RegularExpressions;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Infrastructure.Storage;

namespace DupeFinderPro.Application;

/// <summary>예약 시작은 창을 만들지 않고, 자동 실행을 허용한 시나리오만 실행한다.</summary>
public sealed class ScheduledScenarioRunner(IScenarioRepository repository, IClassifyService classify,
    OperationGate gate, string? journalPath = null)
{
    public static string LegacyKey(string name) => Regex.Replace(name, @"[^\w가-힣\-]", "_");

    public async Task<int> RunAsync(string key, CancellationToken ct = default)
    {
        var logPath = journalPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DupeFinderPro", "scheduled-runs.jsonl");
        void Note(string outcome, string message)
        {
            using var log = new AppendOnlyFile(logPath);
            log.AppendLine(JsonSerializer.Serialize(new { Time = DateTime.Now, Scenario = key, Outcome = outcome, Message = message }));
        }
        try
        {
            var all = repository.GetAll();
            var matches = Guid.TryParse(key, out var id)
                ? all.Where(s => s.Id == id).ToList()
                : all.Where(s => LegacyKey(s.Name) == key).ToList();
            if (matches.Count != 1) { Note("Failed", "예약 시나리오를 하나로 확인할 수 없습니다."); return 2; }
            var scenario = matches[0];
            if (!scenario.IsActive || !scenario.IsScheduled || !scenario.AllowAutoRun)
            { Note("Skipped", "시나리오 활성화·예약·자동 실행 허용을 모두 켜야 실행합니다."); return 0; }

            // 미리보기와 실행을 같은 문 안에서 수행한다. GUI·감시와도 파일 잠금을 공유한다.
            if (!ScenarioChanges.TrySchedule(scenario, out var time, out _) || time != scenario.ScheduleTime)
            { Note("Skipped", "실행 시각과 요일을 확인하고 예약을 다시 저장하세요."); return 0; }
            var requestedSettings = JsonSerializer.Serialize(scenario);
            using var turn = await gate.EnterAsync(ct);
            // 다른 작업을 기다리는 동안 사용자가 시나리오를 끄거나 수정했을 수 있다.
            if (JsonSerializer.Serialize(repository.GetById(scenario.Id)) != requestedSettings)
            { Note("Skipped", "대기 중 시나리오가 삭제되거나 설정이 바뀌었습니다."); return 0; }
            Note("Started", scenario.Name);
            var preview = await classify.PreviewAsync(scenario, ct);
            var latest = repository.GetById(scenario.Id);
            if (latest is null || !latest.IsActive || !latest.IsScheduled || !latest.AllowAutoRun ||
                JsonSerializer.Serialize(latest) != requestedSettings)
            { Note("Skipped", "미리보기 중 시나리오 설정이 바뀌어 이번 실행을 건너뜁니다."); return 0; }
            var result = await classify.ExecuteAsync(preview, scenario, ct: ct,
                stillAllowed: () => JsonSerializer.Serialize(repository.GetById(scenario.Id)) == requestedSettings);
            Note(result.Failures.Count == 0 ? "Completed" : "Failed",
                $"이동 {result.Moved}개, 실패 {result.Failures.Count}개");
            return result.Failures.Count == 0 ? 0 : 1;
        }
        catch (OperationCanceledException) { return 130; }
        catch (Exception ex)
        {
            try { Note("Failed", ex.Message); } catch (Exception) { }
            return 1;
        }
    }
}
