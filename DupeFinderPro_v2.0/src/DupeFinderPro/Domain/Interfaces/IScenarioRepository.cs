using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Domain.Interfaces;

public interface IScenarioRepository
{
    IReadOnlyList<Scenario> GetAll();
    // 같은 시나리오의 편집·예약 등록·삭제를 직렬화한다. 다른 시나리오 편집은 허용한다.
    IDisposable? TryBeginEdit(Guid id);
    bool TryChange(Scenario? expected, Scenario? replacement);
    Scenario? GetById(Guid id);
}
