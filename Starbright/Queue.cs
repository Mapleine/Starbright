using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Starbright;

public partial class MainWindow
{
    readonly Engine engine;
    readonly Studio studio;
    readonly QueueJournal journal;
    readonly JobLedger ledger;
    string? logWarning;
    int completed;
    bool recoveryBlocked, releaseAtBoundary;
    readonly List<Job> pending = [];
    readonly List<Print> session = [];
    readonly DispatcherTimer idle = new();
    Job? current, editing;
    Print? preview;
    string? parentFile;
    bool paused, releasing, released;
    double lora = 1;
    double? guidance;
    bool alternate;
    internal int? EngineId => engine.Pid;
    internal bool Releasing => releasing;
    internal int Waiting => pending.Count;

    void RecoverQueue()
    {
        try
        {
            pending.AddRange(journal.Load());
            if (pending.Count==0) return;
            paused=true;
            QueueState();
            Status.Text=$"Restored {pending.Sum(j=>j.Count)} images   ·   Review queue";
        }
        catch(Exception e)
        {
            recoveryBlocked=e is not System.IO.InvalidDataException;
            Status.Text="Check saved queue   ·   See Queue";
            queueError=e.Message;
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
            releaseAtBoundary=true;
            QueueState();
        }
        else if(engine.Pid!=null)
        {
            if(pending.Count>0)paused=true;
            QueueState();
            ReleaseVram();
        }
    }


    string? queueError;
    bool Checkpoint()
    {
        if(recoveryBlocked) { paused=true; return false; }
        try
        {
            journal.Save(current,completed,pending);
            queueError=null;
            return true;
        }
        catch(Exception e)
        {
            paused=true;
            queueError=e.Message;
            Status.Text="Queue not saved   ·   See Queue";
            return false;
        }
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
            if(editing==null){Enqueue([Capture()]);return;}
            var replacement=Capture();
            int index=pending.FindIndex(j=>ReferenceEquals(j,editing));
            if(index<0)throw new InvalidOperationException("This job is no longer waiting.");
            pending[index]=replacement with {Grid=editing.Grid,Cell=editing.Cell,Label=editing.Label,Sheet=editing.Sheet,BeforeBatch=replacement.Source==null?editing.BeforeBatch:null,Ticket=Guid.NewGuid().ToString("N")};
            editing=null;
            Checkpoint();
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
    bool newestFirst=true;
    void Enqueue(List<Job> jobs)
    {
        if(Blocked)throw new BusyException();
        if (pending.Count + jobs.Count > 128) throw new ArgumentException("The queue holds up to 128 waiting jobs.");
        foreach(var job in jobs) job.Validate();
        string? prior=null;
        if(jobs.Any(j=>j.Source==null && (jobs.Count>1 || j.Count>1)))
            prior=studio.Snapshot((System.Windows.Media.Imaging.BitmapSource)Picture.Source);
        pending.InsertRange(newestFirst?0:pending.Count,jobs.Select(j=>j with {
            Ticket=Guid.NewGuid().ToString("N"),BeforeBatch=j.Source==null?prior:null}));
        Checkpoint();
        if (!paused && !(Drawer.IsVisible && PanelTitle.Text=="Queue")) HideDrawer(this,new());
        if(paused && (!Drawer.IsVisible || PanelTitle.Text!="Queue")) QueuePanel();
        Pump();
    }
    void Cancel(object sender, RoutedEventArgs e)
    {
        if(running==null && pending.Count>0 && !paused){paused=true;QueueState();return;}
        if (running == null || running.IsCancellationRequested) return;
        paused |= pending.Count > 0 || current!=null;
        FinishOne.IsEnabled=Stop.IsEnabled = false;
        running.Cancel();
        QueueState();
        ActiveStep.Text=Status.Text="Stopping generation…";
    }
    Button? unloadButton;
    void ClearQueue()
    {
        pending.Clear();
        editing=null;
        paused=false;
        Checkpoint();
        QueueState();
        if(running==null && queueError==null) { Status.Text="Queue cleared"; ArmIdle(); }
    }
    void FinishOneClick(object sender,RoutedEventArgs e)
    {
        releaseAtBoundary=!releaseAtBoundary;
        QueueState();
    }
    void QueueState()
    {
        Atelier.Visibility = ActualWidth < 1040 ? Visibility.Collapsed : Visibility.Visible;
        QueueButton.Content = (paused ? "Ⅱ " : "") + "Queue" + (pending.Count > 0 ? $"  {pending.Count}" : "");
        if(unloadButton!=null)unloadButton.IsEnabled=running==null && engine.Pid!=null && !releasing;
        Stop.Visibility = running != null || pending.Count>0 && !paused ? Visibility.Visible : Visibility.Collapsed;
        Stop.IsEnabled = running?.IsCancellationRequested != true;
        FinishOne.IsEnabled=current!=null && running?.IsCancellationRequested==false;
        ClearWaiting.IsEnabled=pending.Count>0;
        refreshSketch?.Invoke();
        FinishOne.Content=releaseAtBoundary?"Keep painting":"Pause after picture";
        Activity.Visibility=current==null?Visibility.Collapsed:Visibility.Visible;
        Twinkle.Active=current!=null && !studio.Book.Settings.Simple;
        if(current!=null)
        {
            string name=ModelCatalog.Get(current.Recipe.Model).Name;
            ActiveModel.Text=$"{(current.Recipe.Mode==Mode.Remix?"Refine":"Paint")}   ·   {name}   ·   {(current.Recipe.Model==Edition.Large?"3.8B":"2.9B")}";
            if(releaseAtBoundary)ActiveModel.Text+="   ·   Will pause";
        }
        if(current!=null || running==null)Go.IsEnabled=!Blocked;
        Stop.Content=canvasBusy?"■  Stop edit":loading?"Cancel load":"■  Stop queue";
        FinishOne.ToolTip=releaseAtBoundary?"Keep painting":"Finish this picture, pause the queue and free the graphics card";
        System.Windows.Automation.AutomationProperties.SetName(FinishOne,releaseAtBoundary?"Keep painting":"Pause after this picture");
        Prev.IsEnabled = Next.IsEnabled = running == null;
        ActionText.Text = loading?"Preparing model…":editing!=null ? "Save job changes" : running != null || paused ? "Add to queue" : "Generate artwork";
        QueueNotice.Visibility=paused ? Visibility.Visible : Visibility.Collapsed;
        FitForm();
        QueueNotice.Content=editing!=null ? "Editing a waiting job   ·   Cancel edit" :
            pending.Count==0 ? "Queue paused   ·   Return to Generate" : $"▶  Resume queue   ·   {pending.Count} waiting";
        Go.ToolTip=ActionText.Text+"   ·   Ctrl + Enter"+(pending.Count>0 && newestFirst?"   ·   Goes first among waiting jobs":"");
        if (Drawer.IsVisible && PanelTitle.Text == "Queue") QueuePanel();
        if (Drawer.IsVisible && PanelTitle.Text=="Settings" && engineStatus!=null)
            engineStatus.Text=EngineStatus();
    }
    async void Pump()
    {
        QueueState();
        if (running != null || closing || releasing || paused || pending.Count == 0) return;
        if(Needs(pending[0])!=null)
        {
            paused=true;
            Status.Text="Missing files   ·   Check queue";
            QueueState();
            QueuePanel();
            ArmIdle();
            return;
        }
        idle.Stop();
        current = pending[0];
        pending.RemoveAt(0);
        completed=0;
        if(!Checkpoint())
        {
            pending.Insert(0,current);
            current=null;
            QueueState();
            return;
        }
        var job = current;
        string? lastFile=null;
        Print? lastPrint=null;
        if (job.Label == "Polish") { polishCandidates.Clear(); polishParent = job.Parent; }
        string outcome="Finished";
        int batch = job.Count, steps = job.Recipe.Steps, done = 0;
        using var cancel = running = new CancellationTokenSource();
        loading=engine.ActiveLarge!=(job.Recipe.Model==Edition.Large) || job.Recipe.Mode==Mode.Remix;
        ActiveStep.Text=loading?"Preparing the model. Queue additions will resume when painting starts.":"Preparing picture…";
        QueueState();
        watch.Restart(); timer.Start();
        Amount.ScaleX = 0;
        try
        {
            var (source,mask) = studio.Prepare(job);
            var pose = studio.PreparePose(job);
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
            void Receive(Print p) => Dispatcher.Invoke(() =>
            {
                PaintingStarted();
                lastFile=p.File;
                lastPrint=p;
                done++;
                completed=done;
                if(!Checkpoint() || releaseAtBoundary) cancel.Cancel();
                session.Add(p);
                if (job.Label == "Polish" && p.Settings?.Label == "Polish") polishCandidates.Add(p);
                if (closing) return;
                ShowPrint(p);
                appendSketch?.Invoke(p);
                Next.Visibility = Prev.Visibility = session.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            });
            await Task.Run(() => engine.Run(job.Recipe, batch, source, mask, UpdateBar, Receive, cancel.Token,
                studio.Book.Settings.Keep == Retention.Immediate, job, pose));
            Status.Text = done == 1 ? "Saved to gallery" : $"Saved {done} images to gallery";
            Amount.ScaleX = 1;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            if(done<batch) outcome=releaseAtBoundary?"Paused":"Stopped";
            Status.Text = $"Stopped  ·  {done} saved" + (engine.Pid!=null && studio.Book.Settings.Keep!=Retention.Immediate ? "  ·  Engine ready" : "");
            Amount.ScaleX = 0;
        }
        catch (Exception ex)
        {
            outcome="Failed";
            paused = pending.Count > 0;
            Status.Text = "Generation stopped";
            Amount.ScaleX = 0;
            if (!closing) Alert(ex is OperationCanceledException ? "The engine timed out. Check last-run.log." : ex.Message);
        }
        finally
        {
            watch.Stop(); timer.Stop();
            Clock.Text = watch.Elapsed.TotalSeconds.ToString("F1") + " s";
            if(done<batch)
            {
                pending.Insert(0,QueueJournal.Tail(job,done));
                paused=true;
            }
            bool handoff=releaseAtBoundary;
            releaseAtBoundary=false;
            if(handoff)paused=pending.Count>0;
            loading=false;
            running = null; current = null; completed=0;
            Checkpoint();
            try { ledger.Append(new(DateTime.Now,job.Ticket!,outcome,job,done,lastFile)); if(done>0)recentWords=null; }
            catch(Exception ex) { logWarning="Couldn’t save a session entry. "+ex.Message; }
            if (!closing)
            {
                if (lastPrint != null && preview?.File != lastPrint.File) ShowPrint(lastPrint);
                QueueState();
                if (job.Label == "Polish" && polishCandidates.Count > 0 && lastPrint != null)
                {
                    Status.Text = $"Polish  ·  {polishCandidates.Count} candidates ready  ·  pick one or keep the original";
                    ShowPolishPanel(polishParent, polishCandidates.ToArray());
                }
                if (handoff) ReleaseVram();
                else if (pending.Count > 0 && !paused) _ = Dispatcher.InvokeAsync(Pump);
                else ArmIdle();
            }
        }
    }
    void ArmIdle()
    {
        idle.Stop();
        idle.Tick -= IdleElapsed;
        if (running != null || closing || engine.Pid == null) return;
        if (studio.Book.Settings.Keep == Retention.Immediate || (pending.Count==0 && studio.Book.Settings.Keep==Retention.AfterQueue)) { ReleaseVram(); return; }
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
            if (!closing && Drawer.IsVisible && PanelTitle.Text == "Settings") SettingsPanel();
            Pump();
        }
    }

    void ShowQueue(object sender, RoutedEventArgs e) => QueuePanel();
    void QueueNoticeClick(object sender,RoutedEventArgs e)
    {
        if(editing!=null){editing=null; QueueState(); QueuePanel();return;}
        paused=false;Pump();
    }
    void QueuePanel()
    {
        OpenPanel("Queue");
        if(queueError!=null)Add(Note("Queue storage   ·   "+queueError+(recoveryBlocked?" Check access and restart before generating.":"")));
        if(editing!=null)
        {
            Add(Heading("Editing job "+(pending.FindIndex(x=>ReferenceEquals(x,editing))+1)),
                Note("Change the form on the left, then choose Save job changes. The queue stays paused until you resume it."),
                Note(Summary(editing)));
            Row(Act("Save job changes",()=>Generate(this,new()),true),Act("Cancel edit",()=>QueueNoticeClick(this,new())));
            return;
        }
        Footer(Act("Session log",()=>SessionLog("")),Act(newestFirst?"New jobs first ✓":"New jobs last",()=>{newestFirst=!newestFirst;QueuePanel();}));
        Add(Note(newestFirst?"New jobs go to the front of the waiting list. The active batch finishes first.":"New jobs join the end of the waiting list."));
        if(logWarning!=null)Add(Note(logWarning));
        if(current!=null)
        {
            Add(Heading(loading?"Preparing model":"Painting now"),Note(Summary(current)));
            if(running?.IsCancellationRequested==false)
            {
                Row(Act(releaseAtBoundary?"Keep painting":"Release GPU after this image",()=>{
                    FinishOneClick(this,new());
                }));
                if(releaseAtBoundary)Add(Note("The current image will finish, then the queue will pause and the engine will close."));
            }
        }
        if(pending.Count>0)
        {
            bool? active=current!=null ? current.Recipe.Model==Edition.Large : engine.ActiveLarge;
            var grouped=BatchPlanner.Group(pending,active);
            var saved=BatchPlanner.Switches(pending,active)-BatchPlanner.Switches(grouped,active);
            if(saved>0)
            {
                Add(Note($"Group similar jobs to skip {saved} model change{(saved==1?"":"s")}. This changes the waiting order."));
                Row(Act("Group by model",()=>{pending.Clear();pending.AddRange(grouped);Checkpoint();QueueState();}));
            }
            Row(Act("Clear queue",ClearQueue));
            Add(Note(current==null?"Removes all waiting jobs. Saved images stay in the gallery.":"Clears waiting jobs only. The current batch keeps painting."));
        }
        if(paused)
        {
            Add(Heading("Paused"),Note(current!=null?"The current batch will finish. Resume to run waiting jobs.":"Unfinished images keep their seeds. Resume when you’re ready, or remove any you don’t need."));
            Row(Act("Resume",()=>{paused=false;Pump();},true),Act("Add to queue",()=>Enqueue([Capture()])));
        }
        else if(current!=null || pending.Count>0)
        {
            Row(Act("Add to queue",()=>Enqueue([Capture()]),true),Act("Pause after batch",()=>{paused=true;QueueState();}));
        }
        else
        {
            Add(Heading("Ready to paint"),Note("Generate starts immediately. While it paints, change the form and choose Add to queue. Each job keeps its own settings and mask."));
            Row(Act("Generate now",()=>Generate(this,new()),true),Act("Build queue first",()=>{paused=true;QueueState();}));
            return;
        }
        Add(Heading($"Waiting   ·   {pending.Count} jobs   /   {pending.Sum(x=>x.Count)} images"));
        foreach(var j in pending.ToArray())
        {
            int Index()=>pending.FindIndex(x=>ReferenceEquals(x,j));
            void Move(int step)
            {
                int i=Index(),to=i+step;
                if(i<0||to<0||to>=pending.Count)return;
                pending.RemoveAt(i);pending.Insert(to,j); Checkpoint(); QueueState();
            }
            Add(Heading($"{Index()+1}.   {ModelCatalog.Get(j.Recipe.Model).Name}   ·   {j.Recipe.Mode}   ·   {j.Count} image{(j.Count==1?"":"s")}"),
                Note(Summary(j)));
            if(Needs(j) is {} missing)Add(Note("Needs "+missing+". Restore the missing files or remove this job, then resume."));
            var up=Act("↑",()=>Move(-1));up.IsEnabled=Index()>0;up.ToolTip="Move earlier";
            var down=Act("↓",()=>Move(1));down.IsEnabled=Index()<pending.Count-1;down.ToolTip="Move later";
            Row(up,down,Act("First",()=>Move(-Index())),Act("Edit",()=>{Restore(j with {RandomSeed=false});editing=j;paused=true;QueueState();QueuePanel();}),
                Act("Duplicate",()=>{if(Blocked)throw new BusyException();if(pending.Count>=128)throw new ArgumentException("Queue full.");
                    pending.Insert(Index()+1,j with {Recipe=j.RandomSeed?j.Recipe with {Seed=Random.Shared.NextInt64(1,10000000000)}:j.Recipe,Grid=null,Cell=null,Sheet=null,BatchOffset=0,Ticket=Guid.NewGuid().ToString("N")});Checkpoint();QueueState();}),
                Act("Remove",()=>{pending.RemoveAt(Index());Checkpoint();QueueState();if(pending.Count==0)ArmIdle();}));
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
