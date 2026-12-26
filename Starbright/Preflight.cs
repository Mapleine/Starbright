using System.IO;
using System.Text;

namespace Starbright;

enum PreflightState { Ready, Missing, Error, Optional, Busy, Unsupported, Unknown, Timeout, Unchecked }

sealed record CategoryCheck(PreflightState State, string[] Missing);

sealed record GraphicsReport(PreflightState State, string? DriverVersion, int? UsedMiB, int? TotalMiB, string Detail)
{
    internal string MemoryBand => Preflight.MemoryBand(UsedMiB);
    internal string Row => State switch
    {
        PreflightState.Ready or PreflightState.Busy => Detail,
        PreflightState.Unsupported => "No NVIDIA RTX 4070 SUPER found. " + Detail,
        PreflightState.Timeout => "nvidia-smi did not answer in time. " + Detail,
        _ => "Graphics card not confirmed. " + Detail
    };
}

sealed record WorkflowCheck(string Name, string[] Missing);

// Read-only installation preflight. It never starts the engine, Python, a queue
// job or a settings change, and its clipboard report is built only from fixed
// labels and status codes — never paths, names, raw process output or messages.
sealed record PreflightResult(
    PreflightState Runtime, string RuntimeDetail,
    CategoryCheck BaseModels, CategoryCheck Adapters, CategoryCheck OptionalTools,
    GraphicsReport Graphics, CategoryCheck Selected, WorkflowCheck[] Affected,
    string Details)
{
    public bool Ready => Runtime == PreflightState.Ready && Selected.State == PreflightState.Ready;
    internal int MissingSelected => Selected.Missing.Length;

    public string Summary => Runtime switch
    {
        PreflightState.Error => "The saved folder settings could not be read. Check the details below, or open Shared models and reset folders.",
        PreflightState.Missing => "The ComfyUI runtime is not ready. Choose the portable folder that contains python_embeded and ComfyUI in Shared models.",
        _ when Selected.State == PreflightState.Missing =>
            $"The selected workflow is missing {Selected.Missing.Length} file{(Selected.Missing.Length == 1 ? "" : "s")}. See the workflows below.",
        _ when Graphics.State == PreflightState.Busy => "The selected workflow is ready. The graphics card is busy right now, so wait before generating.",
        _ when Graphics.State != PreflightState.Ready => "The selected workflow is ready. The graphics card could not be confirmed — see Graphics below.",
        _ => "Everything needed for the selected workflow is ready."
    };

    public string Report
    {
        get
        {
            var b = new StringBuilder();
            b.AppendLine("Starbright installation report");
            b.AppendLine("App version: " + Preflight.AppVersion);
            b.AppendLine("Runtime files: " + Preflight.Code(Runtime));
            b.AppendLine("Base models: " + Preflight.Code(BaseModels.State));
            b.AppendLine("Required adapters: " + Preflight.Code(Adapters.State));
            b.AppendLine("Optional tools: " + Preflight.Code(OptionalTools.State));
            b.AppendLine("Graphics: " + Preflight.GraphicsCode(Graphics.State));
            b.AppendLine("Driver: " + (Graphics.State is PreflightState.Ready or PreflightState.Busy ? Graphics.DriverVersion ?? "unknown" : "unknown"));
            b.AppendLine("GPU memory in use: " + Graphics.MemoryBand);
            b.AppendLine("Selected workflow: " + (Selected.State == PreflightState.Ready ? "PASS" : "MISSING " + Selected.Missing.Length));
            b.AppendLine("Workflows needing files: " + (Affected.Length == 0 ? "none" : string.Join(", ", Affected.Select(w => w.Name))));
            b.AppendLine("Nodes: UNCHECKED");
            return b.ToString();
        }
    }
}

static class Preflight
{
    internal static readonly string[] BaseModelFiles =
    [
        "diffusion_models/" + ModelCatalog.Small, "diffusion_models/" + ModelCatalog.Big,
        "text_encoders/qwen_3_06b_base.safetensors", "text_encoders/qwen35_4b.safetensors",
        "vae/qwen_image_vae.safetensors"
    ];
    internal static readonly string[] AdapterFiles =
    [
        "loras/" + Recipe.TurboAdapter, "loras/" + ModelCatalog.Role,
        "loras/" + Recipe.Native2KFile, "loras/" + Recipe.Native2K38File
    ];
    internal static readonly string[] OptionalToolFiles =
    [
        "background_removal/birefnet.safetensors", "upscale_models/" + Engine.Upscaler
    ];
    internal static readonly string RuntimeFile1 = Path.Combine("python_embeded", "python.exe");
    internal static readonly string RuntimeFile2 = Path.Combine("ComfyUI", "main.py");

    internal static readonly (string Name, Recipe Recipe)[] Workflows = CreateWorkflows();
    static (string, Recipe)[] CreateWorkflows()
    {
        static Recipe R(Edition e, Mode m = Mode.Text, GuideOptions? g = null, int w = 896, int h = 1152) =>
            new(e, "", "", w, h, 1, Recipe.DefaultSteps(e), m, .55, 1, null, false, g);
        return
        [
            ("Quick sketch", R(Edition.Turbo)),
            ("Balanced", R(Edition.Standard)),
            ("High detail", R(Edition.Large)),
            ("Character reference", R(Edition.Standard, Mode.Reference, new GuideOptions())),
            ("Direct reference", R(Edition.Large, Mode.Reference, new GuideOptions { Direct = true })),
            ("Pose guide", R(Edition.Large, Mode.Pose, new GuideOptions())),
            ("Native 2K", R(Edition.Turbo, w: 2560, h: 1408)),
            ("Polish", R(Edition.Turbo, Mode.Inpaint))
        ];
    }

    internal static string AppVersion => typeof(Preflight).Assembly.GetName().Version?.ToString(3) ?? "unknown";

    internal static string Code(PreflightState state) => state switch
    {
        PreflightState.Ready => "PASS",
        PreflightState.Missing => "MISSING",
        PreflightState.Error => "ERROR",
        PreflightState.Optional => "OPTIONAL MISSING",
        PreflightState.Busy => "BUSY",
        PreflightState.Unsupported => "UNSUPPORTED",
        PreflightState.Timeout => "TIMEOUT",
        PreflightState.Unchecked => "UNCHECKED",
        _ => "UNKNOWN"
    };

    internal static string GraphicsCode(PreflightState state) => state switch
    {
        PreflightState.Ready => "READY",
        PreflightState.Busy => "BUSY",
        PreflightState.Unsupported => "UNSUPPORTED",
        PreflightState.Timeout => "TIMEOUT",
        _ => "UNKNOWN"
    };

    internal static string MemoryBand(int? used) => used is null ? "unknown"
        : used <= Engine.ColdLimit ? "0-512 MiB"
        : used <= 2048 ? "513-2048 MiB"
        : used <= 4096 ? "2049-4096 MiB" : "over 4096 MiB";

    static string Driver(string raw) =>
        System.Text.RegularExpressions.Regex.IsMatch(raw, @"^[0-9]+(\.[0-9]+){1,3}$") ? raw : "unknown";

    // Parses `--query-gpu=driver_version,name,uuid,memory.used,memory.total --format=csv,noheader,nounits`.
    // Only a single RTX 4070 SUPER row is accepted; ambiguity is never resolved by picking another device.
    internal static GraphicsReport ParseGraphics(string output)
    {
        bool sawDevice = false;
        var matches = new List<(string Driver, int Used, int Total)>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var f = line.Split(',', StringSplitOptions.TrimEntries);
            if (f.Length != 5 || f[1].Length == 0 || !f[2].StartsWith("GPU-")
                || !int.TryParse(f[3], out int used) || !int.TryParse(f[4], out int total) || used < 0 || total <= 0)
                continue;
            sawDevice = true;
            if (f[1].Contains(Engine.Gpu)) matches.Add((f[0], used, total));
        }
        if (matches.Count == 0)
            return sawDevice
                ? new(PreflightState.Unsupported, null, null, null, "Only the RTX 4070 SUPER is supported.")
                : new(PreflightState.Unknown, null, null, null, "nvidia-smi returned no readable graphics card rows.");
        if (matches.Count > 1)
            return new(PreflightState.Unknown, null, null, null, "More than one RTX 4070 SUPER was reported; close other tools and retry.");
        var m = matches[0];
        bool busy = m.Used > Engine.ColdLimit;
        return new(busy ? PreflightState.Busy : PreflightState.Ready, Driver(m.Driver), m.Used, m.Total,
            $"RTX 4070 SUPER · driver {Driver(m.Driver)} · {m.Used:N0} MiB in use of {m.Total:N0} MiB"
            + (busy ? " · busy (limit 512 MiB to start)" : ""));
    }

    static CategoryCheck Scan(string[] files, Installation paths, bool optional)
    {
        var missing = files.Where(f => !File.Exists(paths.Resolve(f))).ToArray();
        var state = missing.Length == 0 ? PreflightState.Ready
            : optional ? PreflightState.Optional : PreflightState.Missing;
        return new(state, missing);
    }

    internal static async Task<PreflightResult> Check(Recipe selected, Installation paths,
        Func<CancellationToken, Task<string>>? queryGpu = null, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        PreflightState runtime = paths.Error != null ? PreflightState.Error
            : Installation.HasRuntime(paths.Root) ? PreflightState.Ready : PreflightState.Missing;
        string runtimeDetail = paths.Error ?? (runtime == PreflightState.Ready
            ? "Runtime files found."
            : "Needs python_embeded\\python.exe and ComfyUI\\main.py in the ComfyUI folder.");

        var baseModels = Scan(BaseModelFiles, paths, false);
        var adapters = Scan(AdapterFiles, paths, false);
        var optionalTools = Scan(OptionalToolFiles, paths, true);
        var selectedMissing = ModelCatalog.Missing(selected, paths);
        var selectedState = runtime != PreflightState.Ready || selectedMissing.Length > 0
            ? PreflightState.Missing : PreflightState.Ready;
        var affected = Workflows.Select(w => new WorkflowCheck(w.Name, ModelCatalog.Missing(w.Recipe, paths)))
            .Where(w => w.Missing.Length > 0).ToArray();

        GraphicsReport graphics;
        queryGpu ??= Engine.GpuSnapshot;
        try
        {
            graphics = ParseGraphics(await queryGpu(cancel));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (TimeoutException)
        {
            graphics = new(PreflightState.Timeout, null, null, null, "The NVIDIA utility did not respond within 12 seconds.");
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            graphics = new(PreflightState.Unknown, null, null, null, e.Message);
        }

        var details = new StringBuilder();
        details.AppendLine("Runtime · " + runtimeDetail);
        if (paths.Error == null) details.AppendLine("ComfyUI folder · " + paths.Root);
        details.AppendLine("Base models missing · " + Names(baseModels.Missing));
        details.AppendLine("Required adapters missing · " + Names(adapters.Missing));
        details.AppendLine("Optional tools missing · " + Names(optionalTools.Missing));
        details.AppendLine("Selected workflow missing · " + Names(selectedMissing));
        details.Append("Graphics · " + graphics.Detail);

        return new(runtime, runtimeDetail, baseModels, adapters, optionalTools, graphics,
            new(selectedState, selectedMissing), affected, details.ToString().TrimEnd());
    }

    static string Names(string[] files) => files.Length == 0 ? "none" : string.Join(", ", files.Select(Path.GetFileName));
}
