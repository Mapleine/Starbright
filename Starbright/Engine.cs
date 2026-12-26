using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;

namespace Starbright;

record Update(string Stage, int Index = 0, int Step = 0);
record Print(Recipe Recipe, string File, double Seconds, DateTime Created, Job? Settings = null,
    RenderMetrics? Metrics=null, string? DraftFile=null);

sealed class Engine(string folder, Installation? installation = null) : IAsyncDisposable, IQueueEngine
{
    internal Installation Paths { get; set; } = installation ?? Installation.Load(AppContext.BaseDirectory);
    internal const string Gpu = "RTX 4070 SUPER";
    internal const int ColdLimit = 512;

    internal static Task<string> GpuSnapshot(CancellationToken cancel) =>
        QueryGpu("--query-gpu=driver_version,name,uuid,memory.used,memory.total", cancel);

    static async Task<string> QueryGpu(string arguments, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var exe = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(exe)) throw new InvalidOperationException("nvidia-smi is missing. Check the NVIDIA driver for your 4070 SUPER.");
        using var smi = Process.Start(new ProcessStartInfo(exe, arguments + " --format=csv,noheader,nounits")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var output = await smi.StandardOutput.ReadToEndAsync(timeout.Token);
            await smi.WaitForExitAsync(timeout.Token);
            if (smi.ExitCode != 0) throw new InvalidOperationException("Cannot check GPU usage. Check your NVIDIA driver.");
            return output;
        }
        catch (OperationCanceledException)
        {
            try { if (!smi.HasExited) smi.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { Trace.WriteLine(ex); }
            if (cancel.IsCancellationRequested) throw;
            throw new TimeoutException("nvidia-smi did not respond within 12 seconds. Check your NVIDIA driver.");
        }
    }

    internal static async Task<(string Device, int Used)> DeviceInfo(CancellationToken cancel)
    {
        var output = await QueryGpu("--query-gpu=name,uuid,memory.used", cancel);
        var fields = output.Split('\n').FirstOrDefault(l => l.Contains(Gpu))?.Split(',', StringSplitOptions.TrimEntries);
        if (fields?.Length != 3 || !fields[1].StartsWith("GPU-") || !int.TryParse(fields[2], out int used))
            throw new InvalidOperationException("Could not verify the RTX 4070 SUPER. Check your NVIDIA driver.");
        return (fields[1], used);
    }

    ProcessStartInfo Launch(string work, int port, string device, bool large)
    {
        var start = new ProcessStartInfo(Path.Combine(Paths.Root, @"python_embeded\python.exe"))
        {
            WorkingDirectory = Paths.Root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var arg in new[]{"-B","-s","ComfyUI/main.py","--windows-standalone-build","--disable-auto-launch",
            "--offline","--disable-assets","--listen","127.0.0.1","--port",port.ToString(),"--database-url","sqlite:///:memory:",
            "--input-directory",work,"--output-directory",Path.Combine(work,"output"),
            "--user-directory",Path.Combine(work,"user"),"--temp-directory",work,"--disable-all-custom-nodes"})
            start.ArgumentList.Add(arg);
        var config = Path.Combine(work,"weights.yaml");
        File.WriteAllText(config,JsonSerializer.Serialize(new { starbright = new {
            base_path=Paths.ModelRoot, is_default=true, diffusion_models="diffusion_models", loras="loras",
            text_encoders="text_encoders", vae="vae", background_removal="background_removal", upscale_models="upscale_models" } }));
        start.ArgumentList.Add("--extra-model-paths-config");
        start.ArgumentList.Add(config);
        start.ArgumentList.Add("--cache-lru");
        start.ArgumentList.Add("32");
        if (!large) start.ArgumentList.Add("--disable-dynamic-vram");
        start.ArgumentList.Add("--whitelist-custom-nodes");
        start.ArgumentList.Add("anima-role-ref-kv");
        if (large) start.ArgumentList.Add("comfyui-anima-3-8B");
        start.Environment["CUDA_VISIBLE_DEVICES"] = device;
        start.Environment["HF_HUB_OFFLINE"] = "1";
        start.Environment["PYTHONUTF8"] = "1";
        return start;
    }

    static async Task Ready(Process server, HttpClient client, string work, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalMinutes < 3)
        {
            token.ThrowIfCancellationRequested();
            if (server.HasExited) throw new InvalidOperationException("The local engine stopped during startup. See last-run.log.");
            try
            {
                var stats = await client.GetFromJsonAsync<JsonElement>("system_stats", token);
                if (!stats.GetProperty("system").GetProperty("argv").EnumerateArray().Any(a => a.GetString() == work)
                    || !stats.GetProperty("devices")[0].GetProperty("name").GetString()!.Contains(Gpu))
                    throw new InvalidOperationException("Could not confirm a private session on the 4070 SUPER.");
                return;
            }
            catch (HttpRequestException) { await Task.Delay(300, token); }
        }
        throw new TimeoutException("ComfyUI did not start within three minutes. See last-run.log.");
    }

    readonly SemaphoreSlim gate = new(1);
    Process? server;
    Microsoft.Win32.SafeHandles.SafeFileHandle? job;
    HttpClient? http;
    StreamWriter? log;
    string work = "";
    bool large, disposed, ready, submitting;
    string? submitted;
    public int Interrupts { get; private set; }
    public int? Pid
    {
        get
        {
            try { return server is { HasExited: false } live ? live.Id : null; }
            catch (InvalidOperationException) { return null; }
        }
    }
    public bool? ActiveLarge => Pid==null?null:large;
    public int Starts { get; private set; }
    public string[] Cached { get; private set; } = [];
    public const int MaxBatch = 64;

    async Task Start(bool big, Action<Update> progress, CancellationToken token)
    {
        if (Paths.Problem is string message) throw new InvalidOperationException(message);
        progress(new("Checking graphics card"));
        var (device, used) = await DeviceInfo(token);
        if (used > ColdLimit) throw new InvalidOperationException($"The 4070 SUPER is busy ({used:N0} MiB in use). Finish other GPU jobs before trying again.");
        lastUsage = used;
        baseline = await Processes(device, token);
        large = big;
        work = Path.Combine(folder, ".run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(work, "user"));
        Directory.CreateDirectory(Path.Combine(work, "output"));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(45) };
        job = SessionJob.Create();
        var sink = log = new StreamWriter(Path.Combine(folder, "last-run.log")) { AutoFlush = true };
        void Log(object sender, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            try { lock (sink) sink.WriteLine(e.Data); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        }
        progress(new("Starting local engine"));
        token.ThrowIfCancellationRequested();
        server = Process.Start(Launch(work, port, device, large)) ?? throw new IOException("Could not start ComfyUI.");
        SessionJob.Track(job, server);
        server.OutputDataReceived += Log;
        server.ErrorDataReceived += Log;
        server.BeginOutputReadLine();
        server.BeginErrorReadLine();
        await Ready(server, http, work, token);
        // Startup can take minutes. A new external process may have arrived
        // since the cold check. The worker's own initial allocation is expected.
        EnsureExclusive(await Processes(device, token), baseline, server.Id);
        ready=true;
        Starts++;
    }

    async Task Stop()
    {
        try
        {
            if (server != null)
            {
                if (!server.HasExited) server.Kill(true);
                await server.WaitForExitAsync();
            }
        }
        finally
        {
            ready=false; submitted=null; submitting=false;
            job?.Dispose(); job = null;
            server?.Dispose(); server = null;
            http?.Dispose(); http = null;
            try { log?.Dispose(); }
            catch (IOException ex) { Trace.WriteLine(ex); }
            log = null;
            try { if (Directory.Exists(work)) Directory.Delete(work, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e); }
            work = "";
        }
    }

    public async Task Release(bool closing = false)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { disposed |= closing; await Stop().ConfigureAwait(false); }
        finally { gate.Release(); }
    }
    public ValueTask DisposeAsync() => new(Release(true));

    HashSet<int> baseline = [];
    int lastUsage;
    static async Task<HashSet<int>> Processes(string device, CancellationToken token)
    {
        var output = await QueryGpu("--query-compute-apps=gpu_uuid,pid", token);
        return output.Split('\n').Where(l => l.StartsWith(device + ",")).Select(l => int.Parse(l.Split(',')[1])).ToHashSet();
    }

    internal static void EnsureExclusive(HashSet<int> pids, HashSet<int> baseline, int worker)
    {
        if (pids.Any(id => id != worker && !baseline.Contains(id)))
            throw new InvalidOperationException("Another process started on the 4070 SUPER. Finish that work before continuing.");
    }

    async Task CheckOtherJobs(CancellationToken token)
    {
        var (device, used) = await DeviceInfo(token);
        EnsureExclusive(await Processes(device, token), baseline, server!.Id);
        if (used > lastUsage + 512)
            throw new InvalidOperationException("GPU usage changed. Finish other work on the 4070 SUPER before continuing.");
        lastUsage = used;
    }

    public async Task Run(Recipe first, int count, byte[]? source, byte[]? mask,
        Action<Update> progress, Action<Print> saved, CancellationToken token, bool immediate = false, Job? settings = null, byte[]? pose = null)
    {
        first.Validate();
        ModelCatalog.Check(first, Paths);
        if ((settings?.PoseSource != null) != (pose != null) || pose != null && first.Mode != Mode.Reference)
            throw new ArgumentException("Check the paired pose image.");
        if (count is < 1 or > MaxBatch || first.Seed > long.MaxValue - (count - 1)) throw new ArgumentException($"Use 1–{MaxBatch} images and a smaller seed.");
        if (first.Mode != Mode.Text && source == null || first.Mode == Mode.Inpaint && mask == null)
            throw new ArgumentException("Supply the reference and paint an area first.");
        await gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var setup = Stopwatch.StartNew();
            bool big = first.Model == Edition.Large;
            if (server != null && (server.HasExited || large != big))
            {
                progress(new("Releasing previous model"));
                await Stop();
            }
            bool cold = server == null;
            if (cold) await Start(big, progress, token);
            else await Ready(server!, http!, work, token);
            if (source != null) await File.WriteAllBytesAsync(Path.Combine(work, "source.png"), source, token);
            if (mask != null) await File.WriteAllBytesAsync(Path.Combine(work, "mask.png"), mask, token);
            if (pose != null) await File.WriteAllBytesAsync(Path.Combine(work,"pose.png"),pose,token);
            string batch = $"Batch-{DateTime.Now:yyyyMMdd-HHmmss-fff}-" + Guid.NewGuid().ToString("N")[..8];
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!cold || i > 0) await CheckOtherJobs(token);
                var recipe = first with { Seed = first.Seed + i,
                    Prompt = Studio.Expand(first.Prompt, first.Seed + i),
                    Guide = first.Guide?.DraftPrompt is string prompt
                        ? first.Guide with { DraftPrompt = Studio.Expand(prompt,first.Seed+i) } : first.Guide,
                    Negative = Studio.Expand(first.Negative, first.Seed + i) };
                var trace = new RenderTrace(cold && i==0,setup.Elapsed.TotalSeconds);
                var timer = Stopwatch.StartNew();
                progress(new(cold && i == 0 ? "Loading model" : "Preparing image", i));
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(20));
                var graph=recipe.Graph(Guid.NewGuid().ToString("N"),paired:pose!=null);
                string? draftName=null;
                var filename = await Generate(http!, graph, u => { trace.Observe(u); progress(u with { Index = i }); },
                    timeout.Token, name=>draftName=name);
                token.ThrowIfCancellationRequested();
                var metrics=trace.Finish(Cached,lastUsage);
                var seconds=timer.Elapsed.TotalSeconds;
                string? draftFile=null;
                if(draftName!=null)
                {
                    draftFile=Path.Combine(batch,$"{i+1:00}-{recipe.Seed}-draft.png");
                    var draftJob=settings==null?null:settings with { Recipe=first.Draft(),Ticket=null,
                        Count=1,BatchOffset=0,Grid=null,Cell=null,Label="Guided draft" };
                    var draft=new Print(recipe.Draft(),draftFile,metrics.DraftSeconds??0,DateTime.Now,draftJob);
                    PrintStore.Save(Path.Combine(work,"output",draftName),folder,draft);
                }
                var print = new Print(recipe, Path.Combine(batch, $"{i+1:00}-{recipe.Seed}.png"), seconds, DateTime.Now, settings,metrics,draftFile);
                PrintStore.Save(Path.Combine(work, "output", filename), folder, print);
                // A committed PNG must advance the journal even when diagnostics fail.
                saved(print);
                try { lock (log!) log.WriteLine($"Cached nodes: {string.Join(",",Cached)}"); }
                catch (IOException ex) { Trace.WriteLine(ex); }
                lastUsage = (await DeviceInfo(token)).Used;
                setup.Restart();
            }
            File.Delete(Path.Combine(work, "source.png"));
            File.Delete(Path.Combine(work, "mask.png"));
            File.Delete(Path.Combine(work, "pose.png"));
            if (immediate) { progress(new("Releasing GPU")); await Stop(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await CancelAndDrain();
            throw;
        }
        catch { await Stop(); throw; }
        finally { gate.Release(); }
    }

    public const string Upscaler = "RealESRGAN_x4plus_anime_6B.pth";
    public async Task<byte[]> Asset(byte[] image, bool upscale, Action<Update> progress, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (server is {HasExited:true}) await Stop();
            if (server == null) await Start(false,progress,token);
            else await CheckOtherJobs(token);
            await File.WriteAllBytesAsync(Path.Combine(work,"source.png"),image,token);
            var graph = new Dictionary<string,object>();
            object[] Node(string id,string type,object inputs)
            {
                graph[id]=new {class_type=type,inputs};
                return [id,0];
            }
            var pixels=Node("1","LoadImage",new {image="source.png"});
            object[] result;
            if (upscale)
            {
                var model=Node("2","UpscaleModelLoader",new {model_name=Upscaler});
                result=Node("3","ImageUpscaleWithModel",new {upscale_model=model,image=pixels});
            }
            else
            {
                var model=Node("2","LoadBackgroundRemovalModel",new {bg_removal_name="birefnet.safetensors"});
                var mask=Node("3","RemoveBackground",new {bg_removal_model=model,image=pixels,resolution=1024});
                result=Node("4","MaskToImage",new {mask});
            }
            Node("9","SaveImage",new {images=result,filename_prefix="star_asset"});
            progress(new(upscale ? "Upscaling 4×" : "Removing background"));
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromMinutes(10));
            string name=await Generate(http!,graph,progress,limit.Token);
            var output = Path.Combine(work,"output",name);
            var data = await File.ReadAllBytesAsync(output,token);
            File.Delete(output);
            File.Delete(Path.Combine(work,"source.png"));
            lastUsage = (await DeviceInfo(token)).Used;
            return data;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await CancelAndDrain();
            throw;
        }
        catch { await Stop(); throw; }
        finally { gate.Release(); }
    }

    // The gate stays held until this private worker can safely accept new inputs.
    async Task CancelAndDrain()
    {
        // An interrupted POST without a confirmed ID may still have been accepted.
        // A worker with unknown work must not see the next job's inputs.
        if (submitting || !ready || Pid==null) { await Stop(); return; }
        try
        {
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var ct=deadline.Token;
            if (submitted is string id)
            {
                var client=http!;
                using var result=await client.PostAsJsonAsync($"api/jobs/{Uri.EscapeDataString(id)}/cancel",new {},ct);
                if(result.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
                {
                    // Older ComfyUI versions expose separate pending and running operations.
                    using var remove=await client.PostAsJsonAsync("queue",new { delete=new[]{id} },ct);
                    remove.EnsureSuccessStatusCode();
                    using var interrupt=await client.PostAsJsonAsync("interrupt",new {prompt_id=id},ct);
                    interrupt.EnsureSuccessStatusCode();
                }
                else result.EnsureSuccessStatusCode();
                Interrupts++;
                while(true)
                {
                    var queue=await client.GetFromJsonAsync<JsonElement>("queue",ct);
                    bool Has(string key)=>queue.GetProperty(key).EnumerateArray().Any(item=>item[1].GetString()==id);
                    if(!Has("queue_running") && !Has("queue_pending"))break;
                    await Task.Delay(60,ct);
                }
                submitted=null;
                lock(log!) log.WriteLine($"Cancelled and drained {id} on PID {Pid}");
            }
            // A late SaveImage may have finished before the interrupt landed.
            foreach(var file in Directory.EnumerateFiles(Path.Combine(work,"output"),"star_*.png"))File.Delete(file);
            File.Delete(Path.Combine(work,"source.png"));
            File.Delete(Path.Combine(work,"mask.png"));
            File.Delete(Path.Combine(work,"pose.png"));
            lastUsage=(await DeviceInfo(ct)).Used;
        }
        catch(Exception ex)
        {
            await Stop();
            throw new InvalidOperationException("Could not confirm cancellation. The engine was shut down to protect the next job. "+ex.Message,ex);
        }
    }

    async Task<string> Generate(HttpClient http, Dictionary<string, object> graph, Action<Update> progress, CancellationToken token,
        Action<string>? draft = null)
    {
        string id = Guid.NewGuid().ToString("N");
        using var ws = new ClientWebSocket();
        ws.Options.Proxy = null;
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{http.BaseAddress!.Port}/ws?clientId={id}"), token);
        // Finish the bounded submission even if Stop arrives, so we never lose the job ID.
        token.ThrowIfCancellationRequested();
        submitting=true;
        using var response = await http.PostAsJsonAsync("prompt", new { client_id = id, prompt = graph });
        var data = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Model or workflow unavailable. " + Short(data));
        var promptId = JsonSerializer.Deserialize<JsonElement>(data).GetProperty("prompt_id").GetString()!;
        if (string.IsNullOrWhiteSpace(promptId)) throw new InvalidDataException("The engine did not confirm the job.");
        submitted=promptId;
        submitting=false;
        using var stream = CancellationTokenSource.CreateLinkedTokenSource(token);
        // Live completion wakes the poll early. Only history confirms an output.
        using var wake=new SemaphoreSlim(0,1);
        var reading = Listen(ws, promptId, progress, stream.Token,wake);
        try
        {
            while (true)
            {
                await wake.WaitAsync(330,token);
                var history = await http.GetFromJsonAsync<JsonElement>("history/" + promptId, token);
                if (!history.TryGetProperty(promptId, out var entry)) continue;
                submitted=null;
                token.ThrowIfCancellationRequested();
                var status = entry.GetProperty("status");
                if (status.GetProperty("status_str").GetString() != "success")
                {
                    foreach (var msg in status.GetProperty("messages").EnumerateArray())
                        if (msg[0].GetString() == "execution_error")
                            throw new InvalidOperationException(Short(msg[1].GetProperty("exception_message").GetString()!));
                    throw new InvalidOperationException("Generation stopped. See last-run.log.");
                }
                Cached = status.GetProperty("messages").EnumerateArray()
                    .Where(m => m[0].GetString() == "execution_cached")
                    .SelectMany(m => m[1].GetProperty("nodes").EnumerateArray()).Select(n => n.GetString()!).ToArray();
                string Output(string node)
                {
                    var file = entry.GetProperty("outputs").GetProperty(node).GetProperty("images")[0].GetProperty("filename").GetString()!;
                    if (file != Path.GetFileName(file) || !file.StartsWith("star_") || !file.EndsWith(".png"))
                        throw new IOException("Unexpected output filename.");
                    return file;
                }
                if (graph.ContainsKey("draft9")) draft?.Invoke(Output("draft9"));
                return Output("9");
            }
        }
        finally { stream.Cancel(); await reading; }
    }
    static string Short(string s) => s.Length > 340 ? s[..340] + "…" : s;

    static async Task Listen(ClientWebSocket ws, string id, Action<Update> progress, CancellationToken token,SemaphoreSlim wake)
    {
        var buf = new byte[65536];
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                var part = await ws.ReceiveAsync(buf.AsMemory(), token);
                if (!part.EndOfMessage)
                {
                    while (!part.EndOfMessage) part = await ws.ReceiveAsync(buf.AsMemory(), token);
                    continue;
                }
                if (part.MessageType != WebSocketMessageType.Text) continue;
                var evt = JsonSerializer.Deserialize<JsonElement>(buf.AsSpan(0, part.Count));
                if (!evt.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object ||
                   !d.TryGetProperty("prompt_id", out var pid) || pid.GetString() != id) continue;
                switch (evt.GetProperty("type").GetString())
                {
                    case "execution_success":
                    case "execution_error":
                    case "executing" when d.TryGetProperty("node",out var end) && end.ValueKind==JsonValueKind.Null:
                        if(wake.CurrentCount==0)wake.Release();
                        break;
                    case "progress": progress(new(d.TryGetProperty("node",out var node) && node.GetString()=="draft7" ? "Guiding draft" : "Painting", Step: d.GetProperty("value").GetInt32())); break;
                    case "executing" when d.GetProperty("node").GetString() == "8": progress(new("Finishing image")); break;
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or JsonException or InvalidOperationException)
        { /* The history endpoint still owns completion if live progress disconnects. */ }
    }
}
