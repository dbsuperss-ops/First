using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models;
using System.Collections.ObjectModel;

namespace DupeFinderPro.ViewModels.Duplicate;

public sealed partial class DuplicateScanViewModel : ViewModelBase
{
    private readonly ScanJobService  _scanJobService;
    private readonly ResultsViewModel _resultsVm;

    public event Action? ScanStarted;

    // ── Paths ────────────────────────────────────────────────────────────
    public ObservableCollection<string> IncludePaths { get; } = [];
    public ObservableCollection<string> ExcludePaths { get; } = [];
    public ObservableCollection<string> ReferencePaths { get; } = [];

    // ── File Types ────────────────────────────────────────────────────────
    public ObservableCollection<FileTypeCategoryViewModel> FileTypeCategories { get; } =
    [
        new(FileTypeCategory.Documents),
        new(FileTypeCategory.Images),
        new(FileTypeCategory.Videos),
        new(FileTypeCategory.Audio),
        new(FileTypeCategory.Archives),
        new(FileTypeCategory.Installers),
        new(FileTypeCategory.Other),
    ];

    // ── Extension overrides ──────────────────────────────────────────────
    [ObservableProperty] private string _includeExtensionsRaw = string.Empty;
    [ObservableProperty] private string _excludeExtensionsRaw = string.Empty;

    // ── Keywords ─────────────────────────────────────────────────────────
    [ObservableProperty] private string _includeKeywordsRaw = string.Empty;
    [ObservableProperty] private string _excludeKeywordsRaw = string.Empty;

    // ── Size filter ───────────────────────────────────────────────────────
    [ObservableProperty] private long  _minSizeKb;
    [ObservableProperty] private long? _maxSizeKb;
    [ObservableProperty] private bool  _hasMaxSize;

    // ── Date filters ──────────────────────────────────────────────────────
    [ObservableProperty] private DateTime? _createdFrom;
    [ObservableProperty] private DateTime? _createdTo;
    [ObservableProperty] private DateTime? _modifiedFrom;
    [ObservableProperty] private DateTime? _modifiedTo;

    // ── Safety ────────────────────────────────────────────────────────────
    [ObservableProperty] private bool _excludeSystemFiles = true;
    [ObservableProperty] private bool _recursive          = true;
    [ObservableProperty] private bool _includeEmptyFiles;
    [ObservableProperty] private bool _includeRiskyFolders;

    // ── Job meta ─────────────────────────────────────────────────────────
    [ObservableProperty] private string _scanName = DefaultScanName();
    // 화면에 미리 넣어 둔 기본 이름. 사용자가 바꾸지 않았으면 스캔을 시작한 시각으로 다시 만든다.
    private string _autoScanName = string.Empty;

    private static string DefaultScanName() => $"스캔 {DateTime.Now:yyyy-MM-dd HH:mm}";

    // ── Validation ────────────────────────────────────────────────────────
    [ObservableProperty] private string _validationError = string.Empty;
    [ObservableProperty] private bool   _hasValidationError;

    public DuplicateScanViewModel(ScanJobService scanJobService, ResultsViewModel resultsVm)
    {
        _scanJobService = scanJobService;
        _resultsVm      = resultsVm;
        _autoScanName   = _scanName;
    }

    // ── Path commands ─────────────────────────────────────────────────────
    [RelayCommand]
    private void AddIncludePath(string path)
    {
        path = path.Trim();
        if (!string.IsNullOrEmpty(path) && !IncludePaths.Contains(path))
            IncludePaths.Add(path);
    }

    [RelayCommand]
    private void RemoveIncludePath(string path) => IncludePaths.Remove(path);

    [RelayCommand]
    private void AddExcludePath(string path)
    {
        path = path.Trim();
        if (!string.IsNullOrEmpty(path) && !ExcludePaths.Contains(path))
            ExcludePaths.Add(path);
    }

    [RelayCommand]
    private void RemoveExcludePath(string path) => ExcludePaths.Remove(path);

    [RelayCommand]
    private void AddReferencePath(string path)
    {
        path = path.Trim();
        if (!string.IsNullOrEmpty(path) && !ReferencePaths.Contains(path))
            ReferencePaths.Add(path);
    }

    [RelayCommand]
    private void RemoveReferencePath(string path) => ReferencePaths.Remove(path);

    // ── File-type commands ────────────────────────────────────────────────
    [RelayCommand]
    private void SelectAllFileTypes()
    {
        foreach (var ft in FileTypeCategories) ft.IsSelected = true;
    }

    [RelayCommand]
    private void ClearAllFileTypes()
    {
        foreach (var ft in FileTypeCategories) ft.IsSelected = false;
    }

    // ── Scan ──────────────────────────────────────────────────────────────
    [RelayCommand]
    private void StartScan()
    {
        if (!Validate()) return;

        var filter = BuildFilter();
        var name   = string.IsNullOrWhiteSpace(ScanName) || ScanName.Trim() == _autoScanName
            ? DefaultScanName()
            : ScanName.Trim();

        var job = _scanJobService.CreateJob(name, filter);
        _resultsVm.StartScan(job);
        ScanStarted?.Invoke();

        ResetForm();
    }

    /// <summary>
    /// 실패한 스캔의 설정을 화면에 다시 채운다. <paramref name="extraExclude"/>가 있으면 제외 폴더에 넣는다.
    /// 시작은 사용자가 화면을 확인하고 누른다.
    /// </summary>
    public void LoadFilter(ScanFilter filter, string? extraExclude)
    {
        ResetForm();
        foreach (var p in filter.IncludePaths) IncludePaths.Add(p);
        foreach (var p in filter.ExcludePaths) ExcludePaths.Add(p);
        foreach (var p in filter.ReferencePaths ?? []) ReferencePaths.Add(p);
        if (!string.IsNullOrWhiteSpace(extraExclude))
            AddExcludePath(extraExclude);
        IncludeExtensionsRaw = string.Join(", ", filter.IncludeExtensions);
        ExcludeExtensionsRaw = string.Join(", ", filter.ExcludeExtensions);
        IncludeKeywordsRaw   = string.Join(", ", filter.IncludeKeywords);
        ExcludeKeywordsRaw   = string.Join(", ", filter.ExcludeKeywords);
        MinSizeKb            = filter.MinSizeBytes / 1024;
        HasMaxSize           = filter.MaxSizeBytes.HasValue;
        MaxSizeKb            = filter.MaxSizeBytes / 1024;
        CreatedFrom          = filter.CreatedFrom;
        CreatedTo            = filter.CreatedTo;
        ModifiedFrom         = filter.ModifiedFrom;
        ModifiedTo           = filter.ModifiedTo;
        ExcludeSystemFiles   = filter.ExcludeSystemFiles;
        Recursive            = filter.Recursive;
        IncludeEmptyFiles    = filter.IncludeEmptyFiles;
        IncludeRiskyFolders  = filter.IncludeRiskyFolders;
        foreach (var ft in FileTypeCategories)
            ft.IsSelected = filter.FileTypes.Contains(ft.Category);
        HasValidationError = false;
        ValidationError    = string.Empty;
    }

    // ── Helpers ───────────────────────────────────────────────────────────
    private bool Validate()
    {
        if (IncludePaths.Count == 0)
        {
            ValidationError    = "검색할 폴더를 최소 하나 이상 추가해야 합니다.";
            HasValidationError = true;
            return false;
        }
        if (PathPolicy.AllInsideReference([.. IncludePaths], [.. ReferencePaths]))
        {
            ValidationError    = ScanOrchestrator.NoSearchFolderMessage;
            HasValidationError = true;
            return false;
        }
        HasValidationError = false;
        ValidationError    = string.Empty;
        return true;
    }

    private ScanFilter BuildFilter()
    {
        var selectedTypes = FileTypeCategories
            .Where(ft => ft.IsSelected)
            .Select(ft => ft.Category)
            .ToHashSet();

        return new ScanFilter(
            IncludePaths:      [.. IncludePaths],
            ExcludePaths:      [.. ExcludePaths],
            FileTypes:         selectedTypes,
            IncludeExtensions: SplitRaw(IncludeExtensionsRaw),
            ExcludeExtensions: SplitRaw(ExcludeExtensionsRaw),
            IncludeKeywords:   SplitRaw(IncludeKeywordsRaw),
            ExcludeKeywords:   SplitRaw(ExcludeKeywordsRaw),
            MinSizeBytes:      MinSizeKb * 1024,
            MaxSizeBytes:      HasMaxSize && MaxSizeKb.HasValue ? MaxSizeKb.Value * 1024 : null,
            CreatedFrom:       CreatedFrom,
            CreatedTo:         CreatedTo,
            ModifiedFrom:      ModifiedFrom,
            ModifiedTo:        ModifiedTo,
            ExcludeSystemFiles: ExcludeSystemFiles,
            Recursive:         Recursive,
            IncludeEmptyFiles: IncludeEmptyFiles,
            IncludeRiskyFolders: IncludeRiskyFolders,
            ReferencePaths:    [.. ReferencePaths]);
    }

    private void ResetForm()
    {
        ScanName = _autoScanName = DefaultScanName();
        IncludePaths.Clear();
        ExcludePaths.Clear();
        ReferencePaths.Clear();
        IncludeExtensionsRaw = string.Empty;
        ExcludeExtensionsRaw = string.Empty;
        IncludeKeywordsRaw   = string.Empty;
        ExcludeKeywordsRaw   = string.Empty;
        MinSizeKb            = 0;
        MaxSizeKb            = null;
        HasMaxSize           = false;
        CreatedFrom          = null;
        CreatedTo            = null;
        ModifiedFrom         = null;
        ModifiedTo           = null;
        ExcludeSystemFiles   = true;
        Recursive            = true;
        IncludeEmptyFiles    = false;
        IncludeRiskyFolders  = false;
        foreach (var ft in FileTypeCategories) ft.IsSelected = false;
    }

    private static IReadOnlyList<string> SplitRaw(string raw) =>
        raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
           .ToList()
           .AsReadOnly();
}
