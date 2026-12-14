namespace DupeFinderPro.Infrastructure.FileSystem;

/// <summary>
/// 내 컴퓨터의 하드 드라이브 루트(C:\, D:\ …). Windows 폴더 선택 창은 내 컴퓨터에서 드라이브를 여러 개 고르고
/// Enter를 누르면 "이름이 잘못됐다"며 거부하므로, 앱 안에서 한 번에 더하는 길로 쓴다.
/// </summary>
public static class DriveRoots
{
    public static IReadOnlyList<string> Fixed()
    {
        try
        {
            return DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                .Select(d => d.RootDirectory.FullName)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
