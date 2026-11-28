using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DupeFinderPro.Infrastructure.FileSystem;

public enum DeviceKind { Unknown, Ssd, Hdd, Network }

/// <summary>
/// 볼륨마다 저장 장치 종류를 알아내 읽기 병렬도를 정한다(fclones: SSD는 여러 스레드, HDD는 하나).
/// 판정은 볼륨 핸들에 IOCTL_STORAGE_QUERY_PROPERTY(탐색 지연 여부)로 하며, 관리자 권한 없이 접근 0으로 연다.
/// 알아내지 못하면 Unknown이다.
/// </summary>
public static class DeviceProfile
{
    private static readonly ConcurrentDictionary<string, DeviceKind> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>파일을 읽을 때 같은 볼륨에서 동시에 돌릴 작업 수.</summary>
    public static int ParallelismFor(string path) => KindOf(path) switch
    {
        DeviceKind.Ssd => Math.Max(4, Environment.ProcessorCount * 2),
        DeviceKind.Hdd => 1,
        // 네트워크·판정 실패는 이전 값(4)을 유지한다. 2026-11-28 측정(\\localhost 공유, 실제 디스크는 SSD)에서 2는 4보다 느렸고(작은 파일 56.7초 대 36.0초),
        // 16이 더 빨랐지만(22.8초) 실제 NAS·HDD 공유에서는 확인하지 못했다.
        DeviceKind.Network => 4,
        _ => 4
    };

    /// <summary>같은 장치끼리 묶을 열쇠(드라이브 루트 또는 \\서버\공유).</summary>
    public static string VolumeKey(string path) => Path.GetPathRoot(path) ?? path;

    public static DeviceKind KindOf(string path) => Cache.GetOrAdd(VolumeKey(path), Detect);

    private static DeviceKind Detect(string root)
    {
        if (root.StartsWith(@"\\", StringComparison.Ordinal))
            return DeviceKind.Network;
        try
        {
            var drive = new DriveInfo(root);
            if (drive.DriveType == DriveType.Network)
                return DeviceKind.Network;
        }
        catch (ArgumentException)
        {
            return DeviceKind.Unknown;
        }

        using var volume = CreateFileW($@"\\.\{root.TrimEnd('\\')}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (volume.IsInvalid)
            return DeviceKind.Unknown;

        var query = new StoragePropertyQuery { PropertyId = 7 /* StorageDeviceSeekPenaltyProperty */, QueryType = 0 };
        if (!DeviceIoControl(volume, 0x2D1400 /* IOCTL_STORAGE_QUERY_PROPERTY */, ref query, Marshal.SizeOf<StoragePropertyQuery>(),
                out var seek, Marshal.SizeOf<DeviceSeekPenaltyDescriptor>(), out _, IntPtr.Zero))
            return DeviceKind.Unknown;
        return seek.IncursSeekPenalty ? DeviceKind.Hdd : DeviceKind.Ssd;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StoragePropertyQuery
    {
        public int PropertyId;
        public int QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceSeekPenaltyDescriptor
    {
        public uint Version;
        public uint Size;
        [MarshalAs(UnmanagedType.U1)] public bool IncursSeekPenalty;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref StoragePropertyQuery input, int inputSize,
        out DeviceSeekPenaltyDescriptor output, int outputSize, out int returned, IntPtr overlapped);
}
