using System.Diagnostics;
using System.Text;

namespace DupeFinderPro.Infrastructure.Advice;

/// <summary>agy를 한 번 돌린 결과. Ok면 Output이 agy의 JSON 출력이고, 아니면 Error가 사용자에게 보일 이유다.</summary>
internal readonly record struct AgyRun(bool Ok, string Output, string Error);

/// <summary>
/// agy CLI를 안전하게 한 번 부른다. 파일을 고치지 못하게 plan 모드·sandbox로, 빈 임시 폴더에서 띄운다.
/// 경로는 글로만 넘기고 폴더를 열어 주지 않는다. 남길 파일 추천과 정리 판정이 같이 쓴다.
/// </summary>
internal static class AgyRunner
{
    /// <summary>글은 명령줄로 넘긴다(Windows 한도 약 32,000자). 이보다 길면 부르는 쪽이 나눈다.</summary>
    public const int MaxPromptChars = 24_000;

    public static string? FindExe()
    {
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
        if (File.Exists(local))
            return local;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "agy.exe");
                if (dir.Length > 0 && File.Exists(p))
                    return p;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    public static async Task<AgyRun> RunAsync(string exe, string prompt, string schema, TimeSpan timeout, CancellationToken ct)
    {
        string? work = null;
        try
        {
            work = Directory.CreateTempSubdirectory("filewitch-agy-").FullName;
            var schemaFile = Path.Combine(work, "schema.json");
            await File.WriteAllTextAsync(schemaFile, schema, new UTF8Encoding(false), ct);

            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = work,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in new[] { "--output-format", "json", "--json-schema", schemaFile, "--mode", "plan", "--sandbox",
                                      "--effort", "low", "--disable-slash-commands",
                                      "--print-timeout", $"{(int)timeout.TotalSeconds}s", $"-p={prompt}" })
                psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("agy를 시작하지 못했습니다.");
            proc.StandardInput.Close();
            var stdout = proc.StandardOutput.ReadToEndAsync(ct);
            var stderr = proc.StandardError.ReadToEndAsync(ct);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout + TimeSpan.FromSeconds(30));
            try
            {
                await proc.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                // 읽기 태스크가 취소·실패 상태로 남지 않게 마무리한다.
                try { await Task.WhenAll(stdout, stderr); } catch (Exception) { }
                return new(false, string.Empty, ct.IsCancellationRequested ? "취소했습니다." : "agy가 제때 답하지 않았습니다.");
            }

            var output = await stdout;
            if (proc.ExitCode != 0)
            {
                var err = (await stderr).Trim();
                return new(false, output, $"agy 실행 실패: {FirstLine(err.Length > 0 ? err : output)}");
            }
            return new(true, output, string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new(false, string.Empty, $"agy를 실행하지 못했습니다: {ex.Message}");
        }
        finally
        {
            if (work is not null)
            {
                try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static string FirstLine(string s)
    {
        var line = s.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
        return line.Length > 160 ? line[..160] + "…" : line;
    }
}
