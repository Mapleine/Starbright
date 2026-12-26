using Starbright;
using System.IO;
using System.Text.Json;

static class StudioChecks
{
    static void Check(bool ok, string what)
    {
        if(!ok) throw new Exception(what);
        Console.WriteLine("PASS "+what);
    }
    public static async Task Run(bool gpu)
    {
        var path=Path.GetFullPath(".work/check04-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        var studio=new Studio(path);
        var art=File.ReadAllBytes("Starbright/Art/Library.png");
        var id=studio.Put(art);
        var r=new Recipe(Edition.Turbo,Recipe.Example,Recipe.Avoid,896,1152,420,6,Mode.Reference);
        var job=new Job(r,5,true,id,PoseSource:id,Ticket:Guid.NewGuid().ToString("N"));
        var waiting=Enumerable.Range(0,128).Select(i=>job with {Ticket=Guid.NewGuid().ToString("N")}).ToList();
        var journal=new QueueJournal(path);
        journal.Save(job,2,waiting);
        var recovered=journal.Load();
        Check(recovered.Count==129 && recovered[0].Count==3 && recovered[0].Recipe.Seed==422 &&
            recovered.Skip(1).SequenceEqual(waiting),"Max queue and two committed seeds without PNGs");
        journal.Save(null,0,recovered);
        Check(journal.Load().SequenceEqual(recovered),"Repeated reopen");
        journal.Save(job,2,waiting);
        var temp=Path.Combine(path,"test.png");
        File.WriteAllBytes(temp,art);
        PrintStore.Save(temp,path,new(r with {Seed=422},"committed.png",1,DateTime.Now,job));
        Check(journal.Load()[0].Recipe.Seed==423,"Power loss between PNG and journal commit");
        journal.Save(job,5,[]);
        Check(journal.Load().Count==0,"Completed queue");
        File.WriteAllText(Path.Combine(path,"Studio","queue.json"),"{");
        try {journal.Load();throw new Exception("Accepted corrupt queue");} catch(InvalidDataException){}
        Check(Directory.GetFiles(Path.Combine(path,"Studio"),"queue.corrupt-*.json").Length==1,"Corrupt queue preserved");
        var large=r with {Model=Edition.Large,Guide=new(.9,.5625,.26,Edition.Standard,12,"Alternate draft")};
        var graph=JsonSerializer.SerializeToElement(large.Graph(paired:true));
        JsonElement Node(string key)=>graph.GetProperty(key).GetProperty("inputs");
        Check(Node("draft12").GetProperty("image")[0].GetString()=="draft11" &&
            Node("draft12").GetProperty("pose_image")[0].GetString()=="draft19" &&
            Node("draft7").GetProperty("steps").GetInt32()==12 && Node("draft4").GetProperty("text").GetString()=="Alternate draft" &&
            Node("7").GetProperty("denoise").GetDouble()==.26 && !graph.TryGetProperty("draft10",out _) &&
            Node("draft9").GetProperty("images")[0].GetString()=="draft8","Paired draft, Standard and adjustable finish");
        var ledger=new JobLedger(path);
        ledger.Append(new(DateTime.Now,job.Ticket!,"Paused",job,2,null));
        File.AppendAllText(Path.Combine(path,"Studio","runs.jsonl"),"{");
        ledger.Append(new(DateTime.Now,job.Ticket!,"Finished",job,5,"picture.png"));
        Check(ledger.Read("424").Count()==2 && ledger.Read("").First().Outcome=="Finished" && ledger.Read("paused").Single().Saved==2,"Log recovery and lookup");
        var big=job with {Recipe=large};
        var mixed=new[]{job with {Sheet="s"},big, big with{Sheet="s"},job};
        Check(BatchPlanner.Group(mixed,false).SequenceEqual(mixed),"Mixed sheet order preserved");
        Check(BatchPlanner.Group([job,big,job],true).SequenceEqual(new[]{big,job,job}),"Prefer resident model");
        Check(ModelCatalog.Required(large).Count()==6 && ModelCatalog.Required(large with {Guide=null}).Count()==7,"Two-stage dependencies");
        static bool Throws(Action action){try{action();return false;}catch(ArgumentException){return true;}}
        JsonElement Inputs(JsonElement map,string id)=>map.GetProperty(id).GetProperty("inputs");
        var turbo2k=new Recipe(Edition.Turbo,Recipe.Example,Recipe.Avoid,2560,1408,90607,6);
        var tg=JsonSerializer.SerializeToElement(turbo2k.Graph());
        Check(Inputs(tg,"20").GetProperty("lora_name").GetString()==Recipe.Native2KFile &&
            Inputs(tg,"20").GetProperty("strength_model").GetDouble()==1 && Inputs(tg,"10").GetProperty("model")[0].GetString()=="20" &&
            Inputs(tg,"10").GetProperty("lora_name").GetString()==Recipe.TurboAdapter &&
            ModelCatalog.Required(turbo2k).Contains("loras/"+Recipe.Native2KFile),"Native 2K Turbo graph and dependency");
        var std2k=turbo2k with {Model=Edition.Standard,Steps=25};
        var sg=JsonSerializer.SerializeToElement(std2k.Graph());
        Check(Inputs(sg,"20").GetProperty("lora_name").GetString()==Recipe.Native2KFile && !sg.TryGetProperty("10",out _) &&
            Inputs(sg,"7").GetProperty("model")[0].GetString()=="20","Native 2K Standard graph");
        var large2k=new Recipe(Edition.Large,Recipe.Example,Recipe.Avoid,1792,2688,90607,28);
        var lg=JsonSerializer.SerializeToElement(large2k.Graph());
        Check(Inputs(lg,"20").GetProperty("lora_name").GetString()==Recipe.Native2K38File &&
            ModelCatalog.Required(large2k).Contains("loras/"+Recipe.Native2K38File) &&
            !ModelCatalog.Required(large2k).Contains("loras/"+Recipe.Native2KFile),"Native 2K on 3.8B");
        Check(Recipe.Is2K(2560,1408) && Recipe.Is2K(1408,2560) && Recipe.Is2K(1792,2688) && Recipe.Is2K(2688,1792) &&
            !Recipe.Is2K(1024,1024),"Four native 2K presets");
        var variants=new (string Name,Recipe R,string Lora)[]{
            ("Turbo portrait",turbo2k with {Width=1408,Height=2560},Recipe.Native2KFile),
            ("Turbo 2:3",turbo2k with {Width=1792,Height=2688},Recipe.Native2KFile),
            ("Standard portrait",std2k with {Width=1408,Height=2560},Recipe.Native2KFile),
            ("Standard 2:3",std2k with {Width=1792,Height=2688},Recipe.Native2KFile),
            ("Large 16:9",large2k with {Width=2560,Height=1408},Recipe.Native2K38File),
            ("Large 3:2",large2k with {Width=2688,Height=1792},Recipe.Native2K38File)};
        foreach(var v in variants)
        {
            v.R.Validate();
            var vg=JsonSerializer.SerializeToElement(v.R.Graph());
            Check(Inputs(vg,"20").GetProperty("lora_name").GetString()==v.Lora &&
                ModelCatalog.Required(v.R).Contains("loras/"+v.Lora),"2K preset "+v.Name);
        }
        Check(Throws(()=>_=(turbo2k with {Mode=Mode.Reference}).Graph()) &&
            Throws(()=>_=(large2k with {Mode=Mode.Pose}).Graph()),"2K reference and pose validation");
        var direct=large with {Guide=large.Guide! with {Direct=true}};
        var dg=JsonSerializer.SerializeToElement(direct.Graph());
        var need=ModelCatalog.Required(direct).ToList();
        Check(dg.GetProperty("12").GetProperty("class_type").GetString()=="AnimaRoleRefKVApply" &&
            Inputs(dg,"12").GetProperty("model")[0].GetString()=="1" && Inputs(dg,"12").GetProperty("adapter").GetString()==ModelCatalog.Role &&
            !dg.TryGetProperty("draft12",out _) && !dg.TryGetProperty("draft9",out _) &&
            Inputs(dg,"7").GetProperty("denoise").GetDouble()==1 && !need.Contains(ModelCatalog.Files[0]) &&
            !need.Contains(ModelCatalog.Files[2]) && need.Contains(ModelCatalog.Files[1]) && need.Contains(ModelCatalog.Files[3]),
            "Direct Role Ref on 3.8B without draft pass");
        var legacy=direct with {Guide=direct.Guide! with {Direct=false}};
        var leg=JsonSerializer.SerializeToElement(legacy.Graph());
        Check(leg.TryGetProperty("draft12",out _) && leg.TryGetProperty("draft9",out _) &&
            ModelCatalog.Required(legacy).Contains(ModelCatalog.Files[0]),"Legacy draft then finish kept");
        var polish=new Recipe(Edition.Turbo,PolishKit.Prompt,PolishKit.Avoid(""),896,1152,777,PolishKit.Steps,Mode.Inpaint,PolishKit.Strength,1);
        polish.Validate();
        var pg=JsonSerializer.SerializeToElement(polish.Graph());
        Check(Inputs(pg,"7").GetProperty("steps").GetInt32()==12 && Inputs(pg,"7").GetProperty("cfg").GetDouble()==1 &&
            Inputs(pg,"7").GetProperty("denoise").GetDouble()==.55 && Inputs(pg,"16").GetProperty("mask")[0].GetString()=="15" &&
            Inputs(pg,"17").GetProperty("mask")[0].GetString()=="15" && Inputs(pg,"17").GetProperty("source")[0].GetString()=="8" &&
            Inputs(pg,"17").GetProperty("destination")[0].GetString()=="11","Polish masked inpaint graph");
        Check(PolishKit.Presets.Any(p=>p.Label=="Hand") && PolishKit.Presets.Select(p=>p.Label).Distinct().Count()==PolishKit.Presets.Length &&
            PolishKit.Avoid("worst quality").Contains("worst quality") && PolishKit.Avoid("").Contains("extra fingers"),"Polish presets and avoid terms");
        var crop=new CropOptions(768,256,1024,832);
        var polish2K=new Recipe(Edition.Turbo,PolishKit.Prompt,PolishKit.Avoid(""),2560,1408,779,PolishKit.Steps,Mode.Inpaint,PolishKit.Strength,1,Crop:crop);
        polish2K.Validate();
        var cg=JsonSerializer.SerializeToElement(polish2K.Graph());
        var needCrop=ModelCatalog.Required(polish2K).ToList();
        Check(cg.GetProperty("21").GetProperty("class_type").GetString()=="ImageCrop" &&
            Inputs(cg,"21").GetProperty("image")[0].GetString()=="11" &&
            Inputs(cg,"21").GetProperty("x").GetInt32()==768 && Inputs(cg,"21").GetProperty("y").GetInt32()==256 &&
            Inputs(cg,"21").GetProperty("width").GetInt32()==1024 && Inputs(cg,"21").GetProperty("height").GetInt32()==832 &&
            cg.GetProperty("22").GetProperty("class_type").GetString()=="CropMask" &&
            Inputs(cg,"22").GetProperty("mask")[0].GetString()=="15" &&
            Inputs(cg,"6").GetProperty("pixels")[0].GetString()=="21" &&
            Inputs(cg,"16").GetProperty("samples")[0].GetString()=="6" && Inputs(cg,"16").GetProperty("mask")[0].GetString()=="22" &&
            Inputs(cg,"17").GetProperty("destination")[0].GetString()=="11" && Inputs(cg,"17").GetProperty("source")[0].GetString()=="8" &&
            Inputs(cg,"17").GetProperty("x").GetInt32()==768 && Inputs(cg,"17").GetProperty("y").GetInt32()==256 &&
            Inputs(cg,"17").GetProperty("mask")[0].GetString()=="22" && !cg.TryGetProperty("20",out _) &&
            cg.GetProperty("10").GetProperty("class_type").GetString()=="LoraLoaderModelOnly" &&
            !needCrop.Contains("loras/"+Recipe.Native2KFile) && !needCrop.Contains("loras/"+Recipe.Native2K38File),
            "2K Polish local crop graph uses core nodes and no 2K LoRA");
        var full2K=polish2K with {Crop=null};
        var fg=JsonSerializer.SerializeToElement(full2K.Graph());
        Check(fg.TryGetProperty("20",out _) && Inputs(fg,"20").GetProperty("lora_name").GetString()==Recipe.Native2KFile &&
            !fg.TryGetProperty("21",out _) && !fg.TryGetProperty("22",out _) &&
            Inputs(fg,"17").GetProperty("destination")[0].GetString()=="11" &&
            ModelCatalog.Required(full2K).Contains("loras/"+Recipe.Native2KFile),"2K Polish falls back to full canvas with 2K LoRA");
        Check(Throws(()=>_=(polish2K with {Crop=crop with {X=770}}).Graph()) && Throws(()=>_=(polish2K with {Crop=crop with {X=2496}}).Graph()) &&
            Throws(()=>_=(polish2K with {Crop=crop with {Width=1000}}).Graph()) &&
            Throws(()=>_=(new Recipe(Edition.Turbo,PolishKit.Prompt,PolishKit.Avoid(""),2560,1408,780,6,Mode.Text,Crop:crop)).Graph()),
            "Crop alignment, bounds and inpaint validation");
        byte[] RectMask(int w,int h,int x0,int y0,int x1,int y1)
        {
            var m=new byte[w*h];
            for(int yy=y0;yy<=y1;yy++)for(int xx=x0;xx<=x1;xx++)m[yy*w+xx]=255;
            return m;
        }
        bool CropOk(int w,int h,int x0,int y0,int x1,int y1,out CropOptions? selected)
        {
            selected=PolishCrop.Select(w,h,RectMask(w,h,x0,y0,x1,y1));
            return selected is { } c && c.X>=0 && c.Y>=0 && c.X+c.Width<=w && c.Y+c.Height<=h &&
                c.X%64==0 && c.Y%64==0 && c.Width%64==0 && c.Height%64==0 &&
                c.X<=x0 && c.Y<=y0 && c.X+c.Width>x1 && c.Y+c.Height>y1 &&
                (long)c.Width*c.Height<=PolishCrop.MaxPixels && (long)c.Width*c.Height>=PolishCrop.MinPixels;
        }
        Check(CropOk(2560,1408,900,660,1270,1080,out var wideCrop) && CropOk(1408,2560,900,660,1270,1080,out _) &&
            CropOk(1792,2688,560,730,780,870,out var tallCrop) && CropOk(2688,1792,560,730,780,870,out _) &&
            wideCrop!.Width!=tallCrop!.Width,"Polish crop automatic on every 2K orientation");
        Check(CropOk(1792,2688,0,0,40,40,out var edgeCrop) && edgeCrop!.X==0 && edgeCrop.Y==0,"Polish crop clamps near image border");
        Check(PolishCrop.Select(1024,1024,RectMask(1024,1024,400,400,500,500))==null &&
            PolishCrop.Select(2560,1408,RectMask(2560,1408,100,100,2200,1300))==null &&
            PolishCrop.Select(1792,2688,RectMask(1792,2688,200,300,1500,2200))==null,
            "Polish crop keeps full canvas within budget and for large masks");
        ReliabilityChecks.Run(Path.Combine(path,"reliability"));
        CanvasChecks.Run(path);
        QueueChecks.Run(Path.Combine(path,"queue"));
        if(!gpu)return;
        var bench=Path.GetFullPath("docs/Benchmarks");
        var target=Path.Combine(path,"candidate");
        var cases=JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText("docs/Benchmarks/Portraits.json"))!;
        var src=File.ReadAllBytes(Path.Combine(bench,"cleric.png"));
        var data=new Studio(target);
        var character=data.Put(src);
        var pose=data.Put(art);
        await using var engine=new Engine(target);
        Console.WriteLine("Evidence "+target);
        async Task<Print> Paint(Job j)
        {
            Print? print=null;
            var (image,mask)=data.Prepare(j);
            await engine.Run(j.Recipe,1,image,mask,_=>{},p=>print=p,default,settings:j,pose:data.PreparePose(j));
            Check(print?.Metrics!=null && PrintStore.Read(Path.Combine(target,print.File))==print,
                $"Round trip {print?.File} {print?.Seconds:F2}s");
            return print!;
        }
        var portrait=r with {Width=1024,Height=1024,Seed=90607};
        foreach(var c in cases)
            await Paint(new(portrait with {Prompt=c.GetProperty("Prompt").GetString()!},Source:character));
        var pair=new Job(portrait with {Prompt=cases[0].GetProperty("Prompt").GetString()!},Source:character,PoseSource:pose);
        await Paint(pair);
        await Paint(pair with {Recipe=pair.Recipe with {Prompt=cases[4].GetProperty("Prompt").GetString()!}});
        var final=await Paint(pair with {Recipe=pair.Recipe with {Model=Edition.Large,Steps=10,Guide=new(Finish:.26)}});
        Check(final.DraftFile!=null && PrintStore.Read(Path.Combine(target,final.DraftFile)).Settings?.PoseSource==pose,
            "Guided draft retained with both inputs");
        await engine.Release();
        Check(engine.Pid==null && !Directory.GetDirectories(target,".run-*").Any(),"Worker released");
    }
}
