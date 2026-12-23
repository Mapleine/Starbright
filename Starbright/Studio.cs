using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Ink;
using System.Windows.Media.Imaging;

namespace Starbright;

enum Retention { Open, Idle, Immediate }
record Preferences(Retention Keep = Retention.Open, int Minutes = 10);
record Job(Recipe Recipe, int Count = 1, bool RandomSeed = false, string? Source = null,
    string? Ink = null, string? Parent = null, string? Grid = null, string? Cell = null, string? Label = null)
{
    public void Validate()
    {
        Recipe.Validate();
        if (Count is < 1 or > Engine.MaxBatch || Recipe.Seed > long.MaxValue - Count + 1)
            throw new ArgumentException("Check the batch and starting seed.");
        if ((Recipe.Mode != Mode.Text) != (Source != null) || (Recipe.Mode == Mode.Inpaint) != (Ink != null))
            throw new ArgumentException("This recipe needs its matching reference or mask.");
    }
}
record Mark(bool Favorite = false, int Rating = 0, string Collection = "");
record Tag(string Group, string Japanese, string English, bool Favorite = false)
{
    public override string ToString() => $"{(Favorite ? "★ " : "")}{Japanese}   ·   {English}";
}
class Library
{
    public Preferences Settings { get; set; } = new();
    public Dictionary<string, Job> Styles { get; set; } = new();
    public Dictionary<string, Job> Characters { get; set; } = new();
    public Dictionary<string, Mark> Marks { get; set; } = new();
    public List<Tag> Tags { get; set; } = [];
}
sealed class Studio(string gallery)
{
    string Store => Path.Combine(gallery, "Studio");
    string Index => Path.Combine(Store, "library.json");
    public Library Book { get; private set; } = new();
    bool loaded;
    public void Load()
    {
        loaded = false;
        if (File.Exists(Index))
        {
            var b = JsonSerializer.Deserialize<Library>(File.ReadAllText(Index));
            if (b?.Settings == null || b.Tags == null || b.Marks == null || b.Styles == null || b.Characters == null ||
                !Enum.IsDefined(b.Settings.Keep) || b.Settings.Minutes is < 1 or > 1440)
                throw new InvalidDataException("Invalid library.");
            if (b.Tags.Any(t=>t == null || t.Group==null || t.English==null || t.Japanese==null)
                || b.Marks.Values.Any(m=>m==null || m.Rating is <0 or >5))
                throw new InvalidDataException("Invalid tags or ratings.");
            foreach (var job in b.Characters.Values.Concat(b.Styles.Values)) job.Validate();
            Book = b;
        }
        else
        {
            using var stream = typeof(Studio).Assembly.GetManifestResourceStream("Starbright.Tags.tsv")!;
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is string row)
            {
                var fields = row.Split('\t');
                if (fields.Length == 3) Book.Tags.Add(new(fields[0], fields[1], fields[2]));
            }
        }
        loaded = true;
    }
    public void Save()
    {
        if (!loaded) throw new InvalidDataException("Library unavailable. Check Gallery/Studio/library.json before saving.");
        Directory.CreateDirectory(Store);
        File.WriteAllText(Index + ".new", JsonSerializer.Serialize(Book, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(Index + ".new", Index, true);
    }

    // Content-addressed snapshots keep presets, edits and history independent of the original file.
    string Asset(string id)
    {
        if (!Regex.IsMatch(id, @"\A[A-F0-9]{64}\.(png|isf)\z")) throw new InvalidDataException("Invalid input ID.");
        return Path.Combine(Store, id);
    }
    public string Put(byte[] bytes, string suffix = ".png")
    {
        Directory.CreateDirectory(Store);
        var key = Convert.ToHexString(SHA256.HashData(bytes)) + suffix;
        string path = Asset(key);
        if (!File.Exists(path))
        {
            File.WriteAllBytes(path + ".new", bytes);
            File.Move(path + ".new", path);
        }
        return key;
    }
    public string Put(StrokeCollection ink)
    {
        using var data = new MemoryStream();
        ink.Save(data);
        return Put(data.ToArray(), ".isf");
    }
    public BitmapSource Read(string key, int width = 0) => Imaging.Read(Asset(key), width);
    public StrokeCollection Strokes(string key) => new(new MemoryStream(File.ReadAllBytes(Asset(key))));
    public (byte[]? Image, byte[]? Mask) Prepare(Job job)
    {
        job.Validate();
        var r = job.Recipe;
        if (job.Source == null) return (null, null);
        var src = Read(job.Source);
        int inset = r.Mode == Mode.Extend ? 256 : 0;
        return (Imaging.Encode(r.Mode == Mode.Reference ? src : Imaging.Fit(src, r.Width-inset, r.Height-inset)),
            job.Ink == null ? null : Imaging.Mask(Strokes(job.Ink), r.Width, r.Height));
    }

    public static string Expand(string prompt, long seed)
    {
        var random = new Random(unchecked((int)(seed ^ (seed >> 32))));
        return Regex.Replace(prompt, @"\{([^{}|]+\|[^{}]+)\}", match =>
        {
            var values = match.Groups[1].Value.Split('|');
            return values[random.Next(values.Length)].Trim();
        });
    }
}

