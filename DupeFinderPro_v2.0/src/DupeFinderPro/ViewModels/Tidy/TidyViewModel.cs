using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.Tidy;

namespace DupeFinderPro.ViewModels.Tidy;

/// <summary>
/// 정리 후보 찾기. 폴더를 훑어 규칙으로 지워도 됨 / 확인 필요 / 남김을 매기고, 내용이 같은 파일 묶음(남길 것 하나와 사본)과 빈 폴더도 함께 찾는다.
/// 같은 파일 묶음에서 사본을 전부 고르는 처리는 하지 않는다(하나는 반드시 남는다).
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
    private readonly IDuplicateDetector? _detector;
    private readonly IScanJobRepository? _history;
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
        IFileOperationService? fileOp = null, string? reportDir = null,
        IDuplicateDetector? detector = null, IScanJobRepository? history = null)
    {
        _detector = detector;
        _history = history;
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
    /// <summary>살피는 중에 보이는 단계 문구(폴더 살피기 → 같은 파일 찾기).</summary>
    [ObservableProperty] private string _scanStage = "폴더를 살피는 중…";
    [ObservableProperty] private string _jevKeyInput = string.Empty;
    /// <summary>0 = 지워도 됨·확인 필요, 1 = 지워도 됨, 2 = 확인 필요, 3 = 남김, 4 = 모두, 5 = 같은 파일 묶음, 6 = 빈 폴더.</summary>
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

    /// <summary>같은 파일 묶음의 모든 파일을 골랐을 때의 경고. 그 묶음은 처리하지 않는다.</summary>
    public string CheckedWarning
    {
        get
        {
            var all = WholeGroupsChecked().Count;
            return all == 0 ? string.Empty
                : $"같은 파일 {all:N0}묶음은 파일을 전부 골랐습니다. 하나도 안 남는 처리는 하지 않으므로 이 묶음은 건너뜁니다. 남길 파일의 체크를 풀어 주세요.";
        }
    }
    public bool HasCheckedWarning => CheckedWarning.Length > 0;

    /// <summary>묶음에 든 파일을 전부 고른 묶음 번호들.</summary>
    private HashSet<int> WholeGroupsChecked()
    {
        var result = new HashSet<int>();
        foreach (var g in _all.Where(i => i.InGroup).GroupBy(i => i.GroupId))
            if (g.All(i => i.IsChecked)) result.Add(g.Key);
        return result;
    }
    public string JudgeButtonText => $"{JudgeableCount:N0}개 Jev 판정 받기";
    public string EscalateButtonText => $"확신 낮은 {Math.Min(EscalateCount, EscalateLimit):N0}개 agy로 다시 판정";

    private static bool EscalateCandidate(TidyItemViewModel i) =>
        i.Judged && i.JevUnsure && !i.Escalated && i.Rule.Verdict != TidyVerdict.Keep
        // 지울지 말지 결정이 어려운 파일만 agy에 보낸다. Jev가 "남김" 쪽으로 기운 파일은 지워지지 않으니 묻지 않는다.
        && i.JevAnswer?.Choice == "delete";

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
        OnPropertyChanged(nameof(CanJudgeAll));
        OnPropertyChanged(nameof(JudgeAllButtonText));
        OnPropertyChanged(nameof(EscalateAvailable));
        OnPropertyChanged(nameof(JudgeButtonText));
        OnPropertyChanged(nameof(EscalateButtonText));
        RefreshChecked();
    }

    private void RefreshChecked()
    {
        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(CheckedText));
        OnPropertyChanged(nameof(CheckedWarning));
        OnPropertyChanged(nameof(HasCheckedWarning));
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
        var empties = new List<TidyFolder>();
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
            foreach (var e in r.EmptyFolders ?? [])
                if (seen.Add(e.FullPath)) empties.Add(e);
        }
        // 한 곳이라도 파일이 많아 멈췄으면 그 폴더의 빈 폴더는 이미 비어 있다고 보고되지 않는다(스캐너가 비워 둔다).
        return new TidyScanResult(files, excluded, truncated, empties);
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
        Status = string.Empty;
        ScanStage = "폴더를 살피는 중…";
        _cts = new CancellationTokenSource();
        var started = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var ct = _cts.Token;
            var result = await Task.Run(() => ScanAll(folders, ct), ct);
            var now = DateTime.Now;
            Load(result, now);
            var truncatedNote = result.Truncated
                ? $"파일이 많아 처음 {TidyScanner.MaxFiles:N0}개만 살폈습니다. 더 좁은 폴더를 고르면 나머지도 볼 수 있고, 빈 폴더는 찾지 못했습니다."
                : string.Empty;
            Status = truncatedNote;
            IReadOnlyList<DuplicateGroup> groups = [];
            if (_detector is not null)
            {
                try
                {
                    groups = await FindSameFilesAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    Status = ("같은 파일 찾기를 취소했습니다. 찾은 나머지 후보는 그대로 보입니다. " + truncatedNote).Trim();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Status = ($"같은 파일을 찾지 못했습니다: {ex.Message} " + truncatedNote).Trim();
                }
            }
            RecordHistory(folders, result, groups, started.Elapsed, ScanJobStatus.Completed);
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

    /// <summary>살핀 파일 중 내용이 같은 것을 묶는다. 크기가 같은 파일만 읽는다. 빈 파일은 서로 "같다"고 하지 않는다.</summary>
    private async Task<IReadOnlyList<DuplicateGroup>> FindSameFilesAsync(CancellationToken ct)
    {
        var entries = _all.Where(i => !i.IsFolder && i.File.SizeBytes > 0)
            .Select(i => new FileEntry(i.File.FullPath, i.File.FileName, i.File.SizeBytes, i.File.LastModified, i.File.CreatedAt, 0)
            {
                Class = i.File.InDisposableFolder ? PathClass.Disposable : PathClass.Normal
            }).ToList();
        if (entries.Count < 2) return [];

        ScanStage = "같은 파일을 찾는 중…";
        var progress = new Progress<ScanProgress>(p =>
        {
            if (p.TotalCount > 0 && p.Phase != ScanPhase.Completed)
                ScanStage = $"같은 파일을 찾는 중… {p.ProcessedCount:N0}/{p.TotalCount:N0}";
        });
        var detected = await _detector!.DetectAsync(entries, progress, ct);
        ApplyDuplicates(detected.Groups);
        return detected.Groups;
    }

    /// <summary>
    /// 같은 파일 묶음을 목록에 반영한다. 묶음마다 남길 것 하나를 정하고 나머지는 사본으로 표시한다.
    /// 프로그램 파일·최근에 쓴 파일(보호 파일)이 있으면 그것을 남기고, 보호 파일은 사본이어도 지워도 됨으로 바꾸지 않는다.
    /// </summary>
    public void ApplyDuplicates(IReadOnlyList<DuplicateGroup> groups)
    {
        var byPath = _all.Where(i => !i.IsFolder).GroupBy(i => i.File.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var nextId = _all.Select(i => i.GroupId).DefaultIfEmpty(0).Max() + 1;
        foreach (var g in groups)
        {
            var members = g.Files.Select(f => byPath.GetValueOrDefault(f.FullPath)).OfType<TidyItemViewModel>()
                .Where(i => !i.InGroup).Distinct().ToList();
            if (members.Count < 2) continue;
            var suggested = g.SuggestedKeep is { } k ? byPath.GetValueOrDefault(k.FullPath) : null;
            var keeper = members.FirstOrDefault(i => i.Rule.Protected)
                         ?? (suggested is not null && members.Contains(suggested) ? suggested : members[0]);
            var id = nextId++;
            foreach (var m in members)
                m.JoinGroup(id, members.Count, m == keeper, keeper.File.FullPath);
        }
        RebuildSummary();
        RebuildVisible();
        RefreshState();
    }

    private void RecordHistory(IReadOnlyList<string> folders, TidyScanResult result, IReadOnlyList<DuplicateGroup> groups,
        TimeSpan elapsed, ScanJobStatus status)
    {
        if (_history is null) return;
        try
        {
            var name = folders.Count == 1 ? $"정리 후보: {folders[0]}" : $"정리 후보: {folders[0]} 외 {folders.Count - 1}곳";
            var job = new ScanJob(name, ScanFilter.Empty with { IncludePaths = folders.ToList() })
            {
                Status = status,
                Result = new ScanResult(groups, result.Files.Count, groups.Sum(g => g.WastedBytes), elapsed, [],
                    EmptyFolderCount: result.EmptyFolders?.Count ?? 0, TidyCandidateCount: _all.Count(i => !i.IsKeep))
            };
            _history.Add(job);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = (Status + $" 스캔 기록은 저장하지 못했습니다: {ex.Message}").Trim();
        }
    }

    /// <summary>스캔 기록의 폴더로 칸을 채운다(살펴보기는 사용자가 누른다).</summary>
    public void LoadFolders(IEnumerable<string> folders) => FolderPath = string.Join("; ", folders);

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
        foreach (var folder in result.EmptyFolders ?? [])
        {
            var item = TidyItemViewModel.ForEmptyFolder(folder.FullPath, folder.LastModified, now);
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
        var copies = _all.Where(i => i.IsDuplicateCopy && !i.IsKeep).ToList();
        var folders = _all.Count(i => i.IsFolder);
        var sameNote = copies.Count > 0
            ? $" 같은 파일 사본 {copies.Count:N0}개({TidyItemViewModel.FormatBytes(copies.Sum(i => i.File.SizeBytes))})는 남길 것 하나씩만 두고 지울 수 있습니다."
            : string.Empty;
        var folderNote = folders > 0 ? $" 빈 폴더 {folders:N0}개." : string.Empty;
        Summary = $"파일 {_all.Count(i => !i.IsFolder):N0}개를 살폈습니다. 지워도 됨 {del.Count:N0}개 ({TidyItemViewModel.FormatBytes(del.Sum(i => i.File.SizeBytes))}), " +
                  $"확인 필요 {review:N0}개, 남김 {keep:N0}개." + sameNote + folderNote +
                  (_lastScan is { ExcludedFolders: > 0 } s ? $" 시스템·프로그램·백업 폴더 {s.ExcludedFolders:N0}곳은 보지 않았습니다." : string.Empty);
    }

    private void RebuildVisible()
    {
        var list = FilterIndex == 5
            // 같은 파일 묶음: 아끼는 용량이 큰 묶음부터, 묶음 안에서는 남길 것이 먼저.
            ? Matching().OrderByDescending(i => i.GroupWasteBytes).ThenBy(i => i.GroupId).ThenBy(i => i.IsGroupKeeper ? 0 : 1).ThenBy(i => i.File.FullPath, StringComparer.OrdinalIgnoreCase).ToList()
            : Matching().OrderBy(i => i.Verdict).ThenByDescending(i => i.File.SizeBytes).ToList();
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
        SetChecked(_all.Where(i => i.IsDelete && !i.Rule.Protected && !i.IsGroupKeeper), true);
    }

    /// <summary>
    /// 지금 필터에 해당하는 파일을 모두 고른다(목록에 다 안 보여도). 프로그램 파일과 최근 30일 안에 쓴 파일은 고르지 않는다.
    /// 같은 파일 묶음의 남길 것도 고르지 않는다. 고른 수와 크기, 목록에 안 보이는 수는 아래에 표시되고, 옮기기 전에 한 번 더 묻는다.
    /// </summary>
    [RelayCommand]
    private void CheckAllShown()
    {
        // 같은 파일 묶음의 남길 것은 고르지 않는다: 전체 선택으로 하나도 안 남는 일이 없게 한다.
        SetChecked(Matching().Where(i => !i.Rule.Protected && !i.IsGroupKeeper), true);
    }

    private IEnumerable<TidyItemViewModel> Matching() => FilterIndex switch
    {
        1 => _all.Where(i => i.IsDelete),
        2 => _all.Where(i => i.IsReview),
        3 => _all.Where(i => i.IsKeep),
        4 => _all,
        5 => _all.Where(i => i.InGroup),
        6 => _all.Where(i => i.IsFolder),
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
            Status = "Jev 키를 저장했습니다.";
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

    private static bool CompareCandidate(TidyItemViewModel i) =>
        i.JevAnswer?.Choice is not null && i.AgyAnswer is null;

    public Func<int, Task<bool>>? ConfirmCompareAsync { get; set; }

    /// <summary>
    /// 분석용: Jev가 답한 파일 전부를 agy에도 물어 두 모델의 답을 나란히 본다(별도 지시가 있을 때까지). 화면의 판정은 바꾸지 않는다.
    /// </summary>
    private async Task CompareAsync()
    {
        if (IsBusy || _escalate is not { IsConfigured: true } judge) return;
        var batch = _all.Where(CompareCandidate).ToList();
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

    /// <summary>
    /// 고른 항목에서 처리해도 되는 것만 뽑는다. 같은 파일 묶음의 파일을 전부 골랐거나, 남는 사본이 이미 바뀌었거나 없어진 묶음은
    /// 하나도 안 남게 되므로 그 묶음의 항목은 모두 뺀다. 빠진 수는 <paramref name="blocked"/>로 돌려준다.
    /// </summary>
    private List<TidyItemViewModel> AllowedToRemove(List<TidyItemViewModel> picked, out int blocked)
    {
        var pickedSet = picked.ToHashSet();
        var blockedGroups = new HashSet<int>();
        foreach (var gid in picked.Where(i => i.InGroup).Select(i => i.GroupId).Distinct())
        {
            var stays = _all.Where(i => i.GroupId == gid && !pickedSet.Contains(i)).ToList();
            if (!stays.Any(i => !ChangedSinceScan(i)))
                blockedGroups.Add(gid);
        }
        var allowed = picked.Where(i => !blockedGroups.Contains(i.GroupId) || !i.InGroup).ToList();
        blocked = picked.Count - allowed.Count;
        return allowed;
    }

    /// <summary>처리 직전에 한 번 더: 같은 묶음에 아직 멀쩡히 남아 있는 다른 파일이 있는지(이번 처리로 이미 옮긴 것은 제외).</summary>
    private bool OtherCopyStays(TidyItemViewModel item, HashSet<TidyItemViewModel> goneNow) =>
        !item.InGroup || _all.Any(i => i.GroupId == item.GroupId && i != item && !goneNow.Contains(i) && !ChangedSinceScan(i));

    /// <summary>처리한 항목을 목록에서 빼고, 사본이 모두 빠져 하나만 남은 묶음은 묶음 표시를 거둔다.</summary>
    private void Remove(TidyItemViewModel item)
    {
        item.PropertyChanged -= OnItemChanged;
        _all.Remove(item);
    }

    private void DissolveLoneGroups()
    {
        foreach (var g in _all.Where(i => i.InGroup).GroupBy(i => i.GroupId).Where(g => g.Count() == 1))
            g.First().LeaveGroup();
    }

    private string BlockedNote(int blocked) => blocked > 0
        ? $" 같은 파일이 하나도 안 남게 되는 {blocked:N0}개는 처리하지 않았습니다."
        : string.Empty;

    public bool CanJudgeAll => JevReady && _all.Any(i => !i.IsFolder) && !IsBusy;
    public int AllFilesCount => _all.Count(i => !i.IsFolder);
    public string JudgeAllButtonText => $"전체 {AllFilesCount:N0}개를 Jev·agy에 한 번씩";

    /// <summary>View가 설정한다. 전체를 Jev와 agy에 보내기 전에 묻는다. 없으면 보내지 않는다.</summary>
    public Func<int, Task<bool>>? ConfirmAllAsync { get; set; }

    /// <summary>
    /// 모든 파일(보호·규칙 판정·사본 포함, 빈 폴더 제외)을 Jev에 한 번, 이어서 agy에 한 번 보낸다.
    /// 평소 판정 대상인 파일은 Jev 답이 화면 판정에 반영되고, 나머지는 답만 남긴다. agy 답은 화면 판정을 바꾸지 않고 비교용으로만 남는다.
    /// 답은 판정 저장 폴더의 jev·agy·비교 파일에 모두 들어간다. 판정은 의견이라 파일을 고르거나 옮기지 않는다.
    /// </summary>
    [RelayCommand]
    private async Task JudgeAllAsync()
    {
        if (IsBusy || !_judge.IsConfigured) return;
        var batch = _all.Where(i => !i.IsFolder).OrderByDescending(i => i.File.SizeBytes).ToList();
        if (batch.Count == 0) return;
        if (ConfirmAllAsync is null || !await ConfirmAllAsync(batch.Count)) return;

        IsJudging = true;
        foreach (var item in batch) item.IsJudging = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        try
        {
            JudgeProgress = $"전체 Jev 판정 받는 중… 0/{batch.Count:N0}";
            var jevResults = await _judge.JudgeAsync(batch.Select(i => i.File).ToList(),
                new Progress<int>(n => JudgeProgress = $"전체 Jev 판정 받는 중… {n:N0}/{batch.Count:N0}"), ct);
            for (var i = 0; i < batch.Count; i++)
            {
                if (batch[i].IsJudgeable) batch[i].ApplyJudgement(jevResults[i]);
                else batch[i].RecordJevAnswer(jevResults[i]);
            }
            var jevFailed = jevResults.Count(r => r.Verdict is null);
            Status = jevFailed == batch.Count
                ? $"Jev 판정을 받지 못했습니다: {jevResults.First().Error}"
                : $"Jev에 {batch.Count:N0}개를 보냈습니다." + (jevFailed > 0 ? $" {jevFailed:N0}개는 실패했습니다." : string.Empty);
            SaveReport();

            if (_escalate is { IsConfigured: true } agy && jevFailed < batch.Count)
            {
                JudgeProgress = $"전체 agy 판정 받는 중… 0/{batch.Count:N0}";
                var agyResults = await agy.JudgeAsync(batch.Select(i => i.File).ToList(),
                    new Progress<int>(n => JudgeProgress = $"전체 agy 판정 받는 중… {n:N0}/{batch.Count:N0}"), ct);
                for (var i = 0; i < batch.Count; i++)
                    batch[i].RecordComparison(agyResults[i]);
                var agyFailed = agyResults.Count(r => r.Verdict is null);
                Status = $"Jev와 agy에 각각 {batch.Count:N0}개를 보냈습니다." +
                         (agyFailed > 0 ? $" agy는 {agyFailed:N0}개가 실패했습니다." : string.Empty) +
                         " 화면의 판정은 Jev 답만 반영했고, 고른 파일은 없습니다.";
            }
            else if (_escalate is not { IsConfigured: true })
                Status += " agy는 설정되어 있지 않아 보내지 않았습니다.";
        }
        catch (OperationCanceledException)
        {
            Status = "전체 판정을 취소했습니다. 이미 받은 답은 남아 있습니다.";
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

    [RelayCommand]
    private async Task MoveCheckedAsync()
    {
        var picked = AllowedToRemove(_all.Where(i => i.IsChecked).ToList(), out var blocked);
        if (IsBusy || (picked.Count == 0 && blocked == 0)) return;
        if (picked.Count == 0)
        {
            Status = BlockedNote(blocked).Trim();
            return;
        }
        if (ConfirmMoveAsync is null || !await ConfirmMoveAsync(picked.Count, picked.Sum(i => i.File.SizeBytes))) return;

        IsMoving = true;
        int moved = 0, changed = 0, failed = 0, foldersRemoved = 0, lastCopyKept = 0;
        var batchId = Guid.NewGuid();
        var gone = new HashSet<TidyItemViewModel>();
        try
        {
            using var _ = await _gate.EnterAsync();
            foreach (var item in picked)
            {
                if (item.IsFolder)
                {
                    // 빈 폴더는 안에 아무것도 없어 보관함에 넣을 것이 없다. 다시 훑어 비어 있을 때만 지운다.
                    switch (EmptyFolderRemover.TryRemove(item.File.FullPath))
                    {
                        case EmptyFolderOutcome.Removed: foldersRemoved++; gone.Add(item); Remove(item); break;
                        case EmptyFolderOutcome.NotEmpty: changed++; break;
                        default: failed++; break;
                    }
                    continue;
                }
                // 살핀 뒤에 바뀐 파일은 옮기지 않는다. 판정이 그때의 파일에 대한 것이기 때문이다.
                if (ChangedSinceScan(item))
                {
                    changed++;
                    continue;
                }
                if (!OtherCopyStays(item, gone))
                {
                    lastCopyKept++;
                    continue;
                }
                try
                {
                    if (await _staging.StageAsync(item.File.FullPath, item.File.SizeBytes, string.Empty, batchId) is not null)
                    {
                        moved++;
                        gone.Add(item);
                        Remove(item);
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
            DissolveLoneGroups();
            Status = $"{moved:N0}개를 보관함으로 옮겼습니다." +
                     (foldersRemoved > 0 ? $" 빈 폴더 {foldersRemoved:N0}개는 보관함 없이 지웠습니다(안에 아무것도 없었습니다)." : string.Empty) +
                     (changed > 0 ? $" {changed:N0}개는 살핀 뒤에 바뀌거나 없어져 그대로 두었습니다." : string.Empty) +
                     BlockedNote(blocked + lastCopyKept) +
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
        var picked = AllowedToRemove(_all.Where(i => i.IsChecked).ToList(), out var blocked);
        if (IsBusy || _fileOp is null || (picked.Count == 0 && blocked == 0)) return;
        if (picked.Count == 0)
        {
            Status = BlockedNote(blocked).Trim();
            return;
        }
        if (ConfirmDeleteAsync is null || !await ConfirmDeleteAsync(picked.Count, picked.Sum(i => i.File.SizeBytes))) return;

        IsMoving = true;
        int deleted = 0, changed = 0, failed = 0, notRecyclable = 0, foldersRemoved = 0, lastCopyKept = 0;
        var gone = new HashSet<TidyItemViewModel>();
        try
        {
            using var _ = await _gate.EnterAsync();
            foreach (var item in picked)
            {
                if (item.IsFolder)
                {
                    switch (EmptyFolderRemover.TryRemove(item.File.FullPath))
                    {
                        case EmptyFolderOutcome.Removed: foldersRemoved++; gone.Add(item); Remove(item); break;
                        case EmptyFolderOutcome.NotEmpty: changed++; break;
                        default: failed++; break;
                    }
                    continue;
                }
                if (ChangedSinceScan(item))
                {
                    changed++;
                    continue;
                }
                if (!OtherCopyStays(item, gone))
                {
                    lastCopyKept++;
                    continue;
                }
                try
                {
                    switch (await _fileOp.MoveToRecycleBinAsync(item.File.FullPath))
                    {
                        case RecycleOutcome.Recycled:
                            deleted++;
                            gone.Add(item);
                            Remove(item);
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
            DissolveLoneGroups();
            Status = $"{deleted:N0}개를 휴지통으로 보냈습니다." +
                     (foldersRemoved > 0 ? $" 빈 폴더 {foldersRemoved:N0}개는 휴지통 없이 지웠습니다(안에 아무것도 없었습니다)." : string.Empty) +
                     BlockedNote(blocked + lastCopyKept) +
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
