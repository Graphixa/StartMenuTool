using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace StartMenuTool;

static class Program
{
    internal const string RelativeBinPath =
        @"AppData\Local\Packages\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\LocalState\start2.bin";
    internal const string TaskName = "EnforceStartMenuLayout";

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    private const int ATTACH_PARENT_PROCESS = -1;

    [STAThread]
    static int Main(string[] args)
    {
        string? preset = null;
        if (args.Length > 0)
        {
            if (args[0].Equals("--ui", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length >= 2) preset = args[1];
            }
            else
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                return RunCli(args);
            }
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(preset));
        return 0;
    }

    static int RunCli(string[] args)
    {
        string command = args[0].ToLowerInvariant();
        try
        {
            switch (command)
            {
                case "export" when args.Length >= 2:
                    ExportLayout(args[1], Console.WriteLine);
                    break;
                case "deploy" when args.Length >= 2:
                    bool includeDefault = !args.Contains("--no-default", StringComparer.OrdinalIgnoreCase);
                    DeployLayout(args[1], includeDefault, Console.WriteLine);
                    break;
                case "install-task" when args.Length >= 2:
                    InstallLogonTask(args[1], Console.WriteLine);
                    break;
                case "uninstall-task":
                    UninstallLogonTask(Console.WriteLine);
                    break;
                case "-h":
                case "--help":
                case "/?":
                    PrintUsage();
                    return 0;
                default:
                    PrintUsage();
                    return 1;
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ERROR] {ex.Message}");
            return 1;
        }
    }

    static void PrintUsage()
    {
        Console.WriteLine("""
            StartMenuTool — export and deploy a Windows 11 Start layout (start2.bin)

              StartMenuTool.exe export <path>
              StartMenuTool.exe deploy <path> [--no-default]
              StartMenuTool.exe install-task <path>
              StartMenuTool.exe uninstall-task
            """);
    }

    internal static void ExportLayout(string destinationPath, Action<string> log)
    {
        string sourceFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), RelativeBinPath);
        if (!File.Exists(sourceFile))
            throw new FileNotFoundException($"Could not find start2.bin at {sourceFile}");

        string? dir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        File.Copy(sourceFile, destinationPath, overwrite: true);
        log($"Exported current Start layout to {Path.GetFullPath(destinationPath)}");
    }

    internal static void DeployLayout(string sourceBinPath, bool includeDefault, Action<string> log)
    {
        if (!File.Exists(sourceBinPath))
            throw new FileNotFoundException($"Source file not found: {sourceBinPath}");

        foreach (var proc in Process.GetProcessesByName("StartMenuExperienceHost"))
        {
            using (proc)
            {
                try { proc.Kill(); proc.WaitForExit(3000); }
                catch { /* process already exiting or access denied */ }
            }
        }

        string usersRoot = Directory.GetParent(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))?.FullName ?? @"C:\Users";
        string[] excluded = ["Public", "All Users", "Default User"];
        int count = 0;

        foreach (string userDir in Directory.GetDirectories(usersRoot))
        {
            string folderName = Path.GetFileName(userDir);
            if (excluded.Contains(folderName, StringComparer.OrdinalIgnoreCase)) continue;
            if (folderName.Equals("Default", StringComparison.OrdinalIgnoreCase) && !includeDefault) continue;
            if (!Directory.Exists(Path.Combine(userDir, "AppData"))) continue;

            string targetBin = Path.Combine(userDir, RelativeBinPath);
            string? targetDir = Path.GetDirectoryName(targetBin);
            if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);
            File.Copy(sourceBinPath, targetBin, overwrite: true);
            log($"Applied layout to profile: {folderName}");
            count++;
        }

        log($"Deployment complete ({count} profile(s) updated).");
    }

    internal static void InstallLogonTask(string sourceBinPath, Action<string> log)
    {
        string fullBinPath = Path.GetFullPath(sourceBinPath);
        if (!File.Exists(fullBinPath))
            throw new FileNotFoundException($"Source file not found: {fullBinPath}");

        string exePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not determine executable path.");
        string args =
            $"/Create /F /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" deploy \\\"{fullBinPath}\\\" --no-default\" /SC ONLOGON /RU SYSTEM /RL HIGHEST";
        RunSchtasks(args);
        log($"Registered scheduled task '{TaskName}' to enforce the layout at logon.");
    }

    internal static void UninstallLogonTask(Action<string> log)
    {
        RunSchtasks($"/Delete /F /TN \"{TaskName}\"");
        log($"Removed scheduled task '{TaskName}'.");
    }

    internal static bool TaskExists() =>
        RunSchtasks($"/Query /TN \"{TaskName}\"", throwOnError: false) == 0;

    internal static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    static int RunSchtasks(string arguments, bool throwOnError = true)
    {
        var psi = new ProcessStartInfo("schtasks.exe", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start schtasks.exe.");
        proc.WaitForExit();
        if (throwOnError && proc.ExitCode != 0)
            throw new InvalidOperationException(
                $"schtasks failed (exit {proc.ExitCode}): {proc.StandardError.ReadToEnd().Trim()}");
        return proc.ExitCode;
    }
}

sealed class MainForm : Form
{
    private readonly bool isAdmin = Program.IsAdministrator();
    private readonly TextBox txtExportPath;
    private readonly TextBox txtDeployPath;
    private readonly CheckBox chkIncludeDefault;
    private readonly Button btnDeploy;
    private readonly Button btnInstallTask;
    private readonly Button btnRemoveTask;
    private readonly Label lblTaskStatus;
    private readonly TextBox txtStatus;

    public MainForm(string? presetPath = null)
    {
        Text = isAdmin ? "Start Menu Layout (Administrator)" : "Start Menu Layout";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(524, 468);
        AllowDrop = true;

        string defaultFile = !string.IsNullOrWhiteSpace(presetPath)
            ? presetPath
            : Path.Combine(
                Environment.GetFolderPath(isAdmin
                    ? Environment.SpecialFolder.CommonApplicationData
                    : Environment.SpecialFolder.Desktop),
                isAdmin ? @"CustomStart\start2.bin" : "start2.bin");

        var banner = new Panel
        {
            Location = new Point(12, 12),
            Size = new Size(500, 40),
            BackColor = isAdmin ? Color.FromArgb(220, 237, 220) : SystemColors.Info
        };
        var lblBanner = new Label
        {
            AutoSize = false,
            Location = new Point(10, 0),
            Size = new Size(isAdmin ? 480 : 318, 40),
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Color.Transparent,
            Text = isAdmin ? "Running as Administrator." : "Standard user — export only."
        };
        banner.Controls.Add(lblBanner);
        if (!isAdmin)
        {
            var btnElevate = new Button
            {
                Text = "Run as administrator",
                Location = new Point(332, 6),
                Size = new Size(160, 28),
                TabStop = false
            };
            btnElevate.Click += (_, _) => RestartElevated();
            banner.Controls.Add(btnElevate);
        }

        var grpExport = new GroupBox
        {
            Text = "1. Export current user layout",
            Location = new Point(12, 60),
            Size = new Size(500, 94)
        };
        txtExportPath = new TextBox { Text = defaultFile, Location = new Point(76, 26), Width = 324 };
        txtDeployPath = new TextBox { Text = defaultFile, Location = new Point(76, 26), Width = 324 };
        var btnBrowseExport = new Button { Text = "Browse...", Location = new Point(408, 24), Width = 78 };
        var btnExport = new Button { Text = "Export start2.bin", Location = new Point(76, 56), Width = 150 };
        btnBrowseExport.Click += (_, _) =>
        {
            string? picked = BrowseBin(save: true, txtExportPath.Text);
            if (picked is null) return;
            txtExportPath.Text = picked;
            txtDeployPath.Text = picked;
        };
        btnExport.Click += (_, _) => ExecuteAction(() =>
        {
            Program.ExportLayout(txtExportPath.Text, Log);
            txtDeployPath.Text = txtExportPath.Text;
        });
        AcceptButton = btnExport;
        grpExport.Controls.AddRange([
            new Label { Text = "Save to:", Location = new Point(12, 29), AutoSize = true },
            txtExportPath, btnBrowseExport, btnExport
        ]);

        var grpDeploy = new GroupBox
        {
            Text = "2. Deploy && enforce across profiles",
            Location = new Point(12, 162),
            Size = new Size(500, 156)
        };
        var btnBrowseDeploy = new Button { Text = "Browse...", Location = new Point(408, 24), Width = 78 };
        chkIncludeDefault = new CheckBox
        {
            Text = "Also apply to Default profile (new accounts on this PC)",
            Location = new Point(76, 54),
            AutoSize = true,
            Checked = true,
            Enabled = isAdmin
        };
        btnDeploy = new Button { Text = "Deploy now", Location = new Point(76, 84), Width = 115, Enabled = isAdmin };
        btnInstallTask = new Button { Text = "Install logon task", Location = new Point(199, 84), Width = 135, Enabled = isAdmin };
        btnRemoveTask = new Button { Text = "Remove task", Location = new Point(342, 84), Width = 110, Enabled = isAdmin };
        lblTaskStatus = new Label { Location = new Point(76, 122), AutoSize = true };

        btnBrowseDeploy.Click += (_, _) =>
        {
            string? picked = BrowseBin(save: false, txtDeployPath.Text);
            if (picked is not null) txtDeployPath.Text = picked;
        };
        btnDeploy.Click += (_, _) => ExecuteAction(DeployWithConfirm);
        btnInstallTask.Click += (_, _) => ExecuteAction(() =>
        {
            Program.InstallLogonTask(txtDeployPath.Text, Log);
            RefreshTaskStatus();
        });
        btnRemoveTask.Click += (_, _) => ExecuteAction(() =>
        {
            Program.UninstallLogonTask(Log);
            RefreshTaskStatus();
        });
        grpDeploy.Controls.AddRange([
            new Label { Text = "Source:", Location = new Point(12, 29), AutoSize = true },
            txtDeployPath, btnBrowseDeploy, chkIncludeDefault,
            btnDeploy, btnInstallTask, btnRemoveTask, lblTaskStatus
        ]);

        txtStatus = new TextBox
        {
            Location = new Point(12, 348),
            Size = new Size(500, 108),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = SystemColors.Window,
            HideSelection = false
        };

        Controls.AddRange([
            banner, grpExport, grpDeploy,
            new Label { Text = "Status", Location = new Point(12, 328), AutoSize = true },
            txtStatus
        ]);

        DragEnter += (_, e) =>
        {
            if (GetDroppedBin(e) is not null) e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) =>
        {
            if (GetDroppedBin(e) is string path)
                txtDeployPath.Text = path;
        };

        ActiveControl = txtExportPath;
        RefreshTaskStatus();
        Log(isAdmin
            ? "Ready (Administrator)."
            : "Ready. Use Run as administrator to deploy or install the logon task.");
    }

    void DeployWithConfirm()
    {
        var answer = MessageBox.Show(this,
            "This replaces the Start layout for every user profile on this PC and restarts the Start menu.\n\nContinue?",
            "Deploy Start layout",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        Program.DeployLayout(txtDeployPath.Text, chkIncludeDefault.Checked, Log);
    }

    void RestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = Environment.ProcessPath,
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"--ui \"{txtDeployPath.Text}\""
            });
            Application.Exit();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Log("Elevation cancelled.");
        }
    }

    void RefreshTaskStatus()
    {
        bool exists = Program.TaskExists();
        lblTaskStatus.Text = exists ? "Logon task: installed" : "Logon task: not installed";
        if (isAdmin) btnRemoveTask.Enabled = exists;
    }

    void ExecuteAction(Action action)
    {
        try
        {
            action();
        }
        catch (UnauthorizedAccessException)
        {
            Log("Access denied. Run as administrator.");
            MessageBox.Show(this, "Administrator privileges are required for this action.", "Access denied",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            Log($"[ERROR] {ex.Message}");
            MessageBox.Show(this, ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    void Log(string message) =>
        txtStatus.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");

    static string? BrowseBin(bool save, string current)
    {
        FileDialog dlg = save ? new SaveFileDialog() : new OpenFileDialog();
        using (dlg)
        {
            dlg.Filter = "Start layout (*.bin)|*.bin|All files (*.*)|*.*";
            dlg.DefaultExt = "bin";
            dlg.InitialDirectory = GetValidDirectory(current);
            if (save) dlg.FileName = Path.GetFileName(current);
            return dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null;
        }
    }

    static string GetValidDirectory(string filePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                return dir;
        }
        catch (ArgumentException) { }
        return Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    }

    static string? GetDroppedBin(DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) != true) return null;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length != 1) return null;
        return files[0].EndsWith(".bin", StringComparison.OrdinalIgnoreCase) ? files[0] : null;
    }
}
