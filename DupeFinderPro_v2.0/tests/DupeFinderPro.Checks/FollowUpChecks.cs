using DupeFinderPro.Application;
using DupeFinderPro.Domain.Models.Organize;
using DupeFinderPro.Infrastructure.FileSystem;
using DupeFinderPro.Infrastructure.Organize;
using DupeFinderPro.ViewModels.Duplicate;
using DupeFinderPro.ViewModels.Organize;

static class FollowUpChecks
{
    public static async Task RunAsync(string dir, Action<string, bool> check)
    {
        var root = Directory.CreateDirectory(Path.Combine(dir, "follow-up")).FullName;
        await FileChanges(root, check);
        await Settings(root, check);
        await History(root, check);
    }

    private static string Put(string folder, string name, string contents)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, contents);
        return path;
    }

    private static Scenario Create(string root, string name)
    {
        var path = Path.Combine(root, name);
        return OrganizeChecks.Scenario(name, Directory.CreateDirectory(Path.Combine(path, "inbox")).FullName,
            Path.Combine(path, "sorted"), ConflictMode.Overwrite) with
            { IsScheduled = true, ScheduleDays = ["월"], AllowAutoRun = true };
    }

    private static async Task FileChanges(string root, Action<string, bool> check)
    {
        var stage = Path.Combine(root, "staged");
        var ops = new TempDelete(root);
        using var store = new StagingStore(ops, _ => stage, stage, () => [stage]);
        var service = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords(), store);
        var scenario = Create(root, "changes");
        var source = Put(scenario.SourceFolder, "a.txt", "before");
        var oldTime = File.GetLastWriteTimeUtc(source);
        var preview = await service.PreviewAsync(scenario);
        File.WriteAllText(source, "edited");
        File.SetLastWriteTimeUtc(source, oldTime);
        var run = await service.ExecuteAsync(preview, scenario);
        check("R9 same size and timestamp cannot hide a source edit", run.Moved == 0 &&
            run.Failures.Count == 1 && File.ReadAllText(source) == "edited");

        preview = await service.PreviewAsync(scenario);
        var target = Put(scenario.TargetFolder, "a.txt", "old");
        run = await service.ExecuteAsync(preview, scenario);
        check("R9 unexpected destination is never overwritten", run.Moved == 0 && File.Exists(source) && File.ReadAllText(target) == "old");

        preview = await service.PreviewAsync(scenario);
        File.WriteAllText(target, "new");
        run = await service.ExecuteAsync(preview, scenario);
        check("R9 changed destination is never staged", run.Moved == 0 && File.ReadAllText(target) == "new" && store.ListBatches().Count == 0);

        preview = await service.PreviewAsync(scenario);
        using (File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            run = await service.ExecuteAsync(preview, scenario);
        check("R9 blocked move restores previous destination", run is { Moved: 0, Failures.Count: 1 } &&
            File.ReadAllText(target) == "new" && File.ReadAllText(source) == "edited" && store.ListBatches().Count == 0);

        var id = Guid.NewGuid();
        var path = (await store.StageAsync(target, 3, "", id))!;
        var vm = new StagingViewModel(store);
        vm.Open();
        vm.ConfirmPurgeAsync = _ =>
        {
            File.Move(path, Path.Combine(root, "preserved"));
            File.WriteAllText(path, "new"); // 같은 내용이지만 다른 ID
            return Task.FromResult(true);
        };
        await vm.PurgeCommand.ExecuteAsync(vm.Batches.Single());
        check("R9 purge detects an identical replacement", ops.Calls == 0 && File.Exists(path));
        await vm.RestoreCommand.ExecuteAsync(vm.Batches.Single());
        check("R9 restore detects a replaced file after refresh", !File.Exists(target) && File.Exists(path));
        File.Delete(path);
        File.Move(Path.Combine(root, "preserved"), path);
        File.WriteAllText(path, "bad");
        await vm.RestoreCommand.ExecuteAsync(vm.Batches.Single());
        check("R9 restore checks the content even for the same ID", !File.Exists(target) && File.Exists(path));

        var partial = Put(root, "copy.txt.dfp-partial", "keep");
        using (File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { await new FileOperationService().MoveToPathAsync(source, Path.Combine(root, "copy.txt")); }
            catch (IOException) { }
        }
        check("R9 failed copy preserves an existing partial file", File.Exists(source) &&
            File.Exists(partial) && File.ReadAllText(partial) == "keep");
    }

    private static async Task Settings(string root, Action<string, bool> check)
    {
        var data = Path.Combine(root, "settings");
        var repo = new JsonScenarioRepository(data);
        var other = new JsonScenarioRepository(data);
        var first = Create(root, "one");
        var second = Create(root, "two");
        repo.Save([first, second]);
        using var staging = OrganizeChecks.Staging(root, "watch-staged");
        var service = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords(), staging);
        var journal = Path.Combine(root, "events.jsonl");
        using var watcher = new WatcherService(service, new OperationGate(), repo, journal);
        bool started = watcher.Start(second);
        bool revoked = false;
        var calls = new List<string>();
        var scheduler = new WindowsSchedulerService(cmd =>
        {
            if (cmd.StartsWith("/Create"))
            {
                calls.Add(cmd);
                if (calls.Count == 1) revoked = other.TryChange(second, second with { AllowAutoRun = false });
            }
            return true;
        }, () => "Filewitch.exe");
        var edit = new ScenarioEditViewModel(repo, watcher, scheduler);
        edit.Load(first);
        edit.ScheduleTime = "8:30";
        edit.IsMon = false;
        edit.SaveCommand.Execute(null);
        check("R10 no implicit schedule without weekdays", edit.HasValidationError && calls.Count == 0);
        edit.IsMon = true;
        edit.ScheduleTime = "25:90";
        edit.SaveCommand.Execute(null);
        check("R10 invalid time is rejected instead of defaulting to 09:00", edit.HasValidationError && calls.Count == 0);
        edit.ScheduleTime = "8:30";
        edit.SaveCommand.Execute(null);
        check("R10 normalized schedule matches persisted time and selected days", !edit.HasValidationError &&
            repo.GetById(first.Id) is { IsScheduled: true, ScheduleTime: "08:30" } && calls.Single().Contains("/D MON /ST 08:30"));
        check("R10 other scenario changes survive the second save", revoked && repo.GetById(second.Id)?.AllowAutoRun == false);
        check("R10 stale editor cannot restore an old permission", !repo.TryChange(second, second with { Name = "old" }));
        using (var lease = repo.TryBeginEdit(first.Id))
        {
            using var conflict = other.TryBeginEdit(first.Id);
            check("R10 only one writer can register the same scenario", lease is not null && conflict is null);
        }
        var file = Put(second.SourceFolder, "late.txt", "stay");
        for (int i = 0; i < 80 && !File.Exists(journal) && File.Exists(file); i++) await Task.Delay(75);
        check("R10 running watcher rechecks permissions saved by another client", started && File.Exists(file) && File.Exists(journal));
        var plan = await service.PreviewAsync(second);
        var result = await service.ExecuteAsync(plan, second, stillAllowed: () => false);
        check("R10 revoked permission before move stops execution", result.Moved == 0 && result.Failures.Count == 1 && File.Exists(file));
    }

    private static async Task History(string root, Action<string, bool> check)
    {
        var folder = Path.Combine(root, "history");
        var file = Path.Combine(folder, "organize-logs.json");
        var logs = new JsonOrganizeLogRepository(folder);
        using var store = OrganizeChecks.Staging(root, "history-stage");
        var service = new ClassifyService(logs, new MemoryClassifyRecords(), store);
        var scenario = Create(root, "undo");
        async Task Move(string name)
        {
            Put(scenario.SourceFolder, name, "data");
            await service.ExecuteAsync(await service.PreviewAsync(scenario), scenario);
        }
        await Move("first.txt");
        var gate = new OperationGate();
        var vm = new OrganizeLogViewModel(logs, gate) { ConfirmClearAsync = () => Task.FromResult(true) };
        using (var held = await gate.EnterAsync())
        {
            var job = vm.ClearLogCommand.ExecuteAsync(null);
            await Move("second.txt");
            held.Dispose();
            await job;
            check("R11 confirmation cannot clear unseen records", logs.GetAll().Count == 2 && vm.StatusText.Contains("변경"));
        }
        var id = logs.GetLastBatchId();
        var last = logs.GetAll().Single(e => e.BatchId == id);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await vm.ClearLogCommand.ExecuteAsync(null);
            check("R11 failed deletion is reported", vm.StatusText.Contains("삭제하지 못") && logs.GetAll().Count == 2);
            await vm.UndoLastCommand.ExecuteAsync(null);
            check("R11 failed preparation cannot move a file", File.Exists(last.TargetPath) && !File.Exists(last.SourcePath));
        }
        using (File.Open(last.TargetPath, FileMode.Open, FileAccess.Read, FileShare.None))
            logs.UndoBatch(id);
        var pending = logs.GetAll().Single(e => e.BatchId == id);
        check("R11 undo records the chosen destination before the move", pending.PendingRestorePath == last.SourcePath);
        // 이동 완료 직후 기록 정리 전에 프로세스가 종료된 상태를 만든다.
        File.Move(last.TargetPath, last.SourcePath);
        var reopened = new JsonOrganizeLogRepository(folder);
        check("R11 retry reconciles an already completed restore", reopened.UndoBatch(id) == (1, 0) &&
            reopened.GetLastBatchId() != id && File.ReadAllText(last.SourcePath) == "data");
        var first = logs.GetAll().Single();
        using (File.Open(first.TargetPath, FileMode.Open, FileAccess.Read, FileShare.None))
            logs.UndoBatch(first.BatchId);
        File.WriteAllText(first.SourcePath, "unrelated");
        var renamed = Path.Combine(scenario.SourceFolder, "first_1.txt");
        check("R11 retry preserves a new file occupying the planned location", logs.UndoBatch(first.BatchId) == (1, 0) &&
            File.ReadAllText(first.SourcePath) == "unrelated" && File.ReadAllText(renamed) == "data");
        await Move("third.txt");
        vm.Refresh();
        await vm.ClearLogCommand.ExecuteAsync(null);
        check("R11 unchanged confirmed records can be cleared", !File.Exists(file) && vm.StatusText.Contains("삭제되었습니다"));
    }
}
