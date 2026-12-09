// diskLabel 图标生成器（图形部分）
// 由 tools\make-icon.ps1 用系统自带 csc.exe 编译后运行，不随主程序发布。
//
// 设计：配方参照 ScandTool 图标（`H:\Software\Scand\icon`）——青蓝到深蓝的圆角方块 + 扁平卡通描边；
//       主体是一张白色光盘贴，盘面几乎顶到方形边缘，中心留着内圈压线（⌀46）与内孔（⌀15）两圈，
//       正是排版要躲开的那两圈。号码/文字条一律不画，小尺寸才干净。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class IconMaker
{
    // 取自 Scand 图标的取色：底=青蓝→蓝，描边=深藏青
    static readonly Color TileTop  = Color.FromArgb(255, 95, 190, 203);
    static readonly Color TileBot  = Color.FromArgb(255, 44, 99, 168);
    static readonly Color TileEdge = Color.FromArgb(60, 43, 92, 151);
    static readonly Color DiscFill = Color.FromArgb(255, 255, 255, 255);
    static readonly Color DiscEdge = Color.FromArgb(255, 244, 249, 252);
    static readonly Color InkCol   = Color.FromArgb(255, 25, 41, 67);     // #192943 描边
    static readonly Color RingCol  = Color.FromArgb(75, 25, 41, 67);      // 内圈压线（淡一点的描边色）

    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        GraphicsPath p = new GraphicsPath();
        if (r <= 0.15f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
        float d = r * 2f;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Graphics Prep(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        return g;
    }

    public static Bitmap Render(int size)
    {
        int ss = size <= 48 ? 8 : (size >= 128 ? 2 : 4);
        int W = size * ss;
        Bitmap big = new Bitmap(W, W, PixelFormat.Format32bppArgb);
        using (Graphics g = Prep(Graphics.FromImage(big)))
        {
            g.Clear(Color.Transparent);

            // ---- 圆角底：青蓝→蓝（渐变必须 TileFlipXY，否则会沿对角线翻折出一条亮带）----
            using (GraphicsPath tile = Round(0, 0, W, W, W * 0.200f))
            using (LinearGradientBrush bg = new LinearGradientBrush(
                       new PointF(0, 0), new PointF(W * 0.62f, W), TileTop, TileBot))
            {
                bg.WrapMode = WrapMode.TileFlipXY;
                g.FillPath(bg, tile);
                using (Pen edge = new Pen(TileEdge, Math.Max(1f * ss, W * 0.006f)))
                {
                    using (GraphicsPath inset = Round(W * 0.008f, W * 0.008f, W * 0.984f, W * 0.984f, W * 0.193f))
                        g.DrawPath(edge, inset);
                }
            }

            // ---- 盘贴：尽量顶到方形边缘 ----
            bool compact = size <= 20;
            float cx = W * 0.5f;
            float cy = W * 0.5f;
            float Rd = W * (compact ? 0.430f : 0.438f);
            float inkW = Math.Max(1f * ss, W * 0.009f);

            using (GraphicsPath dp = new GraphicsPath())
            {
                dp.AddEllipse(cx - Rd, cy - Rd, Rd * 2f, Rd * 2f);
                using (PathGradientBrush pg = new PathGradientBrush(dp))
                {
                    pg.CenterColor = DiscFill;
                    pg.SurroundColors = new Color[] { DiscEdge };
                    pg.CenterPoint = new PointF(cx, cy - Rd * 0.22f);
                    pg.FocusScales = new PointF(0.22f, 0.22f);
                    g.FillPath(pg, dp);
                }
                using (Pen outline = new Pen(InkCol, inkW))
                    g.DrawPath(outline, dp);
            }

            // ---- 内圈压线（⌀46 / ⌀118 ≈ 0.39R）：小尺寸画不下就省掉 ----
            if (!compact)
            {
                float rr = Rd * 0.39f;
                using (Pen ring = new Pen(RingCol, Math.Max(1f * ss, W * 0.009f)))
                    g.DrawEllipse(ring, cx - rr, cy - rr, rr * 2f, rr * 2f);
            }

            // ---- 中心孔（⌀15 / ⌀118 ≈ 0.127R），保底够深够大，不然 16px 看不见 ----
            float holeR = Math.Max(1.7f * ss, Rd * 0.127f);
            using (SolidBrush hb = new SolidBrush(InkCol))
                g.FillEllipse(hb, cx - holeR, cy - holeR, holeR * 2f, holeR * 2f);
        }

        Bitmap outp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g2 = Graphics.FromImage(outp))
        {
            Prep(g2);
            g2.Clear(Color.Transparent);
            g2.DrawImage(big, new Rectangle(0, 0, size, size));
        }
        big.Dispose();
        return outp;
    }

    static byte[] Dib(Bitmap bmp)
    {
        int S = bmp.Width;
        MemoryStream ms = new MemoryStream();
        BinaryWriter bw = new BinaryWriter(ms);
        bw.Write(40);            // biSize
        bw.Write(S);             // biWidth
        bw.Write(S * 2);         // biHeight（含掩码）
        bw.Write((short)1);      // biPlanes
        bw.Write((short)32);     // biBitCount
        bw.Write(0);             // biCompression
        bw.Write(S * S * 4);     // biSizeImage
        bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
        for (int y = S - 1; y >= 0; y--)
            for (int x = 0; x < S; x++)
            {
                Color c = bmp.GetPixel(x, y);
                bw.Write(c.B); bw.Write(c.G); bw.Write(c.R); bw.Write(c.A);
            }
        int rowBytes = ((S + 31) / 32) * 4;
        bw.Write(new byte[rowBytes * S]);   // AND 掩码：32bpp 走 alpha，全 0
        bw.Flush();
        byte[] data = ms.ToArray();
        bw.Dispose(); ms.Dispose();
        return data;
    }

    static byte[] Png(Bitmap bmp)
    {
        MemoryStream ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        byte[] data = ms.ToArray();
        ms.Dispose();
        return data;
    }

    public static void Build(string icoPath, string designDir, bool preview, int[] sizes)
    {
        List<int> list = new List<int>(sizes);
        list.Sort();
        List<int> ok = new List<int>();
        List<byte[]> frames = new List<byte[]>();
        List<Bitmap> bmps = new List<Bitmap>();
        foreach (int s in list)
        {
            Bitmap b = Render(s);
            bmps.Add(b);
            frames.Add(s >= 256 ? Png(b) : Dib(b));
            ok.Add(s);
        }

        MemoryStream ms = new MemoryStream();
        BinaryWriter bw = new BinaryWriter(ms);
        bw.Write((short)0);
        bw.Write((short)1);
        bw.Write((short)frames.Count);
        int offset = 6 + 16 * frames.Count;
        for (int i = 0; i < frames.Count; i++)
        {
            int s = ok[i];
            bw.Write((byte)(s >= 256 ? 0 : s));
            bw.Write((byte)(s >= 256 ? 0 : s));
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((short)1);
            bw.Write((short)32);
            bw.Write(frames[i].Length);
            bw.Write(offset);
            offset += frames[i].Length;
        }
        foreach (byte[] f in frames) bw.Write(f);
        bw.Flush();
        File.WriteAllBytes(icoPath, ms.ToArray());
        bw.Dispose(); ms.Dispose();

        int bigIdx = ok.IndexOf(256);
        if (bigIdx < 0) bigIdx = ok.Count - 1;
        Directory.CreateDirectory(designDir);
        bmps[bigIdx].Save(Path.Combine(designDir, "icon-256.png"), ImageFormat.Png);

        if (preview)
        {
            int[] show = { 256, 128, 64, 48, 32, 24, 16 };
            int pad = 18, top = 26;
            int w = pad;
            foreach (int s in show) w += s + pad * 2;
            int h = top + 256 + pad * 2;
            using (Bitmap canvas = new Bitmap(w, h))
            {
                using (Graphics g = Graphics.FromImage(canvas))
                {
                    g.SmoothingMode = SmoothingMode.None;
                    g.Clear(Color.White);
                    int half = h / 2;
                    using (SolidBrush dark = new SolidBrush(Color.FromArgb(255, 32, 32, 32)))
                        g.FillRectangle(dark, 0, half, w, h - half);
                    using (Font f = new Font("Segoe UI", 8f))
                    using (SolidBrush b1 = new SolidBrush(Color.DimGray))
                    using (SolidBrush b2 = new SolidBrush(Color.Gainsboro))
                    {
                        int x = pad;
                        foreach (int s in show)
                        {
                            int idx = ok.IndexOf(s);
                            if (idx >= 0)
                            {
                                g.DrawImage(bmps[idx], x, top, s, s);
                                g.DrawImage(bmps[idx], x, half + pad, s, s);
                            }
                            g.DrawString(s.ToString(), f, b1, x, top - 17);
                            g.DrawString(s.ToString(), f, b2, x, half + pad - 17);
                            x += s + pad * 2;
                        }
                    }
                }
                canvas.Save(Path.Combine(designDir, "icon_preview.png"), ImageFormat.Png);
            }
        }

        foreach (Bitmap b in bmps) b.Dispose();
        Console.WriteLine("生成 " + Path.GetFileName(icoPath) + "：" + string.Join(",", ok));
    }

    public static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("用法: make-icon.exe <app.ico> <_design 目录> [preview=1] [尺寸逗号列表]");
            return 2;
        }
        string ico = args[0];
        string design = args[1];
        bool preview = args.Length > 2 && args[2] == "1";
        int[] sizes;
        if (args.Length > 3)
        {
            string[] parts = args[3].Split(',');
            List<int> l = new List<int>();
            foreach (string p in parts)
            {
                int v;
                if (int.TryParse(p.Trim(), out v) && v >= 8 && v <= 512) l.Add(v);
            }
            sizes = l.ToArray();
        }
        else
        {
            sizes = new int[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        }
        try
        {
            Build(ico, design, preview, sizes);
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("失败: " + ex.Message);
            return 1;
        }
    }
}
