using Avalonia.Controls;

namespace DupeFinderPro.Views;

public partial class HomeView : UserControl
{
    /// <summary>화면 폭이 이보다 작으면(창 약 1130px 미만) 두 카드를 위아래로 쌓는다.</summary>
    private const double NarrowWidth = 900;

    public HomeView()
    {
        InitializeComponent();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
                Classes.Set("narrow", Bounds.Width < NarrowWidth);
        };
    }
}
