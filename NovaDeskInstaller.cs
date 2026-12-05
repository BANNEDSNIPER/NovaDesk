using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class NovaDeskInstaller
{
    private const string AppName = "Nova Desk";
    private const string AppFileName = "NovaDesk-Commands.exe";
    private const string SetupFileName = "NovaDeskSetup.exe";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Nova Desk";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const int WmClose = 0x0010;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && String.Equals(args[0], "/uninstall", StringComparison.OrdinalIgnoreCase))
        {
            Uninstall();
            return;
        }
        if (args.Length > 0 && String.Equals(args[0], "/update", StringComparison.OrdinalIgnoreCase))
        {
            int processId = 0;
            if (args.Length > 1) Int32.TryParse(args[1], out processId);
            ApplyUpdate(processId);
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new InstallerWindow());
    }

    private static string InstallDirectory
    {
        get
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrWhiteSpace(local)) throw new InvalidOperationException("Windows could not find this account's local app folder.");
            return Path.GetFullPath(Path.Combine(local, "Programs", AppName));
        }
    }

    private static string StartMenuDirectory
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs", AppName); }
    }

    private static string AppPath { get { return Path.Combine(InstallDirectory, AppFileName); } }
    private static string SetupPath { get { return Path.Combine(InstallDirectory, SetupFileName); } }

    private sealed class InstallerWindow : Form
    {
        private readonly CheckBox desktopShortcut;
        private readonly CheckBox launchAfterInstall;
        private readonly Button installButton;
        private readonly Label statusLabel;

        public InstallerWindow()
        {
            Text = "Nova Desk Setup";
            ClientSize = new Size(460, 292);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.FromArgb(19, 21, 24);
            ForeColor = Color.FromArgb(232, 233, 236);
            Font = new Font("Segoe UI", 9F, FontStyle.Regular);

            Label title = new Label
            {
                Text = "Install Nova Desk",
                Font = new Font("Segoe UI", 18F, FontStyle.Regular),
                ForeColor = ForeColor,
                AutoSize = true,
                Location = new Point(24, 20)
            };
            Controls.Add(title);

            Label description = new Label
            {
                Text = "Install the desktop app for this Windows account.",
                ForeColor = Color.FromArgb(185, 189, 196),
                AutoSize = true,
                Location = new Point(26, 58)
            };
            Controls.Add(description);

            Label locationTitle = new Label
            {
                Text = "Install location",
                ForeColor = Color.FromArgb(185, 189, 196),
                AutoSize = true,
                Location = new Point(26, 102)
            };
            Controls.Add(locationTitle);

            Label location = new Label
            {
                Text = InstallDirectory,
                ForeColor = ForeColor,
                AutoSize = false,
                Size = new Size(405, 24),
                Location = new Point(26, 123),
                AutoEllipsis = true
            };
            Controls.Add(location);

            desktopShortcut = new CheckBox
            {
                Text = "Create a desktop shortcut",
                Checked = true,
                AutoSize = true,
                ForeColor = Color.FromArgb(214, 217, 222),
                Location = new Point(26, 158)
            };
            Controls.Add(desktopShortcut);

            launchAfterInstall = new CheckBox
            {
                Text = "Open Nova Desk after installation",
                Checked = true,
                AutoSize = true,
                ForeColor = Color.FromArgb(214, 217, 222),
                Location = new Point(26, 184)
            };
            Controls.Add(launchAfterInstall);

            statusLabel = new Label
            {
                Text = "",
                ForeColor = Color.FromArgb(156, 185, 220),
                AutoSize = false,
                Size = new Size(405, 22),
                Location = new Point(26, 218),
                AutoEllipsis = true
            };
            Controls.Add(statusLabel);

            installButton = new Button
            {
                Text = "Install",
                Size = new Size(112, 36),
                Location = new Point(320, 246),
                BackColor = Color.FromArgb(156, 185, 220),
                ForeColor = Color.FromArgb(17, 19, 22),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                DialogResult = DialogResult.None
            };
            installButton.FlatAppearance.BorderSize = 0;
            installButton.Click += InstallClicked;
            Controls.Add(installButton);
            AcceptButton = installButton;

            Button cancelButton = new Button
            {
                Text = "Cancel",
                Size = new Size(92, 36),
                Location = new Point(220, 246),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 40, 45),
                ForeColor = ForeColor
            };
            cancelButton.FlatAppearance.BorderColor = Color.FromArgb(58, 61, 67);
            cancelButton.Click += delegate { Close(); };
            Controls.Add(cancelButton);
            CancelButton = cancelButton;
        }

        private void InstallClicked(object sender, EventArgs args)
        {
            installButton.Enabled = false;
            statusLabel.Text = "Installing Nova Desk…";
            Application.DoEvents();
            try
            {
                Install(desktopShortcut.Checked);
                statusLabel.Text = "Nova Desk is installed.";
                MessageBox.Show(this, "Nova Desk is installed. You can open it from the Start menu.", AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (launchAfterInstall.Checked)
                    Process.Start(new ProcessStartInfo { FileName = AppPath, UseShellExecute = true, WorkingDirectory = InstallDirectory });
                Close();
            }
            catch (Exception error)
            {
                statusLabel.Text = "Installation could not finish.";
                MessageBox.Show(this, "Nova Desk could not be installed." + Environment.NewLine + Environment.NewLine + error.Message,
                    "Nova Desk Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                installButton.Enabled = true;
            }
        }
    }

    private static void Install(bool createDesktopShortcut)
    {
        if (FindWindow(null, AppName) != IntPtr.Zero)
            throw new InvalidOperationException("Close Nova Desk before installing or updating it.");

        string installDirectory = InstallDirectory;
        Directory.CreateDirectory(installDirectory);
        using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(AppFileName))
        {
            if (payload == null) throw new FileNotFoundException("The Nova Desk app file is missing from the installer.");
            using (FileStream destination = new FileStream(AppPath, FileMode.Create, FileAccess.Write, FileShare.None))
                payload.CopyTo(destination);
        }

        string runningInstaller = Process.GetCurrentProcess().MainModule.FileName;
        if (!SamePath(runningInstaller, SetupPath)) File.Copy(runningInstaller, SetupPath, true);

        Directory.CreateDirectory(StartMenuDirectory);
        CreateShortcut(Path.Combine(StartMenuDirectory, "Nova Desk.lnk"), AppPath, "", "Open Nova Desk");
        CreateShortcut(Path.Combine(StartMenuDirectory, "Uninstall Nova Desk.lnk"), SetupPath, "/uninstall", "Uninstall Nova Desk");

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string desktopShortcutPath = Path.Combine(desktop, "Nova Desk.lnk");
        if (createDesktopShortcut) CreateShortcut(desktopShortcutPath, AppPath, "", "Open Nova Desk");
        else if (File.Exists(desktopShortcutPath)) File.Delete(desktopShortcutPath);

        RegisterUninstaller(installDirectory);
    }

    private static void ApplyUpdate(int processId)
    {
        try
        {
            if (processId > 0)
            {
                try
                {
                    using (Process previous = Process.GetProcessById(processId))
                    {
                        if (!previous.WaitForExit(60000))
                            throw new InvalidOperationException("Nova Desk is still closing. Please try the update again.");
                    }
                }
                catch (ArgumentException) { }
            }

            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            bool keepDesktopShortcut = File.Exists(Path.Combine(desktop, "Nova Desk.lnk"));
            Install(keepDesktopShortcut);
            Process.Start(new ProcessStartInfo
            {
                FileName = AppPath,
                WorkingDirectory = InstallDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception error)
        {
            MessageBox.Show("Nova Desk could not finish its update." + Environment.NewLine + Environment.NewLine + error.Message,
                "Nova Desk update", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string description)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) throw new InvalidOperationException("Windows could not create the Nova Desk shortcuts.");
        object shell = Activator.CreateInstance(shellType);
        object shortcut = null;
        try
        {
            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            shortcutType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments });
            shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(targetPath) });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
            shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void RegisterUninstaller(string installDirectory)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            if (key == null) throw new InvalidOperationException("Windows could not register the Nova Desk uninstaller.");
            key.SetValue("DisplayName", AppName);
            key.SetValue("DisplayVersion", "1.0.0");
            key.SetValue("Publisher", "Nova Desk");
            key.SetValue("InstallLocation", installDirectory);
            key.SetValue("DisplayIcon", AppPath + ",0");
            key.SetValue("UninstallString", "\"" + SetupPath + "\" /uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            long totalBytes = new FileInfo(AppPath).Length + new FileInfo(SetupPath).Length;
            key.SetValue("EstimatedSize", (int)Math.Min(Int32.MaxValue, Math.Max(1, (totalBytes + 1023) / 1024)), RegistryValueKind.DWord);
        }
    }

    private static void Uninstall()
    {
        string installDirectory = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        string expectedDirectory = InstallDirectory;
        if (!SamePath(installDirectory, expectedDirectory))
        {
            MessageBox.Show("Nova Desk can only remove its per-user install folder.", AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        DialogResult answer = MessageBox.Show("Remove Nova Desk from this PC? Your personal preferences will be kept.", AppName,
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;

        IntPtr appWindow = FindWindow(null, AppName);
        if (appWindow != IntPtr.Zero) PostMessage(appWindow, WmClose, IntPtr.Zero, IntPtr.Zero);

        try
        {
            string shortcutFolder = StartMenuDirectory;
            DeleteShortcut(Path.Combine(shortcutFolder, "Nova Desk.lnk"));
            DeleteShortcut(Path.Combine(shortcutFolder, "Uninstall Nova Desk.lnk"));
            if (Directory.Exists(shortcutFolder) && Directory.GetFileSystemEntries(shortcutFolder).Length == 0)
                Directory.Delete(shortcutFolder, false);

            string desktopShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Nova Desk.lnk");
            DeleteShortcut(desktopShortcut);

            using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (run != null) run.DeleteValue(AppName, false);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);

            string script = "$ErrorActionPreference='SilentlyContinue'; while (Get-Process -Name 'NovaDesk-Commands','NovaDeskApp' -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 500 }; Start-Sleep -Milliseconds 500; Remove-Item -LiteralPath " + PowerShellQuote(installDirectory) + " -Recurse -Force";
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            Process.Start(new ProcessStartInfo
            {
                FileName = powershell,
                Arguments = "-NoProfile -WindowStyle Hidden -EncodedCommand " + encoded,
                WorkingDirectory = Path.GetTempPath(),
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception error)
        {
            MessageBox.Show("Nova Desk started uninstalling, but cleanup could not be completed." + Environment.NewLine + Environment.NewLine + error.Message,
                AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static string PowerShellQuote(string value)
    {
        return "'" + value.Replace("'", "''") + "'";
    }

    private static void DeleteShortcut(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static bool SamePath(string first, string second)
    {
        if (String.IsNullOrWhiteSpace(first) || String.IsNullOrWhiteSpace(second)) return false;
        return String.Equals(Path.GetFullPath(first).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(second).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }
}
