using System.Text.Json;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Application;

// 실행할 경로와 그 경로를 만든 설정은 항상 한 쌍으로 보관한다.
public sealed record OrganizePlan(Scenario Effective, string SavedSettings, IReadOnlyList<ClassifyResult> Results);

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

    public async Task<OrganizePlan> PreviewAsync(Scenario saved, string sourceOverride, CancellationToken ct)
    {
        var settings = JsonSerializer.Serialize(saved);
        var effective = string.IsNullOrWhiteSpace(sourceOverride)
            ? saved : saved with { SourceFolder = sourceOverride.Trim() };
        var results = await _classify.PreviewAsync(effective, ct);
        return new OrganizePlan(effective, settings, results);
    }

    public async Task<OrganizeRunResult?> ExecuteAsync(OrganizePlan plan, IProgress<int> progress, CancellationToken ct)
    {
        using var turn = await _gate.EnterAsync(ct);
        var current = _scenarioRepo.GetById(plan.Effective.Id);
        if (current is not { IsActive: true } || JsonSerializer.Serialize(current) != plan.SavedSettings)
            return null;
        return await _classify.ExecuteAsync(plan.Results, plan.Effective, progress, ct);
    }

    public IReadOnlyList<Scenario> GetScenarios() => _scenarioRepo.GetAll();

    public bool SaveScenarios(IReadOnlyList<Scenario> scenarios) => _scenarioRepo.Save(scenarios);
}
