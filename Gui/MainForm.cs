using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
namespace TsToMp4Gui;

internal sealed class MainForm : Form
{
    private readonly TextBox _input = new(), _output = new(), _ffmpeg = new(), _ffprobe = new(), _cmOutput = new(), _logoProfile = new();
    private readonly ComboBox _encoder = Combo(), _quality = Combo(), _scale = Combo(), _detection = Combo(), _policy = Combo();
    private readonly CheckBox _deinterlace = new DarkCheckBox() { Text = "インターレース解除", Checked = true, AutoSize = true },
        _moveSource = new DarkCheckBox() { Text = "処理後移動", AutoSize = true };
    private readonly CheckBox _guardCuts=new DarkCheckBox(){Text="削りすぎを確認",Checked=true,AutoSize=true};
    private readonly NumericUpDown _expectedMinutes=new DarkNumericUpDown(){DecimalPlaces=1,Minimum=0,Maximum=1440,Increment=1,Width=48},
        _toleranceMinutes=new DarkNumericUpDown(){DecimalPlaces=1,Minimum=0,Maximum=120,Value=2,Width=44};
    private readonly NumericUpDown _offset = new DarkNumericUpDown() { DecimalPlaces = 2, Minimum = -30, Maximum = 30, Increment = .05m, Width = 82 };
    private readonly Button _start = Button("変換開始"), _stopAfter = Button("次で停止"), _stopNow = Button("今すぐ停止"), _reload = Button("リスト再検索"), _openLogs = Button("変換ログ");
    private readonly DataGridView _files = new();
    private readonly Label _heading=Label("TS to MP4変換（CM Cut)",20,true);
    private CancellationTokenSource? _metadataCancel;
    private readonly SemaphoreSlim _metadataSlots=new(2);
    private DataGridViewRow? _marqueeRow;
    private double _nameOffset;
    private int _namePause=10,_nameEndHold;
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal,
        Size = new Size(1000, 200), SplitterWidth = 6, Panel1MinSize = 45, Panel2MinSize = 35, BorderStyle = BorderStyle.None };
    private readonly RichTextBox _log = new() { ReadOnly = true, BackColor = Color.FromArgb(245, 247, 250), BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, Font = new Font("Consolas", 9) };
    private readonly Label _current = Label("待機中", 11, true), _details = Label("入力フォルダを選び、変換開始を押してください。"), _summary = Label("対象: 0ファイル"), _chosen = Label("使用エンコーダ: 未選択"), _percent = Label("0%"), _totalText = Label("全体 0 / 0");
    private readonly ProgressBar _fileProgress = new DarkProgressBar() { Dock = DockStyle.Fill }, _totalProgress = new DarkProgressBar() { Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private readonly List<Control> _settingsControls = new();
    private readonly Dictionary<string, DataGridViewRow> _rows = new(StringComparer.OrdinalIgnoreCase);
    private ToolTip? componentsHelp;
    private readonly ContextMenuStrip _fileMenu = new();
    private string? _contextPath;
    private readonly Dictionary<string,string> _cutOutputs=new(StringComparer.OrdinalIgnoreCase);
    private readonly PictureBox _proofImage=new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom};
    private readonly Label _proofInfo=Label("CM解析後にロゴを表示。\r\n右クリックで確認・編集。");
    private readonly Dictionary<string,CutPlan> _plans=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string> _converted=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,CmReviewForm> _reviews=new(StringComparer.OrdinalIgnoreCase);
    private readonly TaskbarProgress _taskbar = new();
    private double _currentWorkProgress;
    private bool _activeHasMp4, _activeHasCm;
    internal double TaskbarPercent => _plannedCount <= 0 ? 0 : Math.Clamp((_done + _currentWorkProgress) / _plannedCount * 100, 0, 100);
    private int _plannedCount;
    private ConversionRunner? _runner;
    private bool _busy, _closeAfterStop, _finishedEvent, _draining;
    private string? _activePath;
    private string _lastRunDir = "";
    private string _lastError = "";
    private int _done, _ok, _failed, _skipped;
    private double _duration, _seconds;
    private readonly Stopwatch _elapsed = new();
    private readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TsToMp4", "settings.json");
    private static readonly string[] EncoderKeys = { "auto", "nvenc", "amf", "qsv", "x264", "x265" };
    private static readonly string[] QualityKeys = { "quality", "balanced", "small" }, ScaleKeys = { "keep", "fhd", "hd" };
    private static readonly string[] PolicyKeys = { "programme", "safe", "strict" };
    private static readonly string[] DetectionKeys = { "1s", "1s-background", "2s", "3s" };
    private static ComboBox Combo() => new DarkComboBox();
    private static Button Button(string text) => new DarkButton() { Text = text, AutoSize = true, Height = 26, FlatStyle = FlatStyle.Flat, Padding = new Padding(8, 1, 8, 1), Margin = new Padding(2) };
    private static Label Label(string text, float size = 9, bool bold = false) => new() { Text = text, AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Yu Gothic UI", size, bold ? FontStyle.Bold : FontStyle.Regular), AutoEllipsis = true };
    public MainForm()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = AppBranding.Title;
        Icon = AppBranding.CreateIcon(); StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Yu Gothic UI", 9); BackColor = Color.FromArgb(240, 243, 248);
        ClientSize = new Size(1080, 676); MinimumSize = new Size(920, 620);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 8, 14, 8), ColumnCount = 1, RowCount = 7 };
        // The 20pt title needs more than the old fixed 32px row, especially at high DPI.
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        foreach (var height in new float[] { 112, 176, 50, 82 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(root);
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            Margin = Padding.Empty };
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _heading.AutoEllipsis = false;
        _heading.Margin = new Padding(0, 2, 0, 6);
        header.Layout += (_, _) => {
            var height = _heading.GetPreferredSize(Size.Empty).Height + _heading.Margin.Vertical;
            if (Math.Abs(root.RowStyles[0].Height - height) > .5f) root.RowStyles[0].Height = height;
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70)); header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        header.Controls.Add(_heading, 0, 0); header.Controls.Add(Label($"V{AppBranding.Version}   ·   バッチ動画変換", 11), 1, 0); root.Controls.Add(header, 0, 0);
        var folders = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3, BackColor = Color.White, Padding = new Padding(4) };
        folders.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100)); folders.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); folders.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        for(var i=0;i<3;i++)folders.RowStyles.Add(new RowStyle(SizeType.Percent,33.33f));
        AddPath(folders, 0, "対象フォルダ", _input); AddPath(folders, 1, "MP4保存先", _output); AddPath(folders, 2, "CM保存先", _cmOutput); root.Controls.Add(folders, 0, 1);
        var options = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 5, BackColor = Color.White, Padding = new Padding(4), Margin = new Padding(0, 3, 0, 0) };
        for (var i = 0; i < 3; i++) { options.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84)); options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f)); }
        for (var i = 0; i < 5; i++) options.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
        _encoder.Items.AddRange(new object[] { "自動（GPUを優先）", "NVIDIA / NVENC", "AMD / AMF", "Intel / QSV", "CPU / H.264（互換性）", "CPU / HEVC（高圧縮）" });
        _quality.Items.AddRange(new object[] { "高画質（容量大きめ）", "標準（バランス）", "小容量（画質控えめ）" });
        _scale.Items.AddRange(new object[] { "元の解像度を維持", "1920 × 1080", "1280 × 720" });
        _encoder.SelectedIndex = 0; _quality.SelectedIndex = 1; _scale.SelectedIndex = 0;
        options.Controls.Add(Label("エンコーダ"), 0, 0); options.Controls.Add(_encoder, 1, 0); options.Controls.Add(Label("画質・圧縮"), 2, 0); options.Controls.Add(_quality, 3, 0); options.Controls.Add(Label("解像度"), 4, 0); options.Controls.Add(_scale, 5, 0);
        var checks = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        checks.Controls.AddRange(new Control[] { _deinterlace, new Label { Text = "音声ずれ補正（秒）", AutoSize = true, Margin = new Padding(12, 3, 3, 0) }, _offset, _guardCuts });
        options.Controls.Add(checks, 0, 1); options.SetColumnSpan(checks, 4);
        _detection.Items.AddRange(new object[]{"1秒ごと検出","1秒検出、下地と同色の場合カットしない","2秒検出","3秒検出"});
        _detection.SelectedIndex=0;_detection.Dock=DockStyle.Fill;_detection.DropDownWidth=370;
        _detection.DropDown+=(_,_)=>_detection.DropDownWidth=Math.Max(_detection.Width,_detection.Items.Cast<string>().Max(text=>TextRenderer.MeasureText(text,_detection.Font).Width)+50);
        options.Controls.Add(Label("検出精度"),4,1);options.Controls.Add(_detection,5,1);
        var tools = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1 };
        tools.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64)); tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64)); tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
        tools.Controls.Add(Label("ffmpeg"), 0, 0); _ffmpeg.Dock = DockStyle.Fill; tools.Controls.Add(_ffmpeg, 1, 0);
        var ffmpegBrowse = Button("…"); ffmpegBrowse.Click += (_, _) => BrowseTool(_ffmpeg); tools.Controls.Add(ffmpegBrowse, 2, 0);
        tools.Controls.Add(Label("ffprobe"), 3, 0); _ffprobe.Dock = DockStyle.Fill; tools.Controls.Add(_ffprobe, 4, 0);
        var ffprobeBrowse = Button("…"); ffprobeBrowse.Click += (_, _) => BrowseTool(_ffprobe); tools.Controls.Add(ffprobeBrowse, 5, 0);
        options.Controls.Add(tools, 0, 2); options.SetColumnSpan(tools, 6);
        var profileRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4};profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,84));profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,80));profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,70));
        profileRow.Controls.Add(Label("局ロゴ基準"),0,0);_logoProfile.Dock=DockStyle.Fill;profileRow.Controls.Add(_logoProfile,1,0);
        var loadLogo=Button("読込…");loadLogo.AutoSize=false;loadLogo.Dock=DockStyle.Fill;loadLogo.Click+=(_,_)=>{using var dialog=new OpenFileDialog{Filter="局ロゴ基準 (*.logo.json)|*.logo.json"};if(dialog.ShowDialog(this)==DialogResult.OK)_logoProfile.Text=dialog.FileName;};profileRow.Controls.Add(loadLogo,2,0);
        var autoLogo=Button("自動");autoLogo.AutoSize=false;autoLogo.Dock=DockStyle.Fill;autoLogo.Click+=(_,_)=>_logoProfile.Clear();profileRow.Controls.Add(autoLogo,3,0);options.Controls.Add(profileRow,0,3);options.SetColumnSpan(profileRow,6);root.Controls.Add(options,0,2);
        _policy.Items.AddRange(new object[]{"半透明ロゴ・本編優先（推奨）","CM確定区間のみカット","厳密ロゴカット"});_policy.SelectedIndex=0;_policy.Dock=DockStyle.Fill;
        options.Controls.Add(Label("判定方針"),0,4);options.Controls.Add(_policy,1,4);options.SetColumnSpan(_policy,3);
        options.Controls.Add(Label("想定本編"),4,4);
        var expectedRow=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
        expectedRow.Controls.AddRange(new Control[]{_expectedMinutes,new Label{Text="分 ±",AutoSize=true,Margin=new Padding(0,5,0,0)},_toleranceMinutes,new Label{Text="分",AutoSize=true,Margin=new Padding(0,5,0,0)}});
        options.Controls.Add(expectedRow,5,4);
        var help=new ToolTip();help.SetToolTip(_expectedMinutes,"0は想定時間を指定しない。削りすぎチェックは保持率・区間数でも確認します。");
        componentsHelp=help;
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount=2, RowCount=1, Margin=Padding.Empty };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var actionLeft=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
        var actionRight=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,FlowDirection=FlowDirection.RightToLeft,Margin=Padding.Empty,Padding=Padding.Empty};
        _start.AutoSize=false;_start.Size=new Size(126,42);_start.Font=new Font("Yu Gothic UI",12,FontStyle.Bold);_start.FlatAppearance.BorderSize=2;
        _start.BackColor=Color.FromArgb(32,103,198);_start.ForeColor=Color.White;_stopNow.ForeColor=Color.FromArgb(180,38,38);
        _moveSource.Margin=new Padding(8,12,8,0);_stopAfter.Margin=_stopNow.Margin=new Padding(2,9,2,2);
        _reload.Margin=_openLogs.Margin=new Padding(2,9,0,2);
        actionLeft.Controls.AddRange(new Control[]{_start,_moveSource,_stopAfter,_stopNow});
        actionRight.Controls.AddRange(new Control[]{_openLogs,_reload});
        actions.Controls.Add(actionLeft,0,0);actions.Controls.Add(actionRight,1,0);root.Controls.Add(actions,0,3);
        var progress = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4, Padding = new Padding(4), BackColor = Color.White };
        progress.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        progress.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); progress.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        foreach (var height in new float[] { 22, 18, 16, 16 }) progress.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        progress.Controls.Add(_current, 0, 0); progress.SetColumnSpan(_current, 2); progress.Controls.Add(_chosen, 2, 0); progress.Controls.Add(_details, 0, 1); progress.SetColumnSpan(_details, 3);
        progress.Controls.Add(Label("現在の変換"), 0, 2); progress.Controls.Add(_fileProgress, 1, 2); progress.Controls.Add(_percent, 2, 2); progress.Controls.Add(Label("ファイル処理"), 0, 3); progress.Controls.Add(_totalProgress, 1, 3); progress.Controls.Add(_totalText, 2, 3); root.Controls.Add(progress, 0, 4);
        _files.Dock = DockStyle.Fill; _files.ReadOnly = false; _files.AllowUserToAddRows = false; _files.AllowUserToDeleteRows = false; _files.AllowUserToResizeRows = false;
        _files.MultiSelect = false; _files.SelectionMode = DataGridViewSelectionMode.FullRowSelect; _files.RowHeadersVisible = false; _files.BackgroundColor = Color.White;
        _files.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; _files.BorderStyle = BorderStyle.None; _files.RowTemplate.Height = 24;
        _files.Columns.Add(new DataGridViewCheckBoxColumn{Name="mp4",HeaderText="MP4",Width=44,AutoSizeMode=DataGridViewAutoSizeColumnMode.None});
        _files.Columns.Add(new DataGridViewCheckBoxColumn{Name="cm",HeaderText="CM",Width=40,AutoSizeMode=DataGridViewAutoSizeColumnMode.None});
        _files.Columns.Add("name","ファイル名");_files.Columns.Add("size","元サイズ");_files.Columns.Add("status","状態");_files.Columns.Add("percent","進捗");_files.Columns.Add("ratio","出力サイズ / 比率");
        _files.Columns.Add("sourceDuration","元再生時間");_files.Columns.Add("outputDuration","出力長さ");
        _files.Columns["sourceDuration"].DisplayIndex=4;
        _files.Columns["name"].FillWeight=65;_files.Columns["ratio"].FillWeight=35;
        foreach(var name in new[]{"size","sourceDuration","outputDuration"}){_files.Columns[name].AutoSizeMode=DataGridViewAutoSizeColumnMode.None;_files.Columns[name].Width=100;}
        _files.Columns["ratio"].MinimumWidth=150;
        _files.Columns["sourceDuration"].HeaderCell.ToolTipText="元ファイルの実際の再生時間（時:分:秒）";
        _files.Columns["outputDuration"].HeaderCell.ToolTipText="保存した動画の実際の再生時間。CM処理時はカット後の長さです。";
        _files.Columns["status"].AutoSizeMode=DataGridViewAutoSizeColumnMode.None;_files.Columns["status"].Width=78;
        _files.Columns["percent"].AutoSizeMode=DataGridViewAutoSizeColumnMode.None;_files.Columns["percent"].Width=62;
        foreach(DataGridViewColumn col in _files.Columns){col.SortMode=DataGridViewColumnSortMode.NotSortable;col.ReadOnly=true;}
        // Custom-painted checks use the entire cell as their click target.
        // Keep native editing disabled so a click cannot toggle the value twice.
        _files.CellMouseDown+=(_,e)=>{
            if(e.Button!=MouseButtons.Left)return;
            if(e.RowIndex==-1&&e.Clicks==2&&IsCheckColumn(e.ColumnIndex))ToggleColumn(_files.Columns[e.ColumnIndex].Name);
            else if(e.RowIndex>=0)ToggleFileCheck(e.RowIndex,e.ColumnIndex);
        };
        _files.KeyDown+=(_,e)=>{
            if(e.KeyCode==Keys.Space&&_files.CurrentCell is { } cell&&IsCheckColumn(cell.ColumnIndex)){
                ToggleFileCheck(cell.RowIndex,cell.ColumnIndex);e.Handled=true;e.SuppressKeyPress=true;
            }
        };
        _files.CellPainting+=(_,e)=>{
            if(e.RowIndex>=0&&e.ColumnIndex==_files.Columns["name"].Index&&_files.Rows[e.RowIndex].Selected){
                PaintSelectedName(e);return;
            }
            if(e.RowIndex<0||e.ColumnIndex<0||_files.Columns[e.ColumnIndex].Name is not ("mp4" or "cm"))return;
            var graphics=e.Graphics!;
            e.Paint(e.CellBounds,DataGridViewPaintParts.Background|DataGridViewPaintParts.SelectionBackground|DataGridViewPaintParts.Border);
            var size=Math.Max(12,Math.Min(18,e.CellBounds.Height-6));var box=new Rectangle(e.CellBounds.Left+(e.CellBounds.Width-size)/2,e.CellBounds.Top+(e.CellBounds.Height-size)/2,size,size);
            var checkedValue=Convert.ToBoolean(_files.Rows[e.RowIndex].Cells[e.ColumnIndex].Value);
            using var fill=new SolidBrush(checkedValue?Color.FromArgb(35,103,160):DarkTheme.Field);graphics.FillRectangle(fill,box);
            using var border=new Pen(DarkTheme.Muted);graphics.DrawRectangle(border,box);
            if(checkedValue){using var tick=new Pen(_busy?DarkTheme.Muted:DarkTheme.Text,2);graphics.DrawLines(tick,new[]{new Point(box.Left+3,box.Top+size/2),new Point(box.Left+size/2-1,box.Bottom-3),new Point(box.Right-3,box.Top+3)});}
            e.Handled=true;
        };
        _files.SelectionChanged+=(_,_)=>{ResetNameScroll();ShowProof();};
        _split.Panel1.Controls.Add(_files);
        _files.Columns["mp4"].HeaderCell.ToolTipText="ダブルクリックでMP4を全ON／全OFF";
        _files.Columns["cm"].HeaderCell.ToolTipText="ダブルクリックでCMを全ON／全OFF";
        BuildFileMenu();
        _files.CellMouseDown+=(_,e)=>{if(e.Button==MouseButtons.Right&&e.RowIndex>=0){_files.CurrentCell=_files.Rows[e.RowIndex].Cells[Math.Max(0,e.ColumnIndex)];_files.Rows[e.RowIndex].Selected=true;_contextPath=_files.Rows[e.RowIndex].Tag as string;}};
        _files.ContextMenuStrip=_fileMenu;
        var feedback=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3};feedback.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,66));feedback.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,14));feedback.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));feedback.Controls.Add(_log,0,0);feedback.Controls.Add(_proofImage,1,0);feedback.Controls.Add(_proofInfo,2,0);_split.Panel2.Controls.Add(feedback);
        root.Controls.Add(_split, 0, 5); root.Controls.Add(_summary, 0, 6);
        _settingsControls.AddRange(new Control[] { folders, options, _reload, _moveSource });
        _input.Text = @"W:\_Tvs"; _ffmpeg.Text = ConversionRunner.FindTool("ffmpeg"); _ffprobe.Text = ConversionRunner.FindTool("ffprobe");
        LoadSettings(); if (string.IsNullOrWhiteSpace(_output.Text)) _output.Text = Path.Combine(_input.Text, "MP4"); if(string.IsNullOrWhiteSpace(_cmOutput.Text))_cmOutput.Text=Path.Combine(_output.Text,"CM");
        _input.Leave += (_, _) => { if (!_busy) RefreshFiles(false); };
        _reload.Click += (_, _) => RefreshFiles(true); _start.Click += async (_, _) => await StartConversionAsync();
        _stopAfter.Click += (_, _) => { try { _runner?.StopAfterFile(); _stopAfter.Enabled = false; _stopAfter.Text = "停止予約済み"; AppendLog("現在のファイルが終わると次のファイルへ進まず停止します。"); } catch (Exception ex) { ShowError(ex.Message); } };
        _stopNow.Click += (_, _) => StopNow();
        _openLogs.Click += (_, _) => OpenFolder(_lastRunDir);
        _timer.Tick += (_, _) => {DrainLines();AdvanceNameScroll();}; _timer.Start(); FormClosing += OnClosing;
        BackColor = DarkTheme.Background;
        DarkTheme.Apply(this);
        _heading.ForeColor=Color.FromArgb(135,240,170);
        _split.BackColor = DarkTheme.Border;
        _split.Panel1.BackColor = _split.Panel2.BackColor = DarkTheme.Panel;
        _fileProgress.ForeColor = Color.FromArgb(70, 183, 225);
        _totalProgress.ForeColor = Color.FromArgb(116, 216, 158);
        _start.BackColor = Color.FromArgb(33, 103, 174); _start.ForeColor = Color.White;
        _stopNow.ForeColor = Color.FromArgb(255, 159, 159);
        _files.BackgroundColor = DarkTheme.Panel; _files.GridColor = DarkTheme.Border;
        _files.EnableHeadersVisualStyles = false;
        _files.ColumnHeadersDefaultCellStyle.BackColor = DarkTheme.Panel;
        _files.ColumnHeadersDefaultCellStyle.ForeColor = DarkTheme.Text;
        _files.ColumnHeadersDefaultCellStyle.SelectionBackColor = DarkTheme.Panel;
        _files.ColumnHeadersDefaultCellStyle.SelectionForeColor = DarkTheme.Text;
        _files.DefaultCellStyle.BackColor = DarkTheme.Field;
        _files.DefaultCellStyle.ForeColor = DarkTheme.Text;
        _files.DefaultCellStyle.SelectionBackColor = DarkTheme.Selected;
        _files.DefaultCellStyle.SelectionForeColor = Color.White;
        _files.AlternatingRowsDefaultCellStyle.BackColor = DarkTheme.Panel;
        SetBusy(false); RefreshFiles(false);
        ResumeLayout(true);
    }
    private void AddPath(TableLayoutPanel panel, int row, string label, TextBox box)
    {
        panel.Controls.Add(Label(label), 0, row); box.Dock = DockStyle.Fill; box.Margin = new Padding(3, 3, 3, 3); panel.Controls.Add(box, 1, row);
        var browse = Button("選択…"); panel.Controls.Add(browse, 2, row);
        browse.Click += (_, _) => { using var dialog = new FolderBrowserDialog { Description = label + "を選択", UseDescriptionForTitle = true, SelectedPath = Directory.Exists(box.Text) ? box.Text : "" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            var previousInput = _input.Text; var previousOutput=_output.Text; box.Text = dialog.SelectedPath;
            if (box == _input) { if (string.IsNullOrWhiteSpace(_output.Text) || string.Equals(_output.Text, Path.Combine(previousInput, "MP4"), StringComparison.OrdinalIgnoreCase)) _output.Text = Path.Combine(box.Text, "MP4"); RefreshFiles(true); }
            if((box==_input||box==_output)&&(string.IsNullOrWhiteSpace(_cmOutput.Text)||string.Equals(_cmOutput.Text,Path.Combine(previousOutput,"CM"),StringComparison.OrdinalIgnoreCase)))_cmOutput.Text=Path.Combine(_output.Text,"CM");
        };
    }
    private void BrowseTool(TextBox box) { using var dialog = new OpenFileDialog { Filter = "実行ファイル (*.exe)|*.exe", CheckFileExists = true }; if (dialog.ShowDialog(this) == DialogResult.OK) box.Text = dialog.FileName; }
    private void RefreshFiles(bool reportError)
    {
        if (_busy) return;
        _metadataCancel?.Cancel();_metadataCancel?.Dispose();_metadataCancel=new CancellationTokenSource();
        _files.Rows.Clear(); _rows.Clear(); _done = _ok = _failed = _skipped = 0;
        try {
            if (!Directory.Exists(_input.Text)) { if (reportError) ShowError("対象フォルダが見つかりません。"); return; }
            foreach (var path in Directory.EnumerateFiles(_input.Text,"*",SearchOption.TopDirectoryOnly).Where(p=>Path.GetExtension(p).Equals(".ts",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(p).Equals(".mp4",StringComparison.OrdinalIgnoreCase)).OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase)) {
                var file = new FileInfo(path); var row = _files.Rows[_files.Rows.Add(true, false, file.Name, FormatBytes(file.Length), "待機", "—", "—")];
                row.Tag = file.FullName;row.Cells["name"].ToolTipText=file.Name;
                row.Cells["sourceDuration"].Value="取得中";row.Cells["outputDuration"].Value="—";
                _rows[file.FullName] = row;
            }
        } catch (Exception ex) { if (reportError) ShowError(ex.Message); }
        finally { _plannedCount=_rows.Count; UpdateTotal(); _summary.Text = $"対象: {_rows.Count}ファイル · MP4は初期ON／CMは初期OFF · 列タイトルをダブルクリックで一括切替 · 既存出力は+番号保存"; }
        _=LoadListDurationsAsync(_rows.ToArray(),_metadataCancel.Token);
    }
    private async Task LoadListDurationsAsync(KeyValuePair<string,DataGridViewRow>[] entries,CancellationToken token)
    {
        var probe=_ffprobe.Text.Trim();var folder=_cmOutput.Text.Trim();Dictionary<string,string> existingCuts;
        try{
            existingCuts=await Task.Run(()=>{
                var index=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                if(!Directory.Exists(folder))return index;
                foreach(var record in Directory.EnumerateFiles(folder,"*.edit.json").OrderByDescending(File.GetLastWriteTimeUtc)){
                    token.ThrowIfCancellationRequested();
                    try{var plan=LogoCutEngine.LoadPlan(record);if(!string.IsNullOrWhiteSpace(plan.Source)&&File.Exists(plan.Output))index.TryAdd(plan.Source,plan.Output);}catch{}
                }return index;
            },token);
        }catch(OperationCanceledException){return;}catch{existingCuts=new(StringComparer.OrdinalIgnoreCase);}
        await Task.WhenAll(entries.Select(async entry=>{
            var acquired=false;
            try{
                await _metadataSlots.WaitAsync(token);acquired=true;
                var seconds=await MediaDuration.ReadAsync(probe,entry.Key,token);
                if(token.IsCancellationRequested||IsDisposed||Disposing||!_rows.TryGetValue(entry.Key,out var row)||!ReferenceEquals(row,entry.Value))return;
                row.Cells["sourceDuration"].Value=MediaDuration.Format(seconds);
                var output=_cutOutputs.GetValueOrDefault(entry.Key,"");
                if(!File.Exists(output)&&existingCuts.TryGetValue(ExistingMedia(entry.Key)??entry.Key,out var previousCut)){output=previousCut;_cutOutputs[entry.Key]=previousCut;}
                if(!File.Exists(output))output=_converted.GetValueOrDefault(entry.Key,"");
                if(string.IsNullOrWhiteSpace(output)||!File.Exists(output)||string.Equals(output,entry.Key,StringComparison.OrdinalIgnoreCase))return;
                var outputSeconds=await MediaDuration.ReadAsync(probe,output,token);
                if(token.IsCancellationRequested||IsDisposed||Disposing||_busy||!_rows.TryGetValue(entry.Key,out row)||!ReferenceEquals(row,entry.Value))return;
                row.Cells["outputDuration"].Value=MediaDuration.Format(outputSeconds);
                var inputSize=new FileInfo(entry.Key).Length;var outputSize=new FileInfo(output).Length;
                row.Cells["ratio"].Value=$"{FormatBytes(outputSize)} / {(inputSize>0?outputSize/(double)inputSize:0):P0}";
                row.Cells["outputDuration"].ToolTipText=output;
            }catch(OperationCanceledException){
                if(!token.IsCancellationRequested&&!IsDisposed&&!Disposing&&_rows.TryGetValue(entry.Key,out var row)&&ReferenceEquals(row,entry.Value)&&Equals(row.Cells["sourceDuration"].Value,"取得中"))row.Cells["sourceDuration"].Value="取得不可";
            }catch(Exception){
                if(!token.IsCancellationRequested&&!IsDisposed&&!Disposing&&_rows.TryGetValue(entry.Key,out var row)&&ReferenceEquals(row,entry.Value)&&Equals(row.Cells["sourceDuration"].Value,"取得中"))row.Cells["sourceDuration"].Value="取得不可";
            }finally{if(acquired)_metadataSlots.Release();}
        }));
    }
    private void ResetNameScroll()
    {
        if(_marqueeRow is {} previous&&previous.DataGridView==_files)_files.InvalidateCell(previous.Cells["name"]);
        _marqueeRow=null;_nameOffset=0;_namePause=10;_nameEndHold=0;
    }
    private void AdvanceNameScroll()
    {
        if(_files.SelectedRows.Count!=1)return;
        var row=_files.SelectedRows[0];if(!row.Displayed)return;
        if(!ReferenceEquals(row,_marqueeRow)){ResetNameScroll();_marqueeRow=row;}
        var cell=row.Cells["name"];var width=_files.GetCellDisplayRectangle(cell.ColumnIndex,row.Index,false).Width-8;
        var measured=TextRenderer.MeasureText(cell.Value?.ToString()??"",_files.Font,new Size(int.MaxValue,100),TextFormatFlags.SingleLine|TextFormatFlags.NoPadding).Width;
        var maximum=Math.Max(0,measured-width);
        if(maximum==0){if(_nameOffset>0){_nameOffset=0;_files.InvalidateCell(cell);}return;}
        if(_namePause>0){_namePause--;return;}
        if(_nameOffset<maximum)_nameOffset=Math.Min(maximum,_nameOffset+2*DeviceDpi/96d);
        else if(++_nameEndHold>=15){_nameOffset=0;_namePause=10;_nameEndHold=0;}
        _files.InvalidateCell(cell);
    }
    private void PaintSelectedName(DataGridViewCellPaintingEventArgs e)
    {
        e.Paint(e.CellBounds,DataGridViewPaintParts.Background|DataGridViewPaintParts.SelectionBackground|DataGridViewPaintParts.Border|DataGridViewPaintParts.Focus);
        var graphics=e.Graphics!;var saved=graphics.Save();
        try{
            var bounds=Rectangle.Inflate(e.CellBounds,-4,0);graphics.SetClip(bounds,System.Drawing.Drawing2D.CombineMode.Intersect);
            var text=e.FormattedValue?.ToString()??"";var offset=ReferenceEquals(_files.Rows[e.RowIndex],_marqueeRow)?(int)_nameOffset:0;
            var measured=TextRenderer.MeasureText(text,_files.Font,new Size(int.MaxValue,100),TextFormatFlags.SingleLine|TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(graphics,text,e.CellStyle!.Font??_files.Font,new Rectangle(bounds.Left-offset,bounds.Top,Math.Max(measured,bounds.Width),bounds.Height),e.CellStyle.SelectionForeColor,TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping|TextFormatFlags.NoPrefix);
        }finally{graphics.Restore(saved);}e.Handled=true;
    }
    private async Task StartConversionAsync()
    {
        if (_busy) return;
        try {
            _files.EndEdit();
            var steps=CollectSteps();
            if(steps.Length==0){ShowError("処理するファイルのMP4またはCMにチェックを付けてください。");return;}
            _plannedCount=steps.Length;
            foreach(var step in steps)if(_rows.TryGetValue(step.Path,out var selected)){selected.Cells["outputDuration"].Value="—";selected.Cells["ratio"].Value="—";}
            if(steps.Any(step=>step.Cm)&&string.IsNullOrWhiteSpace(_cmOutput.Text))throw new InvalidOperationException("CM保存先を指定してください。");
            var output = Path.GetFullPath(_output.Text.Trim());
            if (string.IsNullOrWhiteSpace(_output.Text)) throw new InvalidOperationException("出力フォルダを指定してください。");
            if (string.IsNullOrWhiteSpace(_ffmpeg.Text)) throw new InvalidOperationException("ffmpegを指定してください。");
            _ = ConversionRunner.FindPowerShell();
            Directory.CreateDirectory(output); SaveSettings();
            _runner?.Dispose(); _runner = new ConversionRunner();
            var id = DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..8];
            _lastRunDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TsToMp4", "runs", id);
            var job = new JobConfig(steps.Select(step=>step.Path).ToArray(), output, _ffmpeg.Text.Trim(), _ffprobe.Text.Trim(), EncoderKeys[_encoder.SelectedIndex], QualityKeys[_quality.SelectedIndex], ScaleKeys[_scale.SelectedIndex], _deinterlace.Checked, (double)_offset.Value, _moveSource.Checked, id, _lastRunDir, Path.Combine(_lastRunDir, "stop-after-file"),steps,_cmOutput.Text.Trim(),_logoProfile.Text.Trim(),DetectionKeys[_detection.SelectedIndex],PolicyKeys[_policy.SelectedIndex],_guardCuts.Checked,(double)_expectedMinutes.Value,(double)_toleranceMinutes.Value);
            _done = _ok = _failed = _skipped = 0; _duration = _seconds = 0; _finishedEvent = false; _activePath = null; _currentWorkProgress = 0;
            _log.Clear(); _lastError = ""; _current.ForeColor = _details.ForeColor = DarkTheme.Text; UpdateTotal(); _fileProgress.Value = _totalProgress.Value = 0; _fileProgress.Style = ProgressBarStyle.Marquee; _percent.Text = "準備中"; _current.Text = "準備中…"; _chosen.Text = "使用エンコーダ: 確認中";
            _elapsed.Restart(); SetBusy(true); AppendLog("変換を開始します。ログ: " + _lastRunDir);
            var code = await _runner.RunAsync(job);
            DrainLines();
            if (_runner.Cancelled) {
                if (_activePath is not null && _rows.TryGetValue(_activePath, out var row) && (string?)row.Cells["status"].Value != "完了") row.Cells["status"].Value = "中断";
                _current.Text = "即時停止しました"; _details.Text = "完成済みMP4は保存済み。中断ファイルは出力内 .tstomp4-work に残ります。";
            } else if (!_finishedEvent) { _current.Text = "エラーで終了しました"; _current.ForeColor = Color.FromArgb(255, 159, 159); _details.Text = string.IsNullOrEmpty(_lastError) ? $"ワーカー終了コード: {code}。ログを確認してください。" : _lastError; AppendLog($"ワーカー終了コード: {code}。ログを確認してください。", true); }
        } catch (Exception ex) { AppendLog("エラー: " + ex.Message, true); _current.Text = "開始・実行に失敗しました"; _current.ForeColor = Color.FromArgb(255, 159, 159); _details.Text = ex.Message; ShowError(ex.Message); }
        finally {
            SaveSettings(); _elapsed.Stop(); _fileProgress.Style = ProgressBarStyle.Continuous; SetBusy(false);
            _summary.Text = $"完了 {_ok} / スキップ {_skipped} / 失敗 {_failed} / 未処理 {Math.Max(0, _plannedCount - _done)}   ·   所要時間 {Clock(_elapsed.Elapsed)}";
            if (_closeAfterStop) Close();
        }
    }
    internal FileStep[] CollectSteps()=>_rows.Select(pair=>new FileStep(pair.Key,Convert.ToBoolean(pair.Value.Cells["mp4"].Value),Convert.ToBoolean(pair.Value.Cells["cm"].Value),_converted.GetValueOrDefault(pair.Key,""))).Where(step=>step.Mp4||step.Cm).ToArray();
    private bool IsCheckColumn(int column)=>column>=0&&column<_files.Columns.Count&&_files.Columns[column].Name is ("mp4" or "cm");
    private void ToggleFileCheck(int row,int column)
    {
        if(_busy||row<0||row>=_files.Rows.Count||!IsCheckColumn(column))return;
        var cell=_files.Rows[row].Cells[column];
        cell.Value=!Convert.ToBoolean(cell.Value);
    }
    private void ToggleColumn(string column){if(_busy)return;_files.EndEdit();var value=!_rows.Values.All(row=>Convert.ToBoolean(row.Cells[column].Value));foreach(var row in _rows.Values)row.Cells[column].Value=value;}
    private string? SelectedPath()=>_files.SelectedRows.Count>0?_files.SelectedRows[0].Tag as string:null;
    private void ShowProof(){var path=SelectedPath();_proofImage.Image?.Dispose();_proofImage.Image=null;if(path is null||!_plans.TryGetValue(path,out var plan)){_proofInfo.Text="CM解析後にロゴを表示。\r\n右クリックで確認・編集。";return;}try{_proofImage.Image=LogoCutEngine.ProofBitmap(plan);}catch{} _proofInfo.Text=$"検出: {plan.Location} / {plan.ProofTime:F1}秒\r\n本編 {plan.Segments.Count}区間\r\n右クリック→「ロゴ確認」「編集」で詳細";}
    private void BuildFileMenu()
    {
        _fileMenu.BackColor=DarkTheme.Panel;_fileMenu.ForeColor=DarkTheme.Text;
        _fileMenu.Items.Add("ロゴ確認",null,async(_,_)=>await OpenReviewAsync(_contextPath,false));
        _fileMenu.Items.Add("編集",null,async(_,_)=>await OpenReviewAsync(_contextPath,true));
        _fileMenu.Items.Add("編集記録を開く…",null,(_,_)=>LoadEditRecord(_contextPath));
        var output=new ToolStripMenuItem("出力を開く");
        output.DropDownItems.Add("MP4",null,(_,_)=>OpenFileOutput(_contextPath,false));
        output.DropDownItems.Add("CMカット",null,(_,_)=>OpenFileOutput(_contextPath,true));
        _fileMenu.Items.Add(output);
        _fileMenu.Opening+=(_,e)=>{_contextPath=SelectedPath();e.Cancel=_contextPath is null;};
    }
    private string? ExistingMedia(string key)
    {
        if(_converted.TryGetValue(key,out var cached)&&File.Exists(cached))return cached;
        if(Path.GetExtension(key).Equals(".mp4",StringComparison.OrdinalIgnoreCase)&&File.Exists(key))return key;
        var stem=Path.GetFileNameWithoutExtension(key);
        foreach(var folder in new[]{_output.Text,Path.Combine(Path.GetDirectoryName(key)!,"MP4")}){
            var exact=Path.Combine(folder,stem+".mp4");if(File.Exists(exact))return exact;
            if(!Directory.Exists(folder))continue;
            var numbered=Directory.EnumerateFiles(folder,"*.mp4").Where(path=>{
                var name=Path.GetFileNameWithoutExtension(path);
                return name.StartsWith(stem+"+",StringComparison.OrdinalIgnoreCase)&&int.TryParse(name[(stem.Length+1)..],out _);
            }).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();if(numbered is not null)return numbered;
        }
        return null;
    }
    private CutPlan? SavedPlan(string source)
    {
        if(!Directory.Exists(_cmOutput.Text))return null;
        foreach(var record in Directory.EnumerateFiles(_cmOutput.Text,"*.edit.json").OrderByDescending(File.GetLastWriteTimeUtc)){
            try{var plan=LogoCutEngine.LoadPlan(record);if(string.Equals(plan.Source,source,StringComparison.OrdinalIgnoreCase))return plan;}catch{}
        }return null;
    }
    private void OpenFileOutput(string? key,bool cm)
    {
        if(key is null)return;
        try{
            var media=ExistingMedia(key);
            var path=cm?_cutOutputs.GetValueOrDefault(key,_plans.GetValueOrDefault(key)?.Output??""):media;
            if(cm&&string.IsNullOrWhiteSpace(path))path=SavedPlan(media??key)?.Output;
            if(!string.IsNullOrWhiteSpace(path)&&File.Exists(path)){
                Process.Start(new ProcessStartInfo("explorer.exe"){UseShellExecute=false,ArgumentList={"/select,",path}});return;
            }
            OpenFolder(cm?_cmOutput.Text:_output.Text);
        }catch(Exception ex){ShowError(ex.Message);}
    }
    private void LoadEditRecord(string? key)
    {
        if(key is null)return;
        using var dialog=new OpenFileDialog{Filter="CM編集記録 (*.edit.json)|*.edit.json",InitialDirectory=_cmOutput.Text};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        try{
            var plan=LogoCutEngine.LoadPlan(dialog.FileName);
            var media=ExistingMedia(key);
            if(!string.Equals(plan.Source,media??key,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("選択ファイルと編集記録の元動画が一致しません。");
            _plans[key]=plan;OpenReview(key,plan,true);
        }catch(Exception ex){ShowError(ex.Message);}
    }
    private async Task OpenReviewAsync(string? key,bool edit)
    {
        if(key is null)return;
        try{
            if(_plans.TryGetValue(key,out var plan)){OpenReview(key,plan,edit);return;}
            var source=ExistingMedia(key)??key;
            if(SavedPlan(source) is {} saved){_plans[key]=saved;OpenReview(key,saved,edit);return;}
            var engine=new LogoCutEngine(_ffmpeg.Text.Trim(),_ffprobe.Text.Trim());var duration=await engine.DurationAsync(source,CancellationToken.None);
            OpenReview(key,new CutPlan{Source=source,Duration=duration,Segments=new(){new(0,duration)},Location="未検出（ロゴ範囲を指定できます）"},edit);
        }catch(Exception ex){ShowError(ex.Message);}
    }
    private void OpenReview(string key,CutPlan plan,bool edit=false)
    {
        if(_reviews.TryGetValue(key,out var existing)&&!existing.IsDisposed){existing.UpdatePlan(plan);existing.Show();existing.Activate();existing.FocusEditor(edit);return;}
        var form=new CmReviewForm(key,plan,new LogoCutEngine(_ffmpeg.Text.Trim(),_ffprobe.Text.Trim()),_cmOutput.Text,()=>_busy,path=>{_logoProfile.Text=path;SaveSettings();AppendLog("局ロゴ基準を設定。次回のCM解析に適用: "+path);});
        _reviews[key]=form;form.Show(this);form.FocusEditor(edit);
    }
    private void SetBusy(bool busy)
    {
        _busy = busy; UpdateTaskbar(); foreach (var control in _settingsControls) LockSettings(control, busy);
        _files.Invalidate();
        _start.Enabled = !busy; _stopAfter.Enabled = _stopNow.Enabled = busy; _stopAfter.Text = "次で停止";
        _openLogs.Enabled = !string.IsNullOrWhiteSpace(_lastRunDir);
    }
    private static void LockSettings(Control control, bool locked)
    {
        if (control is TextBox text) { text.ReadOnly = locked; return; }
        if (control is DarkNumericUpDown number) { number.SetLocked(locked); return; }
        if (control is ComboBox or CheckBox or System.Windows.Forms.Button) { control.Enabled = !locked; return; }
        foreach (Control child in control.Controls) LockSettings(child, locked);
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e); DarkTheme.DarkTitleBar(this);
    }
    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg == TaskbarProgress.ButtonCreatedMessage) { _taskbar.ButtonCreated(); UpdateTaskbar(); }
    }
    protected override void OnHandleDestroyed(EventArgs e)
    {
        _taskbar.Dispose(); base.OnHandleDestroyed(e);
    }
    private void UpdateTaskbar()
    {
        if (IsHandleCreated && !IsDisposed) _taskbar.Update(Handle, _busy, TaskbarPercent);
    }
    private void ReportWorkProgress(double fraction)
    {
        // Detection/export callbacks can restart their percentages; overall progress never goes backwards.
        _currentWorkProgress = Math.Max(_currentWorkProgress, Math.Clamp(fraction, 0, .99));
        UpdateTaskbar();
    }
    private void StopNow() { _stopNow.Enabled = _stopAfter.Enabled = false; _current.Text = "停止処理中…"; _runner?.StopNow(); }
    private void DrainLines()
    {
        if (_runner is null || _draining) return;
        _draining = true;
        try {
        var count = 0;
        while (count++ < 1000 && _runner.Lines.TryDequeue(out var entry)) {
            var line = entry.Text;
            if (!line.StartsWith("@@TSGUI@@", StringComparison.Ordinal)) { AppendLog(line, entry.IsError); continue; }
            try { using var doc = JsonDocument.Parse(line[9..]); HandleEvent(doc.RootElement); }
            catch (Exception ex) { AppendLog("進捗情報の読み取り失敗: " + ex.Message, true); }
        }
        } finally { _draining = false; }
    }
    internal void HandleEvent(JsonElement e)
    {
        string S(string name) => e.TryGetProperty(name, out var value) ? value.ToString() : "";
        switch (S("type")) {
            case "cm_media":_converted[S("path")]=S("media");break;
            case "cm_proof":
                var plan=LogoCutEngine.LoadPlan(S("record"));_plans[S("path")]=plan;
                if(_reviews.TryGetValue(S("path"),out var review)&&!review.IsDisposed)review.UpdatePlan(plan);
                ShowProof();AppendLog("局ロゴ検出: "+Path.GetFileName(S("path"))+" / "+plan.Location+" / 本編 "+plan.Segments.Count+"区間");break;
            case "cm_progress":
                var cmPct=Math.Clamp(e.GetProperty("percent").GetDouble(),0,99);_fileProgress.Style=ProgressBarStyle.Continuous;_fileProgress.Value=(int)cmPct;_percent.Text=$"CM {cmPct:F0}%";_details.Text=S("message");
                ReportWorkProgress((_activeHasMp4 ? .5 : 0) + cmPct / 100 * (_activeHasMp4 ? .5 : 1));
                if(_rows.TryGetValue(S("path"),out var cmRow)){cmRow.Cells["status"].Value="CM処理中";cmRow.Cells["percent"].Value=_percent.Text;}break;
            case "cm_saved": _cutOutputs[S("path")]=S("output");AppendLog("CM保存: "+S("output"));break;
            case "encoder": _chosen.Text = "使用: " + S("name"); AppendLog(_chosen.Text); break;
            case "workdir": AppendLog("中間ファイル: " + S("path")); break;
            case "phase": _details.Text = S("message"); break;
            case "file":
                _activePath = S("path"); _currentWorkProgress = 0;
                _activeHasMp4 = _rows.TryGetValue(_activePath, out var workRow) && Convert.ToBoolean(workRow.Cells["mp4"].Value);
                _activeHasCm = workRow is not null && Convert.ToBoolean(workRow.Cells["cm"].Value);
                UpdateTaskbar(); _duration = _seconds = 0; _fileProgress.Value = 0; _fileProgress.Style = ProgressBarStyle.Marquee; _percent.Text = "解析中";
                _current.Text = $"{_done + 1} / {_plannedCount}   {Path.GetFileName(_activePath)}";
                if (_rows.TryGetValue(_activePath, out var row)) { row.Cells["status"].Value = "処理中"; row.Cells["percent"].Value = "解析中";  }
                break;
            case "length":
                if(_rows.TryGetValue(S("path"),out var lengthRow))lengthRow.Cells["sourceDuration"].Value=MediaDuration.Format(e.GetProperty("inputSeconds").GetDouble());
                break;
            case "duration": _duration = e.GetProperty("seconds").GetDouble();
                if(_activePath is not null&&_rows.TryGetValue(_activePath,out var durationRow))durationRow.Cells["sourceDuration"].Value=MediaDuration.Format(_duration); AppendLog("映像: " + S("video") + " / 音声: " + S("audio")); break;
            case "progress":
                _activeHasMp4 = true;
                _seconds = e.GetProperty("seconds").GetDouble(); var pct = _duration > 0 ? Math.Clamp(_seconds / _duration * 100, 0, 99) : 0;
                _fileProgress.Style = _duration > 0 ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee; _fileProgress.Value = (int)pct;
                ReportWorkProgress(pct / 100 * (_activeHasCm ? .5 : 1));
                _percent.Text = _duration > 0 ? $"{pct:F1}%" : "長さ不明";
                var remaining = ""; if (double.TryParse(S("speed").TrimEnd('x'), NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) && speed > 0 && _duration > 0) remaining = $"   残り目安 {Clock(TimeSpan.FromSeconds(Math.Max(0, (_duration - _seconds) / speed)))}";
                _details.Text = $"処理済み {Clock(TimeSpan.FromSeconds(_seconds))} / {(_duration > 0 ? Clock(TimeSpan.FromSeconds(_duration)) : "長さ不明")}   速度 {S("speed")}{remaining}";
                if (_activePath is not null && _rows.TryGetValue(_activePath, out var active)) active.Cells["percent"].Value = _percent.Text;
                UpdateTotal(); break;
            case "result":
                _currentWorkProgress = 0; _done++; var status = S("status"); if (status == "ok") _ok++; else if (status == "skip") _skipped++; else _failed++;
                if (_rows.TryGetValue(S("path"), out var result)) {
                    result.Cells["status"].Value = status == "ok" ? "完了" : status == "skip" ? "スキップ" : status=="review" ? "要確認" : "失敗"; result.Cells["percent"].Value = status == "ok" ? "100%" : "—";
                    result.DefaultCellStyle.ForeColor = status == "error" ? Color.FromArgb(255, 159, 159) : status == "ok" ? Color.FromArgb(132, 227, 175) : DarkTheme.Muted;
                    result.Cells["status"].ToolTipText = S("message");
                    if(e.TryGetProperty("inputSeconds",out var inputSeconds))result.Cells["sourceDuration"].Value=MediaDuration.Format(inputSeconds.GetDouble());
                    if(status=="ok"&&e.TryGetProperty("outputSeconds",out var outputSeconds))result.Cells["outputDuration"].Value=MediaDuration.Format(outputSeconds.GetDouble());
                    if(status=="ok")result.Cells["outputDuration"].ToolTipText=string.IsNullOrWhiteSpace(S("cmOutput"))?S("output"):S("cmOutput");
                    if (status == "ok" && e.GetProperty("inputBytes").GetInt64() > 0) result.Cells["ratio"].Value = $"{FormatBytes(e.GetProperty("outputBytes").GetInt64())} / {(double)e.GetProperty("outputBytes").GetInt64() / e.GetProperty("inputBytes").GetInt64():P0}";
                }
                _fileProgress.Style = ProgressBarStyle.Continuous; _fileProgress.Value = status == "ok" ? 100 : 0; _percent.Text = status == "ok" ? "100%" : "—";
                if(!string.IsNullOrWhiteSpace(S("output"))&&File.Exists(S("output")))_converted[S("path")]=S("output");
                _activePath = null; AppendLog(Path.GetFileName(S("path")) + " : " + S("message"), status == "error" || S("message").Contains("失敗")); UpdateTotal(); break;
            case "fatal": _current.ForeColor = Color.FromArgb(255, 159, 159); _current.Text = "変換エラー"; _details.Text = S("message"); AppendLog("エラー: " + S("message"), true); break;
            case "finished":
                _finishedEvent = true; _current.ForeColor = _failed > 0 ? Color.FromArgb(255, 159, 159) : DarkTheme.Text; _current.Text = e.GetProperty("stopped").GetBoolean() ? "ファイル完了後に停止しました" : _failed > 0 ? "変換終了（一部失敗）" : "変換が完了しました";
                _details.Text = $"完了 {_ok} / スキップ {_skipped} / 失敗 {_failed} / 未処理 {Math.Max(0, _plannedCount - _done)}"; AppendLog(_current.Text + " — " + _details.Text, _failed > 0); break;
        }
    }
    private void UpdateTotal() { var count=_plannedCount>0?_plannedCount:_rows.Count; _totalProgress.Value = count == 0 ? 0 : (int)Math.Clamp((double)_done / count * 100, 0, 100); _totalText.Text = $"{_done} / {count} 件  ({_totalProgress.Value}%)"; UpdateTaskbar(); }
    private void AppendLog(string text, bool isError = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (isError) _lastError = text;
        if (_log.TextLength > 100000) { _log.Select(0, 30000); _log.SelectedText = ""; }
        _log.SelectionStart = _log.TextLength; _log.SelectionLength = 0;
        _log.SelectionColor = isError ? Color.FromArgb(255, 159, 159) : DarkTheme.Text;
        _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");
        _log.SelectionColor = DarkTheme.Text; _log.ScrollToCaret();
    }
    private static string Clock(TimeSpan time) => $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
    private static string FormatBytes(long bytes) => bytes >= 1024L * 1024 * 1024 ? $"{bytes / (1024d * 1024 * 1024):F2} GB" : $"{bytes / (1024d * 1024):F1} MB";
    private void ShowError(string text) => MessageBox.Show(this, text, "TsToMp4", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    private void OpenFolder(string path) { try { if (Directory.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false }); else ShowError("フォルダがまだありません。"); } catch (Exception ex) { ShowError(ex.Message); } }
    private void OnClosing(object? sender, FormClosingEventArgs e) { if (!_busy) return; e.Cancel = true; if (MessageBox.Show(this, "変換を今すぐ停止して終了しますか？", "TsToMp4", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) { _closeAfterStop = true; StopNow(); } }
    private void LoadSettings() { try { if (!File.Exists(_settingsPath)) return; using var doc = JsonDocument.Parse(File.ReadAllText(_settingsPath)); var e = doc.RootElement;
        _input.Text = e.GetProperty("Input").GetString(); _output.Text = e.GetProperty("Output").GetString(); _ffmpeg.Text = e.GetProperty("Ffmpeg").GetString(); _ffprobe.Text = e.GetProperty("Ffprobe").GetString();
        _encoder.SelectedIndex = Math.Clamp(e.GetProperty("Encoder").GetInt32(), 0, 5); _quality.SelectedIndex = Math.Clamp(e.GetProperty("Quality").GetInt32(), 0, 2); _scale.SelectedIndex = Math.Clamp(e.GetProperty("Scale").GetInt32(), 0, 2); _deinterlace.Checked = e.GetProperty("Deinterlace").GetBoolean(); _moveSource.Checked = e.GetProperty("MoveSource").GetBoolean(); _offset.Value = Math.Clamp(e.GetProperty("AudioOffset").GetDecimal(), -30, 30);
        if(e.TryGetProperty("CmOutput",out var cm))_cmOutput.Text=cm.GetString();
        if(e.TryGetProperty("CutPolicy",out var policy))_policy.SelectedIndex=Math.Max(0,Array.IndexOf(PolicyKeys,policy.GetString()));
        if(e.TryGetProperty("GuardCuts",out var guard))_guardCuts.Checked=guard.GetBoolean();
        if(e.TryGetProperty("ExpectedMinutes",out var expected))_expectedMinutes.Value=Math.Clamp(expected.GetDecimal(),0,1440);
        if(e.TryGetProperty("ToleranceMinutes",out var tolerance))_toleranceMinutes.Value=Math.Clamp(tolerance.GetDecimal(),0,120);
        if(e.TryGetProperty("DetectionMode",out var mode))_detection.SelectedIndex=Math.Max(0,Array.IndexOf(DetectionKeys,mode.GetString()));
        if(e.TryGetProperty("LogoProfile",out var logo))_logoProfile.Text=logo.GetString();
        if(e.TryGetProperty("CutOutputs",out var cuts))foreach(var pair in cuts.EnumerateObject())_cutOutputs[pair.Name]=pair.Value.GetString()??"";
        if(e.TryGetProperty("Converted",out var converted))foreach(var pair in converted.EnumerateObject())_converted[pair.Name]=pair.Value.GetString()??"";
        } catch { AppendLog("前回設定を読み込めなかったため、一部を初期値に戻しました。"); } }
    private void SaveSettings() { Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!); File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new { Input = _input.Text, Output = _output.Text, CmOutput=_cmOutput.Text, LogoProfile=_logoProfile.Text,DetectionMode=DetectionKeys[_detection.SelectedIndex],CutPolicy=PolicyKeys[_policy.SelectedIndex],GuardCuts=_guardCuts.Checked,ExpectedMinutes=_expectedMinutes.Value,ToleranceMinutes=_toleranceMinutes.Value,Converted=_converted,CutOutputs=_cutOutputs, Ffmpeg = _ffmpeg.Text, Ffprobe = _ffprobe.Text, Encoder = _encoder.SelectedIndex, Quality = _quality.SelectedIndex, Scale = _scale.SelectedIndex, Deinterlace = _deinterlace.Checked, MoveSource = _moveSource.Checked, AudioOffset = _offset.Value }, new JsonSerializerOptions { WriteIndented = true })); }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        foreach(var column in new[]{"sourceDuration","outputDuration"})_files.Columns[column].Width=Math.Max(96,Math.Max(TextRenderer.MeasureText("00:00:00",_files.Font).Width,TextRenderer.MeasureText(_files.Columns[column].HeaderText,_files.Font).Width)+12);
        var availableSplit = _split.Height - _split.SplitterWidth;
        if (availableSplit >= _split.Panel1MinSize + _split.Panel2MinSize)
            _split.SplitterDistance = Math.Clamp((int)(availableSplit * .65), _split.Panel1MinSize, availableSplit - _split.Panel2MinSize);
        var work = Screen.FromControl(this).WorkingArea;
        var available = new Size(Math.Max(600, work.Width - 24), Math.Max(500, work.Height - 24));
        MinimumSize = new Size(Math.Min(MinimumSize.Width, available.Width), Math.Min(MinimumSize.Height, available.Height));
        Size = new Size(Math.Min(Width, available.Width), Math.Min(Height, available.Height));
        Location = new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2);
    }
    protected override void Dispose(bool disposing) { if (disposing) { _metadataCancel?.Cancel();_metadataCancel?.Dispose();_metadataCancel=null;componentsHelp?.Dispose();_fileMenu.Dispose(); _timer.Dispose(); _runner?.Dispose();_proofImage.Image?.Dispose(); } base.Dispose(disposing); }
}
