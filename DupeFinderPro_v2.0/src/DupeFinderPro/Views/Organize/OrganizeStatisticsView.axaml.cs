using Avalonia;
using Avalonia.Controls;

namespace DupeFinderPro.Views.Organize;

public partial class OrganizeStatisticsView : UserControl
{
    private bool? _twoByTwo;

    public OrganizeStatisticsView()
    {
        InitializeComponent();
        // 숫자 띠가 좁으면(720 미만) 네 칸을 2×2 로 바꾼다 (시안의 좁은 화면 규칙).
        FiguresGrid.SizeChanged += (_, e) => ApplyFiguresLayout(e.NewSize.Width);
    }

    private void ApplyFiguresLayout(double width)
    {
        var twoByTwo = width < 720;
        if (_twoByTwo == twoByTwo) return;
        _twoByTwo = twoByTwo;

        Border[] cells = [Fig0, Fig1, Fig2, Fig3];
        FiguresGrid.ColumnDefinitions = new ColumnDefinitions(twoByTwo ? "*,*" : "*,*,*,*");
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], twoByTwo ? i % 2 : i);
            Grid.SetRow(cells[i], twoByTwo ? i / 2 : 0);
            // 각 줄의 첫 칸은 왼쪽 선 없이 붙인다.
            cells[i].Classes.Set("first", twoByTwo ? i % 2 == 0 : i == 0);
            cells[i].Margin = twoByTwo && i >= 2 ? new Thickness(0, 16, 0, 0) : default;
        }
    }
}
