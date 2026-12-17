using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CondorPreFlight
{
    // A small always-on-top button in the bottom-right corner of the instrument panel
    // screen. Touching it slides the menu out to the left; touching it again tucks it away.
    // It also runs the lesson list (LessonScreen) and follows each lesson from start to finish.
    public class MainForm : Form
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private static readonly Color Back = Color.FromArgb(16, 24, 32);
        private static readonly Color Plain = Color.FromArgb(50, 62, 75);
        private static readonly Color Go = Color.FromArgb(40, 150, 90);
        private static readonly Color Warn = Color.FromArgb(190, 120, 20);
        private static readonly Color Stop = Color.FromArgb(185, 55, 50);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        private class Item
        {
            public string Label; public Color Color; public MethodInvoker Action;
            public Item(string label, Color color, MethodInvoker action) { Label = label; Color = color; Action = action; }
        }

        private Settings settings;
        private List<Item> items;                      // the row currently shown
        private List<Item> mainItems = new List<Item>();
        private List<Item> adminItems = new List<Item>();
        private Item autoItem, endItem;
        private DateTime restartArmed = DateTime.MinValue, endArmed = DateTime.MinValue;

        // Idle = the lesson list (or just the instruments). Menus = Condor is open without a
        // lesson, because an admin opened it or a lesson could not be started.
        private enum Sim { Idle, Starting, Flying, Menus, Ending }
        private Sim sim = Sim.Idle;
        private LessonScreen lessons = new LessonScreen();
        private Lesson current;            // the lesson being flown, or last started
        private bool currentWatch;
        private volatile bool cancelStart;
        private int overTicks;
        private Timer watchTimer = new Timer();
        private bool expanded;
        private bool screensOk;
        private string scaleNote = "";   // non-empty when the screens are at different scales
        private string statusText = "";
        private int S = 64, buttonW = 120, statusH;
        private Timer topTimer = new Timer();
        private Timer frontTimer = new Timer();
        private Dictionary<IntPtr, bool> fronted = new Dictionary<IntPtr, bool>();
        private DateTime frontStarted, frontLastNew;

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder s, int max);

        private const int WM_MOUSEACTIVATE = 0x0021, WM_POINTERUPDATE = 0x0245, WM_POINTERDOWN = 0x0246, WM_POINTERUP = 0x0247, WM_POINTERACTIVATE = 0x024B;
        private DateTime lastTap = DateTime.MinValue;
        private string lastCover = "";

        public MainForm()
        {
            settings = Settings.Load();
            Text = "Condor PreFlight";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Back;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            // Everyday row
            endItem = new Item("", Stop, delegate { EndPressed(); });
            mainItems.Add(endItem);
            mainItems.Add(new Item("Instruments\nonly", Plain, delegate { InstrumentsOnly(); }));
            mainItems.Add(new Item("Restart\nlesson", Plain, delegate { RestartLesson(); }));
            mainItems.Add(new Item("Calibrate\nscreens", Warn, delegate { Calibrate(); }));
            mainItems.Add(new Item("Admin", Plain, delegate { OpenAdmin(); }));
            // Admin row (behind the optional PIN)
            adminItems.Add(new Item("< Back", Plain, delegate { ShowRow(mainItems); }));
            adminItems.Add(new Item("Add / edit\nlessons", Go, delegate { EditLessons(); }));
            adminItems.Add(new Item("Open\nCondor", Plain, delegate { OpenCondor(); }));
            adminItems.Add(new Item("Screen\nlayout", Plain, delegate { EditLayout(); }));
            adminItems.Add(new Item("Undo screen\nchange", Plain, delegate { Undo(); }));
            autoItem = new Item("", Plain, delegate { ToggleAutoStart(); });
            adminItems.Add(autoItem);
            adminItems.Add(new Item("Screen\nreport", Plain, delegate { Report(); }));
            adminItems.Add(new Item("Set PIN", Plain, delegate { SetPin(); }));
            adminItems.Add(new Item("Settings\nfile", Plain, delegate { OpenSettings(); }));
            adminItems.Add(new Item("Exit", Plain, delegate { Close(); }));
            items = mainItems;

            MigrateAutoStart();
            UpdateAutoLabel();
            UpdateLabels();
            lessons.Chosen += delegate(Lesson l, bool watch) { StartLesson(l, watch); };
            lessons.Cancelled += delegate { if (sim == Sim.Starting) EndSim(null); };
            Place();

            // Other always-on-top windows (the instruments) can slip above us; climb back up.
            topTimer.Interval = 1000;
            topTimer.Tick += delegate { Raise(); CheckCovered(); };
            topTimer.Start();
            frontTimer.Interval = 500;
            frontTimer.Tick += delegate { FrontTick(); };
            watchTimer.Interval = 1000;
            watchTimer.Tick += delegate { WatchSim(); };
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            FormClosed += delegate { SystemEvents.DisplaySettingsChanged -= OnDisplayChanged; };
            Shown += delegate { Log.Write("Panel started"); StartWatchdog(); FirstRunPaths(); CheckScreens(true); Begin(); };
        }

        // Never take the keyboard away from Condor when touched, and stay out of Alt+Tab.
        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        private void Raise()
        {
            if (!IsHandleCreated) return;
            if (Visible) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            // The lesson screen goes directly underneath us, above everything else.
            if (Visible && lessons.Visible) SetWindowPos(lessons.Handle, Handle, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            // While one of our boxes (PIN pad, layout) is open the button is switched off,
            // so that box must never end up hidden behind Condor.
            Form[] open = new Form[Application.OpenForms.Count];
            ((System.Collections.ICollection)Application.OpenForms).CopyTo(open, 0);
            foreach (Form f in open)
                if (f != this && f.Modal && f.Visible && f.IsHandleCreated)
                    SetWindowPos(f.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002);
        }

        // Records in the log when something sits over the button or it is switched off,
        // which is what makes taps go unanswered.
        private void CheckCovered()
        {
            try
            {
                if (!IsHandleCreated || !Visible) return;
                string now = "";
                if (!IsWindowEnabled(Handle)) now = "button switched off because a box is open";
                else
                {
                    Rectangle ic = RectangleToScreen(IconRect());
                    POINT pt; pt.X = ic.X + ic.Width / 2; pt.Y = ic.Y + ic.Height / 2;
                    IntPtr h = WindowFromPoint(pt);
                    IntPtr root = h == IntPtr.Zero ? IntPtr.Zero : GetAncestor(h, 2);
                    if (root != Handle)
                    {
                        uint pid; GetWindowThreadProcessId(root, out pid);
                        string proc = "?";
                        try { proc = Process.GetProcessById((int)pid).ProcessName; } catch { }
                        System.Text.StringBuilder cls = new System.Text.StringBuilder(128);
                        GetClassName(root, cls, cls.Capacity);
                        now = "button covered by " + proc + " (" + cls + ")";
                    }
                }
                if (now != lastCover) Log.Write(now.Length > 0 ? now : "button clear again");
                lastCover = now;
            }
            catch { }
        }

        // A second thread checks the panel answers within a few seconds, and logs when it does not.
        private void StartWatchdog()
        {
            System.Threading.Thread t = new System.Threading.Thread(delegate()
            {
                while (true)
                {
                    System.Threading.Thread.Sleep(1000);
                    if (IsDisposed) return;
                    if (!IsHandleCreated) continue;
                    DateTime sent = DateTime.Now;
                    IAsyncResult r;
                    try { r = BeginInvoke((MethodInvoker)delegate { }); } catch { return; }
                    if (r.AsyncWaitHandle.WaitOne(3000)) continue;
                    Log.Write("panel busy and not answering taps");
                    r.AsyncWaitHandle.WaitOne();
                    Log.Write("panel answering again after " + (DateTime.Now - sent).TotalSeconds.ToString("0.0") + " s");
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        // Touch screens: take the touch itself rather than waiting for Windows to turn it
        // into a mouse click, which it does not always do (for example while Condor holds
        // the mouse). Handling it here also stops Windows sending a second, mouse copy.
        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_MOUSEACTIVATE: m.Result = (IntPtr)3; return;      // MA_NOACTIVATE
                case WM_POINTERACTIVATE: m.Result = (IntPtr)3; return;    // PA_NOACTIVATE
                case WM_POINTERDOWN:
                    int lp = unchecked((int)(long)m.LParam);
                    Point p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                    Tapped(p, "touch");
                    m.Result = IntPtr.Zero;
                    return;
                case WM_POINTERUPDATE:
                case WM_POINTERUP:
                    m.Result = IntPtr.Zero;
                    return;
            }
            base.WndProc(ref m);
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            try { BeginInvoke((MethodInvoker)delegate { Place(); }); } catch { }
        }

        // ---- overlay layout and drawing ------------------------------------

        private Rectangle AnchorArea() { return PanelScreen().WorkingArea; }

        private Screen PanelScreen()
        {
            try
            {
                DisplayInfo[] surround; DisplayInfo panel; string reason;
                if (Calibration.TryResolve(settings, Displays.GetAll(), out surround, out panel, out reason))
                    foreach (Screen sc in Screen.AllScreens)
                        if (sc.DeviceName.StartsWith(panel.DeviceName, StringComparison.OrdinalIgnoreCase)) return sc;
            }
            catch { }
            return Screen.PrimaryScreen;
        }

        private void Place()
        {
            Screen screen = PanelScreen();
            Rectangle a = screen.WorkingArea;
            S = Math.Max(56, a.Height / 11);
            int margin = S / 6;
            lessons.Arrange(screen.Bounds, a.Bottom - margin - S);
            if (!expanded)
            {
                statusH = 0;
                Bounds = new Rectangle(a.Right - margin - S, a.Bottom - margin - S, S, S);
            }
            else
            {
                buttonW = Math.Min((int)(S * 2.2), (a.Width - 2 * margin - S) / items.Count);
                int w = S + items.Count * buttonW;
                int lines = statusText.Split('\n').Length + statusText.Length / 110;
                statusH = statusText.Length == 0 ? 0 : (int)(S * Math.Max(0.95, 0.30 * lines + 0.15));
                Bounds = new Rectangle(a.Right - margin - w, a.Bottom - margin - S - statusH, w, S + statusH);
            }
            Invalidate();
            Raise();
        }

        private Rectangle IconRect() { return new Rectangle(ClientSize.Width - S, statusH, S, S); }
        private Rectangle ItemRect(int i) { return new Rectangle(i * buttonW + 2, statusH + 2, buttonW - 4, S - 4); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            using (StringFormat centre = new StringFormat())
            using (Brush white = new SolidBrush(Color.White))
            {
                centre.Alignment = StringAlignment.Center; centre.LineAlignment = StringAlignment.Center;
                if (expanded)
                {
                    // A lighter card, so the menu stands out from the lesson screen behind it.
                    using (Brush card = new SolidBrush(Color.FromArgb(38, 50, 63))) g.FillRectangle(card, 0, 0, ClientSize.Width, ClientSize.Height);
                    if (statusH > 0)
                        using (Font f = new Font("Segoe UI", S * 0.21f, FontStyle.Regular, GraphicsUnit.Pixel))
                            g.DrawString(statusText, f, white, new Rectangle(8, 4, ClientSize.Width - 16, statusH - 6));
                    using (Font f = new Font("Segoe UI", S * 0.22f, FontStyle.Bold, GraphicsUnit.Pixel))
                        for (int i = 0; i < items.Count; i++)
                        {
                            Rectangle r = ItemRect(i);
                            using (Brush b = new SolidBrush(items[i].Color)) g.FillRectangle(b, r);
                            g.DrawString(items[i].Label, f, white, r, centre);
                        }
                }
                // The button itself: green when the screens check out, amber when they need attention.
                Rectangle ic = IconRect();
                ic.Inflate(-S / 10, -S / 10);
                using (Brush b = new SolidBrush(screensOk && scaleNote.Length == 0 ? Go : Warn)) g.FillEllipse(b, ic);
                int bar = Math.Max(3, S / 14), bw = ic.Width / 2, bx = ic.X + (ic.Width - bw) / 2, cy = ic.Y + ic.Height / 2;
                for (int k = -1; k <= 1; k++) g.FillRectangle(white, bx, cy + k * bar * 2 - bar / 2, bw, bar);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e) { Tapped(e.Location, "mouse"); }

        private void Tapped(Point at, string how)
        {
            // Quick repeat taps (or a touch arriving twice) used to open and shut the menu
            // straight away, which looks like no response. One action per 0.4 seconds.
            if ((DateTime.Now - lastTap).TotalMilliseconds < 400) return;
            lastTap = DateTime.Now;
            if (IconRect().Contains(at))
            {
                expanded = !expanded;
                Log.Write(how + ": button, menu " + (expanded ? "opened" : "closed"));
                if (!expanded) { statusText = ""; items = mainItems; }   // admin locks again when tucked away
                Place();
                return;
            }
            if (!expanded) return;
            for (int i = 0; i < items.Count; i++)
                if (ItemRect(i).Contains(at)) { Log.Write(how + ": " + items[i].Label.Replace("\n", " ")); items[i].Action(); return; }
        }

        // Shows a message and opens the menu so it can be read.
        private void Say(string text) { statusText = text; expanded = true; Place(); }
        // Keeps the message for when the menu is next opened, without popping it open.
        private void Note(string text) { statusText = text; Place(); }

        // ---- lessons -------------------------------------------------------

        private void Begin()
        {
            if (CondorRunning()) { sim = Sim.Menus; overTicks = 0; watchTimer.Start(); UpdateLabels(); Place(); return; }
            LessonStore.ClearBorrowed(settings.CondorExe);
            LessonStore.PutOwnPlanBack();
            ShowLessons();
        }

        private void ShowLessons()
        {
            lessons.SetLessons(LessonStore.Load(settings.CondorExe));
            lessons.SetWarning(screensOk && scaleNote.Length == 0 ? "" : "The screens need attention. Touch the round button to see why.");
            lessons.ShowList();
            ShowLessonScreen();
        }

        private void ShowLessonScreen()
        {
            if (!lessons.Visible) lessons.Show();
            UpdateLabels();
            Place();
        }

        // The first button follows what is going on.
        private void UpdateLabels()
        {
            bool list = sim == Sim.Idle && !lessons.Visible;
            endItem.Label = list ? "LESSON\nLIST" : sim == Sim.Menus ? "CLOSE\nCONDOR" : "END\nLESSON";
            endItem.Color = list ? Go : sim == Sim.Idle ? Plain : Stop;
            Invalidate();
        }

        private void StartLesson(Lesson lesson, bool watch)
        {
            if (sim != Sim.Idle) return;
            string exe = settings.CondorExe;
            if (exe.Length == 0 || !File.Exists(exe)) { Say("Condor.exe is not set. Use Admin > Settings file."); return; }
            CheckScreens(true);
            if (!screensOk) { ShowLessons(); return; }
            current = lesson; currentWatch = watch;
            cancelStart = false;
            sim = Sim.Starting;
            expanded = false; statusText = scaleNote; items = mainItems;
            Log.Write("Starting lesson: " + lesson.Group + " / " + lesson.Title + (watch ? " (watch)" : ""));
            lessons.ShowBusy(lesson, lesson.Title, "Starting the simulator",
                watch ? "Sit back and watch. The instructor's notes appear at the top of the view."
                      : "When you are ready to take off, press Esc and choose \"Ready for takeoff\".", true);
            ShowLessonScreen();
            topTimer.Interval = 250;   // stay above windows that pop up while things start
            try { string fci = settings.InstrumentsExe; if (fci.Length > 0 && File.Exists(fci) && !Running(fci)) Launch(fci); }
            catch (Exception ex) { Log.Write("Could not start the instruments: " + ex.Message); }

            Settings use = settings;
            string error = null; bool stopped = false;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    CondorControl.RunLesson(use, lesson, watch, delegate { return cancelStart; },
                        delegate(string line) { try { BeginInvoke((MethodInvoker)delegate { if (sim == Sim.Starting) lessons.SetBusyLine(line); }); } catch { } });
                }
                catch (OperationCanceledException) { stopped = true; }
                catch (Exception ex) { error = ex.Message; }
                try { BeginInvoke((MethodInvoker)delegate { LessonStarted(error, stopped); }); } catch { }
            });
        }

        private void LessonStarted(string error, bool stopped)
        {
            topTimer.Interval = 1000;
            if (stopped || sim != Sim.Starting) return;   // being ended already
            overTicks = 0;
            if (error == null)
            {
                Log.Write("Lesson running");
                sim = Sim.Flying;
                lessons.Hide();
                CondorControl.Focus(CondorControl.FlightWindow(settings.CondorExe));
                UpdateLabels(); Place();
                watchTimer.Start();
                return;
            }
            Log.Write("Lesson did not start: " + error);
            if (!CondorRunning()) { sim = Sim.Idle; ShowLessons(); Say("The lesson could not be started.\r\n" + error); return; }
            // Leave Condor open where it stopped, so someone can see what it wants.
            sim = Sim.Menus;
            lessons.Hide();
            UpdateLabels();
            watchTimer.Start();
            BringCondorForward();
            Say("The lesson could not be started automatically. " + error + "\r\nCondor has been left open. Touch \"CLOSE CONDOR\" to go back to the lessons.");
        }

        // Once a second while Condor is open: when a lesson's flight is over, however it was
        // ended, tidy up and go back to the list.
        private void WatchSim()
        {
            if (sim != Sim.Flying && sim != Sim.Menus) { watchTimer.Stop(); return; }
            CondorPlace p = CondorControl.Where(settings.CondorExe);
            bool over = p == CondorPlace.NotRunning || (sim == Sim.Flying && (p == CondorPlace.Debrief || p == CondorPlace.Menu));
            overTicks = over ? overTicks + 1 : 0;
            if (overTicks >= 3) { Log.Write("Flight over (" + p + ")"); EndSim(null); }
        }

        // Two touches needed, so a stray tap cannot end someone's flight.
        private void EndPressed()
        {
            if (sim == Sim.Ending) return;
            if (sim == Sim.Idle)
            {
                if (lessons.Visible) { Say("No lesson is running. Touch one on the list to start."); return; }
                EndSim(null);   // just the instruments were open
                return;
            }
            if (sim != Sim.Starting && (DateTime.Now - endArmed).TotalSeconds > 8)
            {
                endArmed = DateTime.Now; restartArmed = DateTime.MinValue;
                Say(sim == Sim.Menus ? "This closes Condor and goes back to the lesson list.\r\nTouch \"CLOSE CONDOR\" again to go ahead."
                                     : "This ends the flight and closes the simulator.\r\nTouch \"END LESSON\" again to go ahead.");
                return;
            }
            EndSim(null);
        }

        // Closes Condor and the instruments, then shows the list (or does what comes next).
        private void EndSim(MethodInvoker next)
        {
            if (sim == Sim.Ending) return;
            bool flying = sim == Sim.Flying;
            endArmed = restartArmed = DateTime.MinValue;
            cancelStart = true;
            sim = Sim.Ending;
            watchTimer.Stop(); frontTimer.Stop();
            statusText = ""; expanded = false; items = mainItems;
            lessons.ShowBusy(flying ? current : null, flying ? "Ending the lesson" : "One moment", "Closing the simulator", "", false);
            ShowLessonScreen();
            string condor = settings.CondorExe, fci = settings.InstrumentsExe;
            InBackground(delegate
            {
                CondorControl.Close(condor);
                CloseProgram(fci);
                LessonStore.ClearBorrowed(condor);
                LessonStore.PutOwnPlanBack();
            }, delegate
            {
                Log.Write("Simulator closed");
                sim = Sim.Idle;
                if (next != null) next(); else { current = null; CheckScreens(true); ShowLessons(); }
            });
        }

        private void InstrumentsOnly()
        {
            if (sim == Sim.Idle) StartSim(false);
            else Say("The instruments are already part of the running simulator.");
        }

        // For setting Condor up, and for making the flight plans that club lessons are built from.
        private void OpenCondor()
        {
            if (sim != Sim.Idle) { Say("Condor is already open."); return; }
            StartSim(true);
        }

        private void EditLessons()
        {
            using (LessonListDialog d = new LessonListDialog(settings, AnchorArea())) d.ShowDialog(this);
            if (sim == Sim.Idle && lessons.Visible) ShowLessons();
        }

        // ---- menus ---------------------------------------------------------

        private void ShowRow(List<Item> row) { items = row; statusText = ""; Place(); }

        private void OpenAdmin()
        {
            string pin = settings.Get("Admin", "Pin", "");
            if (pin.Length > 0)
            {
                using (PinDialog d = new PinDialog("Admin PIN", AnchorArea()))
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    if (d.Pin != pin) { Say("Wrong PIN."); return; }
                }
            }
            ShowRow(adminItems);
        }

        private void SetPin()
        {
            using (PinDialog d = new PinDialog("New admin PIN (OK with nothing entered = no PIN)", AnchorArea()))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                settings.Ini.Set("Admin", "Pin", d.Pin);
                settings.Ini.Save();
                Say(d.Pin.Length > 0 ? "Admin PIN set." : "Admin PIN removed.");
            }
        }

        private void EditLayout()
        {
            string before = settings.Layout.ToString(), after;
            using (LayoutDialog d = new LayoutDialog(settings.Layout, AnchorArea()))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                after = d.Result.ToString();
            }
            if (after == before) return;
            ScreenLayout chosen = ScreenLayout.Parse(after, 3);
            settings.Ini.Set("Layout", "Cells", after);
            settings.Ini.Set("Layout", "SurroundCount", chosen.ViewCount.ToString());
            settings.Ini.Set("Calibration", "Count", "0");   // the old calibration no longer matches the picture
            settings.Ini.Save();
            CheckScreens(false);
        }

        // Writes everything known about the screens and settings files to a text file,
        // for working out numbering problems. Changes nothing.
        private void Report()
        {
            try
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.AppendLine("Condor PreFlight screen report  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                sb.AppendLine();
                List<DisplayInfo> all = Displays.GetAll();
                sb.AppendLine("SCREENS AS WINDOWS REPORTS THEM");
                foreach (DisplayInfo d in all)
                    sb.AppendLine("  wizard number " + d.Number + " | device " + d.DeviceName + " | list position " + d.ListPosition + " | card position " + d.AdapterRank
                        + " | " + (d.Primary ? "MAIN DISPLAY" : "not main") + " | scale " + d.Scale + "% | at " + d.X + "," + d.Y + " size " + d.W + "x" + d.H + " | id " + d.HardwareId + " | card " + d.Adapter);
                sb.AppendLine();
                sb.AppendLine("LAYOUT  " + settings.Layout + "   (calibrated " + settings.Get("Calibration", "Saved", "never") + ")");
                DisplayInfo[] surround; DisplayInfo panel; string reason;
                if (Calibration.TryResolve(settings, all, out surround, out panel, out reason))
                {
                    for (int i = 0; i < surround.Length; i++)
                        sb.AppendLine("  outside view " + (i + 1) + " = wizard number " + surround[i].Number + " -> Condor Monitor" + i + "ID should be " + Configurator.NumberFor(surround[i], settings, "Condor"));
                    sb.AppendLine("  instrument panel = wizard number " + panel.Number + " -> instruments Monitor should be " + Configurator.NumberFor(panel, settings, "Instruments"));
                }
                else sb.AppendLine("  Not resolved: " + reason);
                sb.AppendLine();
                sb.AppendLine("NUMBERING  Condor: " + settings.Get("Condor", "Numbering", "WindowsNumber") + " offset " + settings.GetInt("Condor", "NumberOffset", -1)
                    + "   Instruments: " + settings.Get("Instruments", "Numbering", "WindowsNumber") + " offset " + settings.GetInt("Instruments", "NumberOffset", -1));
                sb.AppendLine();
                sb.AppendLine("CONDOR  exe: " + settings.CondorExe + "   running: " + CondorRunning());
                sb.AppendLine("  pilots folder: " + settings.CondorPilotsDir);
                string pilot = CondorControl.PilotDir(settings);
                sb.AppendLine("  current pilot: " + (pilot == null ? "(not known)" : Path.GetFileName(pilot)) + "   state: " + sim + " / " + CondorControl.Where(settings.CondorExe));
                sb.AppendLine("  lessons listed: " + LessonStore.Load(settings.CondorExe).Count + ", of which added by the club: " + LessonStore.LoadClub().Count);
                foreach (string f in Configurator.CondorSetupFiles(settings))
                {
                    IniFile ini = IniFile.Load(f);
                    int count; int.TryParse(ini.Get("Graphics", "MonitorCount", "0"), out count);
                    string line = "  " + f + "  MonitorCount=" + count;
                    for (int i = 0; i < count && i < 9; i++)
                        line += "  [" + i + "] ID=" + ini.Get("Graphics", "Monitor" + i + "ID", "?") + " offset=" + ini.Get("Graphics", "Monitor" + i + "FiOffset", "?");
                    sb.AppendLine(line);
                }
                sb.AppendLine();
                string fci = settings.InstrumentsIni, fciExe = settings.InstrumentsExe;
                sb.AppendLine("INSTRUMENTS  exe: " + fciExe + "   running: " + (fciExe.Length > 0 && Running(fciExe)));
                sb.AppendLine("  settings file: " + fci);
                if (fci.Length > 0 && File.Exists(fci))
                {
                    IniFile ini = IniFile.Load(fci);
                    sb.AppendLine("  Monitor=" + ini.Get("Window", "Monitor", "?") + "  Mode=" + ini.Get("Window", "Mode", "?") + "  Left=" + ini.Get("Window", "Left", "?") + "  Top=" + ini.Get("Window", "Top", "?"));
                }
                else sb.AppendLine("  (file not found)");
                if (fciExe.Length > 0 && File.Exists(fciExe))
                {
                    sb.AppendLine("  other .ini files beside the instruments program:");
                    foreach (string f in Directory.GetFiles(Path.GetDirectoryName(fciExe), "*.ini"))
                        sb.AppendLine("    " + Path.GetFileName(f) + "  Monitor=" + IniFile.Load(f).Get("Window", "Monitor", "-"));
                }
                sb.AppendLine();
                sb.AppendLine("RECENT LOG");
                foreach (string line in Log.Tail(40)) sb.AppendLine("  " + line);
                string path = Path.Combine(Settings.BaseDir, "CondorPreFlight-report.txt");
                File.WriteAllText(path, sb.ToString());
                Process.Start("notepad.exe", "\"" + path + "\"");
                Say("Report saved as CondorPreFlight-report.txt next to the program.");
            }
            catch (Exception ex) { Say("Could not write the report: " + ex.Message); }
        }

        // ---- screens -------------------------------------------------------

        private void CheckScreens(bool quiet)
        {
            screensOk = false;
            scaleNote = "";
            try
            {
                DisplayInfo[] surround; DisplayInfo panel; string reason;
                List<DisplayInfo> all = Displays.GetAll();
                if (!Calibration.TryResolve(settings, all, out surround, out panel, out reason))
                {
                    Say(reason + "\r\nPress \"Calibrate screens\".");
                    return;
                }
                scaleNote = ScaleWarning(surround, panel);
                if (CondorRunning())
                {
                    screensOk = true;
                    if (scaleNote.Length > 0) Say(scaleNote); else Note("Condor is running, so screen settings were not checked.");
                    return;
                }
                string primaryNote = EnsurePanelPrimary(panel, all);
                ApplyResult r = Configurator.Apply(settings, surround, panel);
                screensOk = true;
                string restartNote = r.Changed ? RestartInstrumentsIfRunning() : "";
                string msg = scaleNote + primaryNote + (r.Changed ? "Windows had renumbered the screens - fixed automatically.\r\n" : "Screens OK.\r\n") + restartNote + r.Summary();
                if (quiet && !r.Changed && primaryNote.Length == 0 && scaleNote.Length == 0) Note(msg); else Say(msg);
            }
            catch (Exception ex) { Say("Could not check the screens: " + ex.Message); }
        }

        // Condor takes its scaling from the main display. If a projector is at a different
        // Windows scale, Condor's picture is shrunk into its top-left corner.
        private string ScaleWarning(DisplayInfo[] surround, DisplayInfo panel)
        {
            if (settings.GetInt("Layout", "CheckScale", 1) != 1 || panel.Scale == 0) return "";
            bool same = true;
            List<string> views = new List<string>();
            foreach (DisplayInfo d in surround)
            {
                if (d.Scale == 0) return "";
                if (d.Scale != panel.Scale) same = false;
                views.Add(d.Scale + "%");
            }
            if (same) return "";
            return "WARNING: the screens are not all at the same Windows scale (instrument panel " + panel.Scale + "%; outside views "
                + string.Join(", ", views.ToArray()) + ").\r\nCondor may only fill part of a projector. In Windows Display Settings, set Scale the same on every screen.\r\n";
        }

        // Makes the instrument panel the Windows main display if it is not already.
        // Returns a line for the status box ("" when nothing needed doing).
        private string EnsurePanelPrimary(DisplayInfo panel, List<DisplayInfo> all)
        {
            if (settings.GetInt("Layout", "MakePanelPrimary", 1) != 1 || panel.Primary) return "";
            string err = Displays.SetPrimary(panel, all);
            return err == null ? "Instrument panel set as the Windows main display.\r\n" : "Could not set the main display: " + err + "\r\n";
        }

        private void Calibrate()
        {
            if (CondorRunning()) { Say("Close Condor first, then calibrate."); return; }
            List<DisplayInfo> displays = Displays.GetAll();
            int need = settings.SurroundCount + 1;
            if (displays.Count != need)
            {
                Say("Expected " + need + " screens but Windows can see " + displays.Count + ".\r\nCheck every projector is switched on, then try again.");
                return;
            }
            CalibrationWizard w = new CalibrationWizard(displays, settings.Layout);
            bool list = lessons.Visible;
            Hide(); lessons.Hide();   // the wizard covers every screen; keep out of its way
            bool ok;
            try { ok = w.Run(); } finally { Show(); if (list) ShowLessonScreen(); }
            if (!ok) { Say("Calibration cancelled. Nothing was changed."); return; }
            try
            {
                Calibration.Save(settings, w.Surround, w.Panel);
                string primaryNote = EnsurePanelPrimary(w.Panel, displays);
                ApplyResult r = Configurator.Apply(settings, w.Surround, w.Panel);
                screensOk = true;
                scaleNote = ScaleWarning(w.Surround, w.Panel);
                if (list) ShowLessons();
                Say(scaleNote + "Calibration saved.\r\n" + primaryNote + RestartInstrumentsIfRunning() + r.Summary());
            }
            catch (Exception ex) { Say("Calibration could not be saved: " + ex.Message); }
        }

        private void Undo()
        {
            if (CondorRunning()) { Say("Close Condor first."); return; }
            try { Say(Configurator.RestoreLast() + "\r\n" + RestartInstrumentsIfRunning()); }
            catch (Exception ex) { Say("Could not undo: " + ex.Message); }
        }

        // ---- launching -----------------------------------------------------

        private bool CondorRunning()
        {
            string exe = settings.CondorExe;
            string name = exe.Length > 0 ? Path.GetFileNameWithoutExtension(exe) : "Condor";
            try { return Process.GetProcessesByName(name).Length > 0; } catch { return false; }
        }

        private static bool Running(string exe)
        {
            try { return Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0; } catch { return false; }
        }

        private static void Launch(string exe)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe);
            psi.WorkingDirectory = Path.GetDirectoryName(exe);
            psi.UseShellExecute = true;
            Process.Start(psi);
        }

        // The instruments only read their settings when they start, so a running copy
        // has to be closed and reopened to move to the newly chosen screen.
        private string RestartInstrumentsIfRunning()
        {
            string exe = settings.InstrumentsExe;
            if (exe.Length == 0 || !File.Exists(exe) || !Running(exe)) return "";
            InBackground(delegate { CloseProgram(exe); }, delegate
            {
                try { Launch(exe); }
                catch (Exception ex) { Say("Could not restart the instruments: " + ex.Message); }
            });
            return "Restarting the instruments.\r\n";
        }

        // Asks the program to close; if it has not gone after a few seconds, ends it.
        private static void CloseProgram(string exe)
        {
            if (exe.Length == 0) return;
            foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            {
                try
                {
                    if (!p.CloseMainWindow() || !p.WaitForExit(4000)) { p.Kill(); p.WaitForExit(4000); }
                }
                catch { }
            }
        }

        // Also tries again after a lesson that could not be started.
        private void RestartLesson()
        {
            if (sim == Sim.Ending) return;
            if (sim == Sim.Idle) { Say("No lesson is running. Touch one on the list to start."); return; }
            if (current == null) { Say("Condor was opened without a lesson, so there is nothing to restart."); return; }
            if ((DateTime.Now - restartArmed).TotalSeconds > 8)
            {
                restartArmed = DateTime.Now; endArmed = DateTime.MinValue;
                Say("This closes the simulator, then starts this lesson again from the beginning.\r\nTouch \"Restart lesson\" again to go ahead.");
                return;
            }
            Lesson lesson = current; bool watch = currentWatch;
            EndSim(delegate { StartLesson(lesson, watch); });
        }

        // Waiting for a program to close can take several seconds. Do the waiting on another
        // thread so the button keeps answering, then carry on here.
        private void InBackground(MethodInvoker work, MethodInvoker then)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { work(); } catch { }
                try { BeginInvoke(then); } catch { }
            });
        }

        // Opens the instruments, and Condor at its own menu if asked, without a lesson.
        private void StartSim(bool withCondor)
        {
            CheckScreens(true);
            if (!screensOk) { if (!lessons.Visible || lessons.Busy) ShowLessons(); return; }
            try
            {
                string fci = settings.InstrumentsExe, condor = settings.CondorExe;
                List<string> done = new List<string>();
                if (fci.Length > 0 && File.Exists(fci)) { if (!Running(fci)) { Launch(fci); done.Add("instruments"); } }
                else { Say("The instruments program is not set. Press \"Settings file\"."); return; }
                if (withCondor)
                {
                    if (condor.Length > 0 && File.Exists(condor)) { if (!Running(condor)) { Launch(condor); done.Add("Condor"); } BringCondorForward(); }
                    else { Say("Condor.exe is not set. Press \"Settings file\"."); return; }
                }
                lessons.Hide();
                current = null;
                if (withCondor) { sim = Sim.Menus; overTicks = -20; watchTimer.Start(); }   // Condor takes a moment to appear
                UpdateLabels();
                items = mainItems;
                // Tuck the menu away so it is not sitting over the instruments.
                statusText = scaleNote + (done.Count > 0 ? "Started " + string.Join(" and ", done.ToArray()) + "." : "Already running.");
                expanded = false;
                Place();
            }
            catch (Exception ex) { Say("Could not start: " + ex.Message); }
        }

        // Condor's menu opens on the main display, underneath the always-on-top instruments.
        // Watch for Condor's windows as they appear and lift each one to the front.
        private void BringCondorForward()
        {
            fronted.Clear();
            frontStarted = frontLastNew = DateTime.Now;
            frontTimer.Start();
        }

        private void FrontTick()
        {
            DateTime now = DateTime.Now;
            // Stop once the menu has been up for a while, so flight windows are left alone.
            if ((now - frontStarted).TotalSeconds > 180 || (fronted.Count > 0 && (now - frontLastNew).TotalSeconds > 20)) { frontTimer.Stop(); return; }
            try
            {
                string exe = settings.CondorExe;
                Dictionary<uint, bool> pids = new Dictionary<uint, bool>();
                foreach (Process p in Process.GetProcessesByName(exe.Length > 0 ? Path.GetFileNameWithoutExtension(exe) : "Condor")) pids[(uint)p.Id] = true;
                if (pids.Count == 0) return;
                bool onTop = settings.GetInt("Startup", "CondorOnTop", 1) == 1;
                EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    uint pid; RECT r;
                    GetWindowThreadProcessId(h, out pid);
                    if (!pids.ContainsKey(pid) || fronted.ContainsKey(h) || !IsWindowVisible(h) || !GetWindowRect(h, out r)) return true;
                    if (r.Right - r.Left < 300 || r.Bottom - r.Top < 200) return true;   // skip hidden helper windows
                    fronted[h] = true;
                    frontLastNew = now;
                    if (IsIconic(h)) ShowWindow(h, 9);
                    if (onTop) SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002);
                    if (!SetForegroundWindow(h) || GetForegroundWindow() != h)
                    {
                        // Windows sometimes refuses a focus change; a tap of Alt unlocks it.
                        keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero);
                        SetForegroundWindow(h);
                    }
                    return true;
                }, IntPtr.Zero);
                Raise();   // keep our own button above Condor's menu
            }
            catch { }
        }

        // ---- setup ---------------------------------------------------------

        private void FirstRunPaths()
        {
            if (settings.CondorExe.Length == 0 && CondorControl.InstalledExe().Length > 0) settings.Set("Paths", "CondorExe", CondorControl.InstalledExe());
            if (settings.CondorExe.Length == 0 && File.Exists(@"C:\Condor3\Condor.exe")) settings.Set("Paths", "CondorExe", @"C:\Condor3\Condor.exe");
            if (settings.CondorExe.Length > 0 && settings.InstrumentsExe.Length > 0 && settings.InstrumentsIni.Length > 0) return;
            if (MessageBox.Show(this, "First-time setup: show Condor PreFlight where Condor and the instruments are installed?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (settings.CondorExe.Length == 0) Pick("Paths", "CondorExe", "Find Condor.exe", "Programs|*.exe", null);
            if (settings.InstrumentsExe.Length == 0) Pick("Paths", "InstrumentsExe", "Find the Free Condor Instruments program", "Programs|*.exe", null);
            if (settings.InstrumentsIni.Length == 0)
            {
                string dir = settings.InstrumentsExe.Length > 0 ? Path.GetDirectoryName(settings.InstrumentsExe) : null;
                Pick("Paths", "InstrumentsIni", "Find the instruments settings file in use", "Settings files|*.ini", dir);
            }
        }

        private void Pick(string section, string key, string title, string filter, string dir)
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = title; d.Filter = filter;
                if (dir != null) d.InitialDirectory = dir;
                if (d.ShowDialog(this) == DialogResult.OK) settings.Set(section, key, d.FileName);
            }
        }

        private void OpenSettings()
        {
            try
            {
                Process p = Process.Start("notepad.exe", "\"" + settings.Ini.Path + "\"");
                Say("Save and close Notepad to use the new settings.");
                p.EnableRaisingEvents = true;
                p.Exited += delegate { try { BeginInvoke((MethodInvoker)delegate { settings = Settings.Load(); CheckScreens(false); if (sim == Sim.Idle && lessons.Visible) ShowLessons(); }); } catch { } };
            }
            catch (Exception ex) { Say("Could not open settings: " + ex.Message); }
        }

        // Carry over the start-with-Windows entry from the tool's earlier name.
        private void MigrateAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (k.GetValue("SimPanel") == null) return;
                    k.DeleteValue("SimPanel");
                    k.SetValue("CondorPreFlight", "\"" + Application.ExecutablePath + "\"");
                }
            }
            catch { }
        }

        private void UpdateAutoLabel()
        {
            bool on = false;
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) { on = k != null && k.GetValue("CondorPreFlight") != null; } } catch { }
            autoItem.Label = "Start with\nWindows: " + (on ? "ON" : "OFF");
        }

        private void ToggleAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (k.GetValue("CondorPreFlight") != null) k.DeleteValue("CondorPreFlight");
                    else k.SetValue("CondorPreFlight", "\"" + Application.ExecutablePath + "\"");
                }
            }
            catch (Exception ex) { Say("Could not change start-up setting: " + ex.Message); }
            UpdateAutoLabel();
            Invalidate();
        }
    }

    // A small rolling log next to the program, for working out problems after the event.
    public static class Log
    {
        private static readonly object gate = new object();
        private static string PathName { get { return System.IO.Path.Combine(Settings.BaseDir, "CondorPreFlight-log.txt"); } }

        public static void Write(string line)
        {
            try
            {
                lock (gate)
                {
                    string path = PathName;
                    FileInfo fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 256 * 1024)
                    {
                        string old = path + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(path, old);
                    }
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + "\r\n");
                }
            }
            catch { }
        }

        public static string[] Tail(int n)
        {
            try
            {
                lock (gate)
                {
                    if (!File.Exists(PathName)) return new string[0];
                    string[] all = File.ReadAllLines(PathName);
                    int start = Math.Max(0, all.Length - n);
                    string[] tail = new string[all.Length - start];
                    Array.Copy(all, start, tail, 0, tail.Length);
                    return tail;
                }
            }
            catch { return new string[0]; }
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Length > 0 && string.Equals(args[0], "--demo", StringComparison.OrdinalIgnoreCase))
            {
                // "--demo lessons" previews the lesson list; "--demo 5" a plain row of 5; "--demo" alone uses the saved layout.
                if (args.Length > 1 && string.Equals(args[1], "lessons", StringComparison.OrdinalIgnoreCase))
                {
                    Displays.MakeDpiAware();
                    Application.EnableVisualStyles();
                    Demo.RunLessons();
                    return;
                }
                int n;
                ScreenLayout layout = (args.Length > 1 && int.TryParse(args[1], out n)) ? ScreenLayout.Default(n) : Settings.Load().Layout;
                Displays.MakeDpiAware();
                Application.EnableVisualStyles();
                Demo.Run(layout);
                return;
            }
            // For a forgotten PIN (reset-pin.bat). The PIN only guards against accidents, and it
            // can be read in the settings file anyway.
            if (args.Length > 0 && string.Equals(args[0], "--reset-pin", StringComparison.OrdinalIgnoreCase))
            {
                Settings.Load().Set("Admin", "Pin", "");
                return;
            }
            bool first;
            using (System.Threading.Mutex m = new System.Threading.Mutex(true, "CondorPreFlight.SingleInstance", out first))
            {
                if (!first) return;
                Displays.MakeDpiAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }
}
