using Starbright;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

if (args.FirstOrDefault() == "ui") { UiChecks.Run(args.Contains("generate")); return; }
if (args.FirstOrDefault() == "studio04") { await StudioChecks.Run(args.Contains("gpu")); return; }
if (args.FirstOrDefault() == "preflight") { await PreflightChecks.Run(); return; }
var root = Path.GetFullPath(".work/verification");
var first = new Recipe(Edition.Turbo, Recipe.Example, Recipe.Avoid, 1024, 1024, 90607, 6);
if(args.FirstOrDefault()=="guidedcancel")
{
    var path=Path.Combine(root,"guided-"+Guid.NewGuid().ToString("N"));
    var reference=Imaging.Encode(Imaging.Read("Starbright/Art/Library.png"));
    await using var engine=new Engine(path);
    int? pid=null;
    int saved=0;
    foreach(var tag in new[]{"book","lantern","teacup","umbrella"})
    {
        bool stop=tag is "lantern" or "teacup";
        var r=new Recipe(Edition.Large,"blue dress, library, magical stars, "+tag,Recipe.Avoid,896,1152,83011,10,Mode.Reference);
        using var cancel=new CancellationTokenSource();
        var timer=Stopwatch.StartNew();
        long draft=-1,paint=-1,request=-1;
        try
        {
            await engine.Run(r,1,reference,null,u=>{
                if(u.Step<=0)return;
                if(u.Stage=="Guiding draft"){if(draft<0)draft=timer.ElapsedMilliseconds;return;}
                if(paint<0)paint=timer.ElapsedMilliseconds;
                if(stop && u.Step>=3 && request<0){request=timer.ElapsedMilliseconds;cancel.Cancel();}
            },_=>saved++,cancel.Token);
            if(stop)throw new Exception("Did not cancel");
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested){}
        pid??=engine.Pid;
        Console.WriteLine($"{tag} PID={engine.Pid} draft={draft}ms refinement={paint}ms total={timer.ElapsedMilliseconds}ms interrupt={(request>=0?timer.ElapsedMilliseconds-request:0)}ms saved={saved} VRAM={(await Engine.DeviceInfo(default)).Used}MiB");
        if(engine.Pid!=pid||pid==null||engine.Starts!=1||saved!=(tag=="umbrella"?2:1)||paint<0)throw new Exception("Session or save mismatch");
    }
    Console.WriteLine("Cached "+string.Join(",",engine.Cached));
    if(engine.Interrupts!=2 || !new[]{"1","2","3","14","draft1","draft10","draft12"}.All(engine.Cached.Contains))throw new Exception("Missing interrupt or cache hit");
    await engine.Release();
    if(engine.Pid!=null||Directory.GetDirectories(path,".run-*").Any())throw new Exception("Release failed");
    Console.WriteLine("PASS guided cancellation "+path);
    return;
}
if (args.FirstOrDefault() == "warmcancel")
{
    var path = Path.Combine(root, "warmcancel-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(path);
    const int width = 896, height = 1152, steps = 12;
    // Synthetic benign tag prompts. Every follow-up edits tags from the previous prompt.
    string p0 = "masterpiece, best quality, 1girl, solo, silver hair, green eyes, white and gold tunic, sunlit cathedral, crisp lineart, anime illustration";
    string p1 = p0.Replace("silver hair", "silver hair, side braid");
    string p2 = p1.Replace("green eyes", "amber eyes") + ", red hair ribbon";
    string p3 = p2.Replace("sunlit cathedral", "sunlit cathedral, stained glass");
    string p4 = p3.Replace("white and gold tunic", "white and gold cleric robe, red sash");
    string p5 = p4.Replace("crisp lineart", "crisp lineart, cel shading");
    string p6 = p5.Replace("amber eyes", "violet eyes").Replace("side braid", "long side braid");
    var prompts = new[] { p0, p1, p2, p3, p4, p5, p6 };
    var seeds = new long[] { 72001, 72010, 72011, 72020, 72021, 72030, 72031 };
    if (prompts.Distinct().Count() != prompts.Length || seeds.Distinct().Count() != seeds.Length)
        throw new Exception("Prompts and seeds must all be fresh and distinct.");

    string logFile = Path.Combine(path, "last-run.log");
    string[] LogLines()
    {
        if (!File.Exists(logFile)) return [];
        using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is string line) lines.Add(line);
        return lines.ToArray();
    }
    string[] WorkDirs() => Directory.GetDirectories(path, ".run-*");
    int PngCount() => Directory.GetFiles(path, "*.png", SearchOption.AllDirectories).Length;
    int CountLines(string[] lines, params string[] needles) =>
        lines.Count(l => needles.Any(n => l.Contains(n, StringComparison.Ordinal)));

    var report = new List<string>();
    void Say(string line) { Console.WriteLine(line); report.Add(line); }

    await using var engine = new Engine(path);
    var (_, startUsed) = await Engine.DeviceInfo(default);
    Say($"warmcancel gallery {path} startVRAM {startUsed} MiB");

    async Task<(double FirstStepMs, double TotalMs, double StopMs, int UsedMiB, int? Pid, string[] Cached, int Saves)> Execute(
        string label, Recipe recipe, bool cancelAtStep3)
    {
        double firstStepMs = -1, stopMs = -1, cancelledAt = -1;
        int saves = 0;
        var watch = Stopwatch.StartNew();
        using var cts = new CancellationTokenSource();
        void Progress(Update u)
        {
            if (u.Step >= 1 && firstStepMs < 0)
            {
                firstStepMs = watch.Elapsed.TotalMilliseconds;
                Console.WriteLine($"  {label} seed {recipe.Seed} first step {firstStepMs:F0} ms ({u.Stage} {u.Step}/{steps})");
            }
            if (cancelAtStep3 && u.Step == 3 && cancelledAt < 0)
            {
                cancelledAt = watch.Elapsed.TotalMilliseconds;
                cts.Cancel();
                Console.WriteLine($"  {label} seed {recipe.Seed} requested cancel at step 3 ({cancelledAt:F0} ms)");
            }
        }
        void Saved(Print p)
        {
            saves++;
            if (cancelAtStep3) throw new Exception("Cancelled run saved an image.");
            if (p.Recipe.Seed != recipe.Seed || p.Recipe.Prompt != recipe.Prompt) throw new Exception("Saved recipe mismatch.");
            string file = Path.Combine(path, p.File);
            if (!File.Exists(file)) throw new Exception("Saved file missing.");
            if (PrintStore.Read(file) != p) throw new Exception("Print metadata mismatch.");
            using var stream = File.OpenRead(file);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (frame.PixelWidth != width || frame.PixelHeight != height) throw new Exception("Wrong dimensions.");
            var rgb = new FormatConvertedBitmap(frame, PixelFormats.Rgb24, null, 0);
            var pixels = new byte[width * height * 3];
            rgb.CopyPixels(pixels, width * 3, 0);
            if (pixels.Max() - pixels.Min() < 45) throw new Exception("Blank output.");
        }
        try
        {
            await engine.Run(recipe, 1, null, null, Progress, Saved, cts.Token);
            if (cancelAtStep3) throw new Exception($"{label} completed instead of cancelling.");
        }
        catch (OperationCanceledException) when (cancelAtStep3 && cts.IsCancellationRequested)
        {
            if (cancelledAt < 0) throw new Exception($"{label} cancelled before step 3.");
            stopMs = watch.Elapsed.TotalMilliseconds - cancelledAt;
        }
        double totalMs = watch.Elapsed.TotalMilliseconds;
        var (_, used) = await Engine.DeviceInfo(default);
        return (firstStepMs, totalMs, stopMs, used, engine.Pid, engine.Cached.ToArray(), saves);
    }

    var baseRecipe = new Recipe(Edition.Turbo, p0, Recipe.Avoid, width, height, seeds[0], steps);
    var b = await Execute("baseline", baseRecipe, false);
    if (b.Saves != 1 || b.FirstStepMs < 0 || engine.Starts != 1 || engine.Pid == null || PngCount() != 1)
        throw new Exception("Warm baseline failed.");
    int? warmPid = engine.Pid;
    Say($"PASS baseline seed {seeds[0]} firstStep {b.FirstStepMs:F0} ms total {b.TotalMs:F0} ms vram {b.UsedMiB} MiB pid {warmPid} cached [{string.Join(',', b.Cached)}]");
    string[] loaderNodes = ["1", "2", "3", "10"];
    string LoadCounts(string[] lines) =>
        $"load(req {CountLines(lines, "Requested to load")} full {CountLines(lines, "loaded completely;")} part {CountLines(lines, "loaded partially;")}) " +
        $"interrupted(accept {CountLines(lines, "Cancelling running prompt", "Interrupting prompt")} processed {CountLines(lines, "Processing interrupted", "got interrupted")}) " +
        $"unload {CountLines(lines, "models unloaded.", "Unloaded partially:", "Unloading ", "unloading all loaded models")}";
    int[] LoadTuple(string[] lines) =>
    [
        CountLines(lines, "Requested to load"), CountLines(lines, "loaded completely;"), CountLines(lines, "loaded partially;"),
        CountLines(lines, "models unloaded.", "Unloaded partially:", "Unloading ", "unloading all loaded models")
    ];
    int[] InterruptTuple(string[] lines) =>
    [
        CountLines(lines, "Cancelling running prompt", "Interrupting prompt"),
        CountLines(lines, "Processing interrupted", "got interrupted")
    ];
    var baselineLines = LogLines();
    Say("LOG baseline " + LoadCounts(baselineLines));

    for (int i = 0; i < 3; i++)
    {
        int beforePngs = PngCount(), interruptsBefore = engine.Interrupts;
        var cancelRecipe = new Recipe(Edition.Turbo, prompts[1 + i * 2], Recipe.Avoid, width, height, seeds[1 + i * 2], steps);
        var c = await Execute($"cancel{i + 1}", cancelRecipe, true);
        if (c.Saves != 0 || engine.Interrupts != interruptsBefore + 1) throw new Exception($"cancel{i + 1} did not interrupt cleanly.");
        if (engine.Pid != warmPid || engine.Starts != 1) throw new Exception($"cancel{i + 1} changed engine identity.");
        if (PngCount() != beforePngs) throw new Exception($"cancel{i + 1} left a saved image.");
        if (WorkDirs().Length != 1) throw new Exception($"cancel{i + 1} session folder count.");
        if (Directory.GetFiles(WorkDirs()[0], "star_*.png", SearchOption.AllDirectories).Length != 0)
            throw new Exception($"cancel{i + 1} left an output file in the session folder.");
        Say($"PASS cancel{i + 1} seed {seeds[1 + i * 2]} firstStep {c.FirstStepMs:F0} ms total {c.TotalMs:F0} ms stopLatency {c.StopMs:F0} ms vram {c.UsedMiB} MiB pid {c.Pid} saves {c.Saves}");

        var followRecipe = new Recipe(Edition.Turbo, prompts[2 + i * 2], Recipe.Avoid, width, height, seeds[2 + i * 2], steps);
        var f = await Execute($"follow{i + 1}", followRecipe, false);
        if (f.Saves != 1 || PngCount() != beforePngs + 1) throw new Exception($"follow{i + 1} missing save.");
        if (f.Pid != warmPid || engine.Pid != warmPid || engine.Starts != 1) throw new Exception($"follow{i + 1} changed engine identity.");
        if (!loaderNodes.All(engine.Cached.Contains)) throw new Exception($"follow{i + 1} loader nodes not cached [{string.Join(',', f.Cached)}]");
        if (f.FirstStepMs < 0) throw new Exception($"follow{i + 1} missing progress.");
        Say($"PASS follow{i + 1} seed {seeds[2 + i * 2]} firstStep {f.FirstStepMs:F0} ms total {f.TotalMs:F0} ms vram {f.UsedMiB} MiB pid {f.Pid} cached [{string.Join(',', f.Cached)}]");
    }

    if (engine.Starts != 1 || engine.Interrupts != 3 || engine.Pid != warmPid)
        throw new Exception($"Engine identity wrong: starts {engine.Starts} interrupts {engine.Interrupts} pid {engine.Pid}");
    var cycleLines = LogLines();
    Say("LOG after-cycles " + LoadCounts(cycleLines));
    if (!LoadTuple(cycleLines).SequenceEqual(LoadTuple(baselineLines))) throw new Exception("Model load/unload events changed during warm cancel cycles.");
    if (InterruptTuple(cycleLines)[0] != InterruptTuple(baselineLines)[0] + 3 ||
        InterruptTuple(cycleLines)[1] != InterruptTuple(baselineLines)[1] + 3)
        throw new Exception("Comfy log interrupt events do not match the three cancels.");

    var records = PrintStore.Records(path).ToArray();
    long[] completedSeeds = [seeds[0], seeds[2], seeds[4], seeds[6]];
    if (records.Length != 4 || !records.Select(r => r.Recipe.Seed).OrderBy(x => x).SequenceEqual(completedSeeds.OrderBy(x => x)))
        throw new Exception("Gallery records do not match completed seeds.");
    foreach (long cancelledSeed in new[] { seeds[1], seeds[3], seeds[5] })
        if (records.Any(r => r.Recipe.Seed == cancelledSeed)) throw new Exception($"Cancelled seed {cancelledSeed} was saved.");
    foreach (var record in records)
    {
        int idx = Array.IndexOf(seeds, record.Recipe.Seed);
        if (record.Recipe.Prompt != prompts[idx] || record.Recipe.Model != Edition.Turbo || record.Recipe.Steps != steps ||
            record.Recipe.Width != width || record.Recipe.Height != height)
            throw new Exception("Saved prompt or recipe mismatch.");
    }

    var releaseWatch = Stopwatch.StartNew();
    await engine.Release();
    double releaseMs = releaseWatch.Elapsed.TotalMilliseconds;
    if (engine.Pid != null) throw new Exception("Pid survived explicit Release.");
    if (WorkDirs().Length != 0) throw new Exception("Session folder survived explicit Release.");
    var (_, afterRelease) = await Engine.DeviceInfo(default);
    if (afterRelease > 512 || afterRelease > startUsed + 256) throw new Exception($"VRAM not released ({afterRelease} MiB).");
    var finalLines = LogLines();
    Say("LOG after-release " + LoadCounts(finalLines) + $" releaseMs {releaseMs:F0}");
    if (!LoadTuple(finalLines).SequenceEqual(LoadTuple(baselineLines))) throw new Exception("Load/unload events changed at release.");
    if (InterruptTuple(finalLines)[1] != InterruptTuple(cycleLines)[1]) throw new Exception("Unexpected interrupt at release.");
    Say($"PASS release pid null sessions 0 vram {afterRelease} MiB (start {startUsed} MiB) starts {engine.Starts} interrupts {engine.Interrupts}");
    File.WriteAllLines(Path.Combine(path, "warmcancel-report.txt"), report);
    Say($"PASS warmcancel seeds {records.Length} saved, cancelled {3} unsaved, pid {warmPid}, starts {engine.Starts}");
    return;
}
if (args.FirstOrDefault() == "resident")
{
    var path = Path.Combine(root, "resident");
    await using var engine = new Engine(path);
    async Task Test(Recipe recipe, int count = 1)
    {
        var watch = Stopwatch.StartNew();
        await engine.Run(recipe, count, null, null, u => { if (u.Step == 0) Console.WriteLine(u.Stage); }, p =>
        {
            Console.WriteLine($"{p.File} {p.Seconds:F2}s pid {engine.Pid} cached [{string.Join(',',engine.Cached)}]");
            using var f = File.OpenRead(Path.Combine(path,p.File));
            var pixels = Pixels(f);
            if (pixels.Max()-pixels.Min()<45) throw new Exception("Blank");
        }, default);
        Console.WriteLine($"wall {watch.Elapsed.TotalSeconds:F2}s VRAM {(await Engine.DeviceInfo(default)).Used}");
    }
    await Test(first);
    int? pid = engine.Pid;
    await Task.Delay(2000);
    await Test(first with { Seed=90608 });
    if (pid == null || pid != engine.Pid || !new[]{"1","2","3","10"}.All(engine.Cached.Contains)) throw new Exception("Reload");
    await Test(first with { Seed=90609 }, 3);
    await Test(first with { Seed=90611 });
    if (engine.Starts != 1 || !engine.Cached.Contains("7")) throw new Exception("Repeat");
    await engine.Release();
    Console.WriteLine($"released {(await Engine.DeviceInfo(default)).Used} MiB");
    if (engine.Pid != null || Directory.GetDirectories(path, ".run-*").Length > 0) throw new Exception("Leaked");
    return;
}
if (args.FirstOrDefault()=="branch07")
{
    string stage=args.ElementAtOrDefault(1)??"turbo";
    var path=Path.Combine(root,"branch07-"+stage+"-"+Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(path);
    await using var engine=new Engine(path);
    using var monitor=new CancellationTokenSource();
    int peak=0;
    async Task Sample(){while(!monitor.IsCancellationRequested){try{peak=Math.Max(peak,(await Engine.DeviceInfo(default)).Used);}catch{} await Task.Delay(400);}}
    var sampler=Task.Run(Sample);
    try
    {
        if(stage=="turbo")
        {
            var polishSource=Imaging.Encode(Imaging.Fit(Imaging.Read("Starbright/Art/Library.png"),1024,1024));
            var maskBytes=new byte[1024*1024];
            for(int y=300;y<730;y++)Array.Fill<byte>(maskBytes,255,1024*y+340,400);
            var maskPng=new PngBitmapEncoder();
            maskPng.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1024,1024,96,96,PixelFormats.Gray8,null,maskBytes,1024)));
            using var grayMask=new MemoryStream(); maskPng.Save(grayMask);
            var polish=new Recipe(Edition.Turbo,"a white rabbit wearing a red waistcoat reading a golden book, anime illustration",Recipe.Avoid,1024,1024,97001,PolishKit.Steps,Mode.Inpaint,PolishKit.Strength,1);
            var saved=new List<Print>();
            var watch=Stopwatch.StartNew();
            await engine.Run(polish,4,polishSource,grayMask.ToArray(),u=>{},p=>{
                saved.Add(p);
                if(p.Recipe.Seed!=97001+saved.Count-1 || p.Recipe.Steps!=12 || p.Recipe.Mode!=Mode.Inpaint) throw new Exception("Polish recipe mismatch");
                var result=Pixels(File.OpenRead(Path.Combine(path,p.File)));
                var original=Pixels(new MemoryStream(polishSource));
                int changed=0;
                for(int i=0;i<result.Length;i++)
                {
                    if(maskBytes[i/3]==0 && result[i]!=original[i]) throw new Exception("Polish changed pixels outside mask");
                    if(result[i]!=original[i]) changed++;
                }
                if(changed<1000) throw new Exception("Polish changed nothing inside mask");
                Console.WriteLine($"PASS branch07 polish {p.File} {p.Seconds:F2}s");
            },default);
            if(saved.Count!=4) throw new Exception("Polish candidates missing");
            Console.WriteLine($"branch07 polish 4 candidates total {watch.Elapsed.TotalSeconds:F1}s peak {peak} MiB");
            var twoK=new Recipe(Edition.Turbo,"masterpiece, best quality, empty scene, atmospheric anime background, quiet seaside train station at dusk, weathered wooden platform, warm lanterns, distant lighthouse on a cliff, pastel orange and violet sky, soft waves",Recipe.Avoid,2560,1408,90607,6);
            double seconds=0; int gotW=0,gotH=0;
            await engine.Run(twoK,1,null,null,u=>{},p=>{
                seconds=p.Seconds; var file=Path.Combine(path,p.File);
                using var stream=File.OpenRead(file);
                var frame=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                gotW=frame.PixelWidth; gotH=frame.PixelHeight;
                var rgb=new FormatConvertedBitmap(frame,PixelFormats.Rgb24,null,0);
                var bytes=new byte[gotW*gotH*3]; rgb.CopyPixels(bytes,gotW*3,0);
                if(bytes.Max()-bytes.Min()<45) throw new Exception("Blank 2K output");
                Console.WriteLine($"PASS branch07 native2k {p.File} {p.Seconds:F2}s {gotW}x{gotH}");
            },default);
            if(gotW!=2560||gotH!=1408) throw new Exception("Native 2K dimensions");
            Console.WriteLine($"branch07 turbo stage done seconds {seconds:F2} peak {peak} MiB");
        }
        else if(stage=="large")
        {
            var refBytes=File.ReadAllBytes("docs/Benchmarks/cleric.png");
            var direct=new Recipe(Edition.Large,"1girl, solo, upper body, the head fills the frame, white and gold cleric tunic with red sash, gentle smile, cozy lantern-lit wooden tavern interior at night, warm candle light, detailed anime illustration, crisp lineart, cel shading",Recipe.Avoid,1024,1024,90607,30,Mode.Reference,Guide:new(Direct:true));
            var graph=direct.Graph();
            if(!graph.ContainsKey("12")||graph.ContainsKey("draft9")||graph.ContainsKey("draft12")) throw new Exception("Direct graph wrong");
            var watched=Stopwatch.StartNew();
            await engine.Run(direct,1,refBytes,null,u=>{},p=>{
                var result=Pixels(File.OpenRead(Path.Combine(path,p.File)));
                if(result.Max()-result.Min()<45) throw new Exception("Blank direct role ref");
                if(p.DraftFile!=null) throw new Exception("Direct reference produced a draft");
                Console.WriteLine($"PASS branch07 direct-roleref38 {p.File} {p.Seconds:F2}s wall {watched.Elapsed.TotalSeconds:F1}s");
            },default);
            if(args.Contains("2k"))
            {
                var large2k=new Recipe(Edition.Large,"masterpiece, best quality, empty scene, atmospheric anime background, quiet seaside train station at dusk, weathered wooden platform, warm lanterns, distant lighthouse on a cliff, pastel orange and violet sky, soft waves",Recipe.Avoid,1792,2688,90607,28);
                await engine.Run(large2k,1,null,null,u=>{},p=>{
                    using var stream=File.OpenRead(Path.Combine(path,p.File));
                    var frame=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                    if(frame.PixelWidth!=1792||frame.PixelHeight!=2688) throw new Exception("Large 2K dimensions");
                    var rgb=new FormatConvertedBitmap(frame,PixelFormats.Rgb24,null,0);
                    var bytes=new byte[1792*2688*3]; rgb.CopyPixels(bytes,1792*3,0);
                    if(bytes.Max()-bytes.Min()<45) throw new Exception("Blank large 2K");
                    Console.WriteLine($"PASS branch07 native2k38 {p.File} {p.Seconds:F2}s 1792x2688");
                },default);
            }
            Console.WriteLine($"branch07 large stage done peak {peak} MiB");
        }
        else if(stage=="ref29")
        {
            var refBytes=File.ReadAllBytes("docs/Benchmarks/cleric.png");
            var smallRef=new Recipe(Edition.Turbo,"1girl, solo, upper body, white and gold cleric tunic with red sash, gentle smile, cozy lantern-lit wooden tavern interior at night, detailed anime illustration, crisp lineart, cel shading",Recipe.Avoid,1024,1024,90607,6,Mode.Reference);
            await engine.Run(smallRef,1,refBytes,null,u=>{},p=>{
                var result=Pixels(File.OpenRead(Path.Combine(path,p.File)));
                if(result.Max()-result.Min()<45) throw new Exception("Blank 2.9B role ref");
                Console.WriteLine($"PASS branch07 ref29 {p.File} {p.Seconds:F2}s 1024x1024");
            },default);
        }
        else if(stage=="2k29")
        {
            var items=new (int W,int H,Edition Model,int Steps,string Label)[]{
                (1408,2560,Edition.Turbo,6,"2k29-portrait-turbo"),
                (1792,2688,Edition.Turbo,6,"2k29-2x3-turbo"),
                (1408,2560,Edition.Standard,25,"2k29-portrait-standard")};
            foreach(var item in items)
            {
                var r=new Recipe(item.Model,"masterpiece, best quality, empty scene, atmospheric anime background, quiet seaside train station at dusk, weathered wooden platform, warm lanterns, distant lighthouse on a cliff, pastel orange and violet sky, soft waves",Recipe.Avoid,item.W,item.H,90607,item.Steps);
                r.Validate();
                await engine.Run(r,1,null,null,u=>{},p=>{
                    using var stream=File.OpenRead(Path.Combine(path,p.File));
                    var frame=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                    if(frame.PixelWidth!=item.W||frame.PixelHeight!=item.H) throw new Exception(item.Label+" dimensions");
                    var rgb=new FormatConvertedBitmap(frame,PixelFormats.Rgb24,null,0);
                    var bytes=new byte[item.W*item.H*3]; rgb.CopyPixels(bytes,item.W*3,0);
                    if(bytes.Max()-bytes.Min()<45) throw new Exception(item.Label+" blank");
                    Console.WriteLine($"PASS branch07 {item.Label} {p.File} {p.Seconds:F2}s {item.W}x{item.H}");
                },default);
            }
            Console.WriteLine($"branch07 2k29 done peak {peak} MiB");
        }
        else if(stage=="2k38")
        {
            var items=new (int W,int H)[]{(2688,1792),(2560,1408)};
            foreach(var item in items)
            {
                var r=new Recipe(Edition.Large,"masterpiece, best quality, empty scene, atmospheric anime background, quiet seaside train station at dusk, weathered wooden platform, warm lanterns, distant lighthouse on a cliff, pastel orange and violet sky, soft waves",Recipe.Avoid,item.W,item.H,90607,28);
                r.Validate();
                await engine.Run(r,1,null,null,u=>{},p=>{
                    using var stream=File.OpenRead(Path.Combine(path,p.File));
                    var frame=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                    if(frame.PixelWidth!=item.W||frame.PixelHeight!=item.H) throw new Exception("2k38 dimensions");
                    var rgb=new FormatConvertedBitmap(frame,PixelFormats.Rgb24,null,0);
                    var bytes=new byte[item.W*item.H*3]; rgb.CopyPixels(bytes,item.W*3,0);
                    if(bytes.Max()-bytes.Min()<45) throw new Exception("2k38 blank");
                    Console.WriteLine($"PASS branch07 2k38 {p.File} {p.Seconds:F2}s {item.W}x{item.H}");
                },default);
            }
            Console.WriteLine($"branch07 2k38 done peak {peak} MiB");
        }
        else if(stage=="polish2k")
        {
            string? fixtureDir=args.ElementAtOrDefault(2);
            const string sourcePrompt="masterpiece, best quality, detailed anime illustration, crisp lineart, cel shading, 1girl, solo, upper body portrait, looking at viewer, detailed face, both eyes clearly visible, gentle smile, one hand raised beside her cheek with five fingers clearly visible, white blouse, long brown hair, softly lit library background";
            byte[] Rgb(Stream stream,int w,int h)
            {
                var frame=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                if(frame.PixelWidth!=w||frame.PixelHeight!=h) throw new Exception($"Expected {w}x{h}, got {frame.PixelWidth}x{frame.PixelHeight}");
                var rgb=new FormatConvertedBitmap(frame,PixelFormats.Rgb24,null,0);
                var bytes=new byte[w*h*3]; rgb.CopyPixels(bytes,w*3,0); return bytes;
            }
            async Task<byte[]> Source(string name,int w,int h,long seed)
            {
                if(fixtureDir!=null) return File.ReadAllBytes(Path.Combine(fixtureDir,name));
                var r=new Recipe(Edition.Turbo,sourcePrompt,Recipe.Avoid,w,h,seed,6);
                r.Validate();
                byte[]? data=null;
                await engine.Run(r,1,null,null,u=>{},p=>{
                    data=File.ReadAllBytes(Path.Combine(path,p.File));
                    Console.WriteLine($"polish2k source {name} {p.Seconds:F2}s");
                },default);
                return data??throw new Exception("Source generation missing output");
            }
            var tall=await Source("char_1792x2688.png",1792,2688,91007);
            var wide=await Source("char_2560x1408.png",2560,1408,91008);
            async Task RunCase(string label,byte[] source,int w,int h,int x0,int y0,int x1,int y1,string prompt,bool fullFallback,int count,long seed)
            {
                var raw=new byte[w*h];
                for(int yy=y0;yy<=y1;yy++)Array.Fill<byte>(raw,255,yy*w+x0,x1-x0+1);
                var mask=MaskFilter.Apply(raw,w,h,16,6,false);
                var crop=PolishCrop.Select(w,h,mask);
                if(fullFallback && crop!=null) throw new Exception($"{label}: expected full-canvas fallback, got crop {crop}");
                if(!fullFallback && crop==null) throw new Exception($"{label}: expected local crop, got full canvas");
                var recipe=new Recipe(Edition.Turbo,prompt,PolishKit.Avoid(""),w,h,seed,PolishKit.Steps,Mode.Inpaint,PolishKit.Strength,1,Crop:crop);
                recipe.Validate();
                var graph=recipe.Graph();
                if(crop!=null && (graph.ContainsKey("20")||!graph.ContainsKey("21")||!graph.ContainsKey("22"))) throw new Exception($"{label}: crop graph wrong");
                if(crop==null && (!graph.ContainsKey("20")||graph.ContainsKey("21")||graph.ContainsKey("22"))) throw new Exception($"{label}: fallback graph wrong");
                var enc=new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,PixelFormats.Gray8,null,mask,w)));
                using var ms=new MemoryStream(); enc.Save(ms); var maskPng=ms.ToArray();
                using var sourceStream=new MemoryStream(source);
                var original=Rgb(sourceStream,w,h);
                int got=0; double total=0;
                string cropText=crop==null?"full-canvas":$"{crop.X},{crop.Y} {crop.Width}x{crop.Height}";
                Console.WriteLine($"polish2k {label} {w}x{h} crop={cropText} count={count}");
                await engine.Run(recipe,count,source,maskPng,u=>{},p=>{
                    if(p.Recipe.Crop!=crop) throw new Exception($"{label}: crop not persisted in print recipe");
                    using var resultStream=File.OpenRead(Path.Combine(path,p.File));
                    var result=Rgb(resultStream,w,h);
                    int outside=0, inside=0, feather=0;
                    for(int i=0;i<original.Length;i++)
                    {
                        if(result[i]==original[i]) continue;
                        int m=mask[i/3];
                        if(m==0) outside++; else if(m==255) inside++; else feather++;
                    }
                    if(outside!=0) throw new Exception($"{label}: {outside} pixels outside feathered mask changed");
                    if(inside+feather<1000) throw new Exception($"{label}: repair changed too little inside mask");
                    if(feather==0) throw new Exception($"{label}: feather ring was not exercised");
                    got++; total+=p.Seconds;
                    Console.WriteLine($"PASS polish2k {label} {p.File} {p.Seconds:F2}s outsideMaskChanged=0 insideChanged={inside} featherChanged={feather} crop={cropText}");
                },default);
                if(got!=count) throw new Exception($"{label}: missing candidates");
                Console.WriteLine($"SUMMARY polish2k {label} count={count} total={total:F1}s crop={cropText}");
            }
            await RunCase("tall-hand",tall,1792,2688,880,1000,1240,1480,PolishKit.Prompt,false,4,97101);
            await RunCase("tall-eye",tall,1792,2688,560,730,780,870,
                "a clear detailed anime eye with natural iris highlights, crisp eyelashes and soft shading, matching the surrounding face and hair",
                false,4,97201);
            await RunCase("wide-hand",wide,2560,1408,880,620,1250,1000,PolishKit.Prompt,false,2,97401);
            await RunCase("tall-face-full",tall,1792,2688,500,560,1260,1330,
                PolishKit.Presets.First(p=>p.Label=="Face").Prompt,true,1,97301);
            Console.WriteLine("branch07 polish2k done");
        }
        else throw new ArgumentException("branch07 stage must be turbo, large, ref29, 2k29, 2k38 or polish2k");
        await engine.Release();
        if(engine.Pid!=null || Directory.GetDirectories(path,".run-*").Length>0) throw new Exception("Release failed");
        Console.WriteLine($"PASS branch07 {stage} peak {peak} MiB released {(await Engine.DeviceInfo(default)).Used} MiB");
    }
    finally { monitor.Cancel(); await sampler; }
    return;
}
var source = Imaging.Encode(Imaging.Fit(Imaging.Read("Starbright/Art/Library.png"), 1024, 1024));
if (args.FirstOrDefault()=="modes")
{
    var path=Path.Combine(root,"modes");
    await using var engine=new Engine(path);
    foreach(var edition in new[]{Edition.Standard,Edition.Large})
    foreach(var mode in new[]{Mode.Pose,Mode.Reference,Mode.Extend})
    {
        var recipe=first with {Model=edition,Mode=mode,Strength=1,Steps=6,Seed=90607+(int)mode};
        var input=mode==Mode.Extend?Imaging.Encode(Imaging.Fit(Imaging.Read("Starbright/Art/Library.png"),768,768)):source;
        await engine.Run(recipe,1,input,null,_=>{},p=>{
            if(PrintStore.Read(Path.Combine(path,p.File))!=p) throw new Exception("Recall");
            using var stream=File.OpenRead(Path.Combine(path,p.File));
            var rgb=Pixels(stream);
            if(rgb.Max()-rgb.Min()<50) throw new Exception("Blank");
            Console.WriteLine($"{edition} {mode} {p.File} {p.Seconds:F1}s cached [{string.Join(',',engine.Cached)}]");
        },default);
    }
    return;
}
if (args.FirstOrDefault()=="assets")
{
    var path=Path.Combine(root,"assets");
    await using var engine=new Engine(path);
    var src=Imaging.Fit(Imaging.Read("Starbright/Art/Library.png"),768,768);
    var input=Imaging.Encode(src);
    foreach(var mode in new[]{Mode.Extend,Mode.Pose})
    {
        await engine.Run(first with {Mode=mode,Strength=1,Prompt="Brown haired young woman in a red dress in a golden observatory, starry sky, anime illustration"},1,
            mode==Mode.Extend?input:source,null,_=>{},p=>
            {
                var result=Pixels(File.OpenRead(Path.Combine(path,p.File)));
                if(mode==Mode.Extend)
                {
                    var rgb=new byte[768*768*3];
                    new FormatConvertedBitmap(src,PixelFormats.Rgb24,null,0).CopyPixels(rgb,768*3,0);
                    for(int y=0;y<768;y++)for(int i=0;i<768*3;i++)
                        if(Math.Abs(rgb[y*768*3+i]-result[((y+128)*1024+128)*3+i])>1) throw new Exception("Outpaint changed center");
                    if(result.Take(100*3072).Distinct().Count()<40) throw new Exception("Empty padding");
                }
                Console.WriteLine($"PASS {mode} {p.File}");
            },default);
    }
    foreach(bool upscale in new[]{false,true})
    {
        var data=await engine.Asset(input,upscale,u=>Console.WriteLine(u.Stage),default);
        var result=Imaging.Load(new MemoryStream(data));
        if(upscale)
        {
            if(result.PixelWidth!=3072||result.PixelHeight!=3072) throw new Exception("Upscale size");
        }
        else
        {
            result=MainWindow.Alpha(src,result);
            var rgba=new byte[768*768*4];result.CopyPixels(rgba,768*4,0);
            var alpha=rgba.Where((_,i)=>i%4==3);
            if(alpha.Min()>5||alpha.Max()<250) throw new Exception("Bad alpha");
        }
        File.WriteAllBytes(Path.Combine(path,upscale?"up.png":"cut.png"),Imaging.Encode(result));
        Console.WriteLine("PASS "+result.PixelWidth);
    }
    return;
}
if (args.FirstOrDefault()=="studio")
{
    var path = Path.Combine(root, "studio");
    await using var engine = new Engine(path);
    string common = "masterpiece, best quality, very aesthetic, absurdres, 1girl, solo, original character, jrpg hero, ";
    var en = first with { Prompt = common+"silver hair, side braid, green eyes, white and gold cleric tunic, red sash, holding crystal staff, cathedral ruins, stained glass light, crisp lineart, cel shading" };
    var jp = first with { Prompt = common+"銀髪, 三つ編み, 緑の瞳, 白と金の修道服, 赤いサッシュ, クリスタルの杖, 大聖堂の廃墟, ステンドグラスの光, くっきりした線画, セル調" };
    async Task<byte[]> Render(Recipe recipe, byte[]? input=null)
    {
        byte[]? result = null;
        await engine.Run(recipe,1,input,null,_=>{},p=>{
            Console.WriteLine($"{p.File} {p.Seconds:F2}s {engine.Pid} {recipe.Model} {recipe.Lora} {recipe.Cfg} {recipe.Sampler}");
            result = File.ReadAllBytes(Path.Combine(path,p.File));
            var px = Pixels(new MemoryStream(result));
            if(px.Max()-px.Min()<50) throw new Exception("Blank");
        },default);
        return result!;
    }
    var draft = await Render(en);
    await Render(jp);
    await Render(en with { Lora=.8 });
    await Render(en with { Lora=1.2 });
    await Render(en with { Mode=Mode.Reference, Prompt="A smiling silver haired cleric in a midnight blue kimono under cherry blossoms, anime illustration" },draft);
    var std=en with {Model=Edition.Standard,Steps=30};
    await Render(std);
    await Render(std with {Alternate=true,Guidance=4});
    await Render(std with {Mode=Mode.Remix,Strength=.32},draft);
    var large=en with {Model=Edition.Large,Steps=30};
    await Render(large with {Mode=Mode.Remix,Strength=.32},draft);
    await Render(large);
    if(engine.Starts!=2 || !engine.Cached.Contains("1")) throw new Exception("Model switching or caching");
    return;
}
var mask = new byte[1024 * 1024];
for (int y = 300; y < 730; y++) Array.Fill<byte>(mask, 255, 1024 * y + 340, 400);
var png = new PngBitmapEncoder();
png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1024, 1024, 96, 96, PixelFormats.Gray8, null, mask, 1024)));
using var ms = new MemoryStream();
png.Save(ms);
var cases = new Dictionary<string, Recipe>
{
    ["standard"] = first with { Model = Edition.Standard, Steps = 30 },
    ["large"] = first with { Model = Edition.Large, Steps = 30 },
    ["character"] = first with { Mode = Mode.Reference, Prompt = "Blonde young woman in a blue dress with a white rabbit, magical tea party in a rose garden, teacups, anime storybook art" },
    ["remix"] = first with { Mode = Mode.Remix, Prompt = Recipe.Example.Replace("sapphire blue", "emerald green") },
    ["mask"] = first with { Mode = Mode.Inpaint, Strength = .87, Prompt = "White rabbit wearing a red waistcoat, reading a golden book, anime art" },
    ["large-remix"] = first with { Mode = Mode.Remix, Model = Edition.Large, Steps = 6 },
    ["large-mask"] = first with { Mode = Mode.Inpaint, Model = Edition.Large, Steps = 6, Strength = .85 },
    ["cancel"] = first with { Steps = 30 },
    ["batch"] = first
};
static byte[] Pixels(Stream stream)
{
    var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
    if (frame.PixelWidth != 1024 || frame.PixelHeight != 1024) throw new Exception("Wrong dimensions");
    var rgb = new FormatConvertedBitmap(frame, PixelFormats.Rgb24, null, 0);
    var bytes = new byte[1024 * 1024 * 3];
    rgb.CopyPixels(bytes, 3072, 0);
    return bytes;
}
foreach (var name in args.Length > 0 ? args : cases.Keys.ToArray())
{
    var recipe = cases[name];
    string path = Path.Combine(root, name);
    using var cancel = new CancellationTokenSource();
    int steps = 0, count = 0, expected = name == "batch" ? 3 : 1;
    var watch = Stopwatch.StartNew();
    Console.WriteLine($"Starting {name}");
    try
    {
        await using var engine = new Engine(path);
        await engine.Run(recipe, expected, recipe.Mode == Mode.Text ? null : source, recipe.Mode == Mode.Inpaint ? ms.ToArray() : null,
            u => { if (u.Step > 0) { steps++; if (name == "cancel") cancel.Cancel(); } },
            p =>
            {
                Console.WriteLine($"{p.File}  {p.Seconds:F2}s");
                string file = Path.Combine(path, p.File);
                if (PrintStore.Read(file) != p || p.Recipe.Seed != recipe.Seed + count++) throw new Exception("Bad metadata");
                using var stream = File.OpenRead(file);
                var result = Pixels(stream);
                if (result.Max() - result.Min() < 45) throw new Exception("Blank output");
                if (recipe.Mode == Mode.Inpaint)
                {
                    var original = Pixels(new MemoryStream(source));
                    int changed = 0;
                    for (int i = 0; i < result.Length; i++)
                    {
                        int diff = Math.Abs(original[i] - result[i]);
                        if (mask[i / 3] == 0 && diff > 0) throw new Exception("Paint outside mask");
                        if (diff > 10) changed++;
                    }
                    if (changed < 1000) throw new Exception("Mask unchanged");
                }
            }, cancel.Token);
        if (count != expected || steps < expected || name == "cancel") throw new Exception("Bad count, missing progress or cancel failed");
        Console.WriteLine($"PASS {name} {steps} progress events, {watch.Elapsed.TotalSeconds:F1}s total");
    }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested && count == 0) { Console.WriteLine("PASS cancelled during sampling"); }
    catch (Exception ex) { Console.WriteLine("FAIL " + ex); Environment.ExitCode = 1; }
    if (Directory.GetDirectories(path, ".run-*").Length > 0) throw new Exception("Session leaked");
    await Task.Delay(1500);
}
