using CommunityToolkit.Mvvm.Input;
using DupeFinderPro.Application;

namespace DupeFinderPro.ViewModels.Duplicate;

/// <summary>"폴더째 겹치는 곳" 한 줄. 버튼은 결과 화면이 넘긴 동작을 부른다(바로 처리하지 않고 선택값만 바꾼다).</summary>
public sealed partial class FolderPairViewModel(FolderPair pair, Action<FolderPair> showOnly, Action<FolderPair, char> keepSide)
{
    public FolderPair Pair { get; } = pair;
    public string FolderA => Pair.FolderA;
    public string FolderB => Pair.FolderB;
    public string NameA => ShortName(Pair.FolderA);
    public string NameB => ShortName(Pair.FolderB);
    public string Size => FormatBytes(Pair.WastedBytes);
    public string Summary => $"같은 파일 {Pair.Groups:N0}묶음, 한쪽을 비우면 최소 {Size}";

    [RelayCommand] private void ShowOnly() => showOnly(Pair);
    [RelayCommand] private void KeepA() => keepSide(Pair, 'A');
    [RelayCommand] private void KeepB() => keepSide(Pair, 'B');

    /// <summary>폴더 이름이 같으면(D:\사진, E:\사진) 위 폴더까지 붙여 구분한다.</summary>
    private string ShortName(string folder)
    {
        var name = Leaf(folder);
        var other = Leaf(folder == Pair.FolderA ? Pair.FolderB : Pair.FolderA);
        if (!string.Equals(name, other, StringComparison.OrdinalIgnoreCase))
            return name;
        var parent = Path.GetDirectoryName(folder.TrimEnd('\\'));
        return parent is null ? folder : $"{Leaf(parent)}\\{name}";
    }

    private static string Leaf(string folder)
    {
        var t = folder.TrimEnd('\\', '/');
        var n = Path.GetFileName(t);
        return string.IsNullOrEmpty(n) ? folder : n;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1_073_741_824) return $"{bytes / 1_073_741_824.0:F1} GB";
        if (bytes >= 1_048_576)     return $"{bytes / 1_048_576.0:F1} MB";
        if (bytes >= 1_024)         return $"{bytes / 1_024.0:F1} KB";
        return $"{bytes} B";
    }
}
