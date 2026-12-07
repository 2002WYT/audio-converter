using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class CacheWindow : Form
{
    private readonly ComboBox directory;
    private readonly ListView files;
    private readonly Label summary;
    private readonly Button use;
    private readonly Button open;
    private CacheFile[] results = new CacheFile[0];
    private CancellationTokenSource scan;
    private CancellationTokenSource search;
    private string activeFolder;
    private int openRequest;
    private bool selectingAll;

    internal string[] SelectedPaths { get; private set; }

    internal CacheWindow(string[] locations, Icon icon)
    {
        SuspendLayout();
        Text = "网易云缓存";
        Icon = icon;
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(810, 450);
        MinimumSize = new Size(495, 290);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(249, 251, 255);

        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill,
            Padding = new Padding(15), BackColor = BackColor };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        var pathRow = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        directory = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Dock = DockStyle.Fill,
            Margin = new Padding(0, 6, 6, 0), AccessibleName = "缓存目录" };
        directory.Items.AddRange(locations);
        if (locations.Length != 0)
        {
            directory.SelectedIndex = 0;
            activeFolder = locations[0];
        }
        open = ConverterWindow.SimpleButton("打开", 61, 34);
        var choose = ConverterWindow.SimpleButton("选目录", 79, 34);
        var refresh = ConverterWindow.SimpleButton("刷新", 65, 34);
        open.Margin = new Padding(0, 0, 6, 0);
        choose.Margin = new Padding(0, 0, 6, 0);
        pathRow.Controls.Add(directory, 0, 0);
        pathRow.Controls.Add(open, 1, 0);
        pathRow.Controls.Add(choose, 2, 0);
        pathRow.Controls.Add(refresh, 3, 0);
        layout.Controls.Add(pathRow, 0, 0);

        files = new CacheListView { View = View.Details, VirtualMode = true, FullRowSelect = true, MultiSelect = true,
            HideSelection = false, ShowItemToolTips = true, Dock = DockStyle.Fill, Margin = new Padding(0, 9, 0, 0),
            AccessibleName = "网易云缓存文件", ForeColor = ConverterWindow.Ink };
        var title = files.Columns.Add("歌曲 / 文件", 352);
        var artist = files.Columns.Add("歌手", 184);
        var status = files.Columns.Add("缓存状态", 148);
        var original = files.Columns.Add("原始文件名", 77);
        float previousScale = 0;
        Action fitColumns = delegate {
            if (!files.IsHandleCreated) return;
            float scale;
            using (var device = files.CreateGraphics()) scale = device.DpiX / 96F;
            if (scale != previousScale)
            {
                previousScale = scale;
                artist.Width = (int)Math.Ceiling(184 * scale);
                status.Width = (int)Math.Ceiling(148 * scale);
                original.Width = (int)Math.Ceiling(77 * scale);
            }
            title.Width = Math.Max((int)(145 * scale), files.ClientSize.Width - artist.Width - status.Width
                - original.Width - SystemInformation.VerticalScrollBarWidth - 3);
        };
        files.SizeChanged += delegate { fitColumns(); };
        Shown += delegate { fitColumns(); };
        files.RetrieveVirtualItem += delegate(object sender, RetrieveVirtualItemEventArgs e) {
            if (e.ItemIndex >= results.Length) { e.Item = new ListViewItem(); return; }
            var entry = results[e.ItemIndex];
            string filename = Path.GetFileName(entry.Path);
            e.Item = new ListViewItem(new[] { entry.Title, entry.Artist ?? "—", entry.Status, filename }) {
                ToolTipText = entry.Title + (entry.Artist == null ? "" : " — " + entry.Artist) + "\n" + filename
            };
        };
        files.ItemActivate += delegate { SelectCurrent(); };
        files.SelectedIndexChanged += delegate { UpdateSelection(); };
        files.VirtualItemsSelectionRangeChanged += delegate { UpdateSelection(); };
        layout.Controls.Add(files, 0, 1);

        summary = new Label { Height = Font.Height + 3, AutoEllipsis = true, Dock = DockStyle.Fill,
            ForeColor = ConverterWindow.Muted, Margin = new Padding(0, 8, 0, 8) };
        layout.Controls.Add(summary, 0, 2);
        use = ConverterWindow.SimpleButton("使用所选文件", 143, 34);
        use.Anchor = AnchorStyles.Right;
        use.Enabled = false;
        use.Click += delegate { SelectCurrent(); };
        layout.Controls.Add(use, 0, 3);
        AcceptButton = use;
        directory.SelectionChangeCommitted += async delegate { await OpenDirectory(directory.SelectedItem as string); };
        open.Click += async delegate { await OpenDirectory(directory.Text); };
        refresh.Click += async delegate { await Task.WhenAll(LoadFiles(activeFolder), FindDirectories()); };
        choose.Click += async delegate { await PickDirectory(); };
        Shown += async delegate { await Task.WhenAll(LoadFiles(activeFolder), FindDirectories()); };
        FormClosed += delegate {
            if (scan != null) scan.Cancel();
            if (search != null) search.Cancel();
        };
        ResumeLayout(true);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData == Keys.Enter && directory.ContainsFocus && !directory.DroppedDown)
        {
            open.PerformClick();
            return true;
        }
        if (keyData == (Keys.Control | Keys.A) && files.ContainsFocus)
        {
            selectingAll = true;
            files.BeginUpdate();
            try
            {
                for (int index = 0; index < files.VirtualListSize; index++) files.SelectedIndices.Add(index);
            }
            finally { files.EndUpdate(); selectingAll = false; }
            UpdateSelection();
            return true;
        }
        return base.ProcessCmdKey(ref message, keyData);
    }

    private async Task FindDirectories()
    {
        if (search != null) search.Cancel();
        using (var run = new CancellationTokenSource())
        {
            search = run;
            var cancellation = run.Token;
            var existing = directory.Items.Cast<string>().ToArray();
            Text = "网易云缓存 · 正在搜索目录";
            var matches = new Progress<string>(async folder => {
                if (cancellation.IsCancellationRequested || IsDisposed || directory.Items.Contains(folder)) return;
                directory.Items.Add(folder);
                if (activeFolder == null && string.IsNullOrWhiteSpace(directory.Text))
                {
                    directory.SelectedItem = folder;
                    await LoadFiles(folder);
                }
            });
            try
            {
                await Task.Run(() => CacheLibrary.Discover(CacheLibrary.SearchRoots(), existing,
                    ((IProgress<string>)matches).Report, cancellation));
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                if (ReferenceEquals(search, run)) search = null;
                if (!cancellation.IsCancellationRequested && !IsDisposed)
                {
                    Text = "网易云缓存";
                    if (directory.Items.Count == 0) summary.Text = "未找到缓存目录，可以在上方输入路径或点「选目录」。";
                }
            }
        }
    }

    private async Task PickDirectory()
    {
        using (var dialog = new FolderBrowserDialog { Description = "选择网易云缓存或下载文件夹",
            ShowNewFolderButton = false, SelectedPath = activeFolder ?? "" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            await OpenDirectory(dialog.SelectedPath);
        }
    }

    private async Task OpenDirectory(string value)
    {
        int request = ++openRequest;
        string folder = await Task.Run(() => ResolveDirectory(value));
        if (request != openRequest || IsDisposed) return;
        if (folder == null)
        {
            summary.Text = "找不到该目录。请输入完整路径，或点「选目录」。";
            directory.Focus();
            return;
        }
        CacheLibrary.Remember(folder);
        if (!directory.Items.Contains(folder)) directory.Items.Add(folder);
        directory.SelectedItem = folder;
        await LoadFiles(folder);
    }

    private static string ResolveDirectory(string value)
    {
        string path = Environment.ExpandEnvironmentVariables((value ?? "").Trim().Trim('"'));
        try { return Path.IsPathRooted(path) && Directory.Exists(path) ? Path.GetFullPath(path) : null; }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private async Task LoadFiles(string folder)
    {
        if (scan != null) scan.Cancel();
        using (var run = new CancellationTokenSource())
        {
            scan = run;
            var cancellation = run.Token;
            activeFolder = folder;
            files.VirtualListSize = 0;
            results = new CacheFile[0];
            UpdateSelection();
            try
            {
                if (folder == null) { summary.Text = "正在查找缓存目录…"; return; }
                summary.Text = "正在查找缓存…";
                var entries = await Task.Run(() => CacheLibrary.Read(folder, cancellation));
                if (cancellation.IsCancellationRequested) return;
                results = entries;
                files.VirtualListSize = entries.Length;
                if (entries.Length == 0) { summary.Text = "这个文件夹里没有 .uc 或 .ncm 文件。"; return; }
                summary.Text = "找到 " + entries.Length + " 个文件，正在检查…";
                int displayedChecks = 0;
                var updates = new Progress<int>(count => {
                    if (cancellation.IsCancellationRequested || IsDisposed || count <= displayedChecks) return;
                    summary.Text = "已检查 " + count + " / " + entries.Length + " 个文件";
                    files.RedrawItems(displayedChecks, count - 1, true);
                    displayedChecks = count;
                });
                await Task.Run(() => {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    for (int index = 0; index < entries.Length; index++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        entries[index].Status = AudioConverter.InspectCache(entries[index].Path);
                        if (index + 1 == entries.Length || clock.ElapsedMilliseconds >= 200)
                        {
                            ((IProgress<int>)updates).Report(index + 1);
                            clock.Restart();
                        }
                    }
                });
            }
            catch (OperationCanceledException) { }
            catch (IOException) { if (!cancellation.IsCancellationRequested) summary.Text = "无法读取缓存目录，请刷新或重新选择。"; }
            catch (UnauthorizedAccessException) { if (!cancellation.IsCancellationRequested) summary.Text = "无法访问此文件夹，请重新选择。"; }
            finally { if (ReferenceEquals(scan, run)) scan = null; }
        }
    }

    private void SelectCurrent()
    {
        if (files.SelectedIndices.Count == 0) return;
        SelectedPaths = files.SelectedIndices.Cast<int>().Select(index => results[index].Path).ToArray();
        DialogResult = DialogResult.OK;
    }

    private void UpdateSelection()
    {
        if (selectingAll) return;
        int count = files.SelectedIndices.Count;
        use.Enabled = count != 0;
        use.Text = count > 1 ? "使用 " + count + " 个文件" : "使用所选文件";
    }

    private sealed class CacheListView : ListView
    {
        internal CacheListView()
        {
            DoubleBuffered = true;
        }
    }
}
