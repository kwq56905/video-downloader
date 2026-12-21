namespace VideoDownloader;

public sealed class AddUrlForm : Form
{
    private readonly TextBox _urlBox = new();
    private readonly TextBox _folderBox = new();
    public string Url => _urlBox.Text;
    public string SaveFolder => _folderBox.Text;
    public bool StartNow { get; private set; } = true;

    public AddUrlForm(string defaultFolder)
    {
        Text = "Add new download";
        Width = 620;
        Height = 300;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.5f);

        var urlLabel = new Label { Text = "Address (URL):", Left = 18, Top = 18, Width = 200 };
        _urlBox.Left = 18; _urlBox.Top = 44; _urlBox.Width = 568;
        _urlBox.PlaceholderText = "Paste video page link or direct video link";
        try
        {
            if (Clipboard.ContainsText())
            {
                var clip = Clipboard.GetText().Trim();
                if (clip.StartsWith("http://") || clip.StartsWith("https://"))
                    _urlBox.Text = clip;
            }
        }
        catch { }

        var folderLabel = new Label { Text = "Save to:", Left = 18, Top = 88, Width = 200 };
        _folderBox.Left = 18; _folderBox.Top = 114; _folderBox.Width = 468;
        _folderBox.Text = defaultFolder;
        var browse = new Button { Text = "Browse...", Left = 496, Top = 112, Width = 90, Height = 30 };
        browse.Click += (_, _) =>
        {
            using var picker = new FolderBrowserDialog { SelectedPath = _folderBox.Text };
            if (picker.ShowDialog(this) == DialogResult.OK)
                _folderBox.Text = picker.SelectedPath;
        };

        var note = new Label
        {
            Text = "Video page link doge to app page scan karke video dhoondh legi.\nDirect MP4/WebM link bhi chalega.",
            Left = 18, Top = 158, Width = 568, Height = 42,
            ForeColor = Color.FromArgb(90, 100, 115)
        };

        var startBtn = new Button
        {
            Text = "Start Download", Left = 318, Top = 214, Width = 130, Height = 36,
            BackColor = Color.FromArgb(23, 105, 224), ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        startBtn.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_urlBox.Text))
            {
                MessageBox.Show("Pehle link paste karo.", "Video Downloader",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            StartNow = true;
            DialogResult = DialogResult.OK;
            Close();
        };

        var laterBtn = new Button { Text = "Download Later", Left = 456, Top = 214, Width = 130, Height = 36 };
        laterBtn.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_urlBox.Text))
            {
                MessageBox.Show("Pehle link paste karo.", "Video Downloader",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            StartNow = false;
            DialogResult = DialogResult.OK;
            Close();
        };

        Controls.AddRange(new Control[] { urlLabel, _urlBox, folderLabel, _folderBox, browse, note, startBtn, laterBtn });
        AcceptButton = startBtn;
    }
}

public sealed class LinkPickerForm : Form
{
    private readonly ListBox _list = new();
    public string SelectedLink => _list.SelectedItem as string ?? "";

    public LinkPickerForm(List<string> links)
    {
        Text = "Select video";
        Width = 680;
        Height = 420;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.5f);

        var label = new Label
        {
            Text = $"Page par {links.Count} video links mile. Jo download karna hai select karo:",
            Left = 16, Top = 14, Width = 640
        };
        _list.Left = 16; _list.Top = 46; _list.Width = 640; _list.Height = 290;
        foreach (var link in links) _list.Items.Add(link);
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;

        var ok = new Button
        {
            Text = "Download", Left = 526, Top = 350, Width = 130, Height = 36,
            BackColor = Color.FromArgb(23, 105, 224), ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };

        Controls.AddRange(new Control[] { label, _list, ok });
        AcceptButton = ok;
    }
}

public sealed class ActivationForm : Form
{
    private readonly TextBox _codeBox = new();
    private readonly Label _message = new();
    private readonly Button _activateBtn = new();
    public LicenseResult? Result { get; private set; }

    public ActivationForm()
    {
        Text = "Activation - Video Downloader";
        Width = 520;
        Height = 320;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.5f);

        var title = new Label
        {
            Text = "Activation code daalo",
            Left = 20, Top = 18, Width = 460,
            Font = new Font("Segoe UI", 15f, FontStyle.Bold)
        };
        var sub = new Label
        {
            Text = "Har code sirf ek PC par chalega.\nPlans: 1 Day Test • 6 Months • 1 Year",
            Left = 20, Top = 54, Width = 460, Height = 42,
            ForeColor = Color.FromArgb(90, 100, 115)
        };
        _codeBox.Left = 20; _codeBox.Top = 108; _codeBox.Width = 460;
        _codeBox.Font = new Font("Consolas", 13f);
        _codeBox.PlaceholderText = "VD-XXXX-XXXX-XXXX-XXXX";
        _codeBox.CharacterCasing = CharacterCasing.Upper;

        _message.Left = 20; _message.Top = 148; _message.Width = 460; _message.Height = 54;
        _message.ForeColor = Color.FromArgb(180, 35, 24);

        _activateBtn.Text = "Activate";
        _activateBtn.Left = 350; _activateBtn.Top = 218;
        _activateBtn.Width = 130; _activateBtn.Height = 40;
        _activateBtn.BackColor = Color.FromArgb(23, 105, 224);
        _activateBtn.ForeColor = Color.White;
        _activateBtn.FlatStyle = FlatStyle.Flat;
        _activateBtn.Click += async (_, _) => await ActivateAsync();

        var closeBtn = new Button { Text = "Close", Left = 210, Top = 218, Width = 130, Height = 40 };
        closeBtn.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        Controls.AddRange(new Control[] { title, sub, _codeBox, _message, _activateBtn, closeBtn });
        AcceptButton = _activateBtn;
    }

    private async Task ActivateAsync()
    {
        var code = _codeBox.Text.Trim();
        if (string.IsNullOrEmpty(code))
        {
            _message.Text = "Pehle activation code daalo.";
            return;
        }
        _activateBtn.Enabled = false;
        _message.ForeColor = Color.FromArgb(23, 105, 224);
        _message.Text = "Server se check ho raha hai...";
        try
        {
            Result = await LicenseManager.ActivateAsync(code);
            if (Result.Ok)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                _message.ForeColor = Color.FromArgb(180, 35, 24);
                _message.Text = Result.Error != null && Result.Error.StartsWith("server_unreachable")
                    ? "License server se connect nahi ho raha.\nInternet check karo, ya config.txt mein server_url theek karo."
                    : Result.Error;
            }
        }
        finally
        {
            _activateBtn.Enabled = true;
        }
    }
}
