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
    private readonly IScenarioRepository _scenarios;
    private sealed class Subscription : IDisposable
    {
        public readonly List<FileSystemWatcher> Watchers = [];
        public readonly CancellationTokenSource Lifetime = new();

        public void Dispose()
        {
            Lifetime.Cancel();
            foreach (var watcher in Watchers) watcher.Dispose();
            Lifetime.Dispose();
        }
    }

    private readonly Dictionary<Guid, Subscription> _watchers = new();
    private readonly Lock _lock = new();
    private readonly AppendOnlyFile _journal;
    private static readonly JsonSerializerOptions JsonOpt = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>감시가 옮기지 못했거나 오류가 난 파일. 화면이 받아 상단에 알린다(백그라운드 스레드에서 발생).</summary>
    public event Action<string>? Problem;

    /// <param name="gate">중복 정리 등 다른 파일 작업이 도는 동안에는 기다렸다가 처리한다.</param>
    /// <param name="journalPath">감시 기록(자동 실행이 꺼져 건너뛴 파일, 실패). 기본은 %AppData%\DupeFinderPro\organize-errors.jsonl.</param>
    public WatcherService(IClassifyService classify, OperationGate gate, IScenarioRepository scenarios, string? journalPath = null)
    {
        _classify = classify;
        _gate = gate;
        _scenarios = scenarios;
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

            var subscription = new Subscription();
            var token = subscription.Lifetime.Token;
            try
            {
                foreach (var src in sources)
                {
                    var watcher = new FileSystemWatcher(src)
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                        IncludeSubdirectories = scenario.IncludeSubfolders
                    };
                    subscription.Watchers.Add(watcher);
                    watcher.Created += (_, e) => OnCreated(e.FullPath, scenario, token);
                    watcher.EnableRaisingEvents = true;
                }
                _watchers[scenario.Id] = subscription;
                return true;
            }
            catch
            {
                subscription.Dispose();
                return false;
            }
        }
    }

    public void Stop(Guid scenarioId)
    {
        lock (_lock)
        {
            if (_watchers.Remove(scenarioId, out var subscription)) subscription.Dispose();
        }
    }

    public void StopAll()
    {
        lock (_lock)
        {
            foreach (var subscription in _watchers.Values) subscription.Dispose();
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

    private void OnCreated(string fullPath, Scenario scenario, CancellationToken token)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                if (ClassifyService.IsNestedOutput(fullPath, scenario)) return;
                await Task.Delay(1500, token);
                using var turn = await _gate.EnterAsync(token);
                token.ThrowIfCancellationRequested();
                if (!File.Exists(fullPath)) return;
                // 다른 프로세스의 저장은 이 감시의 취소 토큰을 바꾸지 않는다.
                bool Current() => JsonSerializer.Serialize(_scenarios.GetById(scenario.Id)) == JsonSerializer.Serialize(scenario);
                if (!Current())
                {
                    Note(scenario, fullPath, "건너뜀", "저장된 설정이 달라졌습니다. 감시를 다시 시작하세요.");
                    return;
                }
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
                    var target = _classify.BuildTargetPath(fi, rule, scenario.TargetFolder);
                    var result = ClassifyService.Capture(fi, rule, target, target, scenario, null, token);
                    if (!Current()) return;
                    token.ThrowIfCancellationRequested();
                    var run = await _classify.ExecuteAsync([result], scenario, ct: token, stillAllowed: Current);
                    foreach (var failure in run.Failures)
                        Report(scenario, failure.Path, failure.Reason);
                    break;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                // 감시는 백그라운드에서 돈다. 삼키지 않고 기록과 화면 알림으로 드러낸다.
                Report(scenario, fullPath, ex.Message);
            }
        });
    }
}
