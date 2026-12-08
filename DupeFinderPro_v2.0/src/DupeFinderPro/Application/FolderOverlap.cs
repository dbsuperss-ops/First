using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Application;

/// <summary>
/// 두 폴더가 같은 파일을 여러 개 나눠 가진 자리. 폴더째 복사한 백업이 결과를 수백 줄로 늘리는 경우를 한 줄로 묶는다.
/// </summary>
/// <param name="FolderA">먼저 오는 쪽(경로 순). 하위 폴더는 맨 위 갈래로 올려 묶는다.</param>
/// <param name="Groups">두 폴더에 모두 사본이 있는 중복 그룹 수.</param>
/// <param name="WastedBytes">그 그룹들에서 한쪽을 비우면 확보되는 크기의 최소값(그룹마다 파일 한 개 크기). 한쪽에 사본이 여러 개면 실제로는 더 크다.</param>
public sealed record FolderPair(string FolderA, string FolderB, int Groups, long WastedBytes)
{
    /// <summary>파일이 이 쌍의 어느 쪽에 있는지. A면 'A', B면 'B', 어느 쪽도 아니면 null. 한쪽이 다른 쪽 안에 있으면 더 깊은 쪽으로 친다.</summary>
    public char? SideOf(string path)
    {
        var inA = FolderOverlap.IsUnder(path, FolderA);
        var inB = FolderOverlap.IsUnder(path, FolderB);
        if (inA && inB)
            return FolderA.Length >= FolderB.Length ? 'A' : 'B';
        return inA ? 'A' : inB ? 'B' : null;
    }

    /// <summary>두 쪽에 모두 사본이 있는 그룹인지.</summary>
    public bool Covers(DuplicateGroup group)
    {
        bool a = false, b = false;
        foreach (var f in group.Files)
        {
            switch (SideOf(f.FullPath))
            {
                case 'A': a = true; break;
                case 'B': b = true; break;
            }
            if (a && b)
                return true;
        }
        return false;
    }
}

public static class FolderOverlap
{
    /// <summary>한 그룹의 폴더가 이보다 많으면 쌍을 세지 않는다(흔한 아이콘·라이브러리 파일이 쌍을 폭발시키지 않게).</summary>
    private const int MaxFoldersPerGroup = 6;

    /// <summary>
    /// 같은 파일을 나눠 가진 폴더 쌍을 찾는다. 두 폴더의 끝부분 이름이 같으면(예: 사진\2020 과 사진 - 복사본\2020)
    /// 그 부분을 떼어 위쪽 폴더(사진, 사진 - 복사본)로 묶는다. 판정은 경로만 보며 파일을 다시 읽지 않는다.
    /// </summary>
    /// <param name="minGroups">이보다 적게 겹치는 쌍은 뺀다. 우연히 한두 파일이 같은 경우를 거른다.</param>
    public static IReadOnlyList<FolderPair> Find(IEnumerable<DuplicateGroup> groups, int minGroups = 3, int max = 12)
    {
        var tally = new Dictionary<(string A, string B), (int Groups, long Bytes)>(PairComparer.Instance);
        foreach (var g in groups)
        {
            var dirs = g.Files.Select(f => Path.GetDirectoryName(f.FullPath) ?? string.Empty)
                              .Where(d => d.Length > 0)
                              .Distinct(StringComparer.OrdinalIgnoreCase)
                              .ToList();
            if (dirs.Count < 2 || dirs.Count > MaxFoldersPerGroup)
                continue;

            // 한 그룹이 같은 쌍을 두 번 세지 않게 한다(하위 폴더 둘이 같은 위쪽 폴더로 묶일 때).
            var seen = new HashSet<(string, string)>(PairComparer.Instance);
            for (var i = 0; i < dirs.Count; i++)
                for (var j = i + 1; j < dirs.Count; j++)
                {
                    var (a, b) = RollUp(dirs[i], dirs[j]);
                    if (string.Compare(a, b, StringComparison.OrdinalIgnoreCase) > 0)
                        (a, b) = (b, a);
                    if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || !seen.Add((a, b)))
                        continue;
                    var now = tally.GetValueOrDefault((a, b));
                    tally[(a, b)] = (now.Groups + 1, now.Bytes + g.SizeBytes);
                }
        }

        return tally.Where(kv => kv.Value.Groups >= minGroups)
                    .OrderByDescending(kv => kv.Value.Bytes)
                    .ThenByDescending(kv => kv.Value.Groups)
                    .Take(max)
                    .Select(kv => new FolderPair(kv.Key.A, kv.Key.B, kv.Value.Groups, kv.Value.Bytes))
                    .ToList();
    }

    /// <summary>
    /// 두 폴더의 끝에서부터 같은 이름의 갈래를 뗀다. 각 쪽에 드라이브 아래 갈래가 하나는 남게 한다
    /// (D:\사진\2020 과 E:\사진\2020 을 D:\ 와 E:\ 로 만들지 않는다).
    /// </summary>
    public static (string A, string B) RollUp(string a, string b)
    {
        var pa = Split(a);
        var pb = Split(b);
        var cut = 0;
        while (cut < pa.Count - 2 && cut < pb.Count - 2
               && string.Equals(pa[^(cut + 1)], pb[^(cut + 1)], StringComparison.OrdinalIgnoreCase))
            cut++;
        return (Prefix(a) + Join(pa, pa.Count - cut), Prefix(b) + Join(pb, pb.Count - cut));
    }

    /// <summary>UNC 경로(\\server\share)의 앞 \\ 는 나눌 때 사라지므로 되살린다.</summary>
    private static string Prefix(string dir) => dir.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\" : string.Empty;

    public static bool IsUnder(string path, string folder)
    {
        var f = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return path.Length > f.Length + 1
               && path.StartsWith(f, StringComparison.OrdinalIgnoreCase)
               && (path[f.Length] == Path.DirectorySeparatorChar || path[f.Length] == Path.AltDirectorySeparatorChar);
    }

    private static List<string> Split(string dir) =>
        dir.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string Join(List<string> parts, int count)
    {
        var joined = string.Join(Path.DirectorySeparatorChar, parts.Take(count));
        // "D:" 만 남으면 "D:\" 로 쓴다.
        return count == 1 && joined.EndsWith(':') ? joined + Path.DirectorySeparatorChar : joined;
    }

    private sealed class PairComparer : IEqualityComparer<(string A, string B)>
    {
        public static readonly PairComparer Instance = new();
        public bool Equals((string A, string B) x, (string A, string B) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.A, y.A) && StringComparer.OrdinalIgnoreCase.Equals(x.B, y.B);
        public int GetHashCode((string A, string B) p) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(p.A), StringComparer.OrdinalIgnoreCase.GetHashCode(p.B));
    }
}
