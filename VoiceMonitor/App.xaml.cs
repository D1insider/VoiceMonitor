namespace VoiceMonitor;

public partial class App : System.Windows.Application
{
    internal bool IsSessionEnding { get; private set; }

    protected override void OnSessionEnding(System.Windows.SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        IsSessionEnding = !e.Cancel;
    }
}
