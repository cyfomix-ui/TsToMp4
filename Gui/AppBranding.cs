using System.Reflection;

namespace TsToMp4Gui;

internal static class AppBranding
{
    private static readonly Assembly Assembly = typeof(AppBranding).Assembly;
    public static string Version => Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.10";
    public static string Title => $"TsToMp4 V{Version}";
    private static readonly Lazy<Bitmap> Image = new(() =>
    {
        using var stream = Assembly.GetManifestResourceStream("TsToMp4Gui.Assets.AppIcon.png")
            ?? throw new InvalidOperationException("App icon image is missing.");
        using var source = System.Drawing.Image.FromStream(stream);
        return new Bitmap(source);
    });
    public static Bitmap Logo => Image.Value;
    public static Icon CreateIcon()
    {
        using var stream = Assembly.GetManifestResourceStream("TsToMp4Gui.Assets.App.ico")
            ?? throw new InvalidOperationException("App icon is missing.");
        using var icon = new Icon(stream, 48, 48);
        return (Icon)icon.Clone();
    }
}
