using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class CacheWindow : Form
{
    private readonly ComboBox directory;
    private readonly ComboBox quality;
    private readonly TextBox query;
    private readonly Button clear;
    private readonly SongGrid files;
    private readonly Label summary;
    private readonly Label empty;
    private readonly Label count;
    private readonly Button use;
    private readonly Button selectAll;
    private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
    private CancellationTokenSource scan;
    private CacheFile[] entries = new CacheFile[0];
    private CacheFile[] results = new CacheFile[0];
    private string activeFolder;
    private int request;
    private int sortColumn = -1;
    private bool descending;
    private bool updating;
    private bool editing;
    private int checkedFiles;

    internal string[] SelectedPaths { get; private set; }

    internal CacheWindow(Task<string[]> locations, Icon icon)
    {
        SuspendLayout();
        Text = "网易云目录";
        Icon = icon;
        Font = new Font("Microsoft YaHei UI", 9.5F);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(942, 556);
        MinimumSize = new Size(666, 386);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(247, 249, 253);
        ForeColor = ConverterWindow.Ink;
        var layout = Row(1);
        layout.RowCount = 4;
        layout.RowStyles.Clear();
        layout.Padding = new Padding(16, 15, 16, 13);
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 53));
        Controls.Add(layout);

        var pathRow = Row(4, 1);
        pathRow.Margin = new Padding(0, 0, 0, 11);
        var label = new Label { Text = "网易云目录", AutoSize = true, Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 9, 0), Font = new Font(Font, FontStyle.Bold) };
        directory = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(0, 0, 8, 0), AccessibleName = "网易云目录，可输入路径并按回车打开",
            FlatStyle = FlatStyle.Standard, ForeColor = ConverterWindow.Ink, IntegralHeight = false, DropDownHeight = 180 };
        var choose = ConverterWindow.SimpleButton("选择目录", 94, 35);
        choose.Margin = new Padding(0, 0, 8, 0);
        var refresh = ConverterWindow.SimpleButton("刷新", 66, 35);
        pathRow.Controls.Add(label, 0, 0);
        pathRow.Controls.Add(directory, 1, 0);
        pathRow.Controls.Add(choose, 2, 0);
        pathRow.Controls.Add(refresh, 3, 0);
        layout.Controls.Add(pathRow, 0, 0);

        var tools = Row(3);
        tools.Margin = new Padding(0, 0, 0, 12);
        var search = new SearchField();
        query = search.Input;
        clear = search.ClearButton;
        tools.Controls.Add(search, 0, 0);
        quality = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 133,
            Anchor = AnchorStyles.Left, Margin = new Padding(12, 0, 0, 0), AccessibleName = "筛选源音质",
            ForeColor = ConverterWindow.Ink };
        quality.Items.Add("全部音质");
        quality.SelectedIndex = 0;
        tools.Controls.Add(quality, 1, 0);
        count = new Label { AutoSize = true, Anchor = AnchorStyles.Right,
            Margin = new Padding(12, 0, 0, 0), ForeColor = ConverterWindow.Muted };
        tools.Controls.Add(count, 2, 0);
        layout.Controls.Add(tools, 0, 1);

        var list = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(1),
            BackColor = Color.FromArgb(214, 224, 240) };
        files = new SongGrid();
        files.CellValueNeeded += delegate(object sender, DataGridViewCellValueEventArgs e) {
            if (e.RowIndex >= results.Length || e.RowIndex < 0) return;
            CacheFile entry = results[e.RowIndex];
            switch (e.ColumnIndex)
            {
                case 0: e.Value = entry.Title; break;
                case 1: e.Value = entry.Artist.Length == 0 ? "—" : entry.Artist; break;
                case 2: e.Value = entry.Quality; break;
                case 3: e.Value = entry.Status; break;
                case 4: e.Value = entry.Name; break;
            }
        };
        files.CellToolTipTextNeeded += delegate(object sender, DataGridViewCellToolTipTextNeededEventArgs e) {
            if (e.RowIndex < 0 || e.RowIndex >= results.Length) return;
            var entry = results[e.RowIndex];
            e.ToolTipText = e.ColumnIndex == 2 ? entry.Quality + "  ·  " + entry.QualitySource :
                e.ColumnIndex == 3 ? entry.Status : entry.Title + (entry.Artist.Length == 0 ? "" : " — " + entry.Artist)
                    + Environment.NewLine + entry.Path;
        };
        files.ColumnHeaderMouseClick += delegate(object sender, DataGridViewCellMouseEventArgs e) {
            if (e.Button != MouseButtons.Left || e.ColumnIndex < 0 || e.ColumnIndex == 3) return;
            descending = e.ColumnIndex == sortColumn ? !descending : e.ColumnIndex == 2;
            sortColumn = e.ColumnIndex;
            foreach (DataGridViewColumn column in files.Columns)
                column.HeaderCell.SortGlyphDirection = column.Index == sortColumn
                    ? (descending ? SortOrder.Descending : SortOrder.Ascending) : SortOrder.None;
            ApplyFilter();
        };
        files.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs e) {
            if (e.RowIndex >= 0) SelectCurrent();
        };
        files.SelectionChanged += delegate { UpdateSelection(); };
        list.Controls.Add(files);
        empty = new Label { BackColor = Color.White, ForeColor = ConverterWindow.Muted, TextAlign = ContentAlignment.MiddleCenter,
            Visible = false, Dock = DockStyle.Fill, Margin = Padding.Empty, AutoEllipsis = true };
        list.Controls.Add(empty);
        empty.BringToFront();
        layout.Controls.Add(list, 0, 2);

        var footer = Row(3);
        footer.Margin = new Padding(0, 13, 0, 0);
        summary = new Label { AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = ConverterWindow.Muted, Margin = new Padding(0, 0, 6, 0) };
        footer.Controls.Add(summary, 0, 0);
        selectAll = ConverterWindow.SimpleButton("全选结果", 96, 38);
        selectAll.Enabled = false;
        selectAll.Margin = new Padding(0, 0, 9, 0);
        footer.Controls.Add(selectAll, 1, 0);
        use = ConverterWindow.SimpleButton("使用所选文件", 162, 38);
        use.Enabled = false;
        use.FlatAppearance.MouseOverBackColor = Color.FromArgb(21, 60, 187);
        use.FlatAppearance.MouseDownBackColor = Color.FromArgb(18, 48, 147);
        footer.Controls.Add(use, 2, 0);
        layout.Controls.Add(footer, 0, 3);

        use.Click += delegate { SelectCurrent(); };
        selectAll.Click += delegate { ToggleAll(); };
        directory.TextUpdate += delegate {
            request++;
            editing = true;
            UpdateSelection();
        };
        directory.SelectionChangeCommitted += async delegate { await OpenDirectory(directory.SelectedItem as string); };
        choose.Click += async delegate { await PickDirectory(); };
        refresh.Click += async delegate {
            if (editing) await OpenDirectory(directory.Text);
            else await Discover(null, false);
        };
        query.TextChanged += delegate { ApplyFilter(); };
        clear.Click += delegate { query.Clear(); query.Focus(); };
        quality.SelectedIndexChanged += delegate { ApplyFilter(); };
        Shown += async delegate {
            files.Fit();
            query.Focus();
            await Discover(locations, true);
        };
        FormClosed += delegate {
            request++;
            if (scan != null) scan.Cancel();
            lifetime.Cancel();
            lifetime.Dispose();
        };
        ResumeLayout(true);
    }

    private static TableLayoutPanel Row(int columns, int stretch = 0)
    {
        var row = new TableLayoutPanel { ColumnCount = columns, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty };
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < columns; i++)
            row.ColumnStyles.Add(i == stretch ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        return row;
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.F)) { query.Focus(); query.SelectAll(); return true; }
        if (keyData == Keys.Escape && !directory.DroppedDown && !quality.DroppedDown)
        {
            if (editing && activeFolder != null)
            {
                directory.Text = activeFolder;
                editing = false;
                UpdateSelection();
            }
            else if (query.TextLength > 0) { query.Clear(); query.Focus(); }
            else if (quality.SelectedIndex > 0) quality.SelectedIndex = 0;
            else Close();
            return true;
        }
        if (keyData == Keys.Enter && directory.ContainsFocus && !directory.DroppedDown)
        {
            OpenTypedPath();
            return true;
        }
        if (query.Focused && (keyData == Keys.Enter || keyData == Keys.Down))
        {
            if (results.Length > 0) { files.Focus(); files.CurrentCell = files[0, 0]; files.Rows[0].Selected = true; }
            return true;
        }
        if (keyData == (Keys.Control | Keys.A) && files.ContainsFocus)
        {
            files.SelectAll();
            return true;
        }
        if (keyData == Keys.Enter && files.ContainsFocus) { SelectCurrent(); return true; }
        return base.ProcessCmdKey(ref message, keyData);
    }

    private async void OpenTypedPath() { await OpenDirectory(directory.Text); }

    private async Task Discover(Task<string[]> initial, bool first)
    {
        int current = ++request;
        var token = lifetime.Token;
        if (activeFolder == null) ShowMessage("正在查找网易云目录…");
        try
        {
            var paths = await (initial ?? Task.Run(() => CacheLibrary.Locations(token), token));
            if (current != request || token.IsCancellationRequested) return;
            directory.Items.Clear();
            directory.Items.AddRange(paths);
            string folder = paths.FirstOrDefault(p => string.Equals(activeFolder, p, StringComparison.OrdinalIgnoreCase))
                ?? paths.FirstOrDefault() ?? activeFolder;
            if (folder == null)
            {
                ShowMessage("未找到网易云目录，请点击「选择目录」或粘贴文件夹路径。");
                if (first) await PickDirectory();
                return;
            }
            await OpenDirectory(folder, false);
        }
        catch (OperationCanceledException) { }
    }

    private async Task PickDirectory()
    {
        using (var dialog = new FolderBrowserDialog { Description = "选择网易云音乐的缓存或下载目录",
            ShowNewFolderButton = false, SelectedPath = activeFolder ?? "" })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK && !IsDisposed) await OpenDirectory(dialog.SelectedPath);
        }
    }

    private async Task OpenDirectory(string value, bool remember = true)
    {
        int current = ++request;
        string folder = await Task.Run(() => ResolveDirectory(value));
        if (current != request || IsDisposed) return;
        if (folder == null)
        {
            editing = true;
            UpdateSelection();
            summary.Text = "目录不存在，请检查路径或重新选择。";
            if (entries.Length == 0) ShowMessage(summary.Text);
            directory.Focus();
            return;
        }
        editing = false;
        if (!directory.Items.Contains(folder)) directory.Items.Add(folder);
        directory.SelectedItem = folder;
        bool changed = activeFolder != null && !string.Equals(activeFolder, folder, StringComparison.OrdinalIgnoreCase);
        activeFolder = folder;
        if (changed)
        {
            updating = true;
            try { query.Clear(); quality.SelectedIndex = 0; }
            finally { updating = false; }
        }
        await LoadFiles(folder, remember);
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

    private void ShowMessage(string message)
    {
        files.Visible = false;
        empty.Text = message;
        empty.Visible = true;
        count.Text = "";
    }

    private void ResetResults(CacheFile[] items, string previous = null)
    {
        updating = true;
        try
        {
            files.RowCount = 0;
            results = new CacheFile[0];
            entries = items;
            checkedFiles = 0;
            quality.Items.Clear();
            quality.Items.Add("全部音质");
            foreach (var name in items.OrderByDescending(item => item.QualityRank).Select(item => item.Quality).Distinct())
                quality.Items.Add(name);
            quality.SelectedIndex = previous != null && quality.Items.Contains(previous) ? quality.Items.IndexOf(previous) : 0;
        }
        finally { updating = false; }
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (updating) return;
        updating = true;
        try
        {
            var chosen = new HashSet<CacheFile>(Selected());
            string tier = quality.SelectedIndex > 0 ? (string)quality.SelectedItem : null;
            var filtered = LibraryView.Filter(entries, query.Text, tier, sortColumn, descending);
            files.RowCount = 0;
            results = filtered;
            files.RowCount = results.Length;
            files.CurrentCell = null;
            files.ClearSelection();
            if (chosen.Count > 0 && results.Length > 0 && results.All(chosen.Contains)) files.SelectAll();
            else if (chosen.Count > 0)
                for (int i = 0; i < results.Length; i++)
                    if (chosen.Contains(results[i])) files.Rows[i].Selected = true;
            if (entries.Length > 0)
            {
                empty.Text = "没有匹配的文件\n\n试试文件名、歌曲 ID，或切换到「全部音质」。";
                empty.Visible = results.Length == 0;
                files.Visible = results.Length != 0;
                count.Text = (results.Length == entries.Length ? "" : results.Length.ToString("N0") + " / ")
                    + entries.Length.ToString("N0") + " 个文件";
            }
        }
        finally { updating = false; }
        UpdateSelection();
    }

    private async Task LoadFiles(string folder, bool remember)
    {
        if (scan != null) scan.Cancel();
        using (var run = new CancellationTokenSource())
        {
            scan = run;
            var cancellation = run.Token;
            string previous = quality.SelectedIndex > 0 ? (string)quality.SelectedItem : null;
            ResetResults(new CacheFile[0]);
            ShowMessage("正在读取歌曲信息…");
            try
            {
                var items = await Task.Run(() => CacheLibrary.Read(folder, cancellation));
                if (cancellation.IsCancellationRequested) return;
                if (items.Length == 0) { ShowMessage("目录里没有 .uc 或 .ncm 文件，请选择其他目录。"); return; }
                if (remember) CacheLibrary.Remember(folder);
                ResetResults(items, previous);
                var updates = new Progress<int>(number => {
                    if (cancellation.IsCancellationRequested || IsDisposed || number <= checkedFiles) return;
                    checkedFiles = number;
                    UpdateSummary();
                    files.InvalidateColumn(3);
                });
                await Task.Run(() => {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    for (int index = 0; index < items.Length; index++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        items[index].Status = AudioConverter.InspectCache(items[index].Path);
                        if (index + 1 == items.Length || clock.ElapsedMilliseconds >= 250)
                        {
                            ((IProgress<int>)updates).Report(index + 1);
                            clock.Restart();
                        }
                    }
                });
            }
            catch (OperationCanceledException) { }
            catch (IOException) { if (!cancellation.IsCancellationRequested) ShowMessage("无法读取目录，请刷新或重新选择。"); }
            catch (UnauthorizedAccessException) { if (!cancellation.IsCancellationRequested) ShowMessage("无法访问此文件夹，请重新选择。"); }
            finally { if (ReferenceEquals(scan, run)) scan = null; }
        }
    }

    private IEnumerable<CacheFile> Selected()
    {
        return files.SelectedRows.Cast<DataGridViewRow>().Select(row => row.Index)
            .Where(index => index >= 0 && index < results.Length).OrderBy(index => index).Select(index => results[index]);
    }

    private void ToggleAll()
    {
        if (files.Rows.GetRowCount(DataGridViewElementStates.Selected) == results.Length) files.ClearSelection();
        else files.SelectAll();
        UpdateSelection();
    }

    private void SelectCurrent()
    {
        if (!use.Enabled) return;
        SelectedPaths = Selected().Select(item => item.Path).ToArray();
        if (SelectedPaths.Length > 0) DialogResult = DialogResult.OK;
    }

    private void UpdateSummary()
    {
        if (editing) summary.Text = "按回车打开输入的路径";
        else if (entries.Length == 0) summary.Text = "";
        else if (checkedFiles < entries.Length) summary.Text = "正在检查文件    " + checkedFiles.ToString("N0")
            + " / " + entries.Length.ToString("N0");
        else summary.Text = "检查完成    按住 Ctrl 或 Shift 可多选";
    }

    private void UpdateSelection()
    {
        if (updating) return;
        int total = files.Rows.GetRowCount(DataGridViewElementStates.Selected);
        selectAll.Enabled = results.Length > 0 && !editing;
        selectAll.Text = results.Length > 0 && total == results.Length ? "取消全选" : "全选结果";
        use.Enabled = total > 0 && !editing;
        use.Text = use.Enabled ? "使用 " + total.ToString("N0") + " 个文件" : "使用所选文件";
        use.BackColor = use.Enabled ? ConverterWindow.Blue : Color.FromArgb(226, 234, 249);
        use.ForeColor = use.Enabled ? Color.White : ConverterWindow.Muted;
        use.FlatAppearance.BorderColor = use.BackColor;
        UpdateSummary();
    }

    private sealed class SongGrid : DataGridView
    {
        internal SongGrid()
        {
            DoubleBuffered = true;
            AccessibleName = "网易云歌曲文件";
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            BackgroundColor = Color.White;
            BorderStyle = BorderStyle.None;
            VirtualMode = true;
            ReadOnly = true;
            MultiSelect = true;
            AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = false;
            RowHeadersVisible = false;
            EnableHeadersVisualStyles = false;
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            GridColor = Color.FromArgb(234, 239, 247);
            ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle {
                BackColor = Color.FromArgb(233, 239, 250), ForeColor = ConverterWindow.Muted,
                SelectionBackColor = Color.FromArgb(233, 239, 250), SelectionForeColor = ConverterWindow.Ink,
                Alignment = DataGridViewContentAlignment.MiddleLeft, WrapMode = DataGridViewTriState.False
            };
            DefaultCellStyle = new DataGridViewCellStyle {
                ForeColor = ConverterWindow.Ink, BackColor = Color.White, SelectionBackColor = Color.FromArgb(221, 233, 255),
                SelectionForeColor = Color.FromArgb(17, 55, 151), WrapMode = DataGridViewTriState.False
            };
            string[] labels = { "歌曲", "歌手", "源音质", "文件状态", "文件名" };
            int[] weights = { 32, 21, 14, 14, 19 };
            for (int i = 0; i < labels.Length; i++)
            {
                Columns.Add(new DataGridViewTextBoxColumn { HeaderText = labels[i], FillWeight = weights[i],
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                    SortMode = i == 3 ? DataGridViewColumnSortMode.NotSortable : DataGridViewColumnSortMode.Programmatic });
            }
            Columns[1].DefaultCellStyle.ForeColor = ConverterWindow.Muted;
            Columns[4].DefaultCellStyle.ForeColor = ConverterWindow.Muted;
        }

        internal void Fit()
        {
            float scale;
            using (var graphics = CreateGraphics()) scale = graphics.DpiX / 96F;
            ColumnHeadersHeight = (int)Math.Round(35 * scale);
            RowTemplate.Height = (int)Math.Round(35 * scale);
            var pad = new Padding((int)(9 * scale), 0, (int)(3 * scale), 0);
            ColumnHeadersDefaultCellStyle.Padding = DefaultCellStyle.Padding = pad;
            RowsDefaultCellStyle.Padding = pad;
            var widths = new[] { 126, 87, 101, 101, 100 };
            for (int i = 0; i < widths.Length; i++) Columns[i].MinimumWidth = (int)(widths[i] * scale);
        }

        protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e)
        {
            base.OnCellFormatting(e);
            if (e.RowIndex < 0 || e.Value == null) return;
            string value = (string)e.Value;
            if (e.ColumnIndex == 2)
                e.CellStyle.ForeColor = value == "未知" ? ConverterWindow.Muted : ConverterWindow.Blue;
            if (e.ColumnIndex != 3) return;
            if (value.StartsWith("完整 ·", StringComparison.Ordinal))
            {
                e.Value = "完整";
                e.CellStyle.ForeColor = Color.FromArgb(9, 120, 93);
            }
            else if (value.Contains("完整性未知")) { e.Value = "未校验"; e.CellStyle.ForeColor = ConverterWindow.Muted; }
            else if (value == "待检查") e.CellStyle.ForeColor = ConverterWindow.Muted;
            else
            {
                if (value == "不完整或已损坏") e.Value = "异常";
                e.CellStyle.ForeColor = Color.FromArgb(172, 54, 45);
            }
            e.FormattingApplied = true;
        }
    }

    private sealed class SearchField : Panel
    {
        internal readonly TextBox Input;
        internal readonly Button ClearButton;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr showOnFocus, string text);

        internal SearchField()
        {
            DoubleBuffered = true;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            BackColor = Color.White;
            Input = new TextBox { BorderStyle = BorderStyle.None, ForeColor = ConverterWindow.Ink,
                AccessibleName = "搜索歌曲、歌手或文件名", MaxLength = 512 };
            Input.HandleCreated += delegate { SendMessage(Input.Handle, 0x1501, new IntPtr(1), Input.AccessibleName); };
            Input.Enter += delegate { Invalidate(); };
            Input.Leave += delegate { Invalidate(); };
            ClearButton = ConverterWindow.SimpleButton("清空", 0, 0);
            ClearButton.AccessibleName = "清空搜索";
            ClearButton.ForeColor = ConverterWindow.Blue;
            ClearButton.FlatAppearance.BorderSize = 0;
            ClearButton.Visible = false;
            Input.TextChanged += delegate { ClearButton.Visible = Input.TextLength > 0; Invalidate(); };
            Controls.Add(Input);
            Controls.Add(ClearButton);
            Click += delegate { Input.Focus(); };
            Resize += delegate { Arrange(); };
            HandleCreated += delegate { Arrange(); };
        }

        private void Arrange()
        {
            if (!IsHandleCreated) return;
            float scale;
            using (var graphics = CreateGraphics()) scale = graphics.DpiX / 96F;
            int left = (int)(36 * scale), right = (int)(66 * scale);
            Input.SetBounds(left, (Height - Input.PreferredHeight) / 2, Math.Max(1, Width - left - right), Input.PreferredHeight);
            ClearButton.SetBounds(Width - right, 2, right - 2, Math.Max(1, Height - 4));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            float scale = g.DpiX / 96F;
            using (var border = new Pen(Input.Focused ? ConverterWindow.Blue : ConverterWindow.Line, Math.Max(1F, scale)))
                g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(ConverterWindow.Muted, 1.6F * scale))
            {
                g.DrawEllipse(pen, 12 * scale, Height / 2F - 7 * scale, 11 * scale, 11 * scale);
                g.DrawLine(pen, 21.5F * scale, Height / 2F + 2.5F * scale, 26 * scale, Height / 2F + 7 * scale);
            }
            if (Input.TextLength == 0)
                TextRenderer.DrawText(g, "Ctrl+F", Font, new Rectangle(ClearButton.Left, 0, ClearButton.Width, Height),
                    ConverterWindow.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
