using System.IO;

namespace Starbright;

record ModelProfile(Edition Edition,string Name,string Checkpoint,string Loader,int Steps,string Sampler,string Schedule,double Guidance);

static class ModelCatalog
{
    public const int Version=2;
    public const string Small="Anima-Gem-2.9B-v3.safetensors", Big="Anima-Gem-3.8B-v1.safetensors";
    public const string Role="anima-role-ref-kv-v3.1.safetensors";
    public static readonly ModelProfile[] All=[
        new(Edition.Turbo,"Quick sketch",Small,"UNETLoader",6,"euler","simple",1),
        new(Edition.Standard,"Balanced",Small,"UNETLoader",30,"euler","sgm_uniform",4.5),
        new(Edition.Large,"High detail",Big,"Anima38BV2Loader",30,"res_multistep","beta",5)
    ];
    public static ModelProfile Get(Edition model)=>All.First(p=>p.Edition==model);
    public static readonly string[] Files=["diffusion_models/"+Small,"diffusion_models/"+Big,
        "loras/"+Recipe.TurboAdapter,"loras/"+Role,"text_encoders/qwen_3_06b_base.safetensors",
        "text_encoders/qwen35_4b.safetensors","vae/qwen_image_vae.safetensors","background_removal/birefnet.safetensors",
        "upscale_models/"+Engine.Upscaler,"loras/"+Recipe.Native2KFile,"loras/"+Recipe.Native2K38File];

    public static IEnumerable<string> Required(Recipe r)
    {
        bool big=r.Model==Edition.Large, reference=r.Mode is Mode.Reference or Mode.Pose;
        bool direct=big && r.Mode==Mode.Reference && r.Guide?.Direct==true;
        bool guided=big && reference && !direct;
        if(r.Native2K && r.Crop == null)yield return "loras/"+r.Native2KAdapter;
        if(!big||guided)yield return Files[0];
        if(big)yield return Files[1];
        if(r.Model==Edition.Turbo || guided && r.Draft().Model==Edition.Turbo)yield return Files[2];
        if(reference)yield return Files[3];
        yield return Files[4];
        if(big)yield return Files[5];
        yield return Files[6];
    }
    public static string Resolve(string file)
    {
        var primary=Path.Combine(Engine.ModelRoot,file);
        var shared=Path.Combine(Engine.Root,"ComfyUI","models",file);
        return !File.Exists(primary) && File.Exists(shared)?shared:primary;
    }
    public static string[] Missing(Recipe r)=>Required(r).Where(file=>!File.Exists(Resolve(file))).ToArray();
    public static void Check(Recipe r)
    {
        if(Missing(r) is {Length:>0} missing)
            throw new FileNotFoundException("This painting needs "+string.Join(", ",missing.Select(Path.GetFileName))+". Check Settings → Shared models.");
    }
}
