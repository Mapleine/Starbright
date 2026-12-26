using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Starbright;

public partial class MainWindow
{
    readonly Engine engine;
    readonly Studio studio;
    readonly QueueCore core;
    readonly QueueBatchRunner runner;
    readonly JobLedger ledger;
    string? logWarning;
    readonly List<Print> session = [];
    readonly DispatcherTimer idle = new();
    Print? preview;
    string? parentFile;
    bool releasing, released;
    double lora = 1;
    double? guidance;
    bool alternate;
    internal int? EngineId => engine.Pid;
    internal bool Releasing => releasing;
    internal int Waiting => core.WaitingCount;

    void RecoverQueue()
    {
        if(core.Recover())
        {
            QueueState();
            Status.Text=$"Restored {core.WaitingImages} images   ·   Review queue";
        }
        else if(core.Error!=null)
        {
            Status.Text="Check saved queue   ·   See Queue";
        }
    }
    readonly DispatcherTimer elodieWatch=new(){Interval=TimeSpan.FromSeconds(2)};
    bool elodieOpen;
    void WatchElodie()
    {
        elodieWatch.Stop();
        if(!studio.Book.Settings.YieldToElodie)return;
        CheckElodie(initial:true);
        elodieWatch.Start();
    }
    void CheckElodie(bool initial=false)
    {
        if(closing)return;
        try
        {
            var instances=System.Diagnostics.Process.GetProcessesByName("Elodie");
            bool opened=instances.Length>0 && !elodieOpen;
            elodieOpen=instances.Length>0;
            foreach(var process in instances)process.Dispose();
            if(opened && !initial) RequestHandoff();
        }
        catch(System.ComponentModel.Win32Exception){elodieWatch.Stop();Status.Text="Elodie detection unavailable";}
    }
    internal void RequestHandoff()
    {
        if(closing || releasing)return;
        if(running!=null)
        {
            core.RequestReleaseAtBoundary();
            QueueState();
        }
        else if(engine.Pid!=null)
        {
            if(core.WaitingCount>0)core.SetPaused(true);
            QueueState();
            ReleaseVram();
        }
    }


    // Waiting-list edits only become visible after the journal accepted them.
    // Completion, in contrast, is already committed by the PNG and cannot roll back.
    bool ChangeWaiting(Action<List<Job>> edit) => Applied(core.Change(edit));

    bool Applied(CommitOutcome outcome)
    {
        if(outcome==CommitOutcome.WriteFailed)Status.Text="Queue not saved   ·   See Queue";
        if(outcome==CommitOutcome.Saved)return true;
        QueueState();
        if(!Drawer.IsVisible || PanelTitle.Text!="Queue")QueuePanel();
        return false;
    }

    Job Capture()
    {
        if (!int.TryParse(Steps.Text, out int steps)) throw new ArgumentException("Choose 1 to 80 steps.");
        bool random = string.IsNullOrWhiteSpace(Seed.Text);
        long seed = Random.Shared.NextInt64(1, 10000000000);
        if (!random && !long.TryParse(Seed.Text, out seed)) throw new ArgumentException("Use a non-negative whole seed.");
        var (w,h) = SizeChoice;
        GuideOptions? options = null;
        if (Method is Mode.Reference or Mode.Pose)
            options = Method == Mode.Reference && Selected == Edition.Large ? guide with { Direct = guide.Direct ?? true } : guide;
        var r = new Recipe(Selected, Prompt.Text, Negative.Text, w,h,seed,steps,Method,Strength.Value/100,lora,guidance,alternate, options);
        r.Validate();
        if (Method == Mode.Inpaint && strokes.Count == 0) throw new ArgumentException("Paint a mask first.");
        var job = new Job(r, Batch.SelectedIndex+1, random,
            reference == null ? null : studio.Snapshot(reference),
            Method == Mode.Inpaint ? studio.Put(strokes) : null, parentFile, Edges: Method==Mode.Inpaint ? edges : null,
            PoseSource:Method==Mode.Reference && secondPose!=null ? studio.Snapshot(secondPose) : null);
        job.Validate();
        return job;
    }
    void Generate(object sender, RoutedEventArgs e)
    {
        if(Blocked)return;
        if (Method == Mode.Inpaint && strokes.Count == 0) { EditMask(sender,e); if (strokes.Count == 0) return; }
        Guard(() => {
            if(core.Editing==null){Enqueue([Capture()]);return;}
            var editing=core.Editing;
            var replacement=Capture();
            int index=core.IndexOf(editing);
            if(index<0)throw new InvalidOperationException("This job is no longer waiting.");
            if(!ChangeWaiting(list=>list[index]=replacement with {Grid=editing.Grid,Cell=editing.Cell,Label=editing.Label,Sheet=editing.Sheet,BeforeBatch=replacement.Source==null?editing.BeforeBatch:null,Ticket=Guid.NewGuid().ToString("N")}))return;
            core.Editing=null;
            QueueState(); QueuePanel();
        });
    }
    bool loading;
    bool Blocked=>loading || releasing || running?.IsCancellationRequested==true;
    sealed class BusyException:Exception {}
    void ClearWaitingClick(object sender,RoutedEventArgs e)=>ClearQueue();
    void PaintingStarted()
    {
        if(!loading)return;
        loading=false;
        QueueState();
    }
    bool Enqueue(List<Job> jobs)
    {
        if(Blocked)throw new BusyException();
        if (core.WaitingCount + jobs.Count > QueueCore.Capacity) throw new ArgumentException("The queue holds up to 128 waiting jobs.");
        foreach(var job in jobs) job.Validate();
        string? prior=null;
        if(jobs.Any(j=>j.Source==null && (jobs.Count>1 || j.Count>1)))
            prior=studio.Snapshot((System.Windows.Media.Imaging.BitmapSource)Picture.Source);
        if(!Applied(core.Enqueue(jobs,prior)))return false;
        if (!core.Paused && !(Drawer.IsVisible && PanelTitle.Text=="Queue")) HideDrawer(this,new());
        if(core.Paused && (!Drawer.IsVisible || PanelTitle.Text!="Queue")) QueuePanel();
        Pump();
        return true;
    }
    void Cancel(object sender, RoutedEventArgs e)
    {
        if(running==null && core.WaitingCount>0 && !core.Paused){core.SetPaused(true);QueueState();return;}
        if (running == null || running.IsCancellationRequested) return;
        if(core.WaitingCount>0 || core.Current!=null)core.SetPaused(true);
        FinishOne.IsEnabled=Stop.IsEnabled = false;
        running.Cancel();
        QueueState();
        ActiveStep.Text=Status.Text="Stopping generation…";
    }
    Button? unloadButton;
    void ClearQueue()
    {
        if(!Applied(core.Clear()))return;
        QueueState();
        if(running==null && core.Error==null) { Status.Text="Queue cleared"; ArmIdle(); }
    }
    void FinishOneClick(object sender,RoutedEventArgs e)
    {
        core.ToggleReleaseAtBoundary();
        QueueState();
    }
    void QueueState()
    {
        Atelier.Visibility = ActualWidth < 1040 ? Visibility.Collapsed : Visibility.Visible;
        var view=core.View(new(canvasBusy,loading,Blocked,running!=null,running?.IsCancellationRequested==true,engine.Pid!=null && !releasing,studio.Book.Settings.Simple));
        QueueButton.Content = view.Badge;
        if(unloadButton!=null)unloadButton.IsEnabled=view.UnloadEnabled;
        Stop.Visibility = view.StopVisible ? Visibility.Visible : Visibility.Collapsed;
        Stop.IsEnabled = view.StopEnabled;
        FinishOne.IsEnabled=view.FinishOneEnabled;
        ClearWaiting.IsEnabled=view.ClearEnabled;
        refreshSketch?.Invoke();
        FinishOne.Content=view.FinishLabel;
        Activity.Visibility=view.ActivityVisible?Visibility.Visible:Visibility.Collapsed;
        Twinkle.Active=view.Twinkle;
        if(view.ActiveModel!=null)ActiveModel.Text=view.ActiveModel;
        if(view.GoActive)Go.IsEnabled=view.GoEnabled;
        Stop.Content=view.StopLabel;
        FinishOne.ToolTip=view.FinishTip;
        System.Windows.Automation.AutomationProperties.SetName(FinishOne,view.FinishLabel);
        Prev.IsEnabled = Next.IsEnabled = view.PrevNextEnabled;
        ActionText.Text = view.ActionText;
        QueueNotice.Visibility=view.NoticeVisible ? Visibility.Visible : Visibility.Collapsed;
        FitForm();
        QueueNotice.Content=view.Notice;
        Go.ToolTip=view.GoTip;
        if (Drawer.IsVisible && PanelTitle.Text == "Queue") QueuePanel();
        if (Drawer.IsVisible && PanelTitle.Text=="Settings" && engineStatus!=null)
            engineStatus.Text=EngineStatus();
    }
    async void Pump()
    {
        QueueState();
        if (running != null || closing || releasing || core.Paused || core.WaitingCount == 0) return;
        if(Needs(core.First!)!=null)
        {
            core.SetPaused(true);
            Status.Text="Missing files   ·   Check queue";
            QueueState();
            QueuePanel();
            ArmIdle();
            return;
        }
        idle.Stop();
        var job=core.BeginDispatch();
        if (job == null) { QueueState(); return; }
        string outcome="Finished";
        var polishCandidates=new List<Print>();
        using var cancel = running = new CancellationTokenSource();
        loading=engine.ActiveLarge!=(job.Recipe.Model==Edition.Large) || job.Recipe.Mode==Mode.Remix;
        ActiveStep.Text=loading?"Preparing the model. Queue additions will resume when painting starts.":"Preparing picture…";
        QueueState();
        watch.Restart(); timer.Start();
        Amount.ScaleX = 0;
        BatchResult? result=null;
        try
        {
            bool immediate=studio.Book.Settings.Keep==Retention.Immediate;
            int batch = job.Count, steps = job.Recipe.Steps;
            void UpdateBar(Update u) => Dispatcher.Invoke(() =>
            {
                if (closing || cancel.IsCancellationRequested) return;
                if(u.Stage=="Painting" && u.Step>0 || u.Stage=="Finishing image")PaintingStarted();
                ActiveStep.Text=u.Stage switch {
                    "Releasing previous model"=>"Switching models   ·   Unloading the previous one…",
                    "Loading model" or "Preparing image" when loading=>"Loading weights and preparing your picture…",
                    "Painting"=>$"Picture {u.Index+1} of {batch}   ·   Step {u.Step} of {steps}",
                    _=>u.Stage
                };
                if(u.Stage=="Guiding draft"){ActiveStep.Text=Status.Text=$"Guiding draft   {u.Step}/{job.Recipe.Guide?.DraftSteps??6}";return;}
                Status.Text = loading ? "Queue locked until painting starts" : u.Stage + (u.Step > 0 ? $"   {u.Step}/{steps}" : "") +
                    (batch > 1 && u.Stage != "Releasing GPU" ? $"   ·   Image {u.Index + 1}/{batch}" : "");
                if (u.Step > 0) Amount.ScaleX = (u.Index + Math.Min(u.Step / (double)steps, 1)) / batch;
            });
            void Receive(Print p)
            {
                session.Add(p);
                if (job.Label == "Polish" && p.Settings?.Label == "Polish") polishCandidates.Add(p);
                if (closing) return;
                Guard(()=>{ShowPrint(p);appendSketch?.Invoke(p);});
                Next.Visibility = Prev.Visibility = session.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            }
            result=await runner.RunAsync(job,studio.Prepare,studio.PreparePose,UpdateBar,Receive,a=>Dispatcher.Invoke(a),cancel,immediate,PaintingStarted);
            outcome=result.Outcome;
            if(result.Outcome is "Stopped" or "Paused")
            {
                Status.Text = $"Stopped  ·  {result.Done} saved" + (engine.Pid!=null && studio.Book.Settings.Keep!=Retention.Immediate ? "  ·  Engine ready" : "");
                Amount.ScaleX = 0;
            }
            else if(result.Failed)
            {
                Status.Text = "Generation stopped";
                Amount.ScaleX = 0;
                if (!closing) Alert(result.Failure is OperationCanceledException ? "The engine timed out. Check last-run.log." : result.Failure?.Message ?? "Generation stopped");
            }
            else
            {
                Status.Text = result.Done == 1 ? "Saved to gallery" : $"Saved {result.Done} images to gallery";
                Amount.ScaleX = 1;
            }
        }
        finally
        {
            watch.Stop(); timer.Stop();
            Clock.Text = watch.Elapsed.TotalSeconds.ToString("F1") + " s";
            bool handoff=result?.End.Handoff ?? false;
            loading=false;
            running = null;
            try { ledger.Append(new(DateTime.Now,job.Ticket!,outcome,job,result?.Done ?? 0,result?.LastFile)); if((result?.Done ?? 0)>0)recentWords=null; }
            catch(Exception ex) { logWarning="Couldn’t save a session entry. "+ex.Message; }
            if (!closing)
            {
                if (result?.LastPrint != null && preview?.File != result.LastPrint.File) Guard(()=>ShowPrint(result.LastPrint));
                QueueState();
                if (job.Label == "Polish" && polishCandidates.Count > 0 && result?.LastPrint != null)
                {
                    Status.Text = $"Polish  ·  {polishCandidates.Count} candidates ready  ·  pick one or keep the original";
                    Guard(()=>ShowPolishPanel(job.Parent,polishCandidates));
                }
                if (handoff) ReleaseVram();
                else if (result?.End.Continue == true) _ = Dispatcher.InvokeAsync(Pump);
                else ArmIdle();
            }
        }
    }
    void ArmIdle()
    {
        idle.Stop();
        idle.Tick -= IdleElapsed;
        if (running != null || closing || engine.Pid == null) return;
        if (studio.Book.Settings.Keep == Retention.Immediate || (core.WaitingCount==0 && studio.Book.Settings.Keep==Retention.AfterQueue)) { ReleaseVram(); return; }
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
        if (releasing || closing || running!=null) return;
        releasing = true;
        refreshSketch?.Invoke();
        Go.IsEnabled=false;
        idle.Stop();
        Status.Text = "Releasing GPU";
        try { await Task.Run(() => engine.Release()); Status.Text = "Model unloaded"; }
        catch (Exception e) { if (!closing) Alert(e.Message); }
        finally
        {
            releasing = false;
            Go.IsEnabled=true;
            if (!closing && Drawer.IsVisible && PanelTitle.Text=="Shared models")Inventory();
            if (!closing && Drawer.IsVisible && PanelTitle.Text == "Settings") SettingsPanel();
            Pump();
        }
    }

    void ShowQueue(object sender, RoutedEventArgs e) => QueuePanel();
    void QueueNoticeClick(object sender,RoutedEventArgs e)
    {
        if(core.Editing!=null){core.Editing=null; QueueState(); QueuePanel();return;}
        core.SetPaused(false);Pump();
    }
    void QueuePanel()
    {
        OpenPanel("Queue");
        if(core.Error!=null)Add(Note("Queue storage   ·   "+core.Error));
        if(core.RecoveryBlocked)
        {
            Add(Note("Close other programs using the saved queue and check folder access. Your saved jobs are untouched."));
            Row(Act("Retry loading queue",()=>{
                RecoverQueue();
                if(!core.RecoveryBlocked && core.Error==null && core.WaitingCount==0){core.SetPaused(false);Status.Text="Queue ready";}
                QueueState();
            },true));
            return;
        }
        // Probe each distinct weight once per redraw, even for 128 similar jobs.
        var files=new Dictionary<string,bool>();
        bool Missing(string file)
        {
            if(!files.TryGetValue(file,out bool missing))
                files[file]=missing=!System.IO.File.Exists(engine.Paths.Resolve(file));
            return missing;
        }
        bool runtimeMissing=core.WaitingCount>0 && engine.Paths.Problem!=null;
        if(runtimeMissing || core.Waiting.Any(j=>ModelCatalog.Required(j.Recipe).Any(Missing)))
            Row(Act("Check folders and models",Inventory,true));
        if(core.Editing is {} editing)
        {
            Add(Heading("Editing job "+(core.IndexOf(editing)+1)),
                Note("Change the form on the left, then choose Save job changes. The queue stays paused until you resume it."),
                Note(Summary(editing)));
            Row(Act("Save job changes",()=>Generate(this,new()),true),Act("Cancel edit",()=>QueueNoticeClick(this,new())));
            return;
        }
        Footer(Act("Session log",()=>SessionLog("")),Act(core.NewestFirst?"New jobs first ✓":"New jobs last",()=>{core.NewestFirst=!core.NewestFirst;QueuePanel();}));
        Add(Note(core.NewestFirst?"New jobs go to the front of the waiting list. The active batch finishes first.":"New jobs join the end of the waiting list."));
        if(logWarning!=null)Add(Note(logWarning));
        if(core.Current is {} current)
        {
            Add(Heading(loading?"Preparing model":"Painting now"),Note(Summary(current)));
            if(running?.IsCancellationRequested==false)
            {
                Row(Act(core.ReleaseAtBoundary?"Keep painting":"Release GPU after this image",()=>{
                    FinishOneClick(this,new());
                }));
                if(core.ReleaseAtBoundary)Add(Note("The current image will finish, then the queue will pause and the engine will close."));
            }
        }
        if(core.WaitingCount>0)
        {
            bool? active=core.Current!=null ? core.Current.Recipe.Model==Edition.Large : engine.ActiveLarge;
            var grouped=BatchPlanner.Group(core.Waiting,active);
            var saved=BatchPlanner.Switches(core.Waiting,active)-BatchPlanner.Switches(grouped,active);
            if(saved>0)
            {
                Add(Note($"Group similar jobs to skip {saved} model change{(saved==1?"":"s")}. This changes the waiting order."));
                Row(Act("Group by model",()=>{if(ChangeWaiting(list=>{list.Clear();list.AddRange(grouped);}))QueueState();}));
            }
            Row(Act("Clear queue",ClearQueue));
            Add(Note(core.Current==null?"Removes all waiting jobs. Saved images stay in the gallery.":"Clears waiting jobs only. The current batch keeps painting."));
        }
        if(core.Paused)
        {
            Add(Heading("Paused"),Note(core.Current!=null?"The current batch will finish. Resume to run waiting jobs.":"Unfinished images keep their seeds. Resume when you’re ready, or remove any you don’t need."));
            Row(Act("Resume",()=>{core.SetPaused(false);Pump();},true),Act("Add to queue",()=>Enqueue([Capture()])));
        }
        else if(core.Current!=null || core.WaitingCount>0)
        {
            Row(Act("Add to queue",()=>Enqueue([Capture()]),true),Act("Pause after batch",()=>{core.SetPaused(true);QueueState();}));
        }
        else
        {
            Add(Heading("Ready to paint"),Note("Generate starts immediately. While it paints, change the form and choose Add to queue. Each job keeps its own settings and mask."));
            Row(Act("Generate now",()=>Generate(this,new()),true),Act("Build queue first",()=>{core.SetPaused(true);QueueState();}));
            return;
        }
        Add(Heading($"Waiting   ·   {core.WaitingCount} jobs   /   {core.WaitingImages} images"));
        foreach(var j in core.Waiting.ToArray())
        {
            int Index()=>core.IndexOf(j);
            void Move(int step)
            {
                int i=Index(),to=i+step;
                if(i<0||to<0||to>=core.WaitingCount)return;
                if(ChangeWaiting(list=>{list.RemoveAt(i);list.Insert(to,j);}))QueueState();
            }
            Add(Heading($"{Index()+1}.   {ModelCatalog.Get(j.Recipe.Model).Name}   ·   {j.Recipe.Mode}   ·   {j.Count} image{(j.Count==1?"":"s")}"),
                Note(Summary(j)));
            if(Needs(j,Missing,runtimeMissing) is {} missing)
                Add(Note("Needs "+missing+". Restore the files or remove this job, then resume."));
            var up=Act("↑",()=>Move(-1));up.IsEnabled=Index()>0;up.ToolTip="Move earlier";
            var down=Act("↓",()=>Move(1));down.IsEnabled=Index()<core.WaitingCount-1;down.ToolTip="Move later";
            System.Windows.Automation.AutomationProperties.SetName(up,"Move job earlier");
            System.Windows.Automation.AutomationProperties.SetName(down,"Move job later");
            Row(up,down,Act("First",()=>Move(-Index())),Act("Edit",()=>{Restore(j with {RandomSeed=false});core.Editing=j;core.SetPaused(true);QueueState();QueuePanel();}),
                Act("Duplicate",()=>{
                    if(Blocked)throw new BusyException();
                    if(core.WaitingCount>=QueueCore.Capacity)throw new ArgumentException("Queue full.");
                    var copy=j with {
                        Recipe=j.RandomSeed?j.Recipe with {Seed=Random.Shared.NextInt64(1,10000000000)}:j.Recipe,
                        Grid=null,Cell=null,Sheet=null,BatchOffset=0,Ticket=Guid.NewGuid().ToString("N")
                    };
                    if(ChangeWaiting(list=>list.Insert(Index()+1,copy)))QueueState();
                }),
                Act("Remove",()=>{if(!ChangeWaiting(list=>list.RemoveAt(Index())))return;QueueState();if(core.WaitingCount==0)ArmIdle();}));
        }
    }
    static string Summary(Job j) => $"{j.Count} × {j.Recipe.Width} × {j.Recipe.Height}   ·   {(j.PoseSource!=null?"Character + pose":j.Recipe.Mode.ToString())}{(j.Cell==null?"":"  ·  Cell "+j.Cell)}\n{j.Recipe.Prompt[..Math.Min(90,j.Recipe.Prompt.Length)]}";
    void Previous(object sender,RoutedEventArgs e) => Cycle(-1);
    void Following(object sender,RoutedEventArgs e) => Cycle(1);
    void Cycle(int sign) => Guard(() =>
    {
        if (running != null) return;
        if(historyTrail is {} hits){int pos=hits.FindIndex(p=>p.File==preview?.File);RecallHistory(hits[(pos+sign+hits.Count)%hits.Count],hits);return;}
        if(session.Count==0)return;
        int i = session.FindIndex(p => p.File == preview?.File);
        if (i < 0) i = sign > 0 ? -1 : 0;
        ShowPrint(session[(i+sign+session.Count)%session.Count]);
    });
    void LockSeed(object sender,RoutedEventArgs e) => Seed.Text = (preview?.Recipe ?? original).Seed.ToString();
}
