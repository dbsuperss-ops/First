using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Controls;

/// <summary>
/// 파일 분류 열거형 값을 화면에 보일 한국어로 바꾸는 표시 전용 변환기.
/// 바인딩된 값은 그대로 열거형이고, 글자만 바뀐다.
/// </summary>
public sealed class KoreanEnumConverter : IValueConverter
{
    public static readonly KoreanEnumConverter Instance = new();

    public static string ToKorean(object? value) => value switch
    {
        ConflictMode.Rename    => "이름 바꾸기",
        ConflictMode.Skip      => "건너뛰기",
        ConflictMode.Overwrite => "덮어쓰기",

        ConditionLogic.Or  => "하나라도 맞으면",
        ConditionLogic.And => "모두 맞으면",

        ConditionType.Extension => "확장자",
        ConditionType.Keyword   => "키워드",
        ConditionType.Size      => "크기",
        ConditionType.Date      => "날짜",

        ConditionOperator.Equals         => "같음",
        ConditionOperator.NotEquals      => "다름",
        ConditionOperator.Contains       => "포함",
        ConditionOperator.DoesNotContain => "미포함",
        ConditionOperator.StartsWith     => "시작",
        ConditionOperator.EndsWith       => "끝",
        ConditionOperator.Regex          => "정규식",
        ConditionOperator.GreaterThan    => "초과",
        ConditionOperator.LessThan       => "미만",
        ConditionOperator.Year           => "연",
        ConditionOperator.Month          => "월",

        SizeUnit.Bytes => "바이트",
        SizeUnit.KB    => "KB",
        SizeUnit.MB    => "MB",
        SizeUnit.GB    => "GB",

        null => string.Empty,
        _    => value.ToString() ?? string.Empty,
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        ToKorean(value);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// 선택 알약(RadioButton)을 열거형 속성에 묶는 변환기. 값이 ConverterParameter와 같으면 켜짐,
/// 켜질 때만 그 값을 되돌려 준다(꺼질 때는 바꾸지 않음).
/// </summary>
public sealed class EnumIsConverter : IValueConverter
{
    public static readonly EnumIsConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && value.Equals(parameter);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is not null ? parameter : BindingOperations.DoNothing;
}
