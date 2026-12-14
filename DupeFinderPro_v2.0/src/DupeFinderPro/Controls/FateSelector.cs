using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Controls;

/// <summary>
/// 파일 줄의 처리 방식 선택기(유지·이동·격리·삭제). 버튼 4개와 아이콘·글자를 따로 만들지 않고 컨트롤 하나가 직접 그린다.
/// 파일 줄 수천 개에서 컨트롤 수를 크게 줄인다.
/// 고른 칸: 유지 = 짙은 초록, 이동·격리 = 잉크, 삭제 = coral. 이동·격리·삭제는 누르면 바로 처리(삭제는 확인 창)되고,
/// 유지는 선택만 바꾼다. 동작은 각 명령이 정한다.
/// 키보드: Tab으로 들어오면 지금 선택된 칸에 초점, ←/→로 옮기고 Enter·Space로 누른다.
/// </summary>
public sealed class FateSelector : Control
{
    public static readonly StyledProperty<FileAction> SelectedProperty =
        AvaloniaProperty.Register<FateSelector, FileAction>(nameof(Selected));
    public static readonly StyledProperty<ICommand?> KeepCommandProperty =
        AvaloniaProperty.Register<FateSelector, ICommand?>(nameof(KeepCommand));
    public static readonly StyledProperty<ICommand?> MoveCommandProperty =
        AvaloniaProperty.Register<FateSelector, ICommand?>(nameof(MoveCommand));
    public static readonly StyledProperty<ICommand?> QuarantineCommandProperty =
        AvaloniaProperty.Register<FateSelector, ICommand?>(nameof(QuarantineCommand));
    public static readonly StyledProperty<ICommand?> DeleteCommandProperty =
        AvaloniaProperty.Register<FateSelector, ICommand?>(nameof(DeleteCommand));
    public static readonly StyledProperty<FontFamily> FontFamilyProperty =
        TextElement.FontFamilyProperty.AddOwner<FateSelector>();

    public FileAction Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public ICommand? KeepCommand { get => GetValue(KeepCommandProperty); set => SetValue(KeepCommandProperty, value); }
    public ICommand? MoveCommand { get => GetValue(MoveCommandProperty); set => SetValue(MoveCommandProperty, value); }
    public ICommand? QuarantineCommand { get => GetValue(QuarantineCommandProperty); set => SetValue(QuarantineCommandProperty, value); }
    public ICommand? DeleteCommand { get => GetValue(DeleteCommandProperty); set => SetValue(DeleteCommandProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    private static readonly string[] Labels = ["유지", "이동", "격리", "삭제"];
    private static readonly string[] IconKeys = ["IconCheck", "IconArrowRight", "IconShield", "IconTrash"];
    private static readonly string[] Tips =
    [
        "이 파일을 남깁니다",
        "이동 대상 폴더로 바로 옮깁니다",
        "격리 폴더로 바로 옮깁니다",
        "확인 창을 거쳐 보관함(또는 휴지통)으로 보냅니다"
    ];

    private const double Pad = 2, Gap = 2, OuterRadius = 0, InnerRadius = 0;

    private int _hover = -1, _pressed = -1, _focus = -1;
    private bool _keyboardFocus;

    static FateSelector()
    {
        AffectsRender<FateSelector>(SelectedProperty, FontFamilyProperty, IsEnabledProperty);
        FocusableProperty.OverrideDefaultValue<FateSelector>(true);
        HeightProperty.OverrideDefaultValue<FateSelector>(40);
        CursorProperty.OverrideDefaultValue<FateSelector>(new Cursor(StandardCursorType.Hand));
    }

    public FateSelector() => UpdateName();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedProperty)
            UpdateName();
    }

    private void UpdateName() =>
        AutomationProperties.SetName(this, $"처리 방식, 지금 {Labels[IndexOf(Selected)]}");

    private static int IndexOf(FileAction action) => action switch
    {
        FileAction.MoveToFolder => 1,
        FileAction.Quarantine => 2,
        FileAction.Delete => 3,
        _ => 0
    };

    private ICommand? CommandAt(int i) => i switch
    {
        0 => KeepCommand,
        1 => MoveCommand,
        2 => QuarantineCommand,
        3 => DeleteCommand,
        _ => null
    };

    private Rect SegmentRect(int i)
    {
        var w = (Bounds.Width - Pad * 2 - Gap * 3) / 4;
        return new Rect(Pad + i * (w + Gap), Pad, Math.Max(0, w), Math.Max(0, Bounds.Height - Pad * 2));
    }

    private int HitTest(Point p)
    {
        for (var i = 0; i < 4; i++)
            if (SegmentRect(i).Contains(p))
                return i;
        return -1;
    }

    private void Invoke(int i)
    {
        if (!IsEnabled || CommandAt(i) is not { } cmd || !cmd.CanExecute(null))
            return;
        cmd.Execute(null);
    }

    // ── 마우스 ────────────────────────────────────────────────────────
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var hit = HitTest(e.GetPosition(this));
        if (hit == _hover) return;
        _hover = hit;
        ToolTip.SetTip(this, hit >= 0 ? Tips[hit] : null);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        _pressed = -1;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressed = HitTest(e.GetPosition(this));
        _keyboardFocus = false;
        e.Handled = _pressed >= 0;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var hit = HitTest(e.GetPosition(this));
        var pressed = _pressed;
        _pressed = -1;
        InvalidateVisual();
        if (hit >= 0 && hit == pressed)
        {
            e.Handled = true;
            Invoke(hit);
        }
    }

    // ── 키보드 ────────────────────────────────────────────────────────
    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        _keyboardFocus = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        _focus = IndexOf(Selected);
        InvalidateVisual();
    }

    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        _keyboardFocus = false;
        _focus = -1;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Left when _focus > 0:
                _focus--;
                break;
            case Key.Right when _focus < 3:
                _focus++;
                break;
            case Key.Enter or Key.Space when _focus >= 0:
                Invoke(_focus);
                break;
            default:
                return;
        }
        _keyboardFocus = true;
        e.Handled = true;
        InvalidateVisual();
    }

    // ── 그리기 ────────────────────────────────────────────────────────
    private IBrush? Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var v) ? v as IBrush : null;

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var outer = new RoundedRect(new Rect(Bounds.Size).Deflate(0.5), OuterRadius);
        context.DrawRectangle(Brush("Paper3Brush"), new Pen(Brush("Rule2Brush"), 1), outer);

        var selected = IndexOf(Selected);
        var ink = Brush("InkBrush");
        var ink2 = Brush("Ink2Brush");
        var paper = Brush("PaperBrush");

        // 칸 사이 1px rule 선
        var rule = new Pen(Brush("RuleBrush"), 1);
        for (var k = 1; k < 4; k++)
        {
            var a = SegmentRect(k);
            var xLine = Math.Round(a.X - Gap / 2) + 0.5;
            context.DrawLine(rule, new Point(xLine, Pad), new Point(xLine, Bounds.Height - Pad));
        }

        for (var i = 0; i < 4; i++)
        {
            var r = SegmentRect(i);
            IBrush? fill = null;
            var text = ink2;
            var weight = FontWeight.Medium;

            if (i == selected)
            {
                weight = FontWeight.SemiBold;
                (fill, text) = i switch
                {
                    0 => (Brush("AccentBrush"), Brush("AccentInkBrush")),
                    1 => (Brush("Accent2Brush"), Brush("OnPrimaryBrush")),
                    2 => (Brush("YellowBrush"), ink),
                    _ => (Brush("Accent3Brush"), Brush("AccentInkBrush"))
                };
            }
            else if (IsEnabled && (i == _hover || i == _pressed))
            {
                fill = paper;
                text = ink;
            }

            if (fill is not null)
                context.DrawRectangle(fill, null, new RoundedRect(r, InnerRadius));

            if (_keyboardFocus && i == _focus)
                context.DrawRectangle(null, new Pen(Brush("FocusBrush"), 2), new RoundedRect(r.Deflate(1), 0));

            DrawLabel(context, r, i, text, weight);
        }
    }

    private void DrawLabel(DrawingContext context, Rect r, int i, IBrush? brush, FontWeight weight)
    {
        if (brush is null) return;
        var typeface = new Typeface(FontFamily, FontStyle.Normal, weight);
        var label = new FormattedText(Labels[i], CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 12, brush);

        const double iconSize = 14, iconGap = 4;
        var total = iconSize + iconGap + label.Width;
        var x = r.X + Math.Max(0, (r.Width - total) / 2);
        var cy = r.Y + r.Height / 2;

        if (this.TryFindResource(IconKeys[i], ActualThemeVariant, out var g) && g is Geometry icon)
        {
            var scale = iconSize / 24.0;
            using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(x, cy - iconSize / 2)))
                context.DrawGeometry(null, new Pen(brush, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), icon);
        }
        context.DrawText(label, new Point(x + iconSize + iconGap, cy - label.Height / 2));
    }
}
