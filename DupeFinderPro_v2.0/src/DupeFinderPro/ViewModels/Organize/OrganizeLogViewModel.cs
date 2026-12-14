using DupeFinderPro.Application;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;
using DupeFinderPro.ViewModels;

namespace DupeFinderPro.ViewModels.Organize;

public sealed partial class OrganizeLogViewModel : ViewModelBase
{
    private readonly IOrganizeLogRepository _repo;
    private IReadOnlyList<OrganizeLogEntry> _displayed = [];

    public ObservableCollection<OrganizeLogEntryViewModel> Entries { get; } = [];

    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private bool _hasEntries;

    private readonly OperationGate _gate;
    public OrganizeLogViewModel(IOrganizeLogRepository repo, OperationGate gate)
    {
        _gate = gate;
        _repo = repo;
        LoadEntries();
    }

    public void Refresh() => LoadEntries();

    /// <summary>빈 상태의 [파일 정리 실행]. MainWindowViewModel이 받는다.</summary>
    public event Action? NavigateToOrganize;

    [RelayCommand]
    private void GoToOrganize() => NavigateToOrganize?.Invoke();

    [RelayCommand]
    private async Task UndoLastAsync()
    {
        // 대기 중 새 작업이 기록되더라도 화면에 없던 작업을 대신 되돌리지 않는다.
        var batchId = Entries.FirstOrDefault(e => e.Action == "이동" && e.BatchId != Guid.Empty)?.BatchId ?? Guid.Empty;
        if (batchId == Guid.Empty)
        {
            StatusText = "되돌릴 작업이 없습니다.";
            return;
        }
        try
        {
            using var turn = await _gate.EnterAsync();
            if (_repo.GetLastBatchId() != batchId)
            {
                StatusText = "최근 작업이 바뀌었습니다. 기록을 다시 확인하세요.";
                return;
            }
            StatusText = "파일을 확인하고 되돌리는 중입니다.";
            var (success, fail) = await Task.Run(() => _repo.UndoBatch(batchId));
            StatusText = fail == 0 ? $"{success}개를 되돌렸습니다."
                : $"{success}개 복원, {fail}개 보류. 변경·잠금·이전 버전의 확인 정보 누락 여부를 확인하세요. 보류한 기록은 남겨 두었습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            StatusText = $"기록 처리 실패. 실제 파일 위치를 확인하세요. {ex.Message}";
        }
        finally { LoadEntries(); }
    }

    /// <summary>View가 설정한다. 기록을 지우기 전에 동의를 묻는다. 없으면 지우지 않는다.</summary>
    public Func<Task<bool>>? ConfirmClearAsync { get; set; }

    [RelayCommand]
    private async Task ClearLogAsync()
    {
        var confirmed = _displayed;
        if (confirmed.Count == 0 || ConfirmClearAsync is null || !await ConfirmClearAsync()) return;
        try
        {
            using var turn = await _gate.EnterAsync();
            StatusText = _repo.ClearIfUnchanged(confirmed)
                ? "로그가 삭제되었습니다."
                : "기록이 변경되어 삭제하지 않았습니다. 새 목록을 확인하세요.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            StatusText = $"기록을 삭제하지 못했습니다. {ex.Message}";
        }
        finally { LoadEntries(); }
    }

    private void LoadEntries()
    {
        Entries.Clear();
        _displayed = _repo.GetAll().ToArray();
        foreach (var entry in _displayed.OrderByDescending(e => e.Timestamp))
            Entries.Add(new OrganizeLogEntryViewModel(entry));
        HasEntries = Entries.Count > 0;
    }
}
