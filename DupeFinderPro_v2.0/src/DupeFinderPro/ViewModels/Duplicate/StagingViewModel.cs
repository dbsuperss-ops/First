using DupeFinderPro.Application;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Domain.Interfaces;
using System.Collections.ObjectModel;

namespace DupeFinderPro.ViewModels.Duplicate;

/// <summary>보관함: "삭제"로 옮긴 파일을 배치별로 보여 주고, 되돌리거나 사용자가 고를 때만 비운다.</summary>
public sealed partial class StagingViewModel : ViewModelBase
{
    /// <summary>이 기간이 지난 배치는 알려 주기만 한다. 자동으로 비우지 않는다.</summary>
    public static readonly TimeSpan RetentionPeriod = TimeSpan.FromDays(30);

    private readonly IStagingStore _store;

    public ObservableCollection<StagedBatchItem> Batches { get; } = [];
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private bool _isBusy;

    private readonly OperationGate _gate;

    public StagingViewModel(IStagingStore store, OperationGate? gate = null)
    {
        _store = store;
        _gate = gate ?? new OperationGate();
    }

    /// <summary>메뉴로 다시 열 때: 이전 작업의 결과 문구를 지우고 목록을 새로 읽는다.</summary>
    public void Open()
    {
        StatusMessage = string.Empty;
        Refresh();
    }

    public void Refresh()
    {
        Batches.Clear();
        try
        {
            foreach (var b in _store.ListBatches())
                Batches.Add(new StagedBatchItem(b, DateTime.Now - b.Started > RetentionPeriod));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            StatusMessage = $"보관함을 읽지 못했습니다: {ex.Message}";
        }
        IsEmpty = Batches.Count == 0;
    }

    [RelayCommand]
    private async Task RestoreAsync(StagedBatchItem item)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            using var turn = await _gate.EnterAsync();
            var (restored, skipped) = await _store.RestoreBatchAsync(item.Batch);
            StatusMessage = skipped == 0
                ? $"{restored}개를 원래 위치로 되돌렸습니다."
                : $"{restored}개를 되돌렸습니다. {skipped}개는 경로 충돌, 파일 변경 또는 확인 정보 부족으로 보류했습니다. 보관 폴더를 확인하세요.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"되돌리기 실패: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    /// <summary>View가 설정한다. 비우기 전에 동의를 묻는다. 없으면 비우지 않는다.</summary>
    public Func<StagedBatch, Task<bool>>? ConfirmPurgeAsync { get; set; }

    [RelayCommand]
    private async Task PurgeAsync(StagedBatchItem item)
    {
        if (IsBusy || ConfirmPurgeAsync is null || !await ConfirmPurgeAsync(item.Batch)) return;
        IsBusy = true;
        try
        {
            using var turn = await _gate.EnterAsync();
            StatusMessage = await _store.PurgeBatchAsync(item.Batch)
                ? "휴지통으로 보냈습니다."
                : "휴지통에 넣을 수 없어 비우지 않았습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"비우기 실패: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    /// <summary>View가 설정한다. 전체 비우기 전에 (배치 수, 파일 수, 바이트)를 보여 주고 동의를 묻는다.</summary>
    public Func<int, int, long, Task<bool>>? ConfirmPurgeAllAsync { get; set; }

    [RelayCommand]
    private async Task PurgeAllAsync()
    {
        if (IsBusy || Batches.Count == 0 || ConfirmPurgeAllAsync is null) return;
        var targets = Batches.Select(b => b.Batch).ToList();
        var files = targets.Sum(b => b.Files);
        var bytes = targets.Sum(b => b.Bytes);
        if (!await ConfirmPurgeAllAsync(targets.Count, files, bytes)) return;

        IsBusy = true;
        var done = 0;
        var failed = 0;
        try
        {
            using var turn = await _gate.EnterAsync();
            foreach (var batch in targets)
            {
                try
                {
                    if (await _store.PurgeBatchAsync(batch)) done++; else failed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed++;
                }
            }
            StatusMessage = failed == 0
                ? $"작업 {done}건을 모두 휴지통으로 보냈습니다."
                : $"작업 {done}건을 휴지통으로 보냈고, {failed}건은 비우지 못해 보관함에 남겼습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"전체 비우기 실패: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }
}

public sealed record StagedBatchItem(StagedBatch Batch, bool IsExpired)
{
    public string Title => $"{Batch.Started:yyyy-MM-dd HH:mm}  ·  파일 {Batch.Files:N0}개  ·  {FormatBytes(Batch.Bytes)}";
    public string Folder => Batch.Folder;

    // 표 열에 따로 보여 줄 값
    public string StartedText => $"{Batch.Started:yyyy-MM-dd HH:mm}";
    public string FilesText   => $"{Batch.Files:N0}개";
    public string SizeText    => FormatBytes(Batch.Bytes);

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)     return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)         return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }
}
