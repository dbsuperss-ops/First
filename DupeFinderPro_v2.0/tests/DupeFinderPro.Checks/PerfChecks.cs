using System.Diagnostics;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.Detection;
using DupeFinderPro.Infrastructure.FileSystem;
using DupeFinderPro.Infrastructure.Hashing;

/// <summary>
/// 탐지 성능 측정(5단계). `dotnet run -- --perf`로 실행한다. 결과가 맞는지와 함께 전체 해시 횟수·읽은 양·시간을 보여 준다.
/// - 작은 파일: 4KB 이하 동일 쌍 2,000개(4,000 파일)
/// - 머리가 같은 파일: 앞 4KB가 크기가 다른 파일과만 같은 64KB 파일 1,000개(같은 크기끼리는 다름, 중복 없음)
/// </summary>
static class PerfChecks
{
    public static async Task<int> RunAsync()
    {
        var dir = Directory.CreateTempSubdirectory("dupe-perf-").FullName;
        var failures = 0;
        try
        {
            var rnd = new Random(11);
            var small = Path.Combine(dir, "small");
            Directory.CreateDirectory(small);
            for (var i = 0; i < 2000; i++)
            {
                var bytes = new byte[rnd.Next(100, 4097)];
                rnd.NextBytes(bytes);
                File.WriteAllBytes(Path.Combine(small, $"{i}-a.bin"), bytes);
                File.WriteAllBytes(Path.Combine(small, $"{i}-b.bin"), bytes);
            }

            var header = Path.Combine(dir, "header");
            Directory.CreateDirectory(header);
            var patterns = Enumerable.Range(0, 500).Select(_ => { var p = new byte[4096]; rnd.NextBytes(p); return p; }).ToArray();
            for (var k = 0; k < 500; k++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var bytes = new byte[65536 + k * 16];
                    rnd.NextBytes(bytes);
                    patterns[(k + j) % 500].CopyTo(bytes, 0);
                    File.WriteAllBytes(Path.Combine(header, $"{k}-{j}.bin"), bytes);
                }
            }

            // 화면 없이 결과 ViewModel만 만들 때의 메모리(그룹 3,000개). 화면이 쓰는 메모리와 나눠 보기 위함.
            {
                var many = Enumerable.Range(0, 3000).Select(i =>
                {
                    var files = new[] { "a", "b" }.Select(s => new FileEntry($@"C:\none\g{i}-{s}.bin", $"g{i}-{s}.bin", 1000 + i, DateTime.Now, DateTime.Now, 0)).ToArray();
                    return new DuplicateGroup($"{i:X64}", files) { SuggestedKeep = files[0] };
                }).ToList();
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                var before = GC.GetTotalMemory(true);
                var sw = Stopwatch.StartNew();
                var vm = new DupeFinderPro.ViewModels.Duplicate.ResultsViewModel(null!,
                    new DupeFinderPro.Application.CleanupOrchestrator(new TempDelete(dir), new FileVerifier(), new MemoryLog(), Staging(dir)));
                vm.LoadJob(new ScanJob("many", null!) { Result = new ScanResult(many, 6000, 0, TimeSpan.Zero, []) });
                sw.Stop();
                var after = GC.GetTotalMemory(true);
                Console.WriteLine($"PERF view models for 3000 groups: {(after - before) / 1024 / 1024}MB managed, load {sw.ElapsedMilliseconds}ms, groups={vm.Groups.Count}");
                GC.KeepAlive(vm);
            }

            // 일괄 처리: 그룹 수를 늘렸을 때 계획 시간(확인 창 전, 화면 스레드)과 실행 시간이 어떻게 늘어나는지.
            foreach (var n in new[] { 500, 2000 })
            {
                var bulk = Path.Combine(dir, $"bulk-{n}");
                Directory.CreateDirectory(bulk);
                var bulkGroups = Enumerable.Range(0, n).Select(i =>
                {
                    var bytes = new byte[64 + i];
                    rnd.NextBytes(bytes);
                    var files = new[] { "a", "b" }.Select(s =>
                    {
                        var path = Path.Combine(bulk, $"{i}-{s}.bin");
                        File.WriteAllBytes(path, bytes);
                        return new FileEntry(path, Path.GetFileName(path), bytes.Length, DateTime.Now, DateTime.Now, 0);
                    }).ToArray();
                    return new DuplicateGroup(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), files) { SuggestedKeep = files[0] };
                }).ToList();
                using var staging = Staging(dir);
                var vm = new DupeFinderPro.ViewModels.Duplicate.ResultsViewModel(null!,
                    new DupeFinderPro.Application.CleanupOrchestrator(new TempDelete(dir), new FileVerifier(), new MemoryLog(), staging));
                vm.LoadJob(new ScanJob("bulk", null!) { Result = new ScanResult(bulkGroups, n * 2, 0, TimeSpan.Zero, []) });
                var sw = Stopwatch.StartNew();
                long planMs = 0;
                vm.ConfirmPlanAsync = _ => { planMs = sw.ElapsedMilliseconds; return Task.FromResult(true); };
                // 화면 스레드처럼 한 스레드에서 이어서 실행해, 그 스레드가 한 번에 오래 묶이는 시간을 잰다.
                var ui = new UiThread();
                await ui.RunAsync(() => vm.DeleteDuplicatesCommand.ExecuteAsync(null));
                sw.Stop();
                var left = Directory.GetFiles(bulk).Length;
                Console.WriteLine($"PERF bulk delete {n} groups: plan {planMs}ms, total {sw.ElapsedMilliseconds}ms, per group {sw.ElapsedMilliseconds / (double)n:F1}ms, " +
                                  $"ui busy {ui.BusyMs}ms, longest ui step {ui.LongestMs}ms, files left={left}");
                if (left != n)
                {
                    Console.WriteLine($"FAIL bulk delete {n}: expected {n} files left");
                    failures++;
                }
                // A7 목표(S12-1): 화면 스레드가 한 번에 100ms 넘게 묶이지 않고, 묶인 시간 합이 처리 시간의 20% 이하.
                if (n == 2000 && (ui.LongestMs > 100 || ui.BusyMs > sw.ElapsedMilliseconds / 5))
                {
                    Console.WriteLine($"FAIL S12-1 ui thread held too long (longest {ui.LongestMs}ms, busy {ui.BusyMs}ms of {sw.ElapsedMilliseconds}ms)");
                    failures++;
                }
                else if (n == 2000)
                    Console.WriteLine("PASS S12-1 ui thread stays responsive during a 2,000-group bulk run");
                // S12-3: 일괄 처리 뒤 요약이 다시 센 값과 같다(남은 중복 그룹 0, 보관함으로 옮긴 양 = 지운 사본 크기 합).
                var stagedBytes = bulkGroups.Sum(g => g.SizeBytes);
                var expectedStaged = new DupeFinderPro.ViewModels.Duplicate.StagedBatchItem(new StagedBatch(Guid.Empty, DateTime.Now, 0, stagedBytes, ""), false)
                    .Title.Split("·").Last().Trim();
                if (vm.TotalGroups != 0 || vm.StagedSpace != expectedStaged)
                {
                    Console.WriteLine($"FAIL S12-3 summary after bulk run (groups={vm.TotalGroups}, staged={vm.StagedSpace}, expected {expectedStaged})");
                    failures++;
                }
                else
                    Console.WriteLine($"PASS S12-3 summary after bulk run matches a recount (staged={vm.StagedSpace})");
            }

            foreach (var (label, folder, expectedGroups) in new[] { ("small pairs", small, 2000), ("shared headers", header, 0) })
            {
                var files = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [folder], ExcludeSystemFiles = false },
                    new Progress<ScanProgress>())).Files;
                for (var run = 1; run <= 2; run++)
                {
                    var hasher = new CountingHasher(new HashingService());
                    var sw = Stopwatch.StartNew();
                    var (groups, skipped, _) = await new DuplicateDetector(hasher, new KeeperRanker())
                        .DetectAsync(files, new Progress<ScanProgress>());
                    sw.Stop();
                    Console.WriteLine($"PERF {label} run {run}: files={files.Count} groups={groups.Count} skipped={skipped.Count} " +
                                      $"partial={hasher.PartialCalls} full={hasher.FullCalls} fullBytes={hasher.FullBytes / 1024}KB time={sw.ElapsedMilliseconds}ms");
                    if (groups.Count != expectedGroups || skipped.Count != 0)
                    {
                        Console.WriteLine($"FAIL {label}: expected {expectedGroups} groups and no skipped files");
                        failures++;
                    }
                }
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
        Console.WriteLine(failures == 0 ? "PERF RESULTS CORRECT" : $"PERF {failures} FAILED");
        return failures;
    }

    private static StagingStore Staging(string dir)
    {
        var root = Path.Combine(dir, "staging");
        return new StagingStore(new FileOperationService(), _ => root, root, () => [root]);
    }

    /// <summary>화면 스레드 흉내: 한 스레드에서 보낸 작업을 차례로 실행하고, 작업 하나가 스레드를 잡은 시간을 잰다.</summary>
    private sealed class UiThread : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback, object?)> _queue = new();
        public long BusyMs;
        public long LongestMs;

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public Task RunAsync(Func<Task> work)
        {
            var done = new TaskCompletionSource();
            var thread = new Thread(() =>
            {
                SetSynchronizationContext(this);
                Post(async _ =>
                {
                    try { await work(); done.SetResult(); }
                    catch (Exception ex) { done.SetException(ex); }
                    finally { _queue.CompleteAdding(); }
                }, null);
                foreach (var (d, state) in _queue.GetConsumingEnumerable())
                {
                    var sw = Stopwatch.StartNew();
                    d(state);
                    BusyMs += sw.ElapsedMilliseconds;
                    LongestMs = Math.Max(LongestMs, sw.ElapsedMilliseconds);
                }
            });
            thread.Start();
            return done.Task;
        }
    }

    /// <summary>해시 호출 횟수와 전체 해시로 읽은 양을 센다.</summary>
    private sealed class CountingHasher(IHashingService inner) : IHashingService
    {
        public int PartialCalls;
        public int SuffixCalls;
        public int FullCalls;
        public long FullBytes;

        public Task<PartialHash> ComputePartialHashAsync(string filePath, CancellationToken ct = default)
        {
            Interlocked.Increment(ref PartialCalls);
            return inner.ComputePartialHashAsync(filePath, ct);
        }

        public Task<string> ComputeSuffixHashAsync(string filePath, CancellationToken ct = default)
        {
            Interlocked.Increment(ref SuffixCalls);
            return inner.ComputeSuffixHashAsync(filePath, ct);
        }

        public Task<string> ComputeFullHashAsync(string filePath, CancellationToken ct = default)
        {
            Interlocked.Increment(ref FullCalls);
            Interlocked.Add(ref FullBytes, new FileInfo(filePath).Length);
            return inner.ComputeFullHashAsync(filePath, ct);
        }
    }
}
