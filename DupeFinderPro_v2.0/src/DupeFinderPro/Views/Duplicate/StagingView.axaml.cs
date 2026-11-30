using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.ViewModels.Duplicate;
using DupeFinderPro.Views;

namespace DupeFinderPro.Views.Duplicate;

public partial class StagingView : UserControl
{
    public StagingView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is StagingViewModel vm)
                vm.ConfirmPurgeAsync = ConfirmPurgeAsync;
        };
        // 창 최소 폭 부근에서는 동작 버튼을 위아래로 쌓아 보관 폴더 열의 자리를 남긴다.
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < NarrowWidth);
    }

    private const double NarrowWidth = 900;

    private async Task<bool> ConfirmPurgeAsync(StagedBatch batch)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return false;

        // 확인 창에는 마녀를 넣지 않는다. 기본 버튼(Enter)은 "취소"다.
        var dialog = DialogChrome.Create("보관함 비우기 확인", 480);
        var cancel = DialogChrome.Cancel();
        var purge = DialogChrome.IconButton("휴지통으로 비우기", "IconTrash", "danger");
        cancel.Click += (_, _) => dialog.Close(false);
        purge.Click += (_, _) => dialog.Close(true);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 12 };
        buttons.Children.Add(cancel);
        buttons.Children.Add(purge);

        var content = new StackPanel { Margin = new Thickness(40), Spacing = 24 };
        content.Children.Add(DialogChrome.Title("보관함 비우기 확인"));
        content.Children.Add(DialogChrome.Body(
            $"{batch.Started:yyyy-MM-dd HH:mm} 작업의 파일 {batch.Files:N0}개를 휴지통으로 보냅니다. " +
            "휴지통은 Windows 설정에 따라 30일 뒤나 용량이 차면 자동으로 비워져, 그 뒤에는 되돌릴 수 없습니다."));
        content.Children.Add(buttons);
        dialog.Content = content;
        dialog.Opened += (_, _) => cancel.Focus();

        return await dialog.ShowDialog<bool>(owner);
    }
}
