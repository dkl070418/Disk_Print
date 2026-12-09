using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DiskLabel
{
    /// <summary>
    /// 程序图标：优先用嵌入资源里的多尺寸 app.ico（16~256），
    /// 分别取小图标（标题栏/任务栏列表）与大图标（任务栏/Alt+Tab）贴到窗口上，避免被系统拉伸糊掉。
    /// </summary>
    public static class AppIcon
    {
        private const int WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0;
        private const int ICON_BIG = 1;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private static Icon _small;
        private static Icon _big;
        private static bool _loaded;

        public static Icon Small { get { Load(); return _small; } }
        public static Icon Big { get { Load(); return _big; } }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            Stream s = null;
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                foreach (string n in asm.GetManifestResourceNames())
                {
                    if (n.EndsWith("diskLabel.ico", StringComparison.OrdinalIgnoreCase)
                        || n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase))
                    {
                        s = asm.GetManifestResourceStream(n);
                        if (s != null)
                        {
                            Log.Info("图标资源: {0}（{1:N0} 字节）", n, s.Length);
                            break;
                        }
                    }
                }
                if (s != null)
                {
                    s.Position = 0;
                    _small = new Icon(s, SystemInformation.SmallIconSize);
                    s.Position = 0;
                    _big = new Icon(s, SystemInformation.IconSize);
                    Log.Info("已加载图标: 小 {0}x{1} / 大 {2}x{3}",
                        _small.Width, _small.Height, _big.Width, _big.Height);
                    return;
                }
                Log.Warn("exe 里没有找到嵌入图标资源，改用 exe 自带图标");
            }
            catch (Exception ex)
            {
                Log.Warn("加载嵌入图标失败: {0}", ex.Message);
            }
            finally
            {
                if (s != null) s.Dispose();
            }

            try
            {
                _big = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                _small = _big;
            }
            catch (Exception ex)
            {
                Log.Warn("读取 exe 图标失败: {0}", ex.Message);
            }
        }

        /// <summary>给窗体套上图标（窗口还没创建句柄时等创建完再做）</summary>
        public static void Apply(Form f)
        {
            if (f == null) return;
            Load();
            if (_big != null) f.Icon = _big;
            if (f.IsHandleCreated) SetHandles(f);
            else f.HandleCreated += delegate { SetHandles(f); };
        }

        private static void SetHandles(Form f)
        {
            try
            {
                if (_big != null) SendMessage(f.Handle, WM_SETICON, (IntPtr)ICON_BIG, _big.Handle);
                if (_small != null) SendMessage(f.Handle, WM_SETICON, (IntPtr)ICON_SMALL, _small.Handle);
            }
            catch (Exception ex) { Log.Warn("设置窗口图标失败: {0}", ex.Message); }
        }
    }
}
