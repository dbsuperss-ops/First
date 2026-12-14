using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Domain.Interfaces;

/// <param name="Hash">앞부분의 SHA-256(16진 문자열).</param>
/// <param name="CoversWholeFile">
/// 읽다가 실제로 파일 끝에 닿았다. 이때 <paramref name="Hash"/>는 전체 해시와 같다.
/// 수집 때 기록한 크기가 아니라 실제로 읽은 결과로 판단한다.
/// </param>
/// <param name="Identity">같은 핸들로 읽은 실제 파일 ID. ID를 얻으려고 파일을 따로 열지 않는다. 읽지 못하면 null.</param>
public sealed record PartialHash(string Hash, bool CoversWholeFile, FileIdentity? Identity = null);

public interface IHashingService
{
    Task<PartialHash> ComputePartialHashAsync(string filePath, CancellationToken ct = default);

    /// <summary>마지막 4KB의 SHA-256. 앞부분이 같은 큰 파일을 전체 해시 전에 거르는 데만 쓴다(최종 판정은 전체 해시).</summary>
    Task<string> ComputeSuffixHashAsync(string filePath, CancellationToken ct = default);
    Task<string> ComputeFullHashAsync(string filePath, CancellationToken ct = default);
}
