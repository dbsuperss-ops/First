using DupeFinderPro.Application;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;
using DupeFinderPro.ViewModels;

namespace DupeFinderPro.ViewModels.Organize;

public sealed partial class ScenarioListViewModel : ViewModelBase
{
    private readonly IScenarioRepository _repo;
    private readonly IWatcherService     _watcher;
    private readonly ISchedulerService   _scheduler;

    // ── Navigation events wired by MainWindowViewModel ───────────────────
    public event Action<Scenario>? NavigateToEdit;
    public event Action?           NavigateToCreate;
    public event Action?           NavigateToOrganize;

    [ObservableProperty] private string _problem = string.Empty;
    public bool HasProblem => !string.IsNullOrWhiteSpace(Problem);
    partial void OnProblemChanged(string value) => OnPropertyChanged(nameof(HasProblem));

    public ObservableCollection<ScenarioItemViewModel> Scenarios { get; } = [];

    public ScenarioListViewModel(
        IScenarioRepository repo,
        IWatcherService     watcher,
        ISchedulerService   scheduler)
    {
        _repo      = repo;
        _watcher   = watcher;
        _scheduler = scheduler;
        LoadScenarios();
    }

    public void Refresh()
    {
        Problem = string.Empty;
        LoadScenarios();
    }

    [RelayCommand]
    private void NewScenario() => NavigateToCreate?.Invoke();

    [RelayCommand]
    private void EditScenario(ScenarioItemViewModel item)
    {
        var scenario = _repo.GetById(item.Id);
        if (scenario is not null) NavigateToEdit?.Invoke(scenario);
    }

    [RelayCommand]
    private void RunOrganize() => NavigateToOrganize?.Invoke();

    /// <summary>View가 설정한다. 지우기 전에 동의를 묻는다. 없으면 지우지 않는다.</summary>
    public Func<ScenarioItemViewModel, Task<bool>>? ConfirmDeleteAsync { get; set; }

    [RelayCommand]
    private async Task DeleteScenarioAsync(ScenarioItemViewModel item)
    {
        if (ConfirmDeleteAsync is null || !await ConfirmDeleteAsync(item))
            return;
        using var edit = _repo.TryBeginEdit(item.Id);
        if (edit is null || !_repo.TryChange(item.Settings, null))
        {
            Problem = "삭제하지 못했습니다. 기존 감시와 예약 설정이 계속 적용됩니다.";
            return;
        }
        Problem = string.Empty;
        _watcher.Stop(item.Id);
        _scheduler.DeleteTask(item.ScenarioName, item.Id);
        LoadScenarios();
    }

    [RelayCommand]
    private void ToggleWatch(ScenarioItemViewModel item)
    {
        var scenario = _repo.GetById(item.Id);
        if (scenario is null) return;

        if (_watcher.IsWatching(item.Id))
            _watcher.Stop(item.Id);
        else
            _watcher.Start(scenario);

        LoadScenarios();
    }

    [RelayCommand]
    private void ToggleSchedule(ScenarioItemViewModel item)
    {
        var scenario = _repo.GetById(item.Id);
        if (scenario is null) return;

        var updated = scenario with { IsScheduled = !scenario.IsScheduled };
        var result = ScenarioChanges.Save(item.Settings, updated, _repo, _watcher, _scheduler);
        Problem = result.Problem ?? string.Empty;
        LoadScenarios();
    }

    private void LoadScenarios()
    {
        Scenarios.Clear();
        foreach (var s in _repo.GetAll())
            Scenarios.Add(new ScenarioItemViewModel(s, _watcher.IsWatching(s.Id)));
    }
}
