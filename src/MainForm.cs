using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace DiskLabel
{
    public enum PreviewZoom { Fit, OneToOne }

    /// <summary>预览面板：世界坐标 = 毫米，等比缩放到面板内（可切 100%）。</summary>
    public class PreviewPanel : Panel
    {
        public PreviewZoom ZoomMode { get; set; }

        private float _userZoom = 1f;                 // 相对「适应窗口」的缩放倍数
        private int _lastReportedPct = -1;
        private Rectangle _pagerRect = Rectangle.Empty;
        private Rectangle _prevRect = Rectangle.Empty;
        private Rectangle _nextRect = Rectangle.Empty;

        /// <summary>请求翻页：+1 下一页，-1 上一页</summary>
        public event Action<int> PageChangeRequested;
        private PointF _pan = PointF.Empty;           // 平移像素
        private bool _dragging;
        private Point _dragStart;
        private PointF _panStart;

        public void ResetView()
        {
            _userZoom = 1f;
            _pan = PointF.Empty;
        }

        public float BaseScale { get { return _lastBaseScale; } }
        public float UserZoom { get { return _userZoom; } }

        /// <summary>当前缩放（相对真实尺寸的百分比，按模式推导，不依赖上一次重绘）</summary>
        public float ZoomPercent
        {
            get
            {
                float b = ZoomMode == PreviewZoom.OneToOne ? 96f / 25.4f : _lastBaseScale;
                if (b <= 0) return 100f;
                return b * _userZoom * 25.4f / 96f * 100f;
            }
        }

        /// <summary>直接设置缩放与平移（调试/截图用）</summary>
        public void SetView(PreviewZoom mode, float userZoom, float panX, float panY)
        {
            ZoomMode = mode;
            _userZoom = Math.Max(0.3f, Math.Min(6f, userZoom));
            _pan = new PointF(panX, panY);
            Invalidate();
            RaiseViewChanged();
        }

        public TemplateConfig Template { get; set; }
        public List<PageModel> Pages { get; set; }
        public int PageIndex { get; set; }
        public bool DrawGuides { get; set; }

        private float _lastScale = 1f;
        private float _lastBaseScale = 1f;
        private PointF _lastOrigin = PointF.Empty;

        public PreviewPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(236, 238, 242);
            DrawGuides = true;
            ZoomMode = PreviewZoom.Fit;
            Cursor = Cursors.Default;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = false;
        }

        /// <summary>缩放/平移变化时通知外部刷新状态栏</summary>
        public event EventHandler ViewChanged;

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!Focused) Focus();      // 滚轮消息只会送到有焦点的控件
        }

        private void DrawPager(Graphics g)
        {
            _pagerRect = Rectangle.Empty;
            _prevRect = Rectangle.Empty;
            _nextRect = Rectangle.Empty;
            if (Pages == null || Pages.Count <= 1) return;

            const int pw = 138, ph = 30;
            int px = (Width - pw) / 2;
            int py = Height - ph - 12;
            _pagerRect = new Rectangle(px, py, pw, ph);
            _prevRect = new Rectangle(px + 2, py + 2, 34, ph - 4);
            _nextRect = new Rectangle(px + pw - 36, py + 2, 34, ph - 4);

            using (GraphicsPath path = new GraphicsPath())
            {
                int r = 8;
                path.AddArc(px, py, r * 2, r * 2, 180, 90);
                path.AddArc(px + pw - r * 2, py, r * 2, r * 2, 270, 90);
                path.AddArc(px + pw - r * 2, py + ph - r * 2, r * 2, r * 2, 0, 90);
                path.AddArc(px, py + ph - r * 2, r * 2, r * 2, 90, 90);
                path.CloseFigure();
                using (Brush fill = new SolidBrush(Color.FromArgb(205, 255, 255, 255)))
                    g.FillPath(fill, path);
                using (Pen border = new Pen(Color.FromArgb(150, 170, 178, 192)))
                    g.DrawPath(border, path);
            }

            using (Font f = new Font("Microsoft YaHei", 9.5f))
            using (Brush tb = new SolidBrush(Color.FromArgb(60, 70, 85)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString("◀", f, tb, _prevRect, sf);
                g.DrawString("▶", f, tb, _nextRect, sf);
                g.DrawString(string.Format("{0} / {1}", PageIndex + 1, Pages.Count), f, tb,
                    new RectangleF(px + 36, py, pw - 72, ph), sf);
            }
            using (Font f2 = new Font("Microsoft YaHei", 7.5f))
            using (Brush tb2 = new SolidBrush(Color.FromArgb(120, 130, 145)))
            using (StringFormat sf2 = new StringFormat())
            {
                sf2.Alignment = StringAlignment.Center;
                g.DrawString("PgUp / PgDn 翻页", f2, tb2, new RectangleF(px, py - 16, pw, 16), sf2);
            }
        }

        private void RaiseViewChanged()
        {
            if (ViewChanged == null || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (ViewChanged != null) ViewChanged(this, EventArgs.Empty);
                });
            }
            catch { }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (_prevRect.Contains(e.Location)) { RaisePage(-1); return; }
            if (_nextRect.Contains(e.Location)) { RaisePage(1); return; }
            if (_pagerRect.Contains(e.Location)) return;      // 点在翻页条空白处：不拖动
            Focus();
            _dragging = true;
            _dragStart = e.Location;
            _panStart = _pan;
            Cursor = Cursors.SizeAll;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                _pan = new PointF(_panStart.X + (e.X - _dragStart.X), _panStart.Y + (e.Y - _dragStart.Y));
                Invalidate();
                return;
            }
            if (_prevRect.Contains(e.Location) || _nextRect.Contains(e.Location))
                Cursor = Cursors.Hand;
            else if (Cursor == Cursors.Hand)
                Cursor = Cursors.Default;
        }

        private void RaisePage(int delta)
        {
            if (PageChangeRequested != null) PageChangeRequested(delta);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            // 让方向键/翻页键进到本控件，而不是被父容器吃掉
            if (keyData == Keys.Left || keyData == Keys.Right
                || keyData == Keys.PageUp || keyData == Keys.PageDown
                || keyData == Keys.Home || keyData == Keys.End) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.PageUp) { RaisePage(-1); e.Handled = true; }
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.PageDown) { RaisePage(1); e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { RaisePage(-999); e.Handled = true; }
            else if (e.KeyCode == Keys.End) { RaisePage(999); e.Handled = true; }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
            Cursor = Cursors.Default;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Template == null) return;

            float baseScale = ZoomMode == PreviewZoom.OneToOne ? 96f / 25.4f : _lastBaseScale;
            if (baseScale <= 0) return;

            float oldZoom = _userZoom;
            float factor = e.Delta > 0 ? 1.15f : 1f / 1.15f;
            float newZoom = Math.Max(0.3f, Math.Min(6f, oldZoom * factor));
            if (Math.Abs(newZoom - oldZoom) < 0.0001f) return;

            // 让鼠标下的那一点保持不动
            float oldScale = baseScale * oldZoom;
            float newScale = baseScale * newZoom;
            double mmX = (e.X - (Width - Template.PageWidth * oldScale) / 2f - _pan.X) / oldScale;
            double mmY = (e.Y - (Height - Template.PageHeight * oldScale) / 2f - _pan.Y) / oldScale;
            _userZoom = newZoom;
            _pan = new PointF(
                (float)(e.X - (Width - Template.PageWidth * newScale) / 2f - mmX * newScale),
                (float)(e.Y - (Height - Template.PageHeight * newScale) / 2f - mmY * newScale));
            if (ZoomMode == PreviewZoom.Fit && newZoom > 1.001f) ZoomMode = PreviewZoom.OneToOne;
            Invalidate();
            RaiseViewChanged();
        }

        public float Zoom { get { return _lastScale; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            SheetRenderer.ConfigureQuality(g, false);

            if (Template == null || Pages == null || Pages.Count == 0)
            {
                using (Brush b = new SolidBrush(Color.FromArgb(140, 140, 150)))
                using (Font f = new Font("Microsoft YaHei", 10f))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("填写内容或扫描目录后，这里显示 A4 贴纸预览", f, b,
                        new RectangleF(0, 0, Width, Height), sf);
                }
                return;
            }

            float pad = 8f;
            float scale;
            if (ZoomMode == PreviewZoom.OneToOne)
            {
                scale = 96f / 25.4f;          // 96 dpi 下 1 mm 的屏幕像素（100% 实际大小）
            }
            else
            {
                float sx = (Width - pad * 2) / (float)Template.PageWidth;
                float sy = (Height - pad * 2) / (float)Template.PageHeight;
                scale = Math.Min(sx, sy);
            }
            if (scale <= 0) return;
            _lastBaseScale = scale;
            scale *= _userZoom;
            _lastScale = scale;

            float pw = (float)Template.PageWidth * scale;
            float ph = (float)Template.PageHeight * scale;
            float ox = (Width - pw) / 2f + _pan.X;
            float oy = (Height - ph) / 2f + _pan.Y;
            _lastOrigin = new PointF(ox, oy);

            // 纸张阴影
            using (Brush sh = new SolidBrush(Color.FromArgb(24, 0, 0, 0)))
                g.FillRectangle(sh, ox + 3, oy + 3, pw, ph);
            using (Brush wb = new SolidBrush(Color.White))
                g.FillRectangle(wb, ox, oy, pw, ph);
            using (Pen pb = new Pen(Color.FromArgb(170, 176, 188), 1f))
                g.DrawRectangle(pb, ox, oy, pw, ph);

            GraphicsState st = g.Save();
            try
            {
                g.TranslateTransform(ox, oy);
                int idx = Math.Max(0, Math.Min(PageIndex, Pages.Count - 1));
                SheetRenderer.DrawPage(g, Template, Pages[idx], DrawGuides, false, scale);
            }
            catch (Exception ex)
            {
                Log.Error(string.Format("预览绘制失败 (scale={0:0.###}, panel={1}x{2}, page={3:0.#}x{4:0.#}mm)",
                    scale, Width, Height, Template.PageWidth, Template.PageHeight), ex);
                using (Brush b = new SolidBrush(Color.Firebrick))
                using (Font f = new Font("Microsoft YaHei", 9f))
                    g.DrawString("预览绘制失败：" + ex.Message + "\r\n详见日志 " + Log.FilePath, f, b, 12, 12);
            }
            finally { g.Restore(st); }

            // 缩放百分比变化时通知状态栏（画完再报，数值才准）
            int pct = (int)Math.Round(ZoomPercent);
            if (pct != _lastReportedPct)
            {
                _lastReportedPct = pct;
                RaiseViewChanged();
            }

            // 多页时：画布底部中央的浮动翻页条
            DrawPager(g);
        }

        /// <summary>面板坐标 → 毫米坐标（调试用）</summary>
        public PointF ToMillimeters(Point p)
        {
            if (_lastScale <= 0) return PointF.Empty;
            return new PointF((p.X - _lastOrigin.X) / _lastScale, (p.Y - _lastOrigin.Y) / _lastScale);
        }
    }

    public class MainForm : Form
    {
        private AppConfig _cfg;
        private readonly string _cfgPath;
        private readonly string _exeDir;

        private TemplateConfig T { get { return _cfg.Template; } }
        private AppSettings S { get { return _cfg.Settings; } }

        // 数据源
        private TextBox _txtSource;
        private Button _btnBrowse, _btnScan;

        // 内容
        private TextBox _txtBuilder, _txtProjects, _txtArchive;
        private NumericUpDown _numTotal;
        private CheckBox _chkChinese, _chkIgnoreAv;

        // 精简
        private CheckedListBox _clbProjects;
        private ComboBox _cmbMode;
        private Button _btnCondense, _btnRestore;
        private Label _lblCondense;
        private Label _lblModeHint;

        // 预览
        private PreviewPanel _preview;
        private CheckBox _chkTop, _chkBottom, _chkLeft, _chkRight;
        private CheckBox _chkShowGuides, _chkPrintGuides;
        private CheckBox _chkBlankLine, _chkArchiveBottom;
        private Button _btnFontMinus, _btnFontPlus;
        private Label _lblFont;


        // 打印
        private ComboBox _cmbPrinter, _cmbPaper;
        private NumericUpDown _numOffX, _numOffY;
        private CheckBox _chkOnlyPage;
        private CheckBox _chkAutoMargin;
        private Button _btnCalib, _btnPdf, _btnPng, _btnPrint;
        private ToolStripStatusLabel _statLeft, _statRight;

        private CheckBox _chkByVolume;
        private CheckBox _chkMergeScope;
        private List<VolumeInfo> _volumes = new List<VolumeInfo>();
        private DiscSourceResult _lastParse;
        private List<PageModel> _pages = new List<PageModel>();
        private int _pageIndex;
        private Timer _debounce;
        private ToolTip _tip;
        private bool _loading;

        public MainForm()
        {
            _exeDir = AppDomain.CurrentDomain.BaseDirectory;
            _cfgPath = Path.Combine(_exeDir, "diskLabel.config.json");
            _cfg = AppConfig.Load(_cfgPath);

            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            Text = "光盘贴纸打印器  diskLabel  v1.0";
            int ww = S != null && S.WindowWidth > 800 ? S.WindowWidth : 1360;
            int wh = S != null && S.WindowHeight > 600 ? S.WindowHeight : 900;
            ClientSize = new Size(ww, wh);
            MinimumSize = new Size(1180, 720);
            StartPosition = FormStartPosition.CenterScreen;
            try { Font = new Font("Microsoft YaHei", 9f); }
            catch { Font = new Font("宋体", 9f); }
            AppIcon.Apply(this);

            BuildUi();
            if (S.WindowMaximized) WindowState = FormWindowState.Maximized;
            LoadSettingsToUi();
            RebuildPreview();
            _txtBuilder.SelectionLength = 0;
            try { ActiveControl = _preview; } catch { }
            Log.Info("界面已就绪；配置: {0}", _cfgPath);
            _statLeft.Text = string.Format("模板：⌀{0:0.#} mm 圆 ×{1}，方条 ×{2}   配置：{3}",
                T.Circles.Count > 0 ? T.Circles[0].D : 0, T.Circles.Count, T.Strips.Count, Path.GetFileName(_cfgPath));
        }

        // ======================= 构建界面 =======================

        private void BuildUi()
        {
            // 停靠顺序由 Controls 集合顺序决定（集合末尾的控件先停靠），最后统一用 SetChildIndex 校正。

            // ---------- 右侧：预览（独占整块） ----------
            Panel right = new Panel();
            right.Dock = DockStyle.Fill;
            right.BackColor = Color.FromArgb(232, 235, 240);
            right.Padding = new Padding(0);
            Controls.Add(right);

            _preview = new PreviewPanel();
            _preview.Dock = DockStyle.Fill;
            right.Controls.Add(_preview);
            _preview.MouseMove += delegate(object s2, MouseEventArgs e2)
            {
                PointF mm = _preview.ToMillimeters(e2.Location);
                if (mm.Y >= 0 && mm.Y <= T.PageHeight && mm.X >= 0 && mm.X <= T.PageWidth)
                    _statRight.Text = string.Format("X={0:0.0}  Y={1:0.0} mm", mm.X, mm.Y);
                else
                    _statRight.Text = "";
            };
            _preview.PageChangeRequested += delegate(int delta) { GoPage(delta); };
            _preview.ViewChanged += delegate
            {
                _statLeft.Text = string.Format("预览缩放 {0:0}%（滚轮缩放，按住左键拖动）", _preview.ZoomPercent);
            };
            _preview.DoubleClick += delegate
            {
                _preview.ZoomMode = (_preview.ZoomMode == PreviewZoom.Fit) ? PreviewZoom.OneToOne : PreviewZoom.Fit;
                _preview.ResetView();
                _preview.Invalidate();
                _statLeft.Text = _preview.ZoomMode == PreviewZoom.Fit ? "预览：适应窗口" : "预览：100% 实际大小";
            };

            // ---------- 左栏：内容 ----------
            Panel left = new Panel();
            left.Dock = DockStyle.Left;
            left.Width = 508;
            left.AutoScroll = true;
            left.BackColor = Color.FromArgb(250, 250, 252);
            Controls.Add(left);

            GroupBox gbMain = new GroupBox();
            gbMain.Text = "光盘内容";
            gbMain.SetBounds(8, 6, 476, 218);
            left.Controls.Add(gbMain);

            gbMain.Controls.Add(MkLabel("建设单位", 12, 26));
            _txtBuilder = new TextBox();
            _txtBuilder.SetBounds(78, 22, 384, 24);
            _txtBuilder.TextChanged += delegate { S.Builder = _txtBuilder.Text; RebuildSoon(); };
            gbMain.Controls.Add(_txtBuilder);

            gbMain.Controls.Add(MkLabel("项目名称", 12, 58));
            _txtProjects = new TextBox();
            _txtProjects.Multiline = true;
            _txtProjects.ScrollBars = ScrollBars.Vertical;
            _txtProjects.SetBounds(78, 54, 384, 56);
            _txtProjects.TextChanged += delegate { S.Projects = _txtProjects.Text; RebuildSoon(); };
            gbMain.Controls.Add(_txtProjects);

            gbMain.Controls.Add(MkLabel("档案号", 12, 122));
            _txtArchive = new TextBox();
            _txtArchive.SetBounds(78, 118, 384, 24);
            _txtArchive.TextChanged += delegate { S.ArchiveNo = _txtArchive.Text; RebuildSoon(); };
            gbMain.Controls.Add(_txtArchive);

            gbMain.Controls.Add(MkLabel("共几张", 12, 154));
            _numTotal = MkNum(78, 150, 56, 1, 99, 1, 0);
            _numTotal.ValueChanged += delegate { S.Total = (int)_numTotal.Value; RebuildSoon(); };
            gbMain.Controls.Add(_numTotal);
            _chkChinese = new CheckBox();
            _chkChinese.Text = "张数用中文编号";
            _chkChinese.SetBounds(142, 152, 150, 22);
            _chkChinese.CheckedChanged += delegate { S.ChineseNumbers = _chkChinese.Checked; RebuildSoon(); };
            gbMain.Controls.Add(_chkChinese);

            Label tip = new Label();
            tip.SetBounds(12, 180, 452, 32);
            tip.ForeColor = Color.FromArgb(120, 128, 140);
            tip.Text = "档案号填「1804163-1804192、1805960-1805962」即可，括号自动补；\r\n多张盘自动分页，奇数时最后一个圆留空。";
            gbMain.Controls.Add(tip);

            GroupBox gbCond = new GroupBox();
            gbCond.Text = "项目名称精简";
            gbCond.SetBounds(8, 230, 476, 344);
            left.Controls.Add(gbCond);

            _clbProjects = new CheckedListBox();
            _clbProjects.SetBounds(12, 20, 452, 140);
            _clbProjects.CheckOnClick = true;
            _clbProjects.HorizontalScrollbar = true;
            _clbProjects.Font = new Font("Microsoft YaHei", 8.5f);
            _clbProjects.ItemCheck += delegate
            {
                if (_loading || !IsHandleCreated) return;      // 程序填充或窗口未就绪
                try { BeginInvoke((Action)delegate { OnSelectionChanged(); }); }
                catch (Exception ex) { Log.Warn("勾选回调失败: {0}", ex.Message); }
            };
            gbCond.Controls.Add(_clbProjects);

            _cmbMode = new ComboBox();
            _cmbMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbMode.SetBounds(12, 166, 104, 24);
            _cmbMode.Items.AddRange(new object[] { "原样", "保守", "激进" });
            _cmbMode.SelectedIndexChanged += delegate
            {
                S.CondenseMode = _cmbMode.SelectedIndex;
                SaveConfig();
                ShowModeTip();
            };
            gbCond.Controls.Add(_cmbMode);

            _btnCondense = MkButton("合并精简", 122, 165, 80, 26, true);
            _btnCondense.Click += delegate { DoCondense(); };
            gbCond.Controls.Add(_btnCondense);

            _btnRestore = MkButton("还原全部", 208, 165, 80, 26);
            _btnRestore.Click += delegate { RestoreProjects(); };
            gbCond.Controls.Add(_btnRestore);

            _chkIgnoreAv = new CheckBox();
            _chkIgnoreAv.Text = "忽略声像档案目录";
            _chkIgnoreAv.SetBounds(296, 167, 148, 22);
            _chkIgnoreAv.CheckedChanged += delegate
            {
                S.IgnoreAudioVisual = _chkIgnoreAv.Checked;
                SaveConfig();
                if (_lastParse != null) ScanSource(false);
            };
            gbCond.Controls.Add(_chkIgnoreAv);

            _lblCondense = new Label();
            _lblModeHint = new Label();
            _lblModeHint.SetBounds(12, 196, 452, 18);
            _lblModeHint.ForeColor = Color.FromArgb(120, 128, 140);
            _lblModeHint.Text = "";
            gbCond.Controls.Add(_lblModeHint);

            _lblCondense.SetBounds(12, 216, 452, 42);
            _lblCondense.ForeColor = Color.FromArgb(0, 120, 60);
            _lblCondense.Text = "";
            gbCond.Controls.Add(_lblCondense);

            _chkMergeScope = new CheckBox();
            _chkMergeScope.Text = "号段只在同一卷组内合并（不跨卷组）";
            _chkMergeScope.SetBounds(12, 262, 440, 22);
            _chkMergeScope.CheckedChanged += delegate
            {
                if (_loading) return;
                S.ArchiveMergeCrossVolume = !_chkMergeScope.Checked;
                Log.Info("号段合并范围: {0}", _chkMergeScope.Checked ? "只在同一卷组内" : "跨卷组也合并");
                DoCondense();
                SaveConfig();
            };
            gbCond.Controls.Add(_chkMergeScope);

            _chkByVolume = new CheckBox();
            _chkByVolume.Text = "每个卷组单独一张盘（按勾选的项目出张数）";
            _chkByVolume.SetBounds(12, 286, 440, 22);
            _chkByVolume.Enabled = false;
            _chkByVolume.CheckedChanged += delegate { OnByVolumeChanged(); };
            gbCond.Controls.Add(_chkByVolume);

            // ---- 预览控制（原来在预览区顶部，现移到左栏，把右侧整块留给纸张）----
            GroupBox gbView = new GroupBox();
            gbView.Text = "预览与打印位置";
            gbView.SetBounds(8, 582, 476, 190);
            left.Controls.Add(gbView);

            gbView.Controls.Add(MkLabel("打印位置", 12, 24));
            _chkTop = MkCheck("上圆", 88, 22);
            _chkBottom = MkCheck("下圆", 176, 22);
            _chkLeft = MkCheck("左方", 88, 48);
            _chkRight = MkCheck("右方", 176, 48);
            _chkTop.CheckedChanged += delegate { SyncSlipsFromUi(); };
            _chkBottom.CheckedChanged += delegate { SyncSlipsFromUi(); };
            _chkLeft.CheckedChanged += delegate { SyncSlipsFromUi(); };
            _chkRight.CheckedChanged += delegate { SyncSlipsFromUi(); };
            gbView.Controls.Add(_chkTop);
            gbView.Controls.Add(_chkBottom);
            gbView.Controls.Add(_chkLeft);
            gbView.Controls.Add(_chkRight);

            Label posTip = MkLabel("（只打用到的位置，撕掉的部分不用打）", 240, 26);
            posTip.ForeColor = Color.FromArgb(120, 128, 140);
            gbView.Controls.Add(posTip);

            gbView.Controls.Add(MkLabel("字号", 12, 78));
            _btnFontMinus = MkButton("A-", 52, 74, 34, 26);
            _btnFontMinus.Click += delegate { NudgeFont(-0.5); };
            gbView.Controls.Add(_btnFontMinus);
            _btnFontPlus = MkButton("A+", 90, 74, 34, 26);
            _btnFontPlus.Click += delegate { NudgeFont(0.5); };
            gbView.Controls.Add(_btnFontPlus);
            _lblFont = MkLabel("12 pt", 130, 78);
            _lblFont.Width = 60;
            gbView.Controls.Add(_lblFont);

            _chkShowGuides = MkCheck("显示定位框", 200, 76);
            _chkShowGuides.CheckedChanged += delegate
            {
                S.ShowGuides = _chkShowGuides.Checked;
                _preview.DrawGuides = S.ShowGuides;
                _preview.Invalidate();
                SaveConfig();
            };
            gbView.Controls.Add(_chkShowGuides);

            _chkPrintGuides = MkCheck("定位框跟随打印", 312, 76);
            _chkPrintGuides.CheckedChanged += delegate
            {
                S.PrintGuides = _chkPrintGuides.Checked;
            S.BuilderBlankLine = _chkBlankLine.Checked;
            S.ArchiveAtBottom = _chkArchiveBottom.Checked;
                SaveConfig();
            };
            gbView.Controls.Add(_chkPrintGuides);

            _chkBlankLine = new CheckBox();
            _chkBlankLine.Text = "建设单位与项目名之间空一行（空间够时）";
            _chkBlankLine.SetBounds(12, 104, 380, 22);
            _chkBlankLine.CheckedChanged += delegate
            {
                if (_loading) return;
                S.BuilderBlankLine = _chkBlankLine.Checked;
                Log.Info("单位与项目名之间空行: {0}", S.BuilderBlankLine ? "开" : "关");
                SaveConfig();
                RebuildPreview();
            };
            gbView.Controls.Add(_chkBlankLine);

            _chkArchiveBottom = new CheckBox();
            _chkArchiveBottom.Text = "档案号放到下方（「第X张」上方）";
            _chkArchiveBottom.SetBounds(12, 128, 380, 22);
            _chkArchiveBottom.CheckedChanged += delegate
            {
                if (_loading) return;
                S.ArchiveAtBottom = _chkArchiveBottom.Checked;
                Log.Info("档案号下置: {0}", S.ArchiveAtBottom ? "开" : "关");
                SaveConfig();
                RebuildPreview();
            };
            gbView.Controls.Add(_chkArchiveBottom);

            Label viewTip = MkLabel("预览区：双击切换 100%、滚轮缩放、左键拖动、PgUp/PgDn 翻页", 12, 156);
            viewTip.ForeColor = Color.FromArgb(120, 128, 140);
            gbView.Controls.Add(viewTip);

            // ---------- 底部：打印条 ----------
            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 96;
            bottom.BackColor = Color.FromArgb(246, 247, 250);
            bottom.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(206, 212, 222)))
                    e.Graphics.DrawLine(p, 0, 0, bottom.Width, 0);
            };
            Controls.Add(bottom);

            bottom.Controls.Add(MkLabel("打印机", 12, 18));
            _cmbPrinter = new ComboBox();
            _cmbPrinter.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbPrinter.SetBounds(58, 14, 208, 24);
            _cmbPrinter.SelectedIndexChanged += delegate { OnPrinterChanged(); };
            bottom.Controls.Add(_cmbPrinter);

            bottom.Controls.Add(MkLabel("纸张", 278, 18));
            _cmbPaper = new ComboBox();
            _cmbPaper.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbPaper.SetBounds(312, 14, 128, 24);
            _cmbPaper.DisplayMember = "PaperName";
            _cmbPaper.SelectedIndexChanged += delegate { OnPaperChanged(); };
            bottom.Controls.Add(_cmbPaper);

            bottom.Controls.Add(MkLabel("微调 X", 452, 18));
            _numOffX = MkNum(502, 14, 58, -50, 50, 0.5m, 1);
            _numOffX.ValueChanged += delegate { OnOffsetChanged(); };
            _numOffX.Validated += delegate { SaveOffsets(); };
            bottom.Controls.Add(_numOffX);

            bottom.Controls.Add(MkLabel("Y", 566, 18));
            _numOffY = MkNum(586, 14, 58, -50, 50, 0.5m, 1);
            _numOffY.ValueChanged += delegate { OnOffsetChanged(); };
            _numOffY.Validated += delegate { SaveOffsets(); };
            bottom.Controls.Add(_numOffY);
            bottom.Controls.Add(MkLabel("mm", 648, 18));

            Button btnDevCal = MkButton("偏差校准…", 772, 13, 92, 28);
            btnDevCal.Click += delegate { CalibrateByMeasuredOffset(); };
            bottom.Controls.Add(btnDevCal);

            _btnCalib = MkButton("校准页…", 680, 13, 84, 28);
            _btnCalib.Click += delegate { PrintCalibration(); };
            bottom.Controls.Add(_btnCalib);

            _chkOnlyPage = new CheckBox();
            _chkOnlyPage.Text = "只打当前页";
            _chkOnlyPage.SetBounds(12, 54, 96, 22);
            _chkOnlyPage.CheckedChanged += delegate { S.OnlyCurrentPage = _chkOnlyPage.Checked; SaveConfig(); };
            bottom.Controls.Add(_chkOnlyPage);

            Button btnPrinterProps = MkButton("打印机属性…", 492, 50, 100, 28);
            btnPrinterProps.Click += delegate { OpenPrinterProperties(); };
            bottom.Controls.Add(btnPrinterProps);

            _chkAutoMargin = new CheckBox();
            _chkAutoMargin.Text = "自动补偿驱动硬边距";
            _chkAutoMargin.SetBounds(320, 54, 168, 22);
            _chkAutoMargin.CheckedChanged += delegate
            {
                if (_loading) return;
                S.AutoHardMargin = _chkAutoMargin.Checked;
                Log.Info("自动补偿驱动硬边距: {0}", _chkAutoMargin.Checked ? "开" : "关");
                SaveConfig();
            };
            bottom.Controls.Add(_chkAutoMargin);

            _btnPng = MkButton("导出 PNG…", 116, 50, 92, 28);
            _btnPng.Click += delegate { ExportPng(); };
            bottom.Controls.Add(_btnPng);

            _btnPdf = MkButton("导出 PDF…", 214, 50, 92, 28);
            _btnPdf.Click += delegate { ExportPdf(); };
            bottom.Controls.Add(_btnPdf);



            _btnPrint = MkButton("打  印", 0, 0, 132, 44, true);
            _btnPrint.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bottom.Controls.Add(_btnPrint);
            _btnPrint.Click += delegate { DoPrint(); };
            bottom.Resize += delegate
            {
                _btnPrint.Left = bottom.Width - _btnPrint.Width - 16;
                _btnPrint.Top = (bottom.Height - _btnPrint.Height) / 2;
            };
            _btnPrint.Left = bottom.Width - _btnPrint.Width - 16;
            _btnPrint.Top = (bottom.Height - _btnPrint.Height) / 2;

            // ---------- 顶部：数据源（收成一行，把高度让给预览） ----------
            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 46;
            top.BackColor = Color.FromArgb(240, 245, 253);
            top.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(196, 214, 244)))
                    e.Graphics.DrawLine(p, 0, top.Height - 1, top.Width, top.Height - 1);
            };
            Controls.Add(top);

            Label lt = MkLabel("数据源", 12, 14);
            lt.ForeColor = Color.FromArgb(36, 110, 214);
            lt.Font = new Font(Font, FontStyle.Bold);
            top.Controls.Add(lt);

            _txtSource = new TextBox();
            _txtSource.SetBounds(74, 11, 570, 24);
            _txtSource.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _txtSource.TextChanged += delegate { S.SourcePath = _txtSource.Text; };
            top.Controls.Add(_txtSource);

            _btnBrowse = MkButton("浏览…", 0, 10, 72, 26);
            _btnBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnBrowse.Click += delegate { BrowseSource(); };
            top.Controls.Add(_btnBrowse);

            _btnScan = MkButton("扫描解析", 0, 10, 88, 26, true);
            _btnScan.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnScan.Click += delegate { ScanSource(true); };
            top.Controls.Add(_btnScan);

            top.Resize += delegate
            {
                _btnScan.Left = top.Width - _btnScan.Width - 12;
                _btnBrowse.Left = _btnScan.Left - _btnBrowse.Width - 8;
                _txtSource.Width = Math.Max(160, _btnBrowse.Left - _txtSource.Left - 10);
            };
            _btnScan.Left = top.Width - _btnScan.Width - 12;
            _btnBrowse.Left = _btnScan.Left - _btnBrowse.Width - 8;

            if (_tip == null) { _tip = new ToolTip(); _tip.AutoPopDelay = 15000; }
            _tip.SetToolTip(_txtSource, "选择刻盘目录（含 CatalogData.js 或「建设单位 项目名」文件夹），点「扫描解析」自动填写；也可手填。");

            // ---------- 菜单 ----------
            MenuStrip menu = new MenuStrip();
            menu.Font = Font;
            ToolStripMenuItem mFile = new ToolStripMenuItem("文件(&F)");
            mFile.DropDownItems.Add(Item("清空内容", delegate { ClearContent(); }));
            mFile.DropDownItems.Add(Item("打开配置目录", delegate { OpenFolder(_exeDir); }));
            mFile.DropDownItems.Add(new ToolStripSeparator());
            mFile.DropDownItems.Add(Item("退出", delegate { Close(); }));

            ToolStripMenuItem mTool = new ToolStripMenuItem("工具(&T)");
            mTool.DropDownItems.Add(Item("重新扫描目录", delegate { ScanSource(true); }));
            mTool.DropDownItems.Add(new ToolStripSeparator());
            mTool.DropDownItems.Add(Item("打开日志目录", delegate { OpenFolder(Log.Dir); }));
            mTool.DropDownItems.Add(Item("查看今日日志…", delegate { ShowLogWindow(); }));
            mTool.DropDownItems.Add(Item("诊断信息…", delegate { ShowDiagnostics(); }));
            mTool.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem miVerbose = new ToolStripMenuItem("详细日志（DEBUG）");
            miVerbose.CheckOnClick = true;
            miVerbose.Checked = Log.Verbose;
            miVerbose.Click += delegate(object s, EventArgs e)
            {
                Log.Verbose = miVerbose.Checked;
                Log.Info("详细日志已{0}", Log.Verbose ? "开启" : "关闭");
            };
            mTool.DropDownItems.Add(miVerbose);
            mTool.DropDownItems.Add(Item("重置模板坐标", delegate { ResetTemplate(); }));
            mTool.DropDownItems.Add(Item("版式设置…", delegate { ShowTemplateSettings(); }));

            ToolStripMenuItem mHelp = new ToolStripMenuItem("帮助(&H)");
            mHelp.DropDownItems.Add(Item("使用说明…", delegate { ShowHelp(); }));
            mHelp.DropDownItems.Add(Item("关于…", delegate { ShowAbout(); }));
            menu.Items.Add(mFile);
            menu.Items.Add(mTool);
            menu.Items.Add(mHelp);
            MainMenuStrip = menu;
            Controls.Add(menu);

            // ---------- 状态栏 ----------
            StatusStrip status = new StatusStrip();
            _statLeft = new ToolStripStatusLabel("");
            _statRight = new ToolStripStatusLabel("");
            status.Items.Add(_statLeft);
            status.Items.Add(new ToolStripStatusLabel(" ") { Spring = true });
            status.Items.Add(_statRight);
            Controls.Add(status);

            // ---------- 停靠顺序校正：集合末尾 = 最先停靠 ----------
            Controls.SetChildIndex(right, 0);
            Controls.SetChildIndex(left, 1);
            Controls.SetChildIndex(bottom, 2);
            Controls.SetChildIndex(status, 3);
            Controls.SetChildIndex(top, 4);
            Controls.SetChildIndex(menu, Controls.Count - 1);

            _tip = new ToolTip();
            _tip.AutoPopDelay = 15000;
            _tip.InitialDelay = 350;
            _tip.ReshowDelay = 100;
            _tip.SetToolTip(_chkTop, "在纸张上圆位置打印这张标签；不勾则该位置留空（省贴纸）");
            _tip.SetToolTip(_chkBottom, "在纸张下圆位置打印这张标签；不勾则该位置留空");
            _tip.SetToolTip(_chkLeft, "左侧 26×81 mm 方条（少用）");
            _tip.SetToolTip(_chkRight, "右侧 26×81 mm 方条（少用）");
            _tip.SetToolTip(_btnFontMinus, "缩小基准字号（自动适配时会在该值以下继续缩）");
            _tip.SetToolTip(_btnFontPlus, "放大基准字号");
            _tip.SetToolTip(_chkShowGuides, "预览里显示贴纸轮廓与中心两圈虚线");
            _tip.SetToolTip(_chkPrintGuides, "把定位虚线一起打进纸里（打普通纸对位时用，正式贴纸别勾）");
            _tip.SetToolTip(_chkByVolume, "按上面勾选的项目，一个卷组出一张盘贴，各自印自己的项目名与号段");
            _tip.SetToolTip(_chkMergeScope, "同一卷组内相接的号段照样合并；不跨卷组合并，便于按卷对号");
            _tip.SetToolTip(_chkAutoMargin, "驱动把原点放在可打印区左上角，会造成整体右下偏移。\r\n"
                + "若实测偏差接近该驱动报告的硬边距，勾上可一次抵消；否则用「偏差校准…」按实测填微调。");
            _tip.SetToolTip(_numOffX, "微调按「打印机 + 纸张」分别保存；切换打印机时自动载入对应数值。\r\n"
                + "内置基准 X=-3.8 Y=-2.9（所有打印机都要的那点固定偏移），新打印机自动套用。\r\n"
                + "当前：" + S.PrinterName + " / " + S.PaperName);
            _tip.SetToolTip(_numOffY, "同上：每台打印机、每种纸张各自记一套微调。");
            _tip.SetToolTip(_preview, "双击：适应窗口 / 100%；滚轮缩放；左键拖动；PgUp/PgDn 翻页");
            ShowModeTip();

            _debounce = new Timer();
            _debounce.Interval = 220;
            _debounce.Tick += delegate(object s, EventArgs e)
            {
                _debounce.Stop();
                RebuildPreview();
            };
        }

        /// <summary>精简程度的说明：只挂悬停提示，不再强制弹出挡界面</summary>
        private void ShowModeTip()
        {
            string[] tips = new string[] {
                "原样：每个项目名单独占一行，不做任何合并",
                "保守：合并公共部分，但每个编号保留单位符号（1#、2#楼）",
                "激进：连单位符号一起合并（1、2#楼）"
            };
            if (_cmbMode == null || _tip == null) return;
            int i = Math.Max(0, Math.Min(2, _cmbMode.SelectedIndex));
            _tip.SetToolTip(_cmbMode, tips[i]);
            // 说明改为显示在结果区，不再用弹窗
            _lblModeHint.Text = tips[i];
        }

        private ToolStripMenuItem Item(string text, EventHandler h)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.Click += h;
            return mi;
        }

        private Label MkLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.SetBounds(x, y, 10, 20);
            return l;
        }

        private CheckBox MkCheck(string text, int x, int y)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            c.SetBounds(x, y, 10, 22);
            return c;
        }

        private NumericUpDown MkNum(int x, int y, int w, decimal min, decimal max, decimal step, int decimals)
        {
            NumericUpDown n = new NumericUpDown();
            n.SetBounds(x, y, w, 24);
            n.Minimum = min;
            n.Maximum = max;
            n.Increment = step;
            n.DecimalPlaces = decimals;
            n.TextAlign = HorizontalAlignment.Center;
            return n;
        }

        private Button MkButton(string text, int x, int y, int w, int h)
        {
            return MkButton(text, x, y, w, h, false);
        }

        private Button MkButton(string text, int x, int y, int w, int h, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            b.FlatStyle = FlatStyle.System;
            if (primary)
            {
                b.Font = new Font(Font, FontStyle.Bold);
            }
            b.UseVisualStyleBackColor = true;
            return b;
        }

        // ======================= 设置读写 =======================

        private void LoadSettingsToUi()
        {
            _loading = true;
            try
            {
                _txtSource.Text = S.SourcePath ?? "";
                _txtBuilder.Text = S.Builder ?? "";
                _txtProjects.Text = S.Projects ?? "";
                _txtArchive.Text = S.ArchiveNo ?? "";
                _numTotal.Value = Math.Max(1, Math.Min(99, S.Total));
                _chkChinese.Checked = S.ChineseNumbers;
                _chkIgnoreAv.Checked = S.IgnoreAudioVisual;
                _chkShowGuides.Checked = S.ShowGuides;
                _chkPrintGuides.Checked = S.PrintGuides;
                _chkBlankLine.Checked = S.BuilderBlankLine;
                _chkArchiveBottom.Checked = S.ArchiveAtBottom;
                _chkOnlyPage.Checked = S.OnlyCurrentPage;
                _chkAutoMargin.Checked = S.AutoHardMargin;
                _volumes = new List<VolumeInfo>();
                if (S.Volumes != null)
                    foreach (VolumeInfo v in S.Volumes)
                        if (v != null && !string.IsNullOrEmpty(v.Project)) _volumes.Add(v);

                _clbProjects.Items.Clear();
                foreach (VolumeInfo v in _volumes) _clbProjects.Items.Add(v.ToString(), true);
                _chkByVolume.Enabled = _volumes.Count > 1;
                _chkByVolume.Checked = S.ByVolume && _volumes.Count > 1;
                _chkMergeScope.Checked = !S.ArchiveMergeCrossVolume;
                if (_chkByVolume.Checked) _numTotal.Value = Math.Min(99, _volumes.Count);
                _cmbMode.SelectedIndex = Math.Max(0, Math.Min(2, S.CondenseMode));

                // 打印机
                List<string> printers = PrinterUtil.PrinterNames();
                _cmbPrinter.Items.Clear();
                foreach (string p in printers) _cmbPrinter.Items.Add(p);
                string want = !string.IsNullOrEmpty(S.PrinterName) && printers.Contains(S.PrinterName)
                    ? S.PrinterName : PrinterUtil.DefaultPrinterName();
                if (_cmbPrinter.Items.Count > 0)
                    _cmbPrinter.SelectedItem = want;

                _preview.DrawGuides = S.ShowGuides;
                _lblFont.Text = string.Format("{0:0.#} pt", T.BaseFontPt);
                _chkTop.Checked = T.Circles.Count > 0 && T.Circles[0].Print;
                _chkBottom.Checked = T.Circles.Count > 0 && T.Circles[1].Print;
                _chkLeft.Checked = T.Strips.Count > 0 && T.Strips[0].Print;
                _chkRight.Checked = T.Strips.Count > 1 && T.Strips[1].Print;

                // 启动时把当前项目名摘要显示出来，免得结果区空白
                string curProj = _txtProjects.Text.Trim();
                _lblCondense.Text = curProj.Length == 0
                    ? ""
                    : ("当前项目名称：" + curProj.Replace("\r\n", " / ").Replace("\n", " / "));
            }
            finally { _loading = false; }
            LoadPapers();
        }

        private void LoadPapers()
        {
            _loading = true;
            try
            {
                string printer = _cmbPrinter.SelectedItem as string;
                _cmbPaper.Items.Clear();
                List<PaperSize> list = PrinterUtil.PapersOf(printer);
                foreach (PaperSize p in list) _cmbPaper.Items.Add(p);
                if (_cmbPaper.Items.Count == 0) return;

                string want = string.IsNullOrEmpty(S.PaperName) ? "A4" : S.PaperName;
                int idx = FindPaperIndex(want);
                if (idx < 0) idx = FindPaperIndex("A4");
                if (idx < 0)
                {
                    for (int i = 0; i < _cmbPaper.Items.Count; i++)
                    {
                        PaperSize p = (PaperSize)_cmbPaper.Items[i];
                        if (p.Kind == PaperKind.A4) { idx = i; break; }
                    }
                }
                if (idx < 0) idx = 0;
                _cmbPaper.SelectedIndex = idx;
                PaperSize sel = (PaperSize)_cmbPaper.Items[idx];
                S.PaperName = sel.PaperName;
            }
            finally { _loading = false; }
            ApplyOffsetForCurrent();
        }

        private int FindPaperIndex(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < _cmbPaper.Items.Count; i++)
            {
                PaperSize p = (PaperSize)_cmbPaper.Items[i];
                if (string.Equals(p.PaperName, name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private void OnPrinterChanged()
        {
            if (_loading) return;
            S.PrinterName = _cmbPrinter.SelectedItem as string;
            Log.Info("切换打印机: {0}", S.PrinterName);
            LoadPapers();
            SaveConfig();
            _statLeft.Text = string.Format("{0}：微调 X={1:0.0}  Y={2:0.0} mm（该打印机单独保存）",
                S.PrinterName, (double)_numOffX.Value, (double)_numOffY.Value);
            if (_tip != null)
            {
                _tip.SetToolTip(_numOffX, "微调按「打印机 + 纸张」分别保存；切换打印机时自动载入对应数值。\r\n当前：" + S.PrinterName + " / " + S.PaperName);
                _tip.SetToolTip(_numOffY, "同上：每台打印机、每种纸张各自记一套微调。");
            }
        }

        private void OnPaperChanged()
        {
            if (_loading) return;
            PaperSize ps = _cmbPaper.SelectedItem as PaperSize;
            S.PaperName = ps == null ? "" : ps.PaperName;
            Log.Info("切换纸张: {0}", S.PaperName);
            ApplyOffsetForCurrent();
            SaveConfig();
            _statLeft.Text = string.Format("{0} / {1}：微调 X={2:0.0}  Y={3:0.0} mm",
                S.PrinterName, S.PaperName, (double)_numOffX.Value, (double)_numOffY.Value);
        }

        private void ApplyOffsetForCurrent()
        {
            string printer = S.PrinterName ?? "";
            string paper = S.PaperName ?? "";
            PrinterOffset po = _cfg.FindOffset(printer, paper);
            bool seeded = false;
            if (po == null)
            {
                // 没记录过这台机器：直接按基准微调建一条，并落盘（省得每次换机器都重新填）
                po = _cfg.EnsureOffset(printer, paper);
                seeded = true;
                SaveConfig();
            }
            _loading = true;
            try
            {
                _numOffX.Value = (decimal)po.X;
                _numOffY.Value = (decimal)po.Y;
            }
            finally { _loading = false; }
            S.OffsetX = po.X;
            S.OffsetY = po.Y;
            Log.Info("载入微调: {0} / {1} = ({2:0.0}, {3:0.0}) mm{4}", printer, paper, po.X, po.Y,
                seeded ? string.Format("（新打印机，已按基准 X={0:0.0} Y={1:0.0}）", S.BaseOffsetX, S.BaseOffsetY) : "");
        }

        private void OnOffsetChanged()
        {
            if (_loading) return;
            SaveOffsets();
        }

        private void SaveOffsets()
        {
            if (_loading) return;
            string printer = S.PrinterName ?? "";
            string paper = S.PaperName ?? "";
            PrinterOffset po = _cfg.EnsureOffset(printer, paper);
            po.X = (double)_numOffX.Value;
            po.Y = (double)_numOffY.Value;
            S.OffsetX = po.X;
            S.OffsetY = po.Y;
            SaveConfig();
            _statLeft.Text = string.Format("微调已保存：{0} / {1} = X{2:0.0}  Y{3:0.0} mm",
                printer, paper, po.X, po.Y);
        }

        private void SaveConfig()
        {
            try { _cfg.Save(_cfgPath); }
            catch (Exception ex) { Log.Error("保存配置失败", ex); }
        }

        private void SaveHistory(string action)
        {
            HistoryEntry h = new HistoryEntry();
            h.Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            h.DiscNo = S.DiscNo ?? "";
            h.Builder = _txtBuilder.Text.Trim();
            h.Projects = _txtProjects.Text.Trim();
            h.ArchiveNo = _txtArchive.Text.Trim();
            h.Total = (int)_numTotal.Value;
            h.Printer = S.PrinterName;
            h.Paper = S.PaperName;
            h.Source = _txtSource.Text.Trim();
            h.Action = action;
            _cfg.History.Add(h);
            while (_cfg.History.Count > 500) _cfg.History.RemoveAt(0);
            SaveConfig();
            Log.Info("记录已保存: 盘号={0} 项目={1} 号段={2} 张数={3} 打印机={4} 动作={5}",
                h.DiscNo, h.Projects, h.ArchiveNo, h.Total, h.Printer, action);
            _statLeft.Text = "已写入日志：" + h.Time;
        }

        // ======================= 数据源 =======================

        private void BrowseSource()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择刻盘目录（含 CatalogData.js 或「建设单位 项目名」文件夹）";
                if (!string.IsNullOrEmpty(_txtSource.Text) && Directory.Exists(_txtSource.Text))
                    dlg.SelectedPath = _txtSource.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _txtSource.Text = dlg.SelectedPath;
                    S.SourcePath = dlg.SelectedPath;
                    SaveConfig();
                    ScanSource(true);
                }
            }
        }

        private void ScanSource(bool verboseResult)
        {
            string path = _txtSource.Text.Trim();
            if (path.Length == 0 || !Directory.Exists(path))
            {
                if (verboseResult) MessageBox.Show(this, "目录不存在，请先选择刻盘目录。", "扫描", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Cursor = Cursors.WaitCursor;
            try
            {
                _lastParse = DiscSourceParser.Parse(path, _chkIgnoreAv.Checked);
            }
            finally { Cursor = Cursors.Default; }

            if (_lastParse == null) return;

            // 批量刻盘任务目录：先让它选一个
            if (_lastParse.IsContainer && _lastParse.Candidates.Count > 0)
            {
                string pick = PickContainerTask(path, _lastParse.Candidates);
                if (pick != null)
                {
                    _loading = true;
                    try { _txtSource.Text = pick; }
                    finally { _loading = false; }
                    S.SourcePath = pick;
                    Log.Info("用户从批量目录选择了: {0}", pick);
                    ScanSource(verboseResult);
                }
                else
                {
                    _statLeft.Text = string.Format("这是批量目录，共 {0} 个刻盘任务，尚未选择", _lastParse.Candidates.Count);
                }
                return;
            }

            _txtBuilder.Text = _lastParse.Builder;
            _volumes = new List<VolumeInfo>(_lastParse.Volumes);
            S.Volumes = new List<VolumeInfo>(_volumes);
            _clbProjects.Items.Clear();
            foreach (VolumeInfo v in _volumes) _clbProjects.Items.Add(v.ToString(), true);
            if (_volumes.Count == 0)
            {
                foreach (string p in _lastParse.Projects) _clbProjects.Items.Add(p, true);
            }
            _txtArchive.Text = _lastParse.MergedArchiveText;
            _chkByVolume.Enabled = _volumes.Count > 1;
            DoCondense();

            StringBuilder sb = new StringBuilder();
            int volCount = _volumes.Count > 0 ? _volumes.Count : _lastParse.Projects.Count;
            sb.AppendFormat("来源：{0} · {1} 个卷组 · 号段 {2}",
                _lastParse.Origin, volCount, _lastParse.MergedArchiveText);
            if (_lastParse.MergedArchiveText != _lastParse.ArchiveNoText)
                sb.Append("（已合并连续号段）");
            if (_lastParse.Ignored.Count > 0)
                sb.AppendFormat(" · 已忽略 {0} 个目录", _lastParse.Ignored.Count);
            string info = sb.ToString();
            if (_lastParse.Warnings.Count > 0)
                info += " ⚠ " + string.Join("；", _lastParse.Warnings.ToArray());
            S.SourcePath = path;
            SaveConfig();
            _statLeft.Text = "扫描完成：" + info;
        }

        /// <summary>当前勾选的卷组（列表按卷组顺序建立）</summary>
        private List<VolumeInfo> SelectedVolumes()
        {
            List<VolumeInfo> list = new List<VolumeInfo>();
            if (_volumes.Count == 0) return list;
            for (int i = 0; i < _clbProjects.Items.Count && i < _volumes.Count; i++)
                if (_clbProjects.GetItemChecked(i)) list.Add(_volumes[i]);
            return list;
        }

        private void DoCondense()
        {
            List<VolumeInfo> sel = SelectedVolumes();
            List<string> items = new List<string>();
            List<string> nos = new List<string>();
            if (sel.Count > 0)
            {
                foreach (VolumeInfo v in sel) { items.Add(v.Project); nos.Add(v.ArchiveNo); }
            }
            else if (_volumes.Count == 0)
            {
                foreach (object o in _clbProjects.Items) items.Add(o.ToString());
            }
            if (items.Count == 0 && _volumes.Count > 0)
            {
                _lblCondense.Text = "（没有勾选任何项目，请在上面勾选要打印的项目）";
                return;
            }
            if (items.Count == 0)
            {
                _lblCondense.Text = "（没有可精简的项目名，请先扫描目录）";
                return;
            }

            string detail;
            string result = NameCondenser.Condense(items, _cmbMode.SelectedIndex, out detail);
            _txtProjects.Text = result;

            int before = nos.Count, after = 0;
            string archText = "";
            if (sel.Count > 0)
            {
                archText = S.ArchiveMergeCrossVolume
                    ? ArchiveRanges.Merge(nos)
                    : ArchiveRanges.MergeWithinVolumes(sel);
                after = archText.Length == 0 ? 0 : archText.Split('、').Length;
            }
            else
            {
                archText = _txtArchive.Text.Trim();
            }
            if (archText.Length > 0) _txtArchive.Text = archText;
            string archNote = (before > after && after > 0)
                ? string.Format("；号段 {0} 段已合并为 {1} 段", before, after) : "";

            string head = _chkByVolume.Checked
                ? string.Format("逐卷组：勾选 {0} 个项目 → 打印 {0} 张盘贴", items.Count)
                : string.Format("合并：{0} 个项目 → 1 张盘贴", items.Count);
            _lblCondense.Text = head + "\r\n结果：" + result.Replace("\n", " / ") +
                (_cmbMode.SelectedIndex == 0 || _chkByVolume.Checked ? "" : "\r\n规则：" + detail) + archNote;
            Log.Info("精简结果: {0}（{1}）{2}", result, detail, archNote);
        }

        private void OnSelectionChanged()
        {
            if (_loading) return;
            int n = SelectedVolumes().Count;
            if (_chkByVolume.Checked && n > 0)
            {
                _loading = true;
                try { _numTotal.Value = Math.Min(99, n); }
                finally { _loading = false; }
                S.Total = n;
            }
            DoCondense();
            RebuildPreview();
        }

        private void OnByVolumeChanged()
        {
            S.ByVolume = _chkByVolume.Checked;
            if (_loading) return;
            bool on = _chkByVolume.Checked;
            _cmbMode.Enabled = !on;
            _btnCondense.Enabled = !on;
            bool hasSel = SelectedVolumes().Count > 0;
            if (on && hasSel)
            {
                _loading = true;
                try { _numTotal.Value = Math.Min(99, SelectedVolumes().Count); }
                finally { _loading = false; }
                S.Total = SelectedVolumes().Count;
            }
            _numTotal.Enabled = !on;
            Log.Info("逐卷组模式: {0}", on ? "开" : "关");
            DoCondense();
            SaveConfig();
            RebuildPreview();
        }

        private string PickContainerTask(string root, List<string> candidates)
        {
            using (Form f = ContainerPick.Build(root, candidates))
            {
                f.ShowDialog(this);
                return f.Tag as string;
            }
        }

        private void RestoreProjects()
        {
            if (_lastParse == null) return;
            _clbProjects.Items.Clear();
            _volumes = new List<VolumeInfo>(_lastParse.Volumes);
            foreach (VolumeInfo v in _volumes) _clbProjects.Items.Add(v.ToString(), true);
            _txtBuilder.Text = _lastParse.Builder;
            _txtArchive.Text = _lastParse.MergedArchiveText;
            _chkByVolume.Enabled = _volumes.Count > 1;
            DoCondense();
        }

        private void ClearContent()
        {
            _loading = true;
            try
            {
                _txtBuilder.Text = "";
                _txtProjects.Text = "";
                _txtArchive.Text = "";
                _numTotal.Value = 1;
                _clbProjects.Items.Clear();
                _volumes = new List<VolumeInfo>();
                S.Volumes = new List<VolumeInfo>();
                _chkByVolume.Checked = false;
                _chkByVolume.Enabled = false;
                _lastParse = null;
                _lblCondense.Text = "";
            }
            finally { _loading = false; }
            S.Builder = ""; S.Projects = ""; S.ArchiveNo = ""; S.DiscNo = ""; S.Total = 1;
            SaveConfig();
            RebuildPreview();
        }

        // ======================= 预览 =======================

        private SlipContent BuildContent()
        {
            SlipContent c = new SlipContent();
            c.Builder = _txtBuilder.Text.Trim();
            c.Projects = _txtProjects.Text.Trim();
            c.ArchiveNo = _txtArchive.Text.Trim();
            c.DiscNo = S.DiscNo ?? "";
            c.Index = 1;
            List<VolumeInfo> sel = SelectedVolumes();
            c.ByVolume = _chkByVolume.Checked && sel.Count > 0;
            c.Total = c.ByVolume ? sel.Count : (int)_numTotal.Value;
            if (c.ByVolume)
                foreach (VolumeInfo v in sel)
                    c.Volumes.Add(new VolumeInfo(v.Project, ArchiveRanges.Merge(new string[] { v.ArchiveNo })));
            return c;
        }

        private void SyncSlipsFromUi()
        {
            if (_loading) return;
            if (T.Circles.Count > 0) T.Circles[0].Print = _chkTop.Checked;
            if (T.Circles.Count > 1) T.Circles[1].Print = _chkBottom.Checked;
            if (T.Strips.Count > 0) T.Strips[0].Print = _chkLeft.Checked;
            if (T.Strips.Count > 1) T.Strips[1].Print = _chkRight.Checked;
            Log.Debug("打印位置: 上圆={0} 下圆={1} 左方={2} 右方={3}",
                _chkTop.Checked, _chkBottom.Checked, _chkLeft.Checked, _chkRight.Checked);
            SaveConfig();
            RebuildPreview();
        }

        private void NudgeFont(double delta)
        {
            double v = T.BaseFontPt + delta;
            v = Math.Max(5.0, Math.Min(T.MaxFontPt, Math.Round(v * 2) / 2));
            T.BaseFontPt = v;
            _lblFont.Text = string.Format("{0:0.#} pt", T.BaseFontPt);
            Log.Info("基准字号调整为 {0:0.#} pt", T.BaseFontPt);
            SaveConfig();
            RebuildPreview();
        }

        private void RebuildSoon()
        {
            if (_loading) return;
            _debounce.Stop();
            _debounce.Start();
        }

        private void RebuildPreview()
        {
            try
            {
                SlipContent content = BuildContent();
                _pages = LayoutCalc.BuildPages(T, S, content);
                if (_pageIndex >= _pages.Count) _pageIndex = 0;
                _preview.Template = T;
                _preview.Pages = _pages;
                _preview.PageIndex = _pageIndex;
                _preview.DrawGuides = S.ShowGuides;
                _preview.Invalidate();
                    _lblFont.Text = string.Format("{0:0.#} pt", T.BaseFontPt);

                StringBuilder sb = new StringBuilder();
                sb.AppendFormat("{0}共 {1} 张 → {2} 页", S.ByVolume ? "逐卷组：" : "", S.Total, _pages.Count);
                foreach (PlacedCircle pc in _pages[Math.Min(_pageIndex, _pages.Count - 1)].Circles)
                    sb.AppendFormat(" · {0} {1:0.#}pt", pc.Circle.Name, pc.Layout.FontPt);
                if (!_pages[Math.Min(_pageIndex, _pages.Count - 1)].Circles.TrueForAll(delegate(PlacedCircle p) { return p.Layout.Fits; }))
                    sb.Append(" ⚠ 有内容接近圆边");
                _statLeft.Text = sb.ToString();
            }
            catch (Exception ex)
            {
                Log.Error("预览重建失败", ex);
                _statLeft.Text = "预览失败：" + ex.Message;
            }
        }

        private void GoPage(int delta)
        {
            if (_pages.Count <= 1) return;
            if (delta <= -999) _pageIndex = 0;
            else if (delta >= 999) _pageIndex = _pages.Count - 1;
            else _pageIndex = (_pageIndex + delta + _pages.Count) % _pages.Count;
            _preview.PageIndex = _pageIndex;
            _preview.Invalidate();
            RebuildPreview();
        }

        // ======================= 打印 / 导出 =======================

        private PrinterUtil.PrintRequest MakeRequest()
        {
            if (_pages == null || _pages.Count == 0) RebuildPreview();
            PrinterUtil.PrintRequest req = new PrinterUtil.PrintRequest();
            req.Template = T;
            req.Pages = _pages;
            req.Settings = S;
            req.PrinterName = S.PrinterName;
            req.PaperName = S.PaperName;
            req.OffsetX = (double)_numOffX.Value;
            req.OffsetY = (double)_numOffY.Value;
            req.AutoHardMargin = S.AutoHardMargin;
            return req;
        }

        private void DoPrint()
        {
            if (string.IsNullOrEmpty(S.PrinterName))
            {
                MessageBox.Show(this, "没有可用打印机。", "打印", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            RebuildPreview();
            if (_txtBuilder.Text.Trim().Length == 0
                && _txtProjects.Text.Trim().Length == 0
                && _txtArchive.Text.Trim().Length == 0)
            {
                if (MessageBox.Show(this, "建设单位、项目名称、档案号都是空的，打出来只会有一行张数。\r\n\r\n仍要打印吗？",
                    "内容为空", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                    return;
            }
            PrinterUtil.PrintRequest req = MakeRequest();
            req.OnlyPageIndex = (_chkOnlyPage.Checked && _pages.Count > 1) ? _pageIndex : -1;

            int pagesToPrint = req.OnlyPageIndex >= 0 ? 1 : _pages.Count;
            string msg = string.Format("将使用「{0}」打印 {1} 页（共 {2} 张标签）。\r\n\r\n确认后请把 A4 贴纸放入进纸口。",
                S.PrinterName, pagesToPrint, S.Total);
            if (MessageBox.Show(this, msg, "打印确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return;

            Cursor = Cursors.WaitCursor;
            string err;
            bool ok;
            try { ok = PrinterUtil.Print(req, out err); }
            finally { Cursor = Cursors.Default; }

            if (ok)
            {
                SaveHistory("打印");
                _statLeft.Text = string.Format("已发送到打印机：{0}（{1} 页）", S.PrinterName, pagesToPrint);
            }
            else
            {
                Log.Error("打印失败: {0}", err);
                MessageBox.Show(this, "打印失败：\r\n" + err + "\r\n\r\n详细信息见日志：" + Log.FilePath,
                    "打印", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>按实测偏差反填微调：填「内容相对贴纸向右/向下偏了多少 mm」，自动取负值作为微调。</summary>
        private void CalibrateByMeasuredOffset()
        {
            using (Form f = new Form())
            {
                f.Text = "按实测偏差校准";
                f.ClientSize = new Size(520, 260);
                f.StartPosition = FormStartPosition.CenterParent;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                try { f.Font = new Font("Microsoft YaHei", 9f); } catch { }

                Label tip = new Label();
                tip.SetBounds(14, 10, 492, 54);
                tip.ForeColor = Color.FromArgb(90, 98, 112);
                tip.Text = "把刚打出来的贴纸对着光看清：内容比贴纸整体偏了多少？\r\n"
                         + "填「向右偏 / 向下偏」的毫米数（偏左/偏上填负数），程序自动填成微调。";
                f.Controls.Add(tip);

                Label l1 = MkLabel("内容向右偏", 30, 82);
                f.Controls.Add(l1);
                NumericUpDown nx = MkNum(150, 78, 90, -30, 30, 0.1m, 1);
                nx.Value = (decimal)(-(double)_numOffX.Value);
                f.Controls.Add(nx);
                f.Controls.Add(MkLabel("mm", 246, 82));

                Label l2 = MkLabel("内容向下偏", 300, 82);
                f.Controls.Add(l2);
                NumericUpDown ny = MkNum(390, 78, 90, -30, 30, 0.1m, 1);
                ny.Value = (decimal)(-(double)_numOffY.Value);
                f.Controls.Add(ny);

                Label l3 = MkLabel("（当前：" + S.PrinterName + " / " + S.PaperName + "  微调 X="
                    + ((double)_numOffX.Value).ToString("0.0") + " Y=" + ((double)_numOffY.Value).ToString("0.0")
                    + "；点「填到微调」会覆盖这两个数）", 14, 120);
                l3.AutoSize = false;
                l3.SetBounds(14, 120, 492, 20);
                l3.ForeColor = Color.FromArgb(120, 128, 140);
                f.Controls.Add(l3);

                Label l4 = MkLabel("程序已内置基准 -3.8 / -2.9（各打印机都要的那点固定偏移）；只有这台机器还差一点时才改上面两个数。", 14, 146);
                l4.AutoSize = false;
                l4.SetBounds(14, 146, 492, 34);
                l4.ForeColor = Color.FromArgb(120, 128, 140);
                f.Controls.Add(l4);

                Button ok = MkButton("填到微调", 300, 210, 100, 30, true);
                Button cancel = MkButton("取消", 408, 210, 88, 30);
                f.Controls.Add(ok);
                f.Controls.Add(cancel);
                f.AcceptButton = ok;
                f.CancelButton = cancel;

                ok.Click += delegate
                {
                    _loading = true;
                    try
                    {
                        _numOffX.Value = -nx.Value;
                        _numOffY.Value = -ny.Value;
                    }
                    finally { _loading = false; }
                    SaveOffsets();
                    Log.Info("按实测偏差校准: 实测偏({0:0.0},{1:0.0})mm → 微调 X={2:0.0} Y={3:0.0}",
                        (double)nx.Value, (double)ny.Value, (double)_numOffX.Value, (double)_numOffY.Value);
                    _statLeft.Text = string.Format("已按实测偏差设置微调：X={0:0.0}  Y={1:0.0} mm（{2} / {3}）",
                        (double)_numOffX.Value, (double)_numOffY.Value, S.PrinterName, S.PaperName);
                    f.Close();
                };
                cancel.Click += delegate { f.Close(); };
                f.ShowDialog(this);
            }
        }

        private void OpenPrinterProperties()
        {
            if (string.IsNullOrEmpty(S.PrinterName))
            {
                MessageBox.Show(this, "没有可用打印机。", "打印机属性", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Cursor = Cursors.WaitCursor;
            string msg;
            bool ok;
            try { ok = PrinterUtil.ShowPrinterProperties(Handle, S.PrinterName, out msg); }
            finally { Cursor = Cursors.Default; }

            // 驱动可能改了纸张/方向，刷新纸张列表并按新纸重新载入微调
            LoadPapers();
            _statLeft.Text = string.Format("打印机属性（{0}）：{1}", S.PrinterName, msg);
            if (!ok && msg != "已取消")
                MessageBox.Show(this, "无法打开打印机属性：\r\n" + msg
                    + "\r\n\r\n可以先用 Windows「设备和打印机」里该打印机的「打印首选项」调整。",
                    "打印机属性", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void PrintCalibration()
        {
            if (string.IsNullOrEmpty(S.PrinterName))
            {
                MessageBox.Show(this, "没有可用打印机。", "校准", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this, "将打印一张校准页（建议用普通纸，不要用贴纸）。\r\n打印对话框若出现，请选择「实际大小 / 100%」。\r\n\r\n继续？",
                "打印校准页", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return;

            PrinterUtil.PrintRequest req = new PrinterUtil.PrintRequest();
            req.Template = T;
            req.Pages = new List<PageModel>();
            req.Settings = S;
            req.PrinterName = S.PrinterName;
            req.PaperName = S.PaperName;
            req.OffsetX = 0;
            req.OffsetY = 0;
            req.AutoHardMargin = S.AutoHardMargin;
            req.Calibration = true;
            string err;
            if (PrinterUtil.Print(req, out err))
                _statLeft.Text = "校准页已发送，请量取偏差后填入「微调 X/Y」";
            else
                MessageBox.Show(this, "校准页打印失败：" + err, "校准", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void ExportPng()
        {
            RebuildPreview();
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "PNG 图片|*.png";
                dlg.FileName = SuggestFileName() + ".png";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Cursor = Cursors.WaitCursor;
                try
                {
                    Exporter.SavePng(dlg.FileName, T, _pages, S.ShowGuides, 200);
                    _statLeft.Text = "已导出 PNG：" + dlg.FileName;
                    SaveHistory("导出PNG");
                }
                catch (Exception ex)
                {
                    Log.Error("导出 PNG 失败", ex);
                    MessageBox.Show(this, "导出失败：" + ex.Message, "导出", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { Cursor = Cursors.Default; }
            }
        }

        private void ExportPdf()
        {
            RebuildPreview();
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "PDF 文件|*.pdf";
                dlg.FileName = SuggestFileName() + ".pdf";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Cursor = Cursors.WaitCursor;
                try
                {
                    Exporter.SavePdf(dlg.FileName, T, _pages, S.ShowGuides, 300);
                    _statLeft.Text = "已导出 PDF：" + dlg.FileName;
                    SaveHistory("导出PDF");
                }
                catch (Exception ex)
                {
                    Log.Error("导出 PDF 失败", ex);
                    MessageBox.Show(this, "导出失败：" + ex.Message, "导出", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { Cursor = Cursors.Default; }
            }
        }

        private string SuggestFileName()
        {
            string p = _txtProjects.Text.Trim().Replace("\n", "").Replace("\r", "");
            if (p.Length > 40) p = p.Substring(0, 40);
            if (p.Length == 0) p = "光盘贴纸";
            foreach (char c in Path.GetInvalidFileNameChars()) p = p.Replace(c, '_');
            return p + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm");
        }

        // ======================= 调试界面 =======================

        private void OpenFolder(string path)
        {
            try
            {
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "打开目录失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ShowLogWindow()
        {
            Form f = new Form();
            f.Text = "今日日志 - " + Log.FilePath;
            f.ClientSize = new Size(980, 620);
            f.StartPosition = FormStartPosition.CenterParent;
            f.Font = new Font("Consolas", 9f);
            TextBox tb = new TextBox();
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.ScrollBars = ScrollBars.Both;
            tb.WordWrap = false;
            tb.Dock = DockStyle.Fill;
            tb.Text = Log.TailFromFile(2000);
            f.Controls.Add(tb);
            Panel bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 40;
            f.Controls.Add(bar);
            Button b1 = MkButton("刷新", 8, 6, 72, 28);
            b1.Click += delegate { tb.Text = Log.TailFromFile(2000); };
            Button b2 = MkButton("打开日志目录", 88, 6, 110, 28);
            b2.Click += delegate { OpenFolder(Log.Dir); };
            bar.Controls.Add(b1);
            bar.Controls.Add(b2);
            f.ShowDialog(this);
        }

        private void ShowDiagnostics()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== 光盘贴纸打印器 诊断信息 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
            sb.AppendLine("版本        : 1.0");
            sb.AppendLine("程序路径    : " + Application.ExecutablePath);
            sb.AppendLine("配置路径    : " + _cfgPath);
            sb.AppendLine("日志路径    : " + Log.FilePath);
            sb.AppendLine("系统        : " + Environment.OSVersion + " / .NET " + Environment.Version);
            sb.AppendLine("字体        : 请求=" + T.FontName + " 实际=" + LayoutCalc.ResolvedFontName(T.FontName));
            sb.AppendLine("基准字号    : " + T.BaseFontPt.ToString("0.0") + " pt（范围 " + T.MinFontPt.ToString("0.0") + " ~ " + T.MaxFontPt.ToString("0.0") + "）");
            sb.AppendLine();
            sb.AppendLine("--- 模板 ---");
            foreach (CircleSpec c in T.Circles)
                sb.AppendFormat("圆 {0}: 圆心({1:0.00},{2:0.00}) 直径 {3:0.0} 打印={4}\r\n", c.Name, c.CX, c.CY, c.D, c.Print);
            foreach (StripSpec s in T.Strips)
                sb.AppendFormat("方 {0}: 圆心({1:0.00},{2:0.00}) {3:0.0}×{4:0.0} 打印={5}\r\n", s.Name, s.CX, s.CY, s.W, s.H, s.Print);
            sb.AppendLine("文字块中心偏移 Y=" + T.HeaderCenterOffset.ToString("0.0") + " mm，行距系数 " + T.LineHeightFactor.ToString("0.00") + "，页码行 Y=" + T.CountLineOffset.ToString("0.0") + " mm");
            sb.AppendLine();
            sb.AppendLine("--- 打印机 ---");
            sb.AppendLine("当前: " + S.PrinterName);
            sb.AppendLine("自动补偿硬边距: " + (S.AutoHardMargin ? "开" : "关"));
            sb.AppendLine("纸张: " + S.PaperName + "   偏移: X=" + ((double)_numOffX.Value).ToString("0.0") + " Y=" + ((double)_numOffY.Value).ToString("0.0"));
            foreach (PrinterOffset po in _cfg.PrinterOffsets)
                sb.AppendFormat("  {0} / {1}: X={2:0.0} Y={3:0.0}\r\n", po.Printer, po.Paper, po.X, po.Y);
            sb.AppendLine();
            sb.AppendLine("--- 解析结果 ---");
            if (_lastParse == null)
            {
                sb.AppendLine("(尚未扫描)");
            }
            else
            {
                sb.AppendLine("根目录  : " + _lastParse.Root);
                sb.AppendLine("来源    : " + _lastParse.Origin);
                sb.AppendLine("建设单位: " + _lastParse.Builder);
                sb.AppendLine("项目名  : " + string.Join(" | ", _lastParse.Projects.ToArray()));
                sb.AppendLine("档案号  : " + _lastParse.ArchiveNoText);
                foreach (string d in _lastParse.Ignored) sb.AppendLine("忽略    : " + d);
                foreach (string w in _lastParse.Warnings) sb.AppendLine("警告    : " + w);
            }
            sb.AppendLine();
            sb.AppendLine("--- 排版结果 ---");
            sb.AppendLine("张数: " + S.Total + "，页数: " + _pages.Count);
            foreach (PageModel pm in _pages)
            {
                sb.AppendFormat("第 {0} 页:\r\n", pm.Index + 1);
                foreach (PlacedCircle pc in pm.Circles)
                {
                    sb.AppendFormat("  [{0}] 字号 {1:0.##}pt 适配={2}\r\n", pc.Circle.Name, pc.Layout.FontPt, pc.Layout.Fits);
                    foreach (TextLine ln in pc.Layout.Header) sb.AppendLine("      " + ln);
                    if (pc.Layout.CountLine != null) sb.AppendLine("      " + pc.Layout.CountLine);
                }
                foreach (PlacedStrip ps in pm.Strips)
                {
                    sb.AppendFormat("  [{0}] 字号 {1:0.##}pt\r\n", ps.Strip.Name, ps.FontPt);
                    foreach (TextLine ln in ps.Lines) sb.AppendLine("      " + ln);
                }
            }
            sb.AppendLine();
            sb.AppendLine("--- 最近日志 ---");
            sb.Append(Log.Tail(120));

            Form f = new Form();
            f.Text = "诊断信息 / 日志";
            f.ClientSize = new Size(1000, 680);
            f.StartPosition = FormStartPosition.CenterParent;
            f.Font = new Font("Consolas", 9f);
            TextBox tb = new TextBox();
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.ScrollBars = ScrollBars.Both;
            tb.WordWrap = false;
            tb.Dock = DockStyle.Fill;
            tb.Text = sb.ToString();
            f.Controls.Add(tb);
            Panel bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 40;
            f.Controls.Add(bar);
            Button b1 = MkButton("复制全部", 8, 6, 90, 28);
            b1.Click += delegate
            {
                try { Clipboard.SetText(tb.Text); MessageBox.Show(f, "已复制到剪贴板。", "提示"); }
                catch (Exception ex) { MessageBox.Show(f, ex.Message); }
            };
            Button b2 = MkButton("打开日志", 106, 6, 90, 28);
            b2.Click += delegate { OpenFolder(Log.Dir); };
            Button b3 = MkButton("重新扫描", 204, 6, 90, 28);
            b3.Click += delegate { f.Close(); ScanSource(true); };
            bar.Controls.Add(b1); bar.Controls.Add(b2); bar.Controls.Add(b3);
            f.ShowDialog(this);
        }

        private void ShowHelp()
        {
            string text =
                "使用流程\r\n" +
                "1) 顶部选择刻盘目录 → 点「扫描解析」，自动读取 CatalogData.js（或文件夹名）里的建设单位、项目名、档案号。\r\n" +
                "2) 「项目名称精简」里勾选需要合并的项目 → 选精简程度 → 点「合并精简」；结果填进「项目名称」，可再手改。\r\n" +
                "3) 「共几张」填这次刻盘的总张数：2 张以内一页；3~4 张两页；5~6 张三页……奇数时最后一个圆自动留空。\r\n" +
                "4) 预览区可切换「打印位置」（上圆/下圆/左右方条）与字号。\r\n" +
                "5) 首次使用或换纸后点「校准页…」用普通纸打印，量出偏差填到「微调 X/Y」，之后不用再调。\r\n" +
                "6) 放好贴纸 → 点「打印」。也可以用「导出 PDF…」存一份。\r\n\r\n" +
                "常见问题\r\n" +
                "· 打印偏了：先用校准页量偏移；确认打印对话框里没有勾选「适应页面/缩放」。\r\n" +
                "· 字号太大压到圆边：程序会自动缩小字号（最小 6.5pt），仍不够就精简项目名。\r\n" +
                "· 排错：菜单「工具」→「诊断信息…」可看到解析结果、每行坐标与字号，并复制全部内容。\r\n" +
                "· 日志位置：" + Log.Dir + "\r\n" +
                "· 配置文件：" + _cfgPath;
            Form f = new Form();
            f.Text = "使用说明";
            f.ClientSize = new Size(760, 520);
            f.StartPosition = FormStartPosition.CenterParent;
            TextBox tb = new TextBox();
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.ScrollBars = ScrollBars.Vertical;
            tb.Dock = DockStyle.Fill;
            tb.Font = new Font("Microsoft YaHei", 9.5f);
            tb.Text = text;
            f.Controls.Add(tb);
            f.ShowDialog(this);
        }

        private void ShowAbout()
        {
            MessageBox.Show(this,
                "光盘贴纸打印器 diskLabel v1.0\r\n\r\n" +
                "A4 光盘贴纸（2 × ⌀118mm 圆 + 2 条 26×81mm）排版与打印工具。\r\n" +
                "绝对毫米坐标排版，自带校准页、日志与诊断信息。\r\n\r\n" +
                "面向档案刻盘场景：读取 CatalogData.js / 文件夹名自动填写，多项目名自动精简。",
                "关于", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>调试：按指定缩放/平移显示预览</summary>
        public void DebugSetPreview(bool oneToOne, float userZoom, float panX, float panY)
        {
            _preview.SetView(oneToOne ? PreviewZoom.OneToOne : PreviewZoom.Fit, userZoom, panX, panY);
            _preview.Invalidate();
        }

        private void ShowTemplateSettings()
        {
            using (SettingsForm dlg = new SettingsForm(T))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _cfg.Template = dlg.Result;
                SaveConfig();
                LoadSettingsToUi();
                RebuildPreview();
                _statLeft.Text = string.Format("版式已更新：中心孔 ⌀{0:0.0} mm，安全边距 {1:0.0} mm",
                    T.HubHoleD, T.SafeMargin);
            }
        }

        private void ResetTemplate()
        {
            if (MessageBox.Show(this, "把模板坐标恢复为出厂值（⌀118 圆 / 26×81 方条）？", "重置模板",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _cfg.Template = TemplateConfig.CreateDefault();
            Log.Info("模板坐标已重置为默认值");
            SaveConfig();
            LoadSettingsToUi();
            RebuildPreview();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            S.Builder = _txtBuilder.Text;
            S.Projects = _txtProjects.Text;
            S.ArchiveNo = _txtArchive.Text;
            S.Total = (int)_numTotal.Value;
            S.ShowGuides = _chkShowGuides.Checked;
            S.PrintGuides = _chkPrintGuides.Checked;
            S.BuilderBlankLine = _chkBlankLine.Checked;
            S.ArchiveAtBottom = _chkArchiveBottom.Checked;
            S.ChineseNumbers = _chkChinese.Checked;
            S.IgnoreAudioVisual = _chkIgnoreAv.Checked;
            S.OnlyCurrentPage = _chkOnlyPage.Checked;
            if (WindowState == FormWindowState.Normal)
            {
                S.WindowWidth = ClientSize.Width;
                S.WindowHeight = ClientSize.Height;
            }
            S.WindowMaximized = (WindowState == FormWindowState.Maximized);
            SaveConfig();
            Log.Info("程序退出（窗口 {0}x{1}，最大化={2}）", S.WindowWidth, S.WindowHeight, S.WindowMaximized);
            base.OnFormClosing(e);
        }
    }
}








