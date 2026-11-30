using Avalonia.Controls;
using DupeFinderPro.Controls;

namespace DupeFinderPro.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // Windows "애니메이션 효과"가 꺼져 있으면 버튼이 뜨고 내려가지 않는다.
        Classes.Set("reduce-motion", MotionSettings.ReduceMotion);
    }
}
