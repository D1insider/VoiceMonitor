using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace VoiceMonitor;

internal static class PortableUpdate
{
    public const string ApplyArgument = "--apply-update";
    public const string FinishArgument = "--finish-update";
    private const string StagePrefix = ".VoiceMonitor-update-";
    private const string HelperName = "updater.exe";
    private const string PayloadName = "download.exe";
    private const string BackupName = "previous.exe";
    private static string Executable => Environment.ProcessPath!;

    public static bool IsSupported => Environment.ProcessPath is not null
        && string.IsNullOrEmpty(Assembly.GetExecutingAssembly().Location);

    public static async Task PrepareAsync(ReleaseUpdate update, CancellationToken cancellation)
    {
        if (!IsSupported)
            throw new InvalidOperationException("Updating requires the standalone executable.");

        string stage = Path.Combine(Path.GetDirectoryName(Executable)!, StagePrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            await ReleaseUpdates.DownloadAsync(update, Path.Combine(stage, PayloadName), cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            string helper = Path.Combine(stage, HelperName);
            File.Copy(Executable, helper);
            Start(helper, ApplyArgument, Environment.ProcessId.ToString(), Path.GetFileName(Executable));
        }
        catch
        {
            Clean(stage);
            throw;
        }
    }

    public static bool Apply(string processId, string targetName)
    {
        string stage = Path.GetDirectoryName(Executable)!;
        string stageName = Path.GetFileName(stage);
        string? install = Path.GetDirectoryName(stage);
        if (!IsSupported || Path.GetFileName(Executable) != HelperName || install is null
            || !TryStageId(stageName, out string stageId)
            || targetName != Path.GetFileName(targetName)
            || targetName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !targetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || !TryProcessId(processId, out int parentId))
            return false;

        string target = Path.Combine(install, targetName);
        string payload = Path.Combine(stage, PayloadName);
        string backup = Path.Combine(stage, BackupName);
        bool replaced = false;
        bool parentExited = false;
        try
        {
            if (File.GetAttributes(stage).HasFlag(FileAttributes.ReparsePoint))
                return false;

            using var parent = FindProcess(parentId);
            parentExited = parent is null || parent.WaitForExit(30000);
            if (!parentExited)
                return false;

            if (ReleaseUpdates.ReadFileVersion(payload) <= ReleaseUpdates.ReadFileVersion(target))
                throw new InvalidDataException("The update is no longer newer than the installed executable.");

            File.Replace(payload, target, backup);
            replaced = true;
            Restart(target, stageId);
            return true;
        }
        catch (Exception ex) when (IsFileOrProcessError(ex))
        {
            Debug.WriteLine(ex);
            try
            {
                if (replaced)
                    File.Replace(backup, target, null);
                else if (File.Exists(backup) && !File.Exists(target))
                    File.Move(backup, target);
                if (parentExited)
                    Restart(target, stageId);
            }
            catch (Exception recoveryError) when (IsFileOrProcessError(recoveryError))
            {
                Debug.WriteLine(recoveryError);
            }
            return false;
        }
    }

    public static async Task FinishAsync(string processId, string stageId)
    {
        if (!IsSupported || !Guid.TryParseExact(stageId, "N", out _) || !TryProcessId(processId, out int updaterId))
            return;

        try
        {
            using var updater = FindProcess(updaterId);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            if (updater is not null)
                await updater.WaitForExitAsync(timeout.Token).ConfigureAwait(false);

            Clean(Path.Combine(Path.GetDirectoryName(Executable)!, StagePrefix + stageId));
        }
        catch (Exception ex) when (ex is OperationCanceledException || IsFileOrProcessError(ex))
        {
            Debug.WriteLine(ex);
        }
    }

    private static void Restart(string target, string stageId) =>
        Start(target, FinishArgument, Environment.ProcessId.ToString(), stageId);

    private static void Start(string executable, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("The executable did not start.");
    }

    private static Process? FindProcess(int processId)
    {
        try { return Process.GetProcessById(processId); }
        catch (ArgumentException) { return null; }
    }

    private static bool TryStageId(string stageName, out string stageId)
    {
        stageId = stageName.StartsWith(StagePrefix, StringComparison.Ordinal) ? stageName[StagePrefix.Length..] : "";
        return Guid.TryParseExact(stageId, "N", out _);
    }

    private static bool TryProcessId(string value, out int id) =>
        int.TryParse(value, out id) && id > 0 && id != Environment.ProcessId;

    private static void Clean(string stage)
    {
        try
        {
            if (File.GetAttributes(stage).HasFlag(FileAttributes.ReparsePoint))
                return;

            foreach (string file in new[] { PayloadName, BackupName, HelperName })
                File.Delete(Path.Combine(stage, file));
            Directory.Delete(stage);
        }
        catch (Exception ex) when (IsFileOrProcessError(ex))
        {
            Debug.WriteLine(ex);
        }
    }

    internal static bool IsFileOrProcessError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or Win32Exception or InvalidOperationException;
}
