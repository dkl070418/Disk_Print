using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace DiskLabel
{
    internal static class Program
    {
        [STAThread]
        internal static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool console = false;
            foreach (string a in args)
            {
                if (a.StartsWith("--", StringComparison.Ordinal)) { console = true; break; }
            }
            if (!console)
            {
                Log.Info("===== 程序启动（界面模式） =====");
                try
                {
                    Application.Run(new MainForm());
                    return 0;
                }
                catch (Exception ex)
                {
                    Log.Error("启动失败", ex);
                    MessageBox.Show("程序启动失败：\r\n" + ex.Message + "\r\n\r\n日志：" + Log.FilePath,
                        "光盘贴纸打印器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }
            int rc = RunConsole(args);
            Environment.Exit(rc);   // 确保命令行/截图模式一定退出干净
            return rc;
        }

        // ==================== 命令行 / 调试接口 ====================

        private static int RunConsole(string[] args)
        {
            Log.EnableConsole();
            Log.Verbose = true;
            Log.Info("===== 程序启动（命令行模式） =====");
            Log.Info("参数: {0}", string.Join(" ", args));

            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string cfgPath = Path.Combine(exeDir, "diskLabel.config.json");
            AppConfig cfg = AppConfig.Load(cfgPath);

            string parseDir = null, renderOut = null, pdfOut = null, calibOut = null, shotOut = null, shotDlg = null;
            string builder = null, projects = null, archive = null;
            int total = cfg.Settings.Total, page = 0, dpi = 200, mode = cfg.Settings.CondenseMode;
            bool guides = true, doPrint = false, listPrinters = false, byVolume = false, printCalib = false;
            bool mergeCross = cfg.Settings.ArchiveMergeCrossVolume;
            bool optBlankLine = cfg.Settings.BuilderBlankLine, optArchiveBottom = cfg.Settings.ArchiveAtBottom;
            string printer = null, printToFile = null, volSel = null, shotPick = null, shotPickOut = null, shotZoom = null;
            string jsonOut = null, parseAll = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                switch (a)
                {
                    case "--parse": parseDir = Next(args, ref i); break;
                    case "--render": renderOut = Next(args, ref i); break;
                    case "--pdf": pdfOut = Next(args, ref i); break;
                    case "--calib": calibOut = Next(args, ref i); break;
                    case "--shot": shotOut = Next(args, ref i); break;
                    case "--shot-dlg": shotDlg = Next(args, ref i); break;
                    case "--source": parseDir = Next(args, ref i); break;
                    case "--builder": builder = Next(args, ref i); break;
                    case "--projects": projects = Next(args, ref i); break;
                    case "--archive": archive = Next(args, ref i); break;
                    case "--total": int.TryParse(Next(args, ref i), out total); break;
                    case "--mode": int.TryParse(Next(args, ref i), out mode); break;
                    case "--page": int.TryParse(Next(args, ref i), out page); break;
                    case "--dpi": int.TryParse(Next(args, ref i), out dpi); break;
                    case "--printer": printer = Next(args, ref i); break;
                    case "--printers": listPrinters = true; break;
                    case "--print": doPrint = true; break;
                    case "--print-calib": doPrint = true; printCalib = true; break;
                    case "--print-to-file": doPrint = true; printToFile = Next(args, ref i); break;
                    case "--no-guides": guides = false; break;
                    case "--by-volume": byVolume = true; break;
                    case "--merge-cross": mergeCross = true; break;
                    case "--no-blank-line": optBlankLine = false; break;
                    case "--archive-bottom": optArchiveBottom = true; break;
                    case "--volumes": volSel = Next(args, ref i); break;
                    case "--json": jsonOut = Next(args, ref i); break;
                    case "--parse-all": parseAll = Next(args, ref i); break;
                    case "--shot-zoom": shotZoom = Next(args, ref i); break;
                    case "--shot-pick": shotPick = Next(args, ref i);
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) shotPickOut = Next(args, ref i);
                        break;
                    case "--debug": Log.Verbose = true; break;
                    case "--help":
                    case "-h":
                        PrintUsage();
                        return 0;
                    default:
                        Console.WriteLine("未知参数: " + a);
                        PrintUsage();
                        return 2;
                }
            }

            if (!string.IsNullOrEmpty(shotPick))
            {
                try
                {
                    DiscSourceResult cr = DiscSourceParser.Parse(shotPick, cfg.Settings.IgnoreAudioVisual);
                    if (!cr.IsContainer || cr.Candidates.Count == 0)
                    {
                        Console.WriteLine("该目录不是批量目录（无候选）");
                        return 2;
                    }
                    using (System.Windows.Forms.Form f = ContainerPick.Build(shotPick, cr.Candidates))
                    {
                        f.Show();
                        System.Windows.Forms.Application.DoEvents();
                        System.Threading.Thread.Sleep(300);
                        System.Windows.Forms.Application.DoEvents();
                        f.Refresh();
                        using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(f.Width, f.Height))
                        {
                            f.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                            bmp.Save(shotPickOut, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        Console.WriteLine("已输出选择窗口截图: " + shotPickOut);
                        f.Close();
                    }
                    Environment.Exit(0);
                    return 0;
                }
                catch (Exception ex)
                {
                    Log.Error("批量目录截图失败", ex);
                    Console.WriteLine("失败: " + ex.Message);
                    return 1;
                }
            }

            if (!string.IsNullOrEmpty(parseAll))
            {
                // 批量体检：把「分类目录」下每个刻盘目录都解析一遍，结果写成 JSON 数组
                try
                {
                    string[] subs = Directory.GetDirectories(parseAll);
                    Array.Sort(subs, StringComparer.Ordinal);
                    List<object> all = new List<object>();
                    foreach (string d in subs)
                    {
                        string nm = Path.GetFileName(d);
                        if (cfg.Settings.IgnoreAudioVisual && nm.StartsWith("声像档案")) continue;
                        DiscSourceResult one = DiscSourceParser.Parse(d, cfg.Settings.IgnoreAudioVisual);
                        all.Add(BuildParseJson(one));
                    }
                    if (string.IsNullOrEmpty(jsonOut))
                    {
                        Console.WriteLine("目录数: " + all.Count);
                        return 0;
                    }
                    WriteJsonFile(jsonOut, all);
                    Console.WriteLine("已解析 " + all.Count + " 个目录 → " + jsonOut);
                    Environment.Exit(0);
                    return 0;
                }
                catch (Exception ex)
                {
                    Log.Error("批量解析失败", ex);
                    Console.WriteLine("失败: " + ex.Message);
                    return 1;
                }
            }

            if (!string.IsNullOrEmpty(shotDlg))
            {
                try
                {
                    using (SettingsForm dlg = new SettingsForm(cfg.Template))
                    {
                        dlg.Show();
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(400);
                        Application.DoEvents();
                        dlg.Refresh();
                        using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(dlg.Width, dlg.Height))
                        {
                            dlg.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, dlg.Width, dlg.Height));
                            bmp.Save(shotDlg, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        Console.WriteLine("已输出版式设置截图: " + shotDlg);
                        dlg.Close();
                    }
                    Environment.Exit(0);
                    return 0;
                }
                catch (Exception ex)
                {
                    Log.Error("版式设置截图失败", ex);
                    Console.WriteLine("失败: " + ex.Message);
                    return 1;
                }
            }

            if (!string.IsNullOrEmpty(shotZoom))
            {
                try
                {
                    using (MainForm mf = new MainForm())
                    {
                        mf.Show();
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(500);
                        mf.DebugSetPreview(true, 1.0f, 120f, -80f);   // 100% + 平移
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(300);
                        mf.Refresh();
                        using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(mf.Width, mf.Height))
                        {
                            mf.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, mf.Width, mf.Height));
                            bmp.Save(shotZoom, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        Console.WriteLine("已输出 100% 缩放截图: " + shotZoom);
                        mf.Close();
                    }
                    Environment.Exit(0);
                    return 0;
                }
                catch (Exception ex)
                {
                    Log.Error("缩放截图失败", ex);
                    Console.WriteLine("失败: " + ex.Message);
                    return 1;
                }
            }

            if (!string.IsNullOrEmpty(shotOut))
            {
                try
                {
                    using (MainForm mf = new MainForm())
                    {
                        mf.Show();
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(600);
                        Application.DoEvents();
                        mf.Refresh();
                        using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(mf.Width, mf.Height))
                        {
                            mf.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, mf.Width, mf.Height));
                            bmp.Save(shotOut, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        Console.WriteLine("已输出界面截图: " + shotOut);
                        mf.Close();
                    }
                    Environment.Exit(0);
                    return 0;
                }
                catch (Exception ex)
                {
                    Log.Error("界面截图失败", ex);
                    Console.WriteLine("失败: " + ex.Message);
                    return 1;
                }
            }

            if (listPrinters)
            {
                Console.WriteLine("--- 打印机 ---");
                foreach (string p in PrinterUtil.PrinterNames())
                {
                    PrinterSettingsInfo(p);
                }
            }

            cfg.Settings.CondenseMode = Math.Max(0, Math.Min(2, mode));

            SlipContent content = new SlipContent();
            content.Builder = builder != null ? builder : cfg.Settings.Builder;
            content.Projects = projects != null ? projects : cfg.Settings.Projects;
            content.ArchiveNo = archive != null ? archive : cfg.Settings.ArchiveNo;
            content.Total = Math.Max(1, total);

            if (!string.IsNullOrEmpty(parseDir))
            {
                DiscSourceResult r = DiscSourceParser.Parse(parseDir, cfg.Settings.IgnoreAudioVisual);
                Console.WriteLine("--- 解析结果 ---");
                Console.WriteLine("根目录    : " + r.Root);
                Console.WriteLine("来源      : " + r.Origin);
                Console.WriteLine("建设单位  : " + r.Builder);
                Console.WriteLine("项目名    : " + string.Join(" | ", r.Projects.ToArray()));
                int bomBefore = r.ArchiveNos.Count;
                string archShown = r.ArchiveText(mergeCross);
                int bomAfter = archShown.Length == 0 ? 0 : archShown.Split('、').Length;
                Console.WriteLine("档案号    : " + archShown
                    + (bomAfter < bomBefore
                        ? string.Format("（合并为 {0} 段{1}）", bomAfter,
                            r.Volumes.Count > 1 ? (mergeCross ? "，跨卷组" : "，仅限同一卷组内") : "")
                        : ""));
                if (r.IsContainer)
                {
                    Console.WriteLine("批量目录  : 是，共 " + r.Candidates.Count + " 个刻盘任务");
                    foreach (string c in r.Candidates) Console.WriteLine("            - " + c);
                }
                foreach (VolumeInfo v in r.Volumes) Console.WriteLine("卷组      : " + v);
                if (r.Ignored.Count > 0) Console.WriteLine("已忽略    : " + string.Join(" | ", r.Ignored.ToArray()));
                foreach (string w in r.Warnings) Console.WriteLine("警告      : " + w);

                if (!string.IsNullOrEmpty(jsonOut))
                {
                    try
                    {
                        WriteParseJson(jsonOut, r);
                        Console.WriteLine("已输出解析 JSON: " + jsonOut);
                    }
                    catch (Exception ex)
                    {
                        Log.Error("写解析 JSON 失败", ex);
                        Console.WriteLine("写解析 JSON 失败: " + ex.Message);
                    }
                }

                if (builder == null) content.Builder = r.Builder;
                List<VolumeInfo> selVols = new List<VolumeInfo>();
                if (volSel != null)
                {
                    foreach (string part in volSel.Split(','))
                    {
                        int idx;
                        if (!int.TryParse(part.Trim(), out idx)) continue;
                        if (idx >= 1 && idx <= r.Volumes.Count) selVols.Add(r.Volumes[idx - 1]);
                    }
                    Console.WriteLine("已选择卷组: " + string.Join(" | ", selVols.ConvertAll(delegate(VolumeInfo v) { return v.ToString(); }).ToArray()));
                }
                else
                {
                    selVols.AddRange(r.Volumes);
                }

                if (archive == null)
                {
                    if (selVols.Count > 0)
                        content.ArchiveNo = mergeCross
                            ? ArchiveRanges.Merge(selVols.ConvertAll(delegate(VolumeInfo v) { return v.ArchiveNo; }))
                            : ArchiveRanges.MergeWithinVolumes(selVols);
                    else
                        content.ArchiveNo = r.ArchiveText(mergeCross);
                }
                if (selVols.Count > 0) content.Volumes.AddRange(selVols);
                content.ByVolume = byVolume && selVols.Count > 0;

                if (projects == null && selVols.Count > 0)
                {
                    List<string> pn = new List<string>();
                    foreach (VolumeInfo v in selVols) pn.Add(v.Project);
                    string d2;
                    string cond2 = NameCondenser.Condense(pn, cfg.Settings.CondenseMode, out d2);
                    content.Projects = cond2;
                    Console.WriteLine("按选择精简  : " + cond2.Replace("\n", " / "));
                }
                if (projects == null)
                {
                    string detail;
                    content.Projects = NameCondenser.Condense(r.Projects, cfg.Settings.CondenseMode, out detail);
                    Console.WriteLine("精简结果  : " + content.Projects.Replace("\n", " / "));
                    Console.WriteLine("精简说明  : " + detail);
                }
            }

            if (!string.IsNullOrEmpty(parseDir))
            {
                cfg.Settings.SourcePath = parseDir;
                cfg.Settings.Builder = content.Builder;
                cfg.Settings.Projects = content.Projects;
                cfg.Settings.ArchiveNo = content.ArchiveNo;
                cfg.Settings.Total = content.Total;
                cfg.Settings.ByVolume = content.ByVolume;
                cfg.Settings.Volumes = new List<VolumeInfo>(content.Volumes);
                cfg.Save(cfgPath);
                Console.WriteLine("配置已更新: " + cfgPath);
            }

            bool hasContentArgs = parseDir != null || builder != null || projects != null || archive != null;
            if (string.IsNullOrEmpty(renderOut) && string.IsNullOrEmpty(pdfOut)
                && string.IsNullOrEmpty(calibOut) && !doPrint && !hasContentArgs)
            {
                if (!listPrinters)
                {
                    PrintUsage();
                    return 0;
                }
                return 0;
            }

            // 命令行里的排版选项只对本次生效，不写回配置
            bool savedBlank = cfg.Settings.BuilderBlankLine, savedArchBottom = cfg.Settings.ArchiveAtBottom;
            cfg.Settings.BuilderBlankLine = optBlankLine;
            cfg.Settings.ArchiveAtBottom = optArchiveBottom;
            List<PageModel> pages = LayoutCalc.BuildPages(cfg.Template, cfg.Settings, content);
            cfg.Settings.BuilderBlankLine = savedBlank;
            cfg.Settings.ArchiveAtBottom = savedArchBottom;
            Console.WriteLine("--- 排版 ---");
            int labelCount = (content.ByVolume && content.Volumes.Count > 0)
                ? content.Volumes.Count : Math.Max(1, content.Total);
            Console.WriteLine("张数 " + labelCount + "，页数 " + pages.Count
                + (content.ByVolume ? "（逐卷组模式）" : ""));
            foreach (PageModel pm in pages)
            {
                foreach (PlacedCircle pc in pm.Circles)
                {
                    Console.WriteLine(string.Format("第{0}页 [{1}] 字号 {2:0.##}pt 适配={3}",
                        pm.Index + 1, pc.Circle.Name, pc.Layout.FontPt, pc.Layout.Fits));
                    foreach (TextLine ln in pc.Layout.Header) Console.WriteLine("        " + ln);
                    if (pc.Layout.CountLine != null) Console.WriteLine("        " + pc.Layout.CountLine);
                }
            }

            int rc = 0;
            try
            {
                if (!string.IsNullOrEmpty(renderOut))
                {
                    List<PageModel> one = new List<PageModel>();
                    one.Add(pages[Math.Max(0, Math.Min(page, pages.Count - 1))]);
                    Exporter.SavePng(renderOut, cfg.Template, one, guides, dpi);
                    Console.WriteLine("已输出 PNG: " + renderOut);
                }
                if (!string.IsNullOrEmpty(pdfOut))
                {
                    Exporter.SavePdf(pdfOut, cfg.Template, pages, guides, dpi < 200 ? 200 : dpi);
                    Console.WriteLine("已输出 PDF: " + pdfOut);
                }
                if (!string.IsNullOrEmpty(calibOut))
                {
                    double pxPerMm = dpi / 25.4;
                    int w = (int)Math.Round(cfg.Template.PageWidth * pxPerMm);
                    int h = (int)Math.Round(cfg.Template.PageHeight * pxPerMm);
                    using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(w, h,
                        System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                    {
                        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                        {
                            g.Clear(System.Drawing.Color.White);
                            SheetRenderer.DrawCalibrationPage(g, cfg.Template, true, (float)pxPerMm, 0, 0);
                        }
                        bmp.Save(calibOut, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Console.WriteLine("已输出校准页 PNG: " + calibOut);
                }
                if (doPrint)
                {
                    PrinterUtil.PrintRequest req = new PrinterUtil.PrintRequest();
                    req.Template = cfg.Template;
                    req.Calibration = printCalib;
                    req.Pages = printCalib ? new List<PageModel>() : pages;
                    req.Settings = cfg.Settings;
                    req.PrinterName = printer != null ? printer : (string.IsNullOrEmpty(cfg.Settings.PrinterName)
                        ? PrinterUtil.DefaultPrinterName() : cfg.Settings.PrinterName);
                    req.PaperName = cfg.Settings.PaperName;
                    // 按「打印机 + 纸张」取微调；没记录过的机器自动套用基准微调
                    PrinterOffset po = cfg.EnsureOffset(req.PrinterName, req.PaperName);
                    req.OffsetX = printCalib ? 0 : po.X;
                    req.OffsetY = printCalib ? 0 : po.Y;
                    if (!printCalib)
                        Console.WriteLine(string.Format("微调: X={0:0.0} Y={1:0.0} mm（基准 {2:0.0}/{3:0.0}）",
                            po.X, po.Y, cfg.Settings.BaseOffsetX, cfg.Settings.BaseOffsetY));
                    // 与界面保持一致：默认不自动扣硬边距，免得命令行与 GUI 打出不同位置
                    req.AutoHardMargin = cfg.Settings.AutoHardMargin;
                    req.PrintToFile = printToFile;
                    string err;
                    if (PrinterUtil.Print(req, out err))
                        Console.WriteLine("已发送打印: " + req.PrinterName + (printCalib ? "（校准页）" : ""));
                    else { Console.WriteLine("打印失败: " + err); rc = 1; }
                }
            }
            catch (Exception ex)
            {
                Log.Error("命令行执行失败", ex);
                Console.WriteLine("失败: " + ex.Message);
                rc = 1;
            }
            Console.WriteLine("日志: " + Log.FilePath);
            return rc;
        }

        private static void PrinterSettingsInfo(string name)
        {
            try
            {
                List<string> papers = new List<string>();
                foreach (System.Drawing.Printing.PaperSize p in PrinterUtil.PapersOf(name))
                    papers.Add(p.PaperName);
                string hm = "";
                try
                {
                    System.Drawing.Printing.PrinterSettings ps = new System.Drawing.Printing.PrinterSettings();
                    ps.PrinterName = name;
                    System.Drawing.Printing.PageSettings dflt = ps.DefaultPageSettings;
                    hm = string.Format("   硬边距 X={0:0.0} Y={1:0.0} mm", dflt.HardMarginX / 100.0 * 25.4, dflt.HardMarginY / 100.0 * 25.4);
                }
                catch (Exception ex) { hm = "  (硬边距读取失败: " + ex.Message + ")"; }
                Console.WriteLine("  " + name + "   纸张数 " + papers.Count + hm
                    + "   属性页=" + PrinterUtil.PropertiesDialogSize(name) + " 字节");
            }
            catch (Exception ex)
            {
                Console.WriteLine("  " + name + "   (读取失败: " + ex.Message + ")");
            }
        }

        /// <summary>把解析结果写成 JSON（给抽查脚本/测试做机器比对用）</summary>
        private static void WriteParseJson(string path, DiscSourceResult r)
        {
            List<object> one = new List<object>();
            one.Add(BuildParseJson(r));
            WriteJsonFile(path, one);
        }

        private static void WriteJsonFile(string path, object payload)
        {
            System.Web.Script.Serialization.JavaScriptSerializer ser =
                new System.Web.Script.Serialization.JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            File.WriteAllText(path, ser.Serialize(payload), new UTF8Encoding(true));
        }

        private static Dictionary<string, object> BuildParseJson(DiscSourceResult r)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["root"] = r.Root;
            d["name"] = Path.GetFileName(r.Root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            d["origin"] = r.Origin;
            d["builder"] = r.Builder;
            d["isContainer"] = r.IsContainer;
            d["projects"] = new List<string>(r.Projects);
            d["archiveNos"] = new List<string>(r.ArchiveNos);
            d["archiveText"] = r.ArchiveNoText;
            d["mergedArchiveText"] = r.MergedArchiveText;
            d["warnings"] = new List<string>(r.Warnings);
            d["ignored"] = new List<string>(r.Ignored);
            d["candidates"] = new List<string>(r.Candidates);

            List<object> vols = new List<object>();
            foreach (VolumeInfo v in r.Volumes)
            {
                Dictionary<string, object> vo = new Dictionary<string, object>();
                vo["project"] = v.Project;
                vo["archiveNo"] = v.ArchiveNo;
                vo["ranges"] = new List<string>(v.Ranges);
                vols.Add(vo);
            }
            d["volumes"] = vols;
            return d;
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length) return "";
            i++;
            return args[i];
        }

        private static void PrintUsage()
        {
            Console.WriteLine("光盘贴纸打印器 diskLabel 1.0 —— 命令行/调试接口");
            Console.WriteLine("  --parse  <目录>      解析刻盘目录并输出结果");
            Console.WriteLine("  --parse-all <目录>   解析目录下每个刻盘目录，写 JSON 数组（配合 --json）");
            Console.WriteLine("  --render <out.png>   渲染 A4 页面为 PNG（--dpi 指定，默认 200）");
            Console.WriteLine("  --pdf    <out.pdf>   导出 PDF（多页）");
            Console.WriteLine("  --calib  <out.png>   渲染校准页 PNG");
            Console.WriteLine("  --printers           列出打印机与纸张数量");
            Console.WriteLine("  --print              直接打印（--printer 指定打印机）");
            Console.WriteLine("  --source <目录>      同 --parse，用于填充内容");
            Console.WriteLine("  --builder/--projects/--archive <文本>  手填内容");
            Console.WriteLine("  --total <n>          总张数（默认取配置）");
            Console.WriteLine("  --page <n>           渲染第 n 页（0 起）");
            Console.WriteLine("  --no-guides          不画定位框");
            Console.WriteLine("  --json   <out.json>  把解析结果写成 JSON（供抽查脚本比对）");
            Console.WriteLine("  --debug              详细日志");
            Console.WriteLine("不带任何 -- 参数时启动图形界面。");
        }
    }
}












