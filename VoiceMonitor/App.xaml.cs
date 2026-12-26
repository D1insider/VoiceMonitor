using System.Globalization;
using System.Windows;
using static VoiceMonitor.TranslateExtension;

namespace VoiceMonitor;

public partial class App : Application
{
    private SingleInstance? singleInstance;
    internal bool IsSessionEnding { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        var preferences = Preferences.Load();
        string language = preferences.Language;
        if (language is "ru" or "en")
        {
            var culture = CultureInfo.GetCultureInfo(language);
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }

        base.OnStartup(e);
        if (e.Args is [PortableUpdate.ApplyArgument, var oldProcess, var fileName])
        {
            if (!PortableUpdate.Apply(oldProcess, fileName))
                MessageBox.Show(Get("UpdateInstallFailed"), "Voice Monitor", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        singleInstance = new SingleInstance();
        if (!singleInstance.TryAcquire())
        {
            singleInstance.ActivateExisting();
            if (e.Args is [PortableUpdate.FinishArgument, var finishingUpdater, var leftoverStage])
                PortableUpdate.FinishAsync(finishingUpdater, leftoverStage).GetAwaiter().GetResult();
            Shutdown();
            return;
        }

        var window = new MainWindow(preferences);
        MainWindow = window;
        singleInstance.Listen(Dispatcher, window.ShowExistingWindow);
        window.Show();
        if (e.Args is [PortableUpdate.FinishArgument, var updater, var stageId])
            _ = PortableUpdate.FinishAsync(updater, stageId);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        singleInstance?.Dispose();
        base.OnExit(e);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        IsSessionEnding = !e.Cancel;
    }
}
