using System.Runtime.InteropServices;

namespace TsToMp4Gui;

internal static class DarkTheme
{
    public static readonly Color Background = Color.FromArgb(17, 23, 33);
    public static readonly Color Panel = Color.FromArgb(25, 34, 47);
    public static readonly Color Field = Color.FromArgb(33, 44, 60);
    public static readonly Color Text = Color.FromArgb(235, 241, 249);
    public static readonly Color Muted = Color.FromArgb(174, 188, 207);
    public static readonly Color Selected = Color.FromArgb(35, 91, 137);
    public static readonly Color Border = Color.FromArgb(67, 85, 108);

    public static void Apply(Control parent)
    {
        parent.ForeColor = Text;
        foreach (Control child in parent.Controls)
        {
            child.ForeColor = Text;
            if (child is TextBoxBase) { child.BackColor = Field; }
            else if (child is ComboBox) { child.BackColor = Field; }
            else if (child is Button button) { button.BackColor = Field; button.UseVisualStyleBackColor = false; button.FlatAppearance.BorderColor = Border; }
            else if (child is NumericUpDown) { child.BackColor = Field; }
            else if (child is Panel && child.BackColor == Color.White) { child.BackColor = Panel; }
            Apply(child);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    public static void DarkTitleBar(Form form)
    {
        try { var value = 1; DwmSetWindowAttribute(form.Handle, 20, ref value, sizeof(int)); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }
}

internal sealed class DarkComboBox : ComboBox
{
    public DarkComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        BackColor = DarkTheme.Field;
        ForeColor = DarkTheme.Text;
        Dock = DockStyle.Fill;
    }
    internal static (Color Background, Color Foreground) Colors(bool selected, bool enabled) =>
        (selected && enabled ? DarkTheme.Selected : DarkTheme.Field, enabled ? DarkTheme.Text : DarkTheme.Muted);
    internal void DrawOption(Graphics graphics, Rectangle bounds, string text, bool selected, bool enabled)
    {
        var colors = Colors(selected, enabled);
        using var fill = new SolidBrush(colors.Background);
        graphics.FillRectangle(fill, bounds);
        TextRenderer.DrawText(graphics, text, Font, Rectangle.Inflate(bounds, -4, 0), colors.Foreground,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        var text = e.Index >= 0 && e.Index < Items.Count ? GetItemText(Items[e.Index]) : Text;
        DrawOption(e.Graphics, e.Bounds, text ?? "", (e.State & DrawItemState.Selected) != 0, Enabled);
        if (Enabled && (e.State & DrawItemState.Focus) != 0) ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, DarkTheme.Text, DarkTheme.Selected);
        base.OnDrawItem(e);
    }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); ItemHeight = Font.Height + 5; }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
}

internal sealed class DarkButton : Button
{
    private bool _hover;
    protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var background = !Enabled ? DarkTheme.Panel : _hover ? ControlPaint.Light(BackColor, .15f) : BackColor;
        using var brush = new SolidBrush(background); e.Graphics.FillRectangle(brush, ClientRectangle);
        var borderWidth=Math.Max(1,FlatAppearance.BorderSize);
        using var border = new Pen(Focused ? Color.FromArgb(101, 193, 244) : DarkTheme.Border,borderWidth);
        var inset=borderWidth/2f;e.Graphics.DrawRectangle(border,inset,inset,Width-borderWidth,Height-borderWidth);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : DarkTheme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

internal sealed class DarkCheckBox : CheckBox
{
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        var box = new Rectangle(0, (Height - Font.Height) / 2, Font.Height, Font.Height);
        using var brush = new SolidBrush(Checked ? DarkTheme.Selected : DarkTheme.Field);
        e.Graphics.FillRectangle(brush, box);
        using var pen = new Pen(DarkTheme.Muted); e.Graphics.DrawRectangle(pen, box);
        if (Checked) {
            using var tick = new Pen(DarkTheme.Text, 2);
            e.Graphics.DrawLines(tick, new[] { new Point(box.Left + 3, box.Top + box.Height / 2), new Point(box.Left + box.Width / 2 - 1, box.Bottom - 4), new Point(box.Right - 3, box.Top + 3) });
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(box.Right + 5, 0, Width - box.Right - 5, Height), Enabled ? DarkTheme.Text : DarkTheme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, DarkTheme.Text, BackColor);
    }
}

internal sealed class DarkNumericUpDown : NumericUpDown
{
    private bool _locked;
    public void SetLocked(bool locked)
    {
        _locked = locked; ReadOnly = locked; InterceptArrowKeys = !locked;
        foreach (Control child in Controls) if (child is not TextBox) child.Enabled = !locked;
    }
    public override void UpButton() { if (!_locked) base.UpButton(); }
    public override void DownButton() { if (!_locked) base.DownButton(); }
    protected override void OnMouseWheel(MouseEventArgs e) { if (!_locked) base.OnMouseWheel(e); }
}

internal sealed class DarkProgressBar : ProgressBar
{
    private readonly System.Windows.Forms.Timer _animation = new() { Interval = 60 };
    private int _phase, _previous = -1;
    public DarkProgressBar()
    {
        ForeColor = Color.FromArgb(70, 183, 225);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        _animation.Tick += (_, _) => {
            if (!Visible) return;
            if (Style == ProgressBarStyle.Marquee) { _phase = (_phase + 12) % Math.Max(1, Width); Invalidate(); }
            else if (_previous != Value) { _previous = Value; Invalidate(); }
        };
        _animation.Start();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(DarkTheme.Field);
        using var brush = new SolidBrush(ForeColor);
        if (Style == ProgressBarStyle.Marquee) e.Graphics.FillRectangle(brush, _phase, 0, Width / 5, Height);
        else e.Graphics.FillRectangle(brush, 0, 0, Width * (Value - Minimum) / Math.Max(1, Maximum - Minimum), Height);
    }
    protected override void Dispose(bool disposing) { if (disposing) _animation.Dispose(); base.Dispose(disposing); }
}
