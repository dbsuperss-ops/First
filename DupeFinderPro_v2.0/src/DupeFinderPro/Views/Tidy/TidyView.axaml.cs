using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DupeFinderPro.ViewModels.Tidy;

namespace DupeFinderPro.Views.Tidy;

public partial class TidyView : UserControl
{
    public TidyView()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnFolderDragOver);
        AddHandler(DragDrop.DropEvent, OnFolderDrop);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not TidyViewModel vm) return;
            vm.ConfirmSendAsync = count => DialogChrome.ConfirmAsync(this,
                "파일 경로를 Jev로 보낼까요?",
                $"파일 {count:N0}개의 경로, 이름, 크기, 날짜를 TypeSafe의 Jev로 보냅니다. " +
                "프로그램 파일과 최근 30일 안에 쓴 파일은 보내지 않습니다. 파일 내용은 보내지 않습니다. " +
                "사용료는 저장한 키의 계정에 청구되고, 많으면 오래 걸립니다(처리 중에 취소할 수 있습니다). " +
                "받은 판정은 표시만 하고, 파일을 고르거나 옮기지 않습니다.",
                "보내고 판정 받기");
            vm.ConfirmEscalateAsync = count => DialogChrome.ConfirmAsync(this,
                "확신이 낮은 파일을 agy로 다시 물을까요?",
                $"Jev가 확신하지 못한 파일 {count:N0}개의 경로, 이름, 크기, 날짜를 이 PC의 agy CLI(로그인한 계정)로 보냅니다. " +
                "파일 내용은 보내지 않고, agy는 파일을 고치지 못하는 모드로 돕니다. 30개씩 묶어 보내며 몇 분 걸릴 수 있습니다. " +
                "받은 판정은 표시만 하고, 파일을 고르거나 옮기지 않습니다.",
                "보내고 다시 판정");
            vm.ConfirmAllAsync = count => DialogChrome.ConfirmAsync(this,
                "모든 파일을 Jev와 agy에 한 번씩 보낼까요?",
                $"프로그램 파일, 최근 파일, 같은 파일 사본까지 파일 {count:N0}개 전부의 경로, 이름, 크기, 날짜를 먼저 TypeSafe의 Jev로, 이어서 이 PC의 agy CLI로 보냅니다. " +
                "파일 내용은 보내지 않습니다. 사용료는 저장한 키의 계정에 청구되고 많으면 오래 걸립니다(처리 중에 취소할 수 있습니다). " +
                "평소 판정 대상인 파일만 화면 판정이 바뀌고, 나머지와 agy 답은 판정 저장 폴더의 CSV에만 남습니다. 파일을 고르거나 옮기지 않습니다.",
                "전부 보내고 판정 받기");
            vm.ConfirmCompareAsync = count => DialogChrome.ConfirmAsync(this,
                "비교를 위해 agy에도 물을까요?",
                $"Jev 신뢰도 시험용으로, Jev가 답한 파일 중 아직 agy에 묻지 않은 {count:N0}개를 agy에도 보냅니다(경로, 이름, 크기, 날짜만, 파일 내용은 보내지 않습니다). " +
                "실제 정리 판단과는 별개로 두 모델이 얼마나 다르게 판정하는지 보기 위한 것이고, 화면의 판정은 바꾸지 않습니다. 결과는 판정 저장 폴더의 agy·비교 파일에 남습니다. 몇 분 걸릴 수 있습니다.",
                "보내고 비교");
            vm.ConfirmDeleteAsync = async (count, bytes) =>
            {
                if (!await DialogChrome.ConfirmAsync(this,
                        "고른 항목을 휴지통으로 보낼까요?",
                        $"{count:N0}개({FormatBytes(bytes)})를 보관함을 거치지 않고 바로 휴지통으로 보냅니다. " +
                        "영구 삭제는 아니고 휴지통에서 되돌릴 수 있지만, 휴지통은 30일 뒤나 용량이 차면 자동으로 비워집니다. " +
                        "빈 폴더는 휴지통에 넣지 않고 바로 지웁니다(안에 아무것도 없습니다). 살펴본 뒤에 바뀐 파일은 지우지 않고, 같은 파일은 하나씩 반드시 남깁니다.",
                        "휴지통으로 보내기"))
                    return false;
                // 많거나 큰 삭제는 한 번 더 확인한다.
                return count <= 200 && bytes <= 5L * 1024 * 1024 * 1024 ||
                       await DialogChrome.ConfirmAsync(this, "정말 지울까요?",
                           $"{count:N0}개, {FormatBytes(bytes)}입니다. 많거나 큰 양이라 한 번 더 묻습니다. 목록에서 고른 파일이 맞는지 확인하셨나요?",
                           "맞습니다, 보내기");
            };
            vm.ConfirmMoveAsync = (count, bytes) => DialogChrome.ConfirmAsync(this,
                "고른 항목을 보관함으로 옮길까요?",
                $"{count:N0}개({FormatBytes(bytes)})를 같은 드라이브의 보관함으로 옮깁니다. 지우지 않으며, " +
                "보관함에서 원래 자리로 되돌릴 수 있습니다. 빈 폴더는 옮길 것이 없어 바로 지웁니다. " +
                "살펴본 뒤에 바뀐 파일은 옮기지 않고, 같은 파일은 하나씩 반드시 남깁니다.",
                "보관함으로 옮기기");
        };
    }

    private async void BrowseFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top || DataContext is not TidyViewModel vm) return;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "살펴볼 폴더 (여러 개 선택 가능)", AllowMultiple = true });
        var paths = folders.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0)
            vm.FolderPath = string.Join("; ", paths);
    }

    /// <summary>하드 드라이브를 모두 칸에 더한다(Windows 폴더 창은 드라이브 여러 개를 한 번에 못 고른다).</summary>
    private void AddAllDrives_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not TidyViewModel vm) return;
        var all = TidyViewModel.SplitFolders(vm.FolderPath).ToList();
        foreach (var d in DupeFinderPro.Infrastructure.FileSystem.DriveRoots.Fixed())
            if (!all.Contains(d, StringComparer.OrdinalIgnoreCase)) all.Add(d);
        vm.FolderPath = string.Join("; ", all);
    }

    private static void OnFolderDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;

    /// <summary>폴더를 끌어다 놓으면 칸에 더한다. 폴더가 아닌 파일은 무시한다.</summary>
    private void OnFolderDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not TidyViewModel vm || e.Data.GetFiles() is not { } items) return;
        var dropped = items.OfType<IStorageFolder>().Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (dropped.Count == 0) return;
        var all = TidyViewModel.SplitFolders(vm.FolderPath).ToList();
        foreach (var d in dropped)
            if (!all.Contains(d, StringComparer.OrdinalIgnoreCase)) all.Add(d);
        vm.FolderPath = string.Join("; ", all);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576) return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024) return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }
}
