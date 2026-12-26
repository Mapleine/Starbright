using Starbright;
using System.IO;
using System.Text.Json;

/// Deterministic queue checks: no window, no engine and no GPU.
/// QueueCore is compared against a verbatim reference model of the pre-refactor window logic,
/// replayed over the same event scripts, the same journal and a store that fails on demand.
internal static class QueueChecks
{
    static void Check(bool ok, string what)
    {
        if(!ok) throw new Exception(what);
        Console.WriteLine("PASS "+what);
    }

    sealed class FailStore(QueueJournal inner) : IQueueStore
    {
        public bool FailSaves, FailLoads;
        public void Save(Job? current, int completed, IReadOnlyList<Job> pending)
        {
            if(FailSaves) throw new IOException("injected write failure");
            inner.Save(current, completed, pending);
        }
        public List<Job> Load()
        {
            if(FailLoads) throw new IOException("injected load failure");
            return inner.Load();
        }
    }

    /// <summary>Reference model: the pre-refactor waiting-list, dispatch and finish logic copied verbatim.</summary>
    sealed class LegacyQueue(IQueueStore journal, Func<string> ticket)
    {
        public List<Job> pending = [];
        public Job? current, editing;
        public int completed;
        public bool paused, recoveryBlocked, releaseAtBoundary;
        public bool newestFirst = true;
        public string? queueError;
        public IReadOnlyList<Job> Waiting => pending;
        public int WaitingCount => pending.Count;
        public int WaitingImages => pending.Sum(j => j.Count);
        public Job? First => pending.Count==0 ? null : pending[0];
        public Job? Current => current;
        public int Completed => completed;
        public bool Paused => paused;
        public bool RecoveryBlocked => recoveryBlocked;
        public string? Error => queueError;
        public bool ReleaseAtBoundary => releaseAtBoundary;
        public int IndexOf(Job job) => pending.FindIndex(j => ReferenceEquals(j, job));

        public bool Recover()
        {
            try
            {
                pending=journal.Load();
                recoveryBlocked=false;
                queueError=null;
                if (pending.Count==0) return false;
                paused=true;
                return true;
            }
            catch(Exception e)
            {
                recoveryBlocked=e is not InvalidDataException;
                queueError=e.Message;
                return false;
            }
        }

        bool Checkpoint(List<Job>? next=null)
        {
            if(recoveryBlocked) { paused=true; return false; }
            try
            {
                journal.Save(current,completed,next??pending);
                queueError=null;
                return true;
            }
            catch(Exception e)
            {
                paused=true;
                queueError=(next==null?"Couldn’t save progress. ":"Change not applied. ")+
                    "Check free space and write access to Gallery/Studio/queue.json, then retry. "+e.Message;
                return false;
            }
        }

        public CommitOutcome Change(Action<List<Job>> edit)
        {
            var next=new List<Job>(pending);
            edit(next);
            if(!Checkpoint(next)) return CommitOutcome.WriteFailed;
            pending=next;
            return CommitOutcome.Saved;
        }

        public CommitOutcome Enqueue(IReadOnlyList<Job> jobs, string? prior)
        {
            if (pending.Count + jobs.Count > 128) throw new ArgumentException("The queue holds up to 128 waiting jobs.");
            foreach(var job in jobs) job.Validate();
            return Change(list=>list.InsertRange(newestFirst?0:list.Count,jobs.Select(j=>j with {
                Ticket=ticket(),BeforeBatch=j.Source==null?prior:null})));
        }

        public CommitOutcome Clear()
        {
            var outcome = Change(list=>list.Clear());
            if(outcome!=CommitOutcome.Saved) return outcome;
            editing=null;
            paused=false;
            return outcome;
        }

        public Job? BeginDispatch()
        {
            current = pending[0];
            pending.RemoveAt(0);
            completed=0;
            if(!Checkpoint())
            {
                pending.Insert(0,current);
                current=null;
                return null;
            }
            return current;
        }

        public bool ImageSaved(int done)
        {
            completed=done;
            return Checkpoint();
        }

        public BatchEnd Finish(Job job,int done,int batch)
        {
            if(done<batch)
            {
                pending.Insert(0,QueueJournal.Tail(job,done));
                paused=true;
            }
            bool handoff=releaseAtBoundary;
            releaseAtBoundary=false;
            if(handoff)paused=pending.Count>0;
            current=null;
            completed=0;
            bool checkpointed=Checkpoint();
            return new BatchEnd(done<batch, handoff, checkpointed, !paused && pending.Count>0);
        }

        public void HandleFailure() => paused = pending.Count > 0;
        public void SetPaused(bool value) => paused = value;
        public void ToggleReleaseAtBoundary() => releaseAtBoundary = !releaseAtBoundary;
        public void RequestReleaseAtBoundary() => releaseAtBoundary = true;
        public bool TakeReleaseAtBoundary()
        {
            var value=releaseAtBoundary;
            releaseAtBoundary=false;
            return value;
        }
        public Job? Editing { get => editing; set => editing = value; }
        public bool NewestFirst { get => newestFirst; set => newestFirst = value; }

        /// Derived view copied from the pre-refactor QueueState / QueuePanel formulas.
        public QueueView LegacyView(QueueUi ui)
        {
            string? activeModel=null;
            if(current!=null)
            {
                string name=ModelCatalog.Get(current.Recipe.Model).Name;
                activeModel=$"{(current.Recipe.Mode==Mode.Remix?"Refine":"Paint")}   ·   {name}   ·   {(current.Recipe.Model==Edition.Large?"3.8B":"2.9B")}";
                if(releaseAtBoundary)activeModel+="   ·   Will pause";
            }
            string action=ui.Loading?"Preparing model…":editing!=null ? "Save job changes" : ui.Running || paused ? "Add to queue" : "Generate artwork";
            return new QueueView(
                (paused?"Ⅱ ":"")+"Queue"+(pending.Count>0?$"  {pending.Count}":""),
                !ui.Running && ui.UnloadReady,
                ui.Running || pending.Count>0 && !paused,
                !ui.Cancelling,
                ui.CanvasBusy?"■  Stop edit":ui.Loading?"Cancel load":"■  Stop queue",
                current!=null && ui.Running && !ui.Cancelling,
                releaseAtBoundary?"Keep painting":"Pause after picture",
                releaseAtBoundary?"Keep painting":"Finish this picture, pause the queue and free the graphics card",
                pending.Count>0,
                current!=null,
                current!=null && !ui.Simple,
                activeModel,
                current!=null || !ui.Running,
                !ui.Blocked,
                action+"   ·   Ctrl + Enter"+(pending.Count>0 && newestFirst?"   ·   Goes first among waiting jobs":""),
                action,
                paused,
                editing!=null?"Editing a waiting job   ·   Cancel edit":pending.Count==0?"Queue paused   ·   Return to Generate":$"▶  Resume queue   ·   {pending.Count} waiting",
                !ui.Running);
        }
    }

    interface ISubject
    {
        QueueCore? Core { get; }
        bool Recover();
        CommitOutcome Change(Action<List<Job>> edit);
        CommitOutcome Enqueue(IReadOnlyList<Job> jobs, string? prior);
        CommitOutcome Clear();
        Job? BeginDispatch();
        bool ImageSaved(int done);
        BatchEnd Finish(Job job,int done,int batch);
        void HandleFailure();
        void SetPaused(bool value);
        void ToggleReleaseAtBoundary();
        void RequestReleaseAtBoundary();
        QueueView View(QueueUi ui);
    }
    sealed class CoreSubject(QueueCore core) : ISubject
    {
        public QueueCore? Core => core;
        public bool Recover() => core.Recover();
        public CommitOutcome Change(Action<List<Job>> edit) => core.Change(edit);
        public CommitOutcome Enqueue(IReadOnlyList<Job> jobs, string? prior) => core.Enqueue(jobs, prior);
        public CommitOutcome Clear() => core.Clear();
        public Job? BeginDispatch() => core.BeginDispatch();
        public bool ImageSaved(int done) => core.ImageSaved(done);
        public BatchEnd Finish(Job job,int done,int batch) => core.Finish(job, done, batch);
        public void HandleFailure() => core.HandleFailure();
        public void SetPaused(bool value) => core.SetPaused(value);
        public void ToggleReleaseAtBoundary() => core.ToggleReleaseAtBoundary();
        public void RequestReleaseAtBoundary() => core.RequestReleaseAtBoundary();
        public QueueView View(QueueUi ui) => core.View(ui);
    }

    sealed class Pair : IDisposable
    {
        public QueueCore Core { get; }
        public LegacyQueue Legacy { get; }
        readonly FailStore coreStore, legacyStore;
        public string CoreDir { get; }
        public string LegacyDir { get; }
        int coreTickets, legacyTickets;
        public FailStore CoreStore => coreStore;
        public FailStore LegacyStore => legacyStore;

        public Pair(string root, string name)
        {
            CoreDir = Path.Combine(root, name, "core");
            LegacyDir = Path.Combine(root, name, "legacy");
            Directory.CreateDirectory(CoreDir);
            Directory.CreateDirectory(LegacyDir);
            coreStore = new(new(CoreDir));
            legacyStore = new(new(LegacyDir));
            Core = new(coreStore, NextCoreTicket);
            Legacy = new(legacyStore, NextLegacyTicket);
        }
        string NextCoreTicket() => Ticket(++coreTickets);
        string NextLegacyTicket() => Ticket(++legacyTickets);
        public string NextTicket() => Ticket(++coreTickets);
        public string NextLegacyTicketValue() => Ticket(++legacyTickets);
        public void FailSaves(bool fail) { coreStore.FailSaves = fail; legacyStore.FailSaves = fail; }
        public void FailLoads(bool fail) { coreStore.FailLoads = fail; legacyStore.FailLoads = fail; }
        public void Dispose() { }
    }

    static string Ticket(int n) => new Guid(n, (short)(n >> 16), 0, new byte[8]).ToString("N");

    static readonly QueueUi[] UiMatrix =
    [
        new(false, false, false, false, false, false, false),
        new(false, true, false, true, false, true, false),
        new(true, false, true, false, true, false, true),
        new(false, false, false, true, true, true, false),
    ];

    static string Canon(Job? j) => JsonSerializer.Serialize(j);

    static void Compare(string label, Pair p)
    {
        var a = p.Core; var b = p.Legacy;
        if(!a.Waiting.Select(Canon).SequenceEqual(b.Waiting.Select(Canon)))
            throw new Exception(label+": waiting list differs\n core:   "+string.Join("\n         ", a.Waiting.Select(Canon))+"\n legacy: "+string.Join("\n         ", b.Waiting.Select(Canon)));
        if(a.WaitingCount != b.WaitingCount || a.WaitingImages != b.WaitingImages || a.Completed != b.Completed ||
            a.Paused != b.Paused || a.RecoveryBlocked != b.RecoveryBlocked || a.Error != b.Error ||
            a.ReleaseAtBoundary != b.ReleaseAtBoundary || a.NewestFirst != b.NewestFirst)
            throw new Exception(label+": queue state differs");
        if(Canon(a.Current) != Canon(b.Current))
            throw new Exception(label+": current job differs");
        foreach(var ui in UiMatrix)
            if(a.View(ui) != b.LegacyView(ui))
                throw new Exception(label+": derived view differs for "+ui);
        string ja = Path.Combine(p.CoreDir, "Studio", "queue.json");
        string jb = Path.Combine(p.LegacyDir, "Studio", "queue.json");
        if(File.Exists(ja) != File.Exists(jb))
            throw new Exception(label+": journal presence differs");
        if(File.Exists(ja) && File.ReadAllText(ja) != File.ReadAllText(jb))
            throw new Exception(label+": journal bytes differ");
    }

    static void Step(string label, Pair p, Action<ISubject> act)
    {
        act(new CoreSubject(p.Core));
        act(new LegacySubjectAdapter(p.Legacy));
        Compare(label, p);
    }

    sealed class LegacySubjectAdapter(LegacyQueue q) : ISubject
    {
        public QueueCore? Core => null;
        public bool Recover() => q.Recover();
        public CommitOutcome Change(Action<List<Job>> edit) => q.Change(edit);
        public CommitOutcome Enqueue(IReadOnlyList<Job> jobs, string? prior) => q.Enqueue(jobs, prior);
        public CommitOutcome Clear() => q.Clear();
        public Job? BeginDispatch() => q.BeginDispatch();
        public bool ImageSaved(int done) => q.ImageSaved(done);
        public BatchEnd Finish(Job job,int done,int batch) => q.Finish(job, done, batch);
        public void HandleFailure() => q.HandleFailure();
        public void SetPaused(bool value) => q.SetPaused(value);
        public void ToggleReleaseAtBoundary() => q.ToggleReleaseAtBoundary();
        public void RequestReleaseAtBoundary() => q.RequestReleaseAtBoundary();
        public QueueView View(QueueUi ui) => q.LegacyView(ui);
    }

    static Job MakeJob(int seed, int count = 1, string? source = null, string? label = null, string? grid = null, string? cell = null, string? sheet = null, Edition model = Edition.Turbo)
    {
        var mode = source == null ? Mode.Text : Mode.Reference;
        var r = new Recipe(model, "garden "+seed, Recipe.Avoid, 768, 768, seed, 6, mode);
        var j = new Job(r, count, false, source, Label: label, Grid: grid, Cell: cell, Sheet: sheet);
        j.Validate();
        return j;
    }

    static void SameThrows<T>(string label, Action core, Action legacy) where T : Exception
    {
        bool a = false, b = false;
        try { core(); } catch(T) { a = true; }
        try { legacy(); } catch(T) { b = true; }
        Check(a && b, label);
    }

    public static void Run(string root)
    {
        Directory.CreateDirectory(root);
        FullQueue(root);
        RestartAfterEachImage(root);
        FailedWrites(root);
        CancelAndHandoff(root);
        RecoveryErrors(root);
        RunnerScenarios(root).GetAwaiter().GetResult();
        Console.WriteLine("PASS queue replay parity, view parity and engine boundary");
    }

    static void FullQueue(string root)
    {
        using var p = new Pair(root, "full");
        for(int i=0;i<128;i++)
        {
            var job = MakeJob(1000+i, 1+i%3, source: i%5==0 ? "ref-"+i : null);
            Step("full enqueue "+i, p, s => s.Enqueue([job], "prior-1"));
        }
        Check(p.Core.Waiting.Count==128 && p.Core.Waiting.Any(j=>j.Source==null && j.BeforeBatch=="prior-1") &&
            p.Core.Waiting.Any(j=>j.Source!=null && j.BeforeBatch==null), "full queue assigns tickets and batch snapshot");
        SameThrows<ArgumentException>("capacity rejects the 129th job",
            () => p.Core.Enqueue([MakeJob(9000)], null), () => p.Legacy.Enqueue([MakeJob(9000)], null));
        Step("duplicate inserts after source", p, s => s.Change(list => {
            var j = list[5];
            var copy = j with { Recipe = j.Recipe with { Seed = 7777 }, Grid = null, Cell = null, Sheet = null,
                BatchOffset = 0, Ticket = Ticket(555001) };
            list.Insert(6, copy);
        }));
        Step("move earlier", p, s => s.Change(list => { var j = list[10]; list.RemoveAt(10); list.Insert(2, j); }));
        Step("move later", p, s => s.Change(list => { var j = list[2]; list.RemoveAt(2); list.Insert(40, j); }));
        Step("edit replacement keeps sheet position and refreshes ticket", p, s => s.Change(list => {
            var old = list[7];
            var replacement = MakeJob(8888, 2, label: old.Label, grid: old.Grid, cell: old.Cell, sheet: old.Sheet);
            list[7] = replacement with { Grid = old.Grid, Cell = old.Cell, Label = old.Label, Sheet = old.Sheet,
                BeforeBatch = old.BeforeBatch, Ticket = Ticket(900000 + 7) };
        }));
        Step("remove middle job", p, s => s.Change(list => list.RemoveAt(9)));
        var grouped = BatchPlanner.Group(p.Core.Waiting, false);
        Step("group by model reorders waiting list", p, s => s.Change(list => { list.Clear(); list.AddRange(grouped); }));
        Step("clear waiting list", p, s => s.Clear());
        Check(p.Core.WaitingCount==0 && !p.Core.Paused && p.Core.Error==null, "clear leaves a ready empty queue");
        p.Core.NewestFirst = false; p.Legacy.NewestFirst = false;
        Step("enqueue with newest last", p, s => s.Enqueue([MakeJob(1), MakeJob(2)], null));
        Check(p.Core.Waiting.Select(j=>j.Recipe.Seed).SequenceEqual(new long[]{1,2}), "newest-last appends to the end");
        Console.WriteLine("PASS queue replay: full list, capacity, edits, grouping and ordering");
    }

    static void RestartAfterEachImage(string root)
    {
        using var p = new Pair(root, "restart");
        p.Core.NewestFirst = false; p.Legacy.NewestFirst = false;
        Step("restart script enqueues", p, s => s.Enqueue([MakeJob(100,3), MakeJob(200,2), MakeJob(300,1)], null));
        var first = StepDispatch("restart first dispatch", p);
        Check(first.Recipe.Seed==100 && first.Count==3, "first batch keeps seed and count");
        Step("restart saves first image", p, s => s.ImageSaved(1));
        var ticket = p.Core.Current!.Ticket;
        // A committed PNG must advance the seeded prefix on reopen even when the journal lagged.
        string png = Path.Combine(p.CoreDir, "test.png");
        File.WriteAllBytes(png, File.ReadAllBytes("Starbright/Art/Library.png"));
        PrintStore.Save(png, p.CoreDir, new(first.Recipe with { Seed = 100 }, "committed.png", 1, DateTime.Now, first));
        var reopenedCore = new QueueCore(new QueueJournal(p.CoreDir), () => Ticket(424242));
        var reopenedLegacyJournal = new QueueJournal(p.LegacyDir);
        bool rc = reopenedCore.Recover();
        var legacyWaiting = reopenedLegacyJournal.Load();
        Check(rc && reopenedCore.Paused, "reopen is restored paused");
        Check(reopenedCore.Waiting.Select(Canon).SequenceEqual(legacyWaiting.Select(Canon)), "reopen matches the journal");
        Check(reopenedCore.Waiting[0].Ticket == ticket && reopenedCore.Waiting[0].Recipe.Seed == 101 &&
            reopenedCore.Waiting[0].Count == 2 && reopenedCore.Waiting[0].BatchOffset == 1 &&
            reopenedCore.Waiting.Select(j=>j.Recipe.Seed).SequenceEqual(new long[]{101,200,300}),
            "PNG advances the committed seed prefix on reopen");
        Check(reopenedCore.First!.Ticket == ticket, "resumed tail keeps its ticket");

        // Reopened queue never auto-starts: BeginDispatch only happens after resume.
        var resumed = new QueueCore(new QueueJournal(p.CoreDir), () => Ticket(424243));
        resumed.Recover();
        resumed.SetPaused(false);
        var tail = resumed.BeginDispatch();
        Check(tail != null && tail.Ticket == ticket && tail.Recipe.Seed == 101 && tail.Count == 2 && tail.BatchOffset == 1,
            "resumed tail dispatches with the same ticket and next seed");

        Step("restart saves second and third image", p, s => { s.ImageSaved(2); s.ImageSaved(3); });
        var end1 = StepFinish("restart finishes full batch", p, first, 3, 3);
        Check(!end1.Interrupted && !end1.Handoff && end1.Continue, "completed batch continues to the next waiting job");
        Check(p.Core.Waiting.Select(j=>j.Recipe.Seed).SequenceEqual(new long[]{200,300}), "order preserved after full batch");
        var second = StepDispatch("restart second batch", p);
        Step("restart saves one of two", p, s => s.ImageSaved(1));
        var end2 = StepFinish("restart interrupted batch keeps tail", p, second, 1, 2);
        Check(end2.Interrupted && !end2.Handoff && !end2.Continue && p.Core.Paused, "interrupted batch pauses and keeps the tail");
        Check(p.Core.Waiting.Count==2 && p.Core.Waiting[0].Ticket==second.Ticket && p.Core.Waiting[0].Recipe.Seed==201 &&
            p.Core.Waiting[0].Count==1 && p.Core.Waiting[0].BatchOffset==1, "interrupted tail stays at the front with its ticket");

        // Reopen after the interrupted batch.
        var reopened2 = new QueueCore(new QueueJournal(p.CoreDir));
        Check(reopened2.Recover() && reopened2.Paused, "reopen after interruption is paused");
        Check(reopened2.Waiting.Select(Canon).SequenceEqual(p.Legacy.Waiting.Select(Canon)), "reopen after interruption matches legacy");
        Console.WriteLine("PASS queue replay: restart after each saved image and interrupted tail");
    }

    static Job StepDispatch(string label, Pair p)
    {
        var a = p.Core.BeginDispatch();
        var b = p.Legacy.BeginDispatch();
        Check(Canon(a) == Canon(b) && a != null, label);
        Compare(label, p);
        return a!;
    }

    static BatchEnd StepFinish(string label, Pair p, Job job, int done, int batch)
    {
        var a = p.Core.Finish(job, done, batch);
        var b = p.Legacy.Finish(job, done, batch);
        Check(a == b, label+" (result)");
        Compare(label, p);
        return a;
    }

    static void FailedWrites(string root)
    {
        using var p = new Pair(root, "failed");
        p.Core.NewestFirst = false; p.Legacy.NewestFirst = false;
        Step("failed-write script enqueues", p, s => s.Enqueue([MakeJob(400,2), MakeJob(500,1)], null));
        p.FailSaves(true);
        Step("failed remove is rejected", p, s => s.Change(list => list.RemoveAt(0)));
        Check(p.Core.WaitingCount==2 && p.Core.Paused && p.Core.Error!.StartsWith("Change not applied. "), "failed edit keeps the old list");
        Step("failed enqueue is rejected", p, s => s.Enqueue([MakeJob(600)], null));
        Check(p.Core.WaitingCount==2, "failed enqueue does not leak");
        var blocked = p.Core.BeginDispatch();
        var blockedLegacy = p.Legacy.BeginDispatch();
        Check(blocked == null && blockedLegacy == null && p.Core.Current == null && p.Core.WaitingCount==2 &&
            p.Core.Error!.StartsWith("Couldn’t save progress. "), "failed dispatch puts the job back");
        Compare("failed dispatch", p);
        p.FailSaves(false);
        Step("resume after failure", p, s => s.SetPaused(false));
        var job = StepDispatch("dispatch after unlock", p);
        p.FailSaves(true);
        Step("failed progress write still advances memory", p, s => { Check(!s.ImageSaved(1), "image saved reports failed journal write"); });
        Check(p.Core.Completed==1 && p.Core.Paused && p.Core.Error!.StartsWith("Couldn’t save progress. "),
            "committed PNG advances the completed prefix even when the journal write fails");
        p.FailSaves(false);
        Step("retry progress write clears the error", p, s => { Check(s.ImageSaved(1), "retry accepts the write"); });
        Check(p.Core.Error==null, "successful write clears the queue error");
        p.FailSaves(true);
        var end = StepFinish("failed finish keeps tail unsaved", p, job, 1, 2);
        Check(end.Interrupted && !end.Checkpointed && !end.Continue && p.Core.Paused, "failed finish stays paused and reports the write failure");
        p.FailSaves(false);
        var reopened = new QueueCore(new QueueJournal(p.CoreDir));
        Check(reopened.Recover() && reopened.Paused, "reopen after failed write recovers the last saved snapshot");
        Check(reopened.Waiting.Select(Canon).SequenceEqual(new QueueJournal(p.LegacyDir).Load().Select(Canon)), "failed-write reopen matches legacy journal");
        Console.WriteLine("PASS queue replay: failed writes never leak edits and keep committed progress");
    }

    static void CancelAndHandoff(string root)
    {
        using var p = new Pair(root, "cancel");
        p.Core.NewestFirst = false; p.Legacy.NewestFirst = false;
        Step("cancel script enqueues", p, s => s.Enqueue([MakeJob(700,3), MakeJob(800,1), MakeJob(900,1)], null));
        var job = StepDispatch("cancel dispatch", p);
        Step("request release at boundary", p, s => s.RequestReleaseAtBoundary());
        Check(p.Core.View(new(false,false,false,true,false,false,false)).FinishLabel=="Keep painting", "boundary label flips");
        Step("image saved before boundary", p, s => { Check(s.ImageSaved(1), "first image saved"); });
        var end = StepFinish("handoff pauses after the image", p, job, 1, 3);
        Check(end.Interrupted && end.Handoff && !end.Continue && p.Core.Paused && !p.Core.ReleaseAtBoundary,
            "handoff pauses with the tail waiting and resets the flag");
        Step("resume after handoff", p, s => s.SetPaused(false));
        var tail = StepDispatch("resume dispatches the tail", p);
        Check(tail.Ticket==job.Ticket && tail.Recipe.Seed==701 && tail.Count==2, "tail keeps ticket and continues its seed");
        var immediate = StepFinish("stop before any image keeps the same tail", p, tail, 0, 2);
        Check(immediate.Interrupted && !immediate.Handoff && p.Core.Paused, "stop with zero saved pauses unchanged");
        Step("clear and prepare final handoff", p, s => s.Clear());
        Step("enqueue final job", p, s => s.Enqueue([MakeJob(950,1)], null));
        Step("resume before final handoff", p, s => s.SetPaused(false));
        var last = StepDispatch("final dispatch", p);
        Step("final requests boundary", p, s => s.RequestReleaseAtBoundary());
        Step("final saves its image", p, s => s.ImageSaved(1));
        var final = StepFinish("handoff with nothing waiting does not pause", p, last, 1, 1);
        Check(!final.Interrupted && final.Handoff && !final.Continue && !p.Core.Paused, "handoff with empty waiting list leaves the queue ready");
        p.Core.Enqueue([MakeJob(960,1)], null); p.Legacy.Enqueue([MakeJob(960,1)], null);
        p.Core.HandleFailure(); p.Legacy.HandleFailure();
        Compare("failure pauses with waiting jobs", p);
        Check(p.Core.Paused, "engine failure pauses when work remains");
        p.Core.SetPaused(false); p.Legacy.SetPaused(false);
        Step("toggle boundary twice", p, s => { s.ToggleReleaseAtBoundary(); s.ToggleReleaseAtBoundary(); });
        Console.WriteLine("PASS queue replay: stop, resume, handoff and failure transitions");
    }

    static void RecoveryErrors(string root)
    {
        using var p = new Pair(root, "recovery");
        p.Core.NewestFirst = false; p.Legacy.NewestFirst = false;
        p.Core.Enqueue([MakeJob(1200,2)], null);
        p.Legacy.Enqueue([MakeJob(1200,2)], null);
        string coreFile = Path.Combine(p.CoreDir, "Studio", "queue.json");
        string legacyFile = Path.Combine(p.LegacyDir, "Studio", "queue.json");
        File.WriteAllText(coreFile, "{"); File.WriteAllText(legacyFile, "{");
        var a = p.Core.Recover(); var b = p.Legacy.Recover();
        Check(!a && !b && !p.Core.RecoveryBlocked && p.Core.Error! == p.Legacy.Error && p.Core.Error!.Contains("Saved queue unreadable"),
            "corrupt journal quarantines and is not a locked recovery");
        Compare("corrupt recovery", p);
        Check(Directory.GetFiles(Path.Combine(p.CoreDir, "Studio"), "queue.corrupt-*.json").Length == 1 &&
            Directory.GetFiles(Path.Combine(p.LegacyDir, "Studio"), "queue.corrupt-*.json").Length == 1,
            "corrupt journal copy preserved");
        // Valid journal, then a load failure that must block recovery but keep the previous list.
        p.CoreStore.FailLoads = true; p.LegacyStore.FailLoads = true;
        p.Core.Enqueue([MakeJob(1300)], null); p.Legacy.Enqueue([MakeJob(1300)], null);
        p.Core.Recover(); p.Legacy.Recover();
        Check(p.Core.RecoveryBlocked && p.Core.Error=="injected load failure" && p.Core.WaitingCount==2,
            "locked queue blocks recovery and keeps saved jobs");
        Compare("locked recovery", p);
        Step("blocked change is refused", p, s => s.Change(list => list.RemoveAt(0)));
        Check(p.Core.WaitingCount==2 && p.Core.Error=="injected load failure", "blocked edit does not overwrite the error");
        p.CoreStore.FailLoads = false; p.LegacyStore.FailLoads = false;
        Step("retry recovers paused", p, s => { Check(s.Recover(), "retry restores waiting jobs"); });
        Check(!p.Core.RecoveryBlocked && p.Core.Error==null && p.Core.Paused && p.Core.WaitingCount==2,
            "retry clears the block and restores paused");
        Console.WriteLine("PASS queue replay: corrupt, locked and retried recovery");
    }

    sealed class FakeEngine : IQueueEngine
    {
        public int? Pid => null;
        public bool? ActiveLarge => null;
        public required Func<Action<Update>, Action<Print>, CancellationToken, Task> Script;
        public Task Run(Recipe first, int count, byte[]? source, byte[]? mask, Action<Update> progress, Action<Print> saved,
            CancellationToken token, bool immediate, Job? settings, byte[]? pose) => Script(progress, saved, token);
    }

    static async Task<BatchResult> Scenario(string root, string name, Job job, IEnumerable<Job> waiting,
        Func<Job, CancellationTokenSource, Action<Update>, Action<Print>, Task> script,
        Action<LegacyQueue, Job, int, bool> legacyDrive, Func<Pair, Job, BatchResult, bool> expect, string label,
        Action<Pair>? setup = null)
    {
        using var p = new Pair(root, name);
        p.Core.NewestFirst = false; p.Legacy.NewestFirst = false;
        p.Core.Enqueue([job, .. waiting], null);
        p.Legacy.Enqueue([job, .. waiting], null);
        setup?.Invoke(p);
        var coreJob = p.Core.BeginDispatch();
        var legacyJob = p.Legacy.BeginDispatch();
        Check(coreJob != null && legacyJob != null, label+" dispatch");
        using var cancel = new CancellationTokenSource();
        var engine = new FakeEngine { Script = (progress, saved, token) => script(coreJob!, cancel, progress, saved) };
        var runner = new QueueBatchRunner(p.Core, engine);
        var updates = new List<Update>();
        var prints = new List<Print>();
        int paintingStarted = 0;
        var result = await runner.RunAsync(coreJob!, _ => (null, null), _ => null, u => updates.Add(u), pr => prints.Add(pr),
            null, cancel, immediate: false, () => paintingStarted++);
        legacyDrive(p.Legacy, legacyJob!, result.Done, result.Failed);
        Compare(label, p);
        Check(expect(p, coreJob!, result), label);
        return result;
    }

    static Print FakePrint(Job job, int index) =>
        new(job.Recipe with { Seed = job.Recipe.Seed + index }, $"Batch-test/{index + 1:00}.png", 1.0, DateTime.Now, job);

    static async Task RunnerScenarios(string root)
    {
        var baseJob = MakeJob(2000, 3);
        var waiting = new[] { MakeJob(2100, 1), MakeJob(2200, 2) };

        // 1. Two saved pictures of three, then the batch ends normally: unfinished tail stays paused.
        await Scenario(root, "runner-finished", baseJob, waiting,
            async (job, cancel, progress, saved) =>
            {
                progress(new("Preparing image", 0, 0));
                progress(new("Painting", 0, 1));
                saved(FakePrint(job, 0));
                saved(FakePrint(job, 1));
                await Task.Yield();
            },
            (legacy, job, done, failed) => { legacy.ImageSaved(1); legacy.ImageSaved(2); legacy.Finish(job, done, job.Count); },
            (p, job, r) => r.Outcome=="Finished" && r.Done==2 && !r.Failed && r.Failure==null && r.LastFile=="Batch-test/02.png" &&
                r.LastPrint!=null && r.End.Interrupted && !r.End.Continue && p.Core.Paused &&
                p.Core.Waiting.Count==3 && p.Core.Waiting[0].Ticket==job.Ticket && p.Core.Waiting[0].Recipe.Seed==2002 &&
                p.Core.Waiting[0].Count==1 && p.Core.Waiting[0].BatchOffset==2,
            "engine boundary: finished batch keeps the unfinished tail paused with the same ticket");

        // 2. Cancelled during startup (delayed prompt acceptance): no picture saved, tail unchanged.
        await Scenario(root, "runner-cancel-startup", baseJob, waiting,
            async (job, cancel, progress, saved) =>
            {
                progress(new("Loading model", 0, 0));
                cancel.Cancel();
                await Task.Yield();
                cancel.Token.ThrowIfCancellationRequested();
            },
            (legacy, job, done, failed) => { legacy.SetPaused(true); legacy.Finish(job, done, job.Count); },
            (p, job, r) => r.Outcome=="Stopped" && r.Done==0 && !r.Failed && r.Failure==null && !r.End.Continue && p.Core.Paused &&
                p.Core.Waiting.Count==3 && p.Core.Waiting[0].Ticket==job.Ticket && p.Core.Waiting[0].Recipe.Seed==2000 &&
                p.Core.Waiting[0].Count==3 && p.Core.Waiting[0].BatchOffset==0,
            "engine boundary: cancel during startup stops with the batch intact");

        // 3. Cancelled during startup with pause-after-picture requested: outcome is Paused and handoff resets.
        await Scenario(root, "runner-cancel-boundary", baseJob, waiting,
            async (job, cancel, progress, saved) =>
            {
                progress(new("Loading model", 0, 0));
                cancel.Cancel();
                await Task.Yield();
                cancel.Token.ThrowIfCancellationRequested();
            },
            (legacy, job, done, failed) => { legacy.SetPaused(true); legacy.Finish(job, done, job.Count); },
            (p, job, r) => r.Outcome=="Paused" && r.Done==0 && r.End.Handoff && !r.End.Continue && p.Core.Paused &&
                !p.Core.ReleaseAtBoundary && p.Core.Waiting.Count==3 && p.Core.Waiting[0].Recipe.Seed==2000,
            "engine boundary: pause-after-picture turns a startup cancel into Paused",
            setup: p => { p.Core.RequestReleaseAtBoundary(); p.Legacy.RequestReleaseAtBoundary(); });

        // 4. Missing prompt id / lost websocket: failure before any picture keeps the batch.
        await Scenario(root, "runner-missing-id", baseJob, waiting,
            async (job, cancel, progress, saved) =>
            {
                progress(new("Loading model", 0, 0));
                await Task.Yield();
                throw new InvalidOperationException("ComfyUI lost the prompt (missing prompt_id).");
            },
            (legacy, job, done, failed) => { legacy.HandleFailure(); legacy.Finish(job, done, job.Count); },
            (p, job, r) => r.Outcome=="Failed" && r.Failed && r.Done==0 && r.Failure is InvalidOperationException &&
                r.Failure.Message.Contains("missing prompt_id") && !r.End.Continue && p.Core.Paused &&
                p.Core.Waiting.Count==3 && p.Core.Waiting[0].Ticket==job.Ticket && p.Core.Waiting[0].Recipe.Seed==2000 &&
                p.Core.Waiting[0].Count==3,
            "engine boundary: missing prompt id fails with the batch intact and paused");

        // 5. Backend exits after one saved picture: tail continues at the next seed.
        await Scenario(root, "runner-backend-exit", baseJob, waiting,
            async (job, cancel, progress, saved) =>
            {
                progress(new("Painting", 0, 1));
                saved(FakePrint(job, 0));
                await Task.Yield();
                throw new IOException("backend exited");
            },
            (legacy, job, done, failed) => { legacy.ImageSaved(1); legacy.HandleFailure(); legacy.Finish(job, done, job.Count); },
            (p, job, r) => r.Outcome=="Failed" && r.Failed && r.Done==1 && r.Failure is IOException && r.LastFile=="Batch-test/01.png" &&
                !r.End.Continue && p.Core.Paused && p.Core.Waiting.Count==3 && p.Core.Waiting[0].Ticket==job.Ticket &&
                p.Core.Waiting[0].Recipe.Seed==2001 && p.Core.Waiting[0].Count==2 && p.Core.Waiting[0].BatchOffset==1,
            "engine boundary: backend exit after one picture keeps the seed tail at the front");

        // 6. Device contention at startup: same failure path, batch fully intact.
        await Scenario(root, "runner-contention", baseJob, waiting,
            async (job, cancel, progress, saved) =>
            {
                await Task.Yield();
                throw new InvalidOperationException("Another process started on the 4070 SUPER. Finish that work before continuing.");
            },
            (legacy, job, done, failed) => { legacy.HandleFailure(); legacy.Finish(job, done, job.Count); },
            (p, job, r) => r.Outcome=="Failed" && r.Failed && r.Done==0 && r.Failure!.Message.Contains("Another process") && p.Core.Paused &&
                p.Core.Waiting.Count==3 && p.Core.Waiting[0].Ticket==job.Ticket && p.Core.Waiting[0].Recipe.Seed==2000 &&
                p.Core.Waiting[0].Count==3,
            "engine boundary: device contention fails paused with the batch intact");

        // 7. Stale progress and a late save after cancellation still follow the legacy path.
        await Scenario(root, "runner-stale", baseJob, waiting,
            async (job, cancel, progress, saved) =>
            {
                cancel.Cancel();
                progress(new("Painting", 0, 3));
                saved(FakePrint(job, 0));
                await Task.Yield();
                cancel.Token.ThrowIfCancellationRequested();
            },
            (legacy, job, done, failed) => { legacy.ImageSaved(1); legacy.SetPaused(true); legacy.Finish(job, done, job.Count); },
            (p, job, r) => r.Outcome=="Stopped" && r.Done==1 && r.End.Interrupted && p.Core.Paused &&
                p.Core.Waiting.Count==3 && p.Core.Waiting[0].Recipe.Seed==2001 && p.Core.Waiting[0].Count==2,
            "engine boundary: late save after cancellation advances the completed prefix like the legacy window");

        // 8. Timeout (OperationCanceledException without a user cancel) is a failure, not a stop.
        await Scenario(root, "runner-timeout", baseJob, waiting,
            async (job, cancel, progress, saved) =>
            {
                await Task.Yield();
                throw new OperationCanceledException("engine timeout");
            },
            (legacy, job, done, failed) => { legacy.HandleFailure(); legacy.Finish(job, done, job.Count); },
            (p, job, r) => r.Outcome=="Failed" && r.Failed && r.Failure is OperationCanceledException && p.Core.Paused &&
                p.Core.Waiting.Count==3 && p.Core.Waiting[0].Recipe.Seed==2000,
            "engine boundary: engine timeout without user cancel is reported as failure");
    }
}
