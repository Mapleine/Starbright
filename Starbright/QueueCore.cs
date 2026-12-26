using System.IO;

namespace Starbright;

/// <summary>Journal contract for the queue. QueueJournal is the production store; Checks wrap it to fail writes.</summary>
internal interface IQueueStore
{
    void Save(Job? current, int completed, IReadOnlyList<Job> pending);
    List<Job> Load();
}

/// <summary>Engine boundary for one dispatched batch. Engine is the production implementation; Checks fake it.</summary>
internal interface IQueueEngine
{
    int? Pid { get; }
    bool? ActiveLarge { get; }
    Task Run(Recipe first, int count, byte[]? source, byte[]? mask, Action<Update> progress, Action<Print> saved,
        CancellationToken token, bool immediate, Job? settings, byte[]? pose);
}

internal enum CommitOutcome { Saved, WriteFailed, Blocked }

/// <summary>Window inputs that are not queue state.</summary>
internal readonly record struct QueueUi(bool CanvasBusy, bool Loading, bool Blocked, bool Running, bool Cancelling, bool UnloadReady, bool Simple);

/// <summary>Derived button availability and activity text for the current queue state.</summary>
internal sealed record QueueView(
    string Badge, bool UnloadEnabled, bool StopVisible, bool StopEnabled, string StopLabel,
    bool FinishOneEnabled, string FinishLabel, string FinishTip,
    bool ClearEnabled, bool ActivityVisible, bool Twinkle, string? ActiveModel,
    bool GoActive, bool GoEnabled, string GoTip, string ActionText,
    bool NoticeVisible, string Notice, bool PrevNextEnabled);

internal sealed record BatchEnd(bool Interrupted, bool Handoff, bool Checkpointed, bool Continue);

internal sealed record BatchResult(string Outcome, int Done, int Batch, Print? LastPrint, string? LastFile, bool Failed, Exception? Failure, BatchEnd End);

/// <summary>
/// Plain queue state: waiting list, active job progress, edit/pause flags and committed journal state.
/// Owned by the window's dispatcher thread. Waiting-list edits only become visible after the journal accepted them;
/// completion is already committed by the PNG and advances even when the following journal write fails.
/// </summary>
internal sealed class QueueCore(IQueueStore store, Func<string>? newTicket = null)
{
    public const int Capacity = 128;
    readonly Func<string> ticket = newTicket ?? (() => Guid.NewGuid().ToString("N"));
    List<Job> pending = [];
    int completed;

    public Job? Current { get; private set; }
    public int Completed => completed;
    public bool Paused { get; private set; }
    public bool RecoveryBlocked { get; private set; }
    public string? Error { get; private set; }
    public bool ReleaseAtBoundary { get; private set; }
    public Job? Editing { get; set; }
    public bool NewestFirst { get; set; } = true;
    public IReadOnlyList<Job> Waiting => pending;
    public int WaitingCount => pending.Count;
    public int WaitingImages => pending.Sum(j => j.Count);
    public Job? First => pending.Count == 0 ? null : pending[0];

    /// <summary>Loads the saved queue. Returns whether waiting jobs were restored; restarts are always paused.</summary>
    public bool Recover()
    {
        try
        {
            var loaded = store.Load();
            pending = loaded;
            RecoveryBlocked = false;
            Error = null;
            if (pending.Count == 0) return false;
            Paused = true;
            return true;
        }
        catch (Exception e)
        {
            RecoveryBlocked = e is not InvalidDataException;
            Error = e.Message;
            return false;
        }
    }

    CommitOutcome Commit(List<Job>? next = null)
    {
        if (RecoveryBlocked) { Paused = true; return CommitOutcome.Blocked; }
        try
        {
            store.Save(Current, completed, next ?? pending);
            Error = null;
            return CommitOutcome.Saved;
        }
        catch (Exception e)
        {
            Paused = true;
            Error = (next == null ? "Couldn’t save progress. " : "Change not applied. ") +
                "Check free space and write access to Gallery/Studio/queue.json, then retry. " + e.Message;
            return CommitOutcome.WriteFailed;
        }
    }

    /// <summary>Commits an edited copy of the waiting list; a refused write leaves the visible list unchanged.</summary>
    public CommitOutcome Change(Action<List<Job>> edit)
    {
        var next = new List<Job>(pending);
        edit(next);
        var outcome = Commit(next);
        if (outcome != CommitOutcome.Saved) return outcome;
        pending = next;
        return outcome;
    }

    /// <summary>Validates, assigns tickets and appends waiting jobs through one journal commit.</summary>
    public CommitOutcome Enqueue(IReadOnlyList<Job> jobs, string? prior)
    {
        if (pending.Count + jobs.Count > Capacity) throw new ArgumentException("The queue holds up to 128 waiting jobs.");
        foreach (var job in jobs) job.Validate();
        var added = jobs.Select(j => j with { Ticket = ticket(), BeforeBatch = j.Source == null ? prior : null }).ToList();
        return Change(list => list.InsertRange(NewestFirst ? 0 : list.Count, added));
    }

    public CommitOutcome Clear()
    {
        var outcome = Change(list => list.Clear());
        if (outcome != CommitOutcome.Saved) return outcome;
        Editing = null;
        Paused = false;
        return outcome;
    }

    public int IndexOf(Job job) => pending.FindIndex(j => ReferenceEquals(j, job));

    /// <summary>Takes the first waiting job as current. A refused journal write puts it back at the front.</summary>
    public Job? BeginDispatch()
    {
        var job = pending[0];
        pending.RemoveAt(0);
        Current = job;
        completed = 0;
        if (Commit() != CommitOutcome.Saved)
        {
            pending.Insert(0, job);
            Current = null;
            return null;
        }
        return job;
    }

    /// <summary>Advances the completed prefix after a committed PNG. False when the journal write failed.</summary>
    public bool ImageSaved(int done)
    {
        completed = done;
        return Commit() == CommitOutcome.Saved;
    }

    /// <summary>Ends the active batch: keeps an interrupted tail at the front, applies handoff, clears current and commits.</summary>
    public BatchEnd Finish(Job job, int done, int batch)
    {
        if (done < batch) { pending.Insert(0, QueueJournal.Tail(job, done)); Paused = true; }
        bool handoff = ReleaseAtBoundary;
        ReleaseAtBoundary = false;
        if (handoff) Paused = pending.Count > 0;
        Current = null;
        completed = 0;
        bool checkpointed = Commit() == CommitOutcome.Saved;
        return new BatchEnd(done < batch, handoff, checkpointed, !Paused && pending.Count > 0);
    }

    public void HandleFailure() => Paused = pending.Count > 0;
    public void SetPaused(bool value) => Paused = value;
    public void ToggleReleaseAtBoundary() => ReleaseAtBoundary = !ReleaseAtBoundary;
    public void RequestReleaseAtBoundary() => ReleaseAtBoundary = true;
    public bool TakeReleaseAtBoundary()
    {
        var value = ReleaseAtBoundary;
        ReleaseAtBoundary = false;
        return value;
    }

    public QueueView View(QueueUi ui)
    {
        var current = Current;
        string? activeModel = null;
        if (current != null)
        {
            activeModel = $"{(current.Recipe.Mode == Mode.Remix ? "Refine" : "Paint")}   ·   {ModelCatalog.Get(current.Recipe.Model).Name}   ·   {(current.Recipe.Model == Edition.Large ? "3.8B" : "2.9B")}";
            if (ReleaseAtBoundary) activeModel += "   ·   Will pause";
        }
        var action = ui.Loading ? "Preparing model…" : Editing != null ? "Save job changes" : ui.Running || Paused ? "Add to queue" : "Generate artwork";
        var notice = Editing != null ? "Editing a waiting job   ·   Cancel edit" :
            WaitingCount == 0 ? "Queue paused   ·   Return to Generate" : $"▶  Resume queue   ·   {WaitingCount} waiting";
        return new QueueView(
            Badge: (Paused ? "Ⅱ " : "") + "Queue" + (WaitingCount > 0 ? $"  {WaitingCount}" : ""),
            UnloadEnabled: !ui.Running && ui.UnloadReady,
            StopVisible: ui.Running || WaitingCount > 0 && !Paused,
            StopEnabled: !ui.Cancelling,
            StopLabel: ui.CanvasBusy ? "■  Stop edit" : ui.Loading ? "Cancel load" : "■  Stop queue",
            FinishOneEnabled: current != null && ui.Running && !ui.Cancelling,
            FinishLabel: ReleaseAtBoundary ? "Keep painting" : "Pause after picture",
            FinishTip: ReleaseAtBoundary ? "Keep painting" : "Finish this picture, pause the queue and free the graphics card",
            ClearEnabled: WaitingCount > 0,
            ActivityVisible: current != null,
            Twinkle: current != null && !ui.Simple,
            ActiveModel: activeModel,
            GoActive: current != null || !ui.Running,
            GoEnabled: !ui.Blocked,
            GoTip: action + "   ·   Ctrl + Enter" + (WaitingCount > 0 && NewestFirst ? "   ·   Goes first among waiting jobs" : ""),
            ActionText: action,
            NoticeVisible: Paused,
            Notice: notice,
            PrevNextEnabled: !ui.Running);
    }
}

/// <summary>
/// Runs one dispatched batch through the engine boundary and applies the queue transitions for each committed
/// picture and for the batch end. UI text, dialogs and drawing stay with the window's callbacks.
/// </summary>
internal sealed class QueueBatchRunner(QueueCore core, IQueueEngine engine)
{
    public async Task<BatchResult> RunAsync(
        Job job,
        Func<Job, (byte[]? Image, byte[]? Mask)> prepare,
        Func<Job, byte[]?> preparePose,
        Action<Update> progress,
        Action<Print>? onSaved,
        Action<Action>? dispatch,
        CancellationTokenSource cancel,
        bool immediate,
        Action? paintingStarted = null)
    {
        int done = 0, batch = job.Count;
        Print? lastPrint = null;
        string? lastFile = null;
        string outcome = "Finished";
        bool failed = false;
        Exception? failure = null;
        BatchEnd? end = null;

        void Saved(Print p)
        {
            void Apply()
            {
                paintingStarted?.Invoke();
                lastFile = p.File;
                lastPrint = p;
                done++;
                bool journaled = core.ImageSaved(done);
                if (!journaled || core.ReleaseAtBoundary) cancel.Cancel();
                onSaved?.Invoke(p);
            }
            if (dispatch == null) Apply();
            else dispatch(Apply);
        }

        var token = cancel.Token;
        try
        {
            await Task.Run(async () =>
            {
                var (source, mask) = prepare(job);
                token.ThrowIfCancellationRequested();
                var pose = preparePose(job);
                await engine.Run(job.Recipe, batch, source, mask, progress, Saved, token, immediate, job, pose);
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (done < batch) outcome = core.ReleaseAtBoundary ? "Paused" : "Stopped";
        }
        catch (Exception ex)
        {
            failed = true;
            failure = ex;
            outcome = "Failed";
            core.HandleFailure();
        }
        finally
        {
            end = core.Finish(job, done, batch);
        }
        return new BatchResult(outcome, done, batch, lastPrint, lastFile, failed, failure, end!);
    }
}
