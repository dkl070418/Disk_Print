using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DiskLabel
{
    /// <summary>版式设置：圆心/直径、方条、文字块、中心孔禁区、字号范围。</summary>
    public class SettingsForm : Form
    {
        public TemplateConfig Result { get; private set; }
        private readonly TemplateConfig _t;

        private NumericUpDown _topX, _topY, _topD;
        private NumericUpDown _botX, _botY, _botD;
        private NumericUpDown _lX, _lY, _lW, _lH;
        private NumericUpDown _rX, _rY, _rW, _rH;
        private NumericUpDown _hub, _hubRing, _safe, _lineFactor, _blockY, _countY;
        private NumericUpDown _basePt, _minPt, _maxPt;

        public SettingsForm(TemplateConfig template)
        {
            _t = Clone(template);
            Result = _t;

            Text = "版式设置 - 贴纸几何与文字位置（单位 mm）";
            ClientSize = new Size(720, 596);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            try { Font = new Font("Microsoft YaHei", 9f); } catch { }
            AppIcon.Apply(this);

            GroupBox gbTop = MakeGroup("上圆", 12, 10, 340, 120);
            _topX = AddNum(gbTop, "圆心 X", 12, 28, template.Circles[0].CX, 0, 210, 2, 0.05m);
            _topY = AddNum(gbTop, "圆心 Y", 12, 56, template.Circles[0].CY, 0, 297, 2, 0.05m);
            _topD = AddNum(gbTop, "直径", 12, 84, template.Circles[0].D, 40, 200, 2, 0.1m);

            GroupBox gbBot = MakeGroup("下圆", 366, 10, 340, 120);
            _botX = AddNum(gbBot, "圆心 X", 12, 28, template.Circles[1].CX, 0, 210, 2, 0.05m);
            _botY = AddNum(gbBot, "圆心 Y", 12, 56, template.Circles[1].CY, 0, 297, 2, 0.05m);
            _botD = AddNum(gbBot, "直径", 12, 84, template.Circles[1].D, 40, 200, 2, 0.1m);

            GroupBox gbLeft = MakeGroup("左方条", 12, 138, 340, 140);
            _lX = AddNum(gbLeft, "中心 X", 12, 26, template.Strips[0].CX, 0, 210, 2, 0.05m);
            _lY = AddNum(gbLeft, "中心 Y", 12, 54, template.Strips[0].CY, 0, 297, 2, 0.05m);
            _lW = AddNum(gbLeft, "宽", 12, 82, template.Strips[0].W, 5, 120, 2, 0.1m);
            _lH = AddNum(gbLeft, "高", 12, 110, template.Strips[0].H, 5, 200, 2, 0.1m);

            GroupBox gbRight = MakeGroup("右方条", 366, 138, 340, 140);
            _rX = AddNum(gbRight, "中心 X", 12, 26, template.Strips[1].CX, 0, 210, 2, 0.05m);
            _rY = AddNum(gbRight, "中心 Y", 12, 54, template.Strips[1].CY, 0, 297, 2, 0.05m);
            _rW = AddNum(gbRight, "宽", 12, 82, template.Strips[1].W, 5, 120, 2, 0.1m);
            _rH = AddNum(gbRight, "高", 12, 110, template.Strips[1].H, 5, 200, 2, 0.1m);

            GroupBox gbText = MakeGroup("文字", 12, 286, 694, 226);
            _hub = AddNum(gbText, "中心孔直径（0=没有孔）", 12, 26, template.HubHoleD, 0, 90, 2, 0.5m);
            _hubRing = AddNum(gbText, "中心内圈直径（0=没有）", 12, 54, template.HubRingD, 0, 100, 2, 0.5m);
            _safe = AddNum(gbText, "距圆边安全边距", 12, 82, template.SafeMargin, 0, 20, 2, 0.5m);
            _lineFactor = AddNum(gbText, "行距系数", 12, 110, template.LineHeightFactor, 1.0, 2.0, 2, 0.02m);
            _blockY = AddNum(gbText, "文字块中心 Y（负=偏上）", 12, 138, template.HeaderCenterOffset, -80, 20, 2, 0.5m);
            _countY = AddNum(gbText, "页码行 Y", 12, 166, template.CountLineOffset, -60, 70, 2, 0.5m);

            _basePt = AddNum(gbText, "基准字号 pt", 400, 26, template.BaseFontPt, 5, 30, 2, 0.5m);
            _minPt = AddNum(gbText, "最小字号 pt", 400, 54, template.MinFontPt, 4, 20, 2, 0.5m);
            _maxPt = AddNum(gbText, "最大字号 pt", 400, 82, template.MaxFontPt, 6, 30, 2, 0.5m);

            Label tip = new Label();
            tip.SetBounds(400, 112, 282, 104);
            tip.ForeColor = Color.FromArgb(120, 128, 140);
            tip.Text = "盘片中心有两圈：内孔（⌀15 左右的穿孔）+\n内圈（⌀45 左右的压线/透明区）。\n两个都填上，文字会避到两圈之外，\n预览与校准页也会画出这两圈。\n改完点确定，预览立即更新。";
            gbText.Controls.Add(tip);

            Button btnReset = new Button();
            btnReset.Text = "恢复默认";
            btnReset.SetBounds(12, 532, 96, 30);
            btnReset.Click += delegate { LoadFrom(TemplateConfig.CreateDefault()); };
            Controls.Add(btnReset);

            Button btnOk = new Button();
            btnOk.Text = "确定";
            btnOk.SetBounds(500, 532, 96, 30);
            btnOk.Click += delegate { Apply(); DialogResult = DialogResult.OK; Close(); };
            Controls.Add(btnOk);

            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.SetBounds(608, 532, 96, 30);
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnCancel);
            CancelButton = btnCancel;
            AcceptButton = btnOk;

            Label foot = new Label();
            foot.SetBounds(120, 536, 360, 24);
            foot.ForeColor = Color.FromArgb(120, 128, 140);
            foot.Text = "页面固定 A4（210×297 mm），坐标原点在纸张左上角";
            Controls.Add(foot);
        }

        private GroupBox MakeGroup(string title, int x, int y, int w, int h)
        {
            GroupBox gb = new GroupBox();
            gb.Text = title;
            gb.SetBounds(x, y, w, h);
            Controls.Add(gb);
            return gb;
        }

        private NumericUpDown AddNum(GroupBox gb, string label, int x, int y, double value,
            double min, double max, int decimals, decimal step)
        {
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.SetBounds(x, y + 3, 10, 20);
            gb.Controls.Add(l);

            NumericUpDown n = new NumericUpDown();
            n.SetBounds(x + 160, y, 84, 24);
            n.Minimum = (decimal)min;
            n.Maximum = (decimal)max;
            n.DecimalPlaces = decimals;
            n.Increment = step;
            n.Value = (decimal)Math.Max(min, Math.Min(max, value));
            n.TextAlign = HorizontalAlignment.Right;
            gb.Controls.Add(n);
            return n;
        }

        private void LoadFrom(TemplateConfig t)
        {
            _topX.Value = (decimal)t.Circles[0].CX; _topY.Value = (decimal)t.Circles[0].CY; _topD.Value = (decimal)t.Circles[0].D;
            _botX.Value = (decimal)t.Circles[1].CX; _botY.Value = (decimal)t.Circles[1].CY; _botD.Value = (decimal)t.Circles[1].D;
            _lX.Value = (decimal)t.Strips[0].CX; _lY.Value = (decimal)t.Strips[0].CY;
            _lW.Value = (decimal)t.Strips[0].W; _lH.Value = (decimal)t.Strips[0].H;
            _rX.Value = (decimal)t.Strips[1].CX; _rY.Value = (decimal)t.Strips[1].CY;
            _rW.Value = (decimal)t.Strips[1].W; _rH.Value = (decimal)t.Strips[1].H;
            _hub.Value = (decimal)t.HubHoleD;
            _hubRing.Value = (decimal)t.HubRingD;
            _safe.Value = (decimal)t.SafeMargin;
            _lineFactor.Value = (decimal)t.LineHeightFactor;
            _blockY.Value = (decimal)t.HeaderCenterOffset;
            _countY.Value = (decimal)t.CountLineOffset;
            _basePt.Value = (decimal)t.BaseFontPt;
            _minPt.Value = (decimal)t.MinFontPt;
            _maxPt.Value = (decimal)t.MaxFontPt;
        }

        private void Apply()
        {
            _t.Circles[0].CX = (double)_topX.Value; _t.Circles[0].CY = (double)_topY.Value; _t.Circles[0].D = (double)_topD.Value;
            _t.Circles[1].CX = (double)_botX.Value; _t.Circles[1].CY = (double)_botY.Value; _t.Circles[1].D = (double)_botD.Value;
            _t.Strips[0].CX = (double)_lX.Value; _t.Strips[0].CY = (double)_lY.Value;
            _t.Strips[0].W = (double)_lW.Value; _t.Strips[0].H = (double)_lH.Value;
            _t.Strips[1].CX = (double)_rX.Value; _t.Strips[1].CY = (double)_rY.Value;
            _t.Strips[1].W = (double)_rW.Value; _t.Strips[1].H = (double)_rH.Value;
            _t.HubHoleD = (double)_hub.Value;
            _t.HubRingD = (double)_hubRing.Value;
            _t.SafeMargin = (double)_safe.Value;
            _t.LineHeightFactor = (double)_lineFactor.Value;
            _t.HeaderCenterOffset = (double)_blockY.Value;
            _t.CountLineOffset = (double)_countY.Value;
            _t.BaseFontPt = (double)_basePt.Value;
            _t.MinFontPt = (double)_minPt.Value;
            _t.MaxFontPt = (double)_maxPt.Value;
            _t.Repair();
            Log.Info("版式设置已应用: 上圆({0:0.00},{1:0.00})⌀{2:0.0} 下圆({3:0.00},{4:0.00})⌀{5:0.0} 中心孔⌀{6:0.0} 内圈⌀{14:0.0} 安全距{7:0.0} 行距{8:0.00} 文字块Y{9:0.0} 页码Y{10:0.0} 字号{11:0.0}/{12:0.0}/{13:0.0}",
                _t.Circles[0].CX, _t.Circles[0].CY, _t.Circles[0].D,
                _t.Circles[1].CX, _t.Circles[1].CY, _t.Circles[1].D,
                _t.HubHoleD, _t.SafeMargin, _t.LineHeightFactor,
                _t.HeaderCenterOffset, _t.CountLineOffset,
                _t.BaseFontPt, _t.MinFontPt, _t.MaxFontPt, _t.HubRingD);
        }

        public static TemplateConfig Clone(TemplateConfig t)
        {
            TemplateConfig n = new TemplateConfig();
            n.PageWidth = t.PageWidth;
            n.PageHeight = t.PageHeight;
            n.FontName = t.FontName;
            n.BaseFontPt = t.BaseFontPt;
            n.MinFontPt = t.MinFontPt;
            n.MaxFontPt = t.MaxFontPt;
            n.HeaderCenterOffset = t.HeaderCenterOffset;
            n.LineHeightFactor = t.LineHeightFactor;
            n.CountLineOffset = t.CountLineOffset;
            n.SafeMargin = t.SafeMargin;
            n.HubHoleD = t.HubHoleD;
            n.HubRingD = t.HubRingD;
            n.Circles = new List<CircleSpec>();
            foreach (CircleSpec c in t.Circles) n.Circles.Add(c.Clone());
            n.Strips = new List<StripSpec>();
            foreach (StripSpec s in t.Strips) n.Strips.Add(s.Clone());
            n.Repair();
            return n;
        }
    }
}

