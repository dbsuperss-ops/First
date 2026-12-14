namespace DupeFinderPro.Application;

/// <summary>정리 후보 판정. 지워도 됨 / 확인 필요 / 남김.</summary>
public enum TidyVerdict
{
    Delete,
    Review,
    Keep
}

/// <summary>판정에 쓰는 파일 정보. 내용은 읽지 않는다.</summary>
/// <param name="InDisposableFolder">다운로드·임시·scratch 폴더 아래인지(<see cref="PathPolicy"/>의 Disposable).</param>
/// <param name="IsProgramFile">프로그램이 설치·업데이트한 파일로 보이는지(ProgramFileProbe).</param>
public sealed record TidyFile(
    string FullPath,
    long SizeBytes,
    DateTime LastModified,
    DateTime LastAccessed,
    DateTime CreatedAt,
    bool InDisposableFolder,
    bool IsProgramFile)
{
    public string FileName => Path.GetFileName(FullPath);
    public string Extension => Path.GetExtension(FullPath).ToLowerInvariant();
}

/// <param name="ByRule">규칙이 정했는지. false면 규칙으로 정하지 못해 "확인 필요"에 둔 것이다.</param>
/// <param name="Protected">프로그램 파일·최근에 쓴 파일처럼 판정에 보내지도, 전체 선택에 넣지도 않는 파일.</param>
public sealed record TidyRuling(TidyVerdict Verdict, string Reason, bool ByRule, bool Protected = false);

/// <param name="Verdict">Jev 판정을 확신도로 거른 결과. 실패하면 null.</param>
/// <param name="Choice">Jev가 고른 답("delete" 또는 "keep").</param>
/// <param name="Probability">고른 답의 확률(0~1).</param>
/// <param name="Note">판정한 쪽이 붙인 이유(있으면).</param>
public sealed record TidyJudgement(TidyVerdict? Verdict, string? Choice, double Probability, string? Error, string? Note = null);

/// <summary>
/// 사용자가 누를 때만 부르는 외부 판정기(Jev, 확신이 낮으면 agy). 보호 파일(프로그램·최근)과 규칙이 이미 지워도 된다고 한 파일은 받지 않는다.
/// 판정은 의견이다: 파일을 옮기거나 지우지 않고, 사용자가 고른 파일만 보관함으로 옮긴다.
/// </summary>
public interface ITidyJudge
{
    bool IsConfigured { get; }

    /// <summary>키를 저장한다. 빈 문자열이면 저장한 키를 지운다.</summary>
    void SaveKey(string key);

    /// <summary>파일마다 판정 하나를 같은 순서로 돌려준다. 실패한 파일은 Error를 채운다.</summary>
    Task<IReadOnlyList<TidyJudgement>> JudgeAsync(IReadOnlyList<TidyFile> files, IProgress<int>? progress, CancellationToken ct);
}

/// <summary>
/// 확실한 것은 앱이 규칙으로 정한다. 지키는 규칙이 먼저다(프로그램 파일, 최근에 쓴 파일, 직접 만든 문서·사진).
/// "지워도 됨"은 오래된 받다 만 파일·썸네일 캐시처럼 다시 만들어지는 것에만 붙인다. 나머지는 "확인 필요".
/// </summary>
public static class TidyRules
{
    /// <summary>이 기간 안에 바꾸거나 연 파일은 남긴다.</summary>
    public static readonly TimeSpan RecentWindow = TimeSpan.FromDays(30);

    /// <summary>Jev 답을 그대로 받는 확률. 이보다 낮으면 "확인 필요"로 둔다.</summary>
    public const double JevThreshold = 0.85;

    private static readonly HashSet<string> PartialDownloads = Set(
        ".crdownload", ".part", ".partial", ".download", ".opdownload", ".!ut", ".!qb");

    private static readonly HashSet<string> ThumbnailCaches = Set("thumbs.db", "ehthumbs.db", "ehthumbs_vista.db", ".ds_store");

    /// <summary>사람이 만들거나 모으는 파일. 다운로드·임시 폴더 밖에 있으면 남긴다.</summary>
    private static readonly HashSet<string> PersonalExtensions = Set(
        // 문서
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pdf", ".hwp", ".hwpx", ".odt", ".ods", ".odp",
        ".txt", ".md", ".rtf", ".csv", ".pages", ".numbers", ".key",
        // 사진·그림
        ".jpg", ".jpeg", ".png", ".gif", ".heic", ".heif", ".webp", ".bmp", ".tif", ".tiff",
        ".raw", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".orf", ".rw2", ".psd", ".ai", ".svg",
        // 영상·소리
        ".mp4", ".mov", ".avi", ".mkv", ".wmv", ".m4v", ".mp3", ".m4a", ".wav", ".flac", ".aac", ".ogg",
        // 원본·프로젝트
        ".cs", ".py", ".js", ".ts", ".java", ".cpp", ".c", ".h", ".go", ".rs", ".sln", ".csproj", ".ipynb",
        // 열쇠·인증서
        ".pfx", ".p12", ".pem", ".key", ".kdbx", ".ppk");

    public static TidyRuling Judge(TidyFile f, DateTime now)
    {
        if (f.IsProgramFile)
            return new(TidyVerdict.Keep, "프로그램이 쓰는 파일", true, true);

        // 복사·이동은 수정 시각을 원본 값으로 남기므로, 방금 받은 오래된 파일을 놓치지 않게 만든 시각도 본다.
        var lastUsed = new[] { f.LastModified, f.LastAccessed, f.CreatedAt }.Max();
        if (now - lastUsed < RecentWindow)
            return new(TidyVerdict.Keep, "최근 30일 안에 쓴 파일", true, true);

        // Office가 문서를 여는 동안 만드는 잠금 파일(~$보고서.docx). 오래 남은 것은 비정상 종료의 흔적이다.
        if (f.FileName.StartsWith("~$", StringComparison.Ordinal) && f.SizeBytes <= 4096)
            return new(TidyVerdict.Delete, "남아 있는 Office 잠금 파일", true);
        if (PartialDownloads.Contains(f.Extension))
            return new(TidyVerdict.Delete, $"받다 만 파일 ({f.Extension})", true);
        if (ThumbnailCaches.Contains(f.FileName.ToLowerInvariant()))
            return new(TidyVerdict.Delete, "썸네일 캐시 (다시 만들어짐)", true);

        if (PersonalExtensions.Contains(f.Extension) && !f.InDisposableFolder)
            return new(TidyVerdict.Keep, "직접 만들거나 모은 파일로 보임", true);

        return new(TidyVerdict.Review, f.InDisposableFolder ? "다운로드·임시 폴더의 파일" : "규칙으로 정하지 못함", false);
    }

    /// <summary>Jev 답을 확신도로 거른다. 확률이 기준보다 낮으면 "확인 필요".</summary>
    public static TidyVerdict FromJev(string choice, double probability, double threshold = JevThreshold)
    {
        if (probability < threshold)
            return TidyVerdict.Review;
        return choice switch
        {
            "delete" => TidyVerdict.Delete,
            "keep" => TidyVerdict.Keep,
            _ => TidyVerdict.Review
        };
    }

    private static HashSet<string> Set(params string[] items) => new(items, StringComparer.OrdinalIgnoreCase);
}
