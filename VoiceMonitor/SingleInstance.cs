using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Threading;

namespace VoiceMonitor;

internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle activation;
    private readonly MemoryMappedFile owner;
    private readonly MemoryMappedViewAccessor ownerId;
    private RegisteredWaitHandle? listener;
    private bool ownsMutex;

    public SingleInstance()
    {
        using var user = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        string channel = $@"Local\VoiceMonitor.{user.User!.Value}.{process.SessionId}";
        mutex = new Mutex(initiallyOwned: false, channel + ".Instance");
        activation = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, channel + ".Show");
        owner = MemoryMappedFile.CreateOrOpen(channel + ".Owner", sizeof(int));
        ownerId = owner.CreateViewAccessor();
    }

    public bool TryAcquire()
    {
        try { ownsMutex = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { ownsMutex = true; }
        if (ownsMutex)
            ownerId.Write(0, Environment.ProcessId);
        return ownsMutex;
    }

    public void ActivateExisting()
    {
        int processId = ownerId.ReadInt32(0);
        if (processId > 0)
            AllowSetForegroundWindow(processId);
        activation.Set();
    }

    public void Listen(Dispatcher dispatcher, Action activate)
    {
        listener = ThreadPool.RegisterWaitForSingleObject(activation,
            (_, _) => dispatcher.BeginInvoke(activate), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        listener?.Unregister(null);
        if (ownsMutex)
        {
            ownerId.Write(0, 0);
            mutex.ReleaseMutex();
        }
        ownerId.Dispose();
        owner.Dispose();
        activation.Dispose();
        mutex.Dispose();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
