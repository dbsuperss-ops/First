using System.Text.RegularExpressions;

namespace DupeFinderPro.Infrastructure.Detection;

/// <summary>
/// 프로그램이 직접 쓰는 파일인지 가늠한다. 같은 내용이어도 그 자리에 있어야 하는 파일이다.
/// 2026-12-01 실측: C:\ 검사에서 Claude 실행 파일(claude.exe)과 해시 이름의 업데이트 사본 7개가 한 그룹이 되었다.
/// 폴더에 dll이 없어 "설치된 프로그램 폴더" 규칙에 걸리지 않았다.
///
/// 실행 파일은 받은 설치 파일이 겹치는 경우도 많으므로 검사에서 빼지 않는다. 대신
/// 브라우저·메신저로 받은 파일에 Windows가 붙이는 "인터넷에서 받음" 표시(Zone.Identifier 스트림)가 없으면
/// 프로그램이 설치·업데이트한 파일로 본다. 이런 파일은 자동 선택·중복 삭제·일괄 설정이 건드리지 않고,
/// 사용자가 줄마다 직접 고를 때만 처리한다.
/// </summary>
public static partial class ProgramFileProbe
{
    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".msi", ".msix", ".appx", ".sys", ".com", ".scr", ".ocx", ".cpl", ".drv", ".node"
    };

    /// <summary>확장자 없이 16자 이상 16진수 이름(내용 해시로 이름을 짓는 앱 캐시·업데이트 사본).</summary>
    [GeneratedRegex("^[0-9A-Fa-f]{16,}$")]
    private static partial Regex HashName();

    public static bool IsProgramFile(string path)
    {
        var name = Path.GetFileName(path);
        var ext = Path.GetExtension(name);

        if (ext.Length == 0)
            return HashName().IsMatch(name);

        if (!ExecutableExtensions.Contains(ext))
            return false;

        return !HasMarkOfTheWeb(path);
    }

    /// <summary>
    /// "인터넷에서 받음" 표시가 있는지. Windows가 아니거나 읽지 못하면 없다고 본다(= 지키는 쪽).
    /// FAT32·exFAT 드라이브는 이 표시를 담지 못하므로 그곳의 실행 파일도 지키는 쪽으로 분류된다.
    /// </summary>
    public static bool HasMarkOfTheWeb(string path)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            using var zone = new FileStream(path + ":Zone.Identifier", FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }
}
