using System.ComponentModel;
using System.IO;

namespace TokuControl;

// Callbacks run on the IO completion thread. Queue one wakeup per batch, even
// during large copies. Listen before the initial scan so there is no blind gap.
internal sealed class DiskWatch : IDisposable
{
    readonly object gate=new();
    readonly FileSystemWatcher watcher;
    Action<DiskWatch>? wake;
    DiskChanges changes=new();
    long first,last;
    bool pending,failed,disposed;

    DiskWatch(string root)
    {
        watcher=new FileSystemWatcher(root)
        {
            IncludeSubdirectories=true, InternalBufferSize=64*1024,
            NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.Size|
                NotifyFilters.LastWrite|NotifyFilters.Attributes
        };
        watcher.Created+=Notice;
        watcher.Deleted+=Notice;
        watcher.Changed+=Notice;
        watcher.Renamed+=Notice;
        watcher.Error+=(_,e)=>Signal(null,e.GetException() is not InternalBufferOverflowException);
        try { watcher.EnableRaisingEvents=true; }
        catch { watcher.Dispose(); throw; }
    }

    internal static DiskWatch? Open(string path)
    {
        try { return new DiskWatch(DiskSnapshot.LocalFolder(path).FullName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception
            or ArgumentException or NotSupportedException or System.Security.SecurityException)
        { return null; }
    }
    internal void Connect(Action<DiskWatch> notify)
    {
        bool ready;
        lock (gate) { wake=notify; ready=pending; }
        if (ready) notify(this);
    }

    void Notice(object sender,FileSystemEventArgs e) => Signal(e,false);
    internal void Recover() => Signal(null,false);
    void Signal(FileSystemEventArgs? e,bool stopped)
    {
        Action<DiskWatch>? notify=null;
        lock (gate)
        {
            if (disposed) return;
            failed|=stopped;
            if (e==null) changes.All();
            else
            {
                changes.Add(e.Name,e.ChangeType!=WatcherChangeTypes.Changed);
                if (e is RenamedEventArgs moved) changes.Add(moved.OldName,true);
            }
            last=Environment.TickCount64;
            if (!pending) { first=last; pending=true; notify=wake; }
        }
        notify?.Invoke(this);
    }
    internal bool Pending { get { lock (gate) return pending; } }
    internal bool Failed { get { lock (gate) return failed; } }

    internal DiskChanges? Take()
    {
        lock (gate)
        {
            long now=Environment.TickCount64;
            if (!pending || (now-last<300 && now-first<1500)) return null;
            var batch=changes;
            changes=new();
            pending=false;
            return batch;
        }
    }
    public void Dispose()
    {
        lock (gate) { disposed=true; wake=null; }
        watcher.Dispose();
    }
}
