namespace DupeFinderPro.Domain.Models.Organize;

/// <param name="Problem">옮기지 않는 이유(보호 폴더, 원본 폴더 안 목적지 등). null이면 옮길 수 있다.</param>
public sealed record ClassifyResult(
    string FileName,
    string SourcePath,
    string TargetPath,
    string RuleName,
    long FileSize,
    string? Problem = null,
    FileProof? SourceProof = null,
    FileProof? OverwriteProof = null,
    string? RuleTarget = null);

public sealed record FileProof(FileIdentity Identity, string Hash);
