using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Starbright;

public partial class MainWindow
{
    readonly Engine engine;
    readonly Studio studio;
    readonly List<Job> pending = [];
    readonly List<Print> session = [];
    readonly DispatcherTimer idle = new();
    Job? current;
    Print? preview;
    string? parentFile;
    bool paused, releasing, released;
    double lora = 1;
    double? guidance;
    bool alternate;
    internal int? EngineId => engine.Pid;
    internal bool Releasing => releasing;
    internal int Waiting => pending.Count;

    Job Capture()
    {
        if (!int.TryParse(Steps.Text, out int steps)) throw new ArgumentException("Choose 1 to 80 steps.");
        bool random = string.IsNullOrWhiteSpace(Seed.Text);
        long seed = Random.Shared.NextInt64(1, 10000000000);
        if (!random && !long.TryParse(Seed.Text, out seed)) throw new ArgumentException("Use a non-negative whole seed.");
        var (w,h) = SizeChoice;
        var r = new Recipe(Selected, Prompt.Text, Negative.Text, w,h,seed,steps,Method,Strength.Value/100,lora,guidance,alternate);
        r.Validate();
        if (Method == Mode.Inpaint && strokes.Count == 0) throw new ArgumentException("Paint a mask first.");
        var job = new Job(r, Batch.SelectedIndex+1, random,
            reference == null ? null : studio.Put(Imaging.Encode(reference)),
            Method == Mode.Inpaint ? studio.Put(strokes) : null, parentFile);
        job.Validate();
        return job;
    }
    void Generate(object sender, RoutedEventArgs e)
    {
        if (Method == Mode.Inpaint && strokes.Count == 0) { EditMask(sender,e); if (strokes.Count == 0) return; }
        Guard(() => Enqueue([Capture()]));
    }
    void Enqueue(List<Job> jobs)
    {
        if (pending.Count + jobs.Count > 128) throw new ArgumentException("The queue holds up to 128 waiting jobs.");
        pending.AddRange(jobs);
        if (!paused) HideDrawer(this,new());
        Pump();
    }
    void Cancel(object sender, RoutedEventArgs e)
    {
        if (running == null) return;
        paused |= pending.Count > 0;
        Stop.IsEnabled = false;
        running.Cancel();
        Status.Text = "Cancelling…";
    }
    void QueueState()
    {
        Atelier.Visibility = ActualWidth < 935 && (pending.Count > 0 || paused) ? Visibility.Collapsed : Visibility.Visible;
        QueueButton.Content = (paused ? "Ⅱ " : "") + "Queue" + (pending.Count > 0 ? $"  {pending.Count}" : "");
        Stop.Visibility = running != null ? Visibility.Visible : Visibility.Collapsed;
        Stop.IsEnabled = running?.IsCancellationRequested != true;
        ActionText.Text = running != null || paused ? "Add to queue" : "Generate artwork";
        if (Drawer.IsVisible && PanelTitle.Text == "Queue") QueuePanel();
    }
    async void Pump()
    {
        QueueState();
        if (running != null || closing || releasing || paused || pending.Count == 0) return;
        idle.Stop();
        current = pending[0];
        pending.RemoveAt(0);
        var job = current;
        int batch = job.Count, steps = job.Recipe.Steps, done = 0;
        using var cancel = running = new CancellationTokenSource();
        QueueState();
        watch.Restart(); timer.Start();
        Amount.ScaleX = 0;
        try
        {
            var (source,mask) = studio.Prepare(job);
            void UpdateBar(Update u) => Dispatcher.Invoke(() =>
            {
                if (closing || cancel.IsCancellationRequested) return;
                Status.Text = u.Stage + (u.Step > 0 ? $"   {u.Step}/{steps}" : "") +
                    (batch > 1 && u.Stage != "Releasing GPU" ? $"   ·   Image {u.Index + 1}/{batch}" : "");
                if (u.Step > 0) Amount.ScaleX = (u.Index + Math.Min(u.Step / (double)steps, 1)) / batch;
            });
            void Receive(Print p) => Dispatcher.Invoke(() =>
            {
                done++;
                session.Add(p);
                if (closing) return;
                ShowPrint(p);
                Next.Visibility = Prev.Visibility = session.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            });
            await Task.Run(() => engine.Run(job.Recipe, batch, source, mask, UpdateBar, Receive, cancel.Token,
                studio.Book.Settings.Keep == Retention.Immediate, job));
            Status.Text = done == 1 ? "Saved to gallery" : $"Saved {done} images to gallery";
            Amount.ScaleX = 1;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        { Status.Text = $"Cancelled  ·  {done} saved"; Amount.ScaleX = 0; }
        catch (Exception ex)
        {
            paused = pending.Count > 0;
            Status.Text = "Generation stopped";
            Amount.ScaleX = 0;
            if (!closing) Alert(ex is OperationCanceledException ? "The engine timed out. Check last-run.log." : ex.Message);
        }
        finally
        {
            watch.Stop(); timer.Stop();
            Clock.Text = watch.Elapsed.TotalSeconds.ToString("F1") + " s";
            running = null; current = null;
            if (!closing)
            {
                QueueState();
                if (pending.Count > 0 && !paused) _ = Dispatcher.InvokeAsync(Pump);
                else ArmIdle();
            }
        }
    }
    void ArmIdle()
    {
        idle.Stop();
        idle.Tick -= IdleElapsed;
        if (running != null || closing || engine.Pid == null) return;
        if (studio.Book.Settings.Keep == Retention.Immediate) { ReleaseVram(); return; }
        if (studio.Book.Settings.Keep != Retention.Idle) return;
        idle.Interval = TimeSpan.FromMinutes(studio.Book.Settings.Minutes);
        idle.Tick += IdleElapsed;
        idle.Start();
    }
    internal void IdleElapsed(object? sender, EventArgs e)
    {
        idle.Stop();
        if (running == null && studio.Book.Settings.Keep == Retention.Idle) ReleaseVram();
    }
    internal async void ReleaseVram()
    {
        if (releasing || closing) return;
        releasing = true;
        Go.IsEnabled=false;
        idle.Stop();
        if (running != null) Cancel(this,new());
        Status.Text = "Releasing GPU";
        try { await Task.Run(() => engine.Release()); Status.Text = "VRAM released"; }
        catch (Exception e) { if (!closing) Alert(e.Message); }
        finally
        {
            releasing = false;
            Go.IsEnabled=true;
            if (!closing && Drawer.IsVisible && PanelTitle.Text == "Settings") SettingsPanel();
            Pump();
        }
    }

    void ShowQueue(object sender, RoutedEventArgs e) => QueuePanel();
    void QueuePanel()
    {
        OpenPanel("Queue");
        Add(Note("Each job remembers its settings, reference and mask. Pause stops before the next job."));
        Row(Act(paused ? "Resume" : "Pause", () => { paused = !paused; Pump(); }),
            Act("Add current settings", () => Enqueue([Capture()])));
        if (current != null) Add(Heading("Painting"), Note(Summary(current)));
        Add(Heading($"Waiting   ·   {pending.Count}"));
        foreach (var item in pending.ToArray())
        {
            var j = item;
            int Index() => pending.FindIndex(x => ReferenceEquals(x,j));
            void Move(int step)
            {
                int i=Index(), to=i+step;
                if (i<0 || to<0 || to>=pending.Count) return;
                (pending[i],pending[to])=(pending[to],pending[i]);
                QueuePanel();
            }
            Add(Note(Summary(j)));
            Row(Act("↑",()=>Move(-1)), Act("↓",()=>Move(1)),
                Act("Edit",()=> { paused=true; Restore(j with {RandomSeed=false}); QueueState(); QueuePanel(); }),
                Act("Replace",()=> { var updated=Capture(); pending[Index()]=updated; QueuePanel(); }),
                Act("Remove",()=> { pending.RemoveAt(Index()); QueueState(); }));
        }
        Add(Note("Edit pauses the queue and loads a job on the left. Replace writes the left settings into that row."));
    }
    static string Summary(Job j) => $"{j.Recipe.Model}  ·  {j.Count} × {j.Recipe.Width} × {j.Recipe.Height}  ·  {j.Recipe.Steps} steps  ·  {j.Recipe.Seed}  ·  {(j.Recipe.Model==Edition.Turbo ? $"LoRA {j.Recipe.Lora}" : $"CFG {j.Recipe.Cfg}")}  {j.Cell}\n{j.Recipe.Prompt[..Math.Min(90,j.Recipe.Prompt.Length)]}";
    void Previous(object sender,RoutedEventArgs e) => Cycle(-1);
    void Following(object sender,RoutedEventArgs e) => Cycle(1);
    void Cycle(int sign) => Guard(() =>
    {
        if (session.Count == 0) return;
        int i = session.FindIndex(p => p.File == preview?.File);
        if (i < 0) i = sign > 0 ? -1 : 0;
        ShowPrint(session[(i+sign+session.Count)%session.Count]);
    });
    void LockSeed(object sender,RoutedEventArgs e) => Seed.Text = (preview?.Recipe ?? original).Seed.ToString();
}

