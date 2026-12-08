using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DupeFinderPro.ViewModels.Tidy;

namespace DupeFinderPro.Views.Tidy;

public partial class TidyView : UserControl
{
    public TidyView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not TidyViewModel vm) return;
            vm.ConfirmSendAsync = count => DialogChrome.ConfirmAsync(this,
                "파일 경로를 Jev로 보낼까요?",
                $"확인 필요 파일 {count:N0}개의 경로, 이름, 크기, 날짜를 OpenRouter를 거쳐 TypeSafe의 Jev로 보냅니다. " +
                "파일 내용은 보내지 않습니다. 사용료는 저장한 OpenRouter 계정에 청구됩니다. " +
                "받은 판정은 표시만 하고, 파일을 고르거나 옮기지 않습니다.",
                "보내고 판정 받기");
            vm.ConfirmMoveAsync = (count, bytes) => DialogChrome.ConfirmAsync(this,
                "고른 파일을 보관함으로 옮길까요?",
                $"파일 {count:N0}개({FormatBytes(bytes)})를 같은 드라이브의 보관함으로 옮깁니다. 지우지 않으며, " +
                "보관함에서 원래 자리로 되돌릴 수 있습니다. 살펴본 뒤에 바뀐 파일은 옮기지 않습니다.",
                "보관함으로 옮기기");
        };
    }

    private async void BrowseFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top || DataContext is not TidyViewModel vm) return;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "살펴볼 폴더", AllowMultiple = false });
        if (folders is [var f, ..] && f.TryGetLocalPath() is { } path)
            vm.FolderPath = path;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576) return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024) return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }
}
