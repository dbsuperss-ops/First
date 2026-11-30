using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.ViewModels;

namespace DupeFinderPro.ViewModels.Organize;

public sealed partial class OrganizeLogViewModel : ViewModelBase
{
    private readonly IOrganizeLogRepository _repo;

    public ObservableCollection<OrganizeLogEntryViewModel> Entries { get; } = [];

    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private bool _hasEntries;

    public OrganizeLogViewModel(IOrganizeLogRepository repo)
    {
        _repo = repo;
        LoadEntries();
    }

    public void Refresh() => LoadEntries();

    /// <summary>빈 상태의 [파일 정리 실행]. MainWindowViewModel이 받는다.</summary>
    public event Action? NavigateToOrganize;

    [RelayCommand]
    private void GoToOrganize() => NavigateToOrganize?.Invoke();

    [RelayCommand]
    private void UndoLast()
    {
        var batchId = _repo.GetLastBatchId();
        if (batchId == Guid.Empty)
        {
            StatusText = "되돌릴 작업이 없습니다.";
            return;
        }

        var (success, fail) = _repo.UndoBatch(batchId);
        StatusText = $"되돌리기 완료: 성공 {success}개, 실패 {fail}개";
        LoadEntries();
    }

    /// <summary>View가 설정한다. 기록을 지우기 전에 동의를 묻는다. 없으면 지우지 않는다.</summary>
    public Func<Task<bool>>? ConfirmClearAsync { get; set; }

    [RelayCommand]
    private async Task ClearLogAsync()
    {
        if (ConfirmClearAsync is null || !await ConfirmClearAsync())
            return;
        _repo.Clear();
        LoadEntries();
        StatusText = "로그가 삭제되었습니다.";
    }

    private void LoadEntries()
    {
        Entries.Clear();
        foreach (var entry in _repo.GetAll().OrderByDescending(e => e.Timestamp))
            Entries.Add(new OrganizeLogEntryViewModel(entry));
        HasEntries = Entries.Count > 0;
    }
}
