using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using static VoiceMonitor.TranslateExtension;

namespace VoiceMonitor;

public partial class MainWindow
{
    private readonly CancellationTokenSource updateLifetime = new();
    private readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private ReleaseUpdate? availableUpdate;
    private bool checkingUpdates;
    private bool installingUpdate;

    private void StartUpdateChecks()
    {
        updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync(showResult: false);
        updateTimer.Start();
        _ = CheckForUpdatesAsync(showResult: false);
    }

    private async void CheckForUpdates(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(showResult: true);

    private async Task CheckForUpdatesAsync(bool showResult)
    {
        if (checkingUpdates || installingUpdate)
            return;

        checkingUpdates = true;
        UpdateButton.IsEnabled = CheckUpdatesButton.IsEnabled = false;
        if (showResult)
            UpdateCheckStatus.Text = Get("CheckingUpdates");

        var cancellation = updateLifetime.Token;
        try
        {
            availableUpdate = await ReleaseUpdates.CheckAsync(cancellation);
            if (availableUpdate is { } update)
                ShowAvailableUpdate(update);
            else
            {
                UpdateBanner.Visibility = Visibility.Collapsed;
                if (showResult)
                    UpdateCheckStatus.Text = Get("UpdateCurrent");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException
            || PortableUpdate.IsFileOrProcessError(ex))
        {
            Debug.WriteLine(ex);
            if (showResult && !cancellation.IsCancellationRequested)
                UpdateCheckStatus.Text = Get("UpdateCheckFailed");
        }
        finally
        {
            checkingUpdates = false;
            if (!cancellation.IsCancellationRequested)
            {
                CheckUpdatesButton.IsEnabled = true;
                UpdateButton.IsEnabled = availableUpdate is not null && PortableUpdate.IsSupported;
            }
        }
    }

    private void ShowAvailableUpdate(ReleaseUpdate update)
    {
        Version version = update.Version;
        UpdateMessage.Text = string.Format(Get("UpdateAvailable"), version.Revision <= 0 ? version.ToString(3) : version.ToString());
        string notes = ReleaseUpdates.NotesForLanguage(update.Notes, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        UpdateNotes.Text = notes.Length > 0 ? notes : Get("UpdateNotesUnavailable");
        UpdateActivity.Visibility = Visibility.Collapsed;
        UpdateBanner.Visibility = Visibility.Visible;
        UpdateCheckStatus.Text = PortableUpdate.IsSupported ? UpdateMessage.Text : Get("UpdateRequiresStandalone");
    }

    private async void InstallUpdate(object sender, RoutedEventArgs e)
    {
        if (installingUpdate || checkingUpdates || availableUpdate is not { } update)
            return;

        var cancellation = updateLifetime.Token;
        installingUpdate = true;
        UpdateButton.IsEnabled = CheckUpdatesButton.IsEnabled = false;
        UpdateActivity.Text = Get("DownloadingUpdate");
        UpdateActivity.Visibility = Visibility.Visible;
        try
        {
            await PortableUpdate.PrepareAsync(update, cancellation);
            exitRequested = true;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
            || PortableUpdate.IsFileOrProcessError(ex))
        {
            Debug.WriteLine(ex);
            if (!cancellation.IsCancellationRequested)
                UpdateActivity.Text = Get("UpdateInstallFailed");
        }
        finally
        {
            installingUpdate = false;
            if (!cancellation.IsCancellationRequested)
                UpdateButton.IsEnabled = CheckUpdatesButton.IsEnabled = true;
        }

        if (exitRequested && !cancellation.IsCancellationRequested)
            Close();
    }
}
