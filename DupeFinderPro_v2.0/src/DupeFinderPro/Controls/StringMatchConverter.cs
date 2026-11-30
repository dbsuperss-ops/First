using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace DupeFinderPro.Controls;

/// <summary>
/// 문자열 값과 ConverterParameter가 같으면 true. 선택 알약(RadioButton.pill)을 문자열 속성에 묶을 때 쓴다.
/// 되돌릴 때는 켜진 알약의 값만 돌려주고, 꺼진 알약은 아무것도 바꾸지 않는다.
/// </summary>
public sealed class StringMatchConverter : IValueConverter
{
    public static readonly StringMatchConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value as string, parameter as string, StringComparison.Ordinal);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter : BindingOperations.DoNothing;
}
