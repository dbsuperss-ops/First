using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Infrastructure.FileSystem;

public sealed class FileOperationService : IFileOperationService
{
    public Task<RecycleOutcome> MoveToRecycleBinAsync(string filePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("휴지통 삭제는 Windows에서만 지원합니다.");
        return File.Exists(filePath) || Directory.Exists(filePath)
            ? ShellRecycleBin.RecycleAsync(filePath)
            : Task.FromResult(RecycleOutcome.Missing);
    }

    public Task<string?> TransferAsync(string filePath, string destinationFolder, bool markAsQuarantine, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            if (!File.Exists(filePath))
                return null;

            Directory.CreateDirectory(destinationFolder);
            if (markAsQuarantine)
                EnsureQuarantineMarker(destinationFolder);

            var dest = FreeName(filePath, destinationFolder);
            MoveVerified(filePath, dest, ct);
            return dest;
        }, ct);
    }

    public Task<bool> MoveToPathAsync(string currentPath, string destinationPath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            if (!File.Exists(currentPath))
                return false;
            if (File.Exists(destinationPath))
                throw new IOException("원래 위치에 같은 이름의 파일이 있어 되돌리지 않음");

            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            MoveVerified(currentPath, destinationPath, ct);
            return true;
        }, ct);
    }

    /// <summary>
    /// 같은 볼륨은 이름 바꾸기 뒤 파일 ID를 확인하고, 다른 볼륨은 복사 → 내용 확인 → 원본 삭제 순서로 옮긴다.
    /// 목적지에 파일이 있으면 덮어쓰지 않고 실패한다.
    /// </summary>
    private static void MoveVerified(string filePath, string dest, CancellationToken ct)
    {
        var sourceId = FileIdentityReader.TryGet(filePath)
                       ?? throw new IOException("원본 파일 ID를 확인할 수 없어 옮기지 않음");
        var folderId = FileIdentityReader.TryGet(Path.GetDirectoryName(dest)!);

        // 같은 볼륨: 이름만 바꾼다(복사 허용 없이). 실제 볼륨이 같아도 \\localhost\F$와 F:처럼 경로가 다른 볼륨으로
        // 보이면 이름 바꾸기가 거부되고, 그때는 아래의 복사 → 확인 → 원본 삭제로 옮긴다.
        // File.Move는 복사를 허용해, 이런 경우 원본을 지운 뒤에야 ID가 다르다는 것을 알게 된다.
        if (folderId is { } f && f.VolumeSerial == sourceId.VolumeSerial && MoveFileExW(filePath, dest, 0))
        {
            if (FileIdentityReader.TryGet(dest) != sourceId)
                throw new IOException($"옮긴 뒤 같은 파일인지 확인하지 못함: {dest}");
            return;
        }
        if (File.Exists(dest))
            throw new IOException($"목적지에 파일이 있어 옮기지 않음: {dest}");

        CopyVerifiedThenRemove(filePath, dest, ct);
    }

    /// <summary>다른 볼륨: 복사본의 내용을 원본과 비교한 뒤에만 원본을 지운다. 실패·취소되면 복사본을 지우고 원본을 남긴다.</summary>
    private static void CopyVerifiedThenRemove(string filePath, string dest, CancellationToken ct)
    {
        var partial = dest + ".dfp-partial";
        // 복사하는 동안 원본에 쓰지 못하게 한다. 삭제는 허용해야 확인 뒤 이 핸들을 연 채로 지울 수 있다.
        using var source = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.SequentialScan);
        try
        {
            string sourceHash;
            using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[1 << 20];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sha.AppendData(buffer, 0, read);
                    output.Write(buffer, 0, read);
                }
                output.Flush(flushToDisk: true);
                sourceHash = Convert.ToHexString(sha.GetHashAndReset());
            }

            string copyHash;
            using (var copy = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.None, 1, FileOptions.SequentialScan))
                copyHash = Convert.ToHexString(SHA256.HashData(copy));

            if (copyHash != sourceHash)
                throw new IOException("복사본 내용이 원본과 달라 옮기지 않음");

            File.Move(partial, dest);
        }
        catch
        {
            try { File.Delete(partial); } catch (IOException) { }
            throw;
        }

        File.Delete(filePath);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileExW(string existingFileName, string newFileName, uint flags);

    private static void EnsureQuarantineMarker(string quarantineFolder)
    {
        // 격리본이 다음 검사에서 남는 사본으로 세어지면 원본이 삭제될 수 있다. 표식이 있는 폴더는 검사에서 뺀다.
        var marker = Path.Combine(quarantineFolder, QuarantineFolder.MarkerFileName);
        if (File.Exists(marker))
            return;
        File.WriteAllText(marker, "DupeFinderPro 격리 폴더입니다. 이 폴더는 중복 검사에서 제외됩니다.");
        File.SetAttributes(marker, FileAttributes.Hidden);
    }

    private static string FreeName(string filePath, string destinationFolder)
    {
        var dest = Path.Combine(destinationFolder, Path.GetFileName(filePath));

        // Avoid overwrite collision
        if (File.Exists(dest))
        {
            var nameNoExt = Path.GetFileNameWithoutExtension(filePath);
            var ext = Path.GetExtension(filePath);
            dest = Path.Combine(destinationFolder, $"{nameNoExt}_{Guid.NewGuid():N}{ext}");
        }

        return dest;
    }

    public Task<int> DeleteEmptyFoldersAsync(string rootPath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            if (!Directory.Exists(rootPath))
                return 0;

            return DeleteEmptyRecursive(rootPath, ct);
        }, ct);
    }

    private static int DeleteEmptyRecursive(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        int count = 0;
        try
        {
            foreach (var sub in Directory.GetDirectories(path))
                count += DeleteEmptyRecursive(sub, ct);

            // Delete if now empty (no files, no subdirectories)
            if (Directory.GetFiles(path).Length == 0 &&
                Directory.GetDirectories(path).Length == 0)
            {
                Directory.Delete(path);
                count++;
            }
        }
        catch { /* skip inaccessible or already-deleted folders */ }

        return count;
    }
}
