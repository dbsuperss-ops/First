using System.Globalization;
using Avalonia.Data.Converters;

namespace DupeFinderPro.Controls;

/// <summary>높이를 받아 위쪽 영역에 줄 최대 높이를 돌려주는 변환기.</summary>
public sealed class Fraction(double ratio, double keepForList) : IValueConverter
{
    /// <summary>
    /// 결과 화면 위쪽 영역(진행·패널·요약·설정)의 최대 높이. 창이 높으면 그룹 목록에 360px을 남기고,
    /// 낮으면(900×600) 본문 높이의 35%까지만 쓴다. 넘치는 부분은 그 영역 안에서 스크롤한다.
    /// </summary>
    public static readonly Fraction TopArea = new(0.35, 360);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d && d > 0 ? Math.Max(d * ratio, d - keepForList) : double.PositiveInfinity;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
