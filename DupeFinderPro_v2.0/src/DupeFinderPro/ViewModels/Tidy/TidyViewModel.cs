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
    /// <summary>Jev가 확신하지 못한 파일 중 agy에 다시 묻는 최대 수. agy는 한 번 부르는 데 시간이 걸려 큰 파일부터 이만큼만 묻는다.</summary>
    public const int EscalateLimit = 150;
    /// <summary>목록에 보이는 줄 수. 큰 파일부터 보인다.</summary>
    public const int MaxVisible = 500;

    private readonly ITidyJudge _judge;
    private readonly ITidyJudge? _escalate;
    private readonly IStagingStore _staging;
    private readonly IFileOperationService? _fileOp;
    private readonly OperationGate _gate;
    private readonly string _reportDir;
    private string? _reportStamp;
    private string? _reportFile;
    private bool _compareConsented;
    private readonly Func<string, CancellationToken, TidyScanResult> _scan;
    private readonly List<TidyItemViewModel> _all = [];
    private CancellationTokenSource? _cts;
    private bool _consented;
    private bool _escalateConsented;
    /// <summary>한꺼번에 체크하는 동안은 줄마다 합계를 다시 세지 않는다(수만 개를 고르면 멈춘다). 끝나고 한 번만 센다.</summary>
    private bool _bulkChecking;

    private void SetChecked(IEnumerable<TidyItemViewModel> items, bool value)
    {
        _bulkChecking = true;
        try
        {
            foreach (var item in items.ToList())
                item.IsChecked = value;
        }
        finally
        {
            _bulkChecking = false;
            RefreshChecked();
        }
    }

    public TidyViewModel(ITidyJudge judge, IStagingStore staging, OperationGate gate,
        Func<string, CancellationToken, TidyScanResult>? scan = null, ITidyJudge? escalate = null,
        IFileOperationService? fileOp = null, string? reportDir = null)
    {
        _reportDir = reportDir ?? TidyJudgementReport.DefaultRoot;
        _fileOp = fileOp;
        _judge = judge;
        _escalate = escalate;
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
    /// <summary>Jev에 보낼 수 있는 파일 수. 보호 파일(프로그램·최근)과 규칙이 이미 지워도 된다고 한 파일은 뺀다.</summary>
    public int JudgeableCount => _all.Count(i => i.IsJudgeable);
    /// <summary>Jev가 확신하지 못해 agy에 다시 물을 수 있는 파일 수.</summary>
    public int EscalateCount => _all.Count(EscalateCandidate);
    public bool CanJudge => JevReady && JudgeableCount > 0 && !IsBusy;
    public bool CanEscalate => _escalate is { IsConfigured: true } && EscalateCount > 0 && !IsBusy;
    public bool EscalateAvailable => _escalate is { IsConfigured: true };
    public int CheckedCount => _all.Count(i => i.IsChecked);
    public string CheckedText
    {
        get
        {
            if (CheckedCount == 0) return "고른 파일이 없습니다.";
            var shown = Visible.ToHashSet();
            var hidden = _all.Count(i => i.IsChecked && !shown.Contains(i));
            return $"{CheckedCount:N0}개 고름 ({TidyItemViewModel.FormatBytes(_all.Where(i => i.IsChecked).Sum(i => i.File.SizeBytes))})" +
                   (hidden > 0 ? $" · 그중 {hidden:N0}개는 목록에 보이지 않음" : string.Empty);
        }
    }
    public bool CanMove => CheckedCount > 0 && !IsBusy;
    public string JudgeButtonText => $"{JudgeableCount:N0}개 Jev 판정 받기";
    public string EscalateButtonText => $"확신 낮은 {Math.Min(EscalateCount, EscalateLimit):N0}개 agy로 다시 판정";

    private static bool EscalateCandidate(TidyItemViewModel i) =>
        i.Judged && i.JevUnsure && !i.Escalated && i.Rule.Verdict != TidyVerdict.Keep;

    /// <summary>View가 설정한다. agy로 처음 보낼 때 동의를 묻는다(Jev와 다른 서비스다). 없으면 보내지 않는다.</summary>
    public Func<int, Task<bool>>? ConfirmEscalateAsync { get; set; }

    /// <summary>View가 설정한다. 처음 보낼 때 동의를 묻는다. 없으면 보내지 않는다.</summary>
    public Func<int, Task<bool>>? ConfirmSendAsync { get; set; }
    /// <summary>View가 설정한다. 보관함으로 옮기기 전에 묻는다. 없으면 옮기지 않는다.</summary>
    public Func<int, long, Task<bool>>? ConfirmMoveAsync { get; set; }
    /// <summary>View가 설정한다. 휴지통으로 삭제하기 전에 묻는다. 없으면 지우지 않는다.</summary>
    public Func<int, long, Task<bool>>? ConfirmDeleteAsync { get; set; }
    /// <summary>바로 삭제(휴지통)를 쓸 수 있는지.</summary>
    public bool CanDelete => _fileOp is not null && CheckedCount > 0 && !IsBusy;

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
        OnPropertyChanged(nameof(JudgeableCount));
        OnPropertyChanged(nameof(EscalateCount));
        OnPropertyChanged(nameof(CanJudge));
        OnPropertyChanged(nameof(CanEscalate));
        OnPropertyChanged(nameof(EscalateAvailable));
        OnPropertyChanged(nameof(JudgeButtonText));
        OnPropertyChanged(nameof(EscalateButtonText));
        RefreshChecked();
    }

    private void RefreshChecked()
    {
        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(CheckedText));
        OnPropertyChanged(nameof(CanMove));
        OnPropertyChanged(nameof(CanDelete));
    }

    /// <summary>폴더 칸의 글자를 폴더 목록으로 나눈다. 칸 전체가 하나의 폴더 이름이면 그대로 하나로 본다. 여러 폴더는 ';'로 구분한다.</summary>
    public static IReadOnlyList<string> SplitFolders(string text)
    {
        var whole = text.Trim();
        if (whole.Length == 0) return [];
        if (Directory.Exists(whole)) return [whole];
        return whole.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>폴더 하나씩 훑어 합친다. 다른 폴더 안에 든 폴더는 건너뛰고, 같은 파일은 한 번만 센다.</summary>
    private TidyScanResult ScanAll(IReadOnlyList<string> folders, CancellationToken ct)
    {
        if (folders.Count == 1) return _scan(folders[0], ct);

        static string Norm(string p) => Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var roots = folders.Select(Norm).ToList();
        roots = roots.Where(r => !roots.Any(o => o != r &&
            r.StartsWith(o + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<TidyFile>();
        var excluded = 0;
        var truncated = false;
        foreach (var root in roots)
        {
            ct.ThrowIfCancellationRequested();
            var r = _scan(root, ct);
            excluded += r.ExcludedFolders;
            truncated |= r.Truncated;
            foreach (var f in r.Files)
                if (seen.Add(f.FullPath)) files.Add(f);
        }
        return new TidyScanResult(files, excluded, truncated);
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsBusy) return;
        var folders = SplitFolders(FolderPath);
        if (folders.Count == 0 || folders.Any(f => !Directory.Exists(f)))
        {
            Status = folders.Count == 0
                ? "살펴볼 폴더를 먼저 고르세요."
                : $"없는 폴더가 있습니다: {folders.First(f => !Directory.Exists(f))}";
            return;
        }

        IsScanning = true;
        Status = "폴더를 살피는 중…";
        _cts = new CancellationTokenSource();
        try
        {
            var ct = _cts.Token;
            var result = await Task.Run(() => ScanAll(folders, ct), ct);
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
        _reportStamp = null;
        _reportFile = null;
        OnPropertyChanged(nameof(HasReport));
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
        var list = Matching().OrderBy(i => i.Verdict).ThenByDescending(i => i.File.SizeBytes).ToList();
        Visible.Clear();
        foreach (var item in list.Take(MaxVisible))
            Visible.Add(item);
        VisibleNote = list.Count > MaxVisible ? $"{list.Count:N0}개 중 큰 파일 {MaxVisible:N0}개만 보입니다. [전체 선택]은 보이지 않는 것까지 고릅니다." : string.Empty;
    }

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TidyItemViewModel.IsChecked) && !_bulkChecking)
            RefreshChecked();
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    /// <summary>"지워도 됨"인 파일을 모두 고른다(목록에 다 안 보여도). 고른 수와 안 보이는 수는 아래에 표시된다.</summary>
    [RelayCommand]
    private void CheckAllDelete()
    {
        SetChecked(_all.Where(i => i.IsDelete && !i.Rule.Protected), true);
    }

    /// <summary>
    /// 지금 필터에 해당하는 파일을 모두 고른다(목록에 다 안 보여도). 프로그램 파일과 최근 30일 안에 쓴 파일은 고르지 않는다.
    /// 고른 수와 크기, 목록에 안 보이는 수는 아래에 표시되고, 옮기기 전에 한 번 더 묻는다.
    /// </summary>
    [RelayCommand]
    private void CheckAllShown()
    {
        SetChecked(Matching().Where(i => !i.Rule.Protected), true);
    }

    private IEnumerable<TidyItemViewModel> Matching() => FilterIndex switch
    {
        1 => _all.Where(i => i.IsDelete),
        2 => _all.Where(i => i.IsReview),
        3 => _all.Where(i => i.IsKeep),
        4 => _all,
        _ => _all.Where(i => !i.IsKeep)
    };

    [RelayCommand]
    private void UncheckAll()
    {
        SetChecked(_all.Where(i => i.IsChecked), false);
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
        // 보호 파일(프로그램·최근)과 규칙이 이미 지워도 된다고 한 파일을 뺀 나머지를 모두 보낸다. 큰 파일부터.
        var batch = _all.Where(i => i.IsJudgeable).OrderByDescending(i => i.File.SizeBytes).ToList();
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
        var ct = _cts.Token;
        try
        {
            var progress = new Progress<int>(n => JudgeProgress = $"Jev 판정 받는 중… {n:N0}/{batch.Count:N0}");
            var results = await _judge.JudgeAsync(batch.Select(i => i.File).ToList(), progress, ct);
            for (var i = 0; i < batch.Count; i++)
                batch[i].ApplyJudgement(results[i]);

            var failed = results.Count(r => r.Verdict is null);
            var sure = results.Count(r => r.Verdict is TidyVerdict.Delete or TidyVerdict.Keep);
            Status = failed == batch.Count
                ? $"판정을 받지 못했습니다: {results.First().Error}"
                : $"{batch.Count:N0}개 중 {sure:N0}개를 Jev가 확신 있게 판정했습니다." +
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
            SaveReport();
        }

        // Jev가 확신하지 못한 파일은 한 단계 위 모델에 이어서 묻는다. 동의하지 않으면 버튼으로 나중에 할 수 있다.
        if (!ct.IsCancellationRequested && CanEscalate)
            await EscalateAsync();
        // 분석용: Jev가 확신한 파일 일부도 agy에 물어 두 모델의 답을 비교한다(화면의 판정은 바뀌지 않는다).
        if (!ct.IsCancellationRequested)
            await CompareAsync();
    }

    /// <summary>Jev가 확신하지 못한 파일을 agy(한 단계 위 모델)에 다시 묻는다. 큰 파일부터 <see cref="EscalateLimit"/>개까지.</summary>
    [RelayCommand]
    private async Task EscalateAsync()
    {
        if (IsBusy || _escalate is not { IsConfigured: true } judge) return;
        var batch = _all.Where(EscalateCandidate).OrderByDescending(i => i.File.SizeBytes).Take(EscalateLimit).ToList();
        if (batch.Count == 0) return;

        if (!_escalateConsented)
        {
            if (ConfirmEscalateAsync is null || !await ConfirmEscalateAsync(batch.Count)) return;
            _escalateConsented = true;
        }

        IsJudging = true;
        foreach (var item in batch) item.IsJudging = true;
        JudgeProgress = $"agy로 다시 판정 받는 중… 0/{batch.Count:N0}";
        _cts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<int>(n => JudgeProgress = $"agy로 다시 판정 받는 중… {n:N0}/{batch.Count:N0}");
            var results = await judge.JudgeAsync(batch.Select(i => i.File).ToList(), progress, _cts.Token);
            for (var i = 0; i < batch.Count; i++)
                batch[i].ApplyJudgement(results[i], "agy");

            var failed = results.Count(r => r.Verdict is null);
            var sure = results.Count(r => r.Verdict is TidyVerdict.Delete or TidyVerdict.Keep);
            Status = failed == batch.Count
                ? $"agy 판정을 받지 못했습니다: {results.First().Error}"
                : $"Jev가 확신하지 못한 {batch.Count:N0}개 중 {sure:N0}개를 agy가 확신 있게 판정했습니다." +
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
            SaveReport();
        }
    }

    /// <summary>저장 폴더(안에 jev, agy 폴더가 있다). 아직 저장한 적이 없으면 비어 있다.</summary>
    public string ReportPath => _reportFile is null ? string.Empty : _reportDir;
    public bool HasReport => _reportFile is not null;

    /// <summary>
    /// Jev 판정은 {저장 폴더}\jev, agy 판정은 {저장 폴더}\agy에 CSV로 남기고, 둘이 다 답한 파일은 비교 파일로도 남긴다.
    /// 한 번 스캔하는 동안은 같은 이름에 덮어쓴다. 저장이 안 돼도 판정 흐름은 막지 않는다.
    /// </summary>
    private void SaveReport()
    {
        try
        {
            _reportStamp ??= DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var saved = TidyJudgementReport.Save(_all, _reportDir, _reportStamp);
            if (saved is null) { _reportStamp = null; return; }
            _reportFile = saved.Files.FirstOrDefault();
            var versus = saved.Both == 0
                ? string.Empty
                : $" Jev와 agy가 둘 다 답한 {saved.Both:N0}개 중 {saved.Agree:N0}개({saved.Agree * 100 / saved.Both}%)가 같은 답입니다.";
            Status = (Status + versus + $" 판정 목록을 저장했습니다: {_reportDir}").Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = (Status + $" 판정 목록은 저장하지 못했습니다: {ex.Message}").Trim();
        }
        OnPropertyChanged(nameof(ReportPath));
        OnPropertyChanged(nameof(HasReport));
    }

    /// <summary>저장 폴더를 탐색기로 연다.</summary>
    [RelayCommand]
    private void OpenReport()
    {
        if (_reportFile is null || !Directory.Exists(_reportDir)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{_reportDir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Status = $"탐색기를 열지 못했습니다: {ex.Message}";
        }
    }

    /// <summary>비교 표본으로 agy에 더 묻는 최대 수. 각 판정 쪽(지워도 됨·남김)에서 절반씩.</summary>
    public const int CompareLimit = 150;

    private static bool CompareCandidate(TidyItemViewModel i) =>
        i.JevAnswer?.Choice is not null && i.AgyAnswer is null;

    public Func<int, Task<bool>>? ConfirmCompareAsync { get; set; }

    /// <summary>
    /// 분석용: Jev가 확신한 파일 중 일부도 agy에 물어 두 모델의 답을 나란히 본다. 화면의 판정은 바꾸지 않는다.
    /// "지워도 됨"과 "남김" 쪽에서 절반씩, 파일 경로로 정한 고정된 순서로 뽑는다(같은 파일들이 다시 뽑힌다).
    /// </summary>
    private async Task CompareAsync()
    {
        if (IsBusy || _escalate is not { IsConfigured: true } judge) return;
        var pool = _all.Where(CompareCandidate).ToList();
        var half = CompareLimit / 2;
        static string Order(TidyItemViewModel i) =>
            Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(i.File.FullPath.ToUpperInvariant())));
        var batch = pool.Where(i => i.JevAnswer!.Choice == "delete").OrderBy(Order).Take(half)
            .Concat(pool.Where(i => i.JevAnswer!.Choice == "keep").OrderBy(Order).Take(half)).ToList();
        if (batch.Count == 0) return;

        if (!_compareConsented)
        {
            if (ConfirmCompareAsync is null || !await ConfirmCompareAsync(batch.Count)) return;
            _compareConsented = true;
        }

        IsJudging = true;
        foreach (var item in batch) item.IsJudging = true;
        JudgeProgress = $"비교용으로 agy에 묻는 중… 0/{batch.Count:N0}";
        _cts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<int>(n => JudgeProgress = $"비교용으로 agy에 묻는 중… {n:N0}/{batch.Count:N0}");
            var results = await judge.JudgeAsync(batch.Select(i => i.File).ToList(), progress, _cts.Token);
            for (var i = 0; i < batch.Count; i++)
                batch[i].RecordComparison(results[i]);
            var failed = results.Count(r => r.Verdict is null);
            Status = $"비교용으로 agy에도 {batch.Count - failed:N0}개를 물었습니다." +
                     (failed > 0 ? $" {failed:N0}개는 실패했습니다." : string.Empty) + " 화면의 판정은 그대로입니다.";
        }
        finally
        {
            foreach (var item in batch) item.IsJudging = false;
            _cts.Dispose();
            _cts = null;
            JudgeProgress = string.Empty;
            IsJudging = false;
            RefreshState();
            SaveReport();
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

    /// <summary>살핀 뒤에 바뀌었거나 없어진 파일인지. 판정이 그때의 파일에 대한 것이므로 바뀐 파일은 건드리지 않는다.</summary>
    private static bool ChangedSinceScan(TidyItemViewModel item)
    {
        var info = new FileInfo(item.File.FullPath);
        return !info.Exists || info.Length != item.File.SizeBytes || info.LastWriteTime != item.File.LastModified;
    }

    /// <summary>
    /// 고른 파일을 보관함을 거치지 않고 바로 휴지통으로 보낸다(영구 삭제가 아니다: 휴지통에서 되돌릴 수 있다).
    /// 휴지통에 넣을 수 없는 위치(네트워크 경로 등)는 지우지 않고 그대로 둔다.
    /// </summary>
    [RelayCommand]
    private async Task DeleteCheckedAsync()
    {
        var picked = _all.Where(i => i.IsChecked).ToList();
        if (picked.Count == 0 || IsBusy || _fileOp is null) return;
        if (ConfirmDeleteAsync is null || !await ConfirmDeleteAsync(picked.Count, picked.Sum(i => i.File.SizeBytes))) return;

        IsMoving = true;
        int deleted = 0, changed = 0, failed = 0, notRecyclable = 0;
        try
        {
            using var _ = await _gate.EnterAsync();
            foreach (var item in picked)
            {
                if (ChangedSinceScan(item))
                {
                    changed++;
                    continue;
                }
                try
                {
                    switch (await _fileOp.MoveToRecycleBinAsync(item.File.FullPath))
                    {
                        case RecycleOutcome.Recycled:
                            deleted++;
                            item.PropertyChanged -= OnItemChanged;
                            _all.Remove(item);
                            break;
                        case RecycleOutcome.NotRecyclable:
                            notRecyclable++;
                            break;
                        default:
                            changed++;
                            break;
                    }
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
            Status = $"{deleted:N0}개를 휴지통으로 보냈습니다." +
                     (changed > 0 ? $" {changed:N0}개는 살핀 뒤에 바뀌거나 없어져 그대로 두었습니다." : string.Empty) +
                     (notRecyclable > 0 ? $" {notRecyclable:N0}개는 휴지통에 넣을 수 없는 위치라 그대로 두었습니다." : string.Empty) +
                     (failed > 0 ? $" {failed:N0}개는 지우지 못했습니다." : string.Empty) +
                     (deleted > 0 ? " 휴지통에서 되돌릴 수 있습니다." : string.Empty);
            RebuildSummary();
            RebuildVisible();
            RefreshState();
        }
    }

    [RelayCommand]
    private void OpenStaging() => OpenStagingRequested?.Invoke();
}
