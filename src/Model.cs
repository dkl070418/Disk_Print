using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DiskLabel
{
    // ======================= 配置模型 =======================

    public class CircleSpec
    {
        public string Name { get; set; }
        public double CX { get; set; }
        public double CY { get; set; }
        public double D { get; set; }
        public bool Print { get; set; }

        public CircleSpec() { }
        public CircleSpec(string name, double cx, double cy, double d, bool print)
        {
            Name = name; CX = cx; CY = cy; D = d; Print = print;
        }
        public CircleSpec Clone()
        {
            return new CircleSpec(Name, CX, CY, D, Print);
        }
    }

    public class StripSpec
    {
        public string Name { get; set; }
        public double CX { get; set; }
        public double CY { get; set; }
        public double W { get; set; }
        public double H { get; set; }
        public bool Print { get; set; }

        public StripSpec() { }
        public StripSpec(string name, double cx, double cy, double w, double h, bool print)
        {
            Name = name; CX = cx; CY = cy; W = w; H = h; Print = print;
        }
        public StripSpec Clone()
        {
            return new StripSpec(Name, CX, CY, W, H, Print);
        }
    }

    public class TemplateConfig
    {
        public double PageWidth { get; set; }
        public double PageHeight { get; set; }
        public List<CircleSpec> Circles { get; set; }
        public List<StripSpec> Strips { get; set; }
        public string FontName { get; set; }
        public double BaseFontPt { get; set; }
        public double MinFontPt { get; set; }
        public double MaxFontPt { get; set; }
        /// <summary>文字块中心相对圆心 Y 偏移（mm，负值在上方）</summary>
        public double HeaderCenterOffset { get; set; }
        public double LineHeightFactor { get; set; }
        /// <summary>「第X张，共X张」相对圆心 Y 偏移（mm）</summary>
        public double CountLineOffset { get; set; }
        /// <summary>文字距圆的边缘安全距离（mm）</summary>
        public double SafeMargin { get; set; }
        /// <summary>中心孔（HUB 穿孔）直径 mm，0 = 没有孔</summary>
        public double HubHoleD { get; set; }
        /// <summary>中心内圈（压线/内圈）直径 mm，0 = 没有；文字同时避开内孔与内圈</summary>
        public double HubRingD { get; set; }

        /// <summary>
        /// 扫描件坐标 → 纸张真实坐标的系统偏差（mm）。
        /// 2026-12-09 用户实测：不管换哪台打印机，内容都整体偏右下 3.8 × 2.9 mm；
        /// 说明偏差来自「圆心是从扫描件上量的」（扫描时纸张在玻璃板上就偏了这么多），
        /// 而不是某台打印机的原点问题 —— 所以把它直接折进圆心坐标，PDF/预览/打印就都对齐了。
        /// 以后重新扫描量圆心时，把这个常数归零即可。
        /// </summary>
        public const double ScanShiftX = -3.8;
        public const double ScanShiftY = -2.9;

        public static TemplateConfig CreateDefault()
        {
            TemplateConfig t = new TemplateConfig();
            t.PageWidth = 210.0;
            t.PageHeight = 297.0;
            t.FontName = "宋体";
            t.BaseFontPt = 12.0;
            t.MinFontPt = 6.5;
            t.MaxFontPt = 16.0;
            t.HeaderCenterOffset = -33.0;
            t.LineHeightFactor = 1.28;
            t.CountLineOffset = 45.5;
            t.SafeMargin = 2.5;
            t.HubHoleD = 15.0;   // 实测：盘片中心穿孔约 ⌀15（第二张扫描件）
            t.HubRingD = 46.0;   // 实测：中心内圈压线约 ⌀46
            t.Circles = new List<CircleSpec>();
            // 扫描件量到的圆心是 (105.12, 82.42) / (105.12, 215.44)、直径 ⌀118；
            // 直径按用户实物复核取 ⌀120；圆心加上扫描偏差（ScanShift）才是纸张上的真实位置。
            t.Circles.Add(new CircleSpec("上圆", 105.12 + ScanShiftX, 82.42 + ScanShiftY, 120.0, true));
            t.Circles.Add(new CircleSpec("下圆", 105.12 + ScanShiftX, 215.44 + ScanShiftY, 120.0, true));
            t.Strips = new List<StripSpec>();
            t.Strips.Add(new StripSpec("左方", 24.50 + ScanShiftX, 148.80 + ScanShiftY, 26.30, 80.90, false));
            t.Strips.Add(new StripSpec("右方", 185.70 + ScanShiftX, 149.00 + ScanShiftY, 26.20, 81.00, false));
            return t;
        }

        public void Repair()
        {
            if (PageWidth < 50) PageWidth = 210;
            if (PageHeight < 50) PageHeight = 297;
            if (string.IsNullOrEmpty(FontName)) FontName = "宋体";
            if (BaseFontPt <= 0) BaseFontPt = 12;
            if (MinFontPt <= 0) MinFontPt = 6.5;
            if (MaxFontPt <= 0) MaxFontPt = 16;
            if (LineHeightFactor <= 0) LineHeightFactor = 1.28;
            if (SafeMargin < 0) SafeMargin = 2.5;
            if (HubHoleD < 0) HubHoleD = 0;
            if (HubHoleD > 90) HubHoleD = 90;
            if (HubRingD < 0) HubRingD = 0;
            if (HubRingD > 100) HubRingD = 100;
            if (HubRingD > 0 && HubRingD < HubHoleD) HubRingD = HubHoleD;
            if (Circles == null) Circles = new List<CircleSpec>();
            if (Circles.Count == 0)
            {
                Circles.Add(new CircleSpec("上圆", 105.12 + ScanShiftX, 82.42 + ScanShiftY, 120.0, true));
                Circles.Add(new CircleSpec("下圆", 105.12 + ScanShiftX, 215.44 + ScanShiftY, 120.0, true));
            }
            if (Strips == null) Strips = new List<StripSpec>();
            if (Strips.Count == 0)
            {
                Strips.Add(new StripSpec("左方", 24.50 + ScanShiftX, 148.80 + ScanShiftY, 26.30, 80.90, false));
                Strips.Add(new StripSpec("右方", 185.70 + ScanShiftX, 149.00 + ScanShiftY, 26.20, 81.00, false));
            }
        }
    }

    public class AppSettings
    {
        public string SourcePath { get; set; }
        public string Builder { get; set; }
        public string Projects { get; set; }
        public string ArchiveNo { get; set; }
        public string DiscNo { get; set; }
        public int Total { get; set; }
        public string PrinterName { get; set; }
        public string PaperName { get; set; }
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public bool ShowGuides { get; set; }
        public bool PrintGuides { get; set; }
        public bool IgnoreAudioVisual { get; set; }
        public bool ChineseNumbers { get; set; }
        /// <summary>0=原样 1=保守 2=激进</summary>
        public int CondenseMode { get; set; }
        public bool OnlyCurrentPage { get; set; }
        /// <summary>每个卷组单独一张盘（按勾选的项目出张数），而不是全部合并成一张</summary>
        public bool ByVolume { get; set; }
        /// <summary>上次扫描到的卷组（项目名 + 号段），下次启动直接可用</summary>
        public List<VolumeInfo> Volumes { get; set; }
        /// <summary>号段是否跨卷组合并；false（默认）= 只在同一卷组内合并</summary>
        public bool ArchiveMergeCrossVolume { get; set; }
        /// <summary>打印时自动扣掉驱动报告的可打印区硬边距（默认开）</summary>
        public bool AutoHardMargin { get; set; }
        /// <summary>建设单位与项目名称之间空一行（空间够时才加，默认开）</summary>
        public bool BuilderBlankLine { get; set; }
        /// <summary>档案号下置到「第X张」上方（上半部分留给单位与项目名），默认关</summary>
        public bool ArchiveAtBottom { get; set; }
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public bool WindowMaximized { get; set; }
        /// <summary>
        /// 基准微调（mm）：每台打印机/每种纸张的默认值。
        /// 2026-12-09 起，原先靠它补的 -3.8/-2.9 已经折进模板圆心坐标（TemplateConfig.ScanShift），
        /// 所以默认回到 0；留着这个字段是为了将来贴纸换批次时还能给所有打印机一个共同起点。
        /// </summary>
        public double BaseOffsetX { get; set; }
        public double BaseOffsetY { get; set; }

        public static AppSettings CreateDefault()
        {
            AppSettings s = new AppSettings();
            s.Total = 1;
            s.BaseOffsetX = 0;
            s.BaseOffsetY = 0;
            s.OffsetX = 0;
            s.OffsetY = 0;
            s.ShowGuides = true;
            s.PrintGuides = false;
            s.IgnoreAudioVisual = true;
            s.ChineseNumbers = true;
            s.CondenseMode = 1;
            s.ByVolume = false;
            s.Volumes = new List<VolumeInfo>();
            s.ArchiveMergeCrossVolume = false;
            s.AutoHardMargin = false;   // 各驱动差异大，默认按实测微调
            s.BuilderBlankLine = true;
            s.ArchiveAtBottom = false;
            s.WindowWidth = 1360;
            s.WindowHeight = 900;
            s.WindowMaximized = true;
            s.DiscNo = "";
            s.Builder = "";
            s.Projects = "";
            s.ArchiveNo = "";
            s.SourcePath = "";
            s.PrinterName = "";
            s.PaperName = "A4";
            return s;
        }
    }

    public class PrinterOffset
    {
        public string Printer { get; set; }
        public string Paper { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
    }

    public class HistoryEntry
    {
        public string Time { get; set; }
        public string DiscNo { get; set; }
        public string Builder { get; set; }
        public string Projects { get; set; }
        public string ArchiveNo { get; set; }
        public int Total { get; set; }
        public string Printer { get; set; }
        public string Paper { get; set; }
        public string Source { get; set; }
        public string Action { get; set; }
    }

    public class AppConfig
    {
        public string Version { get; set; }
        /// <summary>配置结构版本：老配置读进来后按版本迁移新字段的默认值</summary>
        public int CfgVersion { get; set; }
        public TemplateConfig Template { get; set; }
        public AppSettings Settings { get; set; }
        public List<PrinterOffset> PrinterOffsets { get; set; }
        public List<HistoryEntry> History { get; set; }

        public static AppConfig Load(string path)
        {
            AppConfig cfg = null;
            bool loadedFromFile = File.Exists(path);
            try
            {
                if (loadedFromFile)
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    ser.MaxJsonLength = int.MaxValue;
                    cfg = ser.Deserialize<AppConfig>(json);
                    if (cfg != null) Log.Info("配置已加载: {0}", path);
                }
            }
            catch (Exception ex)
            {
                Log.Error("配置加载失败，改用默认值: " + ex.Message, ex);
                TryBackup(path);
            }
            if (cfg == null) cfg = new AppConfig();
            if (!loadedFromFile) cfg.CfgVersion = 4;   // 新配置直接是最新结构，不走迁移
            if (cfg.Template == null) cfg.Template = TemplateConfig.CreateDefault();
            cfg.Template.Repair();
            if (cfg.Settings == null) cfg.Settings = AppSettings.CreateDefault();
            if (cfg.Settings.Volumes == null) cfg.Settings.Volumes = new List<VolumeInfo>();
            if (cfg.PrinterOffsets == null) cfg.PrinterOffsets = new List<PrinterOffset>();
            if (cfg.History == null) cfg.History = new List<HistoryEntry>();
            if (cfg.CfgVersion < 2)
            {
                // v2 起：单位与项目名之间默认空一行（老配置里没有这个字段）
                cfg.Settings.BuilderBlankLine = true;
                cfg.CfgVersion = 2;
                Log.Info("配置已迁移到 v2：建设单位与项目名之间默认空一行");
            }
            if (cfg.CfgVersion < 4)
            {
                // v4：原先靠「基准微调 -3.8/-2.9」补的那点偏移，折进模板圆心坐标；
                // 各打印机微调里含的同一份量要扣掉，免得折两次（总补偿量保持不变）。
                if (loadedFromFile)
                {
                    bool hadBase = cfg.Settings.BaseOffsetX != 0 || cfg.Settings.BaseOffsetY != 0;
                    double oldX = hadBase ? cfg.Settings.BaseOffsetX : -3.8;
                    double oldY = hadBase ? cfg.Settings.BaseOffsetY : -2.9;
                    if (oldX != 0 || oldY != 0)
                    {
                        foreach (PrinterOffset po in cfg.PrinterOffsets)
                        {
                            po.X -= oldX;
                            po.Y -= oldY;
                        }
                        cfg.Settings.OffsetX -= oldX;
                        cfg.Settings.OffsetY -= oldY;
                    }
                    foreach (CircleSpec c in cfg.Template.Circles)
                    {
                        c.CX += TemplateConfig.ScanShiftX;
                        c.CY += TemplateConfig.ScanShiftY;
                    }
                    foreach (StripSpec st in cfg.Template.Strips)
                    {
                        st.CX += TemplateConfig.ScanShiftX;
                        st.CY += TemplateConfig.ScanShiftY;
                    }
                    Log.Info("配置已迁移到 v4：圆心折入扫描偏差 ({0:0.0}, {1:0.0}) mm，微调扣回 {2:0.0}/{3:0.0}",
                        TemplateConfig.ScanShiftX, TemplateConfig.ScanShiftY, oldX, oldY);
                }
                cfg.Settings.BaseOffsetX = 0;
                cfg.Settings.BaseOffsetY = 0;
                cfg.CfgVersion = 4;
            }

            if (cfg.Settings.WindowWidth <= 0)
            {
                cfg.Settings.WindowWidth = 1360;
                cfg.Settings.WindowHeight = 900;
                cfg.Settings.WindowMaximized = true;      // 旧配置没有这些字段时，默认最大化
            }
            return cfg;
        }

        private static void TryBackup(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Copy(path, path + ".bad-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
            }
            catch { }
        }

        public void Save(string path)
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                string json = ser.Serialize(this);
                // 简单美化：把 ',' 后断行会让手工看配置更轻松，但 JSON 反序列化不受影响
                File.WriteAllText(path, json, new UTF8Encoding(false));
                Log.Debug("配置已保存: {0} ({1} 字节)", path, json.Length);
            }
            catch (Exception ex)
            {
                Log.Error("配置保存失败: " + ex.Message, ex);
            }
        }

        public PrinterOffset FindOffset(string printer, string paper)
        {
            foreach (PrinterOffset p in PrinterOffsets)
            {
                if (string.Equals(p.Printer, printer, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(p.Paper, paper, StringComparison.OrdinalIgnoreCase))
                    return p;
            }
            return null;
        }

        public PrinterOffset EnsureOffset(string printer, string paper)
        {
            PrinterOffset p = FindOffset(printer, paper);
            if (p == null)
            {
                p = new PrinterOffset();
                p.Printer = printer;
                p.Paper = paper;
                // 新打印机/纸张：先用基准微调，个别机器偏了再自己改数字
                p.X = Settings != null ? Settings.BaseOffsetX : 0;
                p.Y = Settings != null ? Settings.BaseOffsetY : 0;
                PrinterOffsets.Add(p);
                Log.Info("新打印机/纸张按基准微调: {0} / {1} = X{2:0.0} Y{3:0.0} mm", printer, paper, p.X, p.Y);
            }
            return p;
        }
    }

    // ======================= 光盘目录解析 =======================

    /// <summary>一个卷组（= 一张盘的档案内容）：项目名 + 该卷组的号段</summary>
    public class VolumeInfo
    {
        public string Project { get; set; }
        public string ArchiveNo { get; set; }
        /// <summary>该卷组的原始号段（合并前），便于核对与日志</summary>
        public List<string> Ranges { get; set; }
        public VolumeInfo() { Project = ""; ArchiveNo = ""; Ranges = new List<string>(); }
        public VolumeInfo(string project, string archiveNo)
        {
            Project = project == null ? "" : project;
            ArchiveNo = archiveNo == null ? "" : archiveNo;
            Ranges = new List<string>();
        }
        public VolumeInfo(string project, string archiveNo, List<string> ranges)
        {
            Project = project == null ? "" : project;
            ArchiveNo = archiveNo == null ? "" : archiveNo;
            Ranges = ranges == null ? new List<string>() : new List<string>(ranges);
        }
        public override string ToString()
        {
            return Project + (ArchiveNo.Length > 0 ? "  │  " + ArchiveNo : "");
        }
    }

    /// <summary>号段范围工具：把连续/重叠的「起-止」合并成一段</summary>
    public static class ArchiveRanges
    {
        private static readonly Regex OneRange = new Regex(@"^\s*(\d{4,})\s*[-－—~]\s*(\d{4,})\s*$");
        private static readonly Regex OneNumber = new Regex(@"^\s*(\d{4,})\s*$");

        /// <summary>把 ["1804233-1804240","1804241-1804255"] 合并成 "1804233-1804255"</summary>
        public static string Merge(IEnumerable<string> items)
        {
            List<long> starts = new List<long>();
            List<long> ends = new List<long>();
            List<string> others = new List<string>();

            foreach (string raw in items)
            {
                string s = (raw == null ? "" : raw.Trim());
                if (s.Length == 0) continue;
                // 一段里可能自己就带「、」，先拆开
                foreach (string part in s.Split('、'))
                {
                    string p = part.Trim();
                    if (p.Length == 0) continue;
                    Match m = OneRange.Match(p);
                    if (m.Success)
                    {
                        starts.Add(long.Parse(m.Groups[1].Value));
                        ends.Add(long.Parse(m.Groups[2].Value));
                        continue;
                    }
                    Match m2 = OneNumber.Match(p);
                    if (m2.Success)
                    {
                        starts.Add(long.Parse(m2.Groups[1].Value));
                        ends.Add(long.Parse(m2.Groups[1].Value));
                        continue;
                    }
                    if (!others.Contains(p)) others.Add(p);
                }
            }

            List<string> outp = new List<string>();
            int n = starts.Count;
            if (n > 0)
            {
                long[] sa = starts.ToArray();
                long[] ea = ends.ToArray();
                Array.Sort(sa, ea);                        // 按起点排序（ends 跟着走）
                long curS = sa[0], curE = ea[0];
                for (int i = 1; i < n; i++)
                {
                    if (sa[i] <= curE + 1) { if (ea[i] > curE) curE = ea[i]; }
                    else
                    {
                        outp.Add(curS == curE ? curS.ToString() : curS + "-" + curE);
                        curS = sa[i]; curE = ea[i];
                    }
                }
                outp.Add(curS == curE ? curS.ToString() : curS + "-" + curE);
            }
            foreach (string o in others) outp.Add(o);
            return string.Join("、", outp.ToArray());
        }

        /// <summary>按卷组分别合并（跨卷组不合并），卷组之间仍用「、」连接</summary>
        public static string MergeWithinVolumes(IEnumerable<VolumeInfo> volumes)
        {
            List<string> parts = new List<string>();
            foreach (VolumeInfo v in volumes)
            {
                string m = Merge(new string[] { v.ArchiveNo });
                if (m.Length > 0) parts.Add(m);
            }
            return string.Join("、", parts.ToArray());
        }

        /// <summary>把号段文本拆成「起,止」对，用于判断某号段是否已被收录</summary>
        public static List<long[]> ParseRanges(IEnumerable<string> items)
        {
            List<long[]> list = new List<long[]>();
            foreach (string raw in items)
            {
                string s = (raw == null ? "" : raw.Trim());
                if (s.Length == 0) continue;
                foreach (string part in s.Split('、'))
                {
                    string p = part.Trim();
                    if (p.Length == 0) continue;
                    Match m = OneRange.Match(p);
                    if (m.Success)
                    {
                        list.Add(new long[] { long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value) });
                        continue;
                    }
                    Match m2 = OneNumber.Match(p);
                    if (m2.Success)
                    {
                        long v = long.Parse(m2.Groups[1].Value);
                        list.Add(new long[] { v, v });
                    }
                }
            }
            return list;
        }

        /// <summary>合并并返回合并前后的段数，用于日志</summary>
        public static int MergeCount(IEnumerable<string> items)
        {
            int before = 0;
            foreach (string s in items)
                if (s != null && s.Trim().Length > 0) before++;
            string m = Merge(items);
            if (m.Length == 0) return 0;
            return m.Split('、').Length;
        }
    }

    public class DiscSourceResult
    {
        public string Root { get; set; }
        public string Builder { get; set; }
        public List<string> Projects { get; set; }
        public List<string> ArchiveNos { get; set; }
        public string Origin { get; set; }
        public List<string> Ignored { get; set; }
        public List<string> BomDirs { get; set; }
        public List<string> Warnings { get; set; }
        /// <summary>卷组列表（项目名 + 号段），供「每个卷组一张盘」使用</summary>
        public List<VolumeInfo> Volumes { get; set; }
        /// <summary>卷组已经按子任务配好（不再由 BuildVolumes 重新推断）</summary>
        public bool VolumesBuilt { get; set; }
        /// <summary>这个目录本身不是一张盘，而是批量任务目录</summary>
        public bool IsContainer { get; set; }
        /// <summary>批量目录下的候选刻盘目录（完整路径）</summary>
        public List<string> Candidates { get; set; }

        public DiscSourceResult()
        {
            Projects = new List<string>();
            ArchiveNos = new List<string>();
            Ignored = new List<string>();
            BomDirs = new List<string>();
            Warnings = new List<string>();
            Volumes = new List<VolumeInfo>();
            Candidates = new List<string>();
            Builder = "";
            Origin = "";
            Root = "";
        }

        public string ArchiveNoText
        {
            get { return string.Join("、", ArchiveNos.ToArray()); }
        }

        /// <summary>合并连续号段后的档案号文本（跨卷组也合并）</summary>
        public string MergedArchiveText
        {
            get
            {
                string merged = ArchiveRanges.Merge(ArchiveNos);
                return merged.Length > 0 ? merged : ArchiveNoText;
            }
        }

        /// <summary>按「是否跨卷组合并」取档案号文本</summary>
        public string ArchiveText(bool crossVolume)
        {
            if (crossVolume) return MergedArchiveText;
            string within = ArchiveRanges.MergeWithinVolumes(Volumes);
            return within.Length > 0 ? within : ArchiveNoText;
        }
    }

    public static class DiscSourceParser
    {
        private static readonly Regex BomRegex = new Regex(@"^\s*(\d{6,})\s*[-－—~]\s*(\d{6,})\s*$");
        private static readonly Regex SeriesTail = new Regex(@"[（(]\s*系列\s*[）)]\s*$");

        public static DiscSourceResult Parse(string root, bool ignoreAudioVisual)
        {
            return Parse(root, ignoreAudioVisual, 0);
        }

        private static DiscSourceResult Parse(string root, bool ignoreAudioVisual, int depth)
        {
            DiscSourceResult r = new DiscSourceResult();
            r.Root = root;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                r.Warnings.Add("目录不存在: " + (root == null ? "" : root));
                Log.Warn("扫描失败，目录不存在: {0}", root);
                return r;
            }
            Log.Info("开始扫描目录: {0} (忽略声像档案={1})", root, ignoreAudioVisual);
            try
            {
                // 只在根目录找 CatalogData.js：子目录里的 JS 属于别的项目，不能借用
                string js = FindRootCatalogJs(root);
                if (js != null)
                {
                    ParseFromJs(js, r);
                    r.Origin = "CatalogData.js";
                    CollectBomDirs(root, ignoreAudioVisual, r);
                    FillArchiveNosFromDirs(r);
                    // 目录表可能漏收录子任务：磁盘上有号段但表里没有的，补成独立卷组
                    ReconcileJsTasks(root, ignoreAudioVisual, r);
                }
                else
                {
                    ParseFromFolderName(root, r);
                    r.Origin = "文件夹名";
                    // 「XX（系列）」父目录：每个自带号段目录/mdb 的子目录各自是一张盘
                    bool split = TrySplitSeriesTasks(root, ignoreAudioVisual, r, depth);
                    if (!split && (r.Builder.Length == 0 || r.Projects.Count == 0))
                    {
                        // 名字拆不开 → 很可能是个「批量刻盘任务」目录
                        CollectCandidates(root, ignoreAudioVisual, r);
                        if (r.Candidates.Count == 1 && depth < 2)
                        {
                            // 只有一个子目录（常见于「XX（系列）」父目录）→ 直接进去解析
                            string only = r.Candidates[0];
                            Log.Info("目录下只有 1 个子任务，自动进入: {0}", only);
                            DiscSourceResult sub = Parse(only, ignoreAudioVisual, depth + 1);
                            r.Builder = sub.Builder;
                            r.Projects = sub.Projects;
                            r.ArchiveNos = sub.ArchiveNos;
                            r.Volumes = sub.Volumes;
                            r.BomDirs = sub.BomDirs;
                            r.Ignored = sub.Ignored;
                            r.Origin = sub.Origin;
                            r.Warnings.RemoveAll(delegate(string w) { return w.IndexOf("无法拆分建设单位", StringComparison.Ordinal) >= 0; });
                            r.Warnings.AddRange(sub.Warnings);
                            r.Warnings.Add("目录名不含建设单位，已自动进入唯一的子目录：" + Path.GetFileName(only));
                            Log.Info("自动下钻结果: 建设单位={0} 项目={1} 号段={2}",
                                r.Builder, string.Join(" / ", r.Projects.ToArray()), r.ArchiveNoText);
                            return r;
                        }
                        if (r.Candidates.Count > 0)
                        {
                            r.IsContainer = true;
                            r.Builder = "";
                            r.Projects.Clear();
                            r.ArchiveNos.Clear();
                            r.Origin = "批量目录";
                            r.Warnings.RemoveAll(delegate(string w) { return w.IndexOf("无法拆分建设单位", StringComparison.Ordinal) >= 0; });
                            r.Warnings.Add(string.Format("这个目录下有 {0} 个刻盘任务，请选一个再扫描", r.Candidates.Count));
                            Log.Info("识别为批量目录，共 {0} 个刻盘任务", r.Candidates.Count);
                        }
                        else
                        {
                            string sub = FindCatalogJs(root, ignoreAudioVisual, r);
                            if (sub != null)
                            {
                                ParseFromJs(sub, r);
                                r.Origin = "CatalogData.js";
                                r.Warnings.Add("根目录没有 CatalogData.js，退用了子目录的: " + sub);
                            }
                        }
                    }
                    if (!r.IsContainer && !r.VolumesBuilt)
                    {
                        CollectBomDirs(root, ignoreAudioVisual, r);
                        FillArchiveNosFromDirs(r);
                    }
                }
                if (!r.IsContainer) BuildVolumes(r);
            }
            catch (Exception ex)
            {
                r.Warnings.Add("解析异常: " + ex.Message);
                Log.Error("解析目录异常", ex);
            }
            Log.Info("扫描结果: 建设单位={0} | 项目名={1} | 号段={2} | 来源={3}",
                r.Builder, string.Join(" / ", r.Projects.ToArray()), r.ArchiveNoText, r.Origin);
            foreach (string w in r.Warnings) Log.Warn("解析提示: {0}", w);
            foreach (string d in r.Ignored) Log.Info("已忽略目录: {0}", d);
            return r;
        }

        /// <summary>只看根目录的 CatalogData.js（子目录的不算，避免拿错项目）</summary>
        private static string FindRootCatalogJs(string root)
        {
            string[] files;
            try { files = Directory.GetFiles(root, "*.js", SearchOption.TopDirectoryOnly); }
            catch (Exception ex) { Log.Warn("枚举根目录 js 失败: {0}", ex.Message); return null; }
            foreach (string f in files)
            {
                try
                {
                    if (ReadHead(f, 4096).IndexOf("卷组目录表", StringComparison.Ordinal) >= 0)
                    {
                        Log.Debug("根目录目录数据: {0}", f);
                        return f;
                    }
                }
                catch (Exception ex) { Log.Warn("读取 {0} 失败: {1}", f, ex.Message); }
            }
            return null;
        }

        private static string FindCatalogJs(string root, bool ignoreAv, DiscSourceResult r)
        {
            List<string> candidates = new List<string>();
            try
            {
                candidates.AddRange(Directory.GetFiles(root, "*.js", SearchOption.TopDirectoryOnly));
            }
            catch (Exception ex) { Log.Warn("枚举根目录 js 失败: {0}", ex.Message); }

            // 没有就往下找一层（跳过声像档案）
            if (candidates.Count == 0)
            {
                try
                {
                    foreach (string d in Directory.GetDirectories(root))
                    {
                        string nm = Path.GetFileName(d);
                        if (ignoreAv && nm.StartsWith("声像档案")) continue;
                        candidates.AddRange(Directory.GetFiles(d, "*.js", SearchOption.TopDirectoryOnly));
                    }
                }
                catch (Exception ex) { Log.Warn("枚举子目录 js 失败: {0}", ex.Message); }
            }
            if (candidates.Count == 0) return null;

            string best = null;
            foreach (string f in candidates)
            {
                try
                {
                    string head = ReadHead(f, 4096);
                    if (head.IndexOf("卷组目录表", StringComparison.Ordinal) >= 0) { best = f; break; }
                }
                catch (Exception ex) { Log.Warn("读取 {0} 失败: {1}", f, ex.Message); }
            }
            if (best == null) best = candidates[0];
            Log.Debug("选用目录数据文件: {0}", best);
            return best;
        }

        private static string ReadHead(string path, int chars)
        {
            using (StreamReader sr = new StreamReader(path, Encoding.UTF8, true))
            {
                char[] buf = new char[chars];
                int n = sr.Read(buf, 0, chars);
                return new string(buf, 0, n);
            }
        }

        private static void ParseFromJs(string path, DiscSourceResult r)
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            string body = text.Trim();
            Match m = Regex.Match(body, @"^\s*(?:const|var|let)\s+[\w$]+\s*=");
            if (m.Success) body = body.Substring(m.Index + m.Length).Trim();
            body = body.TrimEnd();
            if (body.EndsWith(";")) body = body.Substring(0, body.Length - 1).Trim();

            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            object obj = ser.DeserializeObject(body);
            Dictionary<string, object> dict = obj as Dictionary<string, object>;
            if (dict == null)
            {
                r.Warnings.Add("CatalogData.js 顶层不是对象");
                ParseFromFolderName(r.Root, r);
                return;
            }

            int groups = 0;
            foreach (KeyValuePair<string, object> kv in dict)
            {
                if (kv.Key.IndexOf("卷组目录表", StringComparison.Ordinal) < 0) continue;
                object[] arr = kv.Value as object[];
                if (arr == null) continue;
                string keyNo = kv.Key.Substring(kv.Key.IndexOf('_') + 1);
                foreach (object o in arr)
                {
                    Dictionary<string, object> g = o as Dictionary<string, object>;
                    if (g == null) continue;
                    groups++;
                    string builder = GetStr(g, "建设单位");
                    if (builder.Length == 0) builder = GetStr(g, "档案移交单位");
                    string project = GetStr(g, "项目名称");
                    string no = GetStr(g, "档案组号");
                    if (no.Length == 0) no = keyNo;
                    if (r.Builder.Length == 0 && builder.Length > 0) r.Builder = builder;
                    else if (builder.Length > 0 && !string.Equals(builder, r.Builder))
                        r.Warnings.Add("存在不同的建设单位: " + builder + "（以第一个为准）");
                    if (project.Length > 0 && !r.Projects.Contains(project)) r.Projects.Add(project);
                    if (no.Length > 0 && !r.ArchiveNos.Contains(no)) r.ArchiveNos.Add(no);
                    Log.Debug("卷组: 建设单位={0} 项目={1} 号段={2}", builder, project, no);
                }
            }
            if (groups == 0)
            {
                r.Warnings.Add("CatalogData.js 中未找到「卷组目录表_*」节点，改用文件夹名解析");
                ParseFromFolderName(r.Root, r);
            }
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
                return v.ToString().Trim();
            return "";
        }

        /// <summary>把「建设单位 项目名」拆开（没有空格时只给项目名）</summary>
        private static void SplitFolderName(string name, out string builder, out string project)
        {
            builder = "";
            project = "";
            if (string.IsNullOrEmpty(name)) return;
            int idx = name.IndexOf(' ');
            if (idx < 0) idx = name.IndexOf('\u3000');
            if (idx > 0)
            {
                builder = name.Substring(0, idx).Trim();
                project = SeriesTail.Replace(name.Substring(idx + 1).Trim(), "").Trim();
            }
            else
            {
                project = SeriesTail.Replace(name, "").Trim();
            }
        }

        private static void ParseFromFolderName(string root, DiscSourceResult r)
        {
            string name = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(name)) return;
            string builder, proj;
            SplitFolderName(name, out builder, out proj);
            if (builder.Length > 0)
            {
                r.Builder = builder;
                if (proj.Length > 0 && !r.Projects.Contains(proj)) r.Projects.Add(proj);
                Log.Debug("文件夹名解析: 建设单位={0} 项目={1}", r.Builder, proj);
            }
            else
            {
                if (proj.Length > 0) r.Projects.Add(proj);
                r.Warnings.Add("根目录名中没有空格，无法拆分建设单位，请手工填写");
            }
        }

        /// <summary>
        /// 「XX（系列）」父目录：每个自带号段目录（或 mdb）的子目录，都是档案系统里的一个独立刻盘任务，
        /// 必须各自成一个卷组（项目名取它自己的目录名），不能把它们合并成一个「系列简称」项目。
        /// 建设单位必须唯一（否则像「批量刻盘任务」目录，交给批量目录逻辑）。
        /// </summary>
        private static bool TrySplitSeriesTasks(string root, bool ignoreAv, DiscSourceResult r, int depth)
        {
            string[] subs;
            try { subs = Directory.GetDirectories(root); }
            catch (Exception ex) { Log.Warn("枚举子目录失败 {0}: {1}", root, ex.Message); return false; }
            foreach (string d in subs)
                if (BomRegex.IsMatch(Path.GetFileName(d))) return false;   // 自己就有号段目录 → 叶子任务

            List<string> tasks = new List<string>();
            CollectTaskDirs(root, 0, 2, ignoreAv, tasks, r);
            if (tasks.Count == 0 || tasks.Count > 60) return false;

            // 建设单位：允许个别子目录写法不同（错字/字序），但不同建设单位混在一起就是批量目录
            List<string> taskBuilders = new List<string>();
            foreach (string t in tasks)
            {
                string b0, p0;
                SplitFolderName(Path.GetFileName(t), out b0, out p0);
                if (b0.Length > 0) taskBuilders.Add(b0);
            }
            string builder = r.Builder;
            if (builder.Length == 0 && taskBuilders.Count > 0)
            {
                // 根目录名没拆出建设单位 → 用子任务里出现最多的那家
                string best = "";
                int bestCount = 0;
                foreach (string b0 in taskBuilders)
                {
                    int c = 0;
                    foreach (string b1 in taskBuilders) if (SameBuilder(b0, b1)) c++;
                    if (c > bestCount) { best = b0; bestCount = c; }
                }
                builder = best;
            }
            if (builder.Length > 0 && taskBuilders.Count > 0)
            {
                foreach (string b0 in taskBuilders)
                {
                    if (SameBuilder(b0, builder)) continue;
                    Log.Debug("系列拆分放弃：「{0}」与基准建设单位「{1}」不是同一家，按批量刻盘目录处理", b0, builder);
                    return false;
                }
            }

            List<string> oddBuilders = new List<string>();
            foreach (string b0 in taskBuilders)
                if (builder.Length > 0 && !string.Equals(b0, builder, StringComparison.Ordinal) && !oddBuilders.Contains(b0))
                    oddBuilders.Add(b0);

            List<VolumeInfo> vols = new List<VolumeInfo>();
            List<string> allRanges = new List<string>();
            int skipped = 0;
            foreach (string t in tasks)
            {
                string b2, p2;
                SplitFolderName(Path.GetFileName(t), out b2, out p2);
                if (p2.Length == 0) { skipped++; Log.Warn("子任务目录名拆不出项目名，跳过: {0}", t); continue; }

                List<string> rg = TaskRanges(t, ignoreAv);
                if (rg.Count == 0)
                {
                    DiscSourceResult sub = Parse(t, ignoreAv, depth + 1);
                    if (sub.ArchiveNos.Count > 0) rg.AddRange(sub.ArchiveNos);
                    if (p2.Length == 0 && sub.Projects.Count > 0) p2 = sub.Projects[0];
                }

                VolumeInfo exist = null;
                foreach (VolumeInfo v in vols)
                    if (string.Equals(v.Project, p2, StringComparison.Ordinal)) { exist = v; break; }
                if (exist != null)
                {
                    exist.Ranges.AddRange(rg);
                    exist.ArchiveNo = ArchiveRanges.Merge(exist.Ranges);
                }
                else
                {
                    vols.Add(new VolumeInfo(p2, ArchiveRanges.Merge(rg), rg));
                }
                foreach (string one in rg) if (!allRanges.Contains(one)) allRanges.Add(one);
                Log.Debug("系列子任务: 项目={0} 号段={1}", p2, string.Join("、", rg.ToArray()));
            }
            if (vols.Count == 0)
            {
                Log.Warn("系列拆分失败：子任务都没有项目名/号段");
                return false;
            }

            r.Builder = builder;
            r.Projects = new List<string>();
            foreach (VolumeInfo v in vols) r.Projects.Add(v.Project);
            r.ArchiveNos = allRanges;
            r.Volumes = vols;
            r.VolumesBuilt = true;
            r.Origin = "文件夹名（系列）";
            r.Warnings.RemoveAll(delegate(string w) { return w.IndexOf("无法拆分建设单位", StringComparison.Ordinal) >= 0; });
            if (skipped > 0)
                r.Warnings.Add(string.Format("系列下有 {0} 个子目录拆不出项目名，已跳过", skipped));
            if (oddBuilders.Count > 0)
                r.Warnings.Add(string.Format("有 {0} 个子目录的建设单位写法与根目录不同，已统一按「{1}」：{2}",
                    oddBuilders.Count, builder, string.Join(" / ", oddBuilders.ToArray())));
            Log.Info("系列拆分: 建设单位={0}，共 {1} 个刻盘任务（每个子目录一张盘）",
                builder, vols.Count);
            foreach (VolumeInfo v in vols) Log.Info("   子任务: {0}", v);
            return true;
        }

        /// <summary>两个建设单位名是不是同一家（允许错字、字序不同的抄写差异）</summary>
        private static bool SameBuilder(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.Ordinal)) return true;
            if (a == null || b == null || a.Length == 0 || b.Length == 0) return false;
            if (a.IndexOf(b, StringComparison.Ordinal) >= 0) return true;
            if (b.IndexOf(a, StringComparison.Ordinal) >= 0) return true;
            if (a.Length == b.Length)
            {
                char[] x = a.ToCharArray();
                char[] y = b.ToCharArray();
                Array.Sort(x);
                Array.Sort(y);
                if (new string(x) == new string(y)) return true;
            }
            if (Math.Abs(a.Length - b.Length) <= 3)
            {
                bool sub = true;
                foreach (char ch in a) if (b.IndexOf(ch) < 0) { sub = false; break; }
                if (sub) return true;
                sub = true;
                foreach (char ch in b) if (a.IndexOf(ch) < 0) { sub = false; break; }
                if (sub) return true;
            }
            return false;
        }

        /// <summary>目录表（CatalogData.js）与磁盘比对：漏收录的刻盘任务补成独立卷组</summary>
        private static void ReconcileJsTasks(string root, bool ignoreAv, DiscSourceResult r)
        {
            List<string> tasks = new List<string>();
            CollectTaskDirs(root, 0, 2, ignoreAv, tasks, r);
            if (tasks.Count == 0) return;

            List<long[]> covered = ArchiveRanges.ParseRanges(r.ArchiveNos);
            List<VolumeInfo> extra = new List<VolumeInfo>();
            foreach (string t in tasks)
            {
                List<string> rg = TaskRanges(t, ignoreAv);
                if (rg.Count == 0) continue;
                List<long[]> tr = ArchiveRanges.ParseRanges(rg);
                bool anyCovered = false, allCovered = true;
                foreach (long[] one in tr)
                {
                    bool hit = false;
                    foreach (long[] c in covered)
                        if (one[0] >= c[0] && one[1] <= c[1]) { hit = true; break; }
                    if (hit) anyCovered = true; else allCovered = false;
                }
                if (allCovered) continue;
                if (anyCovered)
                {
                    r.Warnings.Add("目录表只收录了这个任务的部分号段，请人工确认：" + Path.GetFileName(t)
                        + "（目录里：" + string.Join("、", rg.ToArray()) + "）");
                    Log.Warn("目录表部分漏收: {0} → {1}", t, string.Join("、", rg.ToArray()));
                    continue;
                }
                string b2, p2;
                SplitFolderName(Path.GetFileName(t), out b2, out p2);
                if (p2.Length == 0) p2 = Path.GetFileName(t);
                extra.Add(new VolumeInfo(p2, ArchiveRanges.Merge(rg), rg));
                Log.Warn("目录表漏收录刻盘任务: {0} 号段 {1}", p2, string.Join("、", rg.ToArray()));
            }
            if (extra.Count == 0) return;

            r.Volumes.Clear();
            BuildVolumesCore(r);                       // 先按目录表原样配对
            foreach (VolumeInfo v in extra)
            {
                r.Volumes.Add(v);
                if (!r.Projects.Contains(v.Project)) r.Projects.Add(v.Project);
                foreach (string one in v.Ranges) if (!r.ArchiveNos.Contains(one)) r.ArchiveNos.Add(one);
            }
            r.VolumesBuilt = true;
            r.Warnings.Add(string.Format("CatalogData.js 漏收录 {0} 个刻盘任务，已按子目录名补上：{1}",
                extra.Count, string.Join(" / ", extra.ConvertAll(delegate(VolumeInfo v) { return v.Project; }).ToArray())));
            Log.Info("目录表补录 {0} 个刻盘任务，卷组共 {1} 组", extra.Count, r.Volumes.Count);
        }

        /// <summary>收集系列目录下的「刻盘任务」子目录（跳过声像档案与号段目录）</summary>
        private static void CollectTaskDirs(string dir, int depth, int maxDepth, bool ignoreAv,
            List<string> tasks, DiscSourceResult r)
        {
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch (Exception ex) { Log.Warn("枚举子目录失败 {0}: {1}", dir, ex.Message); return; }
            foreach (string d in subs)
            {
                string nm = Path.GetFileName(d);
                if (ignoreAv && nm.StartsWith("声像档案"))
                {
                    if (!r.Ignored.Contains(nm)) r.Ignored.Add(nm);
                    continue;
                }
                if (BomRegex.IsMatch(nm)) continue;
                if (IsTaskDir(d, ignoreAv))
                {
                    if (!tasks.Contains(d)) tasks.Add(d);
                    continue;
                }
                if (depth < maxDepth) CollectTaskDirs(d, depth + 1, maxDepth, ignoreAv, tasks, r);
            }
        }

        /// <summary>这个子目录像不像一个刻盘任务（自带号段目录 / mdb / CatalogData.js）</summary>
        private static bool IsTaskDir(string dir, bool ignoreAv)
        {
            try
            {
                foreach (string s in Directory.GetDirectories(dir))
                    if (BomRegex.IsMatch(Path.GetFileName(s))) return true;
                if (Directory.GetFiles(dir, "*.mdb", SearchOption.TopDirectoryOnly).Length > 0) return true;
                foreach (string f in Directory.GetFiles(dir, "*.js", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        if (ReadHead(f, 4096).IndexOf("卷组目录表", StringComparison.Ordinal) >= 0) return true;
                    }
                    catch { }
                }
            }
            catch (Exception ex) { Log.Debug("检查子目录失败 {0}: {1}", dir, ex.Message); }
            return false;
        }

        /// <summary>取某个刻盘任务目录下的号段（向下 2 层，跳过声像档案）</summary>
        private static List<string> TaskRanges(string dir, bool ignoreAv)
        {
            DiscSourceResult tmp = new DiscSourceResult();
            WalkDirs(dir, 0, 2, ignoreAv, tmp);
            return tmp.BomDirs;
        }


        private static void CollectBomDirs(string root, bool ignoreAv, DiscSourceResult r)
        {
            WalkDirs(root, 0, 3, ignoreAv, r);
        }

        private static void WalkDirs(string dir, int depth, int maxDepth, bool ignoreAv, DiscSourceResult r)
        {
            if (depth > maxDepth) return;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch (Exception ex) { Log.Warn("枚举子目录失败 {0}: {1}", dir, ex.Message); return; }
            foreach (string d in subs)
            {
                string nm = Path.GetFileName(d);
                if (ignoreAv && nm.StartsWith("声像档案"))
                {
                    if (!r.Ignored.Contains(nm)) r.Ignored.Add(nm);
                    Log.Debug("跳过声像档案目录: {0}", d);
                    continue;
                }
                Match m = BomRegex.Match(nm);
                if (m.Success)
                {
                    string no = m.Groups[1].Value + "-" + m.Groups[2].Value;
                    if (!r.BomDirs.Contains(no)) r.BomDirs.Add(no);
                    continue;
                }
                WalkDirs(d, depth + 1, maxDepth, ignoreAv, r);
            }
        }

        private static void FillArchiveNosFromDirs(DiscSourceResult r)
        {
            if (r.ArchiveNos.Count > 0) return;
            foreach (string no in r.BomDirs) r.ArchiveNos.Add(no);
            if (r.BomDirs.Count > 0)
                Log.Info("号段来自目录名: {0}", string.Join("、", r.BomDirs.ToArray()));
            else
                r.Warnings.Add("没有找到档案号（CatalogData.js 与号段目录都没有）");
        }

        /// <summary>收集「批量刻盘任务」目录下的候选</summary>
        private static void CollectCandidates(string root, bool ignoreAv, DiscSourceResult r)
        {
            string[] subs;
            try { subs = Directory.GetDirectories(root); }
            catch (Exception ex) { Log.Warn("枚举子目录失败: {0}", ex.Message); return; }
            foreach (string d in subs)
            {
                string nm = Path.GetFileName(d);
                if (ignoreAv && nm.StartsWith("声像档案")) continue;
                bool looksLikeDisc = nm.IndexOf(' ') > 0 || nm.IndexOf('\u3000') > 0;
                if (!looksLikeDisc)
                {
                    try
                    {
                        foreach (string f in Directory.GetFiles(d, "*.js", SearchOption.TopDirectoryOnly))
                            if (ReadHead(f, 4096).IndexOf("卷组目录表", StringComparison.Ordinal) >= 0) { looksLikeDisc = true; break; }
                    }
                    catch { }
                }
                if (!looksLikeDisc)
                {
                    try
                    {
                        foreach (string sub2 in Directory.GetDirectories(d))
                            if (BomRegex.IsMatch(Path.GetFileName(sub2))) { looksLikeDisc = true; break; }
                    }
                    catch { }
                }
                if (looksLikeDisc)
                {
                    r.Candidates.Add(d);
                    Log.Info("批量目录候选: {0}", d);
                }
            }
        }

        /// <summary>把「项目名 + 号段」配对，供逐卷组打印</summary>
        private static void BuildVolumes(DiscSourceResult r)
        {
            if (r.VolumesBuilt)
            {
                Log.Info("卷组已按系列子任务配对: {0} 组", r.Volumes.Count);
                foreach (VolumeInfo v in r.Volumes) Log.Debug("   卷组: {0}", v);
                return;
            }
            r.Volumes.Clear();
            BuildVolumesCore(r);
            Log.Info("卷组配对: {0} 组", r.Volumes.Count);
            foreach (VolumeInfo v in r.Volumes) Log.Debug("   卷组: {0}", v);
        }

        /// <summary>按「项目名列表 + 号段列表」推断卷组（不清空）</summary>
        private static void BuildVolumesCore(DiscSourceResult r)
        {
            if (r.Projects.Count > 0 && r.Projects.Count == r.ArchiveNos.Count)
            {
                for (int i = 0; i < r.Projects.Count; i++)
                    r.Volumes.Add(new VolumeInfo(r.Projects[i], r.ArchiveNos[i],
                        new List<string>(new string[] { r.ArchiveNos[i] })));
            }
            else if (r.Projects.Count == 1)
            {
                r.Volumes.Add(new VolumeInfo(r.Projects[0], r.MergedArchiveText, r.ArchiveNos));
            }
            else if (r.Projects.Count > 1)
            {
                r.Volumes.Add(new VolumeInfo(string.Join("\n", r.Projects.ToArray()), r.MergedArchiveText, r.ArchiveNos));
            }
        }
    }

    // ======================= 项目名精简 =======================

    public static class NameCondenser
    {
        private static readonly char[] UnitChars = new char[] { '#', '＃', '号', '栋', '幢', '层' };
        private static readonly string[] BreakPrefs = new string[] { "、", "，", "）", ")", " " };

        /// <summary>mode: 0=原样 1=保守 2=激进</summary>
        public static string Condense(IList<string> input, int mode, out string detail)
        {
            detail = "";
            List<string> names = new List<string>();
            if (input != null)
            {
                foreach (string s in input)
                {
                    string t = (s == null ? "" : s.Trim());
                    if (t.Length == 0) continue;
                    if (!names.Contains(t)) names.Add(t);
                }
            }
            if (names.Count == 0) return "";
            if (mode == 0) { detail = "原样：每个项目一行"; return string.Join("\n", names.ToArray()); }
            if (names.Count == 1) { detail = "单个项目，原样输出"; return names[0]; }

            string result = MergeList(names, mode == 2, ref detail);
            return result;
        }

        // ---------- 按「、」切词后再按「数字/字母族」合并 ----------
        private static readonly Regex TokenNumber = new Regex(
            @"^(?<pre>.*?)(?<num>\d+|(?<![A-Za-z])[A-Za-z](?![A-Za-z]))(?<suf>.*)$",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// 把 ["1号楼","2号楼","3号楼","商业9号楼"] 之类合并成 ["1、2、3号楼","商业9号楼"]。
        /// 相同「前缀+后缀」的数字/单字母片段会归到一族，按数值升序用「、」连接。
        /// </summary>
        public static string MergeTokenGroups(IEnumerable<string> tokens)
        {
            List<string> order = new List<string>();
            Dictionary<string, List<string>> groups = new Dictionary<string, List<string>>();

            foreach (string raw in tokens)
            {
                string tok = (raw == null ? "" : raw.Trim());
                if (tok.Length == 0) continue;
                Match m = TokenNumber.Match(tok);
                if (!m.Success)
                {
                    string k0 = "\u0001" + tok;              // 无法切分的整词自成一族
                    if (!groups.ContainsKey(k0)) { groups[k0] = new List<string>(); order.Add(k0); }
                    groups[k0].Add(tok);
                    continue;
                }
                string key = m.Groups["pre"].Value + "\u0002" + m.Groups["suf"].Value;
                if (!groups.ContainsKey(key)) { groups[key] = new List<string>(); order.Add(key); }
                groups[key].Add(m.Groups["num"].Value);
            }

            StringBuilder sb = new StringBuilder();
            foreach (string key in order)
            {
                List<string> nums = groups[key];
                if (key.StartsWith("\u0001"))
                {
                    if (sb.Length > 0) sb.Append("、");
                    sb.Append(nums[0]);
                    continue;
                }
                string[] parts = key.Split('\u0002');
                string pre = parts[0], suf = parts.Length > 1 ? parts[1] : "";

                if (nums.Count == 1)
                {
                    if (sb.Length > 0) sb.Append("、");
                    sb.Append(pre).Append(nums[0]).Append(suf);
                    continue;
                }

                // 去掉重复编号，按数值/字母排序
                List<string> uniq = new List<string>();
                foreach (string n in nums) if (!uniq.Contains(n)) uniq.Add(n);
                uniq.Sort(delegate(string a, string b)
                {
                    int ia, ib;
                    bool na = int.TryParse(a, out ia), nb = int.TryParse(b, out ib);
                    if (na && nb) return ia.CompareTo(ib);
                    if (na != nb) return na ? -1 : 1;
                    return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                });
                if (sb.Length > 0) sb.Append("、");
                sb.Append(pre).Append(string.Join("、", uniq.ToArray())).Append(suf);
            }
            return sb.ToString();
        }

        private static string MergeList(List<string> items, bool aggressive, ref string detail)
        {
            if (items.Count == 1) return items[0];

            int lcp = LongestCommonPrefix(items);
            int lcs = LongestCommonSuffix(items);
            // 名称里已经用「、」分项时，不能再按整条做公共后缀裁剪，
            // 否则会把「商业9号楼」「商业10号楼」这类词切碎；交给切词合并处理
            if (items.Exists(delegate(string s) { return s.IndexOf('、') >= 0; })) lcs = 0;
            // 防止前后缀重叠
            int len = items[0].Length;
            if (lcp + lcs > len) lcs = Math.Max(0, len - lcp);

            string prefix = items[0].Substring(0, lcp);
            string suffix = lcs > 0 ? items[0].Substring(items[0].Length - lcs) : "";

            List<string> mids = new List<string>();
            bool anyEmpty = false;
            foreach (string s in items)
            {
                string mid = s.Substring(lcp, s.Length - lcp - lcs);
                if (mid.Length == 0) anyEmpty = true;
                mids.Add(mid);
            }

            string sb = "";
            StringBuilder msg = new StringBuilder();
            msg.Append("公共前缀「").Append(prefix).Append("」公共后缀「").Append(suffix).Append("」");

            if (!aggressive && suffix.Length > 0 && Array.IndexOf(UnitChars, suffix[0]) >= 0 && AllNumeric(mids))
            {
                // 保守：把编号单位符号（#/号/栋…）留在每个编号后面
                char unit = suffix[0];
                string restSuffix = suffix.Substring(1);
                List<string> tmp = new List<string>();
                foreach (string m in mids) tmp.Add(m + unit);
                sb = prefix + string.Join("、", tmp.ToArray()) + restSuffix;
                msg.Append("；编号单位「").Append(unit).Append("」保留在每个编号后");
            }
            else
            {
                // 先把每个中间片段按「、」切成词，再按数字/字母族归并，最后拼回
                List<string> tokens = new List<string>();
                foreach (string m in mids)
                {
                    if (m.Length == 0) continue;
                    string[] parts2 = m.Split('、');
                    foreach (string pt in parts2)
                        if (pt.Trim().Length > 0) tokens.Add(pt.Trim());
                }
                string merged = MergeTokenGroups(tokens);
                if (anyEmpty)
                {
                    sb = prefix;
                    if (merged.Length > 0) sb += "、" + merged;
                    sb += suffix;
                    msg.Append("；其中一个名称是另一个的前缀（包含合并）");
                }
                else
                {
                    sb = prefix + merged + suffix;
                }
                if (tokens.Count > mids.Count)
                    msg.Append("；按「、」切词后按数字族归并（共 ").Append(tokens.Count).Append(" 段）");
            }
            detail = msg.ToString();
            Log.Debug("精简: {0} -> {1} ({2})", string.Join(" | ", items.ToArray()), sb, msg.ToString());
            return sb;
        }

        private static bool AllNumeric(List<string> mids)
        {
            if (mids.Count < 2) return false;
            foreach (string m in mids)
            {
                if (m.Length == 0) return false;
                bool ok = true;
                for (int i = 0; i < m.Length; i++)
                {
                    if (!char.IsDigit(m[i])) { ok = false; break; }
                }
                if (!ok) return false;
            }
            return true;
        }

        private static int LongestCommonPrefix(List<string> items)
        {
            int min = int.MaxValue;
            foreach (string s in items) min = Math.Min(min, s.Length);
            int i = 0;
            while (i < min)
            {
                char c = items[0][i];
                bool same = true;
                for (int k = 1; k < items.Count; k++)
                    if (items[k][i] != c) { same = false; break; }
                if (!same) break;
                i++;
            }
            return i;
        }

        private static int LongestCommonSuffix(List<string> items)
        {
            int min = int.MaxValue;
            foreach (string s in items) min = Math.Min(min, s.Length);
            int i = 0;
            while (i < min)
            {
                char c = items[0][items[0].Length - 1 - i];
                bool same = true;
                for (int k = 1; k < items.Count; k++)
                {
                    string s = items[k];
                    if (s[s.Length - 1 - i] != c) { same = false; break; }
                }
                if (!same) break;
                i++;
            }
            return i;
        }

        /// <summary>把「、」连接的过长文本按需断行（供排版用，不改动用户输入）。</summary>
        public static List<string> SplitParagraphs(string text)
        {
            List<string> outp = new List<string>();
            if (text == null) return outp;
            string[] parts = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string p in parts) outp.Add(p);
            return outp;
        }
    }

    // ======================= 小工具 =======================

    public static class Util
    {
        /// <summary>1..99 转中文数字，其余用阿拉伯数字。</summary>
        public static string ChineseNumber(int n)
        {
            string[] digits = new string[] { "零", "一", "二", "三", "四", "五", "六", "七", "八", "九" };
            if (n < 0 || n > 99) return n.ToString(CultureInfo.InvariantCulture);
            if (n < 10) return digits[n];
            if (n == 10) return "十";
            int tens = n / 10, ones = n % 10;
            string s = (tens == 1 ? "" : digits[tens]) + "十";
            if (ones > 0) s += digits[ones];
            return s;
        }

        public static string CountLine(int index, int total, bool chinese)
        {
            string a = chinese ? ChineseNumber(index) : index.ToString(CultureInfo.InvariantCulture);
            string b = chinese ? ChineseNumber(total) : total.ToString(CultureInfo.InvariantCulture);
            return string.Format("第{0}张，共{1}张", a, b);
        }

        public static string Mm(double v)
        {
            return v.ToString("0.0#", CultureInfo.InvariantCulture) + " mm";
        }
    }
}


