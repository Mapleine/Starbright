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
record Print(Recipe Recipe, string File, double Seconds, DateTime Created, Job? Settings = null);

sealed class Engine(string folder) : IAsyncDisposable
{
    internal static readonly string Root =
        Environment.GetEnvironmentVariable("STARBRIGHT_COMFY_ROOT") is string path && Path.IsPathFullyQualified(path)
            ? path : Path.Combine(AppContext.BaseDirectory, "ComfyUI_windows_portable");
    const string Gpu = "RTX 4070 SUPER";

    internal static async Task<(string Device, int Used)> DeviceInfo(CancellationToken cancel)
    {
        using var smi = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
            "--query-gpu=name,uuid,memory.used --format=csv,noheader,nounits")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var output = await smi.StandardOutput.ReadToEndAsync(timeout.Token);
        await smi.WaitForExitAsync(timeout.Token);
        var fields = output.Split('\n').FirstOrDefault(l => l.Contains(Gpu))?.Split(',', StringSplitOptions.TrimEntries);
        if (fields?.Length != 3 || !fields[1].StartsWith("GPU-") || !int.TryParse(fields[2], out int used))
            throw new InvalidOperationException("Could not verify the RTX 4070 SUPER. Check your NVIDIA driver.");
        return (fields[1], used);
    }

    static ProcessStartInfo Launch(string work, int port, string device, bool large)
    {
        var start = new ProcessStartInfo(Path.Combine(Root, @"python_embeded\python.exe"))
        {
            WorkingDirectory = Root,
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
        start.ArgumentList.Add("--whitelist-custom-nodes");
        start.ArgumentList.Add(large ? "comfyui-anima-3-8B" : "anima-role-ref-kv");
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
    bool large, disposed;
    public int? Pid
    {
        get
        {
            try { return server is { HasExited: false } live ? live.Id : null; }
            catch (InvalidOperationException) { return null; }
        }
    }
    public int Starts { get; private set; }
    public string[] Cached { get; private set; } = [];
    public const int MaxBatch = 64;

    async Task Start(bool big, Action<Update> progress, CancellationToken token)
    {
        progress(new("Checking graphics card"));
        var (device, used) = await DeviceInfo(token);
        if (used > 512) throw new InvalidOperationException($"The 4070 SUPER is busy ({used:N0} MiB in use). Finish other GPU jobs before trying again.");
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
            job?.Dispose(); job = null;
            server?.Dispose(); server = null;
            http?.Dispose(); http = null;
            log?.Dispose(); log = null;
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
        using var smi = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
            "--query-compute-apps=gpu_uuid,pid --format=csv,noheader,nounits")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var output = await smi.StandardOutput.ReadToEndAsync(timeout.Token);
        await smi.WaitForExitAsync(timeout.Token);
        if (smi.ExitCode != 0) throw new InvalidOperationException("Cannot check GPU processes.");
        return output.Split('\n').Where(l => l.StartsWith(device + ",")).Select(l => int.Parse(l.Split(',')[1])).ToHashSet();
    }

    async Task CheckOtherJobs(CancellationToken token)
    {
        var (device, used) = await DeviceInfo(token);
        var pids = await Processes(device, token);
        if (used > lastUsage + 512 || pids.Any(id => id != server!.Id && !baseline.Contains(id)))
            throw new InvalidOperationException("GPU usage changed. Finish other work on the 4070 SUPER before continuing.");
    }

    public async Task Run(Recipe first, int count, byte[]? source, byte[]? mask,
        Action<Update> progress, Action<Print> saved, CancellationToken token, bool immediate = false, Job? settings = null)
    {
        first.Validate();
        if (count is < 1 or > MaxBatch || first.Seed > long.MaxValue - (count - 1)) throw new ArgumentException($"Use 1–{MaxBatch} images and a smaller seed.");
        if (first.Mode != Mode.Text && source == null || first.Mode == Mode.Inpaint && mask == null)
            throw new ArgumentException("Supply the reference and paint an area first.");
        await gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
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
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!cold || i > 0) await CheckOtherJobs(token);
                var recipe = first with { Seed = first.Seed + i,
                    Prompt = Studio.Expand(first.Prompt, first.Seed + i),
                    Negative = Studio.Expand(first.Negative, first.Seed + i) };
                var timer = Stopwatch.StartNew();
                progress(new(cold && i == 0 ? "Loading model" : "Preparing image", i));
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(20));
                var filename = await Generate(http!, recipe.Graph(Guid.NewGuid().ToString("N")), u => progress(u with { Index = i }), timeout.Token);
                string name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + recipe.Seed;
                var print = new Print(recipe, name + ".png", timer.Elapsed.TotalSeconds, DateTime.Now, settings);
                string dest = Path.Combine(folder, print.File);
                File.Move(Path.Combine(work, "output", filename), dest);
                await File.WriteAllTextAsync(Path.ChangeExtension(dest, "json"), JsonSerializer.Serialize(print));
                saved(print);
                lastUsage = (await DeviceInfo(token)).Used;
            }
            File.Delete(Path.Combine(work, "source.png"));
            File.Delete(Path.Combine(work, "mask.png"));
            if (immediate) { progress(new("Releasing GPU")); await Stop(); }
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
            await Stop();
            await Start(false, progress, token);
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
            return await File.ReadAllBytesAsync(Path.Combine(work,"output",name),token);
        }
        finally { try { await Stop(); } finally { gate.Release(); } }
    }

    async Task<string> Generate(HttpClient http, Dictionary<string, object> graph, Action<Update> progress, CancellationToken token)
    {
        string id = Guid.NewGuid().ToString("N");
        using var ws = new ClientWebSocket();
        ws.Options.Proxy = null;
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{http.BaseAddress!.Port}/ws?clientId={id}"), token);
        using var response = await http.PostAsJsonAsync("prompt", new { client_id = id, prompt = graph }, token);
        var data = await response.Content.ReadAsStringAsync(token);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Model or workflow unavailable. " + Short(data));
        var promptId = JsonSerializer.Deserialize<JsonElement>(data).GetProperty("prompt_id").GetString()!;
        using var stream = CancellationTokenSource.CreateLinkedTokenSource(token);
        var reading = Listen(ws, promptId, progress, stream.Token);
        try
        {
            while (true)
            {
                await Task.Delay(330, token);
                var history = await http.GetFromJsonAsync<JsonElement>("history/" + promptId, token);
                if (!history.TryGetProperty(promptId, out var entry)) continue;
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
                var file = entry.GetProperty("outputs").GetProperty("9").GetProperty("images")[0].GetProperty("filename").GetString()!;
                if (file != Path.GetFileName(file) || !file.StartsWith("star_") || !file.EndsWith(".png"))
                    throw new IOException("Unexpected output filename.");
                return file;
            }
        }
        finally { stream.Cancel(); await reading; }
    }
    static string Short(string s) => s.Length > 340 ? s[..340] + "…" : s;

    static async Task Listen(ClientWebSocket ws, string id, Action<Update> progress, CancellationToken token)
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
                    case "progress": progress(new("Painting", Step: d.GetProperty("value").GetInt32())); break;
                    case "executing" when d.GetProperty("node").GetString() == "8": progress(new("Finishing image")); break;
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or JsonException or InvalidOperationException)
        { /* The history endpoint still owns completion if live progress disconnects. */ }
    }
}



