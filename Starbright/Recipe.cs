namespace Starbright;

enum Edition { Turbo, Standard, Large }
enum Mode { Text, Reference, Remix, Inpaint, Pose, Extend }

record Recipe(Edition Model, string Prompt, string Negative, int Width, int Height, long Seed,
              int Steps, Mode Mode = Mode.Text, double Strength = .55, double Lora = 1, double? Guidance = null, bool Alternate = false)
{
    public const string Example = "A blonde young woman in a sapphire blue dress, white pinafore and black hair bow, reading a glowing storybook with a tiny white rabbit beside her. A grand magical library, vaulted stained-glass windows, floating golden stars, dreamy blue twilight, detailed Japanese fantasy anime illustration.";
    public const string Avoid = "worst quality, low quality, blurry, jpeg artifacts, watermark, signature, text, 3d, cgi, 2.5d, semi-realistic, photorealistic, plastic skin, bad anatomy, bad hands, extra fingers, fused fingers, missing fingers, mutated hands, deformed eyes";
    public static readonly string[] Models = ["Anima-Gem 2.9B  ·  Turbo", "Anima-Gem 2.9B  ·  Standard", "Anima-Gem 3.8B"];
    public static readonly (int W, int H)[] Sizes = [(1024, 1024), (832, 1216), (1216, 832), (896, 1152), (1152, 896), (768, 768), (512, 512)];
    public static int DefaultSteps(Edition model) => model == Edition.Turbo ? 6 : 30;
    public double Cfg => Guidance ?? (Model == Edition.Large ? 5 : Model == Edition.Turbo ? 1 : 4.5);
    public string Sampler => Alternate ? "er_sde" : Model == Edition.Large ? "res_multistep" : "euler";
    public string Schedule => Alternate || Model == Edition.Turbo ? "simple" : Model == Edition.Large ? "beta" : "sgm_uniform";
    public string Checkpoint => Model == Edition.Large ? "Anima-Gem-3.8B-v1.safetensors" : "Anima-Gem-2.9B-v3.safetensors";
    public const string TurboAdapter = "Anima-Gem-2.9B-Turbo-LoRA.safetensors";
    public string? Adapter => Model == Edition.Turbo ? TurboAdapter : null;
    public void Validate()
    {
        if (!Enum.IsDefined(Model) || !Enum.IsDefined(Mode) || !Sizes.Contains((Width, Height))
            || Steps is < 1 or > 80 || Seed < 0 || Strength is < .1 or > 1 || !double.IsFinite(Strength)
            || string.IsNullOrWhiteSpace(Prompt) || Negative == null)
            throw new ArgumentException("Check the prompt, size, steps and seed.");
        if (Model == Edition.Turbo ? Lora is not (.8 or 1 or 1.2) : Lora != 1)
            throw new ArgumentException("Use a verified Gem Turbo LoRA strength on Turbo only.");
        if (!double.IsFinite(Cfg) || (Model == Edition.Standard ? Cfg is < 3.5 or > 5 : Alternate || Cfg != (Model == Edition.Turbo ? 1 : 5)))
            throw new ArgumentException("Unsupported sampler or guidance for this model.");
        if (Mode is Mode.Pose or Mode.Extend && Model != Edition.Turbo)
            throw new ArgumentException("Pose and outpainting are verified on Turbo only.");
        if (Mode is Mode.Reference or Mode.Pose && Model == Edition.Large)
            throw new ArgumentException("Character reference requires a 2.9B model. Choose Image to image or Inpaint for 3.8B.");
    }

    // Match the local Gem benchmark graphs. Each request uses a single latent.
    public Dictionary<string, object> Graph(string request = "")
    {
        Validate();
        var g = new Dictionary<string, object>();
        object[] Add(string id, string type, object inputs)
        {
            g.Add(id, new { class_type = type, inputs });
            return [id, 0];
        }
        bool large = Model == Edition.Large, turbo = Model == Edition.Turbo;
        var model = large
            ? Add("1", "Anima38BV2Loader", new { model_name = Checkpoint })
            : Add("1", "UNETLoader", new { unet_name = Checkpoint, weight_dtype = "default" });
        var clip = Add("2", "CLIPLoader", new { clip_name = "qwen_3_06b_base.safetensors", type = large ? "stable_diffusion" : "cosmos", device = "default" });
        var vae = Add("3", "VAELoader", new { vae_name = "qwen_image_vae.safetensors" });
        var qwen = large ? Add("14", "AnimaQwen35Loader", new { qwen35_model = "qwen35_4b.safetensors" }) : null;
        object[] Encode(string id, string text) => large
            ? Add(id, "Anima38BV2Prompt", new { model, native_clip = clip, qwen35_clip = qwen, prompt = text })
            : Add(id, "CLIPTextEncode", new { text, clip });
        var positive = Encode("4", Prompt);
        var negative = Encode("5", Negative);
        if (turbo) model = Add("10", "LoraLoaderModelOnly", new { model, lora_name = Adapter, strength_model = Lora });
        var pixels = Mode == Mode.Text ? null : Add("11", "LoadImage", new { image = "source.png" });
        if (Mode is Mode.Reference or Mode.Pose)
            model = Add("12", "AnimaRoleRefKVApply", new Dictionary<string, object>
            {
                ["model"]=model, ["vae"]=vae, ["adapter"]="anima-role-ref-kv-v3.1.safetensors",
                ["inject"]="cond only", ["ref_megapixels"]=.5625, ["sigma"]="auto",
                [Mode == Mode.Pose ? "pose_image" : "image"]=pixels!, ["strength"]=1.0, ["backend"]="native"
            });
        bool edit = Mode is Mode.Remix or Mode.Inpaint or Mode.Extend;
        object[]? mask = null;
        if (Mode == Mode.Extend)
        {
            pixels = Add("18","ImagePadForOutpaint",new {image=pixels,left=128,top=128,right=128,bottom=128,feathering=0});
            mask = ["18",1];
        }
        var latent = edit ? Add("6", "VAEEncode", new { pixels, vae }) :
            large ? Add("6", "EmptySD3LatentImage", new { width = Width, height = Height, batch_size = 1 }) :
            Add("6", "CosmosPredict2ImageToVideoLatent", new { width = Width, height = Height, length = 1, batch_size = 1, vae });
        if (Mode == Mode.Inpaint) mask = Add("15", "LoadImageMask", new { image = "mask.png", channel = "red" });
        if (mask != null)
        {
            latent = Add("16", "SetLatentNoiseMask", new { samples = latent, mask });
        }
        var samples = Add("7", "KSampler", new
        {
            model,
            seed = Seed,
            steps = Steps,
            cfg = Cfg,
            sampler_name = Sampler,
            scheduler = Schedule,
            positive,
            negative,
            latent_image = latent,
            denoise = edit ? Strength : 1.0
        });
        var images = Add("8", "VAEDecode", new { samples, vae });
        if (mask != null) images = Add("17", "ImageCompositeMasked", new { destination = pixels, source = images, x = 0, y = 0, resize_source = false, mask });
        Add("9", "SaveImage", new { images, filename_prefix = "star_" + Seed + "_" + request });
        return g;
    }
}

