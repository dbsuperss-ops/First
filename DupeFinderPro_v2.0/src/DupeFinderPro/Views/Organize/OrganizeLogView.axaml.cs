using Avalonia.Controls;
using DupeFinderPro.ViewModels.Organize;

namespace DupeFinderPro.Views.Organize;

public partial class OrganizeLogView : UserControl
{
    public OrganizeLogView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is OrganizeLogViewModel vm)
                vm.ConfirmClearAsync = () => DialogChrome.ConfirmAsync(this, "정리 기록 삭제 확인",
                    "정리 기록을 모두 지웁니다. 지운 뒤에는 “마지막 작업 되돌리기”로 되돌릴 수 없습니다. 옮긴 파일은 그대로 있습니다.",
                    "기록 삭제");
        };
    }
}
