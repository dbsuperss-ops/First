using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DupeFinderPro.Controls;

namespace DupeFinderPro.Views;

/// <summary>
/// 확인 창의 공통 틀: 흰 종이 한 장, 장식 없음. 확인 창에는 마녀를 넣지 않는다.
/// 기본 버튼(Enter)은 늘 "취소"이고, 창이 열리면 취소에 초점이 간다.
/// </summary>
internal static class DialogChrome
{
    public static Window Create(string title, double width) => new()
    {
        Title = title,
        Width = width,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Background = Brush("CardBrush"),
        ShowInTaskbar = false
    };

    public static TextBlock Title(string text) => new()
    {
        Text = text,
        FontSize = Num("TextH2"),
        FontWeight = FontWeight.SemiBold,
        Foreground = Brush("InkBrush"),
        TextWrapping = TextWrapping.Wrap
    };

    public static TextBlock Body(string text) => new()
    {
        Text = text,
        Foreground = Brush("Ink2Brush"),
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 25
    };

    /// <summary>취소 버튼: 기본 버튼(Enter·Esc), 초점 테두리를 늘 보인다.</summary>
    public static Button Cancel()
    {
        var b = new Button { Content = "취소", IsCancel = true, IsDefault = true };
        b.Classes.Add("secondary");
        b.Classes.Add("is-default");
        return b;
    }

    public static Button IconButton(string text, string iconKey, params string[] classes)
    {
        var b = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new Icon { Data = Geometry(iconKey) },
                    new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        foreach (var c in classes)
            b.Classes.Add(c);
        return b;
    }

    /// <summary>경고 패널: warn-wash 바탕 + 아이콘 + 굵은 첫 문장.</summary>
    public static Border Warning(string text)
    {
        var cut = text.IndexOf(". ", StringComparison.Ordinal);
        var lead = cut > 0 ? text[..(cut + 1)] : text;
        var rest = cut > 0 ? text[(cut + 1)..] : string.Empty;

        var words = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = Num("TextSm"), Foreground = Brush("Ink2Brush") };
        words.Inlines!.Add(new Avalonia.Controls.Documents.Run(lead) { FontWeight = FontWeight.SemiBold, Foreground = Brush("InkBrush") });
        if (rest.Length > 0)
            words.Inlines.Add(new Avalonia.Controls.Documents.Run(rest));

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
        grid.Children.Add(new Icon
        {
            Data = Geometry("IconAlert"), Width = 18, Height = 18,
            Foreground = Brush("WarnBrush"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);

        var border = new Border { Child = grid };
        border.Classes.Add("panel");
        border.Classes.Add("warn");
        return border;
    }

    /// <summary>되돌릴 수 없는 동작 앞의 확인 창. 기본 버튼(Enter)은 "취소", 확인 버튼은 danger.</summary>
    public static async Task<bool> ConfirmAsync(Control from, string title, string body, string action)
    {
        if (TopLevel.GetTopLevel(from) is not Window owner) return false;

        var dialog = Create(title, 480);
        var cancel = Cancel();
        var ok = IconButton(action, "IconTrash", "danger");
        cancel.Click += (_, _) => dialog.Close(false);
        ok.Click += (_, _) => dialog.Close(true);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 12 };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var content = new StackPanel { Margin = new Thickness(40), Spacing = 24 };
        content.Children.Add(Title(title));
        content.Children.Add(Body(body));
        content.Children.Add(buttons);
        dialog.Content = content;
        dialog.Opened += (_, _) => cancel.Focus();
        return await dialog.ShowDialog<bool>(owner);
    }

    public static IBrush? Brush(string key) =>
        Avalonia.Application.Current!.TryGetResource(key, null, out var v) ? v as IBrush : null;

    public static Geometry? Geometry(string key) =>
        Avalonia.Application.Current!.TryGetResource(key, null, out var v) ? v as Geometry : null;

    public static double Num(string key) =>
        Avalonia.Application.Current!.TryGetResource(key, null, out var v) && v is double d ? d : 16;
}
