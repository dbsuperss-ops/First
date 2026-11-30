using System.Runtime.InteropServices;

namespace DupeFinderPro.Controls;

/// <summary>Windows "애니메이션 효과" 설정. 꺼져 있으면 마녀는 정지 그림만, 버튼은 뜨지 않는다.</summary>
public static class MotionSettings
{
    private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, [MarshalAs(UnmanagedType.Bool)] out bool value, uint winIni);

    /// <summary>움직임을 줄여야 하면 true. 설정을 읽지 못하면 움직임을 켠 것으로 본다.</summary>
    public static bool ReduceMotion
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return false;
            try
            {
                return SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out var enabled, 0) && !enabled;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }
    }
}
