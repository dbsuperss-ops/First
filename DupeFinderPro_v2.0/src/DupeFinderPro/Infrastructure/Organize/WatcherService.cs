using DupeFinderPro.Application;
using System.Text.Encodings.Web;
using System.Text.Json;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Infrastructure.Storage;
using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Infrastructure.Organize;

public sealed class WatcherService : IWatcherService
{
    private readonly IClassifyService _classify;
    private readonly OperationGate _gate;
    private readonly Dictionary<Guid, List<FileSystemWatcher>> _watchers = new();
    private readonly Lock _lock = new();
    private readonly AppendOnlyFile _journal;
    private static readonly JsonSerializerOptions JsonOpt = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>감시가 옮기지 못했거나 오류가 난 파일. 화면이 받아 상단에 알린다(백그라운드 스레드에서 발생).</summary>
    public event Action<string>? Problem;

    /// <param name="gate">중복 정리 등 다른 파일 작업이 도는 동안에는 기다렸다가 처리한다.</param>
    /// <param name="journalPath">감시 기록(자동 실행이 꺼져 건너뛴 파일, 실패). 기본은 %AppData%\DupeFinderPro\organize-errors.jsonl.</param>
    public WatcherService(IClassifyService classify, OperationGate gate, string? journalPath = null)
    {
        _classify = classify;
        _gate = gate;
        _journal = new AppendOnlyFile(journalPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "organize-errors.jsonl"));
    }

    public bool Start(Scenario scenario)
    {
        if (!scenario.IsActive) return false;

        lock (_lock)
        {
            if (_watchers.ContainsKey(scenario.Id)) return true;
            var sources = scenario.SourceFolders.Where(Directory.Exists).ToList();
            if (sources.Count == 0)
                return false;

            var made = new List<FileSystemWatcher>();
            try
            {
                foreach (var src in sources)
                {
                    var watcher = new FileSystemWatcher(src)
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                        IncludeSubdirectories = scenario.IncludeSubfolders,
                        EnableRaisingEvents = true
                    };
                    watcher.Created += (_, e) => OnCreated(e.FullPath, scenario);
                    made.Add(watcher);
                }
                _watchers[scenario.Id] = made;
                return true;
            }
            catch
            {
                foreach (var w in made) w.Dispose();
                return false;
            }
        }
    }

    public void Stop(Guid scenarioId)
    {
        lock (_lock)
        {
            if (!_watchers.TryGetValue(scenarioId, out var list)) return;
            foreach (var watcher in list)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            _watchers.Remove(scenarioId);
        }
    }

    public void StopAll()
    {
        lock (_lock)
        {
            foreach (var (_, list) in _watchers)
                foreach (var watcher in list)
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.Dispose();
                }
            _watchers.Clear();
        }
    }

    public bool IsWatching(Guid scenarioId)
    {
        lock (_lock) { return _watchers.ContainsKey(scenarioId); }
    }

    public void Dispose()
    {
        StopAll();
        _journal.Dispose();
    }

    private void Report(Scenario scenario, string path, string reason)
    {
        Note(scenario, path, "실패", reason);
        Problem?.Invoke($"폴더 감시({scenario.Name}): {Path.GetFileName(path)} — {reason}");
    }

    private void Note(Scenario scenario, string path, string kind, string message)
    {
        try
        {
            _journal.AppendLine(JsonSerializer.Serialize(new { Time = DateTime.Now, Scenario = scenario.Name, Path = path, Kind = kind, Message = message }, JsonOpt));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem?.Invoke($"폴더 감시 기록을 남기지 못함: {ex.Message}");
        }
    }

    private void OnCreated(string fullPath, Scenario scenario)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(1500);
            using var turn = await _gate.EnterAsync();
            try
            {
                if (!File.Exists(fullPath)) return;
                var fi = new FileInfo(fullPath);
                foreach (var rule in scenario.Rules)
                {
                    if (!_classify.MatchesRule(fi, rule)) continue;
                    // 자동 실행을 허용하지 않은 시나리오는 옮기지 않고 기록만 남긴다(미리보기 → 직접 실행).
                    if (!scenario.AllowAutoRun)
                    {
                        Note(scenario, fullPath, "건너뜀", "자동 실행이 꺼져 있어 옮기지 않음");
                        break;
                    }
                    var result = new ClassifyResult(fi.Name, fullPath,
                        _classify.BuildTargetPath(fi, rule, scenario.TargetFolder), rule.RuleName, fi.Length);
                    var run = await _classify.ExecuteAsync([result], scenario);
                    foreach (var failure in run.Failures)
                        Report(scenario, failure.Path, failure.Reason);
                    break;
                }
            }
            catch (Exception ex)
            {
                // 감시는 백그라운드에서 돈다. 삼키지 않고 기록과 화면 알림으로 드러낸다.
                Report(scenario, fullPath, ex.Message);
            }
        });
    }
}
