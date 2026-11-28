using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.ViewModels.Duplicate;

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
    }

    private async Task<bool> ConfirmPurgeAsync(StagedBatch batch)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return false;

        var dialog = new Window
        {
            Title = "보관함 비우기 확인",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var cancel = new Button { Content = "취소", IsCancel = true, IsDefault = true };
        var purge = new Button { Content = "휴지통으로 비우기" };
        cancel.Click += (_, _) => dialog.Close(false);
        purge.Click += (_, _) => dialog.Close(true);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        buttons.Children.Add(cancel);
        buttons.Children.Add(purge);

        var content = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        content.Children.Add(new TextBlock
        {
            Text = $"{batch.Started:yyyy-MM-dd HH:mm} 작업의 파일 {batch.Files:N0}개를 휴지통으로 보냅니다. " +
                   "휴지통은 Windows 설정에 따라 30일 뒤나 용량이 차면 자동으로 비워져, 그 뒤에는 되돌릴 수 없습니다.",
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(buttons);
        dialog.Content = content;

        return await dialog.ShowDialog<bool>(owner);
    }
}
