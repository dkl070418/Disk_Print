using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace DiskLabel
{
    public static class Exporter
    {
        /// <summary>渲染某一页到 Bitmap（单位 mm → 像素，dpi 指定）</summary>
        public static Bitmap RenderPage(TemplateConfig t, PageModel page, bool drawGuides, int dpi)
        {
            double pxPerMm = dpi / 25.4;
            int w = (int)Math.Round(t.PageWidth * pxPerMm);
            int h = (int)Math.Round(t.PageHeight * pxPerMm);
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                SheetRenderer.DrawPage(g, t, page, drawGuides, true, (float)pxPerMm);
            }
            Log.Debug("渲染页面: {0}×{1}px @{2}dpi", w, h, dpi);
            return bmp;
        }

        public static void SavePng(string path, TemplateConfig t, List<PageModel> pages, bool drawGuides, int dpi)
        {
            bool multi = pages.Count > 1;
            for (int i = 0; i < pages.Count; i++)
            {
                string p = path;
                if (multi)
                {
                    string dir = Path.GetDirectoryName(path);
                    string name = Path.GetFileNameWithoutExtension(path);
                    p = Path.Combine(dir, string.Format("{0}-p{1}.png", name, i + 1));
                }
                using (Bitmap bmp = RenderPage(t, pages[i], drawGuides, dpi))
                {
                    bmp.Save(p, ImageFormat.Png);
                    Log.Info("已导出 PNG: {0}", p);
                }
            }
        }

        public static void SavePdf(string path, TemplateConfig t, List<PageModel> pages, bool drawGuides, int dpi)
        {
            Log.Info("导出 PDF: {0} ({1} 页, {2}dpi)", path, pages.Count, dpi);
            List<byte[]> images = new List<byte[]>();
            int pw = 0, ph = 0;
            foreach (PageModel page in pages)
            {
                using (Bitmap bmp = RenderPage(t, page, drawGuides, dpi))
                {
                    pw = bmp.Width;
                    ph = bmp.Height;
                    images.Add(ToGrayFlate(bmp));
                    Log.Debug("页面 {0} 灰度压缩: {1} 字节", page.Index + 1, images[images.Count - 1].Length);
                }
            }
            double wPt = t.PageWidth / 25.4 * 72.0;
            double hPt = t.PageHeight / 25.4 * 72.0;

            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                List<long> offsets = new List<long>();
                WriteAscii(fs, "%PDF-1.4\n%\u00E2\u00E3\u00CF\u00D3\n");
                offsets.Add(fs.Position);  // 1: catalog
                WriteAscii(fs, "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

                // 2: pages
                StringBuilder kids = new StringBuilder();
                for (int i = 0; i < pages.Count; i++)
                    kids.AppendFormat("{0} 0 R ", 3 + i * 2);
                offsets.Add(fs.Position);
                WriteAscii(fs, string.Format("2 0 obj\n<< /Type /Pages /Kids [ {0}] /Count {1} >>\nendobj\n",
                    kids.ToString(), pages.Count));

                for (int i = 0; i < pages.Count; i++)
                {
                    int pageObj = 3 + i * 2;
                    int imgObj = pageObj + 1;
                    offsets.Add(fs.Position);
                    WriteAscii(fs, string.Format(
                        "{0} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {1:0.####} {2:0.####}] " +
                        "/Resources << /XObject << /Im0 {3} 0 R >> >> /Contents {4} 0 R >>\nendobj\n",
                        pageObj, wPt, hPt, imgObj, imgObj + 1));

                    byte[] data = images[i];
                    offsets.Add(fs.Position);
                    WriteAscii(fs, string.Format(
                        "{0} 0 obj\n<< /Type /XObject /Subtype /Image /Width {1} /Height {2} " +
                        "/ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode /Length {3} >>\nstream\n",
                        imgObj, pw, ph, data.Length));
                    fs.Write(data, 0, data.Length);
                    WriteAscii(fs, "\nendstream\nendobj\n");

                    string content = string.Format("q {0:0.####} 0 0 {1:0.####} 0 0 cm /Im0 Do Q", wPt, hPt);
                    byte[] cb = Encoding.ASCII.GetBytes(content);
                    offsets.Add(fs.Position);
                    WriteAscii(fs, string.Format("{0} 0 obj\n<< /Length {1} >>\nstream\n", imgObj + 1, cb.Length));
                    fs.Write(cb, 0, cb.Length);
                    WriteAscii(fs, "\nendstream\nendobj\n");
                }

                long xref = fs.Position;
                int total = offsets.Count;   // 1-based对象数 + 1
                WriteAscii(fs, string.Format("xref\n0 {0}\n", total));
                WriteAscii(fs, "0000000000 65535 f \n");
                for (int i = 1; i < total; i++)
                    WriteAscii(fs, string.Format("{0:0000000000} 00000 n \n", offsets[i]));
                WriteAscii(fs, string.Format("trailer\n<< /Size {0} /Root 1 0 R >>\nstartxref\n{1}\n%%EOF\n",
                    total, xref));
            }
            Log.Info("PDF 导出完成: {0} ({1:N0} 字节)", path, new FileInfo(path).Length);
        }

        private static void WriteAscii(Stream s, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            s.Write(b, 0, b.Length);
        }

        /// <summary>24bpp → 8bit 灰度 + zlib(Deflate) 压缩（PDF FlateDecode 需要 zlib 头）</summary>
        private static byte[] ToGrayFlate(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            byte[] gray = new byte[w * h];
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = bd.Stride;
                byte[] row = new byte[stride];
                for (int y = 0; y < h; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + (long)y * stride), row, 0, stride);
                    int o = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        int i = x * 3;
                        int b = row[i], g = row[i + 1], r = row[i + 2];
                        gray[o + x] = (byte)((r * 299 + g * 587 + b * 114) / 1000);
                    }
                }
            }
            finally { bmp.UnlockBits(bd); }

            using (MemoryStream ms = new MemoryStream())
            {
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (System.IO.Compression.DeflateStream ds =
                    new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Compress, true))
                {
                    ds.Write(gray, 0, gray.Length);
                }
                uint adler = Adler32(gray);
                ms.WriteByte((byte)(adler >> 24));
                ms.WriteByte((byte)(adler >> 16));
                ms.WriteByte((byte)(adler >> 8));
                ms.WriteByte((byte)adler);
                return ms.ToArray();
            }
        }

        private static uint Adler32(byte[] data)
        {
            const uint MOD = 65521;
            uint a = 1, b = 0;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % MOD;
                b = (b + a) % MOD;
            }
            return (b << 16) | a;
        }
    }
}

