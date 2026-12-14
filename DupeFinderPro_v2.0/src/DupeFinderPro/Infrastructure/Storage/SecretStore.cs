using System.Security.Cryptography;
using System.Text;

namespace DupeFinderPro.Infrastructure.Storage;

/// <summary>
/// API 키 같은 비밀을 %APPDATA%\DupeFinderPro\{파일 이름} 에 DPAPI(현재 사용자)로 암호화해 둔다.
/// 다른 사용자·다른 PC에서 만든 파일은 풀 수 없으므로 읽으면 null이 되고, 키를 다시 넣게 한다.
/// </summary>
public static class SecretStore
{
    private static string PathFor(string fileName) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", fileName);

    /// <summary>비밀을 저장한다. 빈 문자열이면 저장한 파일을 지운다.</summary>
    public static void Save(string fileName, string secret)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("키 저장은 Windows에서만 지원합니다.");
        var path = PathFor(fileName);
        if (secret.Length == 0)
        {
            if (File.Exists(path))
                File.Delete(path);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser));
    }

    public static string? Load(string fileName)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            var path = PathFor(fileName);
            return File.Exists(path)
                ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }
}
