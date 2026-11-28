#pragma warning disable CS0618 // DataFormats.Files obsolete in Avalonia 11 preview
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.ViewModels.Duplicate;

namespace DupeFinderPro.Views.Duplicate;

public partial class ResultsView : UserControl
{
    private Point _pressPoint;
    private FileEntryViewModel? _pendingDrag;

    public ResultsView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnPointerPressed, handledEventsToo: false);
        AddHandler(PointerMovedEvent, OnPointerMoved, handledEventsToo: false);
        AddHandler(PointerReleasedEvent, (object? _, PointerReleasedEventArgs _) => _pendingDrag = null,
            handledEventsToo: false);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ResultsViewModel vm)
                vm.ConfirmPlanAsync = ConfirmPlanAsync;
        };
    }

    /// <summary>
    /// 계획 요약을 보여 주고 동의를 받는다. 규모가 크면 파일 수를 직접 입력해야 확인 버튼이 켜진다.
    /// 기본 버튼은 "취소"다.
    /// </summary>
    private async Task<bool> ConfirmPlanAsync(PlanSummary plan)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return false;

        var toStaging = plan.Mode == CleanupMode.Staging;
        var dialog = new Window
        {
            Title = toStaging ? "보관함으로 옮기기 확인" : "휴지통으로 보내기 확인",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var cancel = new Button { Content = "취소", IsCancel = true, IsDefault = true };
        var confirm = new Button { Content = toStaging ? "보관함으로 옮기기" : "휴지통으로 보내기" };
        var save = new Button { Content = "계획 저장(JSON)…", Classes = { "secondary" } };
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) => dialog.Close(true);
        save.Click += async (_, _) =>
        {
            var file = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "계획 저장",
                SuggestedFileName = $"dupefinder-plan-{DateTime.Now:yyyyMMdd-HHmmss}.json",
                DefaultExtension = "json"
            });
            if (file?.TryGetLocalPath() is { } path && DataContext is ResultsViewModel vm)
                vm.ExportPendingPlan(path);
        };

        var content = new StackPanel { Margin = new Thickness(20), Spacing = 12 };
        content.Children.Add(new TextBlock
        {
            Text = (toStaging
                       ? "같은 드라이브의 보관함(.DupeFinderPro-Staging)으로 옮깁니다. 보관함에서 되돌리거나 직접 비울 수 있습니다."
                       : "휴지통으로 보냅니다. 휴지통에 넣을 수 없는 위치의 파일은 지우지 않고 남겨 둡니다.") +
                   $"{Environment.NewLine}그룹 {plan.Groups:N0}개 · 파일 {plan.Files:N0}개 · {FormatBytes(plan.Bytes)}",
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeight.SemiBold
        });

        var lines = new StackPanel { Spacing = 2 };
        foreach (var line in plan.ByFolder.Take(10))
            lines.Children.Add(new TextBlock
            {
                Text = $"{line.Folder}  —  {line.Files:N0}개, {FormatBytes(line.Bytes)}",
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 12
            });
        if (plan.ByFolder.Count > 10)
            lines.Children.Add(new TextBlock { Text = $"… 외 폴더 {plan.ByFolder.Count - 10:N0}개", FontSize = 12 });
        content.Children.Add(lines);

        foreach (var warning in plan.Warnings)
            content.Children.Add(new TextBlock
            {
                Text = warning,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.DarkOrange
            });

        if (PlanSummary.NeedsTypedConfirmation(plan))
        {
            confirm.IsEnabled = false;
            var typed = new TextBox { Watermark = plan.Files.ToString() };
            typed.TextChanged += (_, _) => confirm.IsEnabled = typed.Text?.Trim() == plan.Files.ToString();
            content.Children.Add(new TextBlock
            {
                Text = $"처리할 파일 수({plan.Files})를 입력해야 확인 버튼이 켜집니다.",
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(typed);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        content.Children.Add(buttons);
        dialog.Content = content;

        return await dialog.ShowDialog<bool>(owner);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)     return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)         return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }

    private async void BrowseQuarantineFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ResultsViewModel vm) return;
        var folder = await PickFolderAsync();
        if (folder is not null)
            vm.QuarantinePath = folder;
    }

    private async void BrowseMoveToFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ResultsViewModel vm) return;
        var folder = await PickFolderAsync();
        if (folder is not null)
            vm.MoveToPath = folder;
    }

    private async Task<string?> PickFolderAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return null;
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "폴더 선택", AllowMultiple = false });
        return folders is [var f, ..] ? f.TryGetLocalPath() : null;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressPoint = e.GetPosition(this);
        _pendingDrag = FindFileEntryVm(e.Source as Visual);
    }

    private async void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pendingDrag is null) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { _pendingDrag = null; return; }

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _pressPoint.X) < 8 && Math.Abs(pos.Y - _pressPoint.Y) < 8) return;

        var vm = _pendingDrag;
        _pendingDrag = null;
        if (!File.Exists(vm.FullPath)) return;

        var data = new DataObject();
        data.Set(DataFormats.Files, new[] { vm.FullPath });
        await DragDrop.DoDragDrop(e, data, DragDropEffects.Copy | DragDropEffects.Link);
    }

    private static FileEntryViewModel? FindFileEntryVm(Visual? visual)
    {
        var v = visual;
        while (v is not null)
        {
            if (v is Control c && c.DataContext is FileEntryViewModel vm)
                return vm;
            v = v.GetVisualParent();
        }
        return null;
    }
}
