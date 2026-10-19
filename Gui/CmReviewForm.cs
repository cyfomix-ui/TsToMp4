using System.Globalization;
using System.Text.Json;
namespace TsToMp4Gui;

internal sealed class CutScoreView : Control
{
    public CutPlan? Plan { get; set; }
    public event Action<double>? Seek;
    public CutScoreView(){DoubleBuffered=true;Height=76;Dock=DockStyle.Top;}
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);var g=e.Graphics;g.Clear(DarkTheme.Field);var p=Plan;if(p is null||p.Scores.Length==0){TextRenderer.DrawText(g,"検出後にロゴ一致度を表示します",Font,ClientRectangle,DarkTheme.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);return;}
        var area=new RectangleF(8,5,Width-16,Height-26);
        using var band=new SolidBrush(Color.FromArgb(22,66,43));foreach(var segment in p.Segments)g.FillRectangle(band,area.X+(float)(segment.Start/p.Duration)*area.Width,area.Y,(float)((segment.End-segment.Start)/p.Duration)*area.Width,area.Height);
        using var threshold=new Pen(Color.Orange){DashStyle=System.Drawing.Drawing2D.DashStyle.Dash};var y=area.Bottom-(float)p.Threshold*area.Height;g.DrawLine(threshold,area.Left,y,area.Right,y);
        using var line=new Pen(Color.SkyBlue,1.5f);for(var i=1;i<p.Scores.Length;i++)g.DrawLine(line,area.X+(float)((i-1)*p.SampleInterval/p.Duration)*area.Width,area.Bottom-(float)p.Scores[i-1]*area.Height,area.X+(float)(i*p.SampleInterval/p.Duration)*area.Width,area.Bottom-(float)p.Scores[i]*area.Height);
        if(p.WeakScores.Length>0){using var soft=new Pen(Color.Gold,1);for(var i=1;i<p.WeakScores.Length;i++)g.DrawLine(soft,area.X+(float)((i-1)*p.SampleInterval/p.Duration)*area.Width,area.Bottom-(float)p.WeakScores[i-1]*area.Height,area.X+(float)(i*p.SampleInterval/p.Duration)*area.Width,area.Bottom-(float)p.WeakScores[i]*area.Height);}
        TextRenderer.DrawText(g,$"0秒     ロゴ一致度（クリックで確認）                                      {p.Duration:F1}秒",Font,new Rectangle(8,Height-21,Width-16,21),DarkTheme.Text,TextFormatFlags.Left|TextFormatFlags.EndEllipsis);
    }
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(Plan is not null)Seek?.Invoke(Math.Clamp((e.X-8)/(double)Math.Max(1,Width-16),0,1)*Plan.Duration);}
}

internal sealed class CmReviewForm : Form
{
    internal string SourceKey { get; }
    private CutPlan _plan;
    private readonly LogoCutEngine _engine;
    private readonly Func<bool> _batchBusy;
    private readonly Action<string> _profileSaved;
    private readonly PictureBox _preview=new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.Black};
    private readonly PictureBox _proof=new(){SizeMode=PictureBoxSizeMode.Zoom,Width=160,Dock=DockStyle.Left};
    private readonly Label _info=new(){Dock=DockStyle.Fill,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleLeft};
    private readonly NumericUpDown _position=new DarkNumericUpDown(){DecimalPlaces=3,Maximum=1000000,Increment=.1m,Width=110};
    private readonly TextBox _output=new(){Dock=DockStyle.Fill};
    private readonly DataGridView _segments=new(){Dock=DockStyle.Fill,AllowUserToAddRows=false,RowHeadersVisible=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect};
    private readonly Button _save=new DarkButton(){Text="修正位置で別名保存",AutoSize=true};
    private readonly CutScoreView _scores=new();
    private readonly Label _state=new(){Dock=DockStyle.Fill,ForeColor=Color.White,AutoEllipsis=true};
    private readonly CancellationTokenSource _cancel=new();
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=300};
    private bool _working,_dirty,_dragging,_closing,_cleaned;
    private Point _dragStart,_dragEnd;
    private bool _mouseHeld;
    private int _frameGeneration;
    private double _displayedTime;
    private CancellationTokenSource? _frameCancel;
    internal CmReviewForm(string sourceKey,CutPlan plan,LogoCutEngine engine,string output,Func<bool> batchBusy,Action<string> profileSaved)
    {
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;Font=new Font("Yu Gothic UI",9);BackColor=DarkTheme.Background;Icon=AppBranding.CreateIcon();
        SourceKey=sourceKey;_plan=plan.Copy();_engine=engine;_batchBusy=batchBusy;_profileSaved=profileSaved;
        Text="ロゴ確認・CM位置修正 — "+Path.GetFileName(sourceKey);Size=new Size(1000,820);MinimumSize=new Size(820,640);
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=8,Padding=new Padding(10)};Controls.Add(root);
        foreach(var row in new[]{new RowStyle(SizeType.Absolute,26),new RowStyle(SizeType.Percent,100),new RowStyle(SizeType.Absolute,38),new RowStyle(SizeType.Absolute,70),new RowStyle(SizeType.Absolute,76),new RowStyle(SizeType.Absolute,130),new RowStyle(SizeType.Absolute,74),new RowStyle(SizeType.Absolute,26)})root.RowStyles.Add(row);
        root.Controls.Add(new Label{Text="自動処理は止まりません。確認・区間修正ができます。保存はバッチ完了後に別名で行います。",Dock=DockStyle.Fill,AutoEllipsis=true},0,0);
        root.Controls.Add(_preview,0,1);
        var previewControls=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};root.Controls.Add(previewControls,0,2);
        Button Add(string text,Action action,Control parent){var button=new DarkButton{Text=text,AutoSize=true,Height=28,Padding=new Padding(5,2,5,2),Margin=new Padding(2)};button.Click+=(_,_)=>action();parent.Controls.Add(button);return button;}
        previewControls.Controls.Add(_position);Add("この位置を表示",()=>_ = LoadFrameAsync(),previewControls);
        Add("−0.1秒",()=>{_position.Value=Math.Max(0,_position.Value-.1m);_ = LoadFrameAsync();},previewControls);
        Add("＋0.1秒",()=>{_position.Value=Math.Min(_position.Maximum,_position.Value+.1m);_ = LoadFrameAsync();},previewControls);
        Add("検出位置へ",()=>{_position.Value=(decimal)_plan.ProofTime;_ = LoadFrameAsync();},previewControls);
        Add("元動画を再生",()=>{try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_plan.Source){UseShellExecute=true});}catch(Exception ex){_state.Text=ex.Message;}},previewControls);
        var proofPanel=new Panel{Dock=DockStyle.Fill};proofPanel.Controls.Add(_info);proofPanel.Controls.Add(_proof);root.Controls.Add(proofPanel,0,3);root.Controls.Add(_scores,0,4);
        _scores.Seek+=seconds=>{_position.Value=(decimal)Math.Clamp(seconds,0,(double)_position.Maximum);_ = LoadFrameAsync();};
        _segments.Columns.Add("start","残す本編：開始（秒）");_segments.Columns.Add("end","終了（秒）");_segments.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;root.Controls.Add(_segments,0,5);
        _segments.CellValueChanged+=(_,_)=>_dirty=true;
        var edits=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};edits.RowStyles.Add(new RowStyle(SizeType.Absolute,34));edits.RowStyles.Add(new RowStyle(SizeType.Absolute,38));root.Controls.Add(edits,0,6);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};edits.Controls.Add(buttons,0,0);
        Add("区間追加",()=>{var start=(double)_position.Value;_segments.Rows.Add(start.ToString("F3"),Math.Min(_plan.Duration,start+10).ToString("F3"));_dirty=true;},buttons);
        Add("区間削除",()=>{if(_segments.CurrentRow is{}row)_segments.Rows.Remove(row);_dirty=true;},buttons);
        Add("現在位置を開始に",()=>SetBoundary(0),buttons);Add("現在位置を終了に",()=>SetBoundary(1),buttons);
        Add("本編ロゴをドラッグして保存",()=>{_dragging=true;_state.Text="映像上で局ロゴを囲んでください。マウスを離すと基準を保存できます。";},buttons);
        var outputRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3};outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,70));outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,165));edits.Controls.Add(outputRow,0,1);
        _output.Text=output;outputRow.Controls.Add(_output,0,0);Add("参照…",()=>{using var dialog=new FolderBrowserDialog();if(dialog.ShowDialog(this)==DialogResult.OK)_output.Text=dialog.SelectedPath;},outputRow);outputRow.Controls.Add(_save,2,0);
        _save.Click+=async(_,_)=>await SaveAsync();root.Controls.Add(_state,0,7);
        _preview.MouseDown+=(_,e)=>{if(_dragging&&e.Button==MouseButtons.Left){_dragStart=_dragEnd=e.Location;_mouseHeld=true;}};
        _preview.MouseMove+=(_,e)=>{if(_mouseHeld){_dragEnd=e.Location;_preview.Invalidate();}};
        _preview.Paint+=(_,e)=>{
            using var pen=new Pen(Color.Orange,2);
            if(_mouseHeld)e.Graphics.DrawRectangle(pen,Math.Min(_dragStart.X,_dragEnd.X),Math.Min(_dragStart.Y,_dragEnd.Y),Math.Abs(_dragStart.X-_dragEnd.X),Math.Abs(_dragStart.Y-_dragEnd.Y));
            else if(_preview.Image is{}image&&_plan.ProofGray.Length>0){var scale=Math.Min(_preview.Width/(double)image.Width,_preview.Height/(double)image.Height);var w=image.Width*scale;var h=image.Height*scale;var left=(_preview.Width-w)/2;var top=(_preview.Height-h)/2;e.Graphics.DrawRectangle(pen,(float)(left+_plan.Roi.X*w),(float)(top+_plan.Roi.Y*h),(float)(_plan.Roi.Width*w),(float)(_plan.Roi.Height*h));}
        };
        _preview.MouseUp+=async(_,e)=>{if(!_dragging)return;_dragging=false;_mouseHeld=false;_preview.Invalidate();await SaveProfileAsync(_dragStart,e.Location);};
        _timer.Tick+=(_,_)=>{_save.Enabled=!_working&&!_batchBusy();if(_batchBusy()&&!_working)_state.Text="自動処理は継続中です。確認・編集可能／修正結果の保存は完了後に有効になります。";};_timer.Start();
        _save.Dock=DockStyle.Fill;DarkTheme.Apply(this);_segments.EnableHeadersVisualStyles=false;_segments.BackgroundColor=DarkTheme.Field;_segments.DefaultCellStyle.BackColor=DarkTheme.Field;_segments.DefaultCellStyle.ForeColor=DarkTheme.Text;_segments.ColumnHeadersDefaultCellStyle.BackColor=DarkTheme.Panel;_segments.ColumnHeadersDefaultCellStyle.ForeColor=DarkTheme.Text;
        FillPlan();Shown+=async(_,_)=>await LoadFrameAsync();FormClosing+=(_,_)=>{_closing=true;_timer.Stop();_cancel.Cancel();};
    }
    internal void FocusEditor(bool edit){if(edit)_segments.Focus();else _position.Focus();}
    internal void UpdatePlan(CutPlan plan){if(_dirty)return;_plan=plan.Copy();FillPlan();_ = LoadFrameAsync();}
    private static string PolicyName(string policy)=>policy switch{"programme"=>"半透明ロゴ・本編優先","safe"=>"CM確定区間のみカット",_=>"厳密ロゴカット"};
    private void FillPlan(){_segments.Rows.Clear();foreach(var s in _plan.Segments)_segments.Rows.Add(s.Start.ToString("F3"),s.End.ToString("F3"));_position.Maximum=(decimal)_plan.Duration;_position.Value=(decimal)Math.Clamp(_plan.ProofTime,0,_plan.Duration);_scores.Plan=_plan;_scores.Invalidate();_proof.Image?.Dispose();try{_proof.Image=LogoCutEngine.ProofBitmap(_plan);}catch{_proof.Image=null;}_info.Text=$"検出: {_plan.Location} ／ 本編 {_plan.Segments.Sum(s=>s.End-s.Start)/60:F1}分・{_plan.Segments.Count}区間 ／ 確認 {_plan.ProofTime:F1}秒\n{_plan.SampleInterval:F0}秒間隔 ／ 同色 {_plan.BackgroundRetained.Count(v=>v)} ／ 要確認 {_plan.ReviewWarnings.Length} ／ 青:通常 金:薄い 緑:保持";_dirty=false;if(_plan.ReviewWarnings.Length>0)_state.Text=string.Join(" / ",_plan.ReviewWarnings);}
    private async Task LoadFrameAsync(){if(_closing||IsDisposed||Disposing)return;var generation=++_frameGeneration;_frameCancel?.Cancel();_frameCancel?.Dispose();_frameCancel=CancellationTokenSource.CreateLinkedTokenSource(_cancel.Token);var token=_frameCancel.Token;var seconds=(double)_position.Value;try{var image=await _engine.PreviewAsync(_plan.Source,seconds,token);if(_closing||IsDisposed||Disposing||generation!=_frameGeneration){image.Dispose();return;}var previous=_preview.Image;_preview.Image=image;_displayedTime=seconds;previous?.Dispose();
            var sample=Math.Min(_plan.SampleReasons.Length-1,(int)(seconds/Math.Max(.1,_plan.SampleInterval)));
            if(sample>=0)_state.Text=$"{seconds:F1}秒: {_plan.SampleReasons[sample]}"+(_plan.ReviewWarnings.Length>0?" ／ "+string.Join(" / ",_plan.ReviewWarnings):"");}catch(OperationCanceledException){}catch(Exception ex){if(!_closing&&!IsDisposed)_state.Text=ex.Message;}}
    private void SetBoundary(int column){if(_segments.CurrentRow is{}row){row.Cells[column].Value=_position.Value.ToString("F3");_dirty=true;}}
    private CutPlan Edited(){_segments.EndEdit();var p=_plan.Copy();p.Segments=_segments.Rows.Cast<DataGridViewRow>().Select(row=>new KeepInterval(double.Parse(row.Cells[0].Value?.ToString()??"",CultureInfo.CurrentCulture),double.Parse(row.Cells[1].Value?.ToString()??"",CultureInfo.CurrentCulture))).ToList();LogoCutEngine.Validate(p);return p;}
    private async Task SaveAsync(){if(_batchBusy()||_working)return;try{var p=Edited();_working=true;_save.Enabled=false;var progress=new Progress<string>(text=>_state.Text=text);var saved=await _engine.ExportAsync(p,_output.Text,p.VideoArgs,(text,_)=>((IProgress<string>)progress).Report(text),_cancel.Token);_state.Text="保存完了: "+saved;}catch(OperationCanceledException){}catch(Exception ex){_state.Text=ex.Message;}finally{_working=false;}}
    private async Task SaveProfileAsync(Point from,Point to)
    {
        if(_preview.Image is null)return;
        var size=_preview.Image.Size;var factor=Math.Min(_preview.Width/(double)size.Width,_preview.Height/(double)size.Height);var w=size.Width*factor;var h=size.Height*factor;var left=(_preview.Width-w)/2;var top=(_preview.Height-h)/2;
        var x0=Math.Clamp((Math.Min(from.X,to.X)-left)/w,0,1);var y0=Math.Clamp((Math.Min(from.Y,to.Y)-top)/h,0,1);var x1=Math.Clamp((Math.Max(from.X,to.X)-left)/w,0,1);var y1=Math.Clamp((Math.Max(from.Y,to.Y)-top)/h,0,1);
        try{var roi=new LogoRoi(x0,y0,x1-x0,y1-y0);var pixels=LogoCutEngine.Pixels(roi);using var dialog=new SaveFileDialog{Filter="局ロゴ基準 (*.logo.json)|*.logo.json",FileName=Path.GetFileNameWithoutExtension(SourceKey)+".logo.json"};if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            var frame=await _engine.GrayFrameAsync(_plan.Source,_displayedTime,_cancel.Token);var profile=new LogoProfile{Roi=roi,Gray=LogoCutEngine.Crop(frame,roi),Width=pixels.W,Height=pixels.H};var path=LogoCutEngine.UniqueName(Path.GetDirectoryName(dialog.FileName)!,Path.GetFileName(dialog.FileName).Replace(".logo.json",""),".logo.json");await File.WriteAllTextAsync(path,JsonSerializer.Serialize(profile,LogoCutEngine.JsonOptions));_profileSaved(path);_state.Text="ロゴ基準を保存しました。次回のCM解析に使用します: "+path;
        }catch(OperationCanceledException){}catch(Exception ex){_state.Text=ex.Message;}
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);DarkTheme.DarkTitleBar(this);}
    protected override void Dispose(bool disposing)
    {
        if(disposing&&!_cleaned){
            _cleaned=true;_closing=true;_frameGeneration++;_cancel.Cancel();_frameCancel?.Cancel();_timer.Dispose();
            var preview=_preview.Image;_preview.Image=null;preview?.Dispose();
            var proof=_proof.Image;_proof.Image=null;proof?.Dispose();
            _frameCancel?.Dispose();_cancel.Dispose();
        }
        base.Dispose(disposing);
    }
}
