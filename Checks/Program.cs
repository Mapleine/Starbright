using Starbright;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

if (args.FirstOrDefault() == "ui") { UiChecks.Run(args.Contains("generate")); return; }
var root = Path.GetFullPath(".work/verification");
var first = new Recipe(Edition.Turbo, Recipe.Example, Recipe.Avoid, 1024, 1024, 90607, 6);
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
var source = Imaging.Encode(Imaging.Fit(Imaging.Read("Starbright/Art/Library.png"), 1024, 1024));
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
                if (JsonSerializer.Deserialize<Print>(File.ReadAllText(Path.ChangeExtension(file, "json"))) != p || p.Recipe.Seed != recipe.Seed + count++) throw new Exception("Bad metadata");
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
                        if (mask[i / 3] == 0 && diff > 1) throw new Exception("Paint outside mask");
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


