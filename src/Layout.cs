using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;

namespace DiskLabel
{
    public class SlipContent
    {
        public string Builder { get; set; }
        public string Projects { get; set; }
        public string ArchiveNo { get; set; }
        public string DiscNo { get; set; }
        public int Index { get; set; }
        public int Total { get; set; }
        /// <summary>逐卷组模式：每个卷组一张盘贴</summary>
        public bool ByVolume { get; set; }
        /// <summary>参与打印的卷组（逐卷组模式下每张盘一个）</summary>
        public List<VolumeInfo> Volumes { get; set; }

        public SlipContent()
        {
            Builder = "";
            Projects = "";
            ArchiveNo = "";
            DiscNo = "";
            Index = 1;
            Total = 1;
            ByVolume = false;
            Volumes = new List<VolumeInfo>();
        }

        public SlipContent CopyWith(int index, int total)
        {
            SlipContent c = new SlipContent();
            c.Builder = Builder;
            c.Projects = Projects;
            c.ArchiveNo = ArchiveNo;
            c.DiscNo = DiscNo;
            c.Index = index;
            c.Total = total;
            return c;
        }

        /// <summary>用于日志/冲突检测的特征串</summary>
        public string Signature
        {
            get { return Builder + "|" + Projects + "|" + ArchiveNo; }
        }
    }

    public class TextLine
    {
        public string Text { get; set; }
        public double Width { get; set; }
        public double CenterY { get; set; }
        public double FontPt { get; set; }

        public override string ToString()
        {
            return string.Format("y={0:0.00}mm w={1:0.00}mm font={2:0.##}pt \"{3}\"",
                CenterY, Width, FontPt, Text);
        }
    }

    public class SlipLayout
    {
        public CircleSpec Circle { get; set; }
        public double FontPt { get; set; }
        public List<TextLine> Header { get; set; }
        public TextLine CountLine { get; set; }
        /// <summary>下置的档案号行（ArchiveAtBottom 时才有）</summary>
        public List<TextLine> Footer { get; set; }
        public bool Fits { get; set; }
        public string Note { get; set; }

        public SlipLayout()
        {
            Header = new List<TextLine>();
            Footer = new List<TextLine>();
            Fits = true;
            Note = "";
        }
    }

    public class PlacedCircle
    {
        public CircleSpec Circle { get; set; }
        public SlipContent Content { get; set; }
        public SlipLayout Layout { get; set; }
    }

    public class PlacedStrip
    {
        public StripSpec Strip { get; set; }
        public SlipContent Content { get; set; }
        public List<TextLine> Lines { get; set; }
        public double FontPt { get; set; }
        public PlacedStrip() { Lines = new List<TextLine>(); }
    }

    public class PageModel
    {
        public int Index { get; set; }
        public int PageCount { get; set; }
        public List<PlacedCircle> Circles { get; set; }
        public List<PlacedStrip> Strips { get; set; }
        public PageModel()
        {
            Circles = new List<PlacedCircle>();
            Strips = new List<PlacedStrip>();
        }
    }

    public static class LayoutCalc
    {
        private static readonly Dictionary<string, Font> _fontCache = new Dictionary<string, Font>();
        private static readonly object _fontLock = new object();
        private static Graphics _measure;
        private static string _fontResolved;

        private const double PxToMm = 25.4 / 96.0;

        public static Graphics MeasureGraphics
        {
            get
            {
                if (_measure == null)
                {
                    Bitmap bmp = new Bitmap(1, 1);
                    _measure = Graphics.FromImage(bmp);
                    _measure.TextRenderingHint = TextRenderingHint.AntiAlias;
                }
                return _measure;
            }
        }

        public static string ResolvedFontName(string wanted)
        {
            if (_fontResolved != null) return _fontResolved;
            string w = string.IsNullOrEmpty(wanted) ? "宋体" : wanted;
            bool found = false;
            try
            {
                using (InstalledFontCollection col = new InstalledFontCollection())
                {
                    foreach (FontFamily ff in col.Families)
                    {
                        if (string.Equals(ff.Name, w, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("枚举字体失败: {0}", ex.Message); }

            if (found) { _fontResolved = w; }
            else
            {
                string[] fallbacks = new string[] { "宋体", "SimSun", "新宋体", "NSimSun", "Microsoft YaHei" };
                foreach (string f in fallbacks)
                {
                    try
                    {
                        using (Font t = new Font(f, 12f))
                        {
                            if (string.Equals(t.FontFamily.Name, f, StringComparison.OrdinalIgnoreCase))
                            { _fontResolved = f; break; }
                        }
                    }
                    catch { }
                }
                if (_fontResolved == null) _fontResolved = "Microsoft Sans Serif";
                Log.Warn("字体「{0}」不可用，改用「{1}」", w, _fontResolved);
            }
            Log.Info("排版字体: {0}", _fontResolved);
            return _fontResolved;
        }

        public static Font GetFont(string name, float pt)
        {
            string resolved = ResolvedFontName(name);
            string key = resolved + "|" + pt.ToString("0.0#");
            lock (_fontLock)
            {
                Font f;
                if (_fontCache.TryGetValue(key, out f)) return f;
                f = new Font(resolved, pt, FontStyle.Regular, GraphicsUnit.Point);
                _fontCache[key] = f;
                return f;
            }
        }

        /// <summary>按像素字号取字体（用于绘制：避免点字号 + 缩放变换被重复放大）</summary>
        public static Font GetFontPx(string name, float px)
        {
            string resolved = ResolvedFontName(name);
            float rounded = (float)Math.Round(px * 10.0) / 10f;
            if (rounded < 1f) rounded = 1f;
            string key = resolved + "|px" + rounded.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            lock (_fontLock)
            {
                Font f;
                if (_fontCache.TryGetValue(key, out f)) return f;
                f = new Font(resolved, rounded, FontStyle.Regular, GraphicsUnit.Pixel);
                _fontCache[key] = f;
                return f;
            }
        }

        public static double MeasureMm(string text, Font f)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            try
            {
                SizeF s = MeasureGraphics.MeasureString(text, f, new PointF(0, 0), StringFormat.GenericTypographic);
                return s.Width * PxToMm;
            }
            catch (Exception ex)
            {
                Log.Warn("测量文字失败: {0}", ex.Message);
                return text.Length * f.Size * 25.4 / 72.0;
            }
        }

        private static double ChordHalf(double r, double y)
        {
            double v = r * r - y * y;
            return v <= 0 ? 0 : Math.Sqrt(v);
        }

        /// <summary>按宽度断行，优先在「、，）」等位置断开</summary>
        public static List<string> WrapText(string text, double maxWidthMm, Font f)
        {
            List<string> outp = new List<string>();
            if (string.IsNullOrEmpty(text)) return outp;
            if (MeasureMm(text, f) <= maxWidthMm) { outp.Add(text); return outp; }

            StringBuilderProxy sb = new StringBuilderProxy();
            string breaks = "、，,；;)）」》 ";
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                string trial = sb.Value + c;
                if (MeasureMm(trial, f) > maxWidthMm && sb.Length > 0)
                {
                    // 回头找可断点
                    int cut = -1;
                    for (int k = sb.Length - 1; k >= Math.Max(0, sb.Length / 3); k--)
                    {
                        if (breaks.IndexOf(sb[k]) >= 0) { cut = k; break; }
                    }
                    if (cut >= 0)
                    {
                        string head = sb.Substring(0, cut + 1);
                        string tail = sb.Substring(cut + 1) + c;
                        outp.Add(head);
                        sb.Clear();
                        sb.Append(tail);
                    }
                    else
                    {
                        // 行首禁则：顿号/逗号这类标点不能出现在行首，宁可让它挂在上一行末尾
                        bool lead = (breaks.IndexOf(c) >= 0 && c != ' ');
                        if (lead && MeasureMm(sb.Value + c, f) <= maxWidthMm * 1.08)
                        {
                            outp.Add(sb.Value + c);
                            sb.Clear();
                        }
                        else
                        {
                            outp.Add(sb.Value);
                            sb.Clear();
                            sb.Append(c);
                        }
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            if (sb.Length > 0) outp.Add(sb.Value);
            return outp;
        }

        public static string ArchiveLine(string archiveNo)
        {
            string a = (archiveNo == null ? "" : archiveNo.Trim());
            if (a.Length == 0) return "";
            if (a.IndexOf("档案号", StringComparison.Ordinal) >= 0) return a;
            return "（档案号：" + a + "）";
        }

        /// <summary>按给定字号试排一次；只有同时满足圆边弦长、中心孔禁区、（下置时的）档案号不重叠才算排下</summary>
        private static bool TryFitAt(TemplateConfig t, double R, double safe, double hubKeep,
            List<string> paras, double pt, double limitStart, double footTop, bool archiveAtBottom,
            out List<TextLine> lines)
        {
            Font f = GetFont(t.FontName, (float)pt);
            double pitch = pt * 25.4 / 72.0 * t.LineHeightFactor;
            double limit = limitStart;
            lines = null;

            for (int iter = 0; iter < 4; iter++)
            {
                List<string> wrapped = new List<string>();
                foreach (string p in paras)
                {
                    if (p.Length == 0) { wrapped.Add(""); continue; }
                    wrapped.AddRange(WrapText(p, limit, f));
                }
                if (wrapped.Count == 0) wrapped.Add("");
                int n = wrapped.Count;
                if (n > 10) return false;

                double h = n * pitch;
                double bandTop = -(R - safe);
                double bandBottom = hubKeep > 0 ? -hubKeep : (R - safe);
                double minCenter = bandTop + h / 2.0;
                double maxCenter = bandBottom - h / 2.0;
                if (minCenter > maxCenter) return false;

                double centerY = Math.Max(minCenter, Math.Min(maxCenter, t.HeaderCenterOffset));
                double top = centerY - h / 2.0;

                bool ok = true;
                double tightest = double.MaxValue;
                List<TextLine> list = new List<TextLine>();
                for (int i = 0; i < n; i++)
                {
                    double cy = top + (i + 0.5) * pitch;
                    double chord = ChordHalf(R, cy) - safe;
                    double w = MeasureMm(wrapped[i], f);
                    if (w > chord * 2.0) ok = false;
                    if (Math.Abs(cy) + pitch / 2.0 > R - safe) ok = false;
                    if (hubKeep > 0 && !(cy - pitch / 2.0 > hubKeep || cy + pitch / 2.0 < -hubKeep)) ok = false;
                    if (archiveAtBottom && footTop > 0 && cy > footTop - 1.0) ok = false;
                    if (chord * 2.0 < tightest) tightest = chord * 2.0;

                    TextLine ln = new TextLine();
                    ln.Text = wrapped[i];
                    ln.Width = w;
                    ln.CenterY = cy;
                    ln.FontPt = pt;
                    list.Add(ln);
                }
                if (ok) { lines = list; return true; }

                double newLimit = Math.Min(limit, tightest) - 0.6;
                if (newLimit > limit - 0.5 || newLimit < 12.0) return false;
                limit = newLimit;
            }
            return false;
        }

        public static SlipLayout BuildCircleLayout(TemplateConfig t, CircleSpec c, SlipContent sc, bool chineseNumbers,
            bool allowBlankLine, bool archiveAtBottom)
        {
            SlipLayout L = new SlipLayout();
            L.Circle = c;
            double R = c.D / 2.0;
            double safe = Math.Max(0, t.SafeMargin);

            string builder = (sc.Builder == null ? "" : sc.Builder.Trim());
            List<string> projLines = new List<string>();
            string[] projParts = (sc.Projects == null ? "" : sc.Projects.Replace("\r\n", "\n")).Split('\n');
            foreach (string p in projParts) if (p.Trim().Length > 0) projLines.Add(p.Trim());
            string arch = ArchiveLine(sc.ArchiveNo);

            double basePt = Math.Min(t.BaseFontPt, t.MaxFontPt);
            double minPt = Math.Min(t.MinFontPt, basePt);

            double hubD = Math.Max(t.HubHoleD, t.HubRingD);
            double hubR = hubD > 0 ? hubD / 2.0 : 0.0;
            double hubKeep = hubR > 0 ? hubR + safe * 0.6 : 0.0;

            // ---- 档案号下置：先排下方那块（排不下就退回上方）----
            if (archiveAtBottom && arch.Length > 0)
            {
                L.Footer = LayoutFooter(t, R, safe, basePt, minPt, t.CountLineOffset - 1.0, arch);
                if (L.Footer.Count == 0)
                {
                    Log.Warn("圆「{0}」档案号下排放不下，已退回放在项目名称下方", c.Name);
                    archiveAtBottom = false;
                }
            }
            else
            {
                archiveAtBottom = false;
            }

            // ---- 上半段内容与变体（带空行 / 不带空行）----
            List<string> headParas = new List<string>();
            if (builder.Length > 0) headParas.Add(builder);
            headParas.AddRange(projLines);
            if (!archiveAtBottom && arch.Length > 0) headParas.Add(arch);

            List<List<string>> variants = new List<List<string>>();
            if (allowBlankLine && headParas.Count >= 2)
            {
                List<string> withGap = new List<string>();
                withGap.Add(headParas[0]);
                withGap.Add("");
                for (int i = 1; i < headParas.Count; i++) withGap.Add(headParas[i]);
                variants.Add(withGap);
            }
            variants.Add(headParas);

            List<TextLine> bestLines = null;
            double bestPt = 0;
            bool bestFits = false;
            bool bestIgnoredHub = false;

            // 档案号下置时，上半段文字不能压到下方那块
            double footTop = (archiveAtBottom && L.Footer.Count > 0)
                ? L.Footer[L.Footer.Count - 1].CenterY : 0;

            for (int vi = 0; vi < variants.Count; vi++)
            {
                List<string> paras = variants[vi];
                bool blankVariant = (variants.Count > 1 && vi == 0);
                double from = basePt;
                double to = blankVariant ? basePt : minPt;   // 空行版先按基准字号试

                for (double pt = from; pt >= to - 1e-9; pt -= 0.5)
                {
                    List<TextLine> lines;
                    if (TryFitAt(t, R, safe, hubKeep, paras, pt, c.D * 0.94, footTop, archiveAtBottom, out lines))
                    {
                        if (bestLines == null || pt > bestPt)
                        {
                            bestLines = lines; bestPt = pt; bestFits = true; bestIgnoredHub = false;
                        }
                        break;
                    }
                }
            }

            // 空行这件事不该白丢：字号降下来后若还能空一行，就补上（用户要的是"单位与项目名分开"）
            if (allowBlankLine && variants.Count > 1 && bestFits && bestLines != null && !bestIgnoredHub
                && !bestLines.Exists(delegate(TextLine x) { return x.Text.Length == 0; }))
            {
                List<TextLine> gapLines;
                if (TryFitAt(t, R, safe, hubKeep, variants[0], bestPt, c.D * 0.94, footTop, archiveAtBottom, out gapLines))
                {
                    bestLines = gapLines;
                    Log.Debug("圆「{0}」：{1:0.##}pt 下仍能空一行，已补上建设单位与项目名之间的空行", c.Name, bestPt);
                }
                else
                {
                    Log.Debug("圆「{0}」：{1:0.##}pt 时空行版放不下，保持紧凑排法", c.Name, bestPt);
                }
            }

            // 连“避开中心孔”都放不下 → 退回只受圆边约束的最大字号，并提示改用逐卷组
            if (!bestFits)
            {
                Log.Warn("圆「{0}」内容较多，无法同时避开中心孔，改按圆边最大字号排版", c.Name);
                List<string> paras = variants[variants.Count - 1];
                for (double pt = basePt; pt >= minPt - 1e-9; pt -= 0.5)
                {
                    Font f = GetFont(t.FontName, (float)pt);
                    double pitch = pt * 25.4 / 72.0 * t.LineHeightFactor;
                    double limit = c.D * 0.94;
                    List<TextLine> lines = null;
                    bool ok = false;

                    for (int iter = 0; iter < 4; iter++)
                    {
                        List<string> wrapped = new List<string>();
                        foreach (string p in paras)
                        {
                            if (p.Length == 0) { wrapped.Add(""); continue; }
                            wrapped.AddRange(WrapText(p, limit, f));
                        }
                        if (wrapped.Count == 0) wrapped.Add("");
                        int n = wrapped.Count;
                        if (n > 14) break;

                        double h = n * pitch;
                        double top = t.HeaderCenterOffset - h / 2.0;
                        ok = true;
                        double tightest = double.MaxValue;
                        lines = new List<TextLine>();
                        for (int i = 0; i < n; i++)
                        {
                            double cy = top + (i + 0.5) * pitch;
                            double chord = ChordHalf(R, cy) - safe;
                            double w = MeasureMm(wrapped[i], f);
                            if (w > chord * 2.0) ok = false;
                            if (Math.Abs(cy) + pitch / 2.0 > R - safe) ok = false;
                            if (chord * 2.0 < tightest) tightest = chord * 2.0;
                            TextLine ln = new TextLine();
                            ln.Text = wrapped[i]; ln.Width = w; ln.CenterY = cy; ln.FontPt = pt;
                            lines.Add(ln);
                        }
                        if (ok) break;

                        double newLimit = Math.Min(limit, tightest) - 0.6;
                        if (newLimit > limit - 0.5 || newLimit < 12.0) break;
                        limit = newLimit;
                    }

                    if (ok)
                    {
                        bestLines = lines; bestPt = pt; bestIgnoredHub = true;
                        break;
                    }
                }
            }

            if (bestLines == null)
            {
                Font f = GetFont(t.FontName, (float)minPt);
                double pitch = minPt * 25.4 / 72.0 * t.LineHeightFactor;
                List<TextLine> lines = new List<TextLine>();
                for (int i = 0; i < headParas.Count; i++)
                {
                    TextLine ln = new TextLine();
                    ln.Text = headParas[i];
                    ln.Width = MeasureMm(headParas[i], f);
                    ln.CenterY = t.HeaderCenterOffset - (headParas.Count - 1 - i) * pitch;
                    ln.FontPt = minPt;
                    lines.Add(ln);
                }
                bestLines = lines; bestPt = minPt;
            }

            L.Header = bestLines;
            L.FontPt = bestPt;
            L.Fits = bestFits;
            if (bestIgnoredHub)
                L.Note = "内容较多，文字压到了中心孔区域；建议改用「每个卷组单独一张盘」或精简项目名";
            else if (!bestFits)
                L.Note = "内容较长，字号已缩到最小，仍可能贴近圆边";

            if (!L.Fits)
                Log.Warn("圆「{0}」排版未完全适配：{1} 行 / {2:0.##}pt（{3}）",
                    c.Name, L.Header.Count, L.FontPt, bestIgnoredHub ? "压到中心孔" : "贴近圆边");

            // ---- 页码行 ----
            string countText = Util.CountLine(sc.Index, sc.Total, chineseNumbers);
            TextLine cl = null;
            for (double pt = basePt; pt >= Math.Min(6.0, minPt) - 1e-9; pt -= 0.5)
            {
                Font f = GetFont(t.FontName, (float)pt);
                double w = MeasureMm(countText, f);
                double chord = ChordHalf(R, t.CountLineOffset) - safe;
                if (w <= chord * 2.0)
                {
                    cl = new TextLine();
                    cl.Text = countText; cl.Width = w; cl.FontPt = pt; cl.CenterY = t.CountLineOffset;
                    break;
                }
            }
            if (cl == null)
            {
                Font f = GetFont(t.FontName, (float)Math.Min(6.0, minPt));
                cl = new TextLine();
                cl.Text = countText; cl.Width = MeasureMm(countText, f);
                cl.FontPt = Math.Min(6.0, minPt); cl.CenterY = t.CountLineOffset;
            }
            L.CountLine = cl;

            Log.Debug("圆「{0}」排版: 字号 {1:0.##}pt, {2} 行（空行={3}，档案号下置={4}, 适配={5}），页码行 {6}",
                c.Name, L.FontPt, L.Header.Count,
                L.Header.Exists(delegate(TextLine x) { return x.Text.Length == 0; }),
                archiveAtBottom, L.Fits, cl);
            foreach (TextLine ln in L.Header) Log.Debug("   {0}", ln);
            foreach (TextLine ln in L.Footer) Log.Debug("   [下置] {0}", ln);
            return L;
        }

        /// <summary>档案号下置：排在页码行上方，最多两行，字号自适应</summary>
        public static List<TextLine> LayoutFooter(TemplateConfig t, double R, double safe,
            double basePt, double minPt, double bottomLimitY, string content)
        {
            List<TextLine> best = new List<TextLine>();
            if (string.IsNullOrEmpty(content)) return best;

            for (double pt = basePt; pt >= minPt - 1e-9; pt -= 0.5)
            {
                Font f = GetFont(t.FontName, (float)pt);
                double pitch = pt * 25.4 / 72.0 * t.LineHeightFactor;
                double lastY = bottomLimitY - pitch;      // 最后一行中心
                double chord = ChordHalf(R, lastY) - safe;
                if (chord <= 0) continue;

                List<string> lines = WrapText(content, Math.Min(chord * 2.0, R * 1.4), f);
                if (lines.Count == 0 || lines.Count > 2) continue;

                List<TextLine> cand = new List<TextLine>();
                bool ok = true;
                for (int i = 0; i < lines.Count; i++)
                {
                    double cy = lastY - (lines.Count - 1 - i) * pitch;
                    double w = MeasureMm(lines[i], f);
                    double ch = ChordHalf(R, cy) - safe;
                    if (w > ch * 2.0) { ok = false; break; }
                    TextLine ln = new TextLine();
                    ln.Text = lines[i]; ln.Width = w; ln.FontPt = pt; ln.CenterY = cy;
                    cand.Add(ln);
                }
                if (ok) return cand;
                if (cand.Count > 0) best = cand;
            }
            return best;
        }

        /// <summary>方条（竖排）文字：整体旋转 90°</summary>
        public static PlacedStrip BuildStrip(TemplateConfig t, StripSpec s, SlipContent sc)
        {
            PlacedStrip ps = new PlacedStrip();
            ps.Strip = s;
            ps.Content = sc;

            List<string> paras = new List<string>();
            if (!string.IsNullOrEmpty(sc.Builder) && sc.Builder.Trim().Length > 0) paras.Add(sc.Builder.Trim());
            string[] projParts = (sc.Projects == null ? "" : sc.Projects.Replace("\r\n", "\n")).Split('\n');
            foreach (string p in projParts) if (p.Trim().Length > 0) paras.Add(p.Trim());
            string arch = ArchiveLine(sc.ArchiveNo);
            if (arch.Length > 0) paras.Add(arch);

            double safe = Math.Max(0, t.SafeMargin);
            double maxW = s.H - 2 * safe;      // 旋转后可用宽度 = 条的长边
            double maxH = s.W - 2 * safe;      // 旋转后可用高度 = 条的短边

            double start = Math.Min(t.BaseFontPt, t.MaxFontPt);
            List<TextLine> best = null; double bestPt = start;
            for (double pt = start; pt >= 4.5 - 1e-9; pt -= 0.5)
            {
                Font f = GetFont(t.FontName, (float)pt);
                double pitch = pt * 25.4 / 72.0 * t.LineHeightFactor;
                List<string> wrapped = new List<string>();
                foreach (string p in paras) wrapped.AddRange(WrapText(p, maxW, f));
                if (wrapped.Count * pitch > maxH) { bestPt = pt; best = null; continue; }
                List<TextLine> lines = new List<TextLine>();
                double top = -(wrapped.Count * pitch) / 2.0;
                for (int i = 0; i < wrapped.Count; i++)
                {
                    TextLine ln = new TextLine();
                    ln.Text = wrapped[i];
                    ln.Width = MeasureMm(wrapped[i], f);
                    ln.CenterY = top + (i + 0.5) * pitch;
                    ln.FontPt = pt;
                    lines.Add(ln);
                }
                best = lines; bestPt = pt; break;
            }
            if (best == null)
            {
                // 实在放不下：只保留第一行，最小字号
                Font f = GetFont(t.FontName, 4.5f);
                best = new List<TextLine>();
                TextLine ln = new TextLine();
                ln.Text = paras.Count > 0 ? paras[0] : "";
                ln.Width = MeasureMm(ln.Text, f);
                ln.CenterY = 0; ln.FontPt = 4.5;
                best.Add(ln);
                bestPt = 4.5;
                Log.Warn("方条「{0}」内容过多，已压缩到最小字号", s.Name);
            }
            ps.Lines = best;
            ps.FontPt = bestPt;
            return ps;
        }

        public static List<PageModel> BuildPages(TemplateConfig t, AppSettings s, SlipContent baseContent)
        {
            List<PageModel> pages = new List<PageModel>();
            List<CircleSpec> circles = new List<CircleSpec>();
            List<StripSpec> strips = new List<StripSpec>();
            foreach (CircleSpec c in t.Circles) if (c.Print) circles.Add(c);
            foreach (StripSpec st in t.Strips) if (st.Print) strips.Add(st);

            // 逐卷组模式：标签数量 = 勾选的卷组数，每个卷组一张
            List<SlipContent> perLabel = null;
            if (baseContent.ByVolume && baseContent.Volumes != null && baseContent.Volumes.Count > 0)
            {
                perLabel = new List<SlipContent>();
                foreach (VolumeInfo v in baseContent.Volumes)
                {
                    SlipContent c = new SlipContent();
                    c.Builder = baseContent.Builder;
                    c.Projects = v.Project;
                    c.ArchiveNo = ArchiveLine(v.ArchiveNo).Length > 0 && v.ArchiveNo.Trim().StartsWith("（")
                        ? v.ArchiveNo : v.ArchiveNo;
                    c.DiscNo = baseContent.DiscNo;
                    perLabel.Add(c);
                }
                Log.Info("逐卷组模式：勾选 {0} 个卷组，各出一张", perLabel.Count);
            }

            int total = perLabel != null
                ? Math.Max(1, perLabel.Count)
                : Math.Max(1, baseContent.Total > 0 ? baseContent.Total : s.Total);
            int perPage = Math.Max(1, circles.Count);
            int pageCount = circles.Count == 0 ? 1 : (int)Math.Ceiling(total / (double)perPage);

            for (int p = 0; p < pageCount; p++)
            {
                PageModel pm = new PageModel();
                pm.Index = p;
                pm.PageCount = pageCount;
                for (int i = 0; i < circles.Count; i++)
                {
                    int idx = p * perPage + i + 1;
                    if (idx > total) continue;   // 该张不存在 → 空位不打
                    PlacedCircle pc = new PlacedCircle();
                    pc.Circle = circles[i];
                    if (perLabel != null)
                    {
                        if (idx - 1 >= perLabel.Count) continue;
                        pc.Content = perLabel[idx - 1].CopyWith(idx, total);
                    }
                    else
                    {
                        pc.Content = baseContent.CopyWith(idx, total);
                    }
                    pc.Layout = BuildCircleLayout(t, circles[i], pc.Content, s.ChineseNumbers,
                        s.BuilderBlankLine, s.ArchiveAtBottom);
                    pm.Circles.Add(pc);
                }
                if (strips.Count > 0)
                {
                    SlipContent sc = (perLabel != null && perLabel.Count > 0)
                        ? perLabel[0].CopyWith(1, total)
                        : baseContent.CopyWith(1, total);
                    foreach (StripSpec st in strips)
                        pm.Strips.Add(BuildStrip(t, st, sc));
                }
                pages.Add(pm);
            }
            Log.Info("页数: {0}（共 {1} 张，每页 {2} 个圆贴）", pages.Count, total, perPage);
            return pages;
        }

        /// <summary>判断是否所有内容都一样（用于判断是否需要打印多页）</summary>
        public static bool SameContent(TemplateConfig t, AppSettings s)
        {
            return s.Total <= 1;
        }
    }

    internal class StringBuilderProxy
    {
        private readonly System.Text.StringBuilder _sb = new System.Text.StringBuilder();
        public void Append(char c) { _sb.Append(c); }
        public void Append(string s) { _sb.Append(s); }
        public void Clear() { _sb.Length = 0; }
        public int Length { get { return _sb.Length; } }
        public char this[int i] { get { return _sb[i]; } }
        public string Substring(int start) { return _sb.ToString(start, _sb.Length - start); }
        public string Substring(int start, int len) { return _sb.ToString(start, len); }
        public string Value { get { return _sb.ToString(); } }
    }
}

