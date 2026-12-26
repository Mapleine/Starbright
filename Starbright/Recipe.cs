namespace Starbright;

enum Edition { Turbo, Standard, Large }
enum Mode { Text, Reference, Remix, Inpaint, Pose, Extend }

record CropOptions(int X, int Y, int Width, int Height)
{
    public const int Alignment = 64;
    public void Validate(int canvasWidth, int canvasHeight)
    {
        if (X < 0 || Y < 0 || Width <= 0 || Height <= 0 ||
            X % Alignment != 0 || Y % Alignment != 0 || Width % Alignment != 0 || Height % Alignment != 0 ||
            (long)X + Width > canvasWidth || (long)Y + Height > canvasHeight ||
            (X == 0 && Y == 0 && Width == canvasWidth && Height == canvasHeight))
            throw new ArgumentException("Check the local repair crop.");
    }
}

record GuideOptions(double Influence = 1, double Megapixels = .5625, double Finish = .32,
    Edition DraftModel = Edition.Turbo, int DraftSteps = 6, string? DraftPrompt = null, bool? Direct = null)
{
    public void Validate()
    {
        if (!double.IsFinite(Influence) || Influence is < .5 or > 1.5 ||
            Megapixels is not (.25 or .5625 or 1) || !double.IsFinite(Finish) || Finish is < .1 or > .9 ||
            DraftSteps is < 1 or > 80 || DraftModel is not (Edition.Turbo or Edition.Standard) ||
            DraftPrompt != null && (string.IsNullOrWhiteSpace(DraftPrompt) || DraftPrompt.Length > 6000))
            throw new ArgumentException("Check reference influence, draft settings and refinement strength.");
    }
}

record Recipe(Edition Model, string Prompt, string Negative, int Width, int Height, long Seed,
              int Steps, Mode Mode = Mode.Text, double Strength = .55, double Lora = 1, double? Guidance = null, bool Alternate = false,
              GuideOptions? Guide = null, CropOptions? Crop = null)
{
    public const string Example = "A blonde young woman in a sapphire blue dress, white pinafore and black hair bow, reading a glowing storybook with a tiny white rabbit beside her. A grand magical library, vaulted stained-glass windows, floating golden stars, dreamy blue twilight, detailed Japanese fantasy anime illustration.";
    public const string Avoid = "worst quality, low quality, blurry, jpeg artifacts, watermark, signature, text, 3d, cgi, 2.5d, semi-realistic, photorealistic, plastic skin, bad anatomy, bad hands, extra fingers, fused fingers, missing fingers, mutated hands, deformed eyes";
    public static readonly string[] Models = ["Anima-Gem 2.9B  ·  Turbo", "Anima-Gem 2.9B  ·  Standard", "Anima-Gem 3.8B"];
    public static readonly (int W, int H)[] Sizes = [(1024, 1024), (832, 1216), (1216, 832), (896, 1152), (1152, 896), (768, 768), (512, 512), (1344, 768), (2560, 1408), (1408, 2560), (1792, 2688), (2688, 1792)];
    public const string Native2KFile = "anima_native_2k_v1.safetensors";
    public const string Native2K38File = "anima_native_2k_gem38b_v1.safetensors";
    public static bool Is2K(int w, int h) => (w, h) is (2560, 1408) or (1408, 2560) or (1792, 2688) or (2688, 1792);
    public bool Native2K => Is2K(Width, Height);
    public string? Native2KAdapter => !Native2K ? null : Model == Edition.Large ? Native2K38File : Native2KFile;
    public static int DefaultSteps(Edition model) => ModelCatalog.Get(model).Steps;
    public double Cfg => Guidance ?? ModelCatalog.Get(Model).Guidance;
    public string Sampler => Alternate ? "er_sde" : ModelCatalog.Get(Model).Sampler;
    public string Schedule => Alternate ? "simple" : ModelCatalog.Get(Model).Schedule;
    public string Checkpoint => ModelCatalog.Get(Model).Checkpoint;
    public const string TurboAdapter = "Anima-Gem-2.9B-Turbo-LoRA.safetensors";
    public string? Adapter => Model == Edition.Turbo ? TurboAdapter : null;
    public void Validate()
    {
        Guide?.Validate();
        Crop?.Validate(Width, Height);
        if (Crop != null && Mode != Mode.Inpaint)
            throw new ArgumentException("A local repair crop needs an inpaint recipe.");
        if (!Enum.IsDefined(Model) || !Enum.IsDefined(Mode) || !Sizes.Contains((Width, Height))
            || Steps is < 1 or > 80 || Seed < 0 || Strength is < .1 or > 1 || !double.IsFinite(Strength)
            || string.IsNullOrWhiteSpace(Prompt) || Negative == null)
            throw new ArgumentException("Check the prompt, size, steps and seed.");
        if (Is2K(Width, Height) && Mode is Mode.Reference or Mode.Pose)
            throw new ArgumentException("Native 2K is for new pictures and image edits. Use a standard canvas for a reference or pose.");
        if (Model == Edition.Turbo ? Lora is not (.8 or 1 or 1.2) : Lora != 1)
            throw new ArgumentException("Use a verified Gem Turbo LoRA strength on Turbo only.");
        if (!double.IsFinite(Cfg) || (Model == Edition.Standard ? Cfg is < 3.5 or > 5 : Alternate || Cfg != (Model == Edition.Turbo ? 1 : 5)))
            throw new ArgumentException("Unsupported sampler or guidance for this model.");
    }

    // A repair crop only applies to the mask that created it.
    public Recipe ForRemix() => this with { Mode=Mode.Remix, Crop=null, Guide=null };

    public Recipe Draft()
    {
        var options = Guide ?? new();
        return this with { Model = options.DraftModel, Steps = options.DraftSteps, Guidance = null,
            Prompt = options.DraftPrompt ?? Prompt, Guide = new(options.Influence, options.Megapixels) };
    }

    public Dictionary<string, object> Graph(string request = "", string prefix = "", bool paired = false)
    {
        Validate();
        if (paired && Mode != Mode.Reference) throw new ArgumentException("Add the pose to a character reference.");
        var guide = Guide ?? new();
        var g = new Dictionary<string, object>();
        object[] Add(string id, string type, object inputs)
        {
            g.Add(prefix + id, new { class_type = type, inputs });
            return [prefix + id, 0];
        }
        bool large = Model == Edition.Large, turbo = Model == Edition.Turbo;
        var model = large
            ? Add("1", ModelCatalog.Get(Model).Loader, new { model_name = Checkpoint })
            : Add("1", ModelCatalog.Get(Model).Loader, new { unet_name = Checkpoint, weight_dtype = "default" });
        var clip = Add("2", "CLIPLoader", new { clip_name = "qwen_3_06b_base.safetensors", type = large ? "stable_diffusion" : "cosmos", device = "default" });
        var vae = Add("3", "VAELoader", new { vae_name = "qwen_image_vae.safetensors" });
        var qwen = large ? Add("14", "AnimaQwen35Loader", new { qwen35_model = "qwen35_4b.safetensors" }) : null;
        object[] Encode(string id, string text) => large
            ? Add(id, "Anima38BV2Prompt", new { model, native_clip = clip, qwen35_clip = qwen, prompt = text })
            : Add(id, "CLIPTextEncode", new { text, clip });
        var positive = Encode("4", Prompt);
        var negative = Encode("5", Negative);
        bool local = Mode == Mode.Inpaint && Crop != null;
        if (Native2K && !local) model = Add("20", "LoraLoaderModelOnly", new { model, lora_name = Native2KAdapter, strength_model = 1.0 });
        if (turbo) model = Add("10", "LoraLoaderModelOnly", new { model, lora_name = Adapter, strength_model = Lora });
        var fullPixels = Mode == Mode.Text ? null : Add("11", "LoadImage", new { image = "source.png" });
        var pixels = fullPixels;
        bool reference = Mode is Mode.Reference or Mode.Pose;
        bool guided = large && reference && !(Mode == Mode.Reference && guide.Direct == true);
        if (guided)
        {
            foreach (var node in Draft().Graph(request, "draft", paired))
                g.Add(node.Key, node.Value);
            pixels = ["draft8", 0];
        }
        else if (reference)
        {
            var inputs = new Dictionary<string, object>
            {
                ["model"]=model, ["vae"]=vae, ["adapter"]=ModelCatalog.Role,
                ["inject"]="cond only", ["ref_megapixels"]=guide.Megapixels, ["sigma"]="auto",
                [Mode == Mode.Pose ? "pose_image" : "image"]=pixels!, ["strength"]=guide.Influence, ["backend"]="native"
            };
            if (paired) inputs["pose_image"]=Add("19","LoadImage",new {image="pose.png"});
            model = Add("12", "AnimaRoleRefKVApply", inputs);
        }
        bool edit = guided || Mode is Mode.Remix or Mode.Inpaint or Mode.Extend;
        object[]? mask = null;
        if (Mode == Mode.Extend)
        {
            pixels = Add("18","ImagePadForOutpaint",new {image=pixels,left=128,top=128,right=128,bottom=128,feathering=0});
            mask = ["18",1];
        }
        if (local)
        {
            var crop = Crop!;
            pixels = Add("21", "ImageCrop", new { image = fullPixels!, width = crop.Width, height = crop.Height, x = crop.X, y = crop.Y });
        }
        var latent = edit ? Add("6", "VAEEncode", new { pixels, vae }) :
            large ? Add("6", "EmptySD3LatentImage", new { width = Width, height = Height, batch_size = 1 }) :
            Add("6", "CosmosPredict2ImageToVideoLatent", new { width = Width, height = Height, length = 1, batch_size = 1, vae });
        if (Mode == Mode.Inpaint)
        {
            var fullMask = Add("15", "LoadImageMask", new { image = "mask.png", channel = "red" });
            mask = local
                ? Add("22", "CropMask", new { mask = fullMask, x = Crop!.X, y = Crop.Y, width = Crop.Width, height = Crop.Height })
                : fullMask;
        }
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
            denoise = guided ? guide.Finish : edit ? Strength : 1.0
        });
        var images = Add("8", "VAEDecodeTiled", new { samples, vae, tile_size=512, overlap=64, temporal_size=64, temporal_overlap=8 });
        if (mask != null)
            images = local
                ? Add("17", "ImageCompositeMasked", new { destination = fullPixels, source = images, x = Crop!.X, y = Crop.Y, resize_source = false, mask })
                : Add("17", "ImageCompositeMasked", new { destination = pixels, source = images, x = 0, y = 0, resize_source = false, mask });
        Add("9", "SaveImage", new { images, filename_prefix = "star_" + prefix + Seed + "_" + request });
        return g;
    }
}
