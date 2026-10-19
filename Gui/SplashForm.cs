using System.Drawing.Drawing2D;

namespace TsToMp4Gui;

internal sealed class SplashForm : Form
{
    public SplashForm()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = AppBranding.Title;
        Icon = AppBranding.CreateIcon();
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        ClientSize = new Size(660, 300);
        BackColor = Color.FromArgb(12, 22, 43);
        var progress = new ProgressBar {
            Dock = DockStyle.Bottom, Height = 5,
            Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25
        };
        Controls.Add(progress);
        ResumeLayout(true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var scale = DeviceDpi / 96f;
        g.ScaleTransform(scale, scale);
        var width = ClientSize.Width / scale;
        var height = ClientSize.Height / scale;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var backdrop = new LinearGradientBrush(new RectangleF(0, 0, width, height),
            Color.FromArgb(12, 22, 43), Color.FromArgb(22, 49, 82), 25f);
        g.FillRectangle(backdrop, 0, 0, width, height);
        using var accent = new LinearGradientBrush(new RectangleF(0, 0, width, 4), Color.FromArgb(30, 205, 240), Color.FromArgb(255, 181, 39), 0f);
        g.FillRectangle(accent, 0, 0, width, 4);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(AppBranding.Logo, new RectangleF(36, 63, 174, 174));
        using var titleFont = new Font("Segoe UI", 44, FontStyle.Bold, GraphicsUnit.Pixel);
        using var subtitleFont = new Font("Yu Gothic UI", 16, FontStyle.Regular, GraphicsUnit.Pixel);
        using var versionFont = new Font("Segoe UI", 18, FontStyle.Bold, GraphicsUnit.Pixel);
        using var statusFont = new Font("Yu Gothic UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        using var white = new SolidBrush(Color.FromArgb(245, 249, 255));
        using var muted = new SolidBrush(Color.FromArgb(180, 201, 224));
        using var cyan = new SolidBrush(Color.FromArgb(105, 225, 248));
        g.DrawString("TsToMp4", titleFont, white, 242, 62);
        g.DrawString("TS → MP4 動画変換", subtitleFont, muted, 248, 121);
        g.DrawString($"Version {AppBranding.Version}", versionFont, cyan, 248, 159);
        g.DrawString("起動しています…", statusFont, muted, 248, 222);
        using var border = new Pen(Color.FromArgb(59, 88, 124));
        g.DrawRectangle(border, 0, 0, width - 1 / scale, height - 1 / scale);
    }
}
