using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DupeFinderPro.Controls;

namespace DupeFinderPro.Views;

public partial class MainWindow : Window
{
    /// <summary>이보다 좁으면(60rem) 사이드바를 접고 위쪽 막대의 [메뉴]로 연다.</summary>
    private const double NarrowWidth = 960;
    private bool? _narrow;

    public MainWindow()
    {
        InitializeComponent();
        // Windows "애니메이션 효과"가 꺼져 있으면 버튼이 뜨고 내려가지 않는다.
        Classes.Set("reduce-motion", MotionSettings.ReduceMotion);

        PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
                ApplyWidth(Bounds.Width);
        };
        MenuToggle.IsCheckedChanged += (_, _) => UpdateMenu();
        // 좁은 창에서 메뉴로 화면을 고르면 메뉴를 닫는다.
        SideBar.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (_narrow == true && e.Source is Button { Classes: var c } && c.Contains("nav-item"))
                MenuToggle.IsChecked = false;
        }, RoutingStrategies.Bubble);
    }

    private void ApplyWidth(double width)
    {
        var narrow = width > 0 && width < NarrowWidth;
        if (_narrow == narrow) return;
        _narrow = narrow;

        RootGrid.ColumnDefinitions[0].Width = narrow ? new GridLength(0) : new GridLength(232);
        TopBar.IsVisible = narrow;

        // 넓은 창: 사이드바는 왼쪽 열 전체. 좁은 창: 본문 위 덮개(왼쪽에 붙음).
        Grid.SetColumn(SideBar, narrow ? 1 : 0);
        Grid.SetRow(SideBar, narrow ? 1 : 0);
        Grid.SetRowSpan(SideBar, narrow ? 1 : 2);
        SideBar.HorizontalAlignment = narrow ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Stretch;
        SideBar.Width = narrow ? 260 : double.NaN;
        SideBar.ZIndex = narrow ? 10 : 0;
        SideBar.BoxShadow = narrow
            ? (this.TryFindResource("ShadowCard", out var sh) && sh is Avalonia.Media.BoxShadows b ? b : default)
            : default;

        Grid.SetRow(ContentHost, narrow ? 1 : 0);
        Grid.SetRowSpan(ContentHost, narrow ? 1 : 2);

        if (!narrow) MenuToggle.IsChecked = false;
        UpdateMenu();
    }

    private void UpdateMenu() =>
        SideBar.IsVisible = _narrow != true || MenuToggle.IsChecked == true;
}
