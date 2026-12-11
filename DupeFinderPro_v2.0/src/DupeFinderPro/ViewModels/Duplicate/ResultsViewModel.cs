using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using System.Collections.ObjectModel;

namespace DupeFinderPro.ViewModels.Duplicate;

public sealed partial class ResultsViewModel : ViewModelBase
{
    private readonly ScanJobService _scanJobService;
    private readonly CleanupOrchestrator _cleanup;
    private readonly IStagingStore? _staging;

    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _applyCts;
    private ScanJob? _currentJob;

    // ── Scan progress ─────────────────────────────────────────────────────
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlank))]
    private bool _isScanning;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultsHeadline))]
    [NotifyPropertyChangedFor(nameof(IsBlank))]
    private bool _hasResults;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlank))]
    private bool _isEmpty;

    /// <summary>스캔한 적도, 열어 둔 결과도 없는 상태. 이때 "아직 스캔한 적이 없습니다" 안내를 보인다.</summary>
    public bool IsBlank => !IsScanning && !HasResults && !IsEmpty && !IsScanFailed && !IsFinished && !HasScanError;
    [ObservableProperty] private string _phaseLabel    = string.Empty;
    [ObservableProperty] private string _currentFile   = string.Empty;
    [ObservableProperty] private int    _progressValue;
    [ObservableProperty] private int    _progressMax   = 100;
    [ObservableProperty] private bool   _isIndeterminate;
    /// <summary>진행 단계 이름 (마녀 그림 옆 제목).</summary>
    [ObservableProperty] private string _stageTitle    = string.Empty;
    /// <summary>"N개 중 M개" 줄.</summary>
    [ObservableProperty] private string _stageLine     = string.Empty;
    /// <summary>0–1. 진행률을 알 때만 의미가 있다.</summary>
    [ObservableProperty] private double _progressFraction;

    // ── Scan failure ──────────────────────────────────────────────────────
    /// <summary>스캔이 실패해 결과가 없다. 실패 화면(다시 스캔 버튼)을 보인다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlank))]
    private bool   _isScanFailed;
    /// <summary>실패 원인 경로. 오류 문구에서 찾지 못하면 빈 문자열이고, "이 폴더를 빼고 다시 스캔"을 숨긴다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailedPath))]
    private string _failedPath = string.Empty;
    public bool HasFailedPath => FailedPath.Length > 0;
    /// <summary>오류 패널의 굵은 첫 말. 스캔 실패와 처리 거부(5,000개 한도 등)를 구분한다.</summary>
    [ObservableProperty] private string _errorTitle = "스캔 실패";
    [ObservableProperty] private string _errorLead  = string.Empty;

    /// <summary>빈 상태 설명: "{날짜 시각}에 파일 {N}개를 비교했습니다."</summary>
    [ObservableProperty] private string _emptyDetail = string.Empty;
    /// <summary>"그룹 N개 중 M개 표시"</summary>
    [ObservableProperty] private string _visibleGroupsLabel = string.Empty;

    /// <summary>실패한 스캔의 설정에 실패 경로를 제외 폴더로 넣어 새 스캔 화면을 연다. MainWindowViewModel이 받는다.</summary>
    public event Action<ScanFilter, string>? ExcludeAndRescanRequested;
    /// <summary>처리 완료 화면의 "보관함 보기".</summary>
    public event Action? OpenStagingRequested;
    /// <summary>빈 상태의 "새 스캔" · "스캔 기록 보기".</summary>
    public event Action? NewScanRequested;
    public event Action? HistoryRequested;

    [RelayCommand] private void OpenNewScan() => NewScanRequested?.Invoke();
    [RelayCommand] private void OpenHistory() => HistoryRequested?.Invoke();

    // ── Batch progress (일괄 처리 중) ──────────────────────────────────────
    [ObservableProperty] private int    _applyTotal;
    [ObservableProperty] private int    _applyDone;
    [ObservableProperty] private double _applyFraction;
    [ObservableProperty] private string _applyTitle       = string.Empty;
    [ObservableProperty] private string _applyLine        = string.Empty;
    [ObservableProperty] private string _applyCurrentFile = string.Empty;

    // ── Finished (처리 완료) ───────────────────────────────────────────────
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlank))]
    private bool   _isFinished;
    /// <summary>모두 끝났으면 true(의식 마지막 프레임), 중단·실패가 섞였으면 false(멈춘 자리의 프레임).</summary>
    [ObservableProperty] private bool   _finishedComplete;
    [ObservableProperty] private string _finishTitle = string.Empty;
    [ObservableProperty] private string _finishLine  = string.Empty;
    [ObservableProperty] private string _finishHint  = string.Empty;
    [ObservableProperty] private bool   _finishHasStaged;
    [ObservableProperty] private bool   _canUndoAll;
    private IReadOnlyList<Guid> _finishedBatches = [];
    private List<DuplicateGroupViewModel> _finishedGroups = [];

    // ── Result summary ────────────────────────────────────────────────────
    [ObservableProperty] private int    _totalGroups;
    [ObservableProperty] private int    _totalFiles;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultsHeadline))]
    private string _totalWasted   = string.Empty;

    /// <summary>결과 화면 제목: 결과가 있으면 비울 수 있는 용량을 문장으로, 없으면 "결과".</summary>
    public string ResultsHeadline =>
        HasResults && !string.IsNullOrEmpty(TotalWasted) ? $"{TotalWasted}를 비울 수 있습니다" : "결과";
    [ObservableProperty] private string _freedSpace    = string.Empty;
    [ObservableProperty] private bool   _hasFreedSpace;
    [ObservableProperty] private string _stagedSpace   = string.Empty;
    [ObservableProperty] private bool   _hasStagedSpace;
    [ObservableProperty] private string _scanDuration  = string.Empty;
    [ObservableProperty] private string _scanName      = string.Empty;
    [ObservableProperty] private string _errorMessage  = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlank))]
    private bool   _hasScanError;
    [ObservableProperty] private bool   _hasSkippedFiles;
    [ObservableProperty] private string _skippedSummary = string.Empty;
    [ObservableProperty] private string _skippedPaths   = string.Empty;
    [ObservableProperty] private bool   _hasMergedAliases;
    [ObservableProperty] private string _mergedAliasSummary = string.Empty;
    [ObservableProperty] private bool   _hasExcludedByRule;
    [ObservableProperty] private string _excludedByRuleSummary = string.Empty;

    /// <summary>
    /// 계획 요약(그룹·파일·용량·폴더별 줄·경고)을 받아 사용자의 동의를 묻는다. View가 설정하며, 없으면 일괄·파일별 모두 실행하지 않는다.
    /// </summary>
    public Func<PlanSummary, Task<bool>>? ConfirmPlanAsync { get; set; }

    /// <summary>한 번에 실행할 수 있는 작업 수. 넘으면 실행하지 않고 나눠서 하라고 알린다.</summary>
    public int MaxActionsPerRun { get; set; } = PlanSummary.DefaultMaxActionsPerRun;

    /// <summary>확인 창이 떠 있는 동안의 계획. 확인 창의 "계획 저장"이 이것을 파일로 남긴다.</summary>
    private IReadOnlyList<GroupPlan> _pendingPlans = [];

    /// <summary>확인 창에서 고른 파일에 지금 동의를 기다리는 계획을 저장한다.</summary>
    public void ExportPendingPlan(string path) => PlanExport.Write(path, _pendingPlans);

    // ── Cleanup options ────────────────────────────────────────────────────
    [ObservableProperty] private string _quarantinePath = QuarantineFolder.DefaultPath;
    [ObservableProperty] private string _moveToPath = string.Empty;
    /// <summary>"삭제"를 휴지통으로 보낸다. 기본(false)은 보관함으로 옮긴다.</summary>
    [ObservableProperty] private bool   _useRecycleBin;
    [ObservableProperty] private bool   _isApplying;
    /// <summary>동의한 뒤 실제로 처리하는 중. 확인 창을 기다리는 동안에는 false라 "처리 중단"을 보이지 않는다.</summary>
    [ObservableProperty] private bool   _isExecuting;

    public string QuarantineFolderName => FolderDisplayName(QuarantinePath);
    public string MoveToFolderName     => FolderDisplayName(MoveToPath);

    // ── Preview ───────────────────────────────────────────────────────────
    [ObservableProperty] private FileEntryViewModel? _selectedFile;
    [ObservableProperty] private Bitmap?             _previewBitmap;
    [ObservableProperty] private bool                _isImagePreview;
    [ObservableProperty] private bool                _hasSelectedFile;

    // ── Sort / Filter ─────────────────────────────────────────────────────
    [ObservableProperty] private string _selectedSortMode   = "낭비 공간";
    [ObservableProperty] private string _filterExtension    = string.Empty;
    [ObservableProperty] private double _filterMinSizeMb;

    public static IReadOnlyList<string> SortModeLabels { get; } =
        ["낭비 공간", "파일 수", "파일명", "파일 크기"];

    // ── Groups ────────────────────────────────────────────────────────────
    private readonly List<DuplicateGroupViewModel> _allGroups = [];
    public ObservableCollection<DuplicateGroupViewModel> Groups { get; } = [];

    /// <summary>
    /// 화면에 그리는 한 줄 목록: 그룹 머리와(펼친 그룹의) 파일 줄. 가상화 목록이 이것을 그린다.
    /// Groups가 바뀌면 다시 만들고, 그룹 하나를 접고 펼 때는 그 그룹의 파일 줄만 넣고 뺀다.
    /// </summary>
    [ObservableProperty] private ObservableCollection<LedgerRow> _rows = [];
    private readonly Dictionary<DuplicateGroupViewModel, GroupHeaderRow> _headers = [];

    private void RebuildRows()
    {
        _headers.Clear();
        var list = new List<LedgerRow>(Groups.Count * 4);
        foreach (var g in Groups)
        {
            var header = new GroupHeaderRow(g);
            _headers[g] = header;
            list.Add(header);
            if (g.IsExpanded)
                AddFileRows(list, g);
        }
        Rows = new ObservableCollection<LedgerRow>(list);
    }

    private static void AddFileRows(List<LedgerRow> list, DuplicateGroupViewModel g)
    {
        for (var i = 0; i < g.Files.Count; i++)
            list.Add(new FileRow(g, g.Files[i], i == g.Files.Count - 1));
    }

    /// <summary>그룹 하나를 접거나 펼 때 그 그룹의 파일 줄만 넣고 뺀다.</summary>
    private void OnGroupExpandedChanged(DuplicateGroupViewModel g)
    {
        if (!_headers.TryGetValue(g, out var header))
            return;
        var at = Rows.IndexOf(header);
        if (at < 0)
            return;
        if (g.IsExpanded)
        {
            var add = new List<LedgerRow>();
            AddFileRows(add, g);
            for (var i = 0; i < add.Count; i++)
                Rows.Insert(at + 1 + i, add[i]);
        }
        else
        {
            while (at + 1 < Rows.Count && Rows[at + 1] is FileRow fr && fr.Group == g)
                Rows.RemoveAt(at + 1);
        }
    }

    /// <param name="staging">처리 완료 화면의 "모두 되돌리기"가 쓴다. 없으면 그 버튼을 보이지 않는다.</param>
    /// <param name="advisor">LLM 추천. 없으면 추천 칸을 보이지 않는다.</param>
    public ResultsViewModel(ScanJobService scanJobService, CleanupOrchestrator cleanup, IStagingStore? staging = null, IKeeperAdvisor? advisor = null, string? reportDir = null)
    {
        _adviceReportDir = reportDir ?? Tidy.TidyJudgementReport.DefaultRoot;
        _scanJobService = scanJobService;
        _cleanup = cleanup;
        _staging = staging;
        _advisor = advisor;
        AdvisorReady = advisor?.IsConfigured == true;
    }

    // ── 폴더째 겹치는 곳 ──────────────────────────────────────────────────
    /// <summary>같은 파일을 여러 개 나눠 가진 폴더 쌍. 폴더째 복사한 백업을 한 줄로 보여 준다.</summary>
    public ObservableCollection<FolderPairViewModel> FolderPairs { get; } = [];
    [ObservableProperty] private bool _hasFolderPairs;
    /// <summary>접힌 줄에 보이는 한 줄: "폴더 쌍 N개 · 가장 큰 쌍 …". 펼치면 목록이 보인다(기본은 접힘).</summary>
    [ObservableProperty] private string _folderPairsHeadline = string.Empty;
    [ObservableProperty] private bool _folderPairsExpanded;

    [RelayCommand]
    private void ToggleFolderPairs() => FolderPairsExpanded = !FolderPairsExpanded;

    /// <summary>위쪽 영역(알림·요약·폴더 쌍)을 접어 그룹 목록을 넓게 본다. 새 스캔을 시작하면 다시 펼친다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryToggleText))]
    private bool _summaryCollapsed;

    public string SummaryToggleText => SummaryCollapsed ? "위쪽 요약 펼치기" : "위쪽 요약 접기";

    [RelayCommand]
    private void ToggleSummary() => SummaryCollapsed = !SummaryCollapsed;

    /// <summary>"이 쌍만 보기"로 고른 쌍. 있으면 목록에 그 두 폴더에 모두 사본이 있는 그룹만 보인다.</summary>
    private FolderPair? _folderFilter;
    [ObservableProperty] private string _folderFilterLabel = string.Empty;
    [ObservableProperty] private bool _hasFolderFilter;

    private void BuildFolderPairs()
    {
        FolderPairs.Clear();
        foreach (var p in FolderOverlap.Find(_allGroups.Select(g => g.Group)))
            FolderPairs.Add(new FolderPairViewModel(p, ShowFolderPair, KeepFolderSide));
        HasFolderPairs = FolderPairs.Count > 0;
        FolderPairsExpanded = false;
        FolderPairsHeadline = FolderPairs.FirstOrDefault() is { } top
            ? $"폴더째 겹치는 곳 {FolderPairs.Count}쌍. 가장 큰 쌍은 {top.NameA}와 {top.NameB} ({top.Size})"
            : string.Empty;
    }

    private void ShowFolderPair(FolderPair pair)
    {
        _folderFilter = pair;
        FolderFilterLabel = $"두 폴더({pair.FolderA}, {pair.FolderB})에 모두 사본이 있는 그룹만 보는 중";
        HasFolderFilter = true;
        ApplySortFilter();
    }

    [RelayCommand]
    private void ClearFolderFilter()
    {
        _folderFilter = null;
        HasFolderFilter = false;
        FolderFilterLabel = string.Empty;
        ApplySortFilter();
    }

    /// <summary>쌍의 한쪽 사본을 유지하고 다른 쪽을 삭제로 둔다. 목록을 그 쌍으로 좁혀 무엇이 바뀌었는지 보이게 한다. 처리는 [전체 적용]에서.</summary>
    private void KeepFolderSide(FolderPair pair, char keep)
    {
        if (IsApplying) return;
        var changed = 0;
        var groups = 0;
        foreach (var g in _allGroups.Where(g => pair.Covers(g.Group)))
        {
            var n = g.KeepSide(pair, keep);
            changed += n;
            if (n > 0) groups++;
        }
        ShowFolderPair(pair);
        var (kept, cleared) = keep == 'A' ? (pair.FolderA, pair.FolderB) : (pair.FolderB, pair.FolderA);
        BulkNotice = changed == 0
            ? "바뀐 파일이 없습니다. 이미 그렇게 골라져 있거나, 남길 쪽 사본이 처리된 그룹입니다."
            : $"{kept} 쪽을 남기고 {cleared} 쪽 파일 {changed:N0}개(그룹 {groups:N0}개)를 삭제로 정했습니다. 바로 처리하지 않습니다. [전체 적용]을 눌러야 처리합니다.";
    }

    // ── LLM 추천 ─────────────────────────────────────────────────────────
    private readonly IKeeperAdvisor? _advisor;
    public bool HasAdvisor => _advisor is not null;
    /// <summary>키가 있어 추천을 받을 수 있다.</summary>
    [ObservableProperty] private bool _advisorReady;
    /// <summary>키 입력 칸. 저장하면 바로 비운다.</summary>
    [ObservableProperty] private string _advisorKeyInput = string.Empty;
    [ObservableProperty] private string _advisorNotice = string.Empty;
    [ObservableProperty] private bool _isAdvisingBatch;
    /// <summary>경로를 외부로 보내기 전에 한 번 묻는다. View가 설정하며, 없으면 보내지 않는다.</summary>
    public Func<Task<bool>>? ConfirmAdvisorSendAsync { get; set; }
    private bool _advisorConsented;
    /// <summary>"보이는 그룹 추천 받기" 한 번에 보내는 그룹 수.</summary>
    public const int AdviseBatchSize = 20;

    [RelayCommand]
    private void SaveAdvisorKey()
    {
        if (_advisor is null || string.IsNullOrWhiteSpace(AdvisorKeyInput)) return;
        try
        {
            _advisor.SaveKey(AdvisorKeyInput);
            AdvisorNotice = "키를 이 PC 사용자 계정으로 암호화해 저장했습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            AdvisorNotice = $"키를 저장하지 못했습니다: {ex.Message}";
        }
        AdvisorKeyInput = string.Empty;
        RefreshAdvisorState();
    }

    [RelayCommand]
    private void ClearAdvisorKey()
    {
        if (_advisor is null) return;
        try
        {
            _advisor.SaveKey(string.Empty);
            AdvisorNotice = "저장한 키를 지웠습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AdvisorNotice = $"키를 지우지 못했습니다: {ex.Message}";
        }
        RefreshAdvisorState();
    }

    private async Task<bool> EnsureAdvisorConsentAsync()
    {
        if (_advisorConsented) return true;
        if (ConfirmAdvisorSendAsync is null || !await ConfirmAdvisorSendAsync()) return false;
        _advisorConsented = true;
        return true;
    }

    private async Task RequestAdviceAsync(DuplicateGroupViewModel group)
    {
        if (_advisor is null || !AdvisorReady || group.IsAdvising || !await EnsureAdvisorConsentAsync())
            return;
        await AdviseOneAsync(group, CancellationToken.None);
    }

    // 추천 결과는 받을 때마다 판정 저장 폴더의 중복추천\추천-날짜시각.csv 에 남긴다(한 번 켠 동안 같은 파일에 이어 쓴다).
    private readonly KeeperAdviceReport _adviceReport = new();
    private readonly string _adviceReportDir;
    private string? _adviceReportStamp;

    private void SaveAdviceReport(IReadOnlyList<FileEntry> files, KeeperAdviceResult result)
    {
        try
        {
            _adviceReport.Add(files, result, _advisor?.Provider ?? AdvisorProvider.AnthropicApi);
            _adviceReportStamp ??= DateTime.Now.ToString("yyyyMMdd-HHmmss");
            _adviceReport.Save(_adviceReportDir, _adviceReportStamp);
            OnPropertyChanged(nameof(AdviceReportPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AdvisorNotice = $"추천 목록은 저장하지 못했습니다: {ex.Message}";
        }
    }

    /// <summary>추천 목록 CSV 위치. 저장한 적이 없으면 비어 있다.</summary>
    public string AdviceReportPath => _adviceReport.FilePath ?? string.Empty;

    private async Task AdviseOneAsync(DuplicateGroupViewModel group, CancellationToken ct)
    {
        var present = group.Files.Where(f => !f.IsDone).Select(f => f.Current).ToList();
        if (present.Count < 2)
        {
            group.ShowAdviceError("남은 사본이 하나뿐이라 추천할 것이 없습니다.");
            return;
        }
        group.IsAdvising = true;
        KeeperAdviceResult outcome;
        try
        {
            var advice = await _advisor!.AdviseAsync(present, ct);
            group.ShowAdvice(advice);
            outcome = new KeeperAdviceResult(advice, null);
        }
        catch (KeeperAdviceException ex)
        {
            group.ShowAdviceError(ex.Message);
            outcome = new KeeperAdviceResult(null, ex.Message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 외부 호출에서 예상 밖의 예외가 나도 앱이 꺼지지 않게 한다.
            group.ShowAdviceError($"추천을 받지 못했습니다: {ex.Message}");
            outcome = new KeeperAdviceResult(null, ex.Message);
        }
        finally
        {
            group.IsAdvising = false;
        }
        // 목록 저장은 추천을 보여 준 뒤에 따로 한다. 저장이 어긋나도 받은 추천을 오류로 바꾸지 않는다.
        SaveAdviceReport(present, outcome);
    }

    // ── 추천 방식: agy CLI(로그인한 계정) 또는 Anthropic API 키 ─────────────
    // 라디오 버튼은 켜질 때 true, 꺼질 때 false를 쓴다. 켜질 때만 방식을 바꾼다.
    private void Choose(bool value, AdvisorProvider provider)
    {
        if (_advisor is null || !value || _advisor.Provider == provider) return;
        _advisor.SetProvider(provider);
        RefreshAdvisorState();
    }

    /// <summary>agy CLI로 추천받는다.</summary>
    public bool UseAgy
    {
        get => _advisor?.Provider == AdvisorProvider.AgyCli;
        set => Choose(value, AdvisorProvider.AgyCli);
    }
    /// <summary>Anthropic API 키로 추천받는다.</summary>
    public bool UseApi
    {
        get => _advisor?.Provider == AdvisorProvider.AnthropicApi;
        set => Choose(value, AdvisorProvider.AnthropicApi);
    }
    /// <summary>Jev(OpenRouter 키)로 추천받는다. 확신이 낮은 그룹은 agy가 있으면 agy로 다시 묻는다.</summary>
    public bool UseJev
    {
        get => _advisor?.Provider == AdvisorProvider.Jev;
        set => Choose(value, AdvisorProvider.Jev);
    }
    public bool AgyInstalled => _advisor?.AgyInstalled == true;
    /// <summary>키가 필요한 방식(API·Jev)인데 키가 없다: 키 입력 칸을 보인다.</summary>
    public bool NeedsApiKey => _advisor is not null && !UseAgy && !_advisor.ApiKeyReady;
    public bool CanClearApiKey => _advisor is not null && !UseAgy && _advisor.ApiKeyReady;
    /// <summary>도구 모음 버튼 옆의 짧은 상태: "agy" / "API" / "설정 필요".</summary>
    public string AdvisorStatus => !AdvisorReady ? "설정 필요" : UseAgy ? "agy CLI" : UseJev ? "Jev" : "Anthropic API";
    public string AdvisorKeyWatermark => UseJev ? "Jev 키 (TypeSafe 또는 sk-or-…)" : "sk-ant-…";

    private void RefreshAdvisorState()
    {
        AdvisorReady = _advisor?.IsConfigured == true;
        OnPropertyChanged(nameof(UseAgy));
        OnPropertyChanged(nameof(UseApi));
        OnPropertyChanged(nameof(UseJev));
        OnPropertyChanged(nameof(AdvisorKeyWatermark));
        OnPropertyChanged(nameof(NeedsApiKey));
        OnPropertyChanged(nameof(CanClearApiKey));
        OnPropertyChanged(nameof(AdvisorStatus));
        if (UseAgy && !AgyInstalled)
            AdvisorNotice = "agy CLI를 찾지 못했습니다. 설치한 뒤 앱을 다시 켜거나 API 키 방식을 고르세요.";
    }

    /// <summary>
    /// 지금 보이는 그룹 중 추천이 없는 것부터 최대 20개를 한 번에 보낸다. agy는 한 번 부르는 데 시간이 걸려 한 묶음으로 보낸다.
    /// 선택값은 바꾸지 않는다.
    /// </summary>
    [RelayCommand]
    private async Task AdviseVisibleAsync()
    {
        if (_advisor is null || !AdvisorReady || IsAdvisingBatch || !await EnsureAdvisorConsentAsync())
            return;
        var targets = Groups.Where(g => !g.HasAdvice && !g.IsAdvising && g.Files.Count(f => !f.IsDone) > 1)
                            .Take(AdviseBatchSize).ToList();
        if (targets.Count == 0)
        {
            AdvisorNotice = "추천을 받을 그룹이 없습니다. 보이는 그룹은 모두 추천을 받았습니다.";
            return;
        }
        IsAdvisingBatch = true;
        AdvisorNotice = UseAgy
            ? $"그룹 {targets.Count}개를 agy에 보냈습니다. 1~2분 걸릴 수 있습니다…"
            : UseJev ? $"그룹 {targets.Count}개를 Jev에 묻는 중… 확신이 낮은 그룹은 agy로 다시 묻습니다."
            : $"그룹 {targets.Count}개 추천을 받는 중…";
        foreach (var g in targets) g.IsAdvising = true;
        try
        {
            var inputs = targets.Select(g => (IReadOnlyList<FileEntry>)g.Files.Where(f => !f.IsDone).Select(f => f.Current).ToList()).ToList();
            var results = await _advisor.AdviseManyAsync(inputs, CancellationToken.None);
            for (var i = 0; i < targets.Count; i++)
            {
                var r = i < results.Count ? results[i] : new KeeperAdviceResult(null, "추천을 받지 못했습니다.");
                if (r.Advice is { } a) targets[i].ShowAdvice(a);
                else targets[i].ShowAdviceError(r.Error ?? "추천을 받지 못했습니다.");
                SaveAdviceReport(inputs[i], r);
            }
            var ok = targets.Count(g => g.HasAdvice);
            AdvisorNotice = ok == targets.Count
                ? $"그룹 {ok}개에 추천을 붙였습니다. 그룹마다 [추천대로]를 눌러야 선택값이 바뀝니다."
                : $"그룹 {targets.Count}개 중 {ok}개에 추천을 붙였습니다. 못 받은 그룹은 그룹 머리에 이유가 있습니다.";
            if (_adviceReport.FilePath is { } saved) AdvisorNotice += $" 추천 목록을 저장했습니다: {saved}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            foreach (var g in targets.Where(g => !g.HasAdvice))
                g.ShowAdviceError($"추천을 받지 못했습니다: {ex.Message}");
            AdvisorNotice = $"추천을 받지 못했습니다: {ex.Message}";
        }
        finally
        {
            foreach (var g in targets) g.IsAdvising = false;
            IsAdvisingBatch = false;
        }
    }

    public void StartScan(ScanJob job)
    {
        _currentJob = job;
        ScanName = job.Name;
        IsScanning = true;
        HasResults = false;
        IsEmpty = false;
        HasScanError = false;
        IsScanFailed = false;
        FailedPath = string.Empty;
        ErrorMessage = string.Empty;
        IsFinished = false;
        HasSkippedFiles = false;
        HasMergedAliases = false;
        HasExcludedByRule = false;
        Groups.Clear();
        FolderPairs.Clear();
        HasFolderPairs = false;
        SummaryCollapsed = false;
        RebuildRows();
        PhaseLabel = "준비 중…";
        StageTitle = "준비 중";
        StageLine = "스캔을 준비하고 있습니다.";
        ProgressFraction = 0;
        CurrentFile = string.Empty;
        ProgressValue = 0;
        IsIndeterminate = true;
        SelectedFile = null;
        PreviewBitmap = null;
        HasSelectedFile = false;

        _cts = new CancellationTokenSource();
        _ = RunScanAsync(job, _cts.Token);
    }

    private async Task RunScanAsync(ScanJob job, CancellationToken ct)
    {
        var progress = new Progress<ScanProgress>(OnProgress);
        await _scanJobService.RunJobAsync(job, progress, ct);

        IsScanning = false;
        IsIndeterminate = false;

        if (job.Status == ScanJobStatus.Completed && job.Result is { } result)
            LoadResults(result);
        else if (job.Status == ScanJobStatus.Failed)
        {
            ShowError("스캔 실패", "검색 폴더를 읽는 중 오류가 났습니다. 아래 문구를 복사해 확인하세요.",
                      job.ErrorMessage ?? "알 수 없는 오류");
            IsScanFailed = true;
            FailedPath = job.FailedPath ?? string.Empty;
        }
    }

    private void OnProgress(ScanProgress p)
    {
        PhaseLabel = p.Phase switch
        {
            ScanPhase.Collecting     => "파일 수집 중…",
            ScanPhase.PartialHashing => $"빠른 해시 중… ({p.ProcessedCount}/{p.TotalCount})",
            ScanPhase.FullHashing    => $"전체 해시 중… ({p.ProcessedCount}/{p.TotalCount})",
            ScanPhase.Completed      => "완료",
            _                        => string.Empty
        };

        CurrentFile = p.CurrentFile;

        if (p.TotalCount > 0)
        {
            IsIndeterminate = false;
            ProgressMax = p.TotalCount;
            ProgressValue = p.ProcessedCount;
            ProgressFraction = (double)p.ProcessedCount / p.TotalCount;
        }
        else
        {
            IsIndeterminate = true;
        }

        (StageTitle, StageLine) = p.Phase switch
        {
            ScanPhase.Collecting     => ("파일 모으는 중", "검색 폴더를 훑으며 파일을 모으고 있습니다."),
            ScanPhase.PartialHashing => ("빠르게 비교하는 중", $"크기가 같은 파일 {p.TotalCount:N0}개 중 {p.ProcessedCount:N0}개"),
            ScanPhase.FullHashing    => ("해시 계산 중", $"내용을 비교할 파일 {p.TotalCount:N0}개 중 {p.ProcessedCount:N0}개"),
            ScanPhase.Completed      => ("완료", string.Empty),
            _                        => (StageTitle, StageLine)
        };
    }

    private void LoadResults(ScanResult result)
    {
        TotalGroups  = result.DuplicateGroups.Count; // 아래 RefreshSummary가 처리 상태를 반영해 다시 센다
        TotalFiles   = result.FilesScanned;
        TotalWasted  = FormatBytes(result.TotalWastedBytes);
        ScanDuration = $"{result.ElapsedTime.TotalSeconds:F1}s";

        var skippedPaths = result.SkippedFiles.Select(f => f.FullPath).ToList();
        HasSkippedFiles = skippedPaths.Count > 0;
        SkippedSummary  = $"검사하지 못한 파일 {skippedPaths.Count}개 (읽을 수 없거나 클라우드에만 있음). 중복 여부를 알 수 없습니다. " +
                          "접근 권한이 없는 폴더 안의 파일은 이 목록에도 나오지 않습니다.";
        SkippedPaths    = string.Join(Environment.NewLine, skippedPaths);

        var aliases = result.MergedAliases ?? [];
        HasMergedAliases   = aliases.Count > 0;
        MergedAliasSummary = $"같은 실제 파일을 가리키는 경로 {aliases.Count}개(정션·매핑 드라이브·하드 링크 등)는 한 번만 셌습니다.";

        var byRule = result.ExcludedByRule ?? new Dictionary<string, int>();
        HasExcludedByRule     = byRule.Count > 0;
        ExcludedByRuleSummary = $"그 위치에 있어야 하는 파일이라 검사하지 않은 파일 {byRule.Values.Sum():N0}개: " +
                                string.Join(", ", byRule.OrderByDescending(r => r.Value).Select(r => $"{r.Key} {r.Value:N0}개"));

        _allGroups.Clear();
        Groups.Clear();
        var index = 1;
        foreach (var g in result.DuplicateGroups.OrderByDescending(g => g.WastedBytes))
        {
            var groupVm = new DuplicateGroupViewModel(g, _cleanup, ConfirmPlansAsync, () => Mode)
            {
                GroupNumber = index++,
                RequestAdvice = _advisor is null ? null : RequestAdviceAsync
            };
            groupVm.Processed += () => UpdateSummary(groupVm);
            SyncPathsToGroup(groupVm);
            groupVm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(DuplicateGroupViewModel.IsExpanded))
                    OnGroupExpandedChanged(groupVm);
            };
            _allGroups.Add(groupVm);
        }

        _folderFilter = null;
        HasFolderFilter = false;
        FolderFilterLabel = string.Empty;
        BuildFolderPairs();
        ApplySortFilter();
        HasResults = TotalGroups > 0;
        IsEmpty    = TotalGroups == 0;
        EmptyDetail = $"{(_currentJob?.CreatedAt ?? DateTime.Now):yyyy년 M월 d일 HH:mm}에 파일 {result.FilesScanned:N0}개를 비교했습니다.";
        RefreshSummary();
    }

    private void ShowError(string title, string lead, string message)
    {
        ErrorTitle = title;
        ErrorLead = lead;
        ErrorMessage = message;
        HasScanError = true;
    }

    /// <summary>
    /// 처리 결과로 요약을 다시 센다. 휴지통으로 보낸 파일만 확보한 공간으로 치고,
    /// 이동·격리한 파일은 디스크 공간을 그대로 쓰므로 남은 사본으로 센다.
    /// </summary>
    private void RefreshSummary()
    {
        _contribution.Clear();
        _summary = default;
        foreach (var g in _allGroups)
            UpdateSummary(g);
    }

    private readonly Dictionary<DuplicateGroupViewModel, SummaryPart> _contribution = [];
    private SummaryPart _summary;

    /// <summary>그룹 하나가 바뀌었을 때 그 그룹의 이전 기여분을 빼고 새 기여분을 더한다. 전체 그룹을 다시 세지 않는다.</summary>
    private void UpdateSummary(DuplicateGroupViewModel g)
    {
        var now = new SummaryPart(
            g.RemainingCount > 1 ? 1 : 0,
            g.Group.SizeBytes * Math.Max(0, g.RemainingCount - 1),
            g.Group.SizeBytes * g.DeletedCount,
            g.Group.SizeBytes * g.StagedCount);
        _summary = _summary - _contribution.GetValueOrDefault(g) + now;
        _contribution[g] = now;

        TotalGroups = _summary.Groups;
        TotalWasted = FormatBytes(_summary.Wasted);
        FreedSpace = FormatBytes(_summary.Freed);
        HasFreedSpace = _summary.Freed > 0;
        StagedSpace = FormatBytes(_summary.Staged);
        HasStagedSpace = _summary.Staged > 0;
    }

    private readonly record struct SummaryPart(int Groups, long Wasted, long Freed, long Staged)
    {
        public static SummaryPart operator +(SummaryPart a, SummaryPart b) => new(a.Groups + b.Groups, a.Wasted + b.Wasted, a.Freed + b.Freed, a.Staged + b.Staged);
        public static SummaryPart operator -(SummaryPart a, SummaryPart b) => new(a.Groups - b.Groups, a.Wasted - b.Wasted, a.Freed - b.Freed, a.Staged - b.Staged);
    }

    private CleanupMode Mode => UseRecycleBin ? CleanupMode.RecycleBin : CleanupMode.Staging;

    private async Task<bool> ConfirmPlansAsync(IReadOnlyList<GroupPlan> plans)
    {
        if (ConfirmPlanAsync is null)
            return false;
        _pendingPlans = plans;
        try
        {
            var summary = PlanSummary.From(plans, Mode);
            if (summary.Files > MaxActionsPerRun)
            {
                var runs = SplitIntoChunks(plans, MaxActionsPerRun).Count;
                summary = summary with
                {
                    Warnings = [$"{summary.Files:N0}개를 {MaxActionsPerRun:N0}개씩 {runs:N0}번에 나눠 이어서 처리합니다. " +
                                "동의는 이번 한 번이고, 처리 중단을 누르거나 한 묶음에서 처리된 파일이 없으면 거기서 멈춥니다.",
                                .. summary.Warnings]
                };
            }
            return await ConfirmPlanAsync(summary);
        }
        finally
        {
            _pendingPlans = [];
        }
    }

    private void SyncPathsToGroup(DuplicateGroupViewModel group)
    {
        foreach (var f in group.Files)
        {
            f.QuarantinePath = QuarantinePath;
            f.MoveToPath     = MoveToPath;
        }
    }

    partial void OnQuarantinePathChanged(string value)
    {
        OnPropertyChanged(nameof(QuarantineFolderName));
        foreach (var g in Groups)
            foreach (var f in g.Files)
                f.QuarantinePath = value;
    }

    partial void OnMoveToPathChanged(string value)
    {
        OnPropertyChanged(nameof(MoveToFolderName));
        foreach (var g in Groups)
            foreach (var f in g.Files)
                f.MoveToPath = value;
    }

    partial void OnSelectedSortModeChanged(string value)  => ApplySortFilter();
    partial void OnFilterExtensionChanged(string value)   => ApplySortFilter();
    partial void OnFilterMinSizeMbChanged(double value)   => ApplySortFilter();

    private void ApplySortFilter()
    {
        var filtered = _allGroups.AsEnumerable();

        if (_folderFilter is { } pair)
            filtered = filtered.Where(g => pair.Covers(g.Group));

        if (!string.IsNullOrWhiteSpace(FilterExtension))
        {
            var ext = FilterExtension.Trim().TrimStart('.');
            filtered = filtered.Where(g => g.Group.Files.Any(f =>
                Path.GetExtension(f.FileName).TrimStart('.')
                    .Equals(ext, StringComparison.OrdinalIgnoreCase)));
        }

        if (FilterMinSizeMb > 0)
        {
            var minBytes = (long)(FilterMinSizeMb * 1_048_576);
            filtered = filtered.Where(g => g.Group.WastedBytes >= minBytes);
        }

        var sorted = SelectedSortMode switch
        {
            "파일 수"  => filtered.OrderByDescending(g => g.Group.Files.Count),
            "파일명"   => filtered.OrderBy(g => g.Group.Files.FirstOrDefault()?.FileName ?? string.Empty),
            "파일 크기" => filtered.OrderByDescending(g => g.Group.SizeBytes),
            _          => filtered.OrderByDescending(g => g.Group.WastedBytes)
        };

        Groups.Clear();
        foreach (var g in sorted)
            Groups.Add(g);
        VisibleGroupsLabel = $"그룹 {_allGroups.Count:N0}개 중 {Groups.Count:N0}개 표시";
        RebuildRows();
    }

    // ── Preview ───────────────────────────────────────────────────────────
    [RelayCommand]
    private async Task SelectFile(FileEntryViewModel file)
    {
        SelectedFile = file;
        HasSelectedFile = true;
        PreviewBitmap = null;
        IsImagePreview = false;

        if (FileEntryViewModel.IsImageFile(file.FullPath) && File.Exists(file.FullPath))
        {
            IsImagePreview = true;
            try
            {
                PreviewBitmap = await Task.Run(() =>
                {
                    using var stream = File.OpenRead(file.FullPath);
                    return new Bitmap(stream);
                });
            }
            catch
            {
                IsImagePreview = false;
            }
        }
    }

    // ── Commands ──────────────────────────────────────────────────────────
    [RelayCommand]
    private void CancelScan() => _cts?.Cancel();

    /// <summary>모든 파일의 체크박스를 선택합니다.</summary>
    [RelayCommand]
    private void CheckAll()
    {
        if (IsApplying) return;
        var files = 0;
        foreach (var g in Groups)
        {
            g.IsGroupChecked = true;
            files += g.Files.Count(f => f.IsChecked && !f.IsDone);
        }
        BulkNotice = files == 0
            ? "체크할 파일이 없습니다."
            : $"그룹 {Groups.Count:N0}개의 파일 {files:N0}개를 모두 체크했습니다. [삭제]·[격리]·[이동]을 누르면 그룹마다 남길 파일 1개만 빼고 바뀝니다.";
    }

    /// <summary>각 그룹에서 추천 파일만 남기고 나머지를 지우는 계획을 만들어, 확인을 받은 뒤 실행합니다.</summary>
    [RelayCommand]
    private Task DeleteDuplicatesAsync() =>
        ConfirmAndRunAsync(g => g.PlanDuplicates(QuarantinePath, MoveToPath), showPlan: true);

    /// <summary>체크된 파일(Keep 제외)을 삭제로 설정합니다.</summary>
    [RelayCommand]
    private void SetAllDelete() => SetAll(FileAction.Delete, "삭제");

    /// <summary>체크된 파일(Keep 제외)을 격리로 설정합니다.</summary>
    [RelayCommand]
    private void SetAllQuarantine() => SetAll(FileAction.Quarantine, "격리");

    /// <summary>체크된 파일(Keep 제외)을 이동으로 설정합니다.</summary>
    [RelayCommand]
    private void SetAllMove() => SetAll(FileAction.MoveToFolder, "이동");

    /// <summary>일괄 설정의 결과 한 줄. 바뀐 파일이 없으면 왜 없는지 알린다(2026-12-01: 눌러도 변화가 없다는 문의).</summary>
    [ObservableProperty] private string _bulkNotice = string.Empty;

    /// <summary>
    /// 체크된 파일의 선택값을 바꾼다. "유지"인 파일도 바뀌므로 스캔 직후에도 바로 쓸 수 있다
    /// (전에는 "유지"를 건너뛰어서 [자동 선택]을 먼저 눌러야 했고, 아무것도 바뀌지 않는 것처럼 보였다).
    /// 그룹마다 남길 파일 1개는 유지로 둔다. 기준 폴더·프로그램 파일은 바꾸지 않는다.
    /// </summary>
    private void SetAll(FileAction action, string label)
    {
        if (IsApplying) return;
        int changed = 0, already = 0, program = 0, groupsChanged = 0, spared = 0;
        foreach (var g in Groups)
        {
            var r = g.SetChecked(action);
            changed += r.Changed;
            already += r.Already;
            program += r.Program;
            spared += r.Spared;
            if (r.Changed > 0) groupsChanged++;
        }

        var parts = new List<string>();
        if (changed > 0) parts.Add($"그룹 {groupsChanged:N0}개에서 파일 {changed:N0}개를 {label}로 바꿈");
        if (already > 0) parts.Add($"이미 {label}인 파일 {already:N0}개");
        if (spared > 0) parts.Add($"그룹 {spared:N0}개는 체크한 파일이 전부라 추천 파일 1개를 유지로 둠");
        if (program > 0) parts.Add($"프로그램 파일 {program:N0}개는 건너뜀");
        BulkNotice = changed == 0 && already == 0
            ? program > 0
                ? $"바뀐 파일이 없습니다. 체크한 파일이 모두 프로그램 파일({program:N0}개)이라 건너뛰었습니다. 처리하려면 줄마다 직접 고르세요."
                : spared > 0
                    ? "바뀐 파일이 없습니다. 그룹마다 남길 파일이 하나는 있어야 해서, 체크한 파일이 그룹의 전부이면 하나를 유지로 둡니다."
                    : "바뀐 파일이 없습니다. 체크한 파일이 없습니다."
            : string.Join(", ", parts) + ". 바로 처리하지 않습니다. [전체 적용]을 눌러야 처리합니다.";
    }

    [RelayCommand]
    private Task ApplyAllAsync() =>
        ConfirmAndRunAsync(g => g.PlanChecked(QuarantinePath, MoveToPath), showPlan: false);

    /// <summary>진행 중인 일괄 처리를 멈춘다. 이미 끝난 파일은 그대로이고, 남은 파일은 "취소됨"이 된다.</summary>
    [RelayCommand]
    private void CancelApply() => _applyCts?.Cancel();

    /// <summary>
    /// 동의하기 전에 그룹마다 실행 계획을 확정하고, 동의한 뒤에는 그 계획만 실행합니다.
    /// 확인 창이 떠 있는 동안 선택값이나 파일이 바뀌어도 실행 대상은 바뀌지 않습니다.
    /// </summary>
    private async Task ConfirmAndRunAsync(Func<DuplicateGroupViewModel, GroupPlan?> planFor, bool showPlan)
    {
        if (IsApplying) return;
        IsApplying = true;
        try
        {
            // 계획을 만들 때도 파일이 있는지 확인하므로, 그룹이 많으면 나눠서 만들어 창이 멈추지 않게 한다.
            var planned = new List<(DuplicateGroupViewModel Group, GroupPlan Plan)>();
            foreach (var g in Groups.ToList())
            {
                if (planFor(g) is { } plan)
                    planned.Add((g, plan));
                if (planned.Count > 0 && planned.Count % 200 == 0)
                    await Task.Yield();
            }

            if (planned.Count == 0)
                return;
            var actionCount = planned.Sum(x => x.Plan.Actions.Count);
            var withMode = planned.Select(x => x.Plan with { Mode = Mode }).ToList();
            // 한 번에 실행하는 양(MaxActionsPerRun)을 넘는 계획은 그 크기의 묶음으로 나눠 이어서 실행한다.
            // 나눠도 동의는 계획 전체에 대해 한 번(파일 수 입력)이다. 묶음마다 계획을 저장하고 실행한다.
            var chunked = actionCount > MaxActionsPerRun;
            if ((chunked || withMode.Any(p => p.Actions.Any(a => a.Action == FileAction.Delete))) && !await ConfirmPlansAsync(withMode))
                return;
            var chunks = SplitIntoChunks(withMode, MaxActionsPerRun);

            using var cts = new CancellationTokenSource();
            _applyCts = cts;
            BeginProgress(withMode);
            IsExecuting = true;
            // 파일 분류·폴더 감시가 돌고 있으면 끝날 때까지 기다린다. 그동안 감시는 대기열처럼 기다린다.
            using var turn = await _cleanup.Gate.EnterAsync();

            var ran = new List<(DuplicateGroupViewModel Group, GroupPlan Plan)>();
            var next = 0; // planned에서 아직 시작하지 않은 첫 그룹의 위치
            string? stopReason = null;
            for (var c = 0; c < chunks.Count; c++)
            {
                // 동의한 계획을 실행 전에 저장한다. 저장하지 못하면 이 묶음부터 실행하지 않는다.
                IReadOnlyList<GroupPlan> stamped;
                try
                {
                    stamped = _cleanup.BeginBatch(chunks[c]);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    stopReason = $"작업 계획을 저장하지 못해 멈췄습니다: {ex.Message}";
                    break;
                }
                var plans = chunks[c].Select((_, i) => (planned[next + i].Group, Plan: stamped[i])).ToList();
                next += chunks[c].Count;

                // 화면 갱신은 화면 스레드에서 조금씩 나눠 한다. 한 번에 수천 그룹을 바꾸면 창이 멈춘다.
                var sinceYield = 0;
                foreach (var (group, plan) in plans)
                {
                    if (showPlan)
                        group.ShowPlan(plan);
                    group.MarkProcessing(plan);
                    if (++sinceYield % 200 == 0)
                        await Task.Yield();
                }

                _chunkNote = chunks.Count > 1 ? $"묶음 {c + 1}/{chunks.Count} · " : string.Empty;
                var succeededBefore = _stagedN + _recycledN + _movedN + _quarantinedN;
                await RunInBackgroundAsync(plans, cts.Token);
                ran.AddRange(plans);

                if (cts.IsCancellationRequested)
                    break;
                // 한 묶음에서 하나도 처리하지 못했으면(잠금·권한·보관함 문제 등) 같은 문제가 이어질 수 있어 멈춘다.
                if (c < chunks.Count - 1 && _stagedN + _recycledN + _movedN + _quarantinedN == succeededBefore)
                {
                    stopReason = $"묶음 {c + 1}에서 처리된 파일이 없어 멈췄습니다. 파일 줄의 문구를 확인하세요.";
                    break;
                }
            }

            if (ran.Count == 0)
            {
                IsExecuting = false;
                ShowError("처리하지 않았습니다", string.Empty, stopReason ?? "처리할 계획이 없습니다.");
                return;
            }

            // 시작하지 못한 묶음의 파일은 그대로 두고, 완료 화면에 "처리하지 않음"으로 알린다.
            _cancelledN += planned.Skip(next).Sum(x => x.Plan.Actions.Count(a => a.Action != FileAction.Keep));
            _chunkNote = string.Empty;
            Finish(ran, cts.IsCancellationRequested, stopReason);
        }
        finally
        {
            _applyCts = null;
            IsExecuting = false;
            IsApplying = false;
        }
    }

    /// <summary>
    /// 계획을 한 묶음에 작업 <paramref name="max"/>개 이하가 되게 그룹 단위로 나눈다. 그룹은 쪼개지 않는다
    /// (남길 사본이 있는지는 그룹 안에서 확인하기 때문). 한 그룹이 혼자 max를 넘으면 그 그룹이 한 묶음이다.
    /// </summary>
    internal static List<List<GroupPlan>> SplitIntoChunks(IReadOnlyList<GroupPlan> plans, int max)
    {
        var chunks = new List<List<GroupPlan>>();
        var current = new List<GroupPlan>();
        var size = 0;
        foreach (var p in plans)
        {
            var n = p.Actions.Count;
            if (current.Count > 0 && size + n > max)
            {
                chunks.Add(current);
                current = [];
                size = 0;
            }
            current.Add(p);
            size += n;
        }
        if (current.Count > 0)
            chunks.Add(current);
        return chunks;
    }

    /// <summary>묶음으로 나눠 실행하는 중이면 진행 줄 앞에 붙는 "묶음 2/12 · ".</summary>
    private string _chunkNote = string.Empty;

    /// <summary>
    /// 그룹 실행(파일 열기·내용 확인·옮기기·기록)은 화면 밖 스레드에서 하고, 결과는 0.2초마다 모아 화면에 반영한다.
    /// 2026-11-28 측정: 화면 스레드에서 실행하면 2,000그룹 처리 시간의 93%를 화면 스레드가 묶여 창이 멈췄다.
    /// 서로 다른 그룹은 파일이 겹치지 않으므로 몇 개씩 함께 실행한다(같은 그룹은 그룹 안에서 하나씩).
    /// </summary>
    private async Task RunInBackgroundAsync(List<(DuplicateGroupViewModel Group, GroupPlan Plan)> plans, CancellationToken ct)
    {
        var done = new System.Collections.Concurrent.ConcurrentQueue<(DuplicateGroupViewModel Group, GroupPlan Plan, IReadOnlyList<ActionResult> Results)>();
        var work = Task.Run(() => Parallel.ForEachAsync(plans, new ParallelOptions { MaxDegreeOfParallelism = 4 },
            async (x, _) => done.Enqueue((x.Group, x.Plan, await x.Group.RunPlanAsync(x.Plan, ct)))));

        while (!work.IsCompleted)
        {
            await Task.WhenAny(work, Task.Delay(200));
            await DrainAsync(done);
        }
        try
        {
            await work;
        }
        finally
        {
            await DrainAsync(done);
        }
    }

    private async Task DrainAsync(System.Collections.Concurrent.ConcurrentQueue<(DuplicateGroupViewModel Group, GroupPlan Plan, IReadOnlyList<ActionResult> Results)> done)
    {
        var applied = 0;
        while (done.TryDequeue(out var item))
        {
            item.Group.ApplyResults(item.Plan, item.Results);
            UpdateSummary(item.Group);
            Tally(item.Plan, item.Results);
            if (++applied % 200 == 0)
                await Task.Yield();
        }
    }

    // ── 진행·완료 집계 ────────────────────────────────────────────────────
    private int _stagedN, _recycledN, _movedN, _quarantinedN, _failedN, _skippedN, _cancelledN;
    private long _doneBytes, _stagedBytes;

    private void BeginProgress(IReadOnlyList<GroupPlan> plans)
    {
        IsFinished = false;
        _stagedN = _recycledN = _movedN = _quarantinedN = _failedN = _skippedN = _cancelledN = 0;
        _doneBytes = _stagedBytes = 0;
        ApplyTotal = plans.Sum(p => p.Actions.Count);
        ApplyDone = 0;
        ApplyFraction = 0;
        ApplyCurrentFile = string.Empty;
        var allDelete = plans.All(p => p.Actions.All(a => a.Action == FileAction.Delete));
        ApplyTitle = !allDelete ? "파일을 처리하는 중"
                   : Mode == CleanupMode.Staging ? "보관함으로 옮기는 중" : "휴지통으로 보내는 중";
        ApplyLine = $"{ApplyTotal:N0}개 중 0개 처리";
    }

    private void Tally(GroupPlan plan, IReadOnlyList<ActionResult> results)
    {
        foreach (var r in results)
        {
            var action = plan.Actions.FirstOrDefault(a => a.File == r.File)?.Action;
            switch (r.Outcome)
            {
                case ActionOutcome.Succeeded:
                    _doneBytes += r.File.SizeBytes;
                    if (action == FileAction.Delete && plan.Mode == CleanupMode.Staging) { _stagedN++; _stagedBytes += r.File.SizeBytes; }
                    else if (action == FileAction.Delete) _recycledN++;
                    else if (action == FileAction.Quarantine) _quarantinedN++;
                    else _movedN++;
                    break;
                case ActionOutcome.Failed:    _failedN++; break;
                case ActionOutcome.Cancelled: _cancelledN++; break;
                default:                      _skippedN++; break;
            }
        }
        ApplyDone += results.Count;
        ApplyFraction = ApplyTotal > 0 ? (double)ApplyDone / ApplyTotal : 0;
        ApplyLine = $"{_chunkNote}{ApplyTotal:N0}개 중 {ApplyDone:N0}개 처리";
        if (results.Count > 0)
            ApplyCurrentFile = results[^1].File.FullPath;
    }

    private void Finish(List<(DuplicateGroupViewModel Group, GroupPlan Plan)> plans, bool cancelled, string? stopReason = null)
    {
        var succeeded = _stagedN + _recycledN + _movedN + _quarantinedN;
        FinishedComplete = !cancelled && succeeded > 0 && _failedN == 0 && _skippedN == 0;
        FinishTitle = cancelled ? "처리를 멈췄습니다"
                    : succeeded == 0 ? "처리하지 못했습니다"
                    : "정리를 마쳤습니다";

        if (succeeded == 0)
            FinishLine = "옮기거나 지운 파일이 없습니다.";
        else if (succeeded == _stagedN)
            FinishLine = $"파일 {_stagedN:N0}개, {FormatBytes(_stagedBytes)}를 보관함으로 옮겼습니다.";
        else
        {
            var parts = new List<string>();
            if (_stagedN > 0)      parts.Add($"보관함 {_stagedN:N0}개");
            if (_recycledN > 0)    parts.Add($"휴지통 {_recycledN:N0}개");
            if (_quarantinedN > 0) parts.Add($"격리 {_quarantinedN:N0}개");
            if (_movedN > 0)       parts.Add($"이동 {_movedN:N0}개");
            FinishLine = $"파일 {succeeded:N0}개, {FormatBytes(_doneBytes)}를 처리했습니다 ({string.Join(" · ", parts)}).";
        }

        var hints = new List<string>();
        if (_stagedN > 0)    hints.Add("보관함에서 되돌리거나 직접 비울 수 있습니다.");
        if (_failedN > 0)    hints.Add($"{_failedN:N0}개는 처리하지 못했습니다. 파일 줄의 문구를 확인하세요.");
        if (_skippedN > 0)   hints.Add($"{_skippedN:N0}개는 건너뛰었습니다.");
        if (_cancelledN > 0) hints.Add($"남은 {_cancelledN:N0}개는 처리하지 않았습니다.");
        if (stopReason is not null) hints.Add(stopReason);
        FinishHint = string.Join(" ", hints);

        _finishedBatches = plans.Select(p => p.Plan.BatchId).Where(id => id != Guid.Empty).Distinct().ToList();
        _finishedGroups = plans.Select(p => p.Group).Distinct().ToList();
        FinishHasStaged = _stagedN > 0;
        CanUndoAll = _stagedN > 0 && _staging is not null && _finishedBatches.Count > 0;
        IsFinished = true;
    }

    /// <summary>처리 완료 화면의 "보관함 보기".</summary>
    [RelayCommand]
    private void OpenStaging() => OpenStagingRequested?.Invoke();

    [RelayCommand]
    private void DismissFinished() => IsFinished = false;

    /// <summary>
    /// 처리 완료 화면의 "모두 되돌리기". 보관함의 작업 단위 되돌리기를 이 배치에 그대로 부른다.
    /// 원래 위치에 다른 파일이 생긴 것은 보관함에 그대로 둔다(보관함 화면과 같다).
    /// </summary>
    [RelayCommand]
    private async Task UndoAllAsync()
    {
        if (IsApplying || !CanUndoAll || _staging is null)
            return;
        IsApplying = true;
        try
        {
            using var turn = await _cleanup.Gate.EnterAsync();
            int restored = 0, skipped = 0;
            foreach (var batch in _finishedBatches)
            {
                var (r, s) = await _staging.RestoreBatchAsync(batch);
                restored += r;
                skipped += s;
            }
            foreach (var group in _finishedGroups)
            {
                foreach (var f in group.Files.Where(f => f.IsStaged && File.Exists(f.Entry.FullPath) && !File.Exists(f.CurrentPath)))
                    f.ShowRestored(new ActionResult(f.Entry, ActionOutcome.Succeeded, "보관함에서 되돌림"));
                UpdateSummary(group);
            }
            FinishedComplete = false;
            FinishTitle = "되돌렸습니다";
            FinishLine = skipped == 0
                ? $"{restored:N0}개를 원래 위치로 되돌렸습니다."
                : $"{restored:N0}개를 되돌렸습니다. {skipped:N0}개는 원래 위치에 다른 파일이 있어 보관함에 그대로 두었습니다.";
            FinishHint = string.Empty;
            CanUndoAll = false;
            FinishHasStaged = skipped > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FinishHint = $"되돌리기 실패: {ex.Message}";
        }
        finally
        {
            IsApplying = false;
        }
    }

    // ── 스캔 실패 화면 ────────────────────────────────────────────────────
    /// <summary>같은 설정으로 바로 다시 스캔한다.</summary>
    [RelayCommand]
    private void RescanSame()
    {
        if (_currentJob is null || IsScanning)
            return;
        StartScan(_scanJobService.CreateJob($"스캔 {DateTime.Now:yyyy-MM-dd HH:mm}", _currentJob.Filter));
    }

    /// <summary>실패한 경로를 제외 폴더에 넣고 새 스캔 화면을 연다. 시작은 사용자가 누른다.</summary>
    [RelayCommand]
    private void ExcludeAndRescan()
    {
        if (_currentJob is null || !HasFailedPath)
            return;
        ExcludeAndRescanRequested?.Invoke(_currentJob.Filter, FailedPath);
    }

    public void LoadJob(ScanJob job)
    {
        _currentJob = job;
        ScanName = job.Name;
        IsScanning = false;
        HasScanError = false;
        IsScanFailed = false;
        FailedPath = string.Empty;
        IsFinished = false;
        ErrorMessage = string.Empty;
        HasSkippedFiles = false;
        HasMergedAliases = false;
        HasExcludedByRule = false;
        Groups.Clear();
        RebuildRows();
        SelectedFile = null;
        PreviewBitmap = null;
        HasSelectedFile = false;

        if (job.Result is { } result)
            LoadResults(result);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)     return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)         return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }

    private static string FolderDisplayName(string path)
    {
        if (string.IsNullOrEmpty(path)) return "미설정";
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }
}
