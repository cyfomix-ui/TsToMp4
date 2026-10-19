using System.Reflection;
using TsToMp4Gui;

internal static class DocumentationScreenshots
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    internal static void Run(string root)
    {
        var destination = Path.Combine(root, "docs", "images");
        Directory.CreateDirectory(destination);
        using var form = new MainForm();
        T Field<T>(string name) => (T)typeof(MainForm).GetField(name, Flags)!.GetValue(form)!;
        // Only sample paths and names appear in the published documentation.
        Field<CancellationTokenSource?>("_metadataCancel")?.Cancel();
        foreach (var pair in new[] { ("_input", @"D:\Videos\Sample"), ("_output", @"D:\Videos\Sample\MP4"),
            ("_cmOutput", @"D:\Videos\Sample\MP4\CM"), ("_ffmpeg", @"C:\Tools\ffmpeg\bin\ffmpeg.exe"),
            ("_ffprobe", @"C:\Tools\ffmpeg\bin\ffprobe.exe"), ("_logoProfile", "") })
            Field<TextBox>(pair.Item1).Text = pair.Item2;
        Field<ComboBox>("_encoder").SelectedIndex = 0;
        Field<ComboBox>("_quality").SelectedIndex = 1;
        Field<ComboBox>("_scale").SelectedIndex = 0;
        Field<ComboBox>("_detection").SelectedIndex = 1;
        Field<ComboBox>("_policy").SelectedIndex = 0;
        Field<CheckBox>("_moveSource").Checked = false;
        Field<CheckBox>("_guardCuts").Checked = true;
        Field<NumericUpDown>("_expectedMinutes").Value = 24;
        Field<NumericUpDown>("_toleranceMinutes").Value = 2;
        form.Show(); Application.DoEvents();
        form.ActiveControl = Field<Button>("_start");
        Application.DoEvents();
        var grid = Field<DataGridView>("_files");
        grid.Rows.Clear();
        Field<Dictionary<string, DataGridViewRow>>("_rows").Clear();
        grid.Rows.Add(true, false, "01_サンプル番組.ts", "2.10 GB", "待機", "—", "—", "00:30:00", "—");
        grid.Rows.Add(true, true, "02_ロゴ付きサンプル.ts", "1.85 GB", "待機", "—", "—", "00:30:00", "—");
        grid.Rows.Add(false, true, "03_既存のサンプル.mp4", "820 MB", "待機", "—", "—", "00:30:00", "—");
        Field<RichTextBox>("_log").Clear();
        Field<Label>("_totalText").Text = "0 / 3 件 (0%)";
        Field<Label>("_summary").Text = "対象: 3ファイル · MP4 / CM は個別に選択 · 画面は操作説明用サンプル";
        var split = Field<SplitContainer>("_split");
        split.SplitterDistance = Math.Max(split.Panel1MinSize, (int)((split.Height - split.SplitterWidth) * .45));
        VerifyTitle(form, Field<Label>("_heading"), "initial");
        Save(form, Path.Combine(destination, "main-window.png"));
        form.Size = form.MinimumSize; Application.DoEvents();
        VerifyTitle(form, Field<Label>("_heading"), "minimum size");
        Save(form, Path.Combine(root, "_Worker", "title-minimum.png"));
        form.ClientSize = new Size((int)(1080 * form.DeviceDpi / 96f), (int)(676 * form.DeviceDpi / 96f));
        var heading = Field<Label>("_heading");
        using (var larger = new Font(heading.Font.FontFamily, 24, FontStyle.Bold)) {
            var previous = heading.Font; heading.Font = larger; form.PerformLayout(); Application.DoEvents();
            VerifyTitle(form, heading, "larger font"); heading.Font = previous;
        }
        form.Close();
        RenderReview(root, destination);
        Console.WriteLine("PASS: documentation screenshots contain sample paths; no settings saved.");
    }
    static void VerifyTitle(Form form, Label heading, string scenario)
    {
        var required = heading.GetPreferredSize(new Size(heading.Width, 0));
        if (heading.ClientSize.Height < required.Height || heading.ClientSize.Width < required.Width)
            throw new Exception($"Title clipped at {scenario}: {heading.Size}, preferred {required}");
        if (heading.Parent is not { } parent || heading.Bottom + heading.Margin.Bottom > parent.ClientSize.Height)
            throw new Exception("Title extends beyond its header row.");
        Console.WriteLine($"PASS: title fits ({scenario}, DPI={form.DeviceDpi}, bounds={heading.Size}, preferred={required})");
    }
    static void Save(Form form, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
        bitmap.Save(path);
    }
    static void RenderReview(string root, string destination)
    {
        var generated = Path.Combine(root, "_Worker", "cm_validation");
        var record = Directory.EnumerateFiles(generated, "*.edit.json", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).First();
        var plan = LogoCutEngine.LoadPlan(record);
        var samples = Path.Combine(root, "_Worker", "documentation");
        Directory.CreateDirectory(samples);
        var source = Path.Combine(samples, "サンプル動画" + Path.GetExtension(plan.Source));
        File.Copy(plan.Source, source, true);
        plan.Source = source;
        plan.Output = "";
        using var review = new CmReviewForm(source, plan,
            new LogoCutEngine(ConversionRunner.FindTool("ffmpeg"), ConversionRunner.FindTool("ffprobe")),
            samples, () => false, _ => { });
        var preview = (PictureBox)typeof(CmReviewForm).GetField("_preview", Flags)!.GetValue(review)!;
        using var timer = new System.Windows.Forms.Timer { Interval = 100 };
        var deadline = DateTime.UtcNow.AddSeconds(20);
        var captured = false;
        timer.Tick += (_, _) => {
            if (preview.Image is null && DateTime.UtcNow < deadline) return;
            timer.Stop();
            if (preview.Image is not null) { Save(review, Path.Combine(destination, "cm-review.png")); captured = true; }
            review.BeginInvoke(new Action(review.Close));
        };
        timer.Start(); Application.Run(review);
        if (!captured) throw new Exception("Could not render synthetic CM preview.");
    }
}
