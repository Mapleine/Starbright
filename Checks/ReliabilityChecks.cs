using Starbright;
using System.IO;
using System.Text;
using System.Text.Json;

internal static class ReliabilityChecks
{
    static void Check(bool result, string label)
    {
        if(!result)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }

    static bool Rejects<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch(T) { return true; }
    }

    public static void Run(string root)
    {
        Directory.CreateDirectory(root);
        string runtime=Path.Combine(root,"portable");
        string models=Path.Combine(root,"custom models");
        Directory.CreateDirectory(models);
        Directory.CreateDirectory(Path.Combine(runtime,"ComfyUI","models"));
        var paths=new Installation(runtime,models);
        Check(Rejects<ArgumentException>(()=>paths.Save(root)) &&
            Rejects<ArgumentException>(()=>new Installation(null,"relative").Save(root)),
            "Missing runtime and relative settings rejected");
        Directory.CreateDirectory(Path.Combine(runtime,"python_embeded"));
        File.WriteAllText(Path.Combine(runtime,"python_embeded","python.exe"),"test only");
        File.WriteAllText(Path.Combine(runtime,"ComfyUI","main.py"),"test only");
        paths.Save(root);
        Check(Installation.Load(root)==paths && paths.Problem==null,"Portable paths round trip");
        var r=new Recipe(Edition.Turbo,"A garden","",768,768,1,6);
        foreach(var file in ModelCatalog.Required(r))
        {
            var path=Path.Combine(paths.Shared,file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,"fixture");
        }
        Check(ModelCatalog.Missing(r,paths).Length==0 && ModelCatalog.Missing(r with {Width=2560,Height=1408},paths)
            .SequenceEqual(new[]{"loras/"+Recipe.Native2KFile}),"Quick sketch works without optional weights");
        string model=ModelCatalog.Required(r).First();
        var local=Path.Combine(models,model);
        Directory.CreateDirectory(Path.GetDirectoryName(local)!);
        File.WriteAllText(local,"fixture");
        Check(paths.Resolve(model)==local && paths.Resolve(ModelCatalog.Required(r).Last()).StartsWith(paths.Shared),
            "Custom model wins with per-file shared fallback");
        var config=Path.Combine(root,"Starbright.paths.json");
        File.WriteAllText(config,"{\"ComfyFolder\":\"relative\"}");
        Check(Installation.Load(root).Error!=null && File.Exists(config),"Invalid path blocks generation without overwriting settings");
        new Installation().Save(root);
        Check(Installation.Load(root)==new Installation() && !File.Exists(config),"Automatic mode restored");
        Engine.EnsureExclusive([42,90],[42],90);
        Check(Rejects<InvalidOperationException>(()=>Engine.EnsureExclusive([42,90,100],[42],90)),
            "New external GPU process rejected while startup and worker PIDs are allowed");

        string input=Path.Combine(root,"render.png");
        var p=new Print(r,Path.Combine("Batch-01","test.png"),1,DateTime.Now);
        string target=Path.Combine(root,p.File);
        File.WriteAllText(input,"truncated");
        Check(Rejects<EndOfStreamException>(()=>PrintStore.Save(input,root,p)) &&
            !Directory.EnumerateFiles(root,"*.tmp",SearchOption.AllDirectories).Any(),"Failed PNG leaves no partial file");
        File.Copy("Starbright/Art/Library.png",input,true);
        using(var held=File.Open(input,FileMode.Open,FileAccess.Read,FileShare.Read))
            PrintStore.Save(input,root,p);
        Check(File.Exists(input) && PrintStore.Find(root,p.File)==p &&
            PrintStore.Find(root,@"..\test.png")==null && PrintStore.Find(root,Path.GetFullPath(target))==null,
            "Locked engine output still commits exactly one Gallery picture");
        Check(Rejects<IOException>(()=>PrintStore.Save(input,root,p with { Seconds=10 })) &&
            PrintStore.Find(root,p.File)==p,"A target collision never replaces artwork");
        using(var file=File.OpenWrite(target)){file.Position=42;file.WriteByte(0);}
        Check(PrintStore.Find(root,p.File)==null && !PrintStore.Records(root).Any(),"Bad embedded CRC isolated");

        var repair=r with {Mode=Mode.Inpaint,Width=2560,Height=1408,Crop=new(0,0,768,768)};
        repair.Validate();
        var remix=repair.ForRemix();
        Check(remix.Crop==null && remix.Graph().ContainsKey("20") &&
            Rejects<ArgumentException>(()=>new CropOptions(int.MaxValue-63,0,768,768).Validate(2560,1408)),
            "Repairs can become full-frame variations and oversized crops are rejected");

        var ledger=new JobLedger(root);
        var job=new Job(r,Ticket:Guid.NewGuid().ToString("N"));
        var entry=new RunEntry(DateTime.Now,job.Ticket!,"First",job,1,null);
        var log=Path.Combine(root,"Studio","runs.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        string Line(string outcome)=>JsonSerializer.Serialize(entry with {Outcome=outcome},
            new JsonSerializerOptions {Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        string longValue=string.Concat(Enumerable.Repeat("星空✨",20000));
        File.WriteAllText(log,Line("First")+"\r\n"+Line(longValue)+"\n{bad}\n"+Line("Last"),new UTF8Encoding(true));
        Check(ledger.Read("").Select(e=>e.Outcome).SequenceEqual(new[]{"Last",longValue,"First"}) &&
            ledger.Read("星空").Single().Outcome==longValue,"Reverse ledger spans UTF-8 blocks, BOM, CRLF, broken lines and no final newline");
        using var cursor=ledger.Read("").GetEnumerator();
        bool first=cursor.MoveNext();
        ledger.Append(entry with {Outcome="New"});
        Check(first && cursor.MoveNext() && cursor.Current.Outcome==longValue && ledger.Read("").First().Outcome=="New",
            "Appending while reading keeps a stable page");
    }
}
