using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Infrastructure.Tidy;

namespace DupeFinderPro.ViewModels.Tidy;

/// <summary>
/// 정리 후보 찾기. 폴더를 훑어 규칙으로 지워도 됨 / 확인 필요 / 남김을 매기고,
/// 사용자가 [Jev 판정 받기]를 누를 때만 "확인 필요" 파일을 Jev에 보낸다.
/// 판정은 의견이다: 체크는 사용자만 하고, 고른 파일은 지우지 않고 보관함으로 옮긴다.
/// </summary>
public sealed partial class TidyViewModel : ViewModelBase
{
    /// <summary>한 번에 Jev로 보내는 파일 수.</summary>
    public const int JudgeBatchSize = 500;
    /// <summary>목록에 보이는 줄 수. 큰 파일부터 보인다.</summary>
    public const int MaxVisible = 500;

    private readonly ITidyJudge _judge;
    private readonly IStagingStore _staging;
    private readonly OperationGate _gate;
    private readonly Func<string, CancellationToken, TidyScanResult> _scan;
    private readonly List<TidyItemViewModel> _all = [];
    private CancellationTokenSource? _cts;
    private bool _consented;

    public TidyViewModel(ITidyJudge judge, IStagingStore staging, OperationGate gate,
        Func<string, CancellationToken, TidyScanResult>? scan = null)
    {
        _judge = judge;
        _staging = staging;
        _gate = gate;
        _scan = scan ?? TidyScanner.Scan;
    }

    public ObservableCollection<TidyItemViewModel> Visible { get; } = [];

    [ObservableProperty] private string _folderPath = string.Empty;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private string _summary = string.Empty;
    [ObservableProperty] private string _visibleNote = string.Empty;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private bool _isJudging;
    [ObservableProperty] private bool _isMoving;
    [ObservableProperty] private string _judgeProgress = string.Empty;
    [ObservableProperty] private string _jevKeyInput = string.Empty;
    /// <summary>0 = 지워도 됨·확인 필요, 1 = 지워도 됨, 2 = 확인 필요, 3 = 남김, 4 = 모두.</summary>
    [ObservableProperty] private int _filterIndex;

    public bool HasResults => _all.Count > 0;
    public bool IsBusy => IsScanning || IsJudging || IsMoving;
    public bool JevReady => _judge.IsConfigured;
    public bool NeedsJevKey => !_judge.IsConfigured;
    public int ReviewCount => _all.Count(i => i.IsReview && !i.Judged);
    public bool CanJudge => JevReady && ReviewCount > 0 && !IsBusy;
    public int CheckedCount => _all.Count(i => i.IsChecked);
    public string CheckedText => CheckedCount == 0
        ? "고른 파일이 없습니다."
        : $"{CheckedCount:N0}개 고름 ({TidyItemViewModel.FormatBytes(_all.Where(i => i.IsChecked).Sum(i => i.File.SizeBytes))})";
    public bool CanMove => CheckedCount > 0 && !IsBusy;
    public string JudgeButtonText => $"확인 필요 {Math.Min(ReviewCount, JudgeBatchSize):N0}개 Jev 판정 받기";

    /// <summary>View가 설정한다. 처음 보낼 때 동의를 묻는다. 없으면 보내지 않는다.</summary>
    public Func<int, Task<bool>>? ConfirmSendAsync { get; set; }
    /// <summary>View가 설정한다. 보관함으로 옮기기 전에 묻는다. 없으면 옮기지 않는다.</summary>
    public Func<int, long, Task<bool>>? ConfirmMoveAsync { get; set; }

    public event Action? OpenStagingRequested;

    partial void OnIsScanningChanged(bool value) => RefreshState();
    partial void OnIsJudgingChanged(bool value) => RefreshState();
    partial void OnIsMovingChanged(bool value) => RefreshState();
    partial void OnFilterIndexChanged(int value) => RebuildVisible();

    private void RefreshState()
    {
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(JevReady));
        OnPropertyChanged(nameof(NeedsJevKey));
        OnPropertyChanged(nameof(ReviewCount));
        OnPropertyChanged(nameof(CanJudge));
        OnPropertyChanged(nameof(JudgeButtonText));
        RefreshChecked();
    }

    private void RefreshChecked()
    {
        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(CheckedText));
        OnPropertyChanged(nameof(CanMove));
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        var folder = FolderPath.Trim();
        if (IsBusy) return;
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            Status = "살펴볼 폴더를 먼저 고르세요.";
            return;
        }

        IsScanning = true;
        Status = "폴더를 살피는 중…";
        _cts = new CancellationTokenSource();
        try
        {
            var ct = _cts.Token;
            var result = await Task.Run(() => _scan(folder, ct), ct);
            var now = DateTime.Now;
            Load(result, now);
            Status = result.Truncated
                ? $"파일이 많아 처음 {TidyScanner.MaxFiles:N0}개만 살폈습니다. 더 좁은 폴더를 고르면 나머지도 볼 수 있습니다."
                : string.Empty;
        }
        catch (OperationCanceledException)
        {
            Status = "취소했습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"폴더를 읽지 못했습니다: {ex.Message}";
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            IsScanning = false;
        }
    }

    /// <summary>스캔 결과를 규칙으로 판정해 목록을 채운다.</summary>
    public void Load(TidyScanResult result, DateTime now)
    {
        foreach (var item in _all)
            item.PropertyChanged -= OnItemChanged;
        _all.Clear();
        foreach (var f in result.Files)
        {
            var item = new TidyItemViewModel(f, TidyRules.Judge(f, now));
            item.PropertyChanged += OnItemChanged;
            _all.Add(item);
        }
        FilterIndex = 0;
        RebuildSummary(result);
        RebuildVisible();
        RefreshState();
    }

    private TidyScanResult? _lastScan;

    private void RebuildSummary(TidyScanResult? scan = null)
    {
        if (scan is not null) _lastScan = scan;
        if (_all.Count == 0)
        {
            Summary = _lastScan is null ? string.Empty : "살펴볼 파일이 없습니다.";
            return;
        }
        var del = _all.Where(i => i.IsDelete).ToList();
        var review = _all.Count(i => i.IsReview);
        var keep = _all.Count(i => i.IsKeep);
        Summary = $"파일 {_all.Count:N0}개를 살폈습니다. 지워도 됨 {del.Count:N0}개 ({TidyItemViewModel.FormatBytes(del.Sum(i => i.File.SizeBytes))}), " +
                  $"확인 필요 {review:N0}개, 남김 {keep:N0}개." +
                  (_lastScan is { ExcludedFolders: > 0 } s ? $" 시스템·프로그램·백업 폴더 {s.ExcludedFolders:N0}곳은 보지 않았습니다." : string.Empty);
    }

    private void RebuildVisible()
    {
        IEnumerable<TidyItemViewModel> q = FilterIndex switch
        {
            1 => _all.Where(i => i.IsDelete),
            2 => _all.Where(i => i.IsReview),
            3 => _all.Where(i => i.IsKeep),
            4 => _all,
            _ => _all.Where(i => !i.IsKeep)
        };
        var list = q.OrderBy(i => i.Verdict).ThenByDescending(i => i.File.SizeBytes).ToList();
        Visible.Clear();
        foreach (var item in list.Take(MaxVisible))
            Visible.Add(item);
        VisibleNote = list.Count > MaxVisible ? $"{list.Count:N0}개 중 큰 파일 {MaxVisible:N0}개만 보입니다." : string.Empty;
    }

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TidyItemViewModel.IsChecked))
            RefreshChecked();
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void CheckAllDelete()
    {
        // 화면에 보이는 줄만 체크한다. 보이지 않는 파일을 사용자가 못 본 채 옮기지 않게 한다.
        foreach (var item in Visible.Where(i => i.IsDelete))
            item.IsChecked = true;
    }

    [RelayCommand]
    private void UncheckAll()
    {
        foreach (var item in _all.Where(i => i.IsChecked))
            item.IsChecked = false;
    }

    [RelayCommand]
    private void SaveJevKey()
    {
        if (JevKeyInput.Trim().Length == 0) return;
        try
        {
            _judge.SaveKey(JevKeyInput);
            JevKeyInput = string.Empty;
            Status = "OpenRouter 키를 저장했습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Status = $"키를 저장하지 못했습니다: {ex.Message}";
        }
        RefreshState();
    }

    [RelayCommand]
    private void ClearJevKey()
    {
        try
        {
            _judge.SaveKey(string.Empty);
            Status = "저장한 키를 지웠습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"키를 지우지 못했습니다: {ex.Message}";
        }
        RefreshState();
    }

    [RelayCommand]
    private async Task JudgeAsync()
    {
        if (IsBusy || !_judge.IsConfigured) return;
        var batch = _all.Where(i => i.IsReview && !i.Judged)
            .OrderByDescending(i => i.File.SizeBytes)
            .Take(JudgeBatchSize)
            .ToList();
        if (batch.Count == 0) return;

        if (!_consented)
        {
            if (ConfirmSendAsync is null || !await ConfirmSendAsync(batch.Count)) return;
            _consented = true;
        }

        IsJudging = true;
        foreach (var item in batch) item.IsJudging = true;
        JudgeProgress = $"Jev 판정 받는 중… 0/{batch.Count:N0}";
        _cts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<int>(n => JudgeProgress = $"Jev 판정 받는 중… {n:N0}/{batch.Count:N0}");
            var results = await _judge.JudgeAsync(batch.Select(i => i.File).ToList(), progress, _cts.Token);
            for (var i = 0; i < batch.Count; i++)
                batch[i].ApplyJudgement(results[i]);

            var failed = results.Count(r => r.Verdict is null);
            var moved = results.Count(r => r.Verdict is TidyVerdict.Delete or TidyVerdict.Keep);
            Status = failed == batch.Count
                ? $"판정을 받지 못했습니다: {results.First().Error}"
                : $"{batch.Count:N0}개 중 {moved:N0}개를 Jev가 확신 있게 판정했습니다. 나머지는 확인 필요에 남겼습니다." +
                  (failed > 0 ? $" {failed:N0}개는 실패했습니다." : string.Empty) +
                  " 판정만 바뀌었고, 고른 파일은 없습니다.";
        }
        finally
        {
            foreach (var item in batch) item.IsJudging = false;
            _cts.Dispose();
            _cts = null;
            JudgeProgress = string.Empty;
            IsJudging = false;
            RebuildSummary();
            RebuildVisible();
            RefreshState();
        }
    }

    [RelayCommand]
    private async Task MoveCheckedAsync()
    {
        var picked = _all.Where(i => i.IsChecked).ToList();
        if (picked.Count == 0 || IsBusy) return;
        if (ConfirmMoveAsync is null || !await ConfirmMoveAsync(picked.Count, picked.Sum(i => i.File.SizeBytes))) return;

        IsMoving = true;
        int moved = 0, changed = 0, failed = 0;
        var batchId = Guid.NewGuid();
        try
        {
            using var _ = await _gate.EnterAsync();
            foreach (var item in picked)
            {
                // 살핀 뒤에 바뀐 파일은 옮기지 않는다. 판정이 그때의 파일에 대한 것이기 때문이다.
                var info = new FileInfo(item.File.FullPath);
                if (!info.Exists || info.Length != item.File.SizeBytes || info.LastWriteTime != item.File.LastModified)
                {
                    changed++;
                    continue;
                }
                try
                {
                    if (await _staging.StageAsync(item.File.FullPath, item.File.SizeBytes, string.Empty, batchId) is not null)
                    {
                        moved++;
                        item.PropertyChanged -= OnItemChanged;
                        _all.Remove(item);
                    }
                    else
                        failed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed++;
                }
            }
        }
        finally
        {
            IsMoving = false;
            Status = $"{moved:N0}개를 보관함으로 옮겼습니다." +
                     (changed > 0 ? $" {changed:N0}개는 살핀 뒤에 바뀌거나 없어져 그대로 두었습니다." : string.Empty) +
                     (failed > 0 ? $" {failed:N0}개는 옮기지 못했습니다." : string.Empty) +
                     (moved > 0 ? " 보관함에서 되돌릴 수 있습니다." : string.Empty);
            RebuildSummary();
            RebuildVisible();
            RefreshState();
        }
    }

    [RelayCommand]
    private void OpenStaging() => OpenStagingRequested?.Invoke();
}
