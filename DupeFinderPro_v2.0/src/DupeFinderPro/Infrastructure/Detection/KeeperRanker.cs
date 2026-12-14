using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Infrastructure.Detection;

/// <summary>
/// 그룹에서 남길 사본을 고른다. 경로 등급(기준 > 일반 > 임시 폴더)을 날짜보다 먼저 본다.
/// 이전에는 검색 폴더 순서와 최신 수정 시각만 봐서, 작업 폴더의 원본을 지우고 scratch·캐시의 사본을 남기는 일이 있었다.
/// </summary>
public sealed class KeeperRanker : IAutoSelectStrategy
{
    public FileEntry SelectKeeper(IReadOnlyList<FileEntry> duplicates) => Order(duplicates).First();

    /// <summary>
    /// 남길 순서. 1 경로 등급, 2 프로그램 파일 먼저(프로그램이 쓰는 사본을 남기고 받은 사본을 지운다),
    /// 3 검색 폴더 순서, 4 얕은 경로, 5 오래된 수정 시각, 6 경로 이름.
    /// </summary>
    public static IEnumerable<FileEntry> Order(IEnumerable<FileEntry> files) =>
        files
            .OrderBy(f => ClassRank(f.Class))
            .ThenBy(f => f.IsProgramFile ? 0 : 1)
            .ThenBy(f => f.SourcePriority)
            .ThenBy(f => f.FullPath.Count(c => c == Path.DirectorySeparatorChar))
            .ThenBy(f => f.LastModified)
            .ThenBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase);

    private static int ClassRank(PathClass c) => c switch
    {
        PathClass.Reference => 0,
        PathClass.Normal => 1,
        _ => 2
    };
}
