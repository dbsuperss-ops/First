using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Application;

public sealed class OrganizeOrchestrator
{
    private readonly IClassifyService _classify;
    private readonly IScenarioRepository _scenarioRepo;
    private readonly OperationGate _gate;

    public OrganizeOrchestrator(IClassifyService classify, IScenarioRepository scenarioRepo, OperationGate gate)
    {
        _classify = classify;
        _scenarioRepo = scenarioRepo;
        _gate = gate;
    }

    public Task<IReadOnlyList<ClassifyResult>> PreviewAsync(Scenario scenario, CancellationToken ct = default)
        => _classify.PreviewAsync(scenario, ct);

    /// <summary>중복 정리·폴더 감시와 겹치지 않게 차례를 기다린 뒤 실행한다.</summary>
    public async Task<OrganizeRunResult> ExecuteAsync(IReadOnlyList<ClassifyResult> results, Scenario scenario,
        IProgress<int>? progress = null, CancellationToken ct = default)
    {
        using var turn = await _gate.EnterAsync(ct);
        return await _classify.ExecuteAsync(results, scenario, progress, ct);
    }

    public IReadOnlyList<Scenario> GetScenarios() => _scenarioRepo.GetAll();

    public bool SaveScenarios(IReadOnlyList<Scenario> scenarios) => _scenarioRepo.Save(scenarios);
}
