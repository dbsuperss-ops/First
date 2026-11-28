using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.Detection;
using DupeFinderPro.Infrastructure.FileSystem;
using DupeFinderPro.Infrastructure.Hashing;

/// <summary>
/// 디스크 읽기 성능 측정(C단계). `dotnet run -- --perf-io`로 실행한다. 시험 세트는 F:\dfp-test\io-perf에 한 번 만들어 재사용한다.
/// - small: 1~8KB 파일 20,000개(같은 내용 쌍 5,000개)
/// - big: 64MB 파일 40개. 크기·앞 4KB가 같고 끝만 다른 20쌍 중 5쌍은 완전히 같다.
/// 로컬 경로와 같은 폴더를 네트워크 경로(\\localhost\F$)로 연 경우를 각각 두 번(두 번째는 OS 캐시가 찬 상태) 잰다.
/// 결과가 바뀌지 않았는지는 그룹 목록 지문(signature)으로 본다.
/// </summary>
static class IoPerfChecks
{
    private const string Root = @"F:\dfp-test\io-perf";

    /// <param name="degree">주면 모든 볼륨을 이 병렬도로 잰다(비교용). 없으면 장치 종류에 따른 기본값.</param>
    public static async Task<int> RunAsync(int? degree = null)
    {
        var failures = 0;
        Console.WriteLine($"IO parallelism: {(degree is { } d ? d.ToString() : $"device default (local={DeviceProfile.KindOf(Root)}:{DeviceProfile.ParallelismFor(Root)})")}");
        Prepare();
        var targets = new List<(string Label, string Path)> { ("local", Root) };
        var unc = $@"\\localhost\{Root[0]}${Root[2..]}";
        if (Directory.Exists(unc))
            targets.Add(("network", unc));

        foreach (var (label, path) in targets)
        {
            foreach (var set in new[] { ("small", 5000), ("big", 5) })
            {
                var folder = Path.Combine(path, set.Item1);
                for (var run = 1; run <= 2; run++)
                {
                    var hasher = new CountingHasher(new HashingService());
                    var sw = Stopwatch.StartNew();
                    var scan = await new FileScanner().ScanAsync(
                        ScanFilter.Empty with { IncludePaths = [folder], ExcludeSystemFiles = false }, new Progress<ScanProgress>());
                    var scanMs = sw.ElapsedMilliseconds;
                    var (groups, skipped, _) = await new DuplicateDetector(hasher, new KeeperRanker(), degree is { } n ? _ => n : null)
                        .DetectAsync(scan.Files, new Progress<ScanProgress>());
                    var totalMs = sw.ElapsedMilliseconds;
                    Console.WriteLine($"IO {label}/{set.Item1} run {run}: files={scan.Files.Count} groups={groups.Count} skipped={skipped.Count} " +
                                      $"scan={scanMs}ms detect={totalMs - scanMs}ms total={totalMs}ms partial={hasher.PartialCalls} " +
                                      $"suffix={hasher.SuffixCalls} full={hasher.FullCalls} fullMB={hasher.FullBytes >> 20} signature={Signature(groups, path)}");
                    if (groups.Count != set.Item2 || skipped.Count != 0)
                    {
                        Console.WriteLine($"FAIL IO {label}/{set.Item1}: expected {set.Item2} groups and no skipped files");
                        failures++;
                    }
                }
            }
        }
        Console.WriteLine(failures == 0 ? "IO RESULTS CORRECT" : $"IO {failures} FAILED");
        return failures;
    }

    /// <summary>그룹 목록(해시와 상대 경로)의 지문. 성능 변경 전후로 같아야 한다.</summary>
    private static string Signature(IReadOnlyList<DuplicateGroup> groups, string root)
    {
        var text = string.Join("\n", groups
            .Select(g => g.Hash + ":" + string.Join(",", g.Files.Select(f => Path.GetRelativePath(root, f.FullPath)).Order()))
            .Order());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
    }

    private static void Prepare()
    {
        var small = Path.Combine(Root, "small");
        var big = Path.Combine(Root, "big");
        if (Directory.Exists(small) && Directory.Exists(big) &&
            Directory.GetFiles(small, "*", SearchOption.AllDirectories).Length == 20000 && Directory.GetFiles(big).Length == 40)
            return;

        if (Directory.Exists(Root))
            Directory.Delete(Root, true);
        var rnd = new Random(7);
        for (var i = 0; i < 10000; i++)
        {
            var bytes = new byte[rnd.Next(1024, 8193)];
            rnd.NextBytes(bytes);
            var sub = Path.Combine(small, $"d{i % 100:D3}");
            Directory.CreateDirectory(sub);
            File.WriteAllBytes(Path.Combine(sub, $"{i}-a.bin"), bytes);
            // 절반(5,000개)은 같은 내용의 사본, 나머지 절반은 같은 크기의 다른 내용.
            if (i % 2 == 0)
                File.WriteAllBytes(Path.Combine(sub, $"{i}-b.bin"), bytes);
            else
            {
                bytes[^1] ^= 0xFF;
                bytes[0] ^= 0xFF;
                File.WriteAllBytes(Path.Combine(sub, $"{i}-b.bin"), bytes);
            }
        }

        Directory.CreateDirectory(big);
        const int size = 64 << 20;
        var header = new byte[4096];
        rnd.NextBytes(header);
        var buffer = new byte[size];
        for (var k = 0; k < 20; k++)
        {
            rnd.NextBytes(buffer);
            header.CopyTo(buffer, 0);
            File.WriteAllBytes(Path.Combine(big, $"{k}-a.bin"), buffer);
            // 5쌍은 완전히 같고, 15쌍은 마지막 바이트만 다르다.
            if (k >= 5)
                buffer[^1] ^= 0xFF;
            File.WriteAllBytes(Path.Combine(big, $"{k}-b.bin"), buffer);
        }
    }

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
