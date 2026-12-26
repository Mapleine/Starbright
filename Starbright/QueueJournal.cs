using System.IO;
using System.Text.Json;

namespace Starbright;

internal sealed class QueueJournal(string gallery) : IQueueStore
{
    private const int Version = 1;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private string StudioDirectory => Path.Combine(gallery, "Studio");
    private string SnapshotPath => Path.Combine(StudioDirectory, "queue.json");

    public void Save(Job? current, int completed, IReadOnlyList<Job> pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        var snapshot = new Snapshot(Version, completed, current, pending.ToList());
        ValidateSnapshot(snapshot);
        Directory.CreateDirectory(StudioDirectory);
        var tempPath = Path.Combine(StudioDirectory, $"queue.{Guid.NewGuid():N}.tmp");
        var created = false;
        var moved = false;
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                created = true;
                JsonSerializer.Serialize(stream, snapshot, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            // The replace can lose a transient race with an external reader
            // (indexer or scanner) holding the old snapshot open. Retry briefly.
            for (int attempt = 1; ; attempt++)
            {
                try { File.Move(tempPath, SnapshotPath, overwrite: true); moved = true; break; }
                catch (Exception e) when (attempt < 5 && (e is IOException or UnauthorizedAccessException))
                {
                    Thread.Sleep(20 * attempt);
                }
            }
        }
        finally
        {
            if (created && !moved)
            {
                try { File.Delete(tempPath); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public List<Job> Load()
    {
        var path = SnapshotPath;
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        Snapshot snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<Snapshot>(bytes, JsonOptions) ?? throw new InvalidDataException("Queue snapshot is empty.");
            ValidateSnapshot(snapshot);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
        {
            Quarantine(path);
            throw new InvalidDataException("Saved queue unreadable. A copy is in Studio/queue.corrupt-…", ex);
        }
        var pending = snapshot.Pending!.ToList();
        var active = snapshot.Current;
        if (active is null || snapshot.Completed == active.Count) return pending;
        var ticket = active.Ticket;
        var seeds = PrintStore.Records(gallery).Where(p => p.Settings?.Ticket == ticket).Select(p => p.Recipe.Seed).ToHashSet();
        var start = active.Recipe.Seed;
        var saved = snapshot.Completed;
        while (saved < active.Count && seeds.Contains(start + saved)) saved++;
        if (saved < active.Count) pending.Insert(0, Tail(active,saved));
        return pending;
    }
    internal static Job Tail(Job job,int done) => job with {
        Count=job.Count-done, BatchOffset=job.BatchOffset+done, Recipe=job.Recipe with {Seed=job.Recipe.Seed+done}
    };

    private static void ValidateSnapshot(Snapshot snapshot)
    {
        if (snapshot.Version != Version) throw new InvalidDataException("Unsupported queue snapshot version.");
        if (snapshot.Completed < 0 || snapshot.Completed > (snapshot.Current?.Count ?? 0))
            throw new InvalidDataException("Invalid completed count.");
        // The resumed tail can occupy an additional slot until the next dispatch.
        if (snapshot.Pending is null || snapshot.Pending.Count > (snapshot.Current == null ? 129 : 128))
            throw new InvalidDataException("Invalid pending queue.");
        ValidateQueue(snapshot.Current, snapshot.Pending);
    }

    private static void ValidateQueue(Job? current, IReadOnlyList<Job> jobs)
    {
        var tickets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (current is not null) Add(current);
        foreach (var job in jobs) Add(job);
        void Add(Job? job)
        {
            if (job is null) throw new InvalidDataException("Queue contains a null job.");
            job.Validate();
            if (job.Ticket is null || !Guid.TryParseExact(job.Ticket, "N", out _)) throw new InvalidDataException("Job ticket must be Guid N.");
            if (!tickets.Add(job.Ticket)) throw new InvalidDataException("Duplicate job ticket.");
        }
    }

    private static void Quarantine(string path) =>
        File.Move(path, Path.Combine(Path.GetDirectoryName(path)!, $"queue.corrupt-{Guid.NewGuid():N}.json"));

    private sealed record Snapshot(int Version, int Completed, Job? Current, List<Job>? Pending);
}
