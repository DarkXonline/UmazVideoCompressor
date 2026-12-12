using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace UmazVideoCompressor;

internal sealed class MainForm : Form
{
    private readonly Panel _dropPanel;
    private readonly Label _dropTitleLabel;
    private readonly Label _dropInfoLabel;

    private readonly NumericUpDown _targetNumeric;
    private readonly ComboBox _unitCombo;
    private readonly ComboBox _encoderCombo;
    private readonly ComboBox _codecCombo;
    private readonly CheckBox _downscaleCheck;
    private readonly TextBox _outputTextBox;
    private readonly Button _changeOutputButton;

    private readonly ProgressBar _progressBar;
    private readonly Label _statusLabel;
    private readonly Button _compressButton;
    private readonly Button _cancelButton;
    private readonly Button _openFolderButton;

    private readonly AppSettings _settings;
    private string? _inputPath;
    private MediaInfo? _mediaInfo;
    private string? _lastCompletedOutput;
    private bool _isDragOver;
    private bool _isBusy;
    private CancellationTokenSource? _cts;

    public MainForm(string? initialFile = null)
    {
        _settings = AppSettings.Load();

        Text = "Umaz Video Compressor";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        ClientSize = new Size(560, 505);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = Color.FromArgb(248, 249, 251);
        AllowDrop = true;

        // Drop panel
        _dropPanel = new Panel
        {
            Location = new Point(20, 18),
            Size = new Size(520, 148),
            BackColor = Color.White,
            AllowDrop = true,
            Cursor = Cursors.Hand
        };

        _dropTitleLabel = new Label
        {
            Text = "Drag & drop a video here\nor click to browse",
            AutoSize = false,
            Location = new Point(16, 26),
            Size = new Size(488, 56),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = Color.FromArgb(45, 55, 72),
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand
        };

        _dropInfoLabel = new Label
        {
            Text = "Supports MP4, MKV, MOV, AVI, WEBM, and more",
            AutoSize = false,
            Location = new Point(16, 86),
            Size = new Size(488, 42),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Color.FromArgb(100, 116, 139),
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand
        };

        _dropPanel.Controls.Add(_dropTitleLabel);
        _dropPanel.Controls.Add(_dropInfoLabel);

        _dropPanel.Paint += DropPanel_Paint;
        _dropPanel.Click += DropPanel_Click;
        _dropTitleLabel.Click += DropPanel_Click;
        _dropInfoLabel.Click += DropPanel_Click;

        WireDragDrop(this);
        WireDragDrop(_dropPanel);
        WireDragDrop(_dropTitleLabel);
        WireDragDrop(_dropInfoLabel);

        const int labelX = 20;
        const int controlX = 135;
        const int rowStep = 40;
        int y = 186;

        // Target size row
        var targetLabel = new Label
        {
            Text = "Target size:",
            Location = new Point(labelX, y + 4),
            Size = new Size(105, 24)
        };
        _targetNumeric = new NumericUpDown
        {
            Location = new Point(controlX, y),
            Size = new Size(120, 28),
            DecimalPlaces = 2,
            Minimum = 0.10m,
            Maximum = 100000m,
            Increment = 1m,
            Value = _settings.TargetValue
        };
        _unitCombo = new ComboBox
        {
            Location = new Point(controlX + 128, y),
            Size = new Size(72, 28),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _unitCombo.Items.AddRange(new object[] { "MB", "GB" });
        _unitCombo.SelectedItem = _settings.Unit;

        y += rowStep;

        // Encoder row
        var encoderLabel = new Label
        {
            Text = "Encoder:",
            Location = new Point(labelX, y + 4),
            Size = new Size(105, 24)
        };
        _encoderCombo = new ComboBox
        {
            Location = new Point(controlX, y),
            Size = new Size(405, 28),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _encoderCombo.Items.AddRange(new object[]
        {
            "CPU (best quality, slower)",
            "NVIDIA GPU (NVENC)",
            "AMD GPU (AMF)"
        });
        _encoderCombo.SelectedIndex = Math.Clamp((int)_settings.Encoder, 0, 2);

        y += rowStep;

        // Codec row
        var codecLabel = new Label
        {
            Text = "Codec:",
            Location = new Point(labelX, y + 4),
            Size = new Size(105, 24)
        };
        _codecCombo = new ComboBox
        {
            Location = new Point(controlX, y),
            Size = new Size(405, 28),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _codecCombo.Items.AddRange(new object[]
        {
            "H.264 (most compatible)",
            "H.265 / HEVC (smaller files)"
        });
        _codecCombo.SelectedIndex = Math.Clamp((int)_settings.Codec, 0, 1);

        y += 36;

        // Auto-downscale checkbox
        _downscaleCheck = new CheckBox
        {
            Text = "Automatically lower resolution for small targets",
            Location = new Point(controlX, y),
            Size = new Size(405, 24),
            Checked = _settings.AutoDownscale
        };

        y += 34;

        // Output row
        var outputLabel = new Label
        {
            Text = "Output:",
            Location = new Point(labelX, y + 4),
            Size = new Size(105, 24)
        };
        _outputTextBox = new TextBox
        {
            Location = new Point(controlX, y),
            Size = new Size(315, 28),
            ReadOnly = true,
            BackColor = Color.White
        };
        _changeOutputButton = new Button
        {
            Text = "Change...",
            Location = new Point(controlX + 323, y - 1),
            Size = new Size(82, 29),
            Enabled = false
        };
        _changeOutputButton.Click += ChangeOutputButton_Click;

        y += 46;

        // Progress bar & status
        _progressBar = new ProgressBar
        {
            Location = new Point(20, y),
            Size = new Size(520, 22),
            Minimum = 0,
            Maximum = 1000,
            Value = 0
        };

        y += 28;

        _statusLabel = new Label
        {
            Text = "Ready. Drop a video file to begin.",
            Location = new Point(20, y),
            Size = new Size(520, 38),
            ForeColor = Color.FromArgb(71, 85, 105)
        };

        y += 44;

        // Action buttons
        _compressButton = new Button
        {
            Text = "Compress",
            Location = new Point(20, y),
            Size = new Size(260, 42),
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Point),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _compressButton.FlatAppearance.BorderSize = 0;
        _compressButton.Click += CompressButton_Click;

        _cancelButton = new Button
        {
            Text = "Cancel",
            Location = new Point(290, y),
            Size = new Size(115, 42),
            Enabled = false
        };
        _cancelButton.Click += CancelButton_Click;

        _openFolderButton = new Button
        {
            Text = "Open folder",
            Location = new Point(415, y),
            Size = new Size(125, 42),
            Visible = false
        };
        _openFolderButton.Click += OpenFolderButton_Click;

        Controls.AddRange(new Control[]
        {
            _dropPanel,
            targetLabel, _targetNumeric, _unitCombo,
            encoderLabel, _encoderCombo,
            codecLabel, _codecCombo,
            _downscaleCheck,
            outputLabel, _outputTextBox, _changeOutputButton,
            _progressBar, _statusLabel,
            _compressButton, _cancelButton, _openFolderButton
        });

        FormClosing += (_, _) => SaveCurrentSettings();

        if (!string.IsNullOrEmpty(initialFile))
        {
            Shown += async (_, _) => await LoadVideoAsync(initialFile);
        }
    }

    private void WireDragDrop(Control control)
    {
        control.AllowDrop = true;
        control.DragEnter += OnFileDragEnter;
        control.DragLeave += OnFileDragLeave;
        control.DragDrop += OnFileDragDrop;
    }

    private void DropPanel_Paint(object? sender, PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(2, 2, _dropPanel.Width - 5, _dropPanel.Height - 5);
        using var path = CreateRoundedRect(rect, 12);
        using var fill = new SolidBrush(_isDragOver ? Color.FromArgb(239, 246, 255) : Color.White);
        e.Graphics.FillPath(fill, path);

        using var pen = new Pen(_isDragOver ? Color.FromArgb(37, 99, 235) : Color.FromArgb(148, 163, 184), 2f)
        {
            DashStyle = DashStyle.Dash
        };
        e.Graphics.DrawPath(pen, path);
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void OnFileDragEnter(object? sender, DragEventArgs e)
    {
        if (_isBusy)
        {
            e.Effect = DragDropEffects.None;
            return;
        }

        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0 &&
            File.Exists(files[0]))
        {
            e.Effect = DragDropEffects.Copy;
            if (!_isDragOver)
            {
                _isDragOver = true;
                _dropPanel.Invalidate();
            }
        }
        else
        {
            e.Effect = DragDropEffects.None;
        }
    }

    private void OnFileDragLeave(object? sender, EventArgs e)
    {
        if (_isDragOver)
        {
            _isDragOver = false;
            _dropPanel.Invalidate();
        }
    }

    private async void OnFileDragDrop(object? sender, DragEventArgs e)
    {
        _isDragOver = false;
        _dropPanel.Invalidate();

        if (_isBusy) return;

        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0 &&
            File.Exists(files[0]))
        {
            await LoadVideoAsync(files[0]);
        }
    }

    private async void DropPanel_Click(object? sender, EventArgs e)
    {
        if (_isBusy) return;

        using var dlg = new OpenFileDialog
        {
            Title = "Select a video file",
            Filter = "Videos|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.flv;*.wmv;*.m4v;*.ts|All files|*.*"
        };

        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            await LoadVideoAsync(dlg.FileName);
        }
    }

    private async Task<bool> EnsureFfmpegAsync()
    {
        if (FfmpegLocator.IsAvailable())
            return true;

        var answer = MessageBox.Show(
            this,
            "FFmpeg is required (~100 MB download). Download now?",
            "FFmpeg Required",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (answer != DialogResult.Yes)
            return false;

        SetBusy(true);
        _cts = new CancellationTokenSource();
        _progressBar.Value = 0;
        _statusLabel.Text = "Downloading FFmpeg...";

        try
        {
            var progress = new Progress<double>(p =>
            {
                int val = Math.Clamp((int)Math.Round(p * 1000), 0, 1000);
                _progressBar.Value = val;
                _statusLabel.Text = p < 0.91
                    ? $"Downloading FFmpeg... {p * 100:F0}%"
                    : "Extracting FFmpeg...";
            });

            await FfmpegLocator.DownloadAsync(progress, _cts.Token);
            _progressBar.Value = 0;
            _statusLabel.Text = "FFmpeg downloaded and ready.";
            return true;
        }
        catch (OperationCanceledException)
        {
            _progressBar.Value = 0;
            _statusLabel.Text = "FFmpeg download cancelled.";
            return false;
        }
        catch (Exception ex)
        {
            _progressBar.Value = 0;
            _statusLabel.Text = "FFmpeg download failed.";
            MessageBox.Show(this, ex.Message, "Download Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    private async Task LoadVideoAsync(string path)
    {
        if (!await EnsureFfmpegAsync())
            return;

        _openFolderButton.Visible = false;
        _statusLabel.Text = "Inspecting video...";
        SetBusy(true);
        _cancelButton.Enabled = false;

        try
        {
            var info = await MediaProbe.ProbeAsync(path);
            _inputPath = path;
            _mediaInfo = info;

            _dropTitleLabel.Text = Path.GetFileName(path);
            var dur = TimeSpan.FromSeconds(info.DurationSec);
            var durText = dur.TotalHours >= 1
                ? dur.ToString(@"hh\:mm\:ss")
                : dur.ToString(@"mm\:ss");
            _dropInfoLabel.Text =
                $"Duration {durText} • {FormatSize(info.SizeBytes)} • {info.Width}×{info.Height}";

            _outputTextBox.Text = GenerateDefaultOutputPath(path);
            _changeOutputButton.Enabled = true;
            _statusLabel.Text = "Ready to compress.";
            _progressBar.Value = 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Cannot Load Video", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _statusLabel.Text = "Could not load video.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static string GenerateDefaultOutputPath(string inputPath)
    {
        var dir = Path.GetDirectoryName(inputPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        var stem = Path.GetFileNameWithoutExtension(inputPath);
        var candidate = Path.Combine(dir, $"{stem}_compressed.mp4");
        if (!File.Exists(candidate))
            return candidate;

        int i = 1;
        while (true)
        {
            candidate = Path.Combine(dir, $"{stem}_compressed ({i}).mp4");
            if (!File.Exists(candidate))
                return candidate;
            i++;
        }
    }

    private void ChangeOutputButton_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_inputPath)) return;

        using var dlg = new SaveFileDialog
        {
            Title = "Choose output file",
            Filter = "MP4 Video|*.mp4",
            DefaultExt = "mp4",
            InitialDirectory = Path.GetDirectoryName(_outputTextBox.Text) ?? Path.GetDirectoryName(_inputPath),
            FileName = Path.GetFileName(_outputTextBox.Text)
        };

        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _outputTextBox.Text = dlg.FileName;
        }
    }

    private async void CompressButton_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(_inputPath) || _mediaInfo is null)
        {
            MessageBox.Show(this, "Please select or drop a video file first.", "No Video Loaded", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!await EnsureFfmpegAsync())
            return;

        var encoder = (EncoderKind)_encoderCombo.SelectedIndex;
        await RunCompressionAsync(encoder, confirmLargeTarget: true);
    }

    private async Task RunCompressionAsync(EncoderKind encoder, bool confirmLargeTarget)
    {
        if (string.IsNullOrEmpty(_inputPath) || _mediaInfo is null)
            return;

        string unit = _unitCombo.SelectedItem?.ToString() ?? "MB";
        double multiplier = unit == "GB" ? 1024.0 * 1024.0 * 1024.0 : 1024.0 * 1024.0;
        double targetBytes = (double)_targetNumeric.Value * multiplier;

        if (confirmLargeTarget && targetBytes >= _mediaInfo.SizeBytes)
        {
            var res = MessageBox.Show(
                this,
                "Target is larger than the original file. Continue anyway?",
                "Confirm Target Size",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (res != DialogResult.Yes)
                return;
        }

        var codec = (Codec)_codecCombo.SelectedIndex;
        var outputPath = _outputTextBox.Text;

        var options = new CompressOptions(
            _inputPath,
            outputPath,
            targetBytes,
            encoder,
            codec,
            _downscaleCheck.Checked);

        _openFolderButton.Visible = false;
        _progressBar.Value = 0;
        _statusLabel.Text = "Starting compression...";
        SetBusy(true);
        _cts = new CancellationTokenSource();

        var sw = Stopwatch.StartNew();
        var progress = new Progress<double>(p =>
        {
            _progressBar.Value = Math.Clamp((int)Math.Round(p * 1000), 0, 1000);
        });
        var status = new Progress<string>(msg => _statusLabel.Text = msg);

        bool retryWithCpu = false;

        try
        {
            var result = await Compressor.RunAsync(options, _mediaInfo, progress, status, _cts.Token);
            sw.Stop();

            _progressBar.Value = 1000;
            _lastCompletedOutput = outputPath;
            _openFolderButton.Visible = true;

            var elapsed = FormatElapsed(sw.Elapsed);
            var doneMsg = $"Done! {FormatSize(result.FinalSizeBytes)} (from {FormatSize(_mediaInfo.SizeBytes)}) in {elapsed}";
            if (!string.IsNullOrEmpty(result.Warning))
                doneMsg += $" — {result.Warning}";

            _statusLabel.Text = doneMsg;
            SaveCurrentSettings();
        }
        catch (OperationCanceledException)
        {
            _progressBar.Value = 0;
            _statusLabel.Text = "Compression cancelled.";
        }
        catch (EncoderUnavailableException ex)
        {
            _progressBar.Value = 0;
            _statusLabel.Text = "Selected GPU encoder is not available.";

            var res = MessageBox.Show(
                this,
                $"{ex.Message}\n\nUse CPU instead?",
                "GPU Encoder Unavailable",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (res == DialogResult.Yes)
            {
                _encoderCombo.SelectedIndex = (int)EncoderKind.Cpu;
                retryWithCpu = true;
            }
        }
        catch (Exception ex)
        {
            _progressBar.Value = 0;
            _statusLabel.Text = "Compression failed.";
            MessageBox.Show(this, ex.Message, "Compression Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false);
        }

        if (retryWithCpu)
        {
            await RunCompressionAsync(EncoderKind.Cpu, confirmLargeTarget: false);
        }
    }

    private void CancelButton_Click(object? sender, EventArgs e)
    {
        _cancelButton.Enabled = false;
        _statusLabel.Text = "Cancelling...";
        _cts?.Cancel();
    }

    private void OpenFolderButton_Click(object? sender, EventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastCompletedOutput) && File.Exists(_lastCompletedOutput))
        {
            Process.Start("explorer.exe", $"/select,\"{_lastCompletedOutput}\"");
        }
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        _targetNumeric.Enabled = !busy;
        _unitCombo.Enabled = !busy;
        _encoderCombo.Enabled = !busy;
        _codecCombo.Enabled = !busy;
        _downscaleCheck.Enabled = !busy;
        _changeOutputButton.Enabled = !busy && !string.IsNullOrEmpty(_inputPath);
        _compressButton.Enabled = !busy;
        _cancelButton.Enabled = busy;
    }

    private void SaveCurrentSettings()
    {
        _settings.TargetValue = _targetNumeric.Value;
        _settings.Unit = _unitCombo.SelectedItem?.ToString() ?? "MB";
        _settings.Encoder = (EncoderKind)Math.Clamp(_encoderCombo.SelectedIndex, 0, 2);
        _settings.Codec = (Codec)Math.Clamp(_codecCombo.SelectedIndex, 0, 1);
        _settings.AutoDownscale = _downscaleCheck.Checked;
        _settings.Save();
    }

    private static string FormatSize(long bytes)
    {
        double mb = bytes / (1024.0 * 1024.0);
        if (mb >= 1024.0)
            return $"{mb / 1024.0:F2} GB";
        return $"{mb:F2} MB";
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed.TotalHours >= 1)
            return $"{(int)elapsed.TotalHours}h {elapsed.Minutes}m {elapsed.Seconds}s";
        if (elapsed.TotalMinutes >= 1)
            return $"{elapsed.Minutes}m {elapsed.Seconds}s";
        return $"{elapsed.TotalSeconds:F1}s";
    }
}
