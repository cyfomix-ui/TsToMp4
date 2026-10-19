namespace TsToMp4Gui;

internal sealed class StartupContext : ApplicationContext
{
    private readonly SplashForm _splash = new();
    public StartupContext()
    {
        MainForm = _splash;
        _splash.Shown += OnSplashShown;
    }
    private async void OnSplashShown(object? sender, EventArgs e)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        MainForm? main = null;
        try
        {
            await Task.Delay(50);
            main = new MainForm();
            var delay = Math.Max(0, 1400 - (int)started.ElapsedMilliseconds);
            if (delay > 0) await Task.Delay(delay);
            if (_splash.IsDisposed) { main.Dispose(); return; }
            MainForm = main;
            main.Show();
            _splash.Close();
        }
        catch (Exception ex)
        {
            main?.Dispose();
            MessageBox.Show(ex.Message, "TsToMp4", MessageBoxButtons.OK, MessageBoxIcon.Error);
            ExitThread();
        }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) _splash.Dispose();
        base.Dispose(disposing);
    }
}
