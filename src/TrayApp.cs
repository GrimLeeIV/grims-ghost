using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GrimsGhost
{
    sealed class TrayApp : ApplicationContext
    {
        const int HotkeyShot = 1, HotkeyRec = 2, HotkeyReplay = 3, HotkeyText = 4, HotkeyFullShot = 5, HotkeyFullRec = 6;
        ToolStripMenuItem miText, miFullShot, miFullRec;

        enum RecState { Idle, Countdown, Starting, Recording, Stopping }

        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly ToolStripMenuItem miShot, miRec, miReplay, miOut, miSet, miClose;
        readonly HotkeyWindow hotkeys;
        readonly Control ui;
        readonly Icon iconIdle, iconRec, iconReplay;
        ReplayBuffer replay;
        bool replaySaving;
        bool replayStuck;                 // instant replay is on but no new video is arriving
        DateTime replayStuckSinceUtc, replayWarnedUtc = DateTime.MinValue;
        readonly Timer replayHealth = new Timer { Interval = 5000 };
        Settings s;

        bool selecting, settingsOpen;
        SelectionOverlay activeOverlay;

        RecState rec = RecState.Idle;
        RecordFrame frame;
        Recorder recorder;
        Timer countdownTimer;
        int countdownLeft;
        Rectangle recRegion;
        string recFfmpeg;

        public TrayApp(System.Threading.EventWaitHandle showMenuSignal, bool silentStart)
        {
            s = Settings.Load();
            L.Use(s.Language);
            ApplySoundSettings();
            ui = new Control();
            _ = ui.Handle; // create handle for BeginInvoke

            iconIdle = IconFactory.Make(false);
            iconRec = IconFactory.Make(true);
            iconReplay = IconFactory.Make(false, true);

            miShot = new ToolStripMenuItem("", null, (a, b) => Later(() => CaptureImage()));
            miRec = new ToolStripMenuItem("", null, (a, b) => Later(() => ToggleRecord()));
            miFullShot = new ToolStripMenuItem("", null, (a, b) => Later(() => CaptureImage(true)));
            miFullRec = new ToolStripMenuItem("", null, (a, b) => Later(() => ToggleRecord(true)));
            miReplay = new ToolStripMenuItem("", null, (a, b) => SetReplay(replay == null, true));
            miText = new ToolStripMenuItem("", null, (a, b) => Later(CaptureText));
            miOut = new ToolStripMenuItem("", null, (a, b) => OpenOutput());
            miSet = new ToolStripMenuItem("", null, (a, b) => OpenSettings());
            miClose = new ToolStripMenuItem("", null, (a, b) => Quit());
            menu = new ContextMenuStrip { ShowImageMargin = false };
            menu.Items.AddRange(new ToolStripItem[] { miShot, miFullShot, miText, miRec, miFullRec, miReplay, new ToolStripSeparator(), miOut, miSet, new ToolStripSeparator(), miClose });

            tray = new NotifyIcon { Icon = iconIdle, Text = "Grim's Ghost", ContextMenuStrip = menu, Visible = true };
            tray.MouseUp += (a, e) => { if (e.Button == MouseButtons.Left) Shell.ShowTrayMenu(tray); };

            ApplyLanguage();

            hotkeys = new HotkeyWindow();
            hotkeys.Pressed += id =>
            {
                if (activeOverlay != null) { activeOverlay.Cancel(); return; } // same hotkey again = cancel selection
                if (id == HotkeyShot) CaptureImage();
                else if (id == HotkeyRec) ToggleRecord();
                else if (id == HotkeyReplay) SaveReplay();
                else if (id == HotkeyText) CaptureText();
                else if (id == HotkeyFullShot) CaptureImage(true);
                else if (id == HotkeyFullRec) ToggleRecord(true);
            };
            ApplyHotkeys();
            if (s.ReplayEnabled) SetReplay(true, false);
            replayHealth.Tick += (a, b) => CheckReplayHealth();
            replayHealth.Start();

            // Launching the app again (desktop / Start menu) while it's running pops this menu.
            System.Threading.ThreadPool.RegisterWaitForSingleObject(showMenuSignal,
                (st, timedOut) => OnUi(() => Shell.ShowTrayMenu(tray)), null, -1, false);

            Shell.EnsureShortcuts(s);
            if (!silentStart)
                Balloon(L.T("Grim's Ghost is running"),
                    L.F("{0} screenshot  ·  {1} record.  Click the tray icon for the menu.", Hotkey.Format(s.CaptureHotkey, "+"), Hotkey.Format(s.RecordHotkey, "+")),
                    ToolTipIcon.None);
            ScreenGrab.TrimMemory();
        }

        // ------------------------------------------------------------------ plumbing

        /// <summary>Run after the tray menu has faded so it isn't in the frozen frame.</summary>
        void Later(Action a)
        {
            var t = new Timer { Interval = 250 };
            t.Tick += (x, y) => { t.Stop(); t.Dispose(); a(); };
            t.Start();
        }

        void OnUi(Action a)
        {
            try { ui.BeginInvoke(a); } catch { }
        }

        /// <summary>Menu wording in the current language (also after switching it in Settings).</summary>
        void ApplyLanguage()
        {
            miShot.Text = L.T("Capture image");
            miFullShot.Text = L.T("Capture whole screen");
            miFullRec.Text = L.T("Record whole screen");
            miReplay.Text = L.T("Instant replay");
            miText.Text = L.T("Capture text");
            miOut.Text = L.T("Output folders");
            miSet.Text = L.T("Settings");
            miClose.Text = L.T("Close");
            UpdateTray();
        }

        /// <summary>Windows refuses (throws) tray tooltips of 64 characters or more.</summary>
        void SetTip(string t) => tray.Text = t.Length > 63 ? t.Substring(0, 62) + "…" : t;

        void ApplyHotkeys()
        {
            hotkeys.UnregisterAll();
            var failed = new System.Collections.Generic.List<string>();
            if (!hotkeys.Register(HotkeyShot, s.CaptureHotkey)) failed.Add(Hotkey.Format(s.CaptureHotkey));
            if (!hotkeys.Register(HotkeyRec, s.RecordHotkey)) failed.Add(Hotkey.Format(s.RecordHotkey));
            if (!hotkeys.Register(HotkeyReplay, s.ReplayHotkey)) failed.Add(Hotkey.Format(s.ReplayHotkey));
            if (!hotkeys.Register(HotkeyText, s.TextHotkey)) failed.Add(Hotkey.Format(s.TextHotkey));
            void Extra(int id, Keys key, ToolStripMenuItem item)
            {
                bool on = s.SplitHotkeys && key != Keys.None;
                item.Visible = on;
                item.ShortcutKeyDisplayString = Hotkey.Format(key, "+");
                if (on && !hotkeys.Register(id, key)) failed.Add(Hotkey.Format(key));
            }
            Extra(HotkeyFullShot, s.FullShotHotkey, miFullShot);
            Extra(HotkeyFullRec, s.FullRecordHotkey, miFullRec);
            miText.ShortcutKeyDisplayString = Hotkey.Format(s.TextHotkey, "+");
            miShot.ShortcutKeyDisplayString = Hotkey.Format(s.CaptureHotkey, "+");
            miRec.ShortcutKeyDisplayString = Hotkey.Format(s.RecordHotkey, "+");
            miReplay.ShortcutKeyDisplayString = L.F("save: {0}", Hotkey.Format(s.ReplayHotkey, "+"));
            if (failed.Count > 0)
                Balloon(L.T("Hotkey already in use"), L.F("{0} is taken by another app. Pick a different one in Settings.", string.Join(", ", failed)), ToolTipIcon.Warning);
        }

        void Balloon(string title, string text, ToolTipIcon icon)
        {
            if (text.Length > 250) text = text.Substring(0, 247) + "…";
            tray.ShowBalloonTip(5000, title, text, icon);
        }

        void Fail(string what, Exception ex)
        {
            Log.Write(what + ": " + ex);
            Balloon(what, ex.Message, ToolTipIcon.Error);
        }

        // ------------------------------------------------------------------ screenshots

        /// <summary><paramref name="whole"/>: the separate whole-screen hotkey. With separate hotkeys on, the main one always selects.</summary>
        void CaptureImage(bool whole = false)
        {
            if (selecting) return;
            var now = DateTime.Now;
            try
            {
                if (whole || (!s.SplitHotkeys && s.ScreenshotMode == ShotMode.FullScreen)) { FullScreenShot(now); return; }

                Bitmap img = null;
                var rect = SelectRegion("SCREENSHOT", (r, still) => img = Pixels(r, still), freezable: true);
                if (rect == null || img == null) { ScreenGrab.TrimMemory(); return; }
                SoundFx.Play(SoundFx.Kind.Shutter);
                s.LastRegion = rect.Value;
                s.Save();
                SaveImage(img, Output.ImagePath(s, DateTime.Now, ""), s.CopyToClipboard);
            }
            catch (Exception ex) { Fail(L.T("Screenshot failed"), ex); }
        }

        void FullScreenShot(DateTime now)
        {
            switch (s.FullScreenMode)
            {
                case FullMode.AllDisplays:
                    SaveImage(ScreenGrab.Grab(SystemInformation.VirtualScreen), Output.ImagePath(s, now, ""), s.CopyToClipboard);
                    break;
                case FullMode.EachDisplay:
                    int n = 1;
                    var screens = Screen.AllScreens.OrderBy(x => x.Bounds.X).ThenBy(x => x.Bounds.Y).ToList();
                    var shots = screens.Select(x => ScreenGrab.Grab(x.Bounds)).ToList(); // grab all first, same instant
                    foreach (var b in shots)
                        SaveImage(b, Output.ImagePath(s, now, $" (Display {n++})"), false, openInBrowser: n == 2);
                    break;
                case FullMode.FocusedDisplay:
                    SaveImage(ScreenGrab.Grab(FocusedScreen().Bounds), Output.ImagePath(s, now, ""), s.CopyToClipboard);
                    break;
            }
            SoundFx.Play(SoundFx.Kind.Shutter);
        }

        /// <summary>The display the user is working in.</summary>
        static Screen FocusedScreen()
        {
            var fg = Native.GetForegroundWindow();
            return fg != IntPtr.Zero ? Screen.FromHandle(fg) : Screen.FromPoint(Cursor.Position);
        }

        // ------------------------------------------------------------------ capture text (OCR straight to clipboard)

        void CaptureText()
        {
            if (selecting) return;
            Bitmap img = null;
            Rectangle? rect;
            try { rect = SelectRegion("TEXT", (r, still) => img = Pixels(r, still), freezable: true); }
            catch (Exception ex) { Fail(L.T("Text capture failed"), ex); return; }
            if (rect == null || img == null) { ScreenGrab.TrimMemory(); return; }
            SoundFx.Play(SoundFx.Kind.Shutter);
            s.LastRegion = rect.Value;
            s.Save();
            bool copy = s.TextToClipboard || !s.TextSaveFiles;   // with both off, still copy so the capture isn't lost
            bool save = s.TextSaveFiles;
            string pngPath = save ? Output.ImagePath(s, DateTime.Now, "") : null;

            Task.Run(() =>
            {
                string text = null, error = null;
                try
                {
                    text = Ocr.ReadBitmap(img);
                    if (save)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(pngPath));
                        img.Save(pngPath, ImageFormat.Png);
                        if (!string.IsNullOrWhiteSpace(text)) WriteText(Path.ChangeExtension(pngPath, ".txt"), text);
                    }
                }
                catch (Exception ex) { error = ex.Message; Log.Write("capture text: " + ex); }
                finally { img.Dispose(); ScreenGrab.TrimMemory(); }

                OnUi(() =>
                {
                    if (error != null) { Balloon(L.T("Couldn't read text"), error, ToolTipIcon.Warning); return; }
                    if (string.IsNullOrWhiteSpace(text)) { Balloon(L.T("No text found"), L.T("Try a slightly bigger area, or zoom in on small text first."), ToolTipIcon.Info); return; }
                    if (copy)
                    {
                        try { Clipboard.SetDataObject(text, true, 5, 60); }
                        catch (Exception ex) { Log.Write("clipboard: " + ex.Message); }
                    }
                    SoundFx.Play(SoundFx.Kind.RecordStop);   // "got it"
                    Log.Write($"capture text: {text.Split('\n').Length} lines" + (save ? " -> " + pngPath : ""));
                });
            });
        }

        static void WriteText(string path, string text) => File.WriteAllText(path, text, new System.Text.UTF8Encoding(false));

        void SaveImage(Bitmap img, string path, bool clipboard, bool openInBrowser = true)
        {
            bool open = openInBrowser && s.OpenInBrowser;
            bool withText = s.ShotSaveText;
            if (clipboard)
            {
                try { Clipboard.SetDataObject(img, true, 5, 60); }
                catch (Exception ex) { Log.Write("clipboard: " + ex.Message); }
            }
            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    img.Save(path, ImageFormat.Png);
                    if (open) Shell.OpenInBrowser(path);
                    if (withText)   // a .txt beside the screenshot makes it findable with Windows search
                    {
                        try
                        {
                            var text = Ocr.ReadBitmap(img);
                            if (!string.IsNullOrWhiteSpace(text)) WriteText(Path.ChangeExtension(path, ".txt"), text);
                        }
                        catch (Exception ex) { Log.Write("screenshot text: " + ex.Message); }
                    }
                }
                catch (Exception ex) { OnUi(() => Fail(L.T("Could not save screenshot"), ex)); }
                finally
                {
                    img.Dispose();
                    ScreenGrab.TrimMemory();
                }
            });
        }

        /// <summary>
        /// Area selection. Focus never leaves the app the user is in. <paramref name="whileHidden"/> runs right
        /// after the overlay has left the screen, with the still it was made on if the screen was frozen.
        /// With <paramref name="freezable"/> and "Freeze the screen" on, the whole desktop is grabbed first thing,
        /// before any click can close a pop-up menu or tooltip, and the selection is made on that still.
        /// </summary>
        Rectangle? SelectRegion(string mode, Action<Rectangle, Bitmap> whileHidden = null, bool freezable = false)
        {
            selecting = true;
            var vs = SystemInformation.VirtualScreen;
            Bitmap still = null;
            try
            {
                if (freezable && s.FreezeScreen) still = ScreenGrab.Grab(vs);
                using (var ov = new SelectionOverlay(vs, s.LastRegion, mode, WindowList.Collect(), still, canFreeze: freezable))
                {
                    still = null;   // the overlay owns it now
                    activeOverlay = ov;
                    var result = ov.Run();
                    activeOverlay = null;
                    ov.HideAll();
                    using (var used = ov.TakeFrozen())
                        if (result != null) whileHidden?.Invoke(result.Value, used);
                    return result;
                }
            }
            finally { still?.Dispose(); activeOverlay = null; selecting = false; }
        }

        /// <summary>The pixels of an area: cut from the still if the screen was frozen, otherwise grabbed live now.</summary>
        static Bitmap Pixels(Rectangle r, Bitmap still)
        {
            if (still == null) return ScreenGrab.Grab(r);
            var vs = SystemInformation.VirtualScreen;
            return ScreenGrab.Crop(still, new Rectangle(r.X - vs.X, r.Y - vs.Y, r.Width, r.Height));
        }

        // ------------------------------------------------------------------ video

        /// <summary>Starts a recording, or stops the running one (either hotkey stops it). <paramref name="whole"/> records
        /// the display being worked in without asking for an area.</summary>
        void ToggleRecord(bool whole = false)
        {
            switch (rec)
            {
                case RecState.Countdown: EndRecording(); return;
                case RecState.Starting:
                case RecState.Recording:
                    rec = RecState.Stopping;
                    frame?.SetStopping();
                    recorder?.Stop();
                    UpdateTray();
                    return;
                case RecState.Stopping: return;
            }
            if (selecting) return;

            recFfmpeg = Ffmpeg.Find(s.FfmpegPath);
            if (recFfmpeg == null)
            {
                Balloon(L.T("ffmpeg.exe not found"), L.T("Video recording needs ffmpeg. Put ffmpeg.exe next to GrimsGhost.exe, or set its path in Settings."), ToolTipIcon.Warning);
                return;
            }

            Rectangle? rect;
            try { rect = whole ? FocusedScreen().Bounds : SelectRegion("RECORD"); }
            catch (Exception ex) { Fail(L.T("Selection failed"), ex); return; }
            ScreenGrab.TrimMemory();
            if (rect == null) return;

            var r = rect.Value;
            r.Width &= ~1; r.Height &= ~1; // encoders need even sizes
            if (r.Width < 16 || r.Height < 16) return;
            if (!whole) { s.LastRegion = rect.Value; s.Save(); }
            recRegion = r;

            frame = new RecordFrame(r, Hotkey.Format(whole && s.FullRecordHotkey != Keys.None ? s.FullRecordHotkey : s.RecordHotkey, "+"));
            frame.Show();

            if (s.CountdownSeconds > 0)
            {
                rec = RecState.Countdown;
                countdownLeft = s.CountdownSeconds;
                frame.SetCountdown(countdownLeft);
                countdownTimer = new Timer { Interval = 1000 };
                countdownTimer.Tick += (a, b) =>
                {
                    if (--countdownLeft > 0) { frame?.SetCountdown(countdownLeft); return; }
                    countdownTimer.Stop();
                    BeginRecording();
                };
                countdownTimer.Start();
            }
            else BeginRecording();
            UpdateTray();
        }

        void BeginRecording()
        {
            rec = RecState.Starting;
            frame?.SetStarting();
            UpdateTray();
            SoundFx.Play(SoundFx.Kind.RecordStart);

            var rcd = new Recorder(new Recorder.Options
            {
                Ffmpeg = recFfmpeg,
                Region = recRegion,
                Quality = s.Video.Clone(),
                MaxSeconds = s.MaxRecordSeconds,
                Audio = s.ActiveAudio(), SplitAudio = s.SplitAudio,
                OutputPath = Output.VideoPath(s, DateTime.Now),
            });
            recorder = rcd;
            rcd.Finished += (path, problem) => OnUi(() =>
            {
                if (recorder != rcd) return;
                EndRecording();
                if (path != null) SoundFx.Play(SoundFx.Kind.RecordStop);
                if (path != null && s.OpenInBrowser) Shell.OpenInBrowser(path);
                if (problem != null)
                    Balloon(path != null ? L.T("Recording saved, with a note") : L.T("Recording failed"), problem, path != null ? ToolTipIcon.Info : ToolTipIcon.Error);
            });

            Task.Run(() => rcd.Start()).ContinueWith(t => OnUi(() =>
            {
                if (recorder != rcd) return;
                if (t.Exception != null)
                {
                    var ex = t.Exception.GetBaseException();
                    Log.Write("record start: " + ex.Message);
                    EndRecording();
                    Balloon(L.T("Recording failed"), ex.Message, ToolTipIcon.Error);
                    return;
                }
                if (rec == RecState.Starting) { rec = RecState.Recording; frame?.SetRecording(); }
                UpdateTray();
            }));
        }

        void EndRecording()
        {
            countdownTimer?.Stop();
            countdownTimer?.Dispose();
            countdownTimer = null;
            recorder = null;
            rec = RecState.Idle;
            if (frame != null) { frame.Close(); frame.Dispose(); frame = null; }
            UpdateTray();
            ScreenGrab.TrimMemory();
        }

        void UpdateTray()
        {
            bool live = rec == RecState.Starting || rec == RecState.Recording || rec == RecState.Stopping;
            tray.Icon = live ? iconRec : replay != null ? iconReplay : iconIdle;
            SetTip(live ? L.T("Grim's Ghost — recording")
                      : replay != null && replayStuck ? L.T("Grim's Ghost — instant replay paused, retrying…")
                      : replay != null ? L.T("Grim's Ghost — instant replay on") : "Grim's Ghost");
            miRec.Text = rec == RecState.Idle ? L.T("Record video") : rec == RecState.Countdown ? L.T("Cancel countdown") : L.T("Stop recording");
            miFullRec.Enabled = rec == RecState.Idle;
            miReplay.Checked = replay != null;
        }

        // ------------------------------------------------------------------ instant replay

        void SetReplay(bool on, bool userAction)
        {
            if (!on)
            {
                var r = replay; replay = null;
                if (r != null) System.Threading.Tasks.Task.Run(() => r.Dispose());
            }
            else if (replay == null)
            {
                var ff = Ffmpeg.Find(s.FfmpegPath);
                if (ff == null)
                {
                    Balloon(L.T("Instant replay needs ffmpeg"), L.T("Add it with Settings → Output & general → Add or remove features."), ToolTipIcon.Warning);
                    on = false;
                }
                else
                {
                    replay = new ReplayBuffer(new ReplayBuffer.Options
                    {
                        Ffmpeg = ff,
                        Quality = s.Video.Clone(),
                        Seconds = Math.Max(5, s.ReplaySeconds),
                        Display = s.ReplayDisplay,
                        Audio = s.ActiveAudio(), SplitAudio = s.SplitAudio,
                    });
                    var r = replay;
                    System.Threading.Tasks.Task.Run(() => r.Start());
                }
            }
            if (userAction && s.ReplayEnabled != on) { s.ReplayEnabled = on; s.Save(); }
            UpdateTray();
        }

        void ApplySoundSettings() { SoundFx.Enabled = s.PlaySounds; SoundFx.Volume = s.SoundVolume; AudioMix.Mic = s.MicCleanup; }

        /// <summary>
        /// Instant replay can lose the screen (some games block capture, a maxed-out GPU, driver resets…) and
        /// recovers by itself. The tray tooltip says "paused" while no new video is arriving. A notification only
        /// comes for a real outage (still paused after a minute), at most once an hour, so short hiccups under
        /// heavy load don't nag. Saves themselves never hand out old footage either way.
        /// </summary>
        void CheckReplayHealth()
        {
            var r = replay;
            var now = DateTime.UtcNow;
            bool stuck = r != null && !replaySaving && now - r.StartedUtc > TimeSpan.FromSeconds(20) && !r.IsRecording;
            if (stuck != replayStuck)
            {
                replayStuck = stuck;
                if (stuck) { replayStuckSinceUtc = now; Log.Write("replay health: no new video, " + (r.Problem ?? "waiting / restarting")); }
                else if (r != null) Log.Write($"replay health: recording again after {(int)(now - replayStuckSinceUtc).TotalSeconds} s");
                if (!replaySaving) UpdateTray();
            }
            if (stuck && rec == RecState.Idle && now - replayStuckSinceUtc > TimeSpan.FromMinutes(1)
                && now - replayWarnedUtc > TimeSpan.FromHours(1))
            {
                replayWarnedUtc = now;
                Balloon(L.T("Instant replay paused"), L.T("It hasn't had new video for a minute and keeps retrying by itself. Some games block screen capture while they run."), ToolTipIcon.Warning);
            }
        }

        void SaveReplay()
        {
            var r = replay;
            if (r == null)
            {
                Balloon(L.T("Instant replay is off"), L.F("Turn it on from the tray menu, then this hotkey saves the last {0} seconds.", s.ReplaySeconds), ToolTipIcon.Info);
                return;
            }
            if (replaySaving)
            {
                Log.Write("replay save ignored: the previous save is still running");
                Balloon(L.T("Still saving the last replay"), L.T("You'll hear the chime when it's done."), ToolTipIcon.Info);
                return;
            }
            replaySaving = true;
            SoundFx.Play(SoundFx.Kind.RecordStart);          // "got it"
            tray.Icon = iconRec;
            SetTip(L.T("Grim's Ghost — saving replay…"));
            string path = Output.VideoPath(s, DateTime.Now).Replace("Recording ", "Replay ");
            var started = DateTime.Now;

            // Quick saves stay silent apart from the chimes; long ones say what's happening.
            bool announced = false;
            var slow = new Timer { Interval = 2500 };
            slow.Tick += (a, b) =>
            {
                slow.Stop();
                if (!replaySaving) return;
                announced = true;
                Balloon(L.T("Saving replay…"), L.F("Writing the last {0} seconds. You'll hear a chime when it's ready.", s.ReplaySeconds), ToolTipIcon.None);
            };
            slow.Start();
            var tick = new Timer { Interval = 1000 };
            tick.Tick += (a, b) => { if (replaySaving) SetTip(L.T("Grim's Ghost — saving replay…") + $" {(int)(DateTime.Now - started).TotalSeconds} s"); };
            tick.Start();

            System.Threading.Tasks.Task.Run(() =>
            {
                string note = null, error = null;
                try { note = r.Save(path); }
                catch (Exception ex) { error = ex.Message; Log.Write("replay save: " + ex); }
                OnUi(() =>
                {
                    replaySaving = false;
                    slow.Stop(); slow.Dispose(); tick.Stop(); tick.Dispose();
                    UpdateTray();
                    if (error != null) Balloon(L.T("Couldn't save replay"), r.Problem ?? error, ToolTipIcon.Error);
                    else
                    {
                        SoundFx.Play(SoundFx.Kind.RecordStop);  // "saved"
                        if (note != null) Balloon(L.T("Replay saved, with a note"), note, ToolTipIcon.Info);
                        else if (announced) Balloon(L.T("Replay saved"), Path.GetFileName(path), ToolTipIcon.None);
                        if (s.OpenInBrowser) Shell.OpenInBrowser(path);
                    }
                });
            });
        }

        // ------------------------------------------------------------------ menu actions

        void OpenOutput()
        {
            try
            {
                Directory.CreateDirectory(s.ImageFolder);
                Directory.CreateDirectory(s.VideoFolder);
                string pi = Path.GetDirectoryName(s.ImageFolder.TrimEnd('\\', '/'));
                string pv = Path.GetDirectoryName(s.VideoFolder.TrimEnd('\\', '/'));
                if (pi != null && string.Equals(pi, pv, StringComparison.OrdinalIgnoreCase)) Explore(pi);
                else
                {
                    Explore(s.ImageFolder);
                    if (!string.Equals(s.ImageFolder, s.VideoFolder, StringComparison.OrdinalIgnoreCase)) Explore(s.VideoFolder);
                }
            }
            catch (Exception ex) { Fail(L.T("Could not open output folder"), ex); }
        }

        static void Explore(string dir) => Process.Start("explorer.exe", "\"" + dir + "\"");

        SettingsForm openSettings;
        void OpenSettings()
        {
            if (settingsOpen) { openSettings?.Activate(); return; }
            settingsOpen = true;
            // Hotkeys keep working while Settings is open; they only pause while a hotkey box has focus,
            // so the current combination can be typed into it.
            HotkeyBox.FocusChanged = typing => { if (typing) hotkeys.UnregisterAll(); else ApplyHotkeys(); };
            try
            {
                using (var f = new SettingsForm(s.Clone()))
                {
                    openSettings = f;
                    if (f.ShowDialog() == DialogResult.OK && f.Result != null)
                    {
                        var old = s;
                        s = f.Result;
                        s.Save();
                        s.ApplyStartup();
                        ApplySoundSettings();
                        if (old.Language != s.Language) { L.Use(s.Language); ApplyLanguage(); }
                        bool replayChanged = old.ReplayEnabled != s.ReplayEnabled || old.ReplaySeconds != s.ReplaySeconds
                            || old.ReplayDisplay != s.ReplayDisplay || old.Video.Describe() != s.Video.Describe()
                            || old.Video.Speed != s.Video.Speed || old.AudioSignature() != s.AudioSignature() || old.SplitAudio != s.SplitAudio
                            || old.FfmpegPath != s.FfmpegPath;
                        if (replayChanged)
                        {
                            SetReplay(false, false);
                            if (s.ReplayEnabled) SetReplay(true, false);
                        }
                    }
                }
            }
            finally
            {
                openSettings = null;
                settingsOpen = false;
                HotkeyBox.FocusChanged = null;
                ApplyHotkeys();
                ScreenGrab.TrimMemory();
            }
        }

        void Quit()
        {
            var r = recorder;
            if (r != null) { r.Stop(); r.WaitDone(20000); }
            replay?.Dispose();
            replay = null;
            countdownTimer?.Stop();
            frame?.Close();
            tray.Visible = false;
            tray.Dispose();
            hotkeys.Dispose();
            ExitThread();
        }
    }
}
