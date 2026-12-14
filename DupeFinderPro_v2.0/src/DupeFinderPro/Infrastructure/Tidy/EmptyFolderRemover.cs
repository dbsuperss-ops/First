namespace DupeFinderPro.Infrastructure.Tidy;

public enum EmptyFolderOutcome
{
    Removed,
    /// <summary>살핀 뒤에 파일이 생기거나 폴더가 없어져 그대로 두었다.</summary>
    NotEmpty,
    Failed
}

/// <summary>
/// 빈 폴더를 지운다. 폴더 안을 다시 훑어 파일이나 바로가기가 하나라도 있으면 아무것도 지우지 않는다.
/// 지울 때는 가장 깊은 폴더부터 하나씩 지우고, 비어 있지 않으면 운영체제가 거부한다(내용을 지우는 삭제는 쓰지 않는다).
/// </summary>
public static class EmptyFolderRemover
{
    public static EmptyFolderOutcome TryRemove(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return EmptyFolderOutcome.NotEmpty;
            var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 };
            var all = new List<string>();
            var pending = new Stack<string>();
            pending.Push(path);
            while (pending.Count > 0)
            {
                var folder = pending.Pop();
                all.Add(folder);
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
                {
                    if (entry is DirectoryInfo sub && (entry.Attributes & FileAttributes.ReparsePoint) == 0)
                        pending.Push(sub.FullName);
                    else
                        return EmptyFolderOutcome.NotEmpty;
                }
            }
            // 하위 폴더 경로는 항상 상위보다 길다: 긴 것부터 지우면 안쪽부터 지운다.
            foreach (var folder in all.OrderByDescending(f => f.Length))
                Directory.Delete(folder, recursive: false);
            return EmptyFolderOutcome.Removed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return EmptyFolderOutcome.Failed;
        }
    }
}
