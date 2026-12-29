"""Build the Japanese user guide from screenshots of the actual WinForms UI."""
from pathlib import Path
import os
from xml.sax.saxutils import escape

from PIL import Image as PILImage
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.lib import colors
from reportlab.lib.enums import TA_LEFT
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle
from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, Image, Table, TableStyle, PageBreak

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'docs' / 'TsToMp4-UserGuide-ja.pdf'
IMAGES = ROOT / 'docs' / 'images'
FONT = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Fonts' / 'msgothic.ttc'
if not FONT.exists():
    raise SystemExit('Japanese font not found: ' + str(FONT))
pdfmetrics.registerFont(TTFont('Japanese', str(FONT), subfontIndex=0))
NAVY = colors.HexColor('#152537')
GREEN = colors.HexColor('#147853')
MUTED = colors.HexColor('#516174')
PALE = colors.HexColor('#eef4f7')
INK = colors.HexColor('#1c2938')
WIDTH = A4[0] - 88
styles = {
    'body': ParagraphStyle('body', fontName='Japanese', fontSize=10.2, leading=17, textColor=INK, wordWrap='CJK', spaceAfter=8),
    'small': ParagraphStyle('small', fontName='Japanese', fontSize=8.4, leading=13, textColor=MUTED, wordWrap='CJK', spaceAfter=7),
    'title': ParagraphStyle('title', fontName='Japanese', fontSize=28, leading=36, textColor=NAVY, spaceAfter=10),
    'h1': ParagraphStyle('h1', fontName='Japanese', fontSize=21, leading=29, textColor=NAVY, spaceAfter=13),
    'h2': ParagraphStyle('h2', fontName='Japanese', fontSize=13, leading=20, textColor=GREEN, spaceBefore=9, spaceAfter=7),
    'table': ParagraphStyle('table', fontName='Japanese', fontSize=9, leading=14, wordWrap='CJK', textColor=INK),
    'white': ParagraphStyle('white', fontName='Japanese', fontSize=9, leading=14, wordWrap='CJK', textColor=colors.white),
}
story = []

def p(text, style='body'):
    return Paragraph(escape(text).replace('\n', '<br/>'), styles[style])

def add(text, style='body'):
    story.append(p(text, style))

def pic(name, max_height=340):
    path = IMAGES / name
    with PILImage.open(path) as img:
        w, h = img.size
    scale = min(WIDTH / w, max_height / h)
    story.append(Image(str(path), w * scale, h * scale, hAlign='LEFT'))
    story.append(Spacer(1, 7))

def table(headers, rows, widths=None):
    data = [[p(x, 'white') for x in headers]] + [[p(x, 'table') for x in row] for row in rows]
    t = Table(data, colWidths=widths or [WIDTH / len(headers)] * len(headers), repeatRows=1, hAlign='LEFT')
    t.setStyle(TableStyle([
        ('BACKGROUND', (0, 0), (-1, 0), NAVY),
        ('ROWBACKGROUNDS', (0, 1), (-1, -1), [PALE, colors.white]),
        ('VALIGN', (0, 0), (-1, -1), 'TOP'),
        ('LEFTPADDING', (0, 0), (-1, -1), 9), ('RIGHTPADDING', (0, 0), (-1, -1), 9),
        ('TOPPADDING', (0, 0), (-1, -1), 7), ('BOTTOMPADDING', (0, 0), (-1, -1), 7),
        ('LINEBELOW', (0, 0), (-1, 0), .5, NAVY),
    ]))
    story.append(t)
    story.append(Spacer(1, 8))

def page(number, title, subtitle):
    if story:
        story.append(PageBreak())
    add(f'{number:02d}  /  {title}', 'h1')
    add(subtitle, 'small')

# Crop only screenshots of sample data; these are magnified views, not mockups.
with PILImage.open(IMAGES / 'main-window.png') as img:
    w, h = img.size
    img.crop((0, int(h * .27), int(w * .67), int(h * .52))).save(IMAGES / 'settings-detail.png')

add('TsToMp4', 'title')
add('TS / MP4 一括変換・CMカット\n操作ガイド  V0.0.11', 'h1')
add('Windows x64  |  日本語GUI  |  2026年10月19日', 'small')
pic('main-window.png', 325)
add('画面はサンプルのパス・ファイル名を使った実アプリの表示です。', 'small')
add('このアプリでできること', 'h2')
add('TSやMP4をまとめてエンコードし、GPUの実動作を確認して利用します。ファイルごとにMP4変換とCMカットを選べ、局ロゴの判定結果を映像とグラフで確認・修正できます。')
table(['読む順番', '内容'], [
    ('2ページ', '画面の構成と起動準備'),
    ('3ページ', 'TS変換・MP4だけのCMカット'),
    ('4ページ', 'CM判定結果の確認と再編集'),
    ('5ページ', '画質・GPU・CM検出の設定'),
    ('6ページ', '保存先・停止・トラブル対応'),
], [95, WIDTH - 95])

page(2, '画面構成と準備', '最初に外部ツールと3つのフォルダを確認します。')
add('1. 起動する', 'h2')
add('ReleaseのWindows x64 ZIPを展開し、TsToMp4Gui.exeをダブルクリックします。GUIの.NETランタイムと変換スクリプトは内蔵されています。PowerShell 7とffmpeg / ffprobeは別途必要です。')
add('ffmpegとffprobeはPATHまたはEXEと同じフォルダから検出します。検出されない場合は画面の「…」から実行ファイルを選んでください。')
table(['画面の領域', '操作・役割'], [
    ('上段：フォルダ', '対象フォルダ、全編MP4の保存先、CMカット動画の保存先を指定します。対象はフォルダ直下の.ts / .mp4です。'),
    ('中段：変換設定', 'GPU/CPU・画質・解像度・インターレース解除・音声ずれ補正を指定します。'),
    ('中段：CM設定', '検出間隔、局ロゴ基準、判定方針、削りすぎチェックと想定本編時間を設定します。'),
    ('操作ボタン', '変換開始、処理後移動、2種類の停止、リスト再検索、変換ログを開く操作を行います。'),
    ('進捗と一覧', '現在ファイルと処理済み件数を表示。各行のMP4/CM・状態・サイズ・再生時間を確認します。'),
    ('下段：ログ・ロゴ', '変換ログと検出したロゴを表示。一覧との境界線をドラッグして高さを変えられます。'),
], [112, WIDTH - 112])
add('2. フォルダを選ぶ', 'h2')
add('対象フォルダの「選択…」から入力先を選び、MP4保存先とCM保存先を確認します。必要に応じて個別に変更できます。「リスト再検索」で入力一覧を更新します。')
add('初回の目安', 'h2')
add('エンコーダ「自動」、画質「標準」、解像度「元の解像度を維持」。元TSを残す場合は「処理後移動」をOFFにします。CMを使う場合は結果を確認してから運用してください。')

page(3, '変換を開始する', '一覧のMP4 / CMチェックで、ファイルごとの処理を決めます。')
table(['MP4', 'CM', '行われる処理'], [
    ('ON', 'OFF', 'TS / MP4をMP4へエンコードします。'),
    ('ON', 'ON', '全編MP4を作成してから局ロゴ解析とCMカットを行います。'),
    ('OFF', 'ON', 'MP4入力はその動画を使用。TS入力は既存MP4を探し、なければ変換後にCMカットします。'),
    ('OFF', 'OFF', 'そのファイルを処理しません。'),
], [49, 49, WIDTH - 98])
add('A. TSをMP4へ変換する', 'h2')
add('① 対象フォルダとMP4保存先を選びます。\n② 変換する行のMP4をON、CMをOFFにします。\n③ 画質・解像度を選び、「変換開始」を押します。\n④ 完了後に出力サイズ・比率・出力長さを確認します。')
add('B. TSの変換とCMカットを続けて行う', 'h2')
add('MP4とCMの両方をONにし、CM保存先を確認して開始します。全編MP4を保持したうえで、ロゴが出ている本編候補を別の動画へ保存します。')
add('C. MP4だけでCMカットする', 'h2')
add('① MP4のあるフォルダを指定します。TSは不要です。\n② 対象MP4のMP4をOFF、CMをONにします。\n③ CM保存先を指定して開始します。元MP4は残ります。')
add('選択・進捗の読み方', 'h2')
add('チェックはセルを1回クリックして切替。MP4 / CM列の見出しをダブルクリックすると、その列を全ON / 全OFFにできます。処理開始後はチェックと変換設定が固定されます。')
add('水色の「現在の変換」は現在ファイルの進捗、緑色の「ファイル処理」は処理済み件数です。元再生時間は入力の長さ、出力長さは保存後の実測値です。CMを選んだ行はカット後の長さを表示します。')

page(4, 'CMを確認・修正する', '一覧の右クリックから「ロゴ確認」または「編集」を開きます。')
pic('cm-review.png', 325)
add('合成したロゴ付き動画を使った画面です。実放送の映像は含みません。', 'small')
table(['場所・操作', '使い方'], [
    ('映像プレビュー', '秒数を入力して「この位置を表示」。±0.1秒ボタンで境界を細かく確認します。'),
    ('一致度グラフ', '青は通常、金は薄いロゴの一致度、緑は保持予定区間。グラフをクリックして映像を確認します。'),
    ('残す本編の一覧', '開始・終了を編集し、「区間追加」「区間削除」や現在位置を境界にする操作で調整します。'),
    ('ロゴ基準', '本編の映像で「本編ロゴをドラッグして保存」を押し、ロゴを囲んで.logo.jsonを保存します。次回解析に使えます。'),
    ('修正結果の保存', 'バッチ完了後に「修正位置で別名保存」。元MP4と.edit.jsonを残せば後日再編集できます。'),
], [112, WIDTH - 112])
add('「要確認」は確認待ちです', 'h2')
add('ロゴ判定が不確か、または削りすぎの疑いがある場合はCM動画を自動保存しません。全編MP4と元TSを残し、バッチは次へ進みます。結果を確認し、必要な区間を修正して保存してください。')

page(5, '画質・GPU・CM設定', 'まずは標準設定で試し、素材に合わせて調整します。')
pic('settings-detail.png', 155)
add('変換設定の拡大表示。画面左側を抜粋しています。', 'small')
table(['設定', '選び方'], [
    ('エンコーダ', '自動はNVIDIA → AMD → Intel → CPU。各GPU内でHEVC、次にH.264を実動作確認します。明示指定は他ベンダーへ変更しません。'),
    ('画質・解像度', '高画質 / 標準 / 小容量の3段階。解像度は元のまま / 1080p / 720p。圧縮率は素材によって変わります。'),
    ('インターレース解除', '地デジ・BSなどのインターレース素材に使用。音声ずれ補正は秒単位で、負の値は音声を早めます。'),
    ('検出精度', '1秒、1秒＋同色保護、2秒、3秒。同色保護はロゴが背景に溶ける場面を補いますが、CMが残る場合もあります。'),
    ('局ロゴ基準', '空欄は自動検出。「読込…」で.logo.jsonを指定し、「自動」で基準指定を解除します。'),
], [100, WIDTH - 100])
add('CMの判定方針', 'h2')
table(['方針', '向いているケース'], [
    ('半透明ロゴ・本編優先', '初期選択。薄いロゴや短いロゴ消失を補い、本編の欠落を抑えます。'),
    ('CM確定区間のみカット', '不明区間を多めに残します。CMが残っても本編を優先したい場合。'),
    ('厳密ロゴカット', '濃く安定したロゴ向け。薄いロゴや消失には慎重に使用します。'),
], [155, WIDTH - 155])
add('「削りすぎを確認」は初期ON。想定本編が24分なら「24.0 分 ± 2.0 分」のように指定します。0は時間未指定です。指定時間に合わせて映像を自動で水増しする機能ではありません。', 'small')

page(6, '保存・停止・困ったとき', '元動画と編集記録の場所を確認しておくと、再編集が簡単です。')
table(['保存物', '場所・名前'], [
    ('全編MP4', 'MP4保存先 / 番組.mp4。重複時は番組+1.mp4のように別名保存。'),
    ('CM動画・編集記録', 'CM保存先 / 番組_cut.mp4と.edit.json。再編集には元MP4も必要。'),
    ('元TSの退避', '処理後移動ONかつ選択処理がすべて成功した場合だけ、入力先のTSへ移動。'),
    ('設定・実行ログ', '%LOCALAPPDATA%\\TsToMp4\\settings.json と runs\\。画面の「変換ログ」から実行記録を開く。'),
    ('中間ファイル', '出力先の.tstomp4-work内。失敗・中断時に残る場合があります。途中再開には未対応。'),
], [105, WIDTH - 105])
add('安全に停止する', 'h2')
add('「次で停止」は現在のファイルのMP4 / CM処理を終えて停止します。「今すぐ停止」はこのGUIが開始したワーカーを停止します。完成済みファイルは残り、中断したTSは退避しません。')
table(['症状', '確認すること'], [
    ('入力が出ない', '対象は指定フォルダ直下の.ts / .mp4です。「リスト再検索」を押します。'),
    ('変換を開始できない', 'PowerShell 7、ffmpeg / ffprobeのパス、保存先への書込み権限と空き容量を確認します。'),
    ('GPUが使えない', 'ログのエンコーダ試験結果を確認。GPU・ドライバが利用できない場合は自動設定で次の候補へ進みます。'),
    ('本編が短すぎる', '「要確認」結果を右クリックで開き、ロゴ基準・判定方針・保持区間を確認します。'),
    ('再編集できない', '.edit.jsonに記録された元MP4が残っているか確認します。'),
], [110, WIDTH - 110])
add('字幕・データ放送は出力しません。選ばれた音声1トラックをAACへ変換します。ロゴの出方は素材ごとに異なるため、初回はCM結果と境界を確認してください。', 'small')
add('配布・ソース: github.com/cyfomix-ui/TsToMp4\nビルド: pwsh -File .\\Build.ps1  /  出力: release\\TsToMp4Gui.exe', 'small')

def footer(canvas, doc):
    canvas.saveState()
    canvas.setStrokeColor(colors.HexColor('#cad4dd'))
    canvas.line(44, 42, A4[0] - 44, 42)
    canvas.setFont('Japanese', 8)
    canvas.setFillColor(MUTED)
    canvas.drawString(44, 28, 'TsToMp4 V0.0.11  /  操作ガイド')
    canvas.drawRightString(A4[0] - 44, 28, str(doc.page))
    canvas.restoreState()

OUT.parent.mkdir(parents=True, exist_ok=True)
doc = SimpleDocTemplate(str(OUT), pagesize=A4, rightMargin=44, leftMargin=44,
    topMargin=38, bottomMargin=55, title='TsToMp4 V0.0.11 操作ガイド', author='cyfomix-ui')
doc.build(story, onFirstPage=footer, onLaterPages=footer)
print(OUT)

# Render every page for visual verification; these temporary files are not published.
import pymupdf as fitz
qa = ROOT / 'tmp' / 'pdfs'
qa.mkdir(parents=True, exist_ok=True)
pdf = fitz.open(OUT)
for i, page_obj in enumerate(pdf):
    page_obj.get_pixmap(matrix=fitz.Matrix(1.25, 1.25)).save(qa / f'guide-{i+1:02d}.png')
if len(pdf) != 6:
    raise SystemExit(f'Unexpected page count: {len(pdf)} (expected 6). Inspect for overflow.')
for i, page_obj in enumerate(pdf):
    if len(page_obj.get_text().strip()) < 80:
        raise SystemExit(f'Missing text on page {i+1}')
print(f'Validated {len(pdf)} pages; renders: {qa}')
