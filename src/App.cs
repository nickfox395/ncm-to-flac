using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace CloudAudio
{
    internal sealed class Song
    {
        public string Input, Output;
    }

    internal sealed class MainWindow : Form
    {
        readonly Color ink = Color.FromArgb(32, 47, 47), teal = Color.FromArgb(15, 105, 94);
        readonly Color muted = Color.FromArgb(91, 104, 104);
        readonly ListView list = new ListView();
        readonly Button add, clear, choose, start, open;
        readonly Label status, destination;
        readonly CheckBox allowLossy = new CheckBox();
        readonly CheckBox groupByAlbum = new CheckBox();
        readonly ProgressBar progress = new ProgressBar();
        readonly string ffmpeg = Converter.FindFfmpeg();
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "云音导出");
        CancellationTokenSource running;
        bool closeAfterCancel;

        Button ButtonFor(string label, int width, bool accent, EventHandler click)
        {
            var b = new Button { Text = label, Width = width, Height = 34, FlatStyle = FlatStyle.Flat,
                BackColor = accent ? teal : Color.White, ForeColor = accent ? Color.White : ink,
                Margin = new Padding(0, 0, 8, 0), Cursor = Cursors.Hand };
            b.FlatAppearance.BorderColor = accent ? teal : Color.FromArgb(198, 208, 204);
            b.Click += click;
            return b;
        }

        Label TextLine(string value, float size, bool bold)
        {
            return new Label { Text = value, AutoEllipsis = true, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = bold ? ink : muted,
                Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular) };
        }

        public MainWindow(string[] files)
        {
            SuspendLayout();
            Text = "云音导出 · NCM 转 FLAC";
            Font = new Font("Microsoft YaHei UI", 10F);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(850, 570);
            MinimumSize = new Size(720, 530);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(245, 248, 246);
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9,
                Padding = new Padding(24, 18, 24, 18) };
            Controls.Add(page);
            foreach (int h in new[] { 44, 36, 45, -1, 51, 30, 30, 10, 52 })
                page.RowStyles.Add(h < 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, h));
            page.Controls.Add(TextLine("云音导出", 21, true), 0, 0);
            page.Controls.Add(TextLine("将网易云音乐 NCM 文件拖入队列，点击「开始导出」生成同名 FLAC。", 10, false), 0, 1);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
            add = ButtonFor("添加 NCM 文件", 138, true, Pick);
            clear = ButtonFor("清空队列", 96, false, delegate { list.Items.Clear(); RefreshCount(); });
            actions.Controls.AddRange(new Control[] { add, clear });
            page.Controls.Add(actions, 0, 2);

            list.View = View.Details;
            list.FullRowSelect = list.ShowItemToolTips = true;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.Dock = DockStyle.Fill;
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.Columns.Add("文件名");
            list.Columns.Add("状态", 90);
            list.Columns.Add("结果");
            list.Resize += delegate {
                int usable = Math.Max(list.LogicalToDeviceUnits(350), list.ClientSize.Width - list.LogicalToDeviceUnits(24));
                list.Columns[1].Width = list.LogicalToDeviceUnits(90);
                list.Columns[0].Width = (int)(usable * 0.39);
                list.Columns[2].Width = usable - list.Columns[0].Width - list.Columns[1].Width;
            };
            page.Controls.Add(list, 0, 3);

            var outputRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(0, 9, 0, 0) };
            outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
            outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            destination = TextLine(folder, 9, false);
            choose = ButtonFor("更改目录", 100, false, ChooseFolder);
            outputRow.Controls.Add(TextLine("输出目录", 9, true), 0, 0);
            outputRow.Controls.Add(destination, 1, 0);
            outputRow.Controls.Add(choose, 2, 0);
            page.Controls.Add(outputRow, 0, 4);
            allowLossy.Text = "也将 MP3 / AAC 转为 FLAC（保留原有音质）" + (ffmpeg == null ? " · 需要 FFmpeg" : "");
            allowLossy.Dock = DockStyle.Fill;
            allowLossy.Enabled = ffmpeg != null;
            allowLossy.Checked = ffmpeg != null;
            groupByAlbum.Text = "按专辑分文件夹";
            groupByAlbum.Dock = DockStyle.Fill;
            page.Controls.Add(groupByAlbum, 0, 5);
            page.Controls.Add(allowLossy, 0, 6);
            progress.Dock = DockStyle.Fill;
            progress.Margin = new Padding(0, 3, 0, 2);
            page.Controls.Add(progress, 0, 7);
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(0, 12, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            status = TextLine("等待添加文件", 9, false);
            open = ButtonFor("打开目录", 105, false, delegate {
                try { Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); }
                catch (Exception error) { MessageBox.Show(this, error.Message, "打开目录失败"); }
            });
            start = ButtonFor("开始导出", 112, true, Start);
            footer.Controls.Add(status, 0, 0);
            footer.Controls.Add(open, 1, 0);
            footer.Controls.Add(start, 2, 0);
            page.Controls.Add(footer, 0, 8);
            AllowDrop = true;
            DragEnter += delegate(object sender, DragEventArgs e) {
                if (running == null && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate(object sender, DragEventArgs e) {
                if (running == null && e.Data.GetDataPresent(DataFormats.FileDrop)) AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (running != null) { e.Cancel = true; closeAfterCancel = true; running.Cancel(); }
            };
            AddFiles(files);
            ResumeLayout(true);
        }

        void ChooseFolder(object sender, EventArgs args)
        {
            using (var d = new FolderBrowserDialog { Description = "选择 FLAC 输出目录", SelectedPath = folder })
                if (d.ShowDialog(this) == DialogResult.OK) { folder = d.SelectedPath; destination.Text = folder; RefreshCount(); }
        }

        void Pick(object sender, EventArgs args)
        {
            using (var d = new OpenFileDialog { Filter = "网易云音乐 (*.ncm)|*.ncm", Multiselect = true })
                if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames);
        }

        void AddFiles(IEnumerable<string> paths)
        {
            var seen = new HashSet<string>(list.Items.Cast<ListViewItem>().Select(i => ((Song)i.Tag).Input), StringComparer.OrdinalIgnoreCase);
            int ignored = 0;
            list.BeginUpdate();
            try
            {
                foreach (string path in paths)
                {
                    if (!File.Exists(path) || !String.Equals(Path.GetExtension(path), ".ncm", StringComparison.OrdinalIgnoreCase))
                    { ignored++; continue; }
                    string full = Path.GetFullPath(path);
                    if (!seen.Add(full)) continue;
                    var row = new ListViewItem(new[] { Path.GetFileName(full), "待导出", "" });
                    row.Tag = new Song { Input = full };
                    row.ToolTipText = full;
                    list.Items.Add(row);
                }
            }
            finally { list.EndUpdate(); }
            RefreshCount();
            if (ignored > 0) status.Text += "  ·  已忽略 " + ignored + " 个非 NCM 文件或目录";
        }

        void RefreshCount()
        {
            clear.Enabled = list.Items.Count > 0;
            start.Enabled = list.Items.Cast<ListViewItem>().Any(i => ((Song)i.Tag).Output == null);
            open.Enabled = Directory.Exists(folder);
            status.Text = list.Items.Count == 0 ? "等待添加文件" : "队列中有 " + list.Items.Count + " 个文件";
            progress.Value = 0;
        }

        async void Start(object sender, EventArgs args)
        {
            if (running != null) { running.Cancel(); start.Enabled = false; status.Text = "正在取消…"; return; }
            var pending = list.Items.Cast<ListViewItem>().Where(i => ((Song)i.Tag).Output == null).ToList();
            if (pending.Count == 0) return;
            running = new CancellationTokenSource();
            var token = running.Token;
            string encoder = allowLossy.Checked ? ffmpeg : null;
            bool useAlbumFolders = groupByAlbum.Checked;
            start.Text = "取消导出";
            add.Enabled = clear.Enabled = choose.Enabled = allowLossy.Enabled = groupByAlbum.Enabled = false;
            int done = 0, skip = 0, fail = 0, processed = 0;
            progress.Maximum = pending.Count;
            progress.Value = 0;
            try
            {
                foreach (var row in pending)
                {
                    if (token.IsCancellationRequested) break;
                    var song = (Song)row.Tag;
                    row.EnsureVisible();
                    row.SubItems[1].Text = "处理中";
                    row.SubItems[2].Text = "";
                    status.Text = "正在处理 " + (processed + 1) + " / " + pending.Count;
                    try
                    {
                        string coverStatus = "";
                        var result = await Task.Run(() => Converter.Export(song.Input, folder, encoder, token,
                            phase => Invoke((Action)(() => row.SubItems[2].Text = phase)), out coverStatus, useAlbumFolders));
                        song.Output = result;
                        row.SubItems[1].Text = "已导出";
                        string display = Path.GetFileName(result);
                        if (useAlbumFolders) display = Path.Combine(Path.GetFileName(Path.GetDirectoryName(result)), display);
                        row.SubItems[2].Text = coverStatus + " · " + display;
                        row.ToolTipText = result + Environment.NewLine + coverStatus;
                        row.ForeColor = teal;
                        done++;
                    }
                    catch (OperationCanceledException) { row.SubItems[1].Text = "已取消"; row.SubItems[2].Text = ""; break; }
                    catch (SourceSkipped ex) { row.SubItems[1].Text = "已跳过"; row.SubItems[2].Text = ex.Message; skip++; }
                    catch (Exception ex)
                    {
                        row.SubItems[1].Text = "失败";
                        row.ForeColor = Color.Maroon;
                        row.SubItems[2].Text = ex is EndOfStreamException ? "NCM 文件不完整" : ex.Message;
                        row.ToolTipText = row.SubItems[2].Text;
                        fail++;
                    }
                    progress.Value = ++processed;
                }
            }
            finally
            {
                bool cancelled = token.IsCancellationRequested;
                start.Text = "开始导出";
                add.Enabled = choose.Enabled = groupByAlbum.Enabled = true;
                allowLossy.Enabled = ffmpeg != null;
                RefreshCount();
                progress.Value = processed;
                status.Text = (cancelled ? "已取消" : "完成") + "  ·  导出 " + done + "  /  跳过 " + skip + "  /  失败 " + fail;
                running.Dispose(); running = null;
                if (closeAfterCancel) Close();
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainWindow(args));
        }
    }
}
