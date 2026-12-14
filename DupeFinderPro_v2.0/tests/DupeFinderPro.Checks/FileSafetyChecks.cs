using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models.Organize;
using DupeFinderPro.Infrastructure.FileSystem;
using DupeFinderPro.Infrastructure.Organize;
using DupeFinderPro.ViewModels.Duplicate;
using DupeFinderPro.ViewModels.Organize;

// 보관함, 시나리오 변경, 취소와 복원 회귀 검사. 파일과 JSON은 전부 검사 폴더에 둔다.
static class FileSafetyChecks
{
    public static async Task RunAsync(string dir, Action<string, bool> check)
    {
        var root = Path.Combine(dir, "file-safety");
        Directory.CreateDirectory(root);
        await StagingAsync(root, check);
        await PreviewAsync(root, check);
        await AutomationAsync(root, check);
        await RecoveryAsync(root, check);
    }

    private static Scenario Make(string root, string name, ConflictMode mode = ConflictMode.Rename)
    {
        var folder = Path.Combine(root, name);
        var src = Directory.CreateDirectory(Path.Combine(folder, "incoming")).FullName;
        return OrganizeChecks.Scenario(name, src, Path.Combine(folder, "sorted"), mode)
            with { AllowAutoRun = true, IsScheduled = true, ScheduleDays = ["월"] };
    }

    private static string Put(string dir, string name = "a.txt", string value = "original")
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, value);
        return path;
    }

    private static async Task StagingAsync(string root, Action<string, bool> check)
    {
        var a = Path.Combine(root, "vol-a");
        var b = Path.Combine(root, "vol-b");
        var ops = new TempDelete(root);
        using var store = new StagingStore(ops, p => Path.GetFileName(p).StartsWith("a") ? a : b, a, () => [a, b]);
        var vm = new StagingViewModel(store, new OperationGate());
        var id = Guid.NewGuid();
        var one = Put(root, "a.txt");
        var two = Put(root, "b.txt");
        var three = Put(root, "c.txt");
        async Task Stage(string path) => await store.StageAsync(path, new FileInfo(path).Length, "", id);
        await Stage(one);
        await Stage(two);
        await Stage(three);
        vm.Open();
        var row = vm.Batches.Single(i => i.Batch.Files == 1);
        await vm.RestoreCommand.ExecuteAsync(row);
        check("R5 restore only the selected storage location", File.Exists(one) && !File.Exists(two) &&
            !File.Exists(three) && vm.Batches.Single().Batch.Files == 2);
        await Stage(one);
        vm.Open();
        int confirmed = 0;
        vm.ConfirmPurgeAsync = batch => { confirmed = batch.Files; return Task.FromResult(true); };
        await vm.PurgeCommand.ExecuteAsync(vm.Batches.Single(i => i.Batch.Files == 1));
        check("R5 purge scope matches the confirmation", confirmed == 1 && ops.Calls == 1 &&
            vm.Batches.Single().Batch.Files == 2 && Directory.Exists(vm.Batches.Single().Folder));
        var old = vm.Batches.Single();
        await Stage(Put(root, "d.txt"));
        await vm.PurgeCommand.ExecuteAsync(old);
        check("R5 changed batch requires a new confirmation", ops.Calls == 1 && vm.Batches.Single().Batch.Files == 3);
        var extra = Put(vm.Batches.Single().Folder, "untracked.txt");
        await vm.PurgeAllCommand.ExecuteAsync(null);
        check("R5 untracked files prevent folder purge", ops.Calls == 1 && File.Exists(extra));
    }

    private static async Task PreviewAsync(string root, Action<string, bool> check)
    {
        using var store = OrganizeChecks.Staging(root, "preview-stage");
        var repo = new JsonScenarioRepository(Path.Combine(root, "preview-data"));
        var service = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords(), store);
        var gate = new OperationGate();
        var vm = new OrganizeRunViewModel(new OrganizeOrchestrator(service, repo, gate), repo);
        var a = Make(root, "first", ConflictMode.Skip);
        var b = Make(root, "second", ConflictMode.Overwrite);
        var source = Put(a.SourceFolder);
        var destination = Put(a.TargetFolder, value: "keep");
        var other = Put(b.SourceFolder);
        vm.SelectedScenario = vm.Scenarios.Single();
        vm.OverrideSourceFolder = a.SourceFolder;
        await vm.PreviewCommand.ExecuteAsync(null);
        check("R6 new installation can resolve and preview the default scenario", vm.HasPreview && vm.PreviewItems.Count == 1);
        vm.OverrideSourceFolder = "";
        check("R6 clearing an override discards the preview", !vm.HasPreview && vm.PreviewItems.Count == 0);
        repo.Save([a, b]);
        vm.Refresh();
        vm.SelectedScenario = vm.Scenarios[0];
        await vm.PreviewCommand.ExecuteAsync(null);
        var ready = vm.HasPreview;
        vm.SelectedScenario = vm.Scenarios[1];
        await vm.ExecuteCommand.ExecuteAsync(null);
        check("R6 changing scenario never combines old paths with a new overwrite rule", ready && !vm.HasPreview &&
            vm.PreviewItems.Count == 0 && File.Exists(source) && File.ReadAllText(destination) == "keep" && File.Exists(other));
        await vm.PreviewCommand.ExecuteAsync(null);
        using (var held = await gate.EnterAsync())
        {
            var job = vm.ExecuteCommand.ExecuteAsync(null);
            bool waiting = !job.IsCompleted;
            repo.Save([a, b with { TargetFolder = a.TargetFolder }]);
            held.Dispose();
            await job;
            check("R6 settings are checked again after a manual run waits", waiting && File.Exists(other) && !vm.HasPreview);
        }
        vm.SelectedScenario = vm.Scenarios[0];
        vm.OverrideSourceFolder = b.SourceFolder;
        await vm.PreviewCommand.ExecuteAsync(null);
        vm.OverrideSourceFolder = a.SourceFolder;
        await vm.ExecuteCommand.ExecuteAsync(null);
        check("R6 changing the source override discards the old plan", File.Exists(other) && !vm.HasPreview);
        vm.OverrideSourceFolder = "";
        await vm.PreviewCommand.ExecuteAsync(null);
        await vm.ExecuteCommand.ExecuteAsync(null);
        check("R6 unmodified preview honors skip mode", File.Exists(source) && File.ReadAllText(destination) == "keep");

        vm.SelectedScenario = vm.Scenarios[1];
        vm.OverrideSourceFolder = a.SourceFolder;
        repo.Save([a, b]);
        await vm.PreviewCommand.ExecuteAsync(null);
        await vm.ExecuteCommand.ExecuteAsync(null);
        check("R6 a confirmed override moves only its previewed file", !File.Exists(source) &&
            File.Exists(Path.Combine(b.TargetFolder, "a.txt")) && File.Exists(other));

        var nested = Make(root, "nested", ConflictMode.Overwrite);
        nested = nested with { TargetFolder = Path.Combine(nested.SourceFolder, "sorted") };
        Put(nested.SourceFolder);
        var first = await service.ExecuteAsync(await service.PreviewAsync(nested), nested);
        var second = await service.PreviewAsync(nested);
        var output = Path.Combine(nested.TargetFolder, "a.txt");
        await service.ExecuteAsync([new ClassifyResult("a.txt", output, output, "txt", 8)], nested);
        check("R6 nested output is excluded from reruns and direct moves", first.Moved == 1 &&
            second.Count == 0 && File.Exists(output) && store.ListBatches().Count == 0);

        var flat = Make(root, "flat") with { IncludeSubfolders = false, CleanupEmptyFolders = true };
        var empty = Directory.CreateDirectory(Path.Combine(flat.SourceFolder, "personal", "albums"));
        Put(flat.SourceFolder);
        var run = await service.ExecuteAsync(await service.PreviewAsync(flat), flat);
        check("R6 nonrecursive cleanup preserves other empty folders", run.Moved == 1 && Directory.Exists(empty.FullName));
        var owned = Path.Combine(flat.SourceFolder, "processed");
        Put(owned);
        var recursive = flat with { IncludeSubfolders = true };
        await service.ExecuteAsync(await service.PreviewAsync(recursive), recursive);
        check("R6 only a newly emptied source subfolder is removed", Directory.Exists(empty.FullName) && !Directory.Exists(owned));
    }

    private static async Task AutomationAsync(string root, Action<string, bool> check)
    {
        using var store = OrganizeChecks.Staging(root, "auto-stage");
        var data = Path.Combine(root, "auto-data");
        var repo = new JsonScenarioRepository(data);
        var service = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords(), store);
        var gate = new OperationGate();
        using var watcher = new WatcherService(service, gate, repo, Path.Combine(root, "watch.jsonl"));
        var s = Make(root, "watched");
        var held = await gate.EnterAsync();
        repo.Save([s]);
        bool started = watcher.Start(s);
        var file = Put(s.SourceFolder);
        await Task.Delay(1900);
        watcher.Stop(s.Id);
        bool stopped = !watcher.IsWatching(s.Id);
        watcher.Start(s with { AllowAutoRun = false });
        held.Dispose();
        await Task.Delay(400);
        watcher.StopAll();
        check("R7 a stopped watcher cannot dispatch its old queued work after restart", started && stopped && File.Exists(file));

        var after = Make(root, "rescheduled") with { Id = s.Id, ScheduleTime = "22:00" };
        var later = Put(after.SourceFolder);
        repo.Save([s]);
        var runner = new ScheduledScenarioRunner(repo, service, gate, Path.Combine(root, "runs.jsonl"));
        held = await gate.EnterAsync();
        var job = runner.RunAsync(s.Id.ToString());
        bool waiting = !job.IsCompleted;
        repo.Save([after]);
        held.Dispose();
        check("R7 an old scheduled trigger cannot run the new settings", waiting && await job == 0 &&
            File.Exists(file) && File.Exists(later));
        check("R7 a fresh trigger can run the saved settings", await runner.RunAsync(s.Id.ToString()) == 0 &&
            !File.Exists(later) && File.Exists(Path.Combine(after.TargetFolder, "a.txt")));

        bool canRegister = false;
        int calls = 0;
        var scheduler = new WindowsSchedulerService(args => { calls++; return canRegister; }, () => "Filewitch.exe");
        var edit = new ScenarioEditViewModel(repo, watcher, scheduler);
        bool completed = false;
        edit.SaveCompleted += () => completed = true;
        edit.Load(after);
        edit.AllowAutoRun = false;
        var config = Path.Combine(data, "scenarios.json");
        using (File.Open(config, FileMode.Open, FileAccess.Read, FileShare.Read))
            edit.SaveCommand.Execute(null);
        check("R7 save failure keeps the old file, warns and never syncs the scheduler", !completed && edit.HasValidationError &&
            !edit.AllowAutoRun && repo.GetById(s.Id)?.AllowAutoRun == true && calls == 0);
        edit.SaveCommand.Execute(null);
        var list = new ScenarioListViewModel(repo, watcher, scheduler);
        check("R7 unsuccessful registration leaves no scheduled badge and persists revocation", !completed &&
            edit.HasValidationError && !list.Scenarios.Single().IsScheduled &&
            repo.GetById(s.Id) is { IsScheduled: false, AllowAutoRun: false } && calls == 1);
        canRegister = true;
        edit.SaveCommand.Execute(null);
        check("R7 retry activates one saved schedule", completed && !edit.HasValidationError &&
            repo.GetAll().Single() is { IsScheduled: true, AllowAutoRun: false });
        list.Refresh();
        list.ToggleScheduleCommand.Execute(list.Scenarios.Single());
        canRegister = false;
        list.ToggleScheduleCommand.Execute(list.Scenarios.Single());
        check("R7 list command reports registration failure", list.HasProblem && !list.Scenarios.Single().IsScheduled);
        File.WriteAllText(config, "{broken");
        check("R7 corrupt settings are not replaced by defaults", repo.GetAll().Count == 0 && !repo.Save([s]) &&
            File.ReadAllText(config) == "{broken");
    }

    private sealed class CancelFirst(CancellationTokenSource cts) : IProgress<int>
    {
        public void Report(int value) { if (value == 1) cts.Cancel(); }
    }

    private static async Task RecoveryAsync(string root, Action<string, bool> check)
    {
        using var store = OrganizeChecks.Staging(root, "log-stage");
        var data = Path.Combine(root, "log-data");
        var logs = new JsonOrganizeLogRepository(data);
        var records = new JsonClassifyRecordRepository(data);
        var service = new ClassifyService(logs, records, store);
        var s = Make(root, "recovery");
        Put(s.SourceFolder);
        Put(s.SourceFolder, "b.txt");
        using var cts = new CancellationTokenSource();
        bool canceled = false;
        try { await service.ExecuteAsync(await service.PreviewAsync(s), s, new CancelFirst(cts), cts.Token); }
        catch (OrganizeCanceledException ex) { canceled = ex.HistorySaved && ex.Moved == 1 && ex.Pending == 1; }
        check("R8 cancellation records every completed move", canceled && logs.GetAll().Count == 1 &&
            records.GetAll().Single().FileCount == 1 && Directory.GetFiles(s.TargetFolder).Length == 1);
        var vm = new OrganizeLogViewModel(logs, new OperationGate());
        await vm.UndoLastCommand.ExecuteAsync(null);
        check("R8 a canceled batch can be undone", logs.GetAll().Count == 0 && Directory.GetFiles(s.SourceFolder).Length == 2);

        await service.ExecuteAsync(await service.PreviewAsync(s), s);
        var id = logs.GetLastBatchId();
        var path = Path.Combine(s.TargetFolder, "b.txt");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            check("R8 partial undo retains the failed move only", logs.UndoBatch(id) == (1, 1) &&
                logs.GetAll().Single().TargetPath == path && logs.GetLastBatchId() == id);
        }
        check("R8 failed move can be retried after unlock", logs.UndoBatch(id) == (1, 0) &&
            !File.Exists(path) && logs.GetLastBatchId() == Guid.Empty);

        await service.ExecuteAsync(await service.PreviewAsync(s), s);
        id = logs.GetLastBatchId();
        await vm.UndoLastCommand.ExecuteAsync(null);
        check("R8 undo never selects an unseen newer batch", logs.GetLastBatchId() == id && File.Exists(path));
        var original = Path.Combine(s.TargetFolder, "a.txt");
        File.Move(original, original + ".saved");
        Put(s.TargetFolder); // 같은 내용이지만 다른 파일
        File.WriteAllText(path, "modified"); // 같은 파일 ID이지만 다른 내용
        check("R8 undo rejects a replacement and a modified file", logs.UndoBatch(id) == (0, 2) &&
            File.Exists(original) && File.Exists(path) && logs.GetAll().Count == 2);
        var legacy = Guid.NewGuid();
        logs.AddRange([new OrganizeLogEntry(legacy, DateTime.Now, "a.txt", Path.Combine(s.SourceFolder, "a.txt"), original, "이동")]);
        check("R8 legacy path-only history never moves an unverified file", logs.UndoBatch(legacy) == (0, 1) && File.Exists(original));
    }
}
