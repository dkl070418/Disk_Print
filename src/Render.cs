using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;

namespace DiskLabel
{
    /// <summary>
    /// 把一页 A4 画到 Graphics 上。
    /// 所有坐标由毫米换算成像素（<paramref name="k"/> = 每毫米多少像素），字体也按像素设置，
    /// 避免「点字号 + 缩放变换」导致的字号被额外放大。
    /// </summary>
    public static class SheetRenderer
    {
        private static readonly Color GuideColor = Color.FromArgb(120, 150, 162, 190);
        private static readonly Color GuideTextColor = Color.FromArgb(150, 110, 120, 135);

        public static void ConfigureQuality(Graphics g, bool forPrint)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = forPrint ? TextRenderingHint.AntiAlias : TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.PageUnit = GraphicsUnit.Pixel;
        }

        private static float Px(double mm, float k) { return (float)(mm * k); }

        private static Font Fnt(TemplateConfig t, double pt, float k)
        {
            double px = pt / 72.0 * 25.4 * k;
            return LayoutCalc.GetFontPx(t.FontName, (float)px);
        }

        public static void DrawPage(Graphics g, TemplateConfig t, PageModel page, bool guides, bool forPrint, float k)
        {
            ConfigureQuality(g, forPrint);
            if (guides) DrawStickerOutlines(g, t, k);
            foreach (PlacedCircle pc in page.Circles) DrawCircleLabel(g, t, pc, k);
            foreach (PlacedStrip ps in page.Strips) DrawStripLabel(g, t, ps, k);
        }

        private static void DrawStickerOutlines(Graphics g, TemplateConfig t, float k)
        {
            using (Pen pen = new Pen(GuideColor, Math.Max(0.6f, 0.25f * k)))
            {
                pen.DashStyle = DashStyle.Custom;
                pen.DashPattern = new float[] { 4f, 3f };
                Font gf = Fnt(t, 6.0, k);   // 缓存字体，禁止 Dispose
                using (Brush tb = new SolidBrush(GuideTextColor))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    foreach (CircleSpec c in t.Circles)
                    {
                        g.DrawEllipse(pen, Px(c.CX - c.D / 2, k), Px(c.CY - c.D / 2, k), Px(c.D, k), Px(c.D, k));
                        g.DrawLine(pen, Px(c.CX - 5, k), Px(c.CY, k), Px(c.CX + 5, k), Px(c.CY, k));
                        g.DrawLine(pen, Px(c.CX, k), Px(c.CY - 5, k), Px(c.CX, k), Px(c.CY + 5, k));
                        if (t.HubRingD > 0)
                            g.DrawEllipse(pen, Px(c.CX - t.HubRingD / 2, k), Px(c.CY - t.HubRingD / 2, k),
                                Px(t.HubRingD, k), Px(t.HubRingD, k));
                        if (t.HubHoleD > 0)
                            g.DrawEllipse(pen, Px(c.CX - t.HubHoleD / 2, k), Px(c.CY - t.HubHoleD / 2, k),
                                Px(t.HubHoleD, k), Px(t.HubHoleD, k));
                        if (!c.Print)
                            g.DrawString(c.Name + "（未启用）", gf, tb,
                                new PointF(Px(c.CX, k), Px(c.CY + c.D / 2 + 5, k)), sf);
                    }
                    foreach (StripSpec s in t.Strips)
                    {
                        g.DrawRectangle(pen, Px(s.CX - s.W / 2, k), Px(s.CY - s.H / 2, k), Px(s.W, k), Px(s.H, k));
                        if (!s.Print)
                            g.DrawString(s.Name + "（未启用）", gf, tb,
                                new PointF(Px(s.CX, k), Px(s.CY - s.H / 2 - 5, k)), sf);
                    }
                }
            }
        }

        private static void DrawCircleLabel(Graphics g, TemplateConfig t, PlacedCircle pc, float k)
        {
            CircleSpec c = pc.Circle;
            SlipLayout L = pc.Layout;

            GraphicsState st = g.Save();
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(Px(c.CX - c.D / 2, k), Px(c.CY - c.D / 2, k), Px(c.D, k), Px(c.D, k));
                g.SetClip(path, CombineMode.Intersect);
            }
            try
            {
                using (Brush br = new SolidBrush(Color.Black))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags |= StringFormatFlags.NoWrap;
                    foreach (TextLine ln in L.Header)
                    {
                        Font f = Fnt(t, ln.FontPt, k);
                        g.DrawString(ln.Text, f, br, new PointF(Px(c.CX, k), Px(c.CY + ln.CenterY, k)), sf);
                    }
                    foreach (TextLine fl in L.Footer)
                    {
                        if (fl.Text.Length == 0) continue;
                        Font ff = Fnt(t, fl.FontPt, k);
                        g.DrawString(fl.Text, ff, br, new PointF(Px(c.CX, k), Px(c.CY + fl.CenterY, k)), sf);
                    }
                    if (L.CountLine != null && L.CountLine.Text.Length > 0)
                    {
                        Font f = Fnt(t, L.CountLine.FontPt, k);
                        g.DrawString(L.CountLine.Text, f, br,
                            new PointF(Px(c.CX, k), Px(c.CY + L.CountLine.CenterY, k)), sf);
                    }
                }
            }
            finally { g.Restore(st); }
        }

        private static void DrawStripLabel(Graphics g, TemplateConfig t, PlacedStrip ps, float k)
        {
            StripSpec s = ps.Strip;
            GraphicsState st = g.Save();
            try
            {
                g.TranslateTransform(Px(s.CX, k), Px(s.CY, k));
                g.RotateTransform(-90f);
                using (Brush br = new SolidBrush(Color.Black))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags |= StringFormatFlags.NoWrap;
                    foreach (TextLine ln in ps.Lines)
                    {
                        Font f = Fnt(t, ln.FontPt, k);
                        g.DrawString(ln.Text, f, br, new PointF(0f, Px(ln.CenterY, k)), sf);
                    }
                }
            }
            finally { g.Restore(st); }
        }

        /// <summary>校准页：边框刻度 + 中心十字 + 贴纸轮廓</summary>
        public static void DrawCalibrationPage(Graphics g, TemplateConfig t, bool forPrint, float k,
            double offX, double offY)
        {
            ConfigureQuality(g, forPrint);
            double W = t.PageWidth, H = t.PageHeight;
            Font f = Fnt(t, 5.2, k);      // 缓存字体，禁止 Dispose
            Font fb = Fnt(t, 7.5, k);
            using (Pen p = new Pen(Color.Black, Math.Max(0.5f, 0.25f * k)))
            using (Pen thin = new Pen(Color.FromArgb(150, 0, 0, 0), Math.Max(0.4f, 0.12f * k)))
            using (Brush b = new SolidBrush(Color.Black))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;

                g.DrawString("校准页 / 打印时请选择「实际大小 100%」，不要缩放", fb, b,
                    new PointF(Px(W / 2, k), Px(7, k)), sf);

                double inset = 10;
                g.DrawRectangle(p, Px(inset, k), Px(inset, k), Px(W - 2 * inset, k), Px(H - 2 * inset, k));

                for (int mm = 0; mm <= (int)(W - 2 * inset); mm += 5)
                {
                    double x = inset + mm;
                    double len = (mm % 10 == 0) ? 4 : 2;
                    g.DrawLine((mm % 10 == 0) ? p : thin, Px(x, k), Px(inset, k), Px(x, k), Px(inset + len, k));
                    g.DrawLine((mm % 10 == 0) ? p : thin, Px(x, k), Px(H - inset, k), Px(x, k), Px(H - inset - len, k));
                    if (mm % 20 == 0 && mm > 0)
                    {
                        g.DrawString(mm.ToString(CultureInfo.InvariantCulture), f, b,
                            new PointF(Px(x, k), Px(inset + 7, k)), sf);
                        g.DrawString(mm.ToString(CultureInfo.InvariantCulture), f, b,
                            new PointF(Px(x, k), Px(H - inset - 7, k)), sf);
                    }
                }
                for (int mm = 0; mm <= (int)(H - 2 * inset); mm += 5)
                {
                    double y = inset + mm;
                    double len = (mm % 10 == 0) ? 4 : 2;
                    g.DrawLine((mm % 10 == 0) ? p : thin, Px(inset, k), Px(y, k), Px(inset + len, k), Px(y, k));
                    g.DrawLine((mm % 10 == 0) ? p : thin, Px(W - inset, k), Px(y, k), Px(W - inset - len, k), Px(y, k));
                    if (mm % 20 == 0 && mm > 0)
                    {
                        g.DrawString(mm.ToString(CultureInfo.InvariantCulture), f, b,
                            new PointF(Px(inset + 9, k), Px(y, k)), sf);
                        g.DrawString(mm.ToString(CultureInfo.InvariantCulture), f, b,
                            new PointF(Px(W - inset - 9, k), Px(y, k)), sf);
                    }
                }

                g.DrawLine(thin, Px(W / 2, k), Px(inset, k), Px(W / 2, k), Px(H - inset, k));
                g.DrawLine(thin, Px(inset, k), Px(H / 2, k), Px(W - inset, k), Px(H / 2, k));

                using (Pen d = new Pen(Color.FromArgb(200, 30, 30, 30), Math.Max(0.4f, 0.18f * k)))
                {
                    d.DashStyle = DashStyle.Custom;
                    d.DashPattern = new float[] { 5f, 3f };
                    foreach (CircleSpec c in t.Circles)
                    {
                        g.DrawEllipse(d, Px(c.CX - c.D / 2, k), Px(c.CY - c.D / 2, k), Px(c.D, k), Px(c.D, k));
                        g.DrawLine(p, Px(c.CX - 7, k), Px(c.CY, k), Px(c.CX + 7, k), Px(c.CY, k));
                        g.DrawLine(p, Px(c.CX, k), Px(c.CY - 7, k), Px(c.CX, k), Px(c.CY + 7, k));
                        if (t.HubRingD > 0)
                        {
                            g.DrawEllipse(d, Px(c.CX - t.HubRingD / 2, k), Px(c.CY - t.HubRingD / 2, k),
                                Px(t.HubRingD, k), Px(t.HubRingD, k));
                            g.DrawString(string.Format("内圈 ⌀{0:0.0}（文字禁区）", t.HubRingD), f, b,
                                new PointF(Px(c.CX, k), Px(c.CY + t.HubRingD / 2 + 4, k)), sf);
                        }
                        if (t.HubHoleD > 0)
                            g.DrawEllipse(d, Px(c.CX - t.HubHoleD / 2, k), Px(c.CY - t.HubHoleD / 2, k),
                                Px(t.HubHoleD, k), Px(t.HubHoleD, k));
                        g.DrawString(string.Format("{0}  X={1:0.0} Y={2:0.0} ⌀{3:0.0}", c.Name, c.CX, c.CY, c.D),
                            f, b, new PointF(Px(c.CX, k), Px(c.CY - c.D / 2 + 6, k)), sf);
                    }
                    foreach (StripSpec s in t.Strips)
                    {
                        g.DrawRectangle(d, Px(s.CX - s.W / 2, k), Px(s.CY - s.H / 2, k), Px(s.W, k), Px(s.H, k));
                        g.DrawString(string.Format("{0} {1:0.0}×{2:0.0}", s.Name, s.W, s.H),
                            f, b, new PointF(Px(s.CX, k), Px(s.CY - s.H / 2 - 6, k)), sf);
                    }
                }

                g.DrawString(string.Format("当前微调 X={0:0.0}  Y={1:0.0} mm —— 打印后量取实际偏差，填回主界面「微调 X/Y」", offX, offY),
                    f, b, new PointF(Px(W / 2, k), Px(H - 6, k)), sf);
                g.DrawString("两个圆心连线应完全落在虚线圆内；若整体偏移，按差值修正", f, b,
                    new PointF(Px(W / 2, k), Px(H - 10, k)), sf);
            }
        }
    }
}

