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
    private OrganizePlan? _plan;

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

    partial void OnSelectedScenarioChanged(ScenarioItemViewModel? value) => InvalidatePreview();

    partial void OnOverrideSourceFolderChanged(string value)
    {
        OnPropertyChanged(nameof(HasOverrideFolder));
        InvalidatePreview();
    }

    private void InvalidatePreview()
    {
        if (IsBusy) _cts?.Cancel();
        if (_plan is not null) StatusText = "설정이 바뀌었습니다. 다시 미리보기를 실행하세요.";
        _plan = null;
        HasPreview = false;
        PreviewItems.Clear();
    }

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
        if (IsBusy) return;
        InvalidatePreview();
        if (SelectedScenario is null || _repo.GetById(SelectedScenario.Id) is not { IsActive: true } scenario)
        {
            StatusText = "활성화된 시나리오를 선택하세요.";
            return;
        }

        IsBusy = true;
        StatusText = "미리보기 생성 중…";
        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        try
        {
            var plan = await _orchestrator.PreviewAsync(scenario, OverrideSourceFolder, _cts.Token);
            _cts.Token.ThrowIfCancellationRequested();
            _plan = plan;
            foreach (var r in plan.Results)
                PreviewItems.Add(new ClassifyResultItemViewModel(r));

            var refused = plan.Results.Count(r => r.Problem is not null);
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
        if (IsBusy || !HasPreview || _plan is not { } plan) return;
        _plan = null;
        HasPreview = false;

        IsBusy = true;
        Progress = 0;
        StatusText = "파일 정리 중…";
        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        try
        {
            var total          = Math.Max(1, plan.Results.Count(r => r.Problem is null));
            var token = _cts.Token;
            var progressReport = new Progress<int>(p =>
            {
                if (!IsBusy || token != _cts.Token) return;
                Progress   = (int)((double)p / total * 100);
                StatusText = $"파일 정리 중… {p}/{total}";
            });

            var run = await _orchestrator.ExecuteAsync(plan, progressReport, token);
            if (run is null)
            {
                StatusText = "저장된 시나리오가 바뀌었습니다. 다시 미리보기를 실행하세요.";
                return;
            }
            StatusText = run.Failures.Count == 0
                ? $"완료: {run.Moved}개 파일이 정리되었습니다."
                : $"{run.Moved}개 정리, 문제 {run.Failures.Count}건 — " +
                  string.Join(" / ", run.Failures.OrderByDescending(f => f.Path.Length == 0).Take(3).Select(f =>
                      f.Path.Length == 0 ? f.Reason : $"{Path.GetFileName(f.Path)} · {f.Reason}")) +
                  (run.Failures.Count > 3 ? " …" : "");
        }
        catch (OrganizeCanceledException ex)
        {
            StatusText = $"정리 취소. {ex.Moved}개 이동, {ex.Pending}개 미처리. " +
                (ex.HistorySaved ? "정리 기록을 확인하세요." : "이동 기록 저장에 실패했습니다. 대상 폴더를 확인하세요.");
        }
        catch (OperationCanceledException) { StatusText = "정리가 취소되었습니다."; }
        catch { StatusText = "정리 중 오류가 발생했습니다."; }
        finally { IsBusy = false; Progress = 0; PreviewItems.Clear(); }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    // ── Helpers ──────────────────────────────────────────────────────────
    private void LoadScenarios()
    {
        InvalidatePreview();
        SelectedScenario = null;
        Scenarios.Clear();
        foreach (var s in _repo.GetAll().Where(s => s.IsActive))
            Scenarios.Add(new ScenarioItemViewModel(s));
    }
}
