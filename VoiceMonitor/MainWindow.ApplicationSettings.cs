using System.IO;
using System.Security;
using System.Windows;
using Forms = System.Windows.Forms;
using Icon = System.Drawing.Icon;
using static VoiceMonitor.TranslateExtension;

namespace VoiceMonitor;

public partial class MainWindow
{
    private Size defaultWindowSize;
    private Forms.NotifyIcon? trayIcon;
    private Forms.ContextMenuStrip? trayMenu;
    private Icon? trayImage;
    private bool exitRequested;

    private void ConfigureWindowSize()
    {
        defaultWindowSize = new Size(Width, Height);
        if (preferences.RememberWindowSize)
            ApplyWindowSize(preferences.WindowWidth, preferences.WindowHeight);

        SizeChanged += (_, e) =>
        {
            if (!initializing && preferences.RememberWindowSize && WindowState == WindowState.Normal)
            {
                preferences.WindowWidth = e.NewSize.Width;
                preferences.WindowHeight = e.NewSize.Height;
                ScheduleSave();
            }
        };
    }

    private void ApplyWindowSize(double? width, double? height)
    {
        Rect workArea = SystemParameters.WorkArea;
        double savedWidth = width is double w && double.IsFinite(w) ? w : defaultWindowSize.Width;
        double savedHeight = height is double h && double.IsFinite(h) ? h : defaultWindowSize.Height;
        Width = Math.Clamp(savedWidth, MinWidth, Math.Max(MinWidth, workArea.Width));
        Height = Math.Clamp(savedHeight, MinHeight, Math.Max(MinHeight, workArea.Height));
    }

    private void LoadApplicationSettings()
    {
        ThemePicker.SelectedValue = preferences.Theme;
        LanguagePicker.SelectedValue = preferences.Language;
        CloseToTrayCheck.IsChecked = preferences.CloseToTray;
        RememberWindowSizeCheck.IsChecked = preferences.RememberWindowSize;
        try
        {
            StartWithWindowsCheck.IsChecked = WindowsStartup.IsEnabled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            StartWithWindowsCheck.IsEnabled = false;
            StartupError.Visibility = Visibility.Visible;
        }
    }

    private void ChangeLanguage(object sender, RoutedEventArgs e)
    {
        if (initializing || LanguagePicker.SelectedValue is not string language)
            return;

        preferences.Language = language;
        ScheduleSave();
    }

    private void ChangeWindowsStartup(object sender, RoutedEventArgs e)
    {
        bool enabled = StartWithWindowsCheck.IsChecked == true;
        try
        {
            WindowsStartup.SetEnabled(enabled);
            StartupError.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            StartWithWindowsCheck.IsChecked = !enabled;
            StartupError.Visibility = Visibility.Visible;
        }
    }

    private void ChangeCloseToTray(object sender, RoutedEventArgs e)
    {
        preferences.CloseToTray = CloseToTrayCheck.IsChecked == true;
        ScheduleSave();
    }

    private void ChangeRememberWindowSize(object sender, RoutedEventArgs e)
    {
        preferences.RememberWindowSize = RememberWindowSizeCheck.IsChecked == true;
        Rect normalBounds = RestoreBounds;
        preferences.WindowWidth = preferences.RememberWindowSize ? normalBounds.Width : null;
        preferences.WindowHeight = preferences.RememberWindowSize ? normalBounds.Height : null;
        ScheduleSave();
    }

    private void ResetWindowSize(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Normal;
        ApplyWindowSize(null, null);
    }

    private void MoveToTray()
    {
        if (trayIcon is null)
        {
            var iconUri = new Uri("/VoiceMonitor;component/VoiceMonitor.ico", UriKind.Relative);
            using var iconStream = Application.GetResourceStream(iconUri).Stream;
            using var icon = new Icon(iconStream);
            trayImage = (Icon)icon.Clone();
            trayMenu = new Forms.ContextMenuStrip();
            trayMenu.Items.Add(Get("OpenWindow"), null, (_, _) => ShowExistingWindow());
            trayMenu.Items.Add(Get("ExitApplication"), null, (_, _) =>
            {
                if (installingUpdate)
                    return;

                exitRequested = true;
                Close();
            });
            trayIcon = new Forms.NotifyIcon { Icon = trayImage, Text = Title, ContextMenuStrip = trayMenu };
            trayIcon.DoubleClick += (_, _) => ShowExistingWindow();
        }

        trayIcon.Visible = true;
        SavePreferences();
        Hide();
        levelTimer.Stop();
    }

    internal void ShowExistingWindow()
    {
        if (updateLifetime.IsCancellationRequested)
            return;

        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        if (trayIcon is not null)
            trayIcon.Visible = false;
        levelTimer.Start();
    }
}
