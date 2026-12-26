# Starbright 0.8.0  ✦  Moonleaf Atelier

Starbright is a Windows desktop app for generating and editing illustrations locally with Anima-Gem. Queue variations, compare seeds and revisit saved settings in your gallery.

## Windows setup

1. Extract [Starbright-Windows.zip](https://github.com/Mapleine/Starbright/releases/latest) into a writable folder. Install the x64 .NET 8 Desktop Runtime. This version checks specifically for an **NVIDIA RTX 4070 SUPER** with the NVIDIA driver and nvidia-smi.
2. Open **Starbright.exe → Settings (gear) → Shared models**. Choose the trusted ComfyUI Windows portable folder that contains both `python_embeded\python.exe` and `ComfyUI\main.py`. Starbright runs code from that installation. You can still use **History**, the Library and local editing tools without a working engine.
3. If your weights live elsewhere, choose the **models folder** that contains `diffusion_models`, `text_encoders`, `vae` and `loras`. Click **Recheck** after adding files. Hover over an entry to see the resolved path. Quick sketch needs these four files.

| Subfolder | File |
|---|---|
| `diffusion_models` | `Anima-Gem-2.9B-v3.safetensors` |
| `text_encoders` | `qwen_3_06b_base.safetensors` |
| `vae` | `qwen_image_vae.safetensors` |
| `loras` | `Anima-Gem-2.9B-Turbo-LoRA.safetensors` |

The setup panel checks file presence. **Check installation** in the same panel runs a read-only preflight for the runtime, models, adapters, your selected workflow and the RTX 4070 SUPER's state, and offers **Copy report** with fixed status labels only — no paths, filenames or prompts. A real render also requires a compatible GPU, driver, runtime and working nodes. Character references need `anima-role-ref-kv` and its v3.1 adapter. High detail needs `comfyui-anima-3-8B` and its separate weights.

Folder choices save immediately in `Starbright.paths.json` beside the executable and apply to both the studio and CLI. **Unload model** in Settings before changing folders. **Use automatic** resets one choice. **Reset folders** removes both overrides. In automatic mode the runtime comes from an absolute `STARBRIGHT_COMFY_ROOT` or `ComfyUI_windows_portable` beside the app. Models come from `Models` beside the app when present. Missing weights fall back individually to `ComfyUI\models` inside the runtime. When moving to a different machine choose trusted folders there. Leave the paths file out of shared copies.

Keep the companion DLL and runtime files together. The app uses the installed .NET 8 Desktop Runtime, NVIDIA driver and shared ComfyUI installation. Your existing Gallery stays beside the executable.

For native 2K, add `anima_native_2k_v1.safetensors` for 2.9B or `anima_native_2k_gem38b_v1.safetensors` for 3.8B under loras. Direct 3.8B character reference needs a 52-block compatible anima-role-ref-kv node. Canvas enlargement and background removal require RealESRGAN_x4plus_anime_6B.pth under upscale_models and birefnet.safetensors under background_removal respectively.

When upgrading, close the app and back up the entire Gallery directory first. Keep it next to the new executable to retain pictures and library data.

## Start here

**Guide** in the top bar or **F1** opens a short tour. Choose **Illustrated quick start** to see the [illustrated walkthrough](QuickStart.html) in your browser. They work offline. Click a number to highlight the matching instruction. Dismiss the welcome strip with × whenever you like.

For one picture, change a few words under **Prompt** and click **Generate artwork**. Try **Quick sketch** first. **Refine** below the preview prepares a more detailed copy. **Wardrobe** beside Reference image lets you try the same character in a new outfit.

## Moving between pictures in 0.8.0

- **Quick save**, **Ctrl+S** and right-click → **Save to Library** keep the picture with both prompts in **Library → Saves**. **Restore** recalls the painting's exact seed and settings when available. **With my edits** recalls your edited form. Older quick saves only contain the information originally stored. Keep the Gallery/Studio folder with your pictures.
- **History** keeps loading older pictures as you scroll. Open a tile, then wheel over the picture or use the arrows to recall earlier or later matches across batches. This replaces the prompt and settings. Quick save any edits first.
- Ten small stars twinkle while the workspace is active. Opening a panel or switching windows pauses them. Turn on **Settings → Simple visuals** for the quieter sky.

- Right-click the picture → **Send to → Sketchbook**. Sent pictures and Library pictures appear together under **Saves**. Remove a pin from its context menu, or remove a Library save from Library. **Send to → Create character** attaches the picture and opens the name field.
- **Browse** in Sketchbook or History opens a full-size viewer. Use the wheel, arrows or Previous and Next. Ctrl + wheel zooms. **Pick** toggles your Sketchbook selection. **Open in studio** loads the picture. Close returns to the sheet. Right-click a tile → **View full size** to start there.
- **Original** above the picture opens the saved input. New text-only batches also remember what was on the canvas when queued. That snapshot is for viewing only. **Use original** brings it back as a reference. Keep Gallery/Studio with the pictures.
- The activity strip shows the current model and stage even if you edit the next prompt. The queue blocks new generation during startup and model changes. **Cancel load** stops the switch and holds the unfinished job for review. **Clear queue** removes waiting work immediately, leaving the active batch and saved pictures alone.
- Open **Wardrobe** and scroll to a character. **Delete wardrobe only** removes its saved outfit and identity edits. **Delete character** removes the profile and its wardrobe. Both require confirmation. Shared input snapshots remain for earlier pictures.
- To turn off hover motion, workspace sparkles and activity lights, tick **Settings → Simple visuals** and save. Starbright also honors the Windows animation preference.

## New in 0.8

- **Check installation** — In **Settings → Shared models**, the new button runs a read-only preflight: runtime files, base models, required adapters, optional tools, the selected workflow and the RTX 4070 SUPER's state (ready, busy, unknown, unsupported or timed out). **Retry** and **Copy report** sit below the results. The copied report uses only fixed labels and status codes, the app and driver versions and a coarse memory band — no paths, filenames, device identifiers, prompts or exception text. Nothing is started, installed or changed. Missing optional tools (background removal, 4× enlargement) never block basic generation, and node checks stay "Not checked" in this read-only release.
- **Folder selection** — Pick the trusted ComfyUI Windows portable folder and, if needed, a separate models folder in **Settings → Shared models**. Choices save immediately in `Starbright.paths.json` beside the executable and apply to both the studio and the CLI. Unload the model before changing folders; **Use automatic** resets one choice and **Reset folders** removes both overrides.
- **Canvas undo without a limit** — Canvas keeps full undo and redo with lossless, disk-backed frames. On a 2560 × 1408 edit, private memory measured about +53 MiB after resizing and +49 MiB after undoing everything, against +246 and +247 MiB before. Temporary files grow with history and are cleaned up when the editor closes.
- **History and the queue** — History recycles picture tiles as you scroll and now pages backward smoothly, including a partial last page. Reopening a Polish comparison from History by its job ticket works after a restart without starting the GPU. The queue core was refactored behind the same journal format, and saving the queue now retries a brief Windows file lock instead of reporting "Change not applied".

## New in 0.7

- **Reuse** sits opposite Quick save. **Refine**, **Polish** and **Canvas** are below the picture. Canvas shows the current GPU stage and tells you when the edited copy is ready to export. Find **Render details** in Settings. Right-click a result to organize it or pin a comparison.

- **Native 2K sizes** — **2560 × 1408** (16:9), **1408 × 2560** (9:16), **1792 × 2688** (2:3) and **2688 × 1792** (3:2) are available with Quick sketch, Balanced and High detail. Starbright adds the native-2K LoRA that matches the model automatically (28L for 2.9B, 52L for 3.8B), so linework stays crisp at full size and either orientation works. Quick sketch takes about 15–20 seconds and Balanced about 1.5–2 minutes on the 4070 SUPER; High detail is a final render at about 3–4 minutes. 2K needs roughly 8–11 GB of VRAM, so close other GPU apps; Reference, pose and combined references stay on standard sizes.
- **Polish** on the bottom bar or picture menu. Brush over a hand, face, eye, seam or background gap, choose a preset (Hand, Face, Hair, Background, Clothing) or write what belongs there, then Polish paints four quick repairs at 12 steps and 0.55 strength. Feather is 16 px by default (adjustable 0–48) so the repair fades into its surroundings; pixels where the final feathered mask is zero stay byte-identical, while the feather rim blends repaired pixels over the original by mask alpha. On 2K pictures Polish automatically repairs a padded, 64-px-aligned local crop around the strokes at about 0.6–1.2 MP and composites it back at full resolution; large masks or little available context use the full 2K canvas instead. All four candidates and the original stay in History; click a candidate to keep it, or right-click one to **View full size** (scroll to zoom, drag to pan, Fit/±), **Compare with original** (wipe slider), **Keep this repair** or **Copy image** without picking it first.
- **Direct 3.8B character reference** — Reference mode on High detail can now use the 52-block Role Ref node directly on 3.8B with no draft pass (about 40 seconds at 1024² once the model is loaded). This is the default in the Reference guide panel; **Draft, then 3.8B finish** keeps the earlier two-stage look. Restored older recipes keep their saved draft path. Pose and combined references remain experimental.

## New in 0.6

- Type part of a tag in Prompt. Click a suggestion or press Tab to accept the first. Escape dismisses suggestions. Type a comma for related ideas. Ranking uses starred tags, common themes and short phrases that appear together in up to 200 recent local runs with saved images. No training or external service is involved.
- **Saved & recent** beside Prompt saves named positive and negative pairs. Search either side. Use both or just one without changing the seed or references. These pairs live inside your Gallery/Studio/library.json.
- **Wardrobe → Surprise me** shuffles only checked fields. Untick anything you want to keep. Identity text and the reference stay fixed, though generated details can drift. Save and apply when happy.
- **Stop queue** immediately interrupts painting. **Pause after picture** waits for the current picture and releases the graphics card. The gold number above the picture shows its position in the batch. A resumed 0.6 batch keeps its numbering.
- **Canvas** offers drag-to-frame square avatars, desktop and phone crops. **Monochrome** adds contrast and two screentone sizes. Inspect, undo or export a PNG before closing the canvas.

## Sketchbook

1. Write your prompt, choose a size and optionally attach a reference. Open **Sketchbook** and choose **Make drafts** for 4, 8, 12 or 16 consecutive seeds. The sheet uses six-step Turbo with its default adapter even when your main model is 3.8B.
2. Choose **Recent images** for the last 36 results from any model, or **Saves** for Library pictures, pinned pictures and named settings. Click thumbnails to mark your picks in gold. Right-click to inspect a draft at full size. **Finish settings** lets you change the number of steps, change strength or replace the prompt for all your picks. The defaults keep each draft’s prompt and use 30 steps at 32% change.
3. Choose **Refine picks** for high detail or **Faster finish** for balanced copies. Each result keeps a link to its draft in **Settings → View parent**. Drafts remain in History. Reopen a group from any of its drafts via **Settings → Open contact sheet**. Selections last while that sheet is open.

## A first session

1. Choose **History → Example** to recall *The Starlit Library*. Start on **Quick sketch · Turbo**. Try replacing “grand magical library” with “glass conservatory full of blue roses”.
2. Press **Ctrl + Enter** to paint. Scroll down and leave **Starting number (seed)** blank for a fresh starting seed each time, type one to lock it, or click **Lock preview seed**. A batch makes 1–64 images with consecutive seeds.
3. **Generate artwork** starts now. Change the form while it paints and click **Add to queue**. To prepare several jobs choose **Queue → Build queue first**, add each job, then **Resume**. Reorder, duplicate or edit waiting jobs. Editing pauses the queue. **Stop queue** (Esc with the drawer closed) pauses the unfinished batch and waiting jobs. **Queue → Clear queue** removes waiting jobs only. **Release GPU after this image** finishes the current picture before pausing and unloading. Use **Settings → Unload model** while idle.
4. Click the side arrows or press Left and Right outside an input to cycle through this session. The form stays put. While a picture is painting, the workspace follows each new result to the latest saved image and the arrows unlock when it finishes. Click the artwork to zoom with the wheel and drag to pan. For two images, choose **Right-click → Pin for comparison**, find another image, then **Right-click → Compare with pinned**.
5. **Reuse** attaches the preview as input. Right-click for settings recall, input comparison or **Organize picture** (collection, favorite and rating). Find the parent under **Settings → Render details**. Click Save for catalog changes. Search **History** by prompt, collection, model or seed. Selecting a thumbnail restores the individual render and its exact seed. The app opens on the library illustration. Your latest work is first in History. Right-click a preview or history tile for four subtle variations, a fresh-seed retry, retouch, settings recall or clipboard copy. Variations use the pictured result at 28% change and preserve the parent.

The desktop queue saves up to 128 waiting jobs plus the active batch in Gallery/Studio/queue.json. After a restart, review the paused queue and choose **Resume**. Each finished PNG advances the checkpoint. Work resumes at the first unfinished seed. Interrupted images start over from their recipe. Keep Gallery/Studio with the images and avoid running older versions on a live queue. If a snapshot is unreadable, look for a preserved queue.corrupt file there. CLI jobs are separate.

If a queue change cannot be saved, the waiting list stays intact. Check available space and write access to `Gallery/Studio/queue.json`, then repeat the change. If another program locked the queue at startup, close it and choose **Queue → Retry loading queue**. Recovered work stays paused.

## Returning to a project

- Right-click a Polish candidate in History or on the canvas and select **Compare repairs**. This finds repairs from that job, even across a pause and restart. Right-click a candidate to compare with the saved input. For an imported original keep the Gallery/Studio snapshots.

- **Queue → Session log** finds runs by prompt, seed, model or outcome. Choose **View last picture** to see the last image from that run. **Restore** loads the original batch into the form, including its starting number. Check Pictures before generating. For unfinished work, use **Resume** in Queue.
- On a saved picture, **Settings → Related pictures** shows the original and its connected drafts, variations and finishes. Click an entry to see it on the canvas. This uses the links in the PNGs, so keep the Gallery folder structure intact.
- New jobs go in front of waiting jobs by default. The active batch finishes first. Toggle **New jobs first** in Queue to append instead for this session. **First** moves a waiting job to the front. **Group by model** appears when grouping waiting jobs can save a model change. Clicking it reorders those jobs. Check the list before resuming. Missing saved references, masks or model files pause the line. Restore the missing files and click **Resume**.
- **Settings → Release when the queue finishes → Save settings** frees the graphics card after the last waiting picture. **Free the graphics card when Elodie opens** is optional and off by default. It watches for a new Elodie window process while Starbright is open. Wait for **Model unloaded** before using the GPU in Elodie. Come back and resume manually. This only controls Starbright.
- The session log starts with 0.5 desktop work. Each entry in **Gallery/Studio/runs.jsonl** includes prompt, settings, outcome and references to stored files. Consider this folder private. History still includes earlier pictures. CLI jobs stay separate.

## Generation

| Model | Defaults | Controls |
|---|---|---|
| 2.9B Turbo | 6 steps, CFG 1, Euler / simple | Gem Turbo model-only LoRA at 1.0. Test 0.8 or 1.2 in the model panel. Negative prompts have no effect at CFG 1. |
| 2.9B Standard | 30 steps, CFG 4.5, Euler / SGM uniform | No LoRA. Also supports ER SDE / simple. Choose CFG from 3.5 to 5. |
| 3.8B | 30 steps, CFG 5, res_multistep / beta | Uses a separate loader and Qwen 3.5 encoder. Give it the 4070 SUPER to itself. |

Choose **Model settings and comparisons** below Seed or use the cog to reach generation settings. Selecting the Turbo adapter also selects its matched workflow. No legacy 2B style LoRA is mapped to Gem. **XY comparison** queues a fixed-seed grid of up to 4 × 4 jobs. Columns vary steps and rows vary Turbo strength, Standard CFG or Standard sampler pairs. On a result choose **Settings → See XY grid**. Select a cell to open it.

**Library → Saves → Save settings** saves a named copy of the full form including seed behavior and batch size. Apply a whole style or just its negative prompt. **Tags +** searches 261 built-in Japanese and English entries. On this workstation type at least two characters to also search 26,753 general Danbooru tags and their aliases. This optional, unfiltered text lookup uses General.tsv beside the app, derived from [TagComplete’s public CSV](https://github.com/DominikDoom/a1111-sd-webui-tagcomplete/blob/main/tags/danbooru.csv). It stays separate from your personal library. Press **Ctrl + Space** after a partial tag and Enter to accept the first result. Right-click to add to the negative prompt. Star a tag to keep it handy above the prompt (first six favorites). On 2.9B, select words and hold Ctrl while scrolling to change their weight. Use `{dawn|twilight|midnight}` for a seeded choice. The PNG stores the template and actual render prompt.

## Working from a picture

Drop or browse for a PNG, JPEG, TIFF or BMP, or reuse your preview. An imported picture appears in the workspace as your working image. Remove the input with × to return to the default preview. Match the aspect ratio first. Edits fit a center crop to the target and flatten transparency onto white. **Image to image** at 35% change is a starting point for gentle revisions. Click **Refine** under the picture. Choose **Prepare high detail** for 3.8B or **Prepare balanced** for Standard. Both start at 32% change with the preview attached. Try 18% for texture, 32% for small details, 52% for new clothing or 80% for a different interpretation. Change is the freedom to redraw, not a percentage of pixels. Check the prompt, then generate.

- **Polish** on the bottom bar or picture menu repairs a brushed area with four quick candidates (12 Turbo steps, 0.55 strength). Pick Hand, Face, Hair, Background or Clothing to fill the prompt, or edit it. Feather is 16 px by default and adjustable; pixels outside the feathered mask stay byte-identical and the feather rim blends the repair into the original. 2K pictures use an automatic padded local crop around the mask (960×1088, 832×768 and 960×960 measured on 4.82 MP and 3.6 MP sources) with the full-canvas 2K-LoRA path as automatic fallback for large masks. Compare candidates in the Polish panel; right-click a candidate for the full-size zoomable inspector, an original-vs-repair wipe comparison, Copy image, or Keep this repair. Every repair and the original stay in History. **Retouch** remains the manual path for user-chosen size, model and steps.

- **Retouch** from the picture menu, or choose **Inpaint** for an attached image. Paint what should change. Zoom with the wheel and pan with Space + drag. Fit resets the view. Hold H to hide the blue coverage. Feather softens the edge, negative expansion shrinks the mask and positive expansion grows it. Undo and redo affect brush strokes. Edit the positive and negative prompts under the brush tools. Quick sketch keeps negative text but ignores it when painting. Scroll for candidate count. **Use mask** applies your changes to the form. Generate to save new candidates. **Compare with input** gives you a draggable split for retouches and image-to-image results. The protected area is relative to the prepared, cropped input.
- Select **Character reference**, then click **Add a pose or adjust character**. Add a different pose picture by browsing, dropping it on the pose slot or choosing **Use preview**. Apply guides before painting. Both images share Role Ref v3.1 influence and resolution. Pose is experimental. Match the target framing and describe the action in words. Outfit, body shape and framing may transfer unexpectedly.
- **3.8B** character references now apply Role Ref directly on 3.8B with no draft pass. The Reference guide panel also offers **Draft, then 3.8B finish**, which uses a guided 2.9B draft first with Turbo or Standard, draft steps, a separate draft prompt and 10–90% change during refinement. A guided render saves both stages; use **Settings → Compare with draft** or **View draft**.
- Choose **Wardrobe → Use preview** or **Browse…**, give your character a name and click **Save and dress**. Enter identity, outfit, expression and scene separately. To return, click **Wardrobe** under that character’s name. **Save and apply** combines the fields in the main prompt while retaining the original profile. Expression and costume sheets use the last saved wardrobe and replace one field. Choose Balanced for direct 2.9B reference guidance or High detail for direct 3.8B reference guidance. Use Painting mode on the left for both Wardrobe and sheets. Each new character starts with an empty picture slot.
- For a Lalafell, use a full-body picture, put species and defining features in Identity, then try **Halfling**. Choose a preset to replace the build text, or type your own and choose **Save preset…**. Custom builds are available across characters. Edit the build and remove conflicting traits. A build skips secondary pose guidance and limits the strength of the detailed finish. The model can still change proportions.
- **Outpaint** fits the source to an inner crop and adds a 128-pixel border on all sides. Match the scene and use high change strength. Seams are possible.
- **Canvas** works on a copy. Flip horizontally, center crop, resize, inspect, undo or redo. Export PNG before leaving the canvas or attach your edit. To edit a separate file, attach it and right-click the workspace picture for **Edit attached reference**. GPU actions require an empty queue. Check progress beside Export PNG. Esc stops the current edit. When the preview is ready, export it to save the result. Real-ESRGAN anime 4× accepts up to 1,562,500 input pixels and 2,048 px per side. For transparent output run BiRefNet last, then Export PNG. Inspect fine edges and small props first.

## Engine and local data

**Settings** (the cog) defaults to keeping the engine available while the app is open. Loading starts with the first generation. Set a 1–1,440 minute idle timeout or release after every job or the entire queue, then Save settings. **Unload model** closes the idle private server. With the default setting, stopping a render keeps the worker and reusable model and adapter nodes available. Edits to the prompt recompute the relevant text conditioning. A new generation waits for the interrupted job to leave the backend queue. Switching model families, a failed engine or an unconfirmed interrupt can still require a restart. Canvas GPU tools can reuse the engine. GPU memory may shift between encoders, diffusion and decoding as needed, especially with 3.8B.

Starbright uses a private loopback port and the embedded Python in your configured ComfyUI portable folder. It checks the 4070 SUPER by UUID, refuses a cold start above 512 MiB, and checks for new compute processes and unexpected memory increases before warm images. These checks cannot reserve the GPU. Unload the model before launching another GPU app. Settings → Shared models lists installed weights and the active folders. The app zip omits model weights, gallery and optional General.tsv.

New jobs save to Gallery/Batch-… with an embedded recipe in each PNG. Keep older PNGs with their existing JSON. External editors can strip embedded data. Keep **Gallery/Studio** too. It contains the library, settings, collection marks and deduplicated reference and mask snapshots for presets, jobs and recall. Imported references remain there even if a job is removed. Older edits without saved inputs need reattachment. PNGs and JSON can expose prompts and workflow details. The latest engine log is **last-run.log**.

**Settings → Render details** shows engine setup separately from rendering, observed phase intervals, GPU usage at the preflight check and reused nodes. Setup includes worker switching when needed. First step is measured from submission preparation. Phase times are estimates from progress events. A dash means no corresponding event was observed. Memory shows the preflight sample.

### PNG files in use

Starbright shares gallery image reads for deletion. A Windows **COM Surrogate** lock can outlive the app while Explorer is building thumbnails. Close the affected Explorer window or turn off its preview pane and retry once thumbnails finish. If a lock persists, Resource Monitor → CPU → Associated Handles can locate the filename. Avoid ending unrelated COM processes.

## Programmatic use

Use the same executable in a terminal. Close the UI before CLI rendering. Inventory, catalog and inspection can run independently. The Windows executable writes JSON into a **new** report file. PowerShell's call with a pipeline waits for a GUI executable.

```powershell
.\Starbright.exe inventory - inventory.json | Out-Null
.\Starbright.exe catalog - catalog.json | Out-Null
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

For two guides, use Reference with an extra PoseInput. The final Prompt and Steps control refinement on Large.

```json
[{"Prompt":"A traveler reading a book in a meadow","Model":"Large","Mode":"Reference","Input":"character.png","PoseInput":"pose.png","Guide":{"Influence":1,"Megapixels":0.5625,"DraftModel":"Turbo","DraftSteps":6,"DraftPrompt":"Standing, reading an open book","Finish":0.32}}]
```

Names are case sensitive. Model accepts Turbo, Standard or Large. Mode accepts Text, Remix, Reference, Pose or Extend. Supply Input for every image mode. Inpainting uses the interactive editor. Other optional fields are Width, Height, Negative, Lora and Alternate (true selects ER SDE on Standard). Use a listed UI size, for example 1024 × 1024 or 896 × 1152. Native 2K sizes 2560 × 1408, 1408 × 2560, 1792 × 2688 and 2688 × 1792 are available on Turbo, Standard and Large; each loads the LoRA for its model (28L on 2.9B, 52L on 3.8B) and applies to Text, Remix, Inpaint and Extend only. For direct 3.8B character reference set `"Guide": {"Direct": true}`; omitting Direct keeps the guided draft path. The CLI validates requests before painting, runs the array sequentially through one engine and releases it on exit. Exit 0 means success, 1 means check the error report and 2 means an argument or report-path error. Completed renders stay in Gallery if a later job fails.

## Build and license

Run `./Build.ps1` in PowerShell on Windows with an SDK targeting net8.0-windows. The script builds Checks and packages the app in release/. Run `./Verify.ps1` after building for offline regression checks. Add `-Scale` to create a temporary 1,200-image Gallery and 6,000-entry log under `.work` and measure the History and prompt paths. Other direct Checks modes can start GPU jobs or need development fixtures. The engine log is in `Gallery/last-run.log`.

The app and bundled artwork are provided under the [MIT License](LICENSE). ComfyUI, custom nodes, models, adapters, drivers and the desktop runtime are supplied separately. Review their respective licenses before use or redistribution.
