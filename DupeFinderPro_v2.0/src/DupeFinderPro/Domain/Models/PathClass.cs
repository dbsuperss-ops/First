namespace DupeFinderPro.Domain.Models;

/// <summary>경로 규칙(<c>PathPolicy</c>)이 매긴 파일의 분류.</summary>
public enum PathClass
{
    Normal,
    /// <summary>수집하지 않는다. 그 위치에 있어야 하는 파일이라 사본이 있어도 지우면 안 된다.</summary>
    Excluded,
    /// <summary>사용자가 정한 기준 폴더. 비교는 하지만 어떤 경로로도 처리하지 않고, 남는 사본으로만 쓴다.</summary>
    Reference
}

/// <param name="Reason">Excluded·Reference일 때 화면에 보일 이유("Git 저장소", "기준 폴더" 등). Normal이면 null.</param>
public readonly record struct PathVerdict(PathClass Class, string? Reason)
{
    public static readonly PathVerdict Normal = new(PathClass.Normal, null);
    public static PathVerdict Excluded(string reason) => new(PathClass.Excluded, reason);
    public static readonly PathVerdict Reference = new(PathClass.Reference, "기준 폴더");
}
