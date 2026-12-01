using System.Diagnostics;
using System.Drawing;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

using PrintRxer.Shared;

namespace PrintRxerSuiteInstaller;

[SupportedOSPlatform("windows")]
internal sealed class SuiteInstallerForm : Form
{
    private readonly TextBox _statusText = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        BackColor = Color.White,
        ForeColor = Color.FromArgb(35, 49, 65),
        BorderStyle = BorderStyle.FixedSingle,
        ScrollBars = ScrollBars.Vertical
    };

    private readonly Button[] _buttons;
    private readonly Button[] _toolbarButtons;
    private readonly Label _sessionBadge = CreatePostureBadge();
    private readonly Label _printRxerBadge = CreatePostureBadge();
    private readonly Label _healthMailerBadge = CreatePostureBadge();
    private readonly Label _validationStatus = new() { AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ProgressBar _validationProgress = new() { Dock = DockStyle.Top, Style = ProgressBarStyle.Marquee, Visible = false };
    private bool _validationRunning;

    public SuiteInstallerForm()
    {
        Text = "printRxer suite installer";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(860, 620);
        Size = new Size(940, 700);
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(245, 247, 250);
        ForeColor = Color.FromArgb(35, 49, 65);
        Icon = InstallerBranding.TryCreateIcon();

        Button installPrintRxer = CreateButton("Install printRxer printing machine", (_, _) => RunPrintRxerInstall());
        Button installHealthMailer = CreateButton("Install HealthMailer sending machine", (_, _) => RunSetup(SuitePaths.HealthMailerSetupPath, SetupKind.HealthMailer));
        Button sameMachinePilot = CreateButton("Same-machine pilot: install both", (_, _) => RunSameMachinePilot());
        Button validate = CreateButton("Validate installation", async (_, _) => await RunValidationAsync());
        Button openLogs = CreateButton("Open logs folder", (_, _) => OpenLogsFolder());
        Button supportBundle = CreateButton("Create support bundle", (_, _) => CreateSupportBundle());
        Button uninstallRepair = CreateButton("Advanced / repair", (_, _) => ShowUninstallRepair());
        Button close = CreateButton("Close", (_, _) => Close());
        foreach (Button primary in new[] { installPrintRxer, installHealthMailer })
        {
            primary.BackColor = Color.FromArgb(24, 86, 111);
            primary.ForeColor = Color.White;
            primary.FlatAppearance.BorderColor = primary.BackColor;
            primary.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 103, 131);
            primary.FlatAppearance.MouseDownBackColor = Color.FromArgb(17, 66, 87);
        }

        _buttons = new[]
        {
            installPrintRxer,
            installHealthMailer,
            sameMachinePilot,
            validate,
            openLogs,
            supportBundle,
            uninstallRepair,
            close
        };

        Button copyOutputButton = CreateToolbarButton("Copy output", (_, _) => CopyStatusOutput());
        Button saveReportButton = CreateToolbarButton("Save report...", (_, _) => SaveValidationReport());
        _toolbarButtons = new[] { copyOutputButton, saveReportButton };

        TableLayoutPanel root = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(20)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        TableLayoutPanel titleRow = new()
        {
            Dock = DockStyle.Top,
            Height = 38,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6)
        };
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        titleRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        titleRow.Controls.Add(new Label
        {
            Text = "printRxer suite",
            Font = new Font("Segoe UI", 19, FontStyle.Bold),
            AutoSize = true,
            Dock = DockStyle.Left,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);

        FlowLayoutPanel postureStrip = new()
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 5, 0, 0),
            Margin = Padding.Empty
        };
        postureStrip.Controls.Add(_healthMailerBadge);
        postureStrip.Controls.Add(_printRxerBadge);
        postureStrip.Controls.Add(_sessionBadge);
        titleRow.Controls.Add(postureStrip, 1, 0);
        root.Controls.Add(titleRow, 0, 0);

        root.Controls.Add(new Label
        {
            Text = "Choose a role: printRxer printing machine, HealthMailer sending machine, or same-machine pilot. Install HealthMailer as the Outlook/Healthmail sender user. printRxer printer capture may ask for administrator approval.",
            Height = 44,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, 4)
        }, 0, 1);

        TableLayoutPanel buttonGrid = new()
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Padding = new Padding(0, 4, 0, 4),
            Margin = Padding.Empty
        };
        buttonGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        buttonGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        for (int i = 0; i < _buttons.Length; i++)
        {
            Button button = _buttons[i];
            button.Margin = (i % 2 == 0) ? new Padding(0, 0, 6, 10) : new Padding(6, 0, 0, 10);
            buttonGrid.Controls.Add(button);
        }

        root.Controls.Add(buttonGrid, 0, 2);

        TableLayoutPanel statusToolbar = new()
        {
            Dock = DockStyle.Top,
            Height = 32,
            ColumnCount = 3,
            RowCount = 1,
            Padding = Padding.Empty,
            Margin = new Padding(0, 0, 0, 6)
        };
        statusToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        statusToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusToolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusToolbar.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        _validationStatus.Text = "Ready — choose an action. Results appear below.";
        statusToolbar.Controls.Add(_validationStatus, 0, 0);
        statusToolbar.Controls.Add(copyOutputButton, 1, 0);
        statusToolbar.Controls.Add(saveReportButton, 2, 0);

        root.Controls.Add(statusToolbar, 0, 3);
        root.Controls.Add(_validationProgress, 0, 4);
        root.Controls.Add(_statusText, 0, 5);
        for (int row = 0; row < 5; row++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        Controls.Add(root);
        FormClosing += (_, e) => { if (_validationRunning) e.Cancel = true; };
        RefreshPostureBadges();
        AppendStatus("Ready. Choose an installation role above, or validate this computer to review its current status.");
    }

    private static Label CreatePostureBadge()
    {
        return new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Padding = new Padding(8, 4, 8, 4),
            Margin = new Padding(6, 0, 0, 4),
            BackColor = Color.FromArgb(232, 238, 245),
            ForeColor = Color.FromArgb(51, 65, 85)
        };
    }

    private static Button CreateToolbarButton(string text, EventHandler click)
    {
        Button button = new()
        {
            Text = text,
            AutoSize = true,
            Height = 28,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.75F),
            BackColor = Color.White,
            ForeColor = Color.FromArgb(35, 49, 65),
            Margin = new Padding(8, 0, 0, 0),
            Padding = new Padding(8, 0, 8, 0)
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(190, 203, 214);
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(231, 239, 245);
        button.Click += click;
        return button;
    }

    private void RefreshPostureBadges()
    {
        bool isAdmin = ProcessRunner.IsAdministrator();
        _sessionBadge.Text = Environment.UserName + (isAdmin ? " (Admin)" : " (Standard user)");
        _sessionBadge.BackColor = isAdmin ? Color.FromArgb(224, 242, 254) : Color.FromArgb(232, 238, 245);
        _sessionBadge.ForeColor = isAdmin ? Color.FromArgb(12, 74, 110) : Color.FromArgb(51, 65, 85);

        bool printRxerInstalled = File.Exists(SuitePaths.PrintRxerInstalledExePath);
        _printRxerBadge.Text = printRxerInstalled ? "printRxer: Installed" : "printRxer: Not installed";
        _printRxerBadge.BackColor = printRxerInstalled ? Color.FromArgb(220, 252, 231) : Color.FromArgb(241, 245, 249);
        _printRxerBadge.ForeColor = printRxerInstalled ? Color.FromArgb(22, 101, 52) : Color.FromArgb(100, 116, 139);

        (string hmLabel, Color hmBack, Color hmFore) = ReadHealthMailerPosture();
        _healthMailerBadge.Text = hmLabel;
        _healthMailerBadge.BackColor = hmBack;
        _healthMailerBadge.ForeColor = hmFore;
    }

    private static (string Label, Color Back, Color Fore) ReadHealthMailerPosture()
    {
        if (!File.Exists(SuitePaths.HealthMailerInstalledExePath))
        {
            return ("HealthMailer: Not installed", Color.FromArgb(241, 245, 249), Color.FromArgb(100, 116, 139));
        }

        try
        {
            if (File.Exists(SuitePaths.HealthMailerConfigPath))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(SuitePaths.HealthMailerConfigPath));
                if (doc.RootElement.TryGetProperty("SendMail", out JsonElement sendMail) && sendMail.ValueKind == JsonValueKind.True)
                {
                    return ("HealthMailer: Live send", Color.FromArgb(220, 252, 231), Color.FromArgb(22, 101, 52));
                }

                return ("HealthMailer: Dry-run", Color.FromArgb(254, 243, 199), Color.FromArgb(146, 64, 14));
            }
        }
        catch
        {
        }

        return ("HealthMailer: Installed", Color.FromArgb(220, 252, 231), Color.FromArgb(22, 101, 52));
    }

    private void CopyStatusOutput()
    {
        if (string.IsNullOrWhiteSpace(_statusText.Text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(_statusText.Text);
            _validationStatus.Text = "Copied suite output to clipboard.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not copy output to clipboard:\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SaveValidationReport()
    {
        try
        {
            Directory.CreateDirectory(SuitePaths.SupportOutputRoot);
            using SaveFileDialog dialog = new()
            {
                Title = "Save suite validation report",
                InitialDirectory = SuitePaths.SupportOutputRoot,
                FileName = "printRxerSuite-validation-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
                Filter = "Text report (*.txt)|*.txt|All files (*.*)|*.*",
                DefaultExt = "txt"
            };

            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            StringBuilder report = new();
            report.AppendLine("printRxer Suite Validation & Activity Report");
            report.AppendLine("Generated: " + DateTimeOffset.Now.ToString("O"));
            report.AppendLine("Machine:   " + Environment.MachineName);
            report.AppendLine("Session:   " + _sessionBadge.Text);
            report.AppendLine("Posture:   " + _printRxerBadge.Text + " | " + _healthMailerBadge.Text);
            report.AppendLine("Summary:   " + _validationStatus.Text);
            report.AppendLine(new string('-', 72));
            report.AppendLine(_statusText.Text.TrimEnd());
            File.WriteAllText(dialog.FileName, report.ToString(), Encoding.UTF8);
            _validationStatus.Text = "Saved report: " + Path.GetFileName(dialog.FileName);
            AppendStatus("Saved validation report to: " + dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not save validation report:\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void RunSameMachinePilot()
    {
        DialogResult confirm = MessageBox.Show(
            this,
            "This will start the printRxer printing-machine installer, then the HealthMailer sending-machine installer. Use the same handoff folder in both setup windows.",
            Text,
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information);

        if (confirm != DialogResult.OK)
        {
            return;
        }

        RunPrintRxerInstall();
        RunSetup(SuitePaths.HealthMailerSetupPath, SetupKind.HealthMailer);
    }

    private static Button CreateButton(string text, EventHandler click)
    {
        Button button = new()
        {
            Text = text,
            Width = 400,
            Height = 48,
            Dock = DockStyle.Fill,
            AutoSize = false,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(35, 49, 65),
            Margin = new Padding(0, 0, 12, 12)
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(190, 203, 214);
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(231, 239, 245);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(216, 229, 239);
        button.Click += click;
        return button;
    }

    private void RunSetup(string setupPath, SetupKind setupKind, string arguments = "")
    {
        if (!File.Exists(setupPath))
        {
            MessageBox.Show(this, "The expected installer was not found:\n\n" + setupPath, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool isUninstall = arguments.Contains("--uninstall", StringComparison.OrdinalIgnoreCase);
        bool elevate = setupKind == SetupKind.PrintRxer;

        string message = setupKind switch
        {
            SetupKind.HealthMailer when isUninstall => "HealthMailer uninstall may request administrator approval to remove the protected application folder. Standard uninstall preserves C:\\ProgramData\\HealthMailer evidence by default.",
            SetupKind.HealthMailer => "HealthMailer setup will run as the current Windows user. Use the Outlook/Healthmail sender account so the scheduled task and Outlook COM automation use the correct profile.",
            SetupKind.PrintRxer when isUninstall => "printRxer uninstall will remove the watcher, app files, printer queue, driver, port, and monitor in one administrator-approved step. Standard uninstall preserves local data, logs, and archives by default.",
            _ => "printRxer setup includes printer capture. Windows will ask for administrator approval while it installs the app files, port monitor, driver, and local printer queue. After install, run validation to confirm the scheduled task principal."
        };

        DialogResult confirm = MessageBox.Show(this, message, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information);

        if (confirm != DialogResult.OK)
        {
            return;
        }

        RunUserAction(() =>
        {
            string actionName = isUninstall ? "uninstall" : "setup";
            AppendStatus("Starting " + Path.GetFileName(setupPath) + " " + actionName + ".");
            AppendStatus(ComponentDisplayName(setupKind) + " " + actionName + " is running. Suite buttons are disabled until it completes.");
            if (isUninstall)
            {
                AppendStatus(ComponentDisplayName(setupKind) + " uninstall is running. Suite buttons are disabled while Windows removes " + ComponentDisplayName(setupKind) + " components.");
                if (elevate)
                {
                    AppendStatus("Approve the Windows administrator prompt if it appears. This window will wait for uninstall to finish.");
                }
            }

            long? logStart = setupKind == SetupKind.PrintRxer
                ? TryGetFileLength(SuitePaths.PrintRxerInstallerLogPath)
                : null;
            using Form busyDialog = ShowBusyDialog(ProgressTitle(setupKind, isUninstall), ProgressMessage(setupKind, isUninstall));

            ProcessResult setupResult = ProcessRunner.RunForResult(setupPath, arguments, elevate: elevate, whileWaiting: PumpBusyUi);
            busyDialog.Close();

            if (setupResult.Cancelled)
            {
                AppendStatus(ComponentDisplayName(setupKind) + " " + actionName + " was cancelled before Windows made changes.");
                MessageBox.Show(this, setupResult.Output, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            AppendStatus(Path.GetFileName(setupPath) + " closed with exit code " + setupResult.ExitCode + ".");
            if (!string.IsNullOrWhiteSpace(setupResult.Output))
            {
                AppendStatus(setupResult.Output);
            }
            else if (setupKind == SetupKind.PrintRxer)
            {
                AppendNewLogLines(SuitePaths.PrintRxerInstallerLogPath, logStart);
            }

            if (setupResult.ExitCode != 0)
            {
                throw new InvalidOperationException(Path.GetFileName(setupPath) + " returned exit code " + setupResult.ExitCode + ".");
            }

            if (setupKind == SetupKind.PrintRxer && !isUninstall)
            {
                ValidatePrintRxerAfterSetup();
            }

            if (setupKind == SetupKind.PrintRxer && isUninstall)
            {
                AppendStatus(arguments.Contains("--remove-data", StringComparison.OrdinalIgnoreCase)
                    ? "printRxer uninstall finished. C:\\ProgramData\\printRxer was requested for removal."
                    : "printRxer uninstall finished. Standard uninstall preserves C:\\ProgramData\\printRxer evidence by default.");
            }

            if (setupKind == SetupKind.HealthMailer && isUninstall)
            {
                AppendStatus("HealthMailer uninstall finished. Standard uninstall preserves C:\\ProgramData\\HealthMailer evidence by default.");
            }
        });
    }

    private static string ComponentDisplayName(SetupKind setupKind)
    {
        return setupKind == SetupKind.HealthMailer ? "HealthMailer" : "printRxer";
    }

    private static string ProgressTitle(SetupKind setupKind, bool uninstall)
    {
        return ComponentDisplayName(setupKind) + (uninstall ? " uninstall is running" : " install is running");
    }

    private static string ProgressMessage(SetupKind setupKind, bool uninstall)
    {
        if (uninstall)
        {
            return setupKind == SetupKind.HealthMailer
            ? "Please wait while HealthMailer uninstall runs. Administrator approval may be requested before the scheduled task and protected app files are removed."
            : "Please wait while Windows removes the printRxer watcher, printer queue, driver, port, monitor, and app files.";
        }

        return setupKind == SetupKind.HealthMailer
            ? "Please wait while Windows installs HealthMailer for the Outlook/Healthmail sender user."
            : "Please wait while Windows installs printRxer, including the watcher, printer queue, driver, port, monitor, and app files.";
    }

    private Form ShowBusyDialog(string title, string message)
    {
        Form dialog = new()
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            Size = new Size(520, 180),
            MinimumSize = new Size(520, 180),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ControlBox = false,
            ShowInTaskbar = false
        };

        TableLayoutPanel panel = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Padding(18)
        };
        panel.Controls.Add(new Label
        {
            Text = title,
            Font = new Font(SystemFonts.DefaultFont.FontFamily, 11, FontStyle.Bold),
            AutoSize = true,
            Dock = DockStyle.Top
        });
        panel.Controls.Add(new Label
        {
            Text = message,
            AutoSize = false,
            Height = 46,
            Dock = DockStyle.Top
        });
        panel.Controls.Add(new Label
        {
            Text = "Working...",
            AutoSize = false,
            Height = 24,
            Dock = DockStyle.Top,
            TextAlign = ContentAlignment.MiddleLeft
        });

        dialog.Controls.Add(panel);
        dialog.Show(this);
        dialog.Refresh();
        Application.DoEvents();
        return dialog;
    }

    private static void PumpBusyUi()
    {
        Application.DoEvents();
    }

    private static long? TryGetFileLength(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return null;
        }
    }

    private void AppendNewLogLines(string path, long? startPosition)
    {
        if (startPosition is null || !File.Exists(path))
        {
            AppendStatus("No printRxer installer log output was available.");
            return;
        }

        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (startPosition.Value > stream.Length)
            {
                startPosition = 0;
            }

            stream.Seek(startPosition.Value, SeekOrigin.Begin);
            using StreamReader reader = new(stream);
            string text = reader.ReadToEnd().Trim();
            AppendStatus(string.IsNullOrWhiteSpace(text)
                ? "No new printRxer installer log lines were written."
                : "printRxer installer log:" + Environment.NewLine + text);
        }
        catch (Exception ex)
        {
            AppendStatus("Could not read printRxer installer log: " + ex.Message);
        }
    }

    private void RunPrintRxerInstall()
    {
        if (!File.Exists(SuitePaths.PrintRxerSetupPath))
        {
            MessageBox.Show(this, "The expected installer was not found:\n\n" + SuitePaths.PrintRxerSetupPath, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string handoffRoot = PromptForPrintRxerHandoffRoot();
        if (string.IsNullOrWhiteSpace(handoffRoot))
        {
            return;
        }

        DialogResult confirm = MessageBox.Show(
            this,
            "printRxer will install the app, watcher task, native port monitor, driver, and local printer queue named printRxer." +
            Environment.NewLine + Environment.NewLine +
            "Windows will ask for administrator approval." +
            Environment.NewLine + Environment.NewLine +
            "Handoff folder:" + Environment.NewLine + handoffRoot,
            Text,
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information);

        if (confirm != DialogResult.OK)
        {
            return;
        }

        RunUserAction(() =>
        {
            AppendStatus("Installing printRxer printing machine with handoff folder: " + handoffRoot);
            AppendStatus(ProcessRunner.IsAdministrator()
                ? "Suite installer is already running with administrator rights; starting printRxer setup directly."
                : "Suite installer is not elevated; requesting Windows administrator approval for printRxer setup.");
            string arguments = "--quiet --handoff-root \"" + EscapeArgument(handoffRoot) + "\"";
            long? logStart = TryGetFileLength(SuitePaths.PrintRxerInstallerLogPath);
            using Form busyDialog = ShowBusyDialog(ProgressTitle(SetupKind.PrintRxer, uninstall: false), ProgressMessage(SetupKind.PrintRxer, uninstall: false));
            ProcessResult setupResult = ProcessRunner.RunForResult(SuitePaths.PrintRxerSetupPath, arguments, elevate: true, whileWaiting: PumpBusyUi);
            busyDialog.Close();
            if (setupResult.Cancelled)
            {
                AppendStatus("printRxer install was cancelled before Windows made changes.");
                MessageBox.Show(this, setupResult.Output, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            AppendStatus("printRxerSetup.exe closed with exit code " + setupResult.ExitCode + ".");
            if (!string.IsNullOrWhiteSpace(setupResult.Output))
            {
                AppendStatus(setupResult.Output);
            }
            else
            {
                AppendNewLogLines(SuitePaths.PrintRxerInstallerLogPath, logStart);
            }

            if (setupResult.ExitCode != 0)
            {
                throw new InvalidOperationException("printRxerSetup.exe returned exit code " + setupResult.ExitCode + ".");
            }

            ValidatePrintRxerAfterSetup();
        });
    }

    private string PromptForPrintRxerHandoffRoot()
    {
        using Form dialog = new()
        {
            Text = "Install printRxer printing machine",
            StartPosition = FormStartPosition.CenterParent,
            MinimumSize = new Size(820, 520),
            Size = new Size(860, 560),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };

        TableLayoutPanel panel = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Padding(20)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        RadioButton defaultRadio = new()
        {
            Text = "Use the default local handoff folder",
            Checked = true,
            AutoSize = true,
            Dock = DockStyle.Top
        };

        RadioButton customRadio = new()
        {
            Text = "Use a shared or custom handoff folder",
            AutoSize = true,
            Dock = DockStyle.Top
        };

        TextBox defaultPath = new()
        {
            Text = @"C:\ProgramData\printRxer\handoff",
            ReadOnly = true,
            Dock = DockStyle.Fill
        };

        TextBox handoffBox = new()
        {
            Text = @"C:\ProgramData\printRxer\handoff",
            Enabled = false,
            Dock = DockStyle.Fill
        };

        Button browse = CreateDialogButton("Browse...", DialogResult.None);
        browse.Enabled = false;
        browse.Click += (_, _) =>
        {
            using FolderBrowserDialog picker = new()
            {
                Description = "Select the HealthMailer handoff folder. You may also paste a UNC path directly into the text box.",
                SelectedPath = Directory.Exists(handoffBox.Text) ? handoffBox.Text : @"C:\ProgramData\printRxer\handoff",
                ShowNewFolderButton = true
            };

            if (picker.ShowDialog(dialog) == DialogResult.OK)
            {
                handoffBox.Text = picker.SelectedPath;
            }
        };

        defaultRadio.CheckedChanged += (_, _) =>
        {
            bool custom = customRadio.Checked;
            handoffBox.Enabled = custom;
            browse.Enabled = custom;
        };
        customRadio.CheckedChanged += (_, _) =>
        {
            bool custom = customRadio.Checked;
            handoffBox.Enabled = custom;
            browse.Enabled = custom;
        };

        TableLayoutPanel pathRow = new() { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true };
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        pathRow.Controls.Add(handoffBox, 0, 0);
        pathRow.Controls.Add(browse, 1, 0);

        Button ok = CreateDialogButton("Install", DialogResult.OK);
        Button cancel = CreateDialogButton("Cancel", DialogResult.Cancel);
        FlowLayoutPanel buttons = new()
        {
            AutoSize = true,
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);

        panel.Controls.Add(new Label
        {
            Text = "Install printRxer",
            Font = new Font(SystemFonts.DefaultFont.FontFamily, 14, FontStyle.Bold),
            AutoSize = true,
            Dock = DockStyle.Top
        });
        panel.Controls.Add(CreateWrappedDialogLabel("Choose the folder where printRxer will place HealthMailer handoff packages.", 42));
        panel.Controls.Add(new Panel { Height = 10, Dock = DockStyle.Top });
        panel.Controls.Add(defaultRadio);
        panel.Controls.Add(CreateWrappedDialogLabel("Recommended for same-machine testing. printRxer will create handoff packages here:", 34));
        panel.Controls.Add(defaultPath);
        panel.Controls.Add(new Panel { Height = 14, Dock = DockStyle.Top });
        panel.Controls.Add(customRadio);
        panel.Controls.Add(CreateWrappedDialogLabel("Use this for two-machine deployment, for example \\\\server\\HealthMailerDrop$\\incoming. This must match the folder configured in HealthMailer.", 50));
        panel.Controls.Add(pathRow);
        panel.Controls.Add(new Panel { Height = 14, Dock = DockStyle.Top });
        panel.Controls.Add(CreateWrappedDialogLabel("Windows will ask for administrator approval while setup installs the app files, watcher task, native port monitor, driver, and local printer queue named printRxer.", 60));
        panel.Controls.Add(new Panel { Dock = DockStyle.Fill });
        panel.Controls.Add(buttons);
        dialog.Controls.Add(panel);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return string.Empty;
        }

        return defaultRadio.Checked ? @"C:\ProgramData\printRxer\handoff" : handoffBox.Text.Trim();
    }

    private static Button CreateDialogButton(string text, DialogResult dialogResult)
    {
        return new Button
        {
            Text = text,
            DialogResult = dialogResult,
            Width = 120,
            Height = 44,
            Margin = new Padding(8, 0, 0, 0)
        };
    }

    private static Label CreateWrappedDialogLabel(string text, int height)
    {
        return new Label
        {
            Text = text,
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = height,
            MaximumSize = new Size(800, 0)
        };
    }

    private void ValidatePrintRxerAfterSetup()
    {
        AppendStatus("Validating printRxer printer capture.");
        ProcessResult validation = ProcessRunner.RunForResult(SuitePaths.PrintRxerSetupPath, "--validate");
        if (!string.IsNullOrWhiteSpace(validation.Output))
        {
            AppendStatus(validation.Output);
        }

        if (validation.ExitCode != 0)
        {
            throw new InvalidOperationException(
                "printRxer setup closed, but validation did not find a complete installation. " +
                "Use Advanced / repair > Repair printRxer printer capture, or review C:\\ProgramData\\printRxer\\logs.");
        }

        AppendStatus("printRxer validation succeeded; Windows should show a printer named printRxer.");
    }

    private void RunElevatedScript(string scriptPath)
    {
        if (!File.Exists(scriptPath))
        {
            MessageBox.Show(this, "The expected support script was not found:\n\n" + scriptPath, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        DialogResult confirm = MessageBox.Show(
            this,
            "Windows will ask for administrator approval for printer capture installation.",
            Text,
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information);

        if (confirm != DialogResult.OK)
        {
            return;
        }

        RunUserAction(() =>
        {
            AppendStatus("Starting elevated printer capture install.");
            ProcessRunner.PowerShellFile(scriptPath, string.Empty, elevate: true);
            AppendStatus("Printer capture install completed.");
        });
    }

    private async Task RunValidationAsync()
    {
        if (!File.Exists(SuitePaths.ValidationScriptPath))
        {
            MessageBox.Show(this, "The validation script was not found:\n\n" + SuitePaths.ValidationScriptPath, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_validationRunning) return;
        _validationRunning = true;
        SetBusy(true);
        _validationProgress.Visible = true;
        _validationStatus.Text = "Checking installation… This check does not send email or repair the installation.";
        AppendStatus("Validation started. Results will appear below. Shared-folder checks may take time; the check stops after two minutes.");
        IProgress<string> progress = new Progress<string>(AppendStatus);
        try
        {
            ProcessResult result = await Task.Run(() => ProcessRunner.RunForResult(
                WindowsPowerShellHost.ExecutablePath, WindowsPowerShellHost.FileArguments(SuitePaths.ValidationScriptPath, nonInteractive: true),
                progress: progress, timeout: TimeSpan.FromMinutes(2), workingDirectory: WindowsPowerShellHost.SafeWorkingDirectory));
            _validationStatus.Text = string.IsNullOrWhiteSpace(result.Output)
                ? "Validation returned no details. The installation could not be confirmed."
                : result.ExitCode switch
                {
                    0 => "Validation completed. Review the health status and any not-installed notices below.",
                    1 => "Validation needs attention. Review the warnings or errors below.",
                    2 => "Validation found critical issues. Review the details below with IT.",
                    _ => "Validation could not complete (exit code " + result.ExitCode + "). Review the details below."
                };
            AppendStatus(_validationStatus.Text);
            MessageBox.Show(this, _validationStatus.Text, "Installation validation",
                MessageBoxButtons.OK, result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.Output) ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            _validationStatus.Text = "Validation could not complete. See the details below.";
            AppendStatus("Validation failed: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Installation validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _validationRunning = false;
            _validationProgress.Visible = false;
            RefreshPostureBadges();
            SetBusy(false);
        }
    }

    private void OpenLogsFolder()
    {
        bool rxExists = Directory.Exists(SuitePaths.PrintRxerLogsRoot);
        bool hmExists = Directory.Exists(SuitePaths.HealthMailerLogsRoot);

        if (!rxExists && !hmExists)
        {
            string message = "No printRxer or HealthMailer log folder exists yet. Install or validate a component first; logs will appear under C:\\ProgramData\\printRxer\\logs or C:\\ProgramData\\HealthMailer\\logs.";
            AppendStatus(message);
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using Form dialog = new()
        {
            Text = "Select logs folder",
            StartPosition = FormStartPosition.CenterParent,
            MinimumSize = new Size(460, 240),
            Size = new Size(460, 260),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };

        TableLayoutPanel panel = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(20)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Button openPrintRxer = CreateButton("Open printRxer logs folder", (_, _) => 
        { 
            dialog.Close(); 
            OpenFolder(SuitePaths.PrintRxerLogsRoot); 
        });
        openPrintRxer.Enabled = rxExists;

        Button openHealthMailer = CreateButton("Open HealthMailer logs folder", (_, _) => 
        { 
            dialog.Close(); 
            OpenFolder(SuitePaths.HealthMailerLogsRoot); 
        });
        openHealthMailer.Enabled = hmExists;

        Button cancel = CreateButton("Cancel", (_, _) => { dialog.Close(); });

        foreach (Button button in new[] { openPrintRxer, openHealthMailer, cancel })
        {
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(0, 0, 0, 10);
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 33));
            panel.Controls.Add(button);
        }

        dialog.Controls.Add(panel);
        dialog.ShowDialog(this);
    }

    private static void OpenFolder(string path)
    {
        if (Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
    }

    private void CreateSupportBundle()
    {
        if (!File.Exists(SuitePaths.SupportBundleScriptPath))
        {
            MessageBox.Show(this, "The support bundle script was not found:\n\n" + SuitePaths.SupportBundleScriptPath, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        DialogResult confirm = MessageBox.Show(
            this,
            "The support bundle excludes PDF payloads by default. Review logs before sending them outside approved support channels.",
            Text,
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning);

        if (confirm != DialogResult.OK)
        {
            return;
        }

        RunUserAction(() =>
        {
            Directory.CreateDirectory(SuitePaths.SupportOutputRoot);
            string output = ProcessRunner.PowerShellFile(
                SuitePaths.SupportBundleScriptPath,
                "-OutputRoot \"" + SuitePaths.SupportOutputRoot + "\"",
                requireSuccess: true);
            AppendStatus(output);
            AppendStatus("Support bundle output folder: " + SuitePaths.SupportOutputRoot);
        });
    }

    private void ShowUninstallRepair()
    {
        using Form dialog = new()
        {
            Text = "Advanced / repair",
            StartPosition = FormStartPosition.CenterParent,
            MinimumSize = new Size(560, 360),
            Size = new Size(600, 380),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };

        TableLayoutPanel panel = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(20)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        Button repairPrintRxer = CreateButton("Repair / reinstall printRxer printing", (_, _) => { dialog.Close(); RunSetup(SuitePaths.PrintRxerSetupPath, SetupKind.PrintRxer); });
        Button repairCapture = CreateButton("Repair printRxer printer capture", (_, _) => { dialog.Close(); RunElevatedScript(SuitePaths.CaptureInstallScriptPath); });
        Button repairHealthMailer = CreateButton("Repair / reinstall HealthMailer", (_, _) => { dialog.Close(); RunSetup(SuitePaths.HealthMailerSetupPath, SetupKind.HealthMailer); });
        Button uninstallPrintRxer = CreateButton("Uninstall printRxer", (_, _) => { dialog.Close(); RunSetup(SuitePaths.PrintRxerSetupPath, SetupKind.PrintRxer, "--uninstall"); });
        Button uninstallHealthMailer = CreateButton("Uninstall HealthMailer", (_, _) => { dialog.Close(); RunSetup(SuitePaths.HealthMailerSetupPath, SetupKind.HealthMailer, "--uninstall"); });

        foreach (Button button in new[] { repairPrintRxer, repairCapture, repairHealthMailer, uninstallPrintRxer, uninstallHealthMailer })
        {
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(0, 0, 0, 12);
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
            panel.Controls.Add(button);
        }

        dialog.Controls.Add(panel);
        dialog.ShowDialog(this);
    }

    private void RunUserAction(Action action)
    {
        SetBusy(true);
        try
        {
            action();
        }
        catch (Exception ex)
        {
            AppendStatus("Action failed: " + ex.Message);
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            RefreshPostureBadges();
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        foreach (Button button in _buttons)
        {
            button.Enabled = !busy;
        }

        foreach (Button toolbarButton in _toolbarButtons)
        {
            toolbarButton.Enabled = !busy;
        }

        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        Application.DoEvents();
    }

    private void AppendStatus(string message)
    {
        _statusText.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
        _statusText.SelectionStart = _statusText.TextLength;
        _statusText.ScrollToCaret();
        Application.DoEvents();
    }

    private static string EscapeArgument(string value)
    {
        return value.Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    private enum SetupKind
    {
        PrintRxer,
        HealthMailer
    }
}
