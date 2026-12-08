using System.Globalization;
using Avalonia.Data.Converters;

namespace DupeFinderPro.Controls;

/// <summary>높이를 받아 위쪽 영역에 줄 최대 높이를 돌려주는 변환기.</summary>
public sealed class Fraction(double ratio, double min, double max) : IValueConverter
{
    /// <summary>
    /// 결과 화면 위쪽 영역(진행·패널·요약)의 최대 높이. 본문 높이의 25%이되 96~240px 사이로 둔다.
    /// 창이 높아도 위쪽이 커지지 않아, 그룹 목록이 늘 본문의 대부분을 쓴다. 넘치는 부분은 그 영역 안에서 스크롤한다.
    /// (전에는 max(35%, 높이-360px)이라 창이 높을수록 위쪽이 커지고 목록에는 360px만 남았다.)
    /// </summary>
    public static readonly Fraction TopArea = new(0.25, 96, 240);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d && d > 0 ? Math.Clamp(d * ratio, min, max) : double.PositiveInfinity;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
