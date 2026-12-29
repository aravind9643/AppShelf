namespace AppShelf.Core;

public sealed class Operation(OperationKind kind, AppPackage package)
{
    internal readonly CancellationTokenSource Cancellation = new();
    public OperationKind Kind => kind;
    public AppPackage Package => package;
    public OperationState State { get; internal set; }
    public OperationProgress Progress { get; internal set; } = new("Waiting");
    /// <summary>It failed only because the app is running.</summary>
    public bool IsInUse { get; internal set; }
    public DateTime Time { get; internal set; } = DateTime.Now;
    public bool IsActive => State is OperationState.Queued or OperationState.Running;
}

/// <summary>Runs installs one at a time, because Windows Installer refuses to run two at once.</summary>
public sealed class OperationQueue(Func<string, IPackageProvider> provider)
{
    readonly Lock _gate = new();
    readonly List<Operation> _waiting = [];
    Operation? _current;

    /// <summary>Raised on any thread whenever an operation is added or changes.</summary>
    public event Action<Operation>? Changed;
    public bool IsBusy { get { lock (_gate) return _current is not null || _waiting.Count > 0; } }

    /// <summary>Returns the operation already pending for this app, if there is one.</summary>
    public Operation Add(OperationKind kind, AppPackage package)
    {
        Operation op;
        bool start;
        lock (_gate)
        {
            if (_current?.Package.Key == package.Key) return _current;
            if (_waiting.Find(o => o.Package.Key == package.Key) is { } same) return same;
            op = new(kind, package);
            start = _current is null && _waiting.Count == 0;
            _waiting.Add(op);
        }
        Changed?.Invoke(op);
        if (start) _ = Task.Run(DrainAsync);
        return op;
    }

    public void Cancel(Operation op)
    {
        bool waiting;
        lock (_gate) waiting = _current != op && _waiting.Contains(op);
        op.Cancellation.Cancel();
        // The worker skips it when its turn comes; until then, show it as cancelled right away.
        if (waiting) Finish(op, OperationState.Cancelled, "Cancelled");
    }

    async Task DrainAsync()
    {
        while (true)
        {
            Operation op;
            lock (_gate)
            {
                _current = null;
                if (_waiting.Count == 0) return;
                op = _current = _waiting[0];
                _waiting.RemoveAt(0);
            }
            if (op.Cancellation.IsCancellationRequested) { if (op.IsActive) Finish(op, OperationState.Cancelled, "Cancelled"); continue; }
            op.State = OperationState.Running;
            Changed?.Invoke(op);
            try
            {
                var note = await provider(op.Package.Provider).RunAsync(op.Kind, op.Package, new Reporter(this, op), op.Cancellation.Token);
                Finish(op, OperationState.Succeeded, note.Length > 0 ? note : op.Kind switch { OperationKind.Install => "Installed", OperationKind.Update => "Updated", _ => "Uninstalled" });
            }
            catch (OperationCanceledException) { Finish(op, OperationState.Cancelled, "Cancelled"); }
            catch (InUseException e) { op.IsInUse = true; Finish(op, OperationState.Failed, e.Message); }
            catch (PackageException e) { Finish(op, OperationState.Failed, e.Message); }
            catch (Exception e) { Finish(op, OperationState.Failed, $"Something went wrong: {e.Message}"); } // one failure must not stop the queue
        }
    }

    void Finish(Operation op, OperationState state, string text)
    {
        op.Progress = new(text);
        op.Time = DateTime.Now;
        op.State = state;
        Changed?.Invoke(op);
    }

    sealed class Reporter(OperationQueue queue, Operation op) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value)
        {
            if (op.State != OperationState.Running) return; // a late report must not overwrite the result
            op.Progress = value;
            queue.Changed?.Invoke(op);
        }
    }
}
