using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.Detection;
using DupeFinderPro.Infrastructure.FileSystem;

namespace DupeFinderPro.Infrastructure.Tidy;

/// <summary>안에 파일이 하나도 없는 폴더(하위 폴더가 있어도 그 안이 모두 비어 있는 폴더).</summary>
public sealed record TidyFolder(string FullPath, DateTime LastModified);

/// <param name="Truncated">파일이 많아 <see cref="TidyScanner.MaxFiles"/>에서 멈췄는지. 멈췄으면 빈 폴더는 알 수 없으므로 찾지 않는다.</param>
/// <param name="EmptyFolders">가장 바깥의 빈 폴더만 담는다(빈 폴더 안의 빈 폴더는 따로 담지 않는다). 고른 폴더 자체는 담지 않는다.</param>
public sealed record TidyScanResult(IReadOnlyList<TidyFile> Files, int ExcludedFolders, bool Truncated,
    IReadOnlyList<TidyFolder>? EmptyFolders = null);

/// <summary>
/// 정리 후보를 찾을 폴더를 훑는다. 중복 검사와 같은 경로 규칙(<see cref="PathPolicy"/>)을 써서
/// 시스템·프로그램·저장소·백업 폴더와 숨김·시스템 파일은 아예 보지 않는다. 파일 내용은 읽지 않는다.
/// 빈 폴더는 안전한 쪽으로 센다: 파일이 하나라도 있거나, 제외한 폴더이거나, 읽지 못한 폴더는 "비어 있지 않음"이다.
/// </summary>
public static class TidyScanner
{
    public const int MaxFiles = 20_000;

    public static TidyScanResult Scan(string root, CancellationToken ct)
    {
        var policy = new PathPolicy(new PathPolicyOptions([], ExcludeHiddenAndSystem: true), FileIdentityReader.TryGet);
        var files = new List<TidyFile>();
        var excluded = 0;
        var pending = new Stack<(string Folder, string? Parent)>();
        pending.Push((root, null));
        // 읽지 못한 항목을 "없는 것"으로 치지 않도록 예외를 그대로 받는다(IgnoreInaccessible 끔).
        var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 };

        var parentOf = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var modified = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var notEmpty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void MarkNotEmpty(string folder)
        {
            for (string? f = folder; f is not null && notEmpty.Add(f); f = parentOf.GetValueOrDefault(f)) { }
        }

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (folder, parent) = pending.Pop();
            parentOf[folder] = parent;
            var folderVerdict = policy.ClassifyFolder(folder);
            if (folderVerdict.Class == PathClass.Excluded)
            {
                excluded++;
                MarkNotEmpty(folder);
                continue;
            }

            try
            {
                var dir = new DirectoryInfo(folder);
                modified[folder] = dir.LastWriteTime;
                foreach (var entry in dir.EnumerateFileSystemInfos("*", options))
                {
                    var isReparse = (entry.Attributes & FileAttributes.ReparsePoint) != 0;
                    if (entry is DirectoryInfo sub)
                    {
                        // 바로가기·정션은 따라가지 않으므로 안을 모른다: 폴더가 비어 있다고 말하지 않는다.
                        if (isReparse) MarkNotEmpty(folder);
                        else pending.Push((sub.FullName, folder));
                        continue;
                    }

                    MarkNotEmpty(folder);
                    if (isReparse || entry is not FileInfo info)
                        continue;
                    var verdict = policy.Classify(info.FullName, info.Attributes);
                    if (verdict.Class == PathClass.Excluded)
                        continue;
                    files.Add(new TidyFile(info.FullName, info.Length, info.LastWriteTime, info.LastAccessTime, info.CreationTime,
                        verdict.Class == PathClass.Disposable, ProgramFileProbe.IsProgramFile(info.FullName)));
                    if (files.Count >= MaxFiles)
                        return new(files, excluded, true, []);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                excluded++;
                MarkNotEmpty(folder);
            }
        }

        // 고른 폴더 자체는 후보로 삼지 않는다. 빈 폴더 안의 빈 폴더는 바깥 폴더에 포함해 한 줄로 보인다.
        var empty = parentOf.Keys
            .Where(f => !notEmpty.Contains(f) && parentOf[f] is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var top = empty
            .Where(f => !empty.Contains(parentOf[f]!))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(f => new TidyFolder(f, modified.GetValueOrDefault(f, DateTime.Now)))
            .ToList();
        return new(files, excluded, false, top);
    }
}
