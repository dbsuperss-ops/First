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
using DupeFinderPro.Views;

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
            {
                vm.ConfirmPlanAsync = ConfirmPlanAsync;
                // 경로를 외부로 보내기 전에 한 번 묻는다(앱을 켤 때마다 한 번). 기본 버튼은 취소다.
                vm.ConfirmAdvisorSendAsync = () => DialogChrome.ConfirmAsync(this,
                    "파일 경로를 LLM으로 보낼까요?",
                    "추천을 받으려면 그룹의 파일 경로, 크기, 수정·만든 날짜를 고른 방식(Jev, agy CLI, Anthropic API 중 하나)으로 보냅니다. Jev가 확신하지 못해 agy로 다시 묻는 그룹은 agy로도 보냅니다. " +
                    "경로에는 폴더 이름과 파일 이름이 그대로 들어 있습니다. 파일 내용은 보내지 않습니다. " +
                    "사용량은 그 계정(OpenRouter 키, agy 로그인 계정, API 키의 계정)에 잡힙니다.",
                    "보내고 추천 받기");
            }
        };
        // 창 폭에 따라 배치를 바꾼다: 좁으면 미리보기는 덮개, 목록이 좁으면 처리 방식 칸을 아래 줄로.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
                Classes.Set("narrow", Bounds.Width < NarrowWidth);
        };
        ListHost.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
                Classes.Set("narrow-list", ListHost.Bounds.Width < NarrowListWidth);
        };
    }

    /// <summary>결과 화면 폭이 이보다 작으면(창 약 1200px 미만) 미리보기를 덮개로 띄운다.</summary>
    private const double NarrowWidth = 960;
    /// <summary>목록 폭이 이보다 작으면 파일 줄의 처리 방식 칸을 이름 아래 줄로 내린다.</summary>
    private const double NarrowListWidth = 780;

    private void ClosePreview_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ResultsViewModel vm)
            vm.HasSelectedFile = false;
    }

    /// <summary>파일 줄 경로의 "전체 경로 복사".</summary>
    private async void CopyPath_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: FileEntryViewModel file }) return;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(file.FullPath);
    }

    /// <summary>
    /// 계획 요약을 보여 주고 동의를 받는다. 규모가 크면 파일 수를 직접 입력해야 확인 버튼이 켜진다.
    /// 기본 버튼은 "취소"다. 확인 창에는 마녀를 넣지 않는다.
    /// </summary>
    private async Task<bool> ConfirmPlanAsync(PlanSummary plan)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return false;

        var toStaging = plan.Mode == CleanupMode.Staging;
        var title = toStaging ? "보관함으로 옮기기 확인" : "휴지통으로 보내기 확인";
        var confirmText = toStaging ? "보관함으로 옮기기" : "휴지통으로 보내기";
        var dialog = DialogChrome.Create(title, 600);

        var cancel = DialogChrome.Cancel();
        // 확인 버튼은 primary다. 숫자 입력이 필요하면 맞게 입력할 때까지 꺼져 있다(꺼진 모양은 paper-3).
        var confirm = DialogChrome.IconButton(confirmText, toStaging ? "IconArchive" : "IconTrash", "primary");
        var save = DialogChrome.IconButton("계획 저장(JSON)…", "IconSave", "quiet");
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

        var content = new StackPanel { Margin = new Thickness(40), Spacing = 24 };
        content.Children.Add(DialogChrome.Title(title));
        content.Children.Add(DialogChrome.Body(toStaging
            ? "같은 드라이브의 보관함(.DupeFinderPro-Staging)으로 옮깁니다. 보관함에서 되돌리거나 직접 비울 수 있습니다."
            : "휴지통으로 보냅니다. 휴지통에 넣을 수 없는 위치의 파일은 지우지 않고 남겨 둡니다."));

        // 규모: 그룹 · 파일 · 용량
        var scale = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 40 };
        scale.Children.Add(Figure($"{plan.Groups:N0}", "그룹"));
        scale.Children.Add(Figure($"{plan.Files:N0}", "파일"));
        scale.Children.Add(Figure(FormatBytes(plan.Bytes), "용량"));
        content.Children.Add(new Border
        {
            BorderBrush = DialogChrome.Brush("RuleBrush"),
            BorderThickness = new Thickness(0, 1, 0, 1),
            Padding = new Thickness(0, 16),
            Child = scale
        });

        // 폴더별 줄 (많은 순 최대 10줄)
        var lines = new StackPanel();
        foreach (var line in plan.ByFolder.Take(10))
            lines.Children.Add(FolderRow(line.Folder, line.Files, line.Bytes, more: false));
        if (plan.ByFolder.Count > 10)
        {
            var rest = plan.ByFolder.Skip(10).ToList();
            lines.Children.Add(FolderRow($"… 외 폴더 {rest.Count:N0}개", rest.Sum(l => l.Files), rest.Sum(l => l.Bytes), more: true));
        }
        content.Children.Add(lines);

        foreach (var warning in plan.Warnings)
            content.Children.Add(DialogChrome.Warning(warning));

        var typedRequired = PlanSummary.NeedsTypedConfirmation(plan);
        if (typedRequired)
        {
            confirm.IsEnabled = false;
            var typed = new TextBox { Width = 180, MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left };
            typed.Classes.Add("input");
            // 쉼표를 붙여 입력해도 같은 숫자로 본다. 숫자가 정확히 같아야 켜진다.
            typed.TextChanged += (_, _) =>
                confirm.IsEnabled = (typed.Text ?? string.Empty).Replace(",", "").Trim() == plan.Files.ToString();
            var label = new TextBlock
            {
                Text = $"처리할 파일 수({plan.Files:N0})를 입력해야 확인 버튼이 켜집니다.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = DialogChrome.Num("TextSm"),
                FontWeight = FontWeight.Medium
            };
            content.Children.Add(new StackPanel { Spacing = 8, Children = { label, typed } });
        }

        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 12 };
        actions.Children.Add(save);
        Grid.SetColumn(cancel, 2);
        Grid.SetColumn(confirm, 3);
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        content.Children.Add(actions);

        content.Children.Add(new TextBlock
        {
            Text = "Enter 키는 \"취소\"를 누릅니다." +
                   (typedRequired ? $" 파일 수를 맞게 입력하면 \"{confirmText}\"가 켜집니다." : string.Empty),
            TextWrapping = TextWrapping.Wrap,
            FontSize = DialogChrome.Num("TextXs"),
            Foreground = DialogChrome.Brush("MutedBrush"),
            Margin = new Thickness(0, -8, 0, 0)
        });

        dialog.Content = new ScrollViewer { Content = content, MaxHeight = Math.Max(400, owner.Bounds.Height - 40) };
        dialog.Opened += (_, _) => cancel.Focus();
        return await dialog.ShowDialog<bool>(owner);
    }

    private static StackPanel Figure(string value, string label) => new()
    {
        Spacing = 2,
        Children =
        {
            new TextBlock
            {
                Text = value, FontSize = DialogChrome.Num("TextH1"), FontWeight = FontWeight.SemiBold,
                FontFeatures = new FontFeatureCollection { FontFeature.Parse("+tnum") }
            },
            new TextBlock { Text = label, FontSize = DialogChrome.Num("TextSm"), Foreground = DialogChrome.Brush("MutedBrush") }
        }
    };

    private static Border FolderRow(string folder, int files, long bytes, bool more)
    {
        var ink = DialogChrome.Brush(more ? "MutedBrush" : "InkBrush");
        var ink2 = DialogChrome.Brush(more ? "MutedBrush" : "Ink2Brush");
        var size = DialogChrome.Num("TextSm");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,72,84"), ColumnSpacing = 16 };
        grid.Children.Add(new TextBlock { Text = folder, TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = ink });
        var count = new TextBlock { Text = $"{files:N0}개", FontSize = size, Foreground = ink2, TextAlignment = TextAlignment.Right };
        var amount = new TextBlock { Text = FormatBytes(bytes), FontSize = size, Foreground = ink2, TextAlignment = TextAlignment.Right };
        Grid.SetColumn(count, 1);
        Grid.SetColumn(amount, 2);
        grid.Children.Add(count);
        grid.Children.Add(amount);
        return new Border
        {
            Padding = new Thickness(0, 8),
            BorderBrush = DialogChrome.Brush("RuleBrush"),
            BorderThickness = new Thickness(0, 0, 0, more ? 0 : 1),
            Child = grid
        };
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
