namespace DupeFinderPro.Domain.Models;

/// <summary>경로 규칙(<c>PathPolicy</c>)이 매긴 파일의 분류.</summary>
public enum PathClass
{
    /// <summary>수집하지 않는다. 그 위치에 있어야 하는 파일이라 사본이 있어도 지우면 안 된다.</summary>
    Excluded,
    Normal
}

/// <param name="Reason">Excluded일 때 화면에 보일 이유("Git 저장소", "빌드 출력 폴더" 등). Normal이면 null.</param>
public readonly record struct PathVerdict(PathClass Class, string? Reason)
{
    public static readonly PathVerdict Normal = new(PathClass.Normal, null);
    public static PathVerdict Excluded(string reason) => new(PathClass.Excluded, reason);
}
