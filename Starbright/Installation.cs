using System.IO;
using System.Text.Json;

namespace Starbright;

// Executable locations belong to this installation. Opening or restoring a
// Gallery must never choose which Python executable Starbright runs.
internal sealed record Installation(string? ComfyFolder = null, string? ModelsFolder = null)
{
    const string FileName = "Starbright.paths.json";
    internal string? Error { get; private init; }
    internal string Root => ComfyFolder ??
        (Environment.GetEnvironmentVariable("STARBRIGHT_COMFY_ROOT") is string path && Path.IsPathFullyQualified(path)
            ? path : Path.Combine(AppContext.BaseDirectory, "ComfyUI_windows_portable"));
    internal string Shared => Path.Combine(Root, "ComfyUI", "models");
    internal string ModelRoot => ModelsFolder ?? (Directory.Exists(Adjacent) ? Adjacent : Shared);
    static string Adjacent => Path.Combine(AppContext.BaseDirectory, "Models");

    internal string Resolve(string name)
    {
        string primary = Path.Combine(ModelRoot, name);
        string shared = Path.Combine(Shared, name);
        return !File.Exists(primary) && File.Exists(shared) ? shared : primary;
    }

    internal static bool HasRuntime(string path) =>
        File.Exists(Path.Combine(path, "python_embeded", "python.exe")) &&
        File.Exists(Path.Combine(path, "ComfyUI", "main.py"));

    internal string? Problem => Error ?? (HasRuntime(Root) ? null :
        "ComfyUI portable needs python_embeded\\python.exe and ComfyUI\\main.py. Choose the containing folder in Settings → Shared models.");

    static string? Normalize(string? path)
    {
        if (path == null) return null;
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Choose an absolute folder path.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    internal static Installation Load(string directory)
    {
        try
        {
            var json = File.ReadAllText(Path.Combine(directory, FileName));
            var saved = JsonSerializer.Deserialize<Installation>(json,new JsonSerializerOptions { PropertyNameCaseInsensitive=true }) ?? throw new JsonException();
            if(saved.ComfyFolder==null && saved.ModelsFolder==null)throw new JsonException();
            return new(Normalize(saved.ComfyFolder), Normalize(saved.ModelsFolder));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            return new() { Error = $"Couldn’t read {FileName}. Check access or reset folders in Settings → Shared models." };
        }
    }

    internal Installation Save(string directory)
    {
        var next = new Installation(Normalize(ComfyFolder), Normalize(ModelsFolder));
        if (next.ComfyFolder != null && !HasRuntime(next.ComfyFolder))
            throw new ArgumentException("Choose the portable folder containing python_embeded\\python.exe and ComfyUI\\main.py.");
        if (next.ModelsFolder != null && !Directory.Exists(next.ModelsFolder))
            throw new ArgumentException("Choose an existing folder containing the model subfolders.");
        var file = Path.Combine(directory, FileName);
        if (next.ComfyFolder==null && next.ModelsFolder==null) File.Delete(file);
        else
        {
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(next));
                File.Move(temp, file, true);
            }
            finally { File.Delete(temp); }
        }
        return next;
    }
}
