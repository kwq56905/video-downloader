using System.Diagnostics;

namespace VideoDownloader;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

public sealed class MainForm : Form
{
    private readonly List<DownloadItem> _items = DownloadStore.Load();
    private readonly DownloadEngine _engine = new();
    private readonly DataGridView _grid = new();
    private readonly TreeView _categories = new();
    private readonly Label _statusLabel = new();
    private readonly Label _licenseLabel = new();
    private readonly ProgressBar _overallProgress = new();
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 500 };
    private string _categoryFilter = "All Downloads";
    private bool _licenseOk;
    private string _licenseText = "Checking license...";

    private static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public MainForm()
    {
        Text = "Video Downloader";
        Width = 1080;
        Height = 640;
        MinimumSize = new Size(860, 480);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Color.FromArgb(245, 247, 250);

        BuildMenu();
        BuildToolbar();
        BuildBody();
        BuildStatusBar();

        _refreshTimer.Tick += (_, _) => RefreshGrid();
        _refreshTimer.Start();
        RefreshGrid();

        Shown += async (_, _) => await CheckLicenseAsync();
        FormClosing += (_, _) =>
        {
            foreach (var item in _items.Where(i => i.Status == DownloadStatus.Downloading))
            {
                item.PauseRequested = true;
                item.Cts?.Cancel();
                item.Status = DownloadStatus.Paused;
            }
            DownloadStore.Save(_items);
        };
    }

    private void BuildMenu()
    {
        var menu = new MenuStrip { BackColor = Color.White };
        var tasks = new ToolStripMenuItem("Tasks");
        tasks.DropDownItems.Add("Add new download...", null, async (_, _) => await AddDownloadAsync());
        tasks.DropDownItems.Add("Resume", null, (_, _) => ResumeSelected());
        tasks.DropDownItems.Add("Pause", null, (_, _) => PauseSelected());
        tasks.DropDownItems.Add(new ToolStripSeparator());
        tasks.DropDownItems.Add("Exit", null, (_, _) => Close());

        var help = new ToolStripMenuItem("Help");
        help.DropDownItems.Add("Activation", null, async (_, _) => await ShowActivationAsync());
        help.DropDownItems.Add("About", null, (_, _) =>
            MessageBox.Show(
                "Video Downloader\n\nIDM-style download manager.\n" +
                "Paste a video page link or direct video link.\n" +
                "DRM-protected videos (Netflix, Prime Video, etc.) cannot be downloaded.",
                "About", MessageBoxButtons.OK, MessageBoxIcon.Information));

        menu.Items.AddRange(new ToolStripItem[] { tasks, help });
        MainMenuStrip = menu;
        Controls.Add(menu);
    }

    private ToolStripButton MakeButton(string text, EventHandler onClick)
    {
        var btn = new ToolStripButton(text)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Padding = new Padding(10, 6, 10, 6),
            Margin = new Padding(4, 2, 4, 2)
        };
        btn.Click += onClick;
        return btn;
    }

    private void BuildToolbar()
    {
        var toolbar = new ToolStrip
        {
            Dock = DockStyle.Top,
            BackColor = Color.White,
            GripStyle = ToolStripGripStyle.Hidden,
            Padding = new Padding(6, 4, 6, 4)
        };
        toolbar.Items.Add(MakeButton("+  Add URL", async (_, _) => await AddDownloadAsync()));
        toolbar.Items.Add(MakeButton("▶  Resume", (_, _) => ResumeSelected()));
        toolbar.Items.Add(MakeButton("⏸  Pause", (_, _) => PauseSelected()));
        toolbar.Items.Add(MakeButton("🗑  Delete", (_, _) => DeleteSelected()));
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(MakeButton("📁  Open Folder", (_, _) => OpenFolder()));
        Controls.Add(toolbar);
    }

    private void BuildBody()
    {
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            SplitterDistance = 200,
            FixedPanel = FixedPanel.Panel1
        };

        _categories.Dock = DockStyle.Fill;
        _categories.BorderStyle = BorderStyle.None;
        _categories.BackColor = Color.White;
        _categories.Font = new Font("Segoe UI", 10f);
        var root = _categories.Nodes.Add("All Downloads");
        foreach (var cat in new[] { "Video", "Audio", "Compressed", "Documents", "Programs", "Other" })
            root.Nodes.Add(cat);
        root.Expand();
        _categories.SelectedNode = root;
        _categories.AfterSelect += (_, e) =>
        {
            _categoryFilter = e.Node?.Text ?? "All Downloads";
            RefreshGrid();
        };
        split.Panel1.Controls.Add(_categories);

        _grid.Dock = DockStyle.Fill;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.None;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.ReadOnly = true;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.RowHeadersVisible = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.ColumnHeadersHeight = 34;
        _grid.RowTemplate.Height = 34;
        _grid.Columns.Add("FileName", "File Name");
        _grid.Columns.Add("Size", "Size");
        _grid.Columns.Add("Progress", "Progress");
        _grid.Columns.Add("Speed", "Transfer rate");
        _grid.Columns.Add("Eta", "Time left");
        _grid.Columns.Add("Status", "Status");
        _grid.Columns[0].FillWeight = 34;
        _grid.Columns[1].FillWeight = 12;
        _grid.Columns[2].FillWeight = 16;
        _grid.Columns[3].FillWeight = 14;
        _grid.Columns[4].FillWeight = 12;
        _grid.Columns[5].FillWeight = 14;
        _grid.CellDoubleClick += (_, _) => OpenSelectedFile();
        split.Panel2.Controls.Add(_grid);

        Controls.Add(split);
        split.BringToFront();
    }

    private void BuildStatusBar()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 34, BackColor = Color.White };
        _statusLabel.AutoSize = false;
        _statusLabel.Dock = DockStyle.Left;
        _statusLabel.Width = 430;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _statusLabel.Padding = new Padding(10, 0, 0, 0);

        _licenseLabel.AutoSize = false;
        _licenseLabel.Dock = DockStyle.Right;
        _licenseLabel.Width = 360;
        _licenseLabel.TextAlign = ContentAlignment.MiddleRight;
        _licenseLabel.Padding = new Padding(0, 0, 10, 0);
        _licenseLabel.ForeColor = Color.FromArgb(20, 110, 60);

        _overallProgress.Dock = DockStyle.Fill;
        _overallProgress.Style = ProgressBarStyle.Continuous;

        panel.Controls.Add(_overallProgress);
        panel.Controls.Add(_statusLabel);
        panel.Controls.Add(_licenseLabel);
        Controls.Add(panel);
    }

    private async Task CheckLicenseAsync()
    {
        var result = await LicenseManager.ValidateSavedAsync();
        if (result.Ok)
        {
            _licenseOk = true;
            _licenseText = $"License: {LicenseManager.PlanLabel(result.Plan)} • Expires {result.ExpiresAt:dd MMM yyyy}" +
                           (result.OfflineGrace ? " (offline)" : "");
            _licenseLabel.Text = _licenseText;
            return;
        }
        _licenseOk = false;
        _licenseLabel.Text = "Not activated";
        await ShowActivationAsync();
    }

    private async Task ShowActivationAsync()
    {
        using var dialog = new ActivationForm();
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result is { Ok: true } result)
        {
            _licenseOk = true;
            _licenseText = $"License: {LicenseManager.PlanLabel(result.Plan)} • Expires {result.ExpiresAt:dd MMM yyyy}";
            _licenseLabel.Text = _licenseText;
            MessageBox.Show("Activated successfully!", "Video Downloader",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        await Task.CompletedTask;
    }

    private async Task AddDownloadAsync()
    {
        if (!_licenseOk)
        {
            await ShowActivationAsync();
            if (!_licenseOk) return;
        }

        using var dialog = new AddUrlForm(DefaultFolder);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var url = dialog.Url.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url;

        string downloadUrl = url;
        string? title = null;

        if (!MediaScanner.IsDirectMedia(url))
        {
            _statusLabel.Text = "Scanning page for videos...";
            try
            {
                var (pageTitle, links) = await MediaScanner.ScanPageAsync(
                    DownloadEngine.Http, url, CancellationToken.None);
                title = pageTitle;
                if (links.Count == 0)
                {
                    MessageBox.Show(
                        "No downloadable video found on this page.\n\n" +
                        "Tip: in Chrome, right-click the video and choose \"Copy video address\" if available, then paste that link here.",
                        "Video Downloader", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _statusLabel.Text = "Ready";
                    return;
                }
                if (links.Count == 1)
                {
                    downloadUrl = links[0];
                }
                else
                {
                    using var picker = new LinkPickerForm(links);
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    downloadUrl = picker.SelectedLink;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not scan this page:\n" + ex.Message,
                    "Video Downloader", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _statusLabel.Text = "Ready";
                return;
            }
        }

        var fileName = MediaScanner.FileNameFromUrl(downloadUrl, title);
        var item = new DownloadItem
        {
            Url = downloadUrl,
            FileName = UniqueFileName(dialog.SaveFolder, fileName),
            SaveFolder = dialog.SaveFolder,
            Category = MediaScanner.CategoryFor(fileName),
            Status = DownloadStatus.Queued
        };
        _items.Insert(0, item);
        DownloadStore.Save(_items);
        RefreshGrid(selectId: item.Id);

        if (dialog.StartNow)
            _ = StartDownloadAsync(item);
        else
        {
            item.Status = DownloadStatus.Paused;
            DownloadStore.Save(_items);
            RefreshGrid(selectId: item.Id);
        }
    }

    private static string UniqueFileName(string folder, string fileName)
    {
        var candidate = fileName;
        var ext = Path.GetExtension(fileName);
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        int i = 1;
        while (File.Exists(Path.Combine(folder, candidate)) ||
               File.Exists(Path.Combine(folder, candidate + ".part")))
        {
            candidate = $"{baseName} ({i}){ext}";
            i++;
        }
        return candidate;
    }

    private async Task StartDownloadAsync(DownloadItem item)
    {
        if (item.Status == DownloadStatus.Downloading) return;
        item.Status = DownloadStatus.Downloading;
        item.Error = null;
        item.PauseRequested = false;
        item.Cts = new CancellationTokenSource();
        RefreshGrid(selectId: item.Id);
        try
        {
            await _engine.DownloadAsync(item, item.Cts.Token);
            item.Status = DownloadStatus.Completed;
            item.SpeedBytesPerSec = 0;
        }
        catch (OperationCanceledException)
        {
            item.Status = item.PauseRequested ? DownloadStatus.Paused : DownloadStatus.Cancelled;
            item.SpeedBytesPerSec = 0;
        }
        catch (Exception ex)
        {
            item.Status = DownloadStatus.Failed;
            item.Error = ex.Message;
            item.SpeedBytesPerSec = 0;
        }
        finally
        {
            item.Cts?.Dispose();
            item.Cts = null;
            DownloadStore.Save(_items);
            RefreshGrid(selectId: item.Id);
        }
    }

    private DownloadItem? SelectedItem()
    {
        if (_grid.CurrentRow?.Tag is string id)
            return _items.FirstOrDefault(i => i.Id == id);
        return null;
    }

    private void ResumeSelected()
    {
        var item = SelectedItem();
        if (item == null) return;
        if (item.Status is DownloadStatus.Paused or DownloadStatus.Queued
            or DownloadStatus.Failed or DownloadStatus.Cancelled)
            _ = StartDownloadAsync(item);
    }

    private void PauseSelected()
    {
        var item = SelectedItem();
        if (item?.Status != DownloadStatus.Downloading) return;
        item.PauseRequested = true;
        item.Cts?.Cancel();
    }

    private void DeleteSelected()
    {
        var item = SelectedItem();
        if (item == null) return;
        var answer = MessageBox.Show($"Remove \"{item.FileName}\" from the list?",
            "Video Downloader", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        item.PauseRequested = false;
        item.Cts?.Cancel();
        _items.Remove(item);
        DownloadStore.Save(_items);
        RefreshGrid();
    }

    private void OpenFolder()
    {
        var item = SelectedItem();
        var folder = item?.SaveFolder ?? DefaultFolder;
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    private void OpenSelectedFile()
    {
        var item = SelectedItem();
        if (item?.Status == DownloadStatus.Completed && File.Exists(item.FullPath))
            Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true });
    }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "-";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size:0.##} {units[unit]}";
    }

    private void RefreshGrid(string? selectId = null)
    {
        var selectedId = selectId ?? (_grid.CurrentRow?.Tag as string);
        var visible = _items
            .Where(i => _categoryFilter == "All Downloads" || i.Category == _categoryFilter)
            .ToList();

        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var item in visible)
        {
            string eta = "-";
            if (item.Status == DownloadStatus.Downloading && item.SpeedBytesPerSec > 0 && item.TotalBytes > item.DownloadedBytes)
            {
                var seconds = (item.TotalBytes - item.DownloadedBytes) / item.SpeedBytesPerSec;
                eta = TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss");
            }
            var progress = item.TotalBytes > 0
                ? $"{item.Percent:0.#}%  ({FormatSize(item.DownloadedBytes)})"
                : FormatSize(item.DownloadedBytes);
            var status = item.Status == DownloadStatus.Failed && item.Error != null
                ? "Failed"
                : item.Status.ToString();
            int rowIndex = _grid.Rows.Add(
                item.FileName,
                FormatSize(item.TotalBytes),
                progress,
                item.Status == DownloadStatus.Downloading ? FormatSize((long)item.SpeedBytesPerSec) + "/s" : "-",
                eta,
                status);
            _grid.Rows[rowIndex].Tag = item.Id;
            if (item.Id == selectedId)
                _grid.CurrentCell = _grid.Rows[rowIndex].Cells[0];
        }
        _grid.ResumeLayout();

        var active = _items.FirstOrDefault(i => i.Status == DownloadStatus.Downloading);
        if (active != null)
        {
            _statusLabel.Text = $"Downloading {active.FileName} - {active.Percent:0.#}%";
            _overallProgress.Value = (int)Math.Clamp(active.Percent, 0, 100);
        }
        else
        {
            _statusLabel.Text = $"{_items.Count} download(s)  •  " +
                $"{_items.Count(i => i.Status == DownloadStatus.Completed)} completed";
            _overallProgress.Value = 0;
        }
        _licenseLabel.Text = _licenseText;
    }
}
