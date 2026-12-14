using System.Text;

namespace DupeFinderPro.Infrastructure.Storage;

/// <summary>
/// 한 줄씩 덧붙이는 파일. 파일을 열어 둔 채로 쓰고 줄마다 디스크에 내린다.
/// 2026-11-28 실측: 쓸 때마다 열고 닫으면 파일이 커질수록 느려져, 11MB 작업 기록에 한 줄 쓰는 데 평균 519ms가 걸렸다
/// (닫을 때마다 파일 전체를 다시 검사하는 것으로 보인다). 열어 둔 채로 쓰면 2,000줄에 476ms였다.
/// </summary>
public sealed class AppendOnlyFile : IDisposable
{
    private readonly string _path;
    private readonly object _lock = new();
    private FileStream? _stream;

    public AppendOnlyFile(string path) => _path = path;

    public void AppendLine(string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + Environment.NewLine);
        lock (_lock)
        {
            if (_stream is null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                // 다른 곳에서 읽을 수 있게 읽기를 허용한다. 지우거나 옮기려면 먼저 닫는다.
                _stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
            }
            _stream.Write(bytes);
            _stream.Flush(flushToDisk: true);
        }
    }

    /// <summary>쓰는 중인 파일도 읽는다(쓰기 핸들을 허용하며 연다). 파일이 없으면 빈 목록.</summary>
    public static IReadOnlyList<string> ReadLines(string path)
    {
        if (!File.Exists(path))
            return [];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
            if (!string.IsNullOrWhiteSpace(line))
                lines.Add(line);
        return lines;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _stream?.Dispose();
            _stream = null;
        }
    }
}
