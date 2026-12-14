using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Infrastructure.Storage;

/// <summary>
/// 스캔 기록을 %APPDATA%\DupeFinderPro\scans 에 스캔 한 건당 파일 하나(gzip JSON)로 남긴다.
/// 프로그램을 껐다 켜도 기록과 결과가 남는다. 오래된 기록은 <see cref="MaxKept"/>건만 남기고 지운다.
/// 저장이 실패해도 스캔 자체는 막지 않는다.
/// </summary>
public sealed class JsonScanJobRepository : IScanJobRepository
{
    public const int MaxKept = 15;

    private static readonly JsonSerializerOptions JsonOpt = new()
    {
        Converters = { new JsonStringEnumConverter(), new ReadOnlySetConverter<FileTypeCategory>() },
        PropertyNameCaseInsensitive = true
    };

    private readonly string _folder;
    private readonly List<ScanJob> _jobs = [];
    private readonly object _lock = new();
    private bool _loaded;

    public JsonScanJobRepository(string? folder = null)
    {
        _folder = folder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "scans");
    }

    public void Add(ScanJob job)
    {
        lock (_lock)
        {
            EnsureLoaded();
            _jobs.Add(job);
            Persist(job);
            Prune();
        }
    }

    public void Update(ScanJob job)
    {
        lock (_lock)
        {
            EnsureLoaded();
            Persist(job);
        }
    }

    public IReadOnlyList<ScanJob> GetAll()
    {
        lock (_lock)
        {
            EnsureLoaded();
            return _jobs.ToList().AsReadOnly();
        }
    }

    public ScanJob? GetById(Guid id)
    {
        lock (_lock)
        {
            EnsureLoaded();
            return _jobs.FirstOrDefault(j => j.Id == id);
        }
    }

    public ScanJob? GetLatestCompleted()
    {
        lock (_lock)
        {
            EnsureLoaded();
            return _jobs
                .Where(j => j.Status == ScanJobStatus.Completed)
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefault();
        }
    }

    private string PathOf(Guid id) => Path.Combine(_folder, $"{id:N}.json.gz");

    private void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!Directory.Exists(_folder)) return;
            foreach (var file in Directory.EnumerateFiles(_folder, "*.json.gz"))
            {
                try
                {
                    using var fs = File.OpenRead(file);
                    using var gz = new GZipStream(fs, CompressionMode.Decompress);
                    var dto = JsonSerializer.Deserialize<JobDto>(gz, JsonOpt);
                    if (dto is null || dto.Filter is null) continue;
                    var job = new ScanJob(dto.Id, dto.Name, dto.Filter, dto.CreatedAt)
                    {
                        Status = dto.Status,
                        Result = dto.Result,
                        ErrorMessage = dto.ErrorMessage,
                        FailedPath = dto.FailedPath
                    };
                    // 프로그램이 도중에 꺼져 끝나지 못한 스캔은 취소된 것으로 본다.
                    if (job.Status is ScanJobStatus.Running or ScanJobStatus.Pending)
                        job.Status = ScanJobStatus.Cancelled;
                    _jobs.Add(job);
                }
                catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
                {
                    // 깨진 기록 하나가 나머지를 막지 않게 건너뛴다.
                }
            }
            _jobs.Sort((a, b) => a.CreatedAt.CompareTo(b.CreatedAt));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Persist(ScanJob job)
    {
        if (job.Filter is null) return;
        try
        {
            Directory.CreateDirectory(_folder);
            var path = PathOf(job.Id);
            var tmp = path + ".tmp";
            var dto = new JobDto
            {
                Id = job.Id, Name = job.Name, Status = job.Status, CreatedAt = job.CreatedAt,
                Filter = job.Filter, Result = job.Result, ErrorMessage = job.ErrorMessage, FailedPath = job.FailedPath
            };
            using (var fs = File.Create(tmp))
            using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                JsonSerializer.Serialize(gz, dto, JsonOpt);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // 저장하지 못해도 스캔 흐름은 막지 않는다.
        }
    }

    private void Prune()
    {
        if (_jobs.Count <= MaxKept) return;
        var drop = _jobs.Where(j => j.Status != ScanJobStatus.Running).OrderBy(j => j.CreatedAt).Take(_jobs.Count - MaxKept).ToList();
        foreach (var j in drop)
        {
            _jobs.Remove(j);
            try { File.Delete(PathOf(j.Id)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>IReadOnlySet은 기본 JSON 변환기가 되살리지 못하므로 목록으로 쓰고 읽는다.</summary>
    private sealed class ReadOnlySetConverter<T> : JsonConverter<IReadOnlySet<T>>
    {
        public override IReadOnlySet<T>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            (JsonSerializer.Deserialize<List<T>>(ref reader, options) ?? []).ToHashSet();

        public override void Write(Utf8JsonWriter writer, IReadOnlySet<T> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ToList(), options);
    }

    private sealed class JobDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public ScanJobStatus Status { get; set; }
        public DateTime CreatedAt { get; set; }
        public ScanFilter? Filter { get; set; }
        public ScanResult? Result { get; set; }
        public string? ErrorMessage { get; set; }
        public string? FailedPath { get; set; }
    }
}
