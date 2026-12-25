using System.IO;
using System.Text.Json;

namespace Starbright;

internal sealed record RunEntry(DateTime At, string Ticket, string Outcome, Job Settings, int Saved, string? LastFile);

internal sealed class JobLedger(string gallery)
{
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    private readonly string _path = Path.Combine(
        string.IsNullOrWhiteSpace(gallery) ? throw new ArgumentException("Gallery path is required.", "gallery") : gallery,
        "Studio", "runs.jsonl");

    public void Append(RunEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Settings is null) throw new ArgumentException("Settings are required.", nameof(entry));
        if (string.IsNullOrWhiteSpace(entry.Ticket)) throw new ArgumentException("Ticket is required.", nameof(entry));
        if (string.IsNullOrWhiteSpace(entry.Outcome)) throw new ArgumentException("Outcome is required.", nameof(entry));
        if (entry.Saved < 0) throw new ArgumentException("Saved cannot be negative.", nameof(entry));
        entry.Settings.Validate();
        var payload = JsonSerializer.SerializeToUtf8Bytes(entry, Options);
        lock (Sync)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using var stream = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            if (stream.Length > 0)
            {
                stream.Seek(-1, SeekOrigin.End);
                if (stream.ReadByte() != '\n') stream.WriteByte((byte)'\n');
            }
            stream.Seek(0, SeekOrigin.End);
            stream.Write(payload);
            stream.WriteByte((byte)'\n');
        }
    }

    public IEnumerable<RunEntry> Read(string search)
    {
        ArgumentNullException.ThrowIfNull(search);
        var key = search.Trim();
        var entries = new List<RunEntry>();
        lock (Sync)
        {
            if (!File.Exists(_path)) return entries;
            foreach (var line in File.ReadLines(_path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                RunEntry? entry;
                try { entry = JsonSerializer.Deserialize<RunEntry>(line, Options); }
                catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { continue; }
                if (entry is null || !IsValid(entry)) continue;
                if (Matches(entry, key)) entries.Add(entry);
            }
        }
        entries.Reverse();
        return entries;
    }

    private static bool IsValid(RunEntry entry)
    {
        if (entry.Settings is null || string.IsNullOrWhiteSpace(entry.Ticket) || string.IsNullOrWhiteSpace(entry.Outcome) || entry.Saved < 0) return false;
        try { entry.Settings.Validate(); return true; }
        catch (ArgumentException) { return false; }
    }

    private static bool Matches(RunEntry entry, string key)
    {
        if (key.Length == 0) return true;
        var job = entry.Settings;
        var parent = job.Parent is null ? null : Path.GetFileName(job.Parent);
        var recipe = job.Recipe;
        return Has(entry.Outcome, key) || Has(entry.Ticket, key) || Has(recipe.Prompt, key)
            || Has(recipe.Model.ToString(), key) || Has(ModelCatalog.Get(recipe.Model).Name,key) || Has(parent, key) ||
            Has(entry.LastFile,key) || Enumerable.Range(0,job.Count).Any(i=>Has((recipe.Seed+i).ToString(),key));
    }

    private static bool Has(string? value, string key) =>
        value is not null && value.Contains(key, StringComparison.OrdinalIgnoreCase);
}
