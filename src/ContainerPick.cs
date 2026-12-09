using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DiskLabel
{
    /// <summary>批量刻盘任务目录：让用户选一个再扫描。</summary>
    public static class ContainerPick
    {
        /// <summary>构建选择窗口；确定后 Form.Tag = 选中的目录（完整路径）</summary>
        public static Form Build(string root, List<string> candidates)
        {
            Form f = new Form();
            f.Text = "选择刻盘任务（这个目录下有多个任务）";
            f.ClientSize = new Size(780, 430);
            f.StartPosition = FormStartPosition.CenterParent;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            try { f.Font = new Font("Microsoft YaHei", 9f); } catch { }
            AppIcon.Apply(f);

            Label tip = new Label();
            tip.Text = "目录：" + root;
            tip.AutoSize = false;
            tip.SetBounds(12, 10, 756, 20);
            tip.ForeColor = Color.FromArgb(110, 118, 132);
            f.Controls.Add(tip);

            Label tip2 = new Label();
            tip2.Text = "双击或用「扫描这个目录」继续：";
            tip2.AutoSize = false;
            tip2.SetBounds(12, 30, 400, 18);
            tip2.ForeColor = Color.FromArgb(110, 118, 132);
            f.Controls.Add(tip2);

            ListBox lb = new ListBox();
            lb.SetBounds(12, 50, 756, 316);
            lb.Font = new Font("Microsoft YaHei", 9.5f);
            lb.HorizontalScrollbar = true;
            lb.IntegralHeight = false;
            foreach (string c in candidates) lb.Items.Add(Path.GetFileName(c));
            if (lb.Items.Count > 0) lb.SelectedIndex = 0;
            f.Controls.Add(lb);

            Button ok = new Button();
            ok.Text = "扫描这个目录";
            ok.SetBounds(534, 380, 140, 30);
            ok.Font = new Font(f.Font, FontStyle.Bold);
            f.Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(682, 380, 86, 30);
            f.Controls.Add(cancel);

            f.AcceptButton = ok;
            f.CancelButton = cancel;

            ok.Click += delegate
            {
                if (lb.SelectedIndex >= 0) f.Tag = candidates[lb.SelectedIndex];
                f.Close();
            };
            cancel.Click += delegate { f.Close(); };
            lb.DoubleClick += delegate
            {
                if (lb.SelectedIndex >= 0) f.Tag = candidates[lb.SelectedIndex];
                f.Close();
            };
            return f;
        }
    }
}
