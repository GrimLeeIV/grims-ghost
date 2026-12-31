using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Forms;
using GrimsGhost;
using Microsoft.Win32;

namespace GrimsGhostSetup
{
    static class Program
    {
        public const string AppName = "Grim's Ghost";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GrimsGhost";

        [STAThread]
        static void Main(string[] args)
        {
            L.Use(SavedLanguage());
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Contains("--uninstall")) { Uninstaller.Run(); return; }
            if (args.Contains("--quiet")) { Environment.ExitCode = Quiet(args); return; }
            Application.Run(new SetupForm(args.Contains("--modify")));
        }

        /// <summary>
        /// Unattended install for IT: GrimsGhostSetup.exe --quiet [--video | --screenshots-only] [--desktop | --no-desktop] [--startup | --no-startup] [--no-launch] [--dir "path"]
        /// Anything not named keeps what's already installed, or the usual defaults on a first install.
        /// </summary>
        static int Quiet(string[] args)
        {
            try
            {
                int i = Array.IndexOf(args, "--dir");
                string dir = i >= 0 && i + 1 < args.Length ? args[i + 1]
                    : InstalledDir() ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
                var c = Choices.FromArgs(args);
                using (var f = new SetupForm(false))
                    f.Install(dir, c.Video, c.Desktop, c.Startup);
                if (!args.Contains("--no-launch")) Process.Start(Path.Combine(dir, "GrimsGhost.exe"));
                return 0;
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "GrimsGhostSetup.log"), DateTime.Now + " " + ex + Environment.NewLine); } catch { }
                return 1;
            }
        }

        /// <summary>The language picked in the app's settings, "" (same as Windows) if there's none.</summary>
        static string SavedLanguage()
        {
            try
            {
                var ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GrimsGhost", "settings.ini");
                return File.Exists(ini) ? File.ReadLines(ini).FirstOrDefault(l => l.StartsWith("Language="))?.Substring(9).Trim() ?? "" : "";
            }
            catch { return ""; }
        }

        public static string InstalledDir()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                return k?.GetValue("InstallLocation") as string;
        }

        public static void StopApp()
        {
            foreach (var name in new[] { "GrimsGhost", OldName })
                foreach (var p in Process.GetProcessesByName(name))
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
        }

        // ---- upgrading from the app's earlier name, "Grim's Gyzer" ----
        public const string OldName = "GrimsGyzer";
        const string OldDisplay = "Grim's Gyzer";
        public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string OldInstallDir()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + OldName))
                return k?.GetValue("InstallLocation") as string;
        }
        public static bool OldStartupOn() { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue(OldName) != null; }
        public static bool OldDesktopIcon() => File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), OldDisplay + ".lnk"));

        /// <summary>Removes the old-named install (shortcuts, startup entry, uninstall entry, program folder). Captures are untouched.</summary>
        public static void RemoveOldVersion()
        {
            foreach (var lnk in new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), OldDisplay + ".lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), OldDisplay + ".lnk") })
                try { File.Delete(lnk); } catch { }
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) k?.DeleteValue(OldName, false); } catch { }
            string dir = OldInstallDir();
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + OldName, false); } catch { }
            if (dir != null && File.Exists(Path.Combine(dir, OldName + ".exe")))
                try { Directory.Delete(dir, true); } catch { }
            try { Directory.Delete(Path.Combine(Path.GetTempPath(), OldName), true); } catch { }
        }

        public static void Shortcut(string lnk, string target) => ShellLink.Create(lnk, target, L.T("Private screenshots and screen recording"));

        public static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
        public static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
    }

    /// <summary>
    /// The options setup starts from. A first install gets the usual defaults; an update or Modify starts from
    /// what's installed now, so updating never quietly changes startup, the desktop icon or the features.
    /// </summary>
    struct Choices
    {
        public bool Video, Desktop, Startup;

        public static Choices Current(bool modify)
        {
            // Look at this install, or at one from before the rename when that's all there is.
            string dir = Program.InstalledDir(), old = Program.OldInstallDir();
            bool installed = dir != null && File.Exists(Path.Combine(dir, "GrimsGhost.exe"));
            if (!installed && old != null && File.Exists(Path.Combine(old, Program.OldName + ".exe"))) { dir = old; installed = true; }
            bool startup;
            using (var k = Registry.CurrentUser.OpenSubKey(Program.RunKey)) startup = k?.GetValue("GrimsGhost") != null;
            return Decide(modify || installed,
                dir != null && File.Exists(Path.Combine(dir, "ffmpeg.exe")),
                File.Exists(Program.DesktopLink) || Program.OldDesktopIcon(),
                startup || Program.OldStartupOn());
        }

        static Choices Decide(bool keep, bool hasFfmpeg, bool hasIcon, bool startsWithWindows) =>
            new Choices { Video = !keep || hasFfmpeg, Desktop = !keep || hasIcon, Startup = startsWithWindows };

        /// <summary>Quiet mode: the current choices, with any switch on the command line winning.</summary>
        public static Choices FromArgs(string[] args) => Apply(args, Current(false));

        static Choices Apply(string[] args, Choices c)
        {
            bool Pick(string on, string off, bool now) => !args.Contains(off) && (args.Contains(on) || now);
            c.Video = Pick("--video", "--screenshots-only", c.Video);
            c.Desktop = Pick("--desktop", "--no-desktop", c.Desktop);
            c.Startup = Pick("--startup", "--no-startup", c.Startup);
            return c;
        }
    }

    /// <summary>What this PC already has, and what each feature level needs.</summary>
    static class Detect
    {
        public static string ExistingFfmpeg(string installDir)
        {
            var candidates = new[] { Path.Combine(installDir ?? "", "ffmpeg.exe") }.ToList();
            // Real winget package folder first (it has the LICENSE beside it), then anything on PATH.
            var pk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(pk))
                foreach (var d in Directory.GetDirectories(pk, "Gyan.FFmpeg*"))
                    candidates.AddRange(Directory.GetFiles(d, "ffmpeg.exe", SearchOption.AllDirectories));
            var path = (Environment.GetEnvironmentVariable("PATH") ?? "") + ";" + (Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "");
            foreach (var d in path.Split(';').Where(x => x.Trim().Length > 0))
                try { candidates.Add(Path.Combine(d.Trim().Trim('"'), "ffmpeg.exe")); } catch { }
            return candidates.FirstOrDefault(File.Exists);
        }

        /// <summary>(description, has a hardware encoder, has hardware AV1)</summary>
        public static (string Text, bool Encoder, bool Av1) Gpu()
        {
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                    foreach (ManagementObject o in q.Get())
                    {
                        string n = (o["Name"] as string ?? "").Trim();
                        string u = n.ToUpperInvariant();
                        if (u.Contains("NVIDIA"))
                        {
                            bool av1 = System.Text.RegularExpressions.Regex.IsMatch(u, @"RTX\s*(40|50)\d\d|RTX\s*(PRO|[456]000)\s*ADA|BLACKWELL");
                            return ($"{n}: NVENC (H.264, HEVC{(av1 ? ", AV1" : "")})", true, av1);
                        }
                        if (u.Contains("RADEON") || u.Contains("AMD"))
                        {
                            bool av1 = System.Text.RegularExpressions.Regex.IsMatch(u, @"RX\s*[79]\d\d\d");
                            return ($"{n}: AMF (H.264, HEVC{(av1 ? ", AV1" : "")})", true, av1);
                        }
                        if (u.Contains("INTEL") && !u.Contains("BASIC"))
                        {
                            bool av1 = u.Contains("ARC");
                            return ($"{n}: Quick Sync (H.264, HEVC{(av1 ? ", AV1" : "")})", true, av1);
                        }
                    }
            }
            catch { }
            return (L.T("No hardware video encoder found: video will use the CPU"), false, false);
        }
    }

    sealed class SetupForm : Form
    {
        const string FfmpegZip = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";

        readonly bool modify;
        readonly CheckBox fCore, fVideo, fReplay, dNet, dFfmpeg, oDesktop, oStartup, oLaunch;
        readonly Label lFfmpeg, lGpu, done, status;
        readonly TextBox folder;
        readonly ProgressBar bar;
        readonly Button go, cancel;
        string existingFfmpeg;
        readonly (string Text, bool Encoder, bool Av1) gpu;

        public SetupForm(bool modify)
        {
            this.modify = modify;
            Text = L.T(modify ? "Grim's Ghost: add or remove features" : "Install Grim's Ghost");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            string installed = Program.InstalledDir();
            string defaultDir = installed ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Program.AppName);
            existingFfmpeg = Detect.ExistingFfmpeg(installed) ?? Detect.ExistingFfmpeg(Program.OldInstallDir());
            gpu = Detect.Gpu();
            var now = Choices.Current(modify);

            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(Px(16), Px(10), Px(16), Px(14)) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(t);
            int row = 0;
            void Add(Control c, int col = 0, int span = 2) { c.Anchor = AnchorStyles.Left; t.Controls.Add(c, col, row); t.SetColumnSpan(c, span); if (col + span >= 2) row++; }
            Label H(string s) => new Label { Text = L.T(s), AutoSize = true, Font = new Font(Font.FontFamily, Font.Size + 1.5f, FontStyle.Bold), ForeColor = Color.FromArgb(200, 40, 40), Margin = new Padding(0, Px(row == 0 ? 0 : 12), 0, Px(4)) };
            Label N(string s) => new Label { Text = L.Wrap(L.T(s), Font, Px(640)), AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(Px(26), 0, 0, Px(4)) };
            CheckBox C(string s, bool on) => new CheckBox { Text = L.Wrap(L.T(s), Font, Px(640)), Checked = on, AutoSize = true, Margin = new Padding(Px(6), Px(3), Px(3), Px(1)) };

            Add(H("Features"));
            fCore = C("Screenshots + browser editor", true); fCore.Enabled = false; Add(fCore);
            Add(N("Always included. Nothing extra to download."));
            fVideo = C("Video recording", now.Video); Add(fVideo);
            Add(N("Record any area with sound. Needs ffmpeg."));
            fReplay = C("Instant replay (save the last few seconds)", now.Video); Add(fReplay);
            Add(N("Light background buffer like ShadowPlay. Needs ffmpeg + a GPU video encoder."));

            Add(H("Dependencies  (ticked automatically for the features you pick)"));
            dNet = C(".NET Framework 4.7.2+", true); dNet.Enabled = false; Add(dNet);
            Add(N("Already on this PC ✓"));
            dFfmpeg = C("ffmpeg (video engine)", false); Add(dFfmpeg);
            lFfmpeg = N(""); Add(lFfmpeg);
            var dGpu = C("GPU video encoder", gpu.Encoder); dGpu.Enabled = false; Add(dGpu);
            lGpu = N(gpu.Text); Add(lGpu);

            Add(H("Options"));
            folder = new TextBox { Text = defaultDir, Width = Px(360), Enabled = !modify };
            var browse = new Button { Text = L.T("Browse…"), AutoSize = true, Enabled = !modify };
            browse.Click += (a, b) => { using (var d = new FolderBrowserDialog { SelectedPath = folder.Text }) if (d.ShowDialog(this) == DialogResult.OK) folder.Text = Path.Combine(d.SelectedPath, Program.AppName); };
            var fl = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(Px(6), Px(3), 0, Px(3)) };
            fl.Controls.Add(folder); fl.Controls.Add(browse);
            Add(fl);
            oDesktop = C("Desktop shortcut (one-click launcher)", now.Desktop); Add(oDesktop);
            oStartup = C("Start with Windows", now.Startup); Add(oStartup);
            oLaunch = C("Launch Grim's Ghost when done", true); Add(oLaunch);

            bar = new ProgressBar { Width = Px(440), Height = Px(14), Visible = false, Margin = new Padding(Px(6), Px(12), 0, 0) };
            Add(bar);
            done = new Label { Text = L.T("All done! You can close this window now."), AutoSize = true, Visible = false, Font = new Font(Font.FontFamily, Font.Size + 1.5f, FontStyle.Bold), Margin = new Padding(Px(6), Px(8), 0, 0), MaximumSize = new Size(Px(460), 0) };
            Add(done);
            status = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(Px(6), Px(4), 0, 0), MaximumSize = new Size(Px(460), 0) };
            Add(status);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, Px(12), 0, 0) };
            go = new Button { Text = L.T(modify ? "Apply" : "Install"), AutoSize = true, MinimumSize = new Size(Px(96), 0) };
            cancel = new Button { Text = L.T("Cancel"), AutoSize = true, MinimumSize = new Size(Px(96), 0) };
            cancel.Click += (a, b) => Close();
            go.Click += async (a, b) => await RunInstall();
            buttons.Controls.Add(cancel); buttons.Controls.Add(go);
            Add(buttons);
            AcceptButton = go;

            fVideo.CheckedChanged += (a, b) => Sync();
            fReplay.CheckedChanged += (a, b) => Sync();
            if (!Environment.Is64BitOperatingSystem)   // ffmpeg only comes in 64-bit
            {
                fVideo.Checked = fReplay.Checked = fVideo.Enabled = fReplay.Enabled = false;
                Sync();
                dFfmpeg.Enabled = false;
                lFfmpeg.Text = L.T("Video needs 64-bit Windows. Screenshots work as normal.");
            }
            else Sync();

            // Taller than a small or heavily scaled screen: scroll, so Install stays in reach.
            Load += (o, e) =>
            {
                var room = Screen.FromControl(this).WorkingArea;
                if (Height <= room.Height) return;
                AutoSize = false; AutoScroll = true;
                Size = new Size(Math.Min(Width + SystemInformation.VerticalScrollBarWidth, room.Width), room.Height);
                Top = room.Top;
            };
        }

        int Px(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        bool NeedsFfmpeg => fVideo.Checked || fReplay.Checked;

        /// <summary>Required dependencies get ticked and locked; unneeded ones become optional.</summary>
        void Sync()
        {
            if (NeedsFfmpeg) { dFfmpeg.Checked = true; dFfmpeg.Enabled = false; }
            else { dFfmpeg.Enabled = true; dFfmpeg.Checked = false; }
            string src = L.T(existingFfmpeg != null ? "already on this PC, will be copied (no download)" : "≈110 MB download from gyan.dev, checksum-verified");
            lFfmpeg.Text = (NeedsFfmpeg ? L.F("Required by the features above: {0}", src) : L.F("Optional: {0}", src));
            lGpu.Text = gpu.Text + (fReplay.Checked && !gpu.Encoder ? "\n" + L.T("Instant replay will work but is heavier without one.") : "");
        }

        void Status(string s, int pct = -1)
        {
            if (!IsHandleCreated) return; // quiet mode
            if (InvokeRequired) { BeginInvoke(new Action(() => Status(s, pct))); return; }
            status.Text = s;
            if (pct >= 0) { bar.Style = ProgressBarStyle.Continuous; bar.Value = Math.Min(100, pct); }
            else bar.Style = ProgressBarStyle.Marquee;
        }

        /// <summary>Says plainly that nothing is left to do, with Close as the only button.</summary>
        void Finished()
        {
            Status(L.T("Grim's Ghost is installed: search \"Ghost\" in the Start menu any time."), 100);
            done.Visible = true;
            go.Visible = false;
            cancel.Text = L.T("Close"); cancel.Enabled = true; AcceptButton = cancel;
            cancel.Focus();
        }

        async Task RunInstall()
        {
            go.Enabled = cancel.Enabled = false;
            foreach (Control c in new Control[] { fVideo, fReplay, dFfmpeg, oDesktop, oStartup, oLaunch, folder }) c.Enabled = false;
            bar.Visible = true;
            string dir = folder.Text.Trim();
            bool wantFfmpeg = dFfmpeg.Checked, desktop = oDesktop.Checked, startup = oStartup.Checked, launch = oLaunch.Checked;
            try
            {
                await Task.Run(() => Install(dir, wantFfmpeg, desktop, startup));
                if (launch) Process.Start(Path.Combine(dir, "GrimsGhost.exe"));
                Finished();
            }
            catch (Exception ex)
            {
                Status(L.F("Setup failed: {0}", ex.Message), 0);
                cancel.Text = L.T("Close"); cancel.Enabled = true;
            }
        }

        internal void Install(string dir, bool wantFfmpeg, bool desktop, bool startup)
        {
            wantFfmpeg &= Environment.Is64BitOperatingSystem;
            Status(L.T("Closing Grim's Ghost if it's running…"));
            bool upgrading = Program.OldInstallDir() != null;
            Program.StopApp();
            Directory.CreateDirectory(dir);

            Status(L.T("Installing the app…"));
            string exe = Path.Combine(dir, "GrimsGhost.exe");
            using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.GrimsGhost.exe"))
            using (var f = File.Create(exe)) res.CopyTo(f);
            string setupCopy = Path.Combine(dir, "Setup.exe");
            if (!string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(setupCopy), StringComparison.OrdinalIgnoreCase))
                File.Copy(Application.ExecutablePath, setupCopy, true);

            string ffTarget = Path.Combine(dir, "ffmpeg.exe");
            if (wantFfmpeg && !File.Exists(ffTarget))
            {
                if (existingFfmpeg != null && File.Exists(existingFfmpeg))
                {
                    Status(L.T("Copying ffmpeg from this PC…"));
                    File.Copy(existingFfmpeg, ffTarget, true);
                    var lic = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(existingFfmpeg)) ?? "", "LICENSE");
                    if (File.Exists(lic)) File.Copy(lic, Path.Combine(dir, "ffmpeg-LICENSE.txt"), true);
                }
                else DownloadFfmpeg(dir);
            }
            else if (!wantFfmpeg)
            {
                foreach (var f in new[] { "ffmpeg.exe", "ffmpeg-LICENSE.txt" })
                    try { File.Delete(Path.Combine(dir, f)); } catch { }
            }

            if (upgrading) { Status(L.T("Removing the old Grim's Gyzer install…")); Program.RemoveOldVersion(); }
            Status(L.T("Adding shortcuts…"));
            Program.Shortcut(Program.StartMenuLink, exe);
            if (desktop) Program.Shortcut(Program.DesktopLink, exe);
            else if (File.Exists(Program.DesktopLink)) File.Delete(Program.DesktopLink);

            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (startup) k.SetValue("GrimsGhost", "\"" + exe + "\" --startup");
                else k.DeleteValue("GrimsGhost", false);
            }

            long kb = Directory.GetFiles(dir).Sum(f => new FileInfo(f).Length) / 1024;
            using (var k = Registry.CurrentUser.CreateSubKey(Program.UninstallKey))
            {
                k.SetValue("DisplayName", Program.AppName);
                k.SetValue("DisplayVersion", Application.ProductVersion);
                k.SetValue("Publisher", Program.AppName);
                k.SetValue("InstallLocation", dir);
                k.SetValue("DisplayIcon", exe);
                k.SetValue("UninstallString", "\"" + setupCopy + "\" --uninstall");
                k.SetValue("ModifyPath", "\"" + setupCopy + "\" --modify");
                k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        void DownloadFfmpeg(string dir)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            string tmp = Path.Combine(Path.GetTempPath(), "GrimsGhost-ffmpeg-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "GrimsGhostSetup";
                    Status(L.T("Checking the ffmpeg download…"));
                    string expected = wc.DownloadString(FfmpegZip + ".sha256").Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
                    if (expected.Length != 64) throw new Exception(L.T("couldn't read the ffmpeg checksum"));

                    // Plain streaming download: works on any thread (no event marshalling, so no deadlocks in --quiet mode).
                    var req = (HttpWebRequest)WebRequest.Create(FfmpegZip);
                    req.UserAgent = "GrimsGhostSetup";
                    req.AllowAutoRedirect = true;
                    using (var resp = req.GetResponse())
                    using (var net = resp.GetResponseStream())
                    using (var file = File.Create(tmp))
                    {
                        long total = resp.ContentLength, got = 0, lastShown = -1;
                        var buf = new byte[1 << 16];
                        int n;
                        while ((n = net.Read(buf, 0, buf.Length)) > 0)
                        {
                            file.Write(buf, 0, n);
                            got += n;
                            long mb = got / 1048576;
                            if (mb != lastShown)
                            {
                                lastShown = mb;
                                Status(L.F("Downloading ffmpeg… {0} of {1} MB", mb, Math.Max(1, total / 1048576)), total > 0 ? (int)(got * 100 / total) : -1);
                            }
                        }
                        if (total > 0 && got != total) throw new Exception(L.T("ffmpeg download was interrupted"));
                    }

                    Status(L.T("Verifying ffmpeg…"));
                    string actual;
                    using (var sha = SHA256.Create()) using (var f = File.OpenRead(tmp))
                        actual = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                    if (actual != expected) throw new Exception(L.T("the ffmpeg download didn't match its checksum, so it wasn't installed"));
                }

                Status(L.T("Unpacking ffmpeg…"));
                using (var zip = ZipFile.OpenRead(tmp))
                {
                    var ff = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                             ?? throw new Exception(L.T("ffmpeg.exe wasn't in the download"));
                    ff.ExtractToFile(Path.Combine(dir, "ffmpeg.exe"), true);
                    zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/LICENSE", StringComparison.OrdinalIgnoreCase))
                       ?.ExtractToFile(Path.Combine(dir, "ffmpeg-LICENSE.txt"), true);
                }
            }
            finally { try { File.Delete(tmp); } catch { } }
        }
    }

    static class Uninstaller
    {
        public static void Run()
        {
            string dir = Program.InstalledDir() ?? AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (MessageBox.Show(L.T("Remove Grim's Ghost from this PC?") + "\n\n" + L.T("Your screenshots and recordings are kept."),
                    L.T("Uninstall Grim's Ghost"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            Program.StopApp();
            foreach (var l in new[] { Program.StartMenuLink, Program.DesktopLink }) try { File.Delete(l); } catch { }
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) k?.DeleteValue("GrimsGhost", false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(Program.UninstallKey, false); } catch { }
            try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GrimsGhost"), true); } catch { }

            // Remove the install folder once this process (which lives in it) has exited.
            if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, "GrimsGhost.exe")))
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{dir}\"")
                { CreateNoWindow = true, UseShellExecute = false });
            MessageBox.Show(L.T("Grim's Ghost was removed."), L.T("Uninstall Grim's Ghost"));
        }
    }
}
