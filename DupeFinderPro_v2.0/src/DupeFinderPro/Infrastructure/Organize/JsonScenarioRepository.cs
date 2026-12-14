using System.Text.Json;
using System.Text.Json.Serialization;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Infrastructure.Organize;

public sealed class JsonScenarioRepository(string? dataFolder = null) : IScenarioRepository
{
    private readonly string FilePath = OrganizeJson.DataFile(dataFolder, "scenarios.json");
    private static readonly JsonSerializerOptions JsonOpt = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public IReadOnlyList<Scenario> GetAll()
    {
        try { return ReadScenarios(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NullReferenceException)
        {
            return [];
        }
    }

    private IReadOnlyList<Scenario> ReadScenarios()
    {
        if (!File.Exists(FilePath)) return GetDefault();
        var stored = JsonSerializer.Deserialize<List<ScenarioDto>>(File.ReadAllText(FilePath), JsonOpt)
            ?? throw new JsonException("시나리오 목록을 읽을 수 없습니다.");
        return stored.Select(ToModel).ToList();
    }

    public bool Save(IReadOnlyList<Scenario> scenarios)
    {
        try
        {
            // 읽을 수 없는 기존 설정이 초기값으로 덮이지 않도록 한다.
            if (File.Exists(FilePath)) _ = ReadScenarios();
            OrganizeJson.Write(FilePath, scenarios.Select(ToDto).ToList(), JsonOpt);
            return true;
        }
        catch { return false; }
    }

    public Scenario? GetById(Guid id) => GetAll().FirstOrDefault(s => s.Id == id);

    private static IReadOnlyList<Scenario> GetDefault() =>
    [
        new Scenario(
            Id: Guid.Parse("43d5d271-cb63-49d3-bd44-20eb1715a9a4"),
            Name: "기본 분류",
            IsActive: true,
            SourceFolder: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            TargetFolder: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Organized"),
            IncludeSubfolders: false,
            ExcludeSystemFiles: true,
            CleanupEmptyFolders: false,
            ConflictMode: ConflictMode.Rename,
            Rules:
            [
                new ClassifyRule("이미지 파일",
                    [new FileCondition(ConditionType.Extension, ConditionOperator.Equals, ".jpg,.jpeg,.png,.gif,.bmp,.webp")],
                    ConditionLogic.Or, "이미지", "", DestinationMode.Default),
                new ClassifyRule("문서 파일",
                    [new FileCondition(ConditionType.Extension, ConditionOperator.Equals, ".doc,.docx,.pdf,.txt,.xlsx,.pptx,.hwp")],
                    ConditionLogic.Or, "문서", "", DestinationMode.Default)
            ],
            IsScheduled: false,
            ScheduleTime: "09:00",
            ScheduleDays: [])
    ];

    // DTO for JSON (flat properties for backward compatibility)
    private sealed class ScenarioDto
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = "";
        public bool IsActive { get; set; } = true;
        public string SourceFolder { get; set; } = "";
        public string TargetFolder { get; set; } = "";
        public bool IncludeSubfolders { get; set; }
        public bool ExcludeSystemFiles { get; set; } = true;
        public bool CleanupEmptyFolders { get; set; }
        public ConflictMode ConflictMode { get; set; } = ConflictMode.Rename;
        public List<ClassifyRuleDto> Rules { get; set; } = [];
        public bool IsScheduled { get; set; }
        public string ScheduleTime { get; set; } = "09:00";
        public List<string> ScheduleDays { get; set; } = [];
        public bool AllowAutoRun { get; set; }
    }

    private sealed class ClassifyRuleDto
    {
        public string RuleName { get; set; } = "";
        public List<FileConditionDto> Conditions { get; set; } = [];
        public ConditionLogic Logic { get; set; } = ConditionLogic.And;
        public string TargetPath { get; set; } = "";
        public string Destination { get; set; } = "";
        public DestinationMode DestinationMode { get; set; } = DestinationMode.Default;
    }

    private sealed class FileConditionDto
    {
        public ConditionType Type { get; set; }
        public ConditionOperator Operator { get; set; }
        public string Value { get; set; } = "";
        public SizeUnit Unit { get; set; } = SizeUnit.Bytes;
    }

    private static Scenario ToModel(ScenarioDto d) => new(
        d.Id, d.Name, d.IsActive, d.SourceFolder, d.TargetFolder,
        d.IncludeSubfolders, d.ExcludeSystemFiles, d.CleanupEmptyFolders,
        d.ConflictMode,
        d.Rules.Select(r => new ClassifyRule(
            r.RuleName,
            r.Conditions.Select(c => new FileCondition(c.Type, c.Operator, c.Value, c.Unit)).ToList(),
            r.Logic, r.TargetPath, r.Destination, r.DestinationMode)).ToList(),
        d.IsScheduled, d.ScheduleTime, d.ScheduleDays, d.AllowAutoRun);

    private static ScenarioDto ToDto(Scenario s) => new()
    {
        Id = s.Id, Name = s.Name, IsActive = s.IsActive,
        SourceFolder = s.SourceFolder, TargetFolder = s.TargetFolder,
        IncludeSubfolders = s.IncludeSubfolders, ExcludeSystemFiles = s.ExcludeSystemFiles,
        CleanupEmptyFolders = s.CleanupEmptyFolders, ConflictMode = s.ConflictMode,
        Rules = s.Rules.Select(r => new ClassifyRuleDto
        {
            RuleName = r.RuleName, Logic = r.Logic, TargetPath = r.TargetPath,
            Destination = r.Destination, DestinationMode = r.DestinationMode,
            Conditions = r.Conditions.Select(c => new FileConditionDto
                { Type = c.Type, Operator = c.Operator, Value = c.Value, Unit = c.Unit }).ToList()
        }).ToList(),
        IsScheduled = s.IsScheduled, ScheduleTime = s.ScheduleTime,
        ScheduleDays = s.ScheduleDays.ToList(),
        AllowAutoRun = s.AllowAutoRun
    };
}
