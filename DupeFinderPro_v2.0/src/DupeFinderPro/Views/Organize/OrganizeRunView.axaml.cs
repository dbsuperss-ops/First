#pragma warning disable CS0618 // DragEventArgs.Data / DataFormats.Files obsolete in Avalonia 11 preview
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DupeFinderPro.ViewModels.Organize;

namespace DupeFinderPro.Views.Organize;

public partial class OrganizeRunView : UserControl
{
    public OrganizeRunView()
    {
        InitializeComponent();

        var zone = this.FindControl<Panel>("DropZone");
        if (zone is not null)
        {
            DragDrop.SetAllowDrop(zone, true);
            zone.AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
            zone.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
            zone.AddHandler(DragDrop.DropEvent,      OnDrop);
        }

        // 내용 폭이 1000 미만이면 두 칸을 위아래로 쌓는다 (900×600 최소 창 대응).
        Split.SizeChanged += (_, e) => ApplySplitLayout(e.NewSize.Width);
    }

    private bool? _stacked;

    private void ApplySplitLayout(double width)
    {
        var stacked = width < 1000;
        if (_stacked == stacked) return;
        _stacked = stacked;

        if (stacked)
        {
            Split.ColumnDefinitions = new ColumnDefinitions("*");
            Grid.SetColumn(RightPane, 0);
            Grid.SetRow(RightPane, 1);
            RightPane.Margin = new Thickness(0, 24, 0, 0);
        }
        else
        {
            Split.ColumnDefinitions = new ColumnDefinitions("0.9*,1.6*");
            Grid.SetColumn(RightPane, 1);
            Grid.SetRow(RightPane, 0);
            RightPane.Margin = new Thickness(24, 0, 0, 0);
        }
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data.Contains(DataFormats.Files))
        {
            e.DragEffects = DragDropEffects.Copy;
            DropZone.Classes.Set("over", true);
        }
    }

    private void OnDragLeave(object? sender, DragEventArgs e) => DropZone.Classes.Set("over", false);

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DropZone.Classes.Set("over", false);
        if (!e.Data.Contains(DataFormats.Files)) return;

        var files = e.Data.GetFiles();
        if (files is null) return;

        foreach (var item in files)
        {
            if (item is IStorageFolder folder && DataContext is OrganizeRunViewModel vm)
            {
                var path = folder.Path?.IsAbsoluteUri == true
                    ? folder.Path.LocalPath
                    : folder.Path?.OriginalString;

                if (path is not null) vm.SetOverrideFolderCommand.Execute(path);
                break;
            }
        }
    }

    private async void BrowseOverrideFolder_Click(object? sender, RoutedEventArgs e)
    {
        var path = await PickFolderAsync();
        if (path is not null && DataContext is OrganizeRunViewModel vm)
            vm.SetOverrideFolderCommand.Execute(path);
    }

    private async Task<string?> PickFolderAsync()
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null) return null;

            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { Title = "오버라이드 폴더 선택", AllowMultiple = false });

            if (folders.Count == 0) return null;
            var uri = folders[0].Path;
            return uri?.IsAbsoluteUri == true ? uri.LocalPath : uri?.OriginalString;
        }
        catch { return null; }
    }
}
