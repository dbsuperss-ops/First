using Avalonia.Controls;
using DupeFinderPro.ViewModels.Organize;

namespace DupeFinderPro.Views.Organize;

public partial class ScenarioListView : UserControl
{
    public ScenarioListView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ScenarioListViewModel vm)
                vm.ConfirmDeleteAsync = item => DialogChrome.ConfirmAsync(this, "시나리오 삭제 확인",
                    $"“{item.ScenarioName}” 시나리오와 그 분류 규칙을 지웁니다. 폴더 감시와 예약 실행도 함께 멈춥니다. " +
                    "이미 정리한 파일과 정리 기록은 그대로 남습니다.",
                    "시나리오 삭제");
        };
    }
}
