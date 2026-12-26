using Starbright;
using System.IO;

static class PreflightChecks
{
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
        Console.WriteLine("PASS " + what);
    }

    static readonly Recipe Quick = new(Edition.Turbo, "", "", 896, 1152, 1, 6);

    static void Put(Installation paths, string file)
    {
        var target = Path.Combine(paths.Shared, file);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "fixture");
    }

    static void Runtime(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "python_embeded"));
        Directory.CreateDirectory(Path.Combine(root, "ComfyUI"));
        File.WriteAllText(Path.Combine(root, "python_embeded", "python.exe"), "fixture — not executable");
        File.WriteAllText(Path.Combine(root, "ComfyUI", "main.py"), "fixture");
    }

    const string GoodGpu = "596.35, RTX 4070 SUPER, GPU-11111111-1111-1111-1111-111111111111, 64, 12282";

    public static async Task Run()
    {
        var root = Path.GetFullPath(".work/preflight-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        // The catalog partition used by the preflight must cover the whole catalog.
        var parts = Preflight.BaseModelFiles.Concat(Preflight.AdapterFiles).Concat(Preflight.OptionalToolFiles).OrderBy(x => x).ToArray();
        Check(parts.SequenceEqual(ModelCatalog.Files.OrderBy(x => x)) && parts.Distinct().Count() == parts.Length,
            "Preflight file groups partition the model catalog");

        // Split roots, spaces in both paths, optional tools missing.
        string runtime = Path.Combine(root, "My portable engine");
        string models = Path.Combine(root, "My extra models");
        Runtime(runtime);
        Directory.CreateDirectory(models);
        var paths = new Installation(runtime, models);
        foreach (var file in new[] { "diffusion_models/" + ModelCatalog.Small, "loras/" + Recipe.TurboAdapter,
            "text_encoders/qwen_3_06b_base.safetensors", "vae/qwen_image_vae.safetensors" })
        {
            var target = Path.Combine(models, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, "fixture");
        }
        var gpu = new List<string> { GoodGpu };
        var result = await Preflight.Check(Quick, paths, _ => Task.FromResult(string.Join("\n", gpu)));
        Check(result.Runtime == PreflightState.Ready && result.BaseModels.State == PreflightState.Missing
            && result.Selected.State == PreflightState.Ready && result.Ready,
            "Quick sketch ready with split roots while other base models are missing");
        Check(result.OptionalTools.State == PreflightState.Optional && result.OptionalTools.Missing.Length == 2,
            "Missing optional tools reported as optional, not blocking");
        Check(Path.GetFullPath(paths.Resolve("vae/qwen_image_vae.safetensors")) == Path.Combine(models, "vae", "qwen_image_vae.safetensors"),
            "Custom model root wins over shared runtime models");
        Check(result.Affected.Any(w => w.Name == "Native 2K") && result.Affected.Any(w => w.Name == "High detail")
            && !result.Affected.Any(w => w.Name == "Quick sketch"),
            "Other affected workflows listed");
        Check(result.Summary.Contains("ready") && !result.Summary.Contains("missing") && !result.Summary.Contains(root),
            "Summary is short, honest and path-free");

        // Everything present.
        foreach (var file in ModelCatalog.Files) Put(paths, file);
        result = await Preflight.Check(Quick, paths, _ => Task.FromResult(GoodGpu));
        Check(result.Ready && result.BaseModels.State == PreflightState.Ready && result.Adapters.State == PreflightState.Ready
            && result.OptionalTools.State == PreflightState.Ready && result.Affected.Length == 0,
            "Complete installation passes every group");
        var report = result.Report;
        Check(report.Split('\n').Select(l => l.TrimEnd('\r')).All(l => l.Length == 0 ||
                l is "Starbright installation report" || l.StartsWith("App version: ") || l.StartsWith("Runtime files: ")
                || l.StartsWith("Base models: ") || l.StartsWith("Required adapters: ") || l.StartsWith("Optional tools: ")
                || l.StartsWith("Graphics: ") || l.StartsWith("Driver: ") || l.StartsWith("GPU memory in use: ")
                || l.StartsWith("Selected workflow: ") || l.StartsWith("Workflows needing files: ") || l == "Nodes: UNCHECKED"),
            "Clipboard report contains only allowlisted lines");
        Check(report.Contains("Runtime files: PASS") && report.Contains("Base models: PASS")
            && report.Contains("Required adapters: PASS") && report.Contains("Optional tools: PASS")
            && report.Contains("Graphics: READY") && report.Contains("Driver: 596.35")
            && report.Contains("GPU memory in use: 0-512 MiB") && report.Contains("Selected workflow: PASS")
            && report.Contains("Workflows needing files: none") && report.Contains("Nodes: UNCHECKED")
            && report.Contains("App version: " + Preflight.AppVersion),
            "Clipboard report status codes");

        // Missing runtime.
        Directory.Delete(Path.Combine(runtime, "python_embeded"), true);
        result = await Preflight.Check(Quick, paths, _ => Task.FromResult(GoodGpu));
        Check(result.Runtime == PreflightState.Missing && result.Selected.State == PreflightState.Missing && !result.Ready
            && result.Summary.Contains("runtime"), "Missing runtime blocks the selected workflow");

        // Unreadable folder settings.
        string bad = Path.Combine(root, "bad settings");
        Directory.CreateDirectory(bad);
        File.WriteAllText(Path.Combine(bad, "Starbright.paths.json"), "{\"ComfyFolder\":\"relative\"}");
        var loaded = Installation.Load(bad);
        Runtime(runtime);
        result = await Preflight.Check(Quick, loaded, _ => Task.FromResult(GoodGpu));
        Check(result.Runtime == PreflightState.Error && result.Report.Contains("Runtime files: ERROR")
            && result.Summary.Contains("settings"), "Unreadable folder settings reported as error");

        // Graphics parsing states.
        Check(Preflight.ParseGraphics("").State == PreflightState.Unknown
            && Preflight.ParseGraphics("not, a, gpu, row").State == PreflightState.Unknown
            && Preflight.ParseGraphics("596.35, RTX 2060, GPU-abc, 0, 6144").State == PreflightState.Unsupported,
            "Missing, malformed and unsupported graphics output are distinct");
        var two = Preflight.ParseGraphics("596.35, RTX 2060, GPU-abc, 0, 6144\n" + GoodGpu);
        Check(two.State == PreflightState.Ready && two.UsedMiB == 64, "2060 plus 4070 SUPER selects the 4070 SUPER");
        var twice = Preflight.ParseGraphics(GoodGpu + "\n596.35, RTX 4070 SUPER, GPU-22222222-2222-2222-2222-222222222222, 0, 12282");
        Check(twice.State == PreflightState.Unknown, "Two supported adapters are never resolved by guessing");
        Check(Preflight.ParseGraphics("596.35, RTX 4070 SUPER, GPU-x, 512, 12282").State == PreflightState.Ready
            && Preflight.ParseGraphics("596.35, RTX 4070 SUPER, GPU-x, 513, 12282").State == PreflightState.Busy,
            "Busy policy matches the engine 512 MiB cold limit");
        Check(Preflight.ParseGraphics("596.35, RTX 4070 SUPER, GPU-x, 1600, 12282").State == PreflightState.Busy
            && Preflight.MemoryBand(1600) == "513-2048 MiB" && Preflight.MemoryBand(null) == "unknown",
            "Coarse memory bands");

        // Timeout and contention through the injected query.
        result = await Preflight.Check(Quick, paths, _ => throw new TimeoutException("late"));
        Check(result.Graphics.State == PreflightState.Timeout && result.Report.Contains("Graphics: TIMEOUT")
            && result.Report.Contains("Driver: unknown"), "Timeout reported separately");
        result = await Preflight.Check(Quick, paths, _ => Task.FromResult("596.35, RTX 4070 SUPER, GPU-x, 3000, 12282"));
        Check(result.Graphics.State == PreflightState.Busy && result.Report.Contains("Graphics: BUSY")
            && result.Report.Contains("GPU memory in use: 2049-4096 MiB"), "Contention reported as busy");
        result = await Preflight.Check(Quick, paths, _ => Task.FromResult("596.35, RTX 4070 SUPER, GPU-x, 2048, 12282"));
        Check(result.Graphics.State == PreflightState.Busy && result.Report.Contains("GPU memory in use: 513-2048 MiB"),
            "Memory band upper edge");
        result = await Preflight.Check(Quick, paths, _ => throw new InvalidOperationException("SENTINEL-MESSAGE"));
        Check(result.Graphics.State == PreflightState.Unknown && !result.Report.Contains("SENTINEL", StringComparison.OrdinalIgnoreCase),
            "Exception messages never reach the report");

        // Sentinel strings in untrusted fields must never reach the report.
        const string Sentinel = "SENTINELSENTINEL";
        string dirtyRoot = Path.Combine(root, Sentinel + " folder");
        string dirtyRuntime = Path.Combine(dirtyRoot, Sentinel + " engine");
        Runtime(dirtyRuntime);
        var dirty = new Installation(dirtyRuntime, Path.Combine(dirtyRoot, Sentinel + " models"));
        Directory.CreateDirectory(Path.Combine(dirtyRoot, Sentinel + " models"));
        result = await Preflight.Check(Quick, dirty, _ =>
            Task.FromResult($"{Sentinel}.1, RTX 4070 SUPER {Sentinel}, GPU-{Sentinel}, 64, 12282"));
        var dirtyReport = result.Report;
        Check(result.Graphics.State == PreflightState.Ready && !dirtyReport.Contains(Sentinel, StringComparison.OrdinalIgnoreCase)
            && !dirtyReport.Contains("safetensors", StringComparison.OrdinalIgnoreCase)
            && !dirtyReport.Contains("sentinel folder", StringComparison.OrdinalIgnoreCase)
            && !dirtyReport.Contains(".exe", StringComparison.OrdinalIgnoreCase)
            && dirtyReport.Contains("Driver: unknown"),
            "Untrusted names, paths and filenames stay out of the report");

        // Read-only: no queue, gallery or settings writes and no Python launch.
        string gallery = Path.Combine(root, "untouched gallery");
        Directory.CreateDirectory(gallery);
        var stamp = File.GetLastWriteTimeUtc(Path.Combine(dirtyRuntime, "python_embeded", "python.exe"));
        await Preflight.Check(Quick, dirty, _ => Task.FromResult(GoodGpu));
        Check(Directory.GetFileSystemEntries(gallery).Length == 0
            && Directory.GetFiles(root, "queue.json", SearchOption.AllDirectories).Length == 0
            && !File.Exists(Path.Combine(dirtyRuntime, "Starbright.paths.json"))
            && File.GetLastWriteTimeUtc(Path.Combine(dirtyRuntime, "python_embeded", "python.exe")) == stamp,
            "Preflight writes nothing and never runs Python");

        Console.WriteLine("PASS installation preflight");
    }
}
