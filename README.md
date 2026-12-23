# Starbright 0.2  ✦  Moonleaf Atelier

Starbright is a Windows desktop app for generating and editing illustrations locally with Anima-Gem. Queue variations, compare seeds and revisit saved settings in your gallery.

## Windows setup

1. Extract [Starbright-Windows.zip](https://github.com/Mapleine/Starbright/releases/latest) into a writable folder. Install the x64 .NET 8 Desktop Runtime. This version checks specifically for an **NVIDIA RTX 4070 SUPER** with the NVIDIA driver and nvidia-smi.
2. Supply your own trusted ComfyUI Windows portable installation. Place the ComfyUI_windows_portable folder beside Starbright.exe or set the STARBRIGHT_COMFY_ROOT environment variable to its absolute path before launching. The folder must contain python_embeded/python.exe and ComfyUI/main.py.
3. Open **Starbright.exe** and check **Cog → Shared models** for file locations. For Turbo, put Anima-Gem-2.9B-v3.safetensors in diffusion_models, qwen_3_06b_base.safetensors in text_encoders, qwen_image_vae.safetensors in vae and Anima-Gem-2.9B-Turbo-LoRA.safetensors in loras under ComfyUI/models. Reference workflows use anima-role-ref-kv and its v3.1 adapter. The larger model needs comfyui-anima-3-8B and its separate weights.

Keep the companion DLL and runtime files together. The app uses the installed .NET 8 Desktop Runtime, NVIDIA driver and shared ComfyUI installation. Your existing Gallery stays beside the executable.

## A first session

1. Choose **History → Example** to recall *The Starlit Library*. Start on **Anima-Gem 2.9B · Turbo**. Try replacing “grand magical library” with “glass conservatory full of blue roses”.
2. Press **Ctrl + Enter** to paint. Leave Seed blank for a fresh starting seed each time, type one to lock it, or click **Lock preview seed**. A batch makes 1–64 images with consecutive seeds.
3. Change the form while painting and click **Add to queue**. Each job captures the form, reference and mask. **Queue** holds up to 128 waiting jobs in memory. Pause takes effect between jobs. Edit pauses and loads a waiting row into the form. Change it, click Replace on that row and Resume. Use ↑ and ↓ to reorder. Stop cancels the active batch, keeps completed images and pauses waiting jobs. Esc closes a panel first, then stops painting.
4. Click the side arrows or press Left and Right outside an input to cycle through this session. The form stays put. Click the artwork to zoom with the wheel and drag to pan. For two images, choose **Tools → Pin for comparison**, find another image, then **Tools → Compare with pinned**.
5. **Reuse** attaches the preview as input. **Tools** also offers settings recall, comparison with the original input, the parent image, collection, favorite and rating. Click Save for catalog changes. Search **History** by prompt, collection, model or seed. Selecting a thumbnail restores the individual render and its exact seed. Opening the app restores the latest image but clears the seed.

## Generation

| Model | Defaults | Controls |
|---|---|---|
| 2.9B Turbo | 6 steps, CFG 1, Euler / simple | Gem Turbo model-only LoRA at 1.0. Test 0.8 or 1.2 in the model panel. Negative prompts have no effect at CFG 1. |
| 2.9B Standard | 30 steps, CFG 4.5, Euler / SGM uniform | No LoRA. Also supports ER SDE / simple. Choose CFG from 3.5 to 5. |
| 3.8B | 30 steps, CFG 5, res_multistep / beta | Uses a separate loader and Qwen 3.5 encoder. Give it the 4070 SUPER to itself. |

Click the small link beside Model or use the cog to reach generation settings. Selecting the Turbo adapter also selects its matched workflow. No legacy 2B style LoRA is mapped to Gem. **XY comparison** queues a fixed-seed grid of up to 4 × 4 jobs. Columns vary steps and rows vary Turbo strength, Standard CFG or Standard sampler pairs. On a result choose **Tools → See XY grid**. Select a cell to open it.

**Library → Styles** saves a named copy of the full form including seed behavior and batch size. Apply a whole style or just its negative prompt. **Tags +** searches 32 editable Japanese and English entries by text and category. Press **Ctrl + Space** after a partial tag in the prompt to search. Enter accepts the first suggestion. Default insertion uses English. Edit a tag to use its Japanese label or replace the negative prompt. Add longer fragments and star favorites. On 2.9B, select words in the prompt to apply emphasis. Use `{dawn|twilight|midnight}` to pick a phrase by seed. History keeps both the template and actual text in JSON.

## Working from a picture

Drop or browse for a PNG, JPEG, TIFF or BMP, or reuse your preview. Remove the input with ×. Match the aspect ratio first. Edits fit a center crop to the target and flatten transparency onto white. **Image to image** at 35% change is a starting point for gentle revisions. **Tools → Refine** sets up a Standard or 3.8B pass at 32% with the preview attached. Check the prompt, then generate.

- **Inpaint** opens a brush mask. Blue changes, the rest of the prepared image stays in place. Adjust the brush, erase, undo or redo, then use the mask. Changing size clears the mask.
- **Character reference** uses Role Ref v3.1 on either 2.9B model. Save a profile with an attached image and prompt via **Library → Characters**. Expression and costume sheets queue four same-seed variations. View them in the XY grid. A reference can carry over clothing or props. It cannot guarantee exact identity.
- **Pose reference** on Turbo uses the adapter's pose input. It can influence framing, clothing and body shape. It is experimental.
- **Outpaint** on Turbo fits the source to an inner crop and adds a 128-pixel border on all sides within the selected resolution. Match the original scene and use high change strength. This experimental workflow can leave seams.
- **Tools → Open canvas** works on a copy. Flip horizontally, center crop, resize, inspect, undo or redo. Export PNG before leaving the canvas or attach your edit. To edit a separate file, attach it and choose **Edit attached reference**. GPU actions require an empty queue. Real-ESRGAN anime 4× accepts up to 1,562,500 input pixels and 2,048 px per side. For transparent output run BiRefNet last, then Export PNG. Inspect fine edges and small props first.

## Engine and local data

**Cog → Keep Model Loaded** defaults to keeping the engine available while the app is open. Loading starts with the first generation. Set a 1–1,440 minute idle timeout or release after every job, then Save settings. **Release VRAM** cancels active work, pauses waiting jobs and closes the private server. Cancellation, generation errors, switching between 2.9B and 3.8B, and GPU canvas tools also release the old session. Turbo and Standard share the base weights. Canvas GPU tools release their own weights on completion.

Starbright uses a private loopback port and the embedded Python in your configured portable folder. It checks the 4070 SUPER by UUID, refuses a cold start above 512 MiB, and checks for new compute processes and unexpected memory increases before warm images. This is a guard, not a GPU reservation. Release VRAM before launching another GPU app. Cog → Shared models lists the installed weights. No model files are packaged.

Keep each Gallery PNG with its JSON. Keep **Gallery/Studio** too. It contains the library, settings, collection marks and deduplicated reference and mask snapshots for presets, jobs and recall. Imported references remain there even if a job is removed. Older edits without saved inputs need reattachment. PNGs and JSON can expose prompts and workflow details. The latest engine log is **last-run.log**.

## Programmatic use

Use the same executable in a terminal. Close the UI before CLI rendering. Inventory and inspection can run independently. The Windows executable writes JSON into a **new** report file. PowerShell's call with a pipeline waits for a GUI executable.

```powershell
.\Starbright.exe inventory - inventory.json | Out-Null
.\Starbright.exe render requests.json results.json | Out-Null
$first = (Get-Content results.json -Raw | ConvertFrom-Json).images[0].File
.\Starbright.exe inspect "Gallery\$first" details.json | Out-Null
```

Example **requests.json** with two independent jobs

```json
[
  {"Prompt":"Moonlit station, Japanese watercolor illustration","Seed":48213,"Count":2},
  {"Prompt":"White rabbit in a library","Model":"Standard","Steps":30,"Guidance":4.5}
]
```

For refinement, provide an actual input path relative to your working directory or an absolute path.

```json
[{"Prompt":"Moonlit station, fine linework","Model":"Large","Mode":"Remix","Input":"draft.png","Strength":0.32}]
```

Names are case sensitive. Model accepts Turbo, Standard or Large. Mode accepts Text, Remix, Reference, Pose or Extend. Supply Input for every image mode. Inpainting uses the interactive editor. Other optional fields are Width, Height, Negative, Lora and Alternate (true selects ER SDE on Standard). Use a listed UI size, for example 1024 × 1024 or 896 × 1152. The CLI validates requests before painting, runs the array sequentially through one engine and releases it on exit. Exit 0 means success, 1 means check the error report and 2 means an argument or report-path error. Completed renders stay in Gallery if a later job fails.


## Build and license

Run `./Build.ps1` in PowerShell on Windows with an SDK targeting net8.0-windows. The script builds Checks and packages the app in release/. Run `./Checks/bin/Release/net8.0-windows/Checks.exe ui` for UI checks. Other checks can start GPU jobs.

The app and bundled artwork are provided under the [MIT License](LICENSE). ComfyUI, custom nodes, models, adapters, drivers and the desktop runtime are supplied separately. Review their respective licenses before use or redistribution.
