using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace StartMenuTool;

static class Program
{
    internal const string RelativeBinPath =
        @"AppData\Local\Packages\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\LocalState\start2.bin";
    internal const string TaskName = "EnforceStartMenuLayout";

    internal static string CurrentUserBinPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), RelativeBinPath);

    internal static string ExeDirectory =>
        Path.GetDirectoryName(Environment.ProcessPath) ?? Environment.CurrentDirectory;

    internal static string DefaultLayoutFile =>
        Path.Combine(ExeDirectory, "start2.bin");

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
        try
        {
            if (HasFlag(args, "--help") || HasFlag(args, "-h") || HasFlag(args, "/?"))
            {
                PrintUsage();
                return 0;
            }

            int cmdAt = -1;
            for (int i = 0; i < args.Length; i++)
            {
                if (!IsSwitch(args[i])) { cmdAt = i; break; }
            }
            if (cmdAt < 0)
            {
                PrintUsage();
                return 1;
            }

            string command = args[cmdAt].ToLowerInvariant();
            bool json = HasFlag(args, "--json");
            bool includeDefault = !HasFlag(args, "--no-default");
            bool enforce = HasFlag(args, "--enforce");
            Action<string> log = Console.WriteLine;

            switch (command)
            {
                case "export":
                    string exportPath = ResolveOutputPath(Positional(args), json ? "layout.json" : "start2.bin");
                    if (json || IsJsonPath(exportPath))
                        ExportLayoutJson(exportPath, log);
                    else
                        ExportLayout(exportPath, log);
                    break;
                case "deploy":
                    DeployCli(Positional(args), includeDefault, enforce, log);
                    break;
                case "remove-enforcement":
                    RemoveEnforcement(log);
                    break;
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

              StartMenuTool.exe export ["path"] [--json]
              StartMenuTool.exe deploy "<file>" [--no-default] [--enforce]
              StartMenuTool.exe remove-enforcement

            export with no path writes start2.bin (layout.json with --json) in the current folder.
            deploy requires a .bin or .json file. Quote paths that contain spaces.
            """);
    }

    static bool HasFlag(string[] args, string flag) =>
        args.Contains(flag, StringComparer.OrdinalIgnoreCase);

    static bool IsSwitch(string arg) =>
        arg.Equals("--json", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("--enforce", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("--no-default", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("/?", StringComparison.OrdinalIgnoreCase);

    static List<string> Positional(string[] args)
    {
        var parts = new List<string>();
        bool skippedCommand = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (IsSwitch(args[i])) continue;
            if (!skippedCommand) { skippedCommand = true; continue; }
            parts.Add(args[i]);
        }
        return parts;
    }

    static bool IsJsonPath(string path) =>
        path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    static string ResolveOutputPath(List<string> parts, string defaultName)
    {
        string path = parts.Count == 0 ? "." : parts[0];
        if (IsDirectoryPath(path))
            path = Path.Combine(path, defaultName);
        return Path.GetFullPath(path);
    }

    static bool IsDirectoryPath(string path) =>
        Directory.Exists(path)
        || path.EndsWith(Path.DirectorySeparatorChar)
        || path.EndsWith(Path.AltDirectorySeparatorChar);

    static void DeployCli(List<string> parts, bool includeDefault, bool enforce, Action<string> log)
    {
        if (parts.Count == 0)
            throw new ArgumentException("deploy requires a path to a .bin or .json file.");

        string path = Path.GetFullPath(parts[0]);
        if (Directory.Exists(path) || IsDirectoryPath(parts[0]))
            throw new ArgumentException("deploy requires a file path, not a folder.");

        if (IsJsonPath(path) || FileLooksLikeJson(path))
        {
            string? dir = Path.GetDirectoryName(path);
            string binPath = string.IsNullOrEmpty(dir) ? "start2.bin" : Path.Combine(dir, "start2.bin");
            DeployFromJson(File.ReadAllText(path), binPath, includeDefault, enforce, log);
            return;
        }

        DeployLayout(path, includeDefault, log);
        if (enforce) InstallLogonTask(path, log);
    }

    static bool FileLooksLikeJson(string path)
    {
        if (!File.Exists(path)) return false;
        if (IsJsonPath(path)) return true;
        if (path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) return false;
        using var fs = File.OpenRead(path);
        int b = fs.ReadByte();
        if (b == 0xEF && fs.ReadByte() == 0xBB && fs.ReadByte() == 0xBF)
            b = fs.ReadByte();
        while (b is ' ' or '\t' or '\r' or '\n')
            b = fs.ReadByte();
        return b == '{';
    }

    static void DeployFromJson(string json, string binPath, bool includeDefault, bool enforce, Action<string> log)
    {
        byte[] bin = Start2Bin.Encode(json, Start2Bin.HeaderFrom(CurrentUserBinPath));
        string? dir = Path.GetDirectoryName(binPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(binPath, bin);
        log($"Wrote start2.bin to {binPath}");
        DeployLayout(binPath, includeDefault, log);
        if (enforce)
            InstallLogonTask(binPath, log);
    }

    internal static void ExportLayout(string destinationPath, Action<string> log)
    {
        if (!File.Exists(CurrentUserBinPath))
            throw new FileNotFoundException($"Could not find start2.bin at {CurrentUserBinPath}");

        string? dir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        File.Copy(CurrentUserBinPath, destinationPath, overwrite: true);
        log($"Exported current Start layout to {Path.GetFullPath(destinationPath)}");
    }

    internal static void ApplyCurrentLayout(string stashPath, bool includeDefault, Action<string> log)
    {
        ExportLayout(stashPath, log);
        DeployLayout(stashPath, includeDefault, log);
    }

    internal static void ExportLayoutJson(string destinationPath, Action<string> log)
    {
        if (!File.Exists(CurrentUserBinPath))
            throw new FileNotFoundException($"Could not find start2.bin at {CurrentUserBinPath}");

        string json = Start2Bin.NormalizeLayoutJson(Start2Bin.DecodeFile(CurrentUserBinPath), pretty: true);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(destinationPath, json);
        log($"Exported Start layout JSON to {Path.GetFullPath(destinationPath)}");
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
        log($"Registered scheduled task '{TaskName}' to reapply the layout at logon.");
    }

    internal static void RemoveEnforcement(Action<string> log)
    {
        if (!TaskExists())
        {
            log("No logon enforcement task is installed.");
            return;
        }
        RunSchtasks($"/Delete /F /TN \"{TaskName}\"");
        log($"Removed logon enforcement task '{TaskName}'.");
    }

    internal static void AlignEnforcement(string binPath, bool reapplyAtLogon, Action<string> log)
    {
        if (reapplyAtLogon)
            InstallLogonTask(binPath, log);
        else if (TaskExists())
            RemoveEnforcement(log);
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
    private readonly TextBox txtLayoutPath;
    private readonly TextBox txtJson;
    private readonly CheckBox chkIncludeDefault;
    private readonly CheckBox chkReapplyAtLogon;
    private readonly Button btnApplyCurrent;
    private readonly Button btnDeploy;
    private readonly Button btnDeployJson;
    private readonly Button btnRemoveEnforcement;
    private readonly Label lblTaskStatus;
    private readonly GroupBox grpDeploy;
    private readonly TextBox txtStatus;

    public MainForm(string? presetPath = null)
    {
        Text = isAdmin ? "Start Menu Layout (Administrator)" : "Start Menu Layout";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(524, 572);
        AllowDrop = true;

        string defaultFile = !string.IsNullOrWhiteSpace(presetPath)
            ? presetPath
            : Program.DefaultLayoutFile;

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

        txtLayoutPath = new TextBox { Text = defaultFile, Location = new Point(76, 16), Width = 310 };
        var tabs = new TabControl { Location = new Point(12, 58), Size = new Size(500, 262) };

        var tabFile = new TabPage("File");
        var btnBrowse = new Button { Text = "Browse...", Location = new Point(392, 14), Width = 78 };
        var btnExport = new Button { Text = "Export current Start", Location = new Point(76, 48), Width = 160 };
        btnApplyCurrent = new Button
        {
            Text = "Apply current Start to all users",
            Location = new Point(242, 48),
            Width = 228,
            Enabled = isAdmin
        };
        var lblHint = new Label
        {
            Location = new Point(12, 84),
            Size = new Size(458, 48),
            Text = "Export and Apply write this account's Start here. Deploy copies this same file to every profile. Browse to pick a start2.bin you already have."
        };
        btnBrowse.Click += (_, _) =>
        {
            string? picked = BrowseFile(save: false, txtLayoutPath.Text, bin: true);
            if (picked is not null) txtLayoutPath.Text = picked;
        };
        btnExport.Click += (_, _) => ExecuteAction(() => Program.ExportLayout(txtLayoutPath.Text, Log));
        btnApplyCurrent.Click += (_, _) => ExecuteAction(ApplyCurrentWithConfirm);
        tabFile.Controls.AddRange([
            new Label { Text = "File:", Location = new Point(12, 19), AutoSize = true },
            txtLayoutPath, btnBrowse, btnExport, btnApplyCurrent, lblHint
        ]);

        var tabJson = new TabPage("JSON");
        txtJson = new TextBox
        {
            Location = new Point(12, 40),
            Size = new Size(458, 186),
            Multiline = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            AcceptsReturn = true,
            Font = new Font("Consolas", 9f)
        };
        var btnLoadCurrent = new Button { Text = "Load current Start", Location = new Point(12, 8), Width = 130 };
        var btnLoadBin = new Button { Text = "Load .bin...", Location = new Point(148, 8), Width = 92 };
        var btnSaveBin = new Button { Text = "Save as .bin...", Location = new Point(246, 8), Width = 110 };
        btnLoadCurrent.Click += (_, _) => ExecuteAction(LoadCurrentJson);
        btnLoadBin.Click += (_, _) => ExecuteAction(LoadBinJson);
        btnSaveBin.Click += (_, _) => ExecuteAction(SaveJsonAsBin);
        tabJson.Controls.AddRange([btnLoadCurrent, btnLoadBin, btnSaveBin, txtJson]);

        tabs.TabPages.AddRange([tabFile, tabJson]);
        tabs.SelectedIndexChanged += (_, _) => SyncDeployBar(tabs.SelectedTab == tabJson);

        grpDeploy = new GroupBox
        {
            Text = "Deploy",
            Location = new Point(12, 326),
            Size = new Size(500, 122)
        };
        chkIncludeDefault = new CheckBox
        {
            Text = "Also apply to Default profile (new accounts on this PC)",
            Location = new Point(12, 22),
            AutoSize = true,
            Checked = true,
            Enabled = isAdmin
        };
        chkReapplyAtLogon = new CheckBox
        {
            Text = "Reapply this layout at every logon",
            Location = new Point(12, 44),
            AutoSize = true,
            Checked = false,
            Enabled = isAdmin
        };
        btnDeploy = new Button { Text = "Deploy file", Location = new Point(12, 72), Width = 110, Enabled = isAdmin };
        btnDeployJson = new Button { Text = "Deploy JSON", Location = new Point(12, 72), Width = 130, Enabled = isAdmin, Visible = false };
        btnRemoveEnforcement = new Button
        {
            Text = "Remove enforcement",
            Location = new Point(148, 72),
            Width = 150,
            Enabled = false
        };
        lblTaskStatus = new Label { Location = new Point(310, 78), AutoSize = true };
        var tips = new ToolTip { AutoPopDelay = 20000, InitialDelay = 400, ReshowDelay = 200 };
        tips.SetToolTip(chkReapplyAtLogon,
            "Off: one-time copy. Users can pin and unpin afterwards.\n" +
            "On: a SYSTEM logon task (EnforceStartMenuLayout) recopies this file at every sign-in and overwrites those changes.");
        tips.SetToolTip(btnRemoveEnforcement,
            "Deletes the EnforceStartMenuLayout logon task if it was installed earlier. Does not change anyone's current Start menu.");
        btnDeploy.Click += (_, _) => ExecuteAction(DeployFileWithConfirm);
        btnDeployJson.Click += (_, _) => ExecuteAction(DeployJsonWithConfirm);
        btnRemoveEnforcement.Click += (_, _) => ExecuteAction(() =>
        {
            Program.RemoveEnforcement(Log);
            chkReapplyAtLogon.Checked = false;
            RefreshTaskStatus();
        });
        grpDeploy.Controls.AddRange([
            chkIncludeDefault, chkReapplyAtLogon,
            btnDeploy, btnDeployJson, btnRemoveEnforcement, lblTaskStatus
        ]);

        txtStatus = new TextBox
        {
            Location = new Point(12, 474),
            Size = new Size(500, 86),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = SystemColors.Window,
            HideSelection = false
        };

        Controls.AddRange([
            banner, tabs, grpDeploy,
            new Label { Text = "Status", Location = new Point(12, 456), AutoSize = true },
            txtStatus
        ]);

        DragEnter += (_, e) =>
        {
            if (GetDroppedLayout(e) is not null) e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) =>
        {
            if (GetDroppedLayout(e) is not string path) return;
            ExecuteAction(() => OpenDropped(path));
        };

        AcceptButton = btnExport;
        ActiveControl = txtLayoutPath;
        RefreshTaskStatus();
        SyncDeployBar(jsonTab: false);
        TryLoadJsonQuiet();
        Log(isAdmin
            ? "Ready (Administrator)."
            : "Ready. Use Run as administrator to deploy.");
    }

    void ApplyCurrentWithConfirm()
    {
        if (!ConfirmDeploy("Export this account's Start layout and copy it to every user profile on this PC?"))
            return;
        Program.ApplyCurrentLayout(txtLayoutPath.Text, chkIncludeDefault.Checked, Log);
        FinishDeployPolicy();
    }

    void DeployFileWithConfirm()
    {
        if (!ConfirmDeploy("This replaces the Start layout for every user profile on this PC and restarts the Start menu."))
            return;
        Program.DeployLayout(txtLayoutPath.Text, chkIncludeDefault.Checked, Log);
        FinishDeployPolicy();
    }

    void DeployJsonWithConfirm()
    {
        if (!ConfirmDeploy("Encrypt this JSON to a start2.bin and copy it to every user profile on this PC?"))
            return;
        WriteJsonToLayoutFile();
        Program.DeployLayout(txtLayoutPath.Text, chkIncludeDefault.Checked, Log);
        FinishDeployPolicy();
    }

    void FinishDeployPolicy()
    {
        Program.AlignEnforcement(txtLayoutPath.Text, chkReapplyAtLogon.Checked, Log);
        RefreshTaskStatus();
    }

    bool ConfirmDeploy(string text)
    {
        if (chkReapplyAtLogon.Checked)
            text += "\n\nA logon task will reapply this layout at every sign-in and overwrite user pins.";
        return MessageBox.Show(this, text + "\n\nContinue?", "Deploy Start layout",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    void LoadCurrentJson()
    {
        txtJson.Text = Start2Bin.NormalizeLayoutJson(Start2Bin.DecodeFile(Program.CurrentUserBinPath), pretty: true);
        Log("Loaded JSON from this account's start2.bin.");
    }

    void LoadBinJson()
    {
        string? picked = BrowseFile(save: false, txtLayoutPath.Text, bin: true);
        if (picked is null) return;
        txtLayoutPath.Text = picked;
        txtJson.Text = Start2Bin.NormalizeLayoutJson(Start2Bin.DecodeFile(picked), pretty: true);
        Log($"Loaded JSON from {picked}.");
    }

    void SaveJsonAsBin()
    {
        string? picked = BrowseFile(save: true, txtLayoutPath.Text, bin: true);
        if (picked is null) return;
        txtLayoutPath.Text = picked;
        WriteJsonToLayoutFile();
    }

    void WriteJsonToLayoutFile()
    {
        byte[] bin = Start2Bin.Encode(txtJson.Text, Start2Bin.HeaderFrom(Program.CurrentUserBinPath));
        string? dir = Path.GetDirectoryName(Path.GetFullPath(txtLayoutPath.Text));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(txtLayoutPath.Text, bin);
        Log($"Wrote start2.bin to {Path.GetFullPath(txtLayoutPath.Text)}.");
    }

    void OpenDropped(string path)
    {
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            txtJson.Text = Start2Bin.NormalizeLayoutJson(File.ReadAllText(path), pretty: true);
            Log($"Loaded JSON from {path}.");
            return;
        }
        txtLayoutPath.Text = path;
        txtJson.Text = Start2Bin.NormalizeLayoutJson(Start2Bin.DecodeFile(path), pretty: true);
        Log($"Loaded {path}.");
    }

    void TryLoadJsonQuiet()
    {
        try
        {
            if (File.Exists(Program.CurrentUserBinPath))
                txtJson.Text = Start2Bin.NormalizeLayoutJson(Start2Bin.DecodeFile(Program.CurrentUserBinPath), pretty: true);
        }
        catch (Exception ex)
        {
            txtJson.Text =
                "// Could not decrypt this PC's start2.bin (" + ex.Message + ").\r\n" +
                "// This tab uses inner start2.bin JSON (id: \"W~App\" / \"P~Aumid\"), not Export-StartLayout.";
        }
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
                Arguments = $"--ui \"{txtLayoutPath.Text}\""
            });
            Application.Exit();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Log("Elevation cancelled.");
        }
    }

    void SyncDeployBar(bool jsonTab)
    {
        grpDeploy.Text = jsonTab ? "Deploy JSON" : "Deploy";
        btnDeploy.Visible = !jsonTab;
        btnDeployJson.Visible = jsonTab;
    }

    void RefreshTaskStatus()
    {
        bool exists = Program.TaskExists();
        lblTaskStatus.Text = exists ? "Enforced" : "Not enforced";
        btnRemoveEnforcement.Enabled = isAdmin && exists;
        chkReapplyAtLogon.Checked = exists;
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

    static string? BrowseFile(bool save, string current, bool bin)
    {
        FileDialog dlg = save ? new SaveFileDialog() : new OpenFileDialog();
        using (dlg)
        {
            dlg.Filter = bin
                ? "Start layout (*.bin)|*.bin|All files (*.*)|*.*"
                : "JSON (*.json)|*.json|All files (*.*)|*.*";
            dlg.DefaultExt = bin ? "bin" : "json";
            dlg.InitialDirectory = GetValidDirectory(current);
            dlg.FileName = Path.GetFileName(current);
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
        return Program.ExeDirectory;
    }

    static string? GetDroppedLayout(DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) != true) return null;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length != 1) return null;
        string path = files[0];
        if (path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return path;
        return null;
    }
}
