using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using static VoiceMonitor.TranslateExtension;

namespace VoiceMonitor;

public partial class MainWindow
{
    private readonly CancellationTokenSource updateLifetime = new();
    private ReleaseUpdate? availableUpdate;
    private bool checkingUpdates;
    private bool installingUpdate;

    private async void CheckForUpdates(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(showResult: true);

    private async Task CheckForUpdatesAsync(bool showResult)
    {
        if (checkingUpdates || installingUpdate)
            return;

        checkingUpdates = true;
        CheckUpdatesButton.IsEnabled = false;
        if (showResult)
            UpdateCheckStatus.Text = Get("CheckingUpdates");

        var cancellation = updateLifetime.Token;
        try
        {
            availableUpdate = await ReleaseUpdates.CheckAsync(cancellation);
            if (availableUpdate is { Version: var version })
            {
                UpdateMessage.Text = string.Format(Get("UpdateAvailable"), version.ToString(version.Revision == 0 ? 3 : 4));
                UpdateBanner.Visibility = Visibility.Visible;
                UpdateButton.IsEnabled = PortableUpdate.IsSupported;
                UpdateCheckStatus.Text = PortableUpdate.IsSupported ? UpdateMessage.Text : Get("UpdateRequiresStandalone");
            }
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
                CheckUpdatesButton.IsEnabled = true;
        }
    }

    private async void InstallUpdate(object sender, RoutedEventArgs e)
    {
        if (installingUpdate || checkingUpdates || availableUpdate is not { } update)
            return;

        var cancellation = updateLifetime.Token;
        installingUpdate = true;
        UpdateButton.IsEnabled = CheckUpdatesButton.IsEnabled = false;
        UpdateMessage.Text = Get("DownloadingUpdate");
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
                UpdateMessage.Text = Get("UpdateInstallFailed");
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
