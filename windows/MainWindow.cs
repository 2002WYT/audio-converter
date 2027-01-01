using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]
[assembly: AssemblyInformationalVersion("1.5.0")]

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new ConverterWindow());
    }
}

internal sealed class ConverterWindow : Form
{
    internal static readonly Color Ink = Color.FromArgb(20, 33, 59);
    internal static readonly Color Muted = Color.FromArgb(75, 94, 125);
    internal static readonly Color Blue = Color.FromArgb(26, 75, 224);
    internal static readonly Color Line = Color.FromArgb(184, 202, 231);
    private static readonly Color Paper = Color.FromArgb(249, 251, 255);
    private static readonly Color Mist = Color.FromArgb(234, 241, 255);
    private static readonly Color ErrorInk = Color.FromArgb(147, 41, 62);

    private readonly FileDropButton drop;
    private readonly LibraryButton cache;
    private readonly CancellationTokenSource discovery = new CancellationTokenSource();
    private Task<string[]> locations;
    private readonly Label sourceInfo;
    private readonly RadioButton original;
    private readonly RadioButton mp3;
    private readonly Label outputHint;
    private readonly TextBox folder;
    private bool preferOriginal = true;
    private bool updatingMode;
    private int standardCount;
    private string suggestedFolder;
    private readonly Button browse;
    private readonly Button convert;
    private readonly Button openFolder;
    private readonly TableLayoutPanel footer;
    private readonly Label status;
    private readonly Label percent;
    private readonly ProgressTrack progress;
    private string[] sources = new string[0];
    private string saved;
    private bool busy;
    private bool closeWhenFinished;

    internal ConverterWindow()
    {
        SuspendLayout();
        Text = "音轨转换";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Paper;
        ForeColor = Ink;
        ClientSize = new Size(486, 328);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        var layout = new TableLayoutPanel {
            Dock = DockStyle.Fill, AutoSize = true, MinimumSize = new Size(486, 0), Padding = new Padding(19, 14, 19, 12),
            ColumnCount = 2, RowCount = 10, GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int row = 0; row < layout.RowCount; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);

        var header = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Dock = DockStyle.Fill,
            AutoSize = true, Margin = Padding.Empty };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var mark = new PictureBox { Size = new Size(31, 31), Margin = new Padding(0, 2, 10, 2),
            Image = Icon == null ? null : Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom };
        var title = PlainLabel("音轨转换");
        title.Font = new Font(Font.FontFamily, 15F, FontStyle.Bold);
        sourceInfo = PlainLabel("v" + Application.ProductVersion);
        sourceInfo.ForeColor = Muted;
        sourceInfo.Anchor = AnchorStyles.Right;
        var about = SimpleButton("关于", 59, 30);
        about.Anchor = AnchorStyles.Right;
        about.Margin = new Padding(10, 0, 0, 0);
        about.Click += delegate {
            MessageBox.Show(this, "版本 " + Application.ProductVersion + "\n\n"
                + "普通音频可保留原格式和音质，也可统一转为 320 kbps MP3。\n"
                + "NCM 和 UC 仍仅支持 MP3 输出。\n"
                + "自动识别网易云目录，支持搜索和按源音质筛选。\n"
                + "音频转换在本机完成。", "关于音轨转换", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        header.Controls.Add(mark, 0, 0);
        header.Controls.Add(title, 1, 0);
        header.Controls.Add(sourceInfo, 2, 0);
        header.Controls.Add(about, 3, 0);
        AddWideRow(layout, header, 0);

        drop = new FileDropButton { Height = 98, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0),
            AllowDrop = true, TabIndex = 0 };
        drop.Click += delegate { ChooseFile(); };
        drop.DragEnter += OnEnterFile;
        drop.DragLeave += delegate { drop.Highlight = false; };
        drop.DragDrop += OnDropFile;
        DragEnter += OnEnterFile;
        DragLeave += delegate { drop.Highlight = false; };
        DragDrop += OnDropFile;
        AddWideRow(layout, drop, 1);

        cache = new LibraryButton { Height = 64, Dock = DockStyle.Fill, TabIndex = 1,
            Margin = new Padding(0, 9, 0, 0), AccessibleName = "网易云目录" };
        cache.Click += delegate {
            using (var window = new CacheWindow(locations, Icon))
            {
                if (window.ShowDialog(this) == DialogResult.OK) SelectFiles(window.SelectedPaths);
            }
            UpdateCacheLocation();
        };
        AddWideRow(layout, cache, 2);
        Shown += delegate { UpdateCacheLocation(); };
        FormClosed += delegate { discovery.Cancel(); discovery.Dispose(); };

        var modes = new TableLayoutPanel { Height = 36, Dock = DockStyle.Fill,
            ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 14, 0, 0), AccessibleName = "输出方式" };
        modes.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        modes.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var modeLabel = PlainLabel("输出方式");
        modeLabel.Margin = new Padding(0, 0, 13, 0);
        modes.Controls.Add(modeLabel, 0, 0);
        original = ModeButton("保留原音质");
        original.Margin = new Padding(0, 0, 4, 0);
        mp3 = ModeButton("统一转 MP3");
        mp3.Margin = new Padding(4, 0, 0, 0);
        modes.Controls.Add(original, 1, 0);
        modes.Controls.Add(mp3, 2, 0);
        AddWideRow(layout, modes, 3);
        outputHint = PlainLabel("");
        outputHint.ForeColor = Muted;
        outputHint.Margin = new Padding(0, 6, 0, 0);
        AddWideRow(layout, outputHint, 4);
        original.CheckedChanged += OutputChanged;
        mp3.CheckedChanged += OutputChanged;

        var folderLabel = PlainLabel("保存目录");
        folderLabel.Margin = new Padding(0, 12, 0, 6);
        AddWideRow(layout, folderLabel, 5);

        folder = new TextBox { BorderStyle = BorderStyle.None,
            BackColor = Color.White, ForeColor = Ink, AccessibleName = "保存目录", TabIndex = 0 };
        var pathBox = new Panel {
            Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(9, 7, 9, 7),
            Margin = new Padding(0, 0, 8, 0), Size = new Size(0, 36),
            MinimumSize = new Size(0, 36), TabIndex = 1
        };
        pathBox.Paint += delegate(object sender, PaintEventArgs e) {
            using (var border = new Pen(folder.Focused ? Blue : Line))
                e.Graphics.DrawRectangle(border, 0, 0, pathBox.ClientSize.Width - 1, pathBox.ClientSize.Height - 1);
        };
        pathBox.Layout += delegate {
            int width = Math.Max(0, pathBox.ClientSize.Width - pathBox.Padding.Horizontal);
            int height = folder.PreferredHeight;
            folder.SetBounds(pathBox.Padding.Left, Math.Max(2, (pathBox.ClientSize.Height - height) / 2), width, height);
        };
        folder.Enter += delegate { pathBox.Invalidate(); };
        folder.Leave += delegate { pathBox.Invalidate(); };
        folder.FontChanged += delegate { pathBox.MinimumSize = new Size(0, folder.PreferredHeight + pathBox.Padding.Vertical); };
        pathBox.Controls.Add(folder);
        layout.Controls.Add(pathBox, 0, 6);
        browse = SimpleButton("选目录", 77, 36);
        browse.TabIndex = 2;
        browse.Click += delegate { ChooseFolder(); };
        layout.Controls.Add(browse, 1, 6);
        convert = SimpleButton("转换为 MP3", 0, 39);
        convert.Margin = new Padding(0, 14, 0, 0);
        convert.Dock = DockStyle.Fill;
        convert.TabIndex = 3;
        convert.Click += async delegate { await StartConversion(); };
        AcceptButton = convert;
        AddWideRow(layout, convert, 7);

        footer = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Height = 33, Visible = false,
            Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        status = PlainLabel("");
        status.AutoSize = false;
        status.Dock = DockStyle.Fill;
        status.AutoEllipsis = true;
        footer.Controls.Add(status, 0, 0);
        var actions = new Panel { Width = 103, Height = 33, Margin = Padding.Empty };
        percent = PlainLabel("");
        percent.AutoSize = false;
        percent.Dock = DockStyle.Fill;
        percent.ForeColor = Blue;
        percent.TextAlign = ContentAlignment.MiddleRight;
        progress = new ProgressTrack { Dock = DockStyle.Fill, Height = 5, Margin = new Padding(0, 2, 0, 1),
            Visible = false, AccessibleName = "转换进度" };
        openFolder = SimpleButton("打开文件夹", 103, 33);
        openFolder.Dock = DockStyle.Fill;
        openFolder.Visible = false;
        openFolder.TabIndex = 4;
        openFolder.Click += delegate { OpenResultFolder(); };
        actions.Controls.Add(percent);
        actions.Controls.Add(openFolder);
        openFolder.VisibleChanged += delegate { percent.Visible = !openFolder.Visible; };
        openFolder.BringToFront();
        footer.Controls.Add(actions, 1, 0);
        AddWideRow(layout, footer, 8);
        AddWideRow(layout, progress, 9);

        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (busy && e.CloseReason == CloseReason.UserClosing) {
                closeWhenFinished = true;
                e.Cancel = true;
            }
        };
        UpdateOutput();
        ResumeLayout(true);
    }

    private static RadioButton ModeButton(string label)
    {
        var button = new RadioButton { Text = label, Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter,
            Height = 36, FlatStyle = FlatStyle.Flat, Dock = DockStyle.Fill, BackColor = Color.White, ForeColor = Ink,
            Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
        button.FlatAppearance.CheckedBackColor = Mist;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(239, 245, 255);
        return button;
    }

    private void OutputChanged(object sender, EventArgs e)
    {
        if (updatingMode || !((RadioButton)sender).Checked) return;
        preferOriginal = original.Checked;
        footer.Visible = false;
        saved = null;
        openFolder.Visible = false;
        UpdateOutput();
    }

    private void UpdateOutput()
    {
        updatingMode = true;
        try
        {
            bool legacyOnly = sources.Length > 0 && standardCount == 0;
            bool mixed = standardCount > 0 && standardCount < sources.Length;
            original.Checked = preferOriginal && !legacyOnly;
            mp3.Checked = !original.Checked;
            foreach (var mode in new[] { original, mp3 })
            {
                mode.FlatAppearance.BorderColor = mode.Checked ? Blue : Line;
                mode.ForeColor = mode.Checked ? Blue : Ink;
            }
            if (legacyOnly) outputHint.Text = "NCM 和 UC 仅支持输出 320 kbps MP3。";
            else if (!original.Checked) outputHint.Text = "统一输出 320 kbps MP3。无损音频会经过有损压缩。";
            else if (mixed) outputHint.Text = standardCount + " 个普通音频保留原格式，"
                + (sources.Length - standardCount) + " 个 NCM / UC 输出 MP3。";
            else outputHint.Text = "按原格式复制普通音频，保留采样率、位深和标签。";

            string next = DefaultFolder(original.Checked);
            if (suggestedFolder == null || string.Equals(folder.Text, suggestedFolder, StringComparison.OrdinalIgnoreCase))
                folder.Text = next;
            suggestedFolder = next;
            RefreshControls();
        }
        finally { updatingMode = false; }
    }

    private static string DefaultFolder(bool preserve)
    {
        string name = preserve ? "原音质" : "MP3-320kbps";
        var location = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        for (int level = 0; level < 3 && location != null; level++, location = location.Parent)
        {
            string existing = Path.Combine(location.FullName, name);
            if (Directory.Exists(existing)) return existing;
        }
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        return Path.Combine(string.IsNullOrEmpty(music)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : music, name);
    }

    private async void UpdateCacheLocation()
    {
        var token = discovery.Token;
        var current = Task.Run(() => CacheLibrary.Locations(token), token);
        locations = current;
        try
        {
            var paths = await current;
            if (!IsDisposed && current == locations) cache.ShowDirectory(paths.FirstOrDefault());
        }
        catch (OperationCanceledException) { }
    }

    private static void AddWideRow(TableLayoutPanel layout, Control control, int row)
    {
        layout.Controls.Add(control, 0, row);
        layout.SetColumnSpan(control, 2);
    }

    private static Label PlainLabel(string label)
    {
        return new Label { Text = label, AutoSize = true, Margin = Padding.Empty,
            Anchor = AnchorStyles.Left, TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Ink, UseMnemonic = false };
    }

    internal static Button SimpleButton(string label, int width, int height)
    {
        var button = new Button { Text = label, MinimumSize = new Size(width, height),
            Size = new Size(width, height), Margin = Padding.Empty,
            FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Ink,
            UseVisualStyleBackColor = false, Cursor = Cursors.Hand };
        button.FlatAppearance.BorderColor = Line;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(239, 245, 255);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(219, 231, 255);
        return button;
    }

    private void RefreshControls()
    {
        drop.Enabled = !busy;
        cache.Enabled = !busy;
        folder.Enabled = !busy;
        browse.Enabled = !busy;
        original.Enabled = !busy && (sources.Length == 0 || standardCount > 0);
        original.BackColor = original.Enabled ? Color.White : Paper;
        mp3.Enabled = !busy;
        convert.Enabled = !busy && sources.Length != 0;
        convert.Text = busy ? "正在导出…" : sources.Length > 1 ? "导出 " + sources.Length + " 个文件"
            : original.Checked ? "按原格式导出" : "转换为 MP3";
        convert.BackColor = convert.Enabled ? Blue : Mist;
        convert.ForeColor = convert.Enabled ? Color.White : Muted;
        convert.FlatAppearance.BorderColor = convert.BackColor;
        convert.FlatAppearance.MouseOverBackColor = Color.FromArgb(21, 60, 187);
        convert.FlatAppearance.MouseDownBackColor = Color.FromArgb(18, 48, 147);
    }

    private void ChooseFile()
    {
        if (busy) return;
        using (var dialog = new OpenFileDialog { Title = "选择音频文件",
            Filter = "支持的音频文件|" + StandardAudio.Patterns + ";*.ncm;*.uc|普通音频|"
                + StandardAudio.Patterns + "|网易云音乐文件|*.ncm;*.uc", Multiselect = true,
            CheckFileExists = true, RestoreDirectory = true })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK) SelectFiles(dialog.FileNames);
        }
    }

    private void ChooseFolder()
    {
        using (var dialog = new FolderBrowserDialog { Description = "选择音频保存目录",
            ShowNewFolderButton = true, SelectedPath = folder.Text.Trim().Trim('"') })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK) folder.Text = dialog.SelectedPath;
        }
    }

    private void OnEnterFile(object sender, DragEventArgs args)
    {
        string[] files = args.Data == null ? null : args.Data.GetData(DataFormats.FileDrop) as string[];
        bool accept = !busy && files != null && files.Any(SupportedInput);
        args.Effect = accept ? DragDropEffects.Copy : DragDropEffects.None;
        drop.Highlight = accept;
    }

    private void OnDropFile(object sender, DragEventArgs args)
    {
        drop.Highlight = false;
        if (busy || args.Data == null) return;
        string[] files = args.Data.GetData(DataFormats.FileDrop) as string[];
        if (files != null) SelectFiles(files);
    }

    private static bool SupportedInput(string path)
    {
        return StandardAudio.Supported(path) || AudioConverter.Supported(path);
    }

    private async void DescribeSource(string[] selected)
    {
        if (selected.Length != 1)
        {
            var formats = selected.Select(pathName => Path.GetExtension(pathName).TrimStart('.').ToUpperInvariant())
                .Distinct().OrderBy(name => name).ToArray();
            sourceInfo.Text = formats.Length > 3 ? formats.Length + " 种格式" : string.Join(" / ", formats);
            return;
        }
        string path = selected[0];
        sourceInfo.Text = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        if (!StandardAudio.Supported(path)) return;
        string description = await Task.Run(() => StandardAudio.Describe(path));
        if (!IsDisposed && ReferenceEquals(sources, selected)) sourceInfo.Text = description;
    }

    private void SelectFiles(string[] paths)
    {
        var distinct = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var valid = distinct.Where(path => SupportedInput(path) && File.Exists(path)).ToArray();
        if (valid.Length == 0)
        {
            ShowError("请选择支持的音频文件。");
            return;
        }
        sources = valid;
        standardCount = valid.Count(StandardAudio.Supported);
        DescribeSource(valid);
        saved = null;
        drop.FileName = valid.Length == 1 ? Path.GetFileName(valid[0]) : "已选择 " + valid.Length + " 个文件";
        footer.Visible = valid.Length < distinct.Length;
        status.ForeColor = Muted;
        status.Text = valid.Length < distinct.Length ? "已跳过不可用或不支持的文件。" : "";
        percent.Text = "";
        progress.Visible = false;
        openFolder.Visible = false;
        UpdateOutput();
    }

    private async Task StartConversion()
    {
        if (busy || sources.Length == 0) return;
        string directory = folder.Text.Trim().Trim('"');
        if (directory.Length == 0)
        {
            ShowError("请输入或选择保存目录。");
            folder.Focus();
            return;
        }
        try
        {
            if (string.Equals(directory, suggestedFolder, StringComparison.OrdinalIgnoreCase))
                Directory.CreateDirectory(directory);
            if (!Path.IsPathRooted(directory) || !Directory.Exists(directory))
            {
                ShowError("保存目录不存在，请重新选择。");
                folder.Focus();
                return;
            }
        }
        catch (Exception error)
        {
            if (!(error is IOException) && !(error is UnauthorizedAccessException)
                && !(error is ArgumentException) && !(error is NotSupportedException)) throw;
            ShowError("无法打开保存目录，请重新选择。");
            return;
        }
        string[] input = sources;
        bool preserve = original.Checked;
        busy = true;
        saved = null;
        openFolder.Visible = false;
        status.ForeColor = Muted;
        footer.Visible = true;
        status.Text = "正在读取音频";
        percent.Text = "0%";
        progress.Value = 0;
        progress.Visible = true;
        RefreshControls();

        try
        {
            int previous = -1;
            string previousMessage = null;
            var outcome = await Task.Run(() => ConversionBatch.Run(input, directory, (value, message) =>
            {
                if (value == previous && message == previousMessage) return;
                previous = value;
                previousMessage = message;
                BeginInvoke((Action)delegate {
                    if (!busy) return;
                    progress.Value = value;
                    percent.Text = value + "%";
                    status.Text = message;
                });
            }, preserve));
            saved = outcome.LastOutput;
            status.Text = input.Length == 1
                ? (saved == null ? outcome.Errors[0] : "已保存 " + Path.GetFileName(saved))
                : "已导出 " + outcome.Converted + "/" + input.Length + " 个文件"
                    + (outcome.Errors.Count == 0 ? "" : " · " + outcome.Errors.Count + " 个失败");
            status.ForeColor = outcome.Errors.Count == 0 ? Ink : ErrorInk;
            percent.Text = "";
            progress.Visible = false;
            openFolder.Visible = saved != null;
            if (input.Length > 1 && outcome.Errors.Count != 0 && !closeWhenFinished) ShowBatchErrors(outcome);
        }
        catch (Exception) { ShowError("转换失败，请重新选择音频后再试。"); }
        finally
        {
            busy = false;
            progress.Visible = false;
            RefreshControls();
            if (closeWhenFinished) Close();
        }
    }

    private void ShowBatchErrors(ConversionBatch outcome)
    {
        using (var window = new Form { Text = "转换失败的文件", ClientSize = new Size(490, 240),
            StartPosition = FormStartPosition.CenterParent, Font = Font, Icon = Icon })
        {
            var list = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true,
                ScrollBars = ScrollBars.Vertical, Text = string.Join(Environment.NewLine, outcome.Errors) };
            window.Controls.Add(list);
            window.ShowDialog(this);
        }
    }

    private void ShowError(string message)
    {
        footer.Visible = true;
        status.ForeColor = ErrorInk;
        status.Text = message;
        percent.Text = "";
        progress.Visible = false;
        openFolder.Visible = false;
    }

    private void OpenResultFolder()
    {
        if (saved == null) return;
        try { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(saved)) { UseShellExecute = true }); }
        catch (Exception) { ShowError("无法打开保存目录。"); }
    }
}

internal sealed class LibraryButton : Button
{
    private string location;
    private bool ready;
    private bool hover;
    private readonly ToolTip tip = new ToolTip();

    internal LibraryButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
        FlatStyle = FlatStyle.Flat;
        Text = "网易云目录";
    }

    internal void ShowDirectory(string path)
    {
        location = path;
        ready = true;
        AccessibleDescription = path ?? "选择目录";
        tip.SetToolTip(this, path ?? "选择网易云缓存或下载文件夹");
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tip.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float scale = g.DpiX / 96F;
        Func<int, int> px = n => (int)Math.Round(n * scale);
        Color accent = Enabled ? ConverterWindow.Blue : ConverterWindow.Muted;
        bool active = Enabled && (hover || Focused);
        g.Clear(active ? Color.FromArgb(241, 246, 255) : Color.White);
        using (var border = new Pen(active ? accent : ConverterWindow.Line))
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int cy = Height / 2;
        using (var pen = new Pen(accent, 1.5F * scale) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawPolygon(pen, new[] { new Point(px(14), cy - px(8)), new Point(px(21), cy - px(8)),
                new Point(px(24), cy - px(5)), new Point(px(34), cy - px(5)),
                new Point(px(34), cy + px(8)), new Point(px(14), cy + px(8)) });
            g.DrawLine(pen, px(14), cy - px(2), px(34), cy - px(2));
            g.DrawLines(pen, new[] { new Point(Width - px(20), cy - px(4)),
                new Point(Width - px(16), cy), new Point(Width - px(20), cy + px(4)) });
        }
        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        int labelWidth = Width - px(142);
        using (var bold = new Font(Font, FontStyle.Bold))
            TextRenderer.DrawText(g, Text, bold, new Rectangle(px(45), cy - px(21), labelWidth, px(21)),
                ConverterWindow.Ink, flags);
        string caption = !ready ? "正在查找目录…" : location ?? "未找到歌曲，请手动选择文件夹";
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (location != null && local.Length > 0 && location.StartsWith(local + "\\", StringComparison.OrdinalIgnoreCase))
            caption = "%LOCALAPPDATA%" + location.Substring(local.Length);
        TextRenderer.DrawText(g, caption, Font, new Rectangle(px(45), cy, labelWidth, px(21)),
            ConverterWindow.Muted, flags | TextFormatFlags.PathEllipsis);
        TextRenderer.DrawText(g, ready && location == null ? "选择目录" : "浏览歌曲", Font,
            new Rectangle(Width - px(96), 0, px(67), Height), accent, flags | TextFormatFlags.Right);
    }
}

internal sealed class FileDropButton : Button
{
    private bool highlight;
    private bool hover;
    private string fileName;

    internal FileDropButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        UseMnemonic = false;
        AccessibleName = "拖入或选择音频文件";
        AccessibleDescription = "将文件拖入这里，或按回车打开文件选择器。";
    }

    internal bool Highlight
    {
        set { if (highlight != value) { highlight = value; Invalidate(); } }
    }

    internal string FileName
    {
        set
        {
            fileName = value;
            AccessibleName = string.IsNullOrEmpty(value) ? "选择音频文件" : "更换文件，已选择 " + value;
            Invalidate();
        }
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        float scale = g.DpiX / 96F;
        g.Clear(Parent.BackColor);
        bool lit = Enabled && (highlight || hover);
        bool hasFile = !string.IsNullOrEmpty(fileName);
        Color outline = lit || Focused ? ConverterWindow.Blue : ConverterWindow.Line;
        Color fill = lit || hasFile ? Color.FromArgb(236, 243, 255) : Color.White;
        using (var brush = new SolidBrush(fill)) g.FillRectangle(brush, ClientRectangle);
        var border = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var pen = new Pen(outline))
        {
            if (!hasFile && !Focused) pen.DashStyle = DashStyle.Dash;
            g.DrawRectangle(pen, border);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        float x = Width / 2F, y = 23 * scale;
        using (var brush = new SolidBrush(Color.FromArgb(226, 236, 255)))
            g.FillEllipse(brush, x - 14 * scale, y - 14 * scale, 28 * scale, 28 * scale);
        using (var pen = new Pen(ConverterWindow.Blue, 1.5F * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(pen, x, y - 6 * scale, x, y + 3 * scale);
            g.DrawLines(pen, new[] { new PointF(x - 3 * scale, y - 3 * scale),
                new PointF(x, y - 6 * scale), new PointF(x + 3 * scale, y - 3 * scale) });
            g.DrawLines(pen, new[] { new PointF(x - 6 * scale, y + 2 * scale),
                new PointF(x - 6 * scale, y + 7 * scale), new PointF(x + 6 * scale, y + 7 * scale),
                new PointF(x + 6 * scale, y + 2 * scale) });
        }
        var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter
            | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        int margin = (int)(12 * scale);
        using (var bold = new Font(Font, FontStyle.Bold))
            TextRenderer.DrawText(g, hasFile ? fileName : "拖入或点击选择音频文件", bold,
                new Rectangle(margin, (int)(41 * scale), Width - 2 * margin, (int)(23 * scale)),
                ConverterWindow.Ink, flags);
        TextRenderer.DrawText(g, hasFile ? "点击更换文件" : "FLAC、WAV、MP3、M4A、AAC、NCM、UC  ·  可多选", Font,
            new Rectangle(margin, (int)(64 * scale), Width - 2 * margin, (int)(22 * scale)),
            ConverterWindow.Muted, flags);
        if (Focused && ShowFocusCues)
        {
            border.Inflate(-3, -3);
            ControlPaint.DrawFocusRectangle(g, border);
        }
    }
}

internal sealed class ProgressTrack : Control
{
    private int value;

    internal ProgressTrack()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        AccessibleRole = AccessibleRole.ProgressBar;
    }

    internal int Value
    {
        set { this.value = Math.Max(0, Math.Min(100, value)); Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (var track = new SolidBrush(Color.FromArgb(215, 228, 250)))
        using (var filled = new SolidBrush(ConverterWindow.Blue))
        {
            e.Graphics.FillRectangle(track, ClientRectangle);
            e.Graphics.FillRectangle(filled, 0, 0, Width * value / 100, Height);
        }
    }
}
