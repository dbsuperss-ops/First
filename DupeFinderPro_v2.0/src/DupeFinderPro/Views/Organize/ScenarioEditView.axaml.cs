using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DupeFinderPro.ViewModels.Organize;

namespace DupeFinderPro.Views.Organize;

public partial class ScenarioEditView : UserControl
{
    /// <summary>본문(좌우 여백 40씩을 뺀 폭)이 이보다 좁으면 분류 규칙 칸을 기본 정보 아래로 내린다.</summary>
    private const double TwoColumnMinContentWidth = 1100;
    private const double PageSideMargins = 80;

    public ScenarioEditView()
    {
        InitializeComponent();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
                Classes.Set("narrow", Bounds.Width - PageSideMargins < TwoColumnMinContentWidth);
        };
    }

    private async void BrowseSourceFolder_Click(object? sender, RoutedEventArgs e)
    {
        var path = await PickFolderAsync();
        if (path is not null && DataContext is ScenarioEditViewModel vm)
            vm.SourceFolder = path;
    }

    private async void BrowseTargetFolder_Click(object? sender, RoutedEventArgs e)
    {
        var path = await PickFolderAsync();
        if (path is not null && DataContext is ScenarioEditViewModel vm)
            vm.TargetFolder = path;
    }

    private async Task<string?> PickFolderAsync()
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null) return null;

            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { Title = "폴더 선택", AllowMultiple = false });

            if (folders.Count == 0) return null;
            var uri = folders[0].Path;
            return uri?.IsAbsoluteUri == true ? uri.LocalPath : uri?.OriginalString;
        }
        catch { return null; }
    }
}
