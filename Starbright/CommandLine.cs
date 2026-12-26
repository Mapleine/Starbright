using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starbright;

static class CommandLine
{
    internal record Request(string Prompt, Edition Model = Edition.Turbo, int Width = 1024, int Height = 1024,
        long? Seed = null, int? Steps = null, string Negative = Recipe.Avoid, int Count = 1, Mode Mode = Mode.Text,
        string? Input = null, double Strength = .55, double Lora = 1, double? Guidance = null, bool Alternate = false,
        string? PoseInput = null, GuideOptions? Guide = null);
    static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    static async Task<object> Execute(string action,string path,string gallery,bool available)
    {
        if (action=="catalog")return new {version=ModelCatalog.Version,profiles=ModelCatalog.All};
        var paths=Installation.Load(AppContext.BaseDirectory);
        if (action=="inventory")
        {
            if(paths.Error!=null)throw new InvalidDataException(paths.Error);
            return ModelCatalog.Files.Select(paths.Resolve).Select(file=>new {file, installed=File.Exists(file)});
        }
        if (action=="inspect")
        {
            var p=PrintStore.Read(path);
            p.Recipe.Validate();
            return p;
        }
        if(action!="render") throw new ArgumentException("Expected inventory, catalog, inspect or render.");
        if(!available) throw new InvalidOperationException("Starbright is already open. Close it before using CLI generation.");
        var requests=JsonSerializer.Deserialize<Request[]>(File.ReadAllText(path),Options)!;
        if(requests.Length is <1 or >128) throw new ArgumentException("Supply 1–128 requests.");
        var store=new Studio(gallery);
        var jobs=new List<Job>();
        foreach(var q in requests)
        {
            var r=new Recipe(q.Model,q.Prompt,q.Negative,q.Width,q.Height,q.Seed??Random.Shared.NextInt64(1,10000000000),
                q.Steps??Recipe.DefaultSteps(q.Model),q.Mode,q.Strength,q.Lora,q.Guidance,q.Alternate,q.Guide);
            r.Validate();
            ModelCatalog.Check(r,paths);
            if(q.Mode==Mode.Inpaint) throw new ArgumentException("Use the interactive mask editor for inpainting.");
            string? id=null,parent=null;
            if(q.Input!=null)
            {
                var full=Path.GetFullPath(q.Input);
                id=store.Put(Imaging.Encode(Imaging.Read(full)));
                var relative=Path.GetRelativePath(gallery,full);
                if(!Path.IsPathRooted(relative) && !relative.StartsWith(".."))parent=relative;
            }
            string? pose=q.PoseInput==null?null:store.Put(Imaging.Encode(Imaging.Read(Path.GetFullPath(q.PoseInput))));
            var j=new Job(r,q.Count,q.Seed==null,id,Parent:parent,PoseSource:pose);
            j.Validate();
            jobs.Add(j);
        }
        var output=new List<Print>();
        await using var engine=new Engine(gallery,paths);
        foreach(var job in jobs)
        {
            var (image,mask)=store.Prepare(job);
            var pose=store.PreparePose(job);
            await Task.Run(()=>engine.Run(job.Recipe,job.Count,image,mask,_=>{},output.Add,default,settings:job,pose:pose));
        }
        return new {gallery,images=output};
    }
    public static async Task<int> Run(string[] args,bool available)
    {
        if(args.Length!=3) return 2;
        try
        {
            using var file=new FileStream(args[2],FileMode.CreateNew,FileAccess.Write,FileShare.Read);
            object report;
            int code=0;
            try { report=await Execute(args[0],args[1],Path.Combine(AppContext.BaseDirectory,"Gallery"),available); }
            catch(Exception e) { report=new {error=e.Message};code=1; }
            await JsonSerializer.SerializeAsync(file,report,Options);
            return code;
        }
        catch(Exception) { return 2; }
    }
}
