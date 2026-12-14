using System.Text.Json;

namespace DupeFinderPro.Infrastructure.Organize;

internal static class OrganizeJson
{
    public static string DataFile(string? folder, string name) =>
        Path.Combine(folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DupeFinderPro"), name);

    // 기존 파일이 잠겨 있거나 쓰기 중 중단되어도 마지막으로 저장한 내용은 유지한다.
    public static void Write<T>(string path, T value, JsonSerializerOptions options)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, value, options);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
