using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.Detection;
using DupeFinderPro.Infrastructure.FileSystem;

namespace DupeFinderPro.Infrastructure.Tidy;

/// <param name="Truncated">파일이 많아 <see cref="TidyScanner.MaxFiles"/>에서 멈췄는지.</param>
public sealed record TidyScanResult(IReadOnlyList<TidyFile> Files, int ExcludedFolders, bool Truncated);

/// <summary>
/// 정리 후보를 찾을 폴더를 훑는다. 중복 검사와 같은 경로 규칙(<see cref="PathPolicy"/>)을 써서
/// 시스템·프로그램·저장소·백업 폴더와 숨김·시스템 파일은 아예 보지 않는다. 파일 내용은 읽지 않는다.
/// </summary>
public static class TidyScanner
{
    public const int MaxFiles = 20_000;

    public static TidyScanResult Scan(string root, CancellationToken ct)
    {
        var policy = new PathPolicy(new PathPolicyOptions([], ExcludeHiddenAndSystem: true), FileIdentityReader.TryGet);
        var files = new List<TidyFile>();
        var excluded = 0;
        var pending = new Stack<string>();
        pending.Push(root);
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            var folderVerdict = policy.ClassifyFolder(folder);
            if (folderVerdict.Class == PathClass.Excluded)
            {
                excluded++;
                continue;
            }

            try
            {
                foreach (var info in new DirectoryInfo(folder).EnumerateFiles("*", options))
                {
                    var verdict = policy.Classify(info.FullName, info.Attributes);
                    if (verdict.Class == PathClass.Excluded)
                        continue;
                    files.Add(new TidyFile(info.FullName, info.Length, info.LastWriteTime, info.LastAccessTime, info.CreationTime,
                        verdict.Class == PathClass.Disposable, ProgramFileProbe.IsProgramFile(info.FullName)));
                    if (files.Count >= MaxFiles)
                        return new(files, excluded, true);
                }
                foreach (var sub in Directory.EnumerateDirectories(folder, "*", options))
                    pending.Push(sub);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                excluded++;
            }
        }
        return new(files, excluded, false);
    }
}
