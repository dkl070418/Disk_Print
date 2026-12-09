using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DiskLabel
{
    public static class PrinterUtil
    {
        // ---- 驱动「打印机属性 / 打印首选项」对话框 ----
        private const int DM_OUT_BUFFER = 0x2;
        private const int DM_IN_BUFFER = 0x8;
        private const int DM_IN_PROMPT = 0x4;

        [DllImport("winspool.drv", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern int DocumentProperties(IntPtr hwnd, IntPtr hPrinter, string pDeviceName,
            IntPtr pDevModeOutput, IntPtr pDevModeInput, int fMode);

        /// <summary>该打印机驱动属性页所需的 DEVMODE 尺寸（>0 表示能弹属性框）</summary>
        public static int PropertiesDialogSize(string printerName)
        {
            try
            {
                return DocumentProperties(IntPtr.Zero, IntPtr.Zero, printerName, IntPtr.Zero, IntPtr.Zero, 0);
            }
            catch { return -1; }
        }

        /// <summary>弹出当前打印机的驱动属性对话框（打印质量、纸张等在驱动里调）。</summary>
        public static bool ShowPrinterProperties(IntPtr owner, string printerName, out string message)
        {
            message = "";
            if (string.IsNullOrEmpty(printerName)) { message = "没有选择打印机"; return false; }
            IntPtr hDevMode = IntPtr.Zero;
            try
            {
                int size = DocumentProperties(IntPtr.Zero, IntPtr.Zero, printerName, IntPtr.Zero, IntPtr.Zero, 0);
                if (size <= 0)
                {
                    message = "该驱动没有提供可编辑的属性页（DocumentProperties 返回 " + size + "）";
                    Log.Warn("打开打印机属性失败: {0} ({1})", printerName, message);
                    return false;
                }
                hDevMode = Marshal.AllocHGlobal(size);
                int r1 = DocumentProperties(IntPtr.Zero, IntPtr.Zero, printerName, hDevMode, IntPtr.Zero, DM_OUT_BUFFER);
                if (r1 < 0)
                {
                    message = "读取当前打印设置失败";
                    Log.Warn("DocumentProperties(DM_OUT_BUFFER) 失败: {0}", r1);
                    return false;
                }

                Log.Info("打开打印机属性对话框: {0}", printerName);
                int r2 = DocumentProperties(owner, IntPtr.Zero, printerName, hDevMode, hDevMode,
                    DM_IN_BUFFER | DM_OUT_BUFFER | DM_IN_PROMPT);
                if (r2 < 0)
                {
                    message = "驱动返回错误 " + r2;
                    Log.Warn("打印机属性对话框失败: {0} -> {1}", printerName, r2);
                    return false;
                }
                if (r2 == 2)           // IDCANCEL
                {
                    message = "已取消";
                    Log.Info("用户取消了打印机属性对话框");
                    return false;
                }
                message = "属性已更新（由驱动保存）";
                Log.Info("打印机属性已更新: {0}", printerName);
                return true;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                Log.Error("打开打印机属性异常", ex);
                return false;
            }
            finally
            {
                if (hDevMode != IntPtr.Zero) Marshal.FreeHGlobal(hDevMode);
            }
        }

        public static List<string> PrinterNames()
        {
            List<string> list = new List<string>();
            try
            {
                foreach (string s in PrinterSettings.InstalledPrinters) list.Add(s);
            }
            catch (Exception ex)
            {
                Log.Error("枚举打印机失败", ex);
            }
            Log.Debug("本机打印机 {0} 台: {1}", list.Count, string.Join(" | ", list.ToArray()));
            return list;
        }

        public static string DefaultPrinterName()
        {
            foreach (string s in PrinterNames())
            {
                try
                {
                    PrinterSettings ps = new PrinterSettings();
                    ps.PrinterName = s;
                    if (ps.IsDefaultPrinter) return s;
                }
                catch { }
            }
            List<string> all = PrinterNames();
            return all.Count > 0 ? all[0] : "";
        }

        public static List<PaperSize> PapersOf(string printerName)
        {
            List<PaperSize> list = new List<PaperSize>();
            try
            {
                PrinterSettings ps = new PrinterSettings();
                ps.PrinterName = printerName;
                if (ps.IsValid)
                {
                    foreach (PaperSize p in ps.PaperSizes) list.Add(p);
                }
                else
                {
                    Log.Warn("打印机「{0}」当前不可用（IsValid=false），纸张列表使用兜底", printerName);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("读取纸张列表失败({0}): {1}", printerName, ex.Message);
            }
            if (list.Count == 0)
            {
                // 部分驱动（尤其针式/共享打印机）不报纸张列表，给一组常用规格兜底
                Log.Warn("打印机「{0}」未提供纸张列表，使用常用规格兜底", printerName);
                // PaperSize 的尺寸单位是 1/100 英寸
                list.Add(new PaperSize("A4", 827, 1169));
                list.Add(new PaperSize("A5", 583, 827));
                list.Add(new PaperSize("Letter", 850, 1100));
                list.Add(new PaperSize("241×279（针式）", 949, 1098));
            }
            return list;
        }

        public static PaperSize FindPaper(string printerName, string paperName)
        {
            List<PaperSize> list = PapersOf(printerName);
            if (list.Count == 0) return null;
            if (!string.IsNullOrEmpty(paperName))
            {
                foreach (PaperSize p in list)
                    if (string.Equals(p.PaperName, paperName, StringComparison.OrdinalIgnoreCase)) return p;
            }
            foreach (PaperSize p in list)
                if (p.Kind == PaperKind.A4) return p;
            foreach (PaperSize p in list)
                if (p.PaperName.IndexOf("A4", StringComparison.OrdinalIgnoreCase) >= 0) return p;
            return null;
        }

        /// <summary>打印机以自己报告的纸张尺寸为准（0.1mm 单位）</summary>
        public static void ReportPaperSize(string printerName, string paperName)
        {
            PaperSize p = FindPaper(printerName, paperName);
            if (p == null)
            {
                Log.Warn("打印机「{0}」未找到纸张「{1}」，将使用其默认纸张", printerName, paperName);
                return;
            }
            double wmm = p.Width * 25.4 / 100.0, hmm = p.Height * 25.4 / 100.0;
            Log.Info("打印纸张: {0} ({1:0.0}×{2:0.0} mm)", p.PaperName, wmm, hmm);
            if (Math.Abs(wmm - 210) > 2 || Math.Abs(hmm - 297) > 2)
                Log.Warn("纸张尺寸与 A4(210×297mm) 不一致，可能导致位置偏差: {0:0.0}×{1:0.0} mm", wmm, hmm);
        }

        public class PrintRequest
        {
            public TemplateConfig Template;
            public List<PageModel> Pages;
            public AppSettings Settings;
            public string PrinterName;
            public string PaperName;
            public double OffsetX;
            public double OffsetY;
            public bool Calibration;
            public int OnlyPageIndex = -1;   // -1 = 全部
            public string PrintToFile;       // 非空则以「打印到文件」方式输出（验证用）
            public bool AutoHardMargin = true;   // 自动扣掉驱动报告的可打印区硬边距
        }

        public static bool Print(PrintRequest req, out string error)
        {
            error = "";
            if (req == null || req.Template == null) { error = "内部错误：缺少模板"; return false; }
            if (string.IsNullOrEmpty(req.PrinterName)) { error = "没有选择打印机"; return false; }

            List<PageModel> pages = new List<PageModel>();
            if (req.OnlyPageIndex >= 0 && req.Pages != null && req.OnlyPageIndex < req.Pages.Count)
                pages.Add(req.Pages[req.OnlyPageIndex]);
            else if (req.Pages != null)
                pages.AddRange(req.Pages);
            if (pages.Count == 0 && !req.Calibration) { error = "没有可打印的页面"; return false; }

            Log.Info("开始打印: 打印机={0} 纸张={1} 页数={2} 偏移=({3:0.0},{4:0.0})mm 校准页={5}",
                req.PrinterName, req.PaperName, req.Calibration ? 1 : pages.Count, req.OffsetX, req.OffsetY, req.Calibration);
            ReportPaperSize(req.PrinterName, req.PaperName);

            try
            {
                using (PrintDocument pd = new PrintDocument())
                {
                    pd.DocumentName = req.Calibration ? "光盘贴纸校准页" : "光盘贴纸";
                    pd.PrinterSettings.PrinterName = req.PrinterName;
                    if (!pd.PrinterSettings.IsValid)
                    {
                        error = "打印机不可用: " + req.PrinterName;
                        Log.Error(error);
                        return false;
                    }
                    pd.PrintController = new StandardPrintController();   // 不弹进度框
                    if (!string.IsNullOrEmpty(req.PrintToFile))
                    {
                        pd.PrinterSettings.PrintToFile = true;
                        pd.PrinterSettings.PrintFileName = req.PrintToFile;
                        Log.Info("打印输出到文件: {0}", req.PrintToFile);
                    }
                    pd.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
                    pd.DefaultPageSettings.Landscape = false;
                    PaperSize ps = FindPaper(req.PrinterName, req.PaperName);
                    if (ps != null) pd.DefaultPageSettings.PaperSize = ps;

                    int index = 0;
                    string localErr = "";
                    bool marginLogged = false;
                    pd.PrintPage += delegate(object sender, PrintPageEventArgs e)
                    {
                        try
                        {
                            Graphics g = e.Graphics;
                            float k = g.DpiX / 25.4f;
                            g.PageUnit = GraphicsUnit.Pixel;

                            // 驱动把原点放在「可打印区」左上角，比纸张物理边角内缩了硬边距；
                            // 这里先抵消掉，再叠加用户的微调，才能按纸张绝对坐标落图。
                            double hmX = 0, hmY = 0;
                            try
                            {
                                hmX = e.PageSettings.HardMarginX / 100.0 * 25.4;
                                hmY = e.PageSettings.HardMarginY / 100.0 * 25.4;
                            }
                            catch { }
                            if (!marginLogged)
                            {
                                marginLogged = true;
                                Log.Info("驱动硬边距: X={0:0.0} mm, Y={1:0.0} mm，自动补偿={2}",
                                    hmX, hmY, req.AutoHardMargin);
                            }
                            float tx = (float)(req.OffsetX * k);
                            float ty = (float)(req.OffsetY * k);
                            if (req.AutoHardMargin)
                            {
                                tx -= (float)(hmX * k);
                                ty -= (float)(hmY * k);
                            }
                            g.TranslateTransform(tx, ty);
                            if (req.Calibration)
                            {
                                SheetRenderer.DrawCalibrationPage(g, req.Template, true, k, req.OffsetX, req.OffsetY);
                            }
                            else
                            {
                                SheetRenderer.DrawPage(g, req.Template, pages[index],
                                    req.Settings != null && req.Settings.PrintGuides, true, k);
                                Log.Info("已发送第 {0}/{1} 页到打印机（{2:0} dpi）", index + 1, pages.Count, g.DpiX);
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Error("绘制打印页失败（第 " + (index + 1) + " 页）", ex);
                            localErr = "绘制打印页失败: " + ex.Message;
                        }
                        index++;
                        e.HasMorePages = index < pages.Count;
                    };
                    pd.Print();
                    if (localErr.Length > 0) error = localErr;
                    Log.Info("打印任务已提交: {0}", req.PrinterName);
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Log.Error("打印失败", ex);
                return false;
            }
        }
    }
}

