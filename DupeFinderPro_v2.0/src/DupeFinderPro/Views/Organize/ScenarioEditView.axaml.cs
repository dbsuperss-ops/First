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
        var paths = await PickFoldersAsync(allowMultiple: true);
        if (paths.Count > 0 && DataContext is ScenarioEditViewModel vm)
            vm.SourceFolder = string.Join("; ", paths);
    }

    private async void BrowseTargetFolder_Click(object? sender, RoutedEventArgs e)
    {
        var path = await PickFolderAsync();
        if (path is not null && DataContext is ScenarioEditViewModel vm)
            vm.TargetFolder = path;
    }

    private async Task<string?> PickFolderAsync() =>
        (await PickFoldersAsync(allowMultiple: false)) is [var first, ..] ? first : null;

    private async Task<IReadOnlyList<string>> PickFoldersAsync(bool allowMultiple)
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null) return [];

            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { Title = allowMultiple ? "폴더 선택 (여러 개 선택 가능)" : "폴더 선택", AllowMultiple = allowMultiple });

            return folders
                .Select(f => f.Path?.IsAbsoluteUri == true ? f.Path.LocalPath : f.Path?.OriginalString)
                .OfType<string>()
                .ToList();
        }
        catch { return []; }
    }
}
