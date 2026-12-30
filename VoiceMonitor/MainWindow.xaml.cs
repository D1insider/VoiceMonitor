using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Threading;
using static VoiceMonitor.TranslateExtension;

namespace VoiceMonitor;

public partial class MainWindow : Window
{
    private readonly Preferences preferences;
    private readonly DispatcherTimer levelTimer = new() { Interval = TimeSpan.FromMilliseconds(35) };
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private MonitorSession? session;
    private bool initializing = true;
    private bool devicesReady;
    private bool settingsDirty;
    private float displayPeak;

    public MainWindow() : this(Preferences.Load()) { }

    internal MainWindow(Preferences preferences)
    {
        this.preferences = preferences;
        InitializeComponent();
        ApplyTheme();
        ConfigureWindowSize();
        SourceInitialized += (_, _) => ApplyTitleBarTheme();
        levelTimer.Tick += (_, _) =>
        {
            float peak = session?.Peak ?? 0;
            displayPeak = preferences.SpeechOnly && peak == 0 ? 0 : Math.Max(peak, displayPeak * 0.88f);
            InputLevel.Value = Math.Clamp(Math.Sqrt(displayPeak), 0, 1);
        };
        saveTimer.Tick += (_, _) => SavePreferences();
        Loaded += WindowLoaded;
    }

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= WindowLoaded;
        VolumeSlider.Value = preferences.Volume;
        AutoMonitorCheck.IsChecked = preferences.AutoMonitor;
        SpeechOnlyCheck.IsChecked = preferences.SpeechOnly;
        LoadApplicationSettings();
        RefreshDeviceList();
        initializing = false;
        levelTimer.Start();
        StartUpdateChecks();

        if (preferences.AutoMonitor && CanStart)
            await StartMonitoring();
    }

    private bool CanStart => devicesReady
        && InputPicker.SelectedItem is AudioDevice input && input.Id == preferences.InputId
        && OutputPicker.SelectedItem is AudioDevice output && output.Id == preferences.OutputId;

    private void RefreshDevices(object sender, RoutedEventArgs e) => RefreshDeviceList();

    private void RefreshDeviceList()
    {
        IDeviceEnumerator? enumerator = null;
        bool wasInitializing = initializing;
        initializing = true;
        try
        {
            enumerator = CoreAudio.CreateEnumerator();
            var inputs = CoreAudio.ListDevices(enumerator, AudioFlow.Capture);
            var outputs = CoreAudio.ListDevices(enumerator, AudioFlow.Render);
            PickDevices(InputPicker, inputs, preferences.InputId, Get("DefaultMicrophone"));
            PickDevices(OutputPicker, outputs, preferences.OutputId, Get("DefaultOutput"));
            devicesReady = inputs.Count > 0 && outputs.Count > 0;
            UpdateIdleStatus();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            devicesReady = false;
            SetStatus(Get("DeviceEnumerationFailed"), AudioError(ex), "StatusError");
        }
        finally
        {
            initializing = wasInitializing;
            MonitorButton.IsEnabled = CanStart;
            CoreAudio.Release(enumerator);
        }
    }

    private static void PickDevices(ComboBox picker, IReadOnlyList<AudioDevice> available, string savedId,
        string defaultName)
    {
        List<AudioDevice> choices = [new("", defaultName), ..available];
        var saved = choices.Find(device => device.Id == savedId);
        if (saved is null)
        {
            // A placeholder keeps the selection explicit and leaves the saved endpoint available for reconnection.
            saved = new AudioDevice(UnavailableId, Get("SavedDeviceUnavailable"));
            choices.Insert(0, saved);
        }

        picker.ItemsSource = choices;
        picker.SelectedItem = saved;
    }

    private const string UnavailableId = "<unavailable>";

    private void DeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializing)
            return;

        var picker = (ComboBox)sender;
        if (picker.SelectedItem is not AudioDevice selected || selected.Id == UnavailableId)
            return;

        if (picker == InputPicker)
            preferences.InputId = selected.Id;
        else
            preferences.OutputId = selected.Id;
        if (picker.Items.OfType<AudioDevice>().Any(device => device.Id == UnavailableId))
            RefreshDeviceList();

        MonitorButton.IsEnabled = CanStart;
        if (devicesReady)
            UpdateIdleStatus();
        ScheduleSave();
    }

    private void UpdateIdleStatus()
    {
        if (!devicesReady || !CanStart)
        {
            SetStatus(Get("CheckAudioDevices"), Get("ConnectAudioDevices"),
                "StatusError");
        }
        else
        {
            SetStatus(Get("MonitoringOff"), Get("HeadphonesHint"), "StatusIdle");
        }
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeValue is null)
            return;

        int volume = (int)Math.Round(e.NewValue);
        VolumeValue.Text = $"{volume}%";
        session?.SetGain(volume / 100f);
        if (!initializing)
        {
            preferences.Volume = volume;
            ScheduleSave();
        }
    }

    private void SettingsChanged(object sender, RoutedEventArgs e)
    {
        if (initializing)
            return;

        preferences.AutoMonitor = AutoMonitorCheck.IsChecked == true;
        ScheduleSave();
    }

    private void SpeechOnlyChanged(object sender, RoutedEventArgs e)
    {
        if (initializing)
            return;

        preferences.SpeechOnly = SpeechOnlyCheck.IsChecked == true;
        session?.SetSpeechOnly(preferences.SpeechOnly);
        if (preferences.SpeechOnly)
        {
            displayPeak = 0;
            InputLevel.Value = 0;
        }
        ScheduleSave();
    }

    private void ToggleSettings(object sender, RoutedEventArgs e)
    {
        bool showSettings = SettingsPage.Visibility != Visibility.Visible;
        MonitorPage.Visibility = showSettings ? Visibility.Collapsed : Visibility.Visible;
        SettingsPage.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
        SettingsButton.Content = showSettings ? Get("BackToAudio") : Get("Settings");
    }

    private async void ToggleMonitor(object sender, RoutedEventArgs e)
    {
        if (session is { } active)
        {
            MonitorButton.IsEnabled = false;
            SetStatus(Get("Stopping"), "", "StatusIdle");
            active.Stop();
        }
        else if (CanStart)
        {
            await StartMonitoring();
        }
    }

    private async Task StartMonitoring()
    {
        MonitorButton.IsEnabled = false;
        InputPicker.IsEnabled = OutputPicker.IsEnabled = RefreshButton.IsEnabled = false;
        SetStatus(Get("ConnectingDevices"), "", "StatusIdle");

        var active = new MonitorSession(preferences.InputId, preferences.OutputId,
            (float)VolumeSlider.Value / 100f, preferences.SpeechOnly);
        session = active;
        try
        {
            await active.Ready;
            SetStatus(Get("MonitoringOn"), Get("MonitoringActiveHint"), "StatusActive");
            MonitorButton.Content = Get("StopMonitoring");
            SetMonitorButtonColors("StopSurface", "Text");
            MonitorButton.IsEnabled = true;
            await active.Completion;
            UpdateIdleStatus();
        }
        catch (Exception ex)
        {
            // Ready can fail before the audio thread has released both endpoints.
            try { await active.Completion; }
            catch { }
            SetStatus(Get("MonitoringStopped"), AudioError(ex), "StatusError");
        }
        finally
        {
            session = null;
            active.Dispose();
            displayPeak = 0;
            InputLevel.Value = 0;
            InputPicker.IsEnabled = OutputPicker.IsEnabled = RefreshButton.IsEnabled = true;
            MonitorButton.Content = Get("StartMonitoring");
            SetMonitorButtonColors("Accent", "AccentText");
            MonitorButton.IsEnabled = CanStart;
        }
    }

    private void SetMonitorButtonColors(string surface, string text)
    {
        MonitorButton.SetResourceReference(BackgroundProperty, surface);
        MonitorButton.SetResourceReference(BorderBrushProperty, surface);
        MonitorButton.SetResourceReference(ForegroundProperty, text);
    }

    private void SetStatus(string title, string detail, string brushKey)
    {
        StatusTitle.Text = title;
        StatusDetail.Text = detail;
        StatusDot.SetResourceReference(Shape.FillProperty, brushKey);
    }

    private static string AudioError(Exception error) => unchecked((uint)error.HResult) switch
    {
        0x80070490 or 0x88890004 or 0x88890026 =>
            Get("DeviceUnavailable"),
        0x8889000A or 0x8889000E =>
            Get("DeviceBusy"),
        0x80070005 =>
            Get("MicrophoneAccessDenied"),
        0x88890008 =>
            Get("UnsupportedAudioFormat"),
        0x88890010 =>
            Get("AudioServiceUnavailable"),
        _ => string.Format(Get("WindowsAudioError"), error.HResult)
    };

    private void ScheduleSave()
    {
        settingsDirty = true;
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void SavePreferences()
    {
        saveTimer.Stop();
        if (!settingsDirty)
            return;

        try
        {
            preferences.Save();
            settingsDirty = false;
            SaveStatus.Text = Get("SettingsSavedAutomatically");
            SaveStatus.ClearValue(ForegroundProperty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveStatus.Text = Get("SettingsSaveFailed");
            SaveStatus.SetResourceReference(ForegroundProperty, "StatusError");
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;

        if (installingUpdate && Application.Current is not App { IsSessionEnding: true })
        {
            e.Cancel = true;
            return;
        }

        if (preferences.CloseToTray && !exitRequested && Application.Current is not App { IsSessionEnding: true })
        {
            e.Cancel = true;
            MoveToTray();
            return;
        }

        session?.Stop();
        levelTimer.Stop();
        SavePreferences();
    }

    protected override void OnClosed(EventArgs e)
    {
        updateTimer.Stop();
        updateLifetime.Cancel();
        updateLifetime.Dispose();
        trayIcon?.Dispose();
        trayMenu?.Dispose();
        trayImage?.Dispose();
        base.OnClosed(e);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
