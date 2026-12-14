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
            {
                vm.ConfirmPurgeAsync = ConfirmPurgeAsync;
                vm.ConfirmPurgeAllAsync = ConfirmPurgeAllAsync;
            }
        };
        // 창 최소 폭 부근에서는 동작 버튼을 위아래로 쌓아 보관 폴더 열의 자리를 남긴다.
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < NarrowWidth);
    }

    private const double NarrowWidth = 900;

    private Task<bool> ConfirmPurgeAllAsync(int batches, int files, long bytes) =>
        ShowPurgeDialogAsync("보관함 전체 비우기 확인", "전체 휴지통으로 비우기",
            $"작업 {batches:N0}건, 파일 {files:N0}개({FormatBytes(bytes)})를 모두 휴지통으로 보냅니다. " +
            "휴지통은 Windows 설정에 따라 30일 뒤나 용량이 차면 자동으로 비워져, 그 뒤에는 되돌릴 수 없습니다.");

    private Task<bool> ConfirmPurgeAsync(StagedBatch batch) =>
        ShowPurgeDialogAsync("보관함 비우기 확인", "휴지통으로 비우기",
            $"{batch.Started:yyyy-MM-dd HH:mm} 작업에서 선택한 보관 위치의 파일 {batch.Files:N0}개를 휴지통으로 보냅니다.\n" +
            $"{batch.Folder}\n\n" +
            "휴지통은 Windows 설정에 따라 30일 뒤나 용량이 차면 자동으로 비워져, 그 뒤에는 되돌릴 수 없습니다.");

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576) return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024) return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }

    private async Task<bool> ShowPurgeDialogAsync(string title, string action, string body)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return false;

        // 확인 창에는 마녀를 넣지 않는다. 기본 버튼(Enter)은 "취소"다.
        var dialog = DialogChrome.Create(title, 480);
        var cancel = DialogChrome.Cancel();
        var purge = DialogChrome.IconButton(action, "IconTrash", "danger");
        cancel.Click += (_, _) => dialog.Close(false);
        purge.Click += (_, _) => dialog.Close(true);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 12 };
        buttons.Children.Add(cancel);
        buttons.Children.Add(purge);

        var content = new StackPanel { Margin = new Thickness(40), Spacing = 24 };
        content.Children.Add(DialogChrome.Title(title));
        content.Children.Add(DialogChrome.Body(body));
        content.Children.Add(buttons);
        dialog.Content = content;
        dialog.Opened += (_, _) => cancel.Focus();

        return await dialog.ShowDialog<bool>(owner);
    }
}
