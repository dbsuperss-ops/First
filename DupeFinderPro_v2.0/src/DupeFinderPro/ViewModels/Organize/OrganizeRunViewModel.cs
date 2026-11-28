using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;
using DupeFinderPro.ViewModels;

namespace DupeFinderPro.ViewModels.Organize;

public sealed partial class OrganizeRunViewModel : ViewModelBase
{
    private readonly OrganizeOrchestrator _orchestrator;
    private readonly IScenarioRepository  _repo;

    private CancellationTokenSource?         _cts;
    private IReadOnlyList<ClassifyResult>    _previewResults = [];

    public ObservableCollection<ScenarioItemViewModel>      Scenarios    { get; } = [];
    public ObservableCollection<ClassifyResultItemViewModel> PreviewItems { get; } = [];

    [ObservableProperty] private ScenarioItemViewModel? _selectedScenario;
    [ObservableProperty] private bool                   _isBusy;
    [ObservableProperty] private string                 _statusText      = "시나리오를 선택하고 미리보기를 실행하세요.";
    [ObservableProperty] private int                    _progress;
    [ObservableProperty] private bool                   _hasPreview;

    // ── Optional source-folder override (drag-and-drop or browse) ────────
    [ObservableProperty] private string _overrideSourceFolder = string.Empty;

    public bool HasOverrideFolder => !string.IsNullOrWhiteSpace(OverrideSourceFolder);

    partial void OnOverrideSourceFolderChanged(string value) =>
        OnPropertyChanged(nameof(HasOverrideFolder));

    public OrganizeRunViewModel(OrganizeOrchestrator orchestrator, IScenarioRepository repo)
    {
        _orchestrator = orchestrator;
        _repo         = repo;
        LoadScenarios();
    }

    public void Refresh() => LoadScenarios();

    // ── Folder override commands ─────────────────────────────────────────
    [RelayCommand]
    private void SetOverrideFolder(string path) => OverrideSourceFolder = path;

    [RelayCommand]
    private void ClearOverrideFolder() => OverrideSourceFolder = string.Empty;

    // ── Core commands ────────────────────────────────────────────────────
    [RelayCommand]
    private async Task PreviewAsync()
    {
        var scenario = BuildEffectiveScenario();
        if (scenario is null) return;

        IsBusy = true;
        StatusText = "미리보기 생성 중…";
        PreviewItems.Clear();
        HasPreview = false;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        try
        {
            _previewResults = await _orchestrator.PreviewAsync(scenario, _cts.Token);
            foreach (var r in _previewResults)
                PreviewItems.Add(new ClassifyResultItemViewModel(r));

            var refused = _previewResults.Count(r => r.Problem is not null);
            HasPreview = PreviewItems.Count > refused;
            StatusText = PreviewItems.Count > refused
                ? $"{PreviewItems.Count - refused}개 파일이 분류될 예정입니다." + (refused > 0 ? $" {refused}개는 옮기지 않습니다(이유는 목록에 표시)." : "")
                : refused > 0 ? $"옮길 수 있는 파일이 없습니다. {refused}개는 옮기지 않습니다(이유는 목록에 표시)." : "분류할 파일이 없습니다.";
        }
        catch (OperationCanceledException) { StatusText = "미리보기가 취소되었습니다."; }
        catch { StatusText = "미리보기 중 오류가 발생했습니다."; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExecuteAsync()
    {
        var scenario = BuildEffectiveScenario();
        if (scenario is null || _previewResults.Count == 0) return;

        IsBusy = true;
        Progress = 0;
        StatusText = "파일 정리 중…";
        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        try
        {
            var total          = Math.Max(1, _previewResults.Count(r => r.Problem is null));
            var progressReport = new Progress<int>(p =>
            {
                Progress   = (int)((double)p / total * 100);
                StatusText = $"파일 정리 중… {p}/{total}";
            });

            var run    = await _orchestrator.ExecuteAsync(_previewResults, scenario, progressReport, _cts.Token);
            StatusText = run.Failures.Count == 0
                ? $"완료: {run.Moved}개 파일이 정리되었습니다."
                : $"완료: {run.Moved}개 정리, {run.Failures.Count}개는 옮기지 않음 — " +
                  string.Join(" / ", run.Failures.Take(3).Select(f => $"{Path.GetFileName(f.Path)}: {f.Reason}")) +
                  (run.Failures.Count > 3 ? " …" : "");
            HasPreview = false;
            PreviewItems.Clear();
            _previewResults = [];
        }
        catch (OperationCanceledException) { StatusText = "정리가 취소되었습니다."; }
        catch { StatusText = "정리 중 오류가 발생했습니다."; }
        finally { IsBusy = false; Progress = 0; }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    // ── Helpers ──────────────────────────────────────────────────────────
    private Scenario? BuildEffectiveScenario()
    {
        if (SelectedScenario is null)
        {
            StatusText = "시나리오를 먼저 선택해주세요.";
            return null;
        }

        var base_ = _repo.GetById(SelectedScenario.Id);
        if (base_ is null)
        {
            StatusText = "선택한 시나리오를 찾을 수 없습니다.";
            return null;
        }

        // Apply folder override if set
        return HasOverrideFolder
            ? base_ with { SourceFolder = OverrideSourceFolder.Trim() }
            : base_;
    }

    private void LoadScenarios()
    {
        Scenarios.Clear();
        foreach (var s in _repo.GetAll().Where(s => s.IsActive))
            Scenarios.Add(new ScenarioItemViewModel(s));
    }
}
