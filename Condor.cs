using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace CondorPreFlight
{
    public enum CondorPlace { NotRunning, Loading, Menu, Flight, Debrief }

    // Finds Condor's windows and presses its buttons by name. Nothing here depends on where
    // a window is on the screen, and the real mouse pointer never moves.
    // Condor's menus are Delphi forms, all created (hidden) when it starts.
    public static class CondorControl
    {
        public const string MainMenu = "TGUIForm", School = "TGUIFlightSchoolForm", Planner = "TGUIFlightPlannerForm",
                            Debriefing = "TGUIDebriefingForm", MessageBoxForm = "TspMessageForm";

        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr h);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeout")] private static extern IntPtr SendMessageText(IntPtr h, uint msg, IntPtr w, StringBuilder l, uint flags, uint ms, out IntPtr result);

        private const uint WM_CLOSE = 0x0010, WM_GETTEXT = 0x000D, WM_COMMAND = 0x0111, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
        private const uint CM_MOUSEENTER = 0xB013;   // Delphi's "the pointer is over you": its buttons ignore clicks without it
        private const uint LB_SETCURSEL = 0x0186, LB_GETCURSEL = 0x0188, LB_GETTEXT = 0x0189, LB_GETTEXTLEN = 0x018A, LB_GETCOUNT = 0x018B;
        private const uint TCM_GETITEMCOUNT = 0x1304, TCM_SETCURFOCUS = 0x1330;

        // ---- where Condor and its files are ---------------------------------

        private static string Reg(string name)
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Condor3")) return k == null ? "" : (k.GetValue(name) as string) ?? ""; }
            catch { return ""; }
        }

        // Where Condor says it is installed ("" if it does not say).
        public static string InstalledExe()
        {
            try
            {
                string dir = Reg("InstallDir");
                string exe = dir.Length == 0 ? "" : Path.Combine(dir, "Condor.exe");
                return exe.Length > 0 && File.Exists(exe) ? exe : "";
            }
            catch { return ""; }
        }

        public static string SchoolDir(string exe) { return exe.Length == 0 ? "" : Path.Combine(Path.GetDirectoryName(exe), "FlightSchool"); }

        // The folder of the pilot Condor will open with, or null.
        public static string PilotDir(Settings s)
        {
            string root = s.CondorPilotsDir, last = Reg("LastPlayer");
            if (!Directory.Exists(root)) return null;
            if (last.Length > 0 && Directory.Exists(Path.Combine(root, last))) return Path.Combine(root, last);
            string[] all = Directory.GetDirectories(root);
            return all.Length == 1 ? all[0] : null;
        }

        // Condor writes its log as it goes and starts a fresh one each time it opens.
        // null = the log cannot be read.
        private static bool? FlightLoaded(string exe)
        {
            try
            {
                string path = Path.Combine(Path.Combine(Path.GetDirectoryName(exe), "Logs"), "Logfile.txt");
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader r = new StreamReader(fs, Encoding.Default))
                {
                    string t = r.ReadToEnd();
                    return t.LastIndexOf("ENTERED SIMULATION", StringComparison.Ordinal) > t.LastIndexOf("LEAVING SIMULATION", StringComparison.Ordinal);
                }
            }
            catch { return null; }
        }

        // ---- looking at windows ---------------------------------------------

        // Condor restarts itself while opening, so it is always looked up by name, not by process number.
        public static Dictionary<uint, bool> Pids(string exe)
        {
            Dictionary<uint, bool> d = new Dictionary<uint, bool>();
            try
            {
                foreach (Process p in Process.GetProcessesByName(exe.Length > 0 ? Path.GetFileNameWithoutExtension(exe) : "Condor"))
                {
                    d[(uint)p.Id] = true;
                    p.Dispose();
                }
            }
            catch { }
            return d;
        }

        private static string ClassOf(IntPtr h) { StringBuilder b = new StringBuilder(200); GetClassName(h, b, b.Capacity); return b.ToString(); }

        private static List<IntPtr> VisibleWindows(string exe)
        {
            List<IntPtr> list = new List<IntPtr>();
            Dictionary<uint, bool> pids = Pids(exe);
            if (pids.Count == 0) return list;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint pid; GetWindowThreadProcessId(h, out pid);
                if (pids.ContainsKey(pid) && IsWindowVisible(h)) list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static IntPtr VisibleForm(string exe, string cls)
        {
            foreach (IntPtr h in VisibleWindows(exe)) if (ClassOf(h) == cls) return h;
            return IntPtr.Zero;
        }

        // The flight itself: a large window that is not one of Condor's menu forms (those all start with T).
        public static IntPtr FlightWindow(string exe) { return FlightAmong(VisibleWindows(exe)); }

        private static IntPtr FlightAmong(List<IntPtr> windows)
        {
            foreach (IntPtr h in windows)
            {
                string c = ClassOf(h); RECT r;
                if (c.StartsWith("Condor", StringComparison.OrdinalIgnoreCase) && GetWindowRect(h, out r) && r.Right - r.Left >= 300 && r.Bottom - r.Top >= 200) return h;
            }
            return IntPtr.Zero;
        }

        public static CondorPlace Where(string exe)
        {
            if (Pids(exe).Count == 0) return CondorPlace.NotRunning;
            List<IntPtr> windows = VisibleWindows(exe);
            if (FlightAmong(windows) != IntPtr.Zero) return CondorPlace.Flight;
            CondorPlace p = CondorPlace.Loading;
            foreach (IntPtr h in windows)
            {
                string c = ClassOf(h);
                if (c == Debriefing) return CondorPlace.Debrief;
                if (c.StartsWith("TGUI", StringComparison.Ordinal)) p = CondorPlace.Menu;
            }
            return p;
        }

        private static List<IntPtr> Children(IntPtr form, string cls)
        {
            List<IntPtr> list = new List<IntPtr>();
            EnumChildWindows(form, delegate(IntPtr h, IntPtr l) { if (ClassOf(h) == cls) list.Add(h); return true; }, IntPtr.Zero);
            return list;
        }

        private static int Send(IntPtr h, uint msg, int w, IntPtr l)
        {
            IntPtr r;
            return SendMessageTimeout(h, msg, new IntPtr(w), l, 2, 3000, out r) == IntPtr.Zero ? -1 : unchecked((int)(long)r);
        }

        private static string TextOf(IntPtr h)
        {
            StringBuilder b = new StringBuilder(300); IntPtr r;
            SendMessageText(h, WM_GETTEXT, new IntPtr(b.Capacity), b, 2, 1000, out r);
            return b.ToString();
        }

        // ---- pressing things ------------------------------------------------

        public static IntPtr FindButton(IntPtr form, string caption)
        {
            foreach (IntPtr h in Children(form, "TspSkinButton"))
                if (string.Equals(TextOf(h).Trim(), caption, StringComparison.OrdinalIgnoreCase)) return h;
            return IntPtr.Zero;
        }

        public static bool Press(IntPtr form, string caption)
        {
            IntPtr b = form == IntPtr.Zero ? IntPtr.Zero : FindButton(form, caption);
            RECT r;
            if (b == IntPtr.Zero || !GetWindowRect(b, out r)) return false;
            IntPtr at = new IntPtr((((r.Bottom - r.Top) / 2) << 16) | ((r.Right - r.Left) / 2));
            Send(b, CM_MOUSEENTER, 0, IntPtr.Zero);
            PostMessage(b, WM_LBUTTONDOWN, new IntPtr(1), at);
            PostMessage(b, WM_LBUTTONUP, IntPtr.Zero, at);
            return true;
        }

        // Finds a lesson on the Flight School form by its file name, whichever tab it is on.
        // groupSize = how many lessons its group holds, to tell same-named lessons apart.
        public static bool SelectLesson(IntPtr form, string name, int groupSize)
        {
            List<IntPtr> lists = Children(form, "TspListBox"), tabs = Children(form, "TspSkinTabControl");
            if (lists.Count == 0 || tabs.Count == 0) return false;
            IntPtr list = lists[0];
            int count = Send(tabs[0], TCM_GETITEMCOUNT, 0, IntPtr.Zero);
            for (int t = 0; t < count; t++)
            {
                Send(tabs[0], TCM_SETCURFOCUS, t, IntPtr.Zero);
                Thread.Sleep(200);
                int n = Send(list, LB_GETCOUNT, 0, IntPtr.Zero);
                if (n != groupSize) continue;
                for (int i = 0; i < n; i++)
                {
                    int len = Send(list, LB_GETTEXTLEN, i, IntPtr.Zero);
                    if (len <= 0 || len > 1000) continue;
                    StringBuilder b = new StringBuilder(len + 2); IntPtr r;
                    SendMessageText(list, LB_GETTEXT, new IntPtr(i), b, 2, 1000, out r);
                    if (!string.Equals(b.ToString(), name, StringComparison.OrdinalIgnoreCase)) continue;
                    Send(list, LB_SETCURSEL, i, IntPtr.Zero);
                    // Tell Condor the choice changed, as a real click would.
                    Send(GetParent(list), WM_COMMAND, (1 << 16) | (GetDlgCtrlID(list) & 0xFFFF), list);
                    Thread.Sleep(250);
                    return Send(list, LB_GETCURSEL, 0, IntPtr.Zero) == i;
                }
            }
            return false;
        }

        public static void Focus(IntPtr h)
        {
            if (h == IntPtr.Zero || GetForegroundWindow() == h) return;
            if (!SetForegroundWindow(h) || GetForegroundWindow() != h)
            {
                // Windows sometimes refuses a focus change; a tap of Alt unlocks it.
                keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero);
                SetForegroundWindow(h);
            }
        }

        // ---- closing --------------------------------------------------------

        // Ends any flight the proper way (Condor then saves the flight track and logbook), steps
        // back through its menus to EXIT, and only forces it shut if that does not work.
        // Takes a few seconds: call it from a background thread.
        public static void Close(string exe)
        {
            if (Pids(exe).Count == 0) return;
            IntPtr flight = FlightWindow(exe);
            if (flight != IntPtr.Zero)
            {
                bool? loaded = FlightLoaded(exe);
                PostMessage(flight, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                // While scenery is still loading Condor does not answer, and there is nothing to save.
                DateTime giveUp = DateTime.Now.AddSeconds(loaded == false ? 2 : 12);
                while (DateTime.Now < giveUp && FlightWindow(exe) != IntPtr.Zero) Thread.Sleep(150);
            }
            if (FlightWindow(exe) == IntPtr.Zero)
            {
                Dictionary<IntPtr, DateTime> pressed = new Dictionary<IntPtr, DateTime>();
                DateTime end = DateTime.Now.AddSeconds(8);
                while (DateTime.Now < end && Pids(exe).Count > 0)
                {
                    foreach (IntPtr h in VisibleWindows(exe))
                    {
                        string c = ClassOf(h);
                        if (!IsWindowEnabled(h) || !(c == MessageBoxForm || c.StartsWith("TGUI", StringComparison.Ordinal))) continue;
                        DateTime when;
                        if (pressed.TryGetValue(h, out when) && (DateTime.Now - when).TotalSeconds < 1.5) continue;
                        string button = c == MessageBoxForm ? "OK" : c == Debriefing ? "MAIN MENU" : c == MainMenu ? "EXIT" : "Cancel";
                        if (Press(h, button)) pressed[h] = DateTime.Now;
                    }
                    Thread.Sleep(150);
                }
            }
            foreach (uint pid in Pids(exe).Keys)
            {
                Log.Write("Condor did not close by itself; ending it");
                try { using (Process p = Process.GetProcessById((int)pid)) { p.Kill(); p.WaitForExit(4000); } } catch { }
            }
        }

        // ---- starting a lesson ----------------------------------------------

        // Opens Condor and takes it all the way into the lesson. Runs on a background thread.
        // Throws LessonException (with a message fit for the screen) if anything does not go to plan.
        public static void RunLesson(Settings s, Lesson lesson, bool watch, Func<bool> cancelled, Action<string> progress)
        {
            string exe = s.CondorExe;
            string pilot = null;
            if (lesson.Kind == LessonKind.Plan)
            {
                if (!File.Exists(lesson.File)) throw new LessonException("The flight plan for this lesson is missing.");
                string missing = LessonStore.MissingScenery(lesson.File, exe);
                if (missing.Length > 0) throw new LessonException("This lesson needs the \"" + missing + "\" scenery, which is not installed.");
                pilot = PilotDir(s);
                if (pilot == null) throw new LessonException("Condor has no pilot chosen yet. Use Admin > Open Condor and choose one.");
            }

            progress("Starting Condor");
            Close(exe);
            string schoolFile = lesson.Kind == LessonKind.Recorded ? LessonStore.PlaceInSchool(lesson, exe) : lesson.File;
            ProcessStartInfo psi = new ProcessStartInfo(exe);
            psi.WorkingDirectory = Path.GetDirectoryName(exe);
            psi.UseShellExecute = true;
            using (Process.Start(psi)) { }

            string first = lesson.Kind == LessonKind.Plan ? "FREE FLIGHT" : "FLIGHT SCHOOL";
            IntPtr menu = IntPtr.Zero;
            Wait(exe, 90, cancelled, "Condor's menu did not appear.", delegate
            {
                menu = VisibleForm(exe, MainMenu);
                return menu != IntPtr.Zero && FindButton(menu, first) != IntPtr.Zero;
            });
            Thread.Sleep(400);

            if (lesson.Kind == LessonKind.Plan)
            {
                // Condor's planner opens with the pilot's current flight plan, so put ours there.
                string current = Path.Combine(pilot, "Flightplan.fpl");
                LessonStore.SetOwnPlanAside(current);
                File.Copy(lesson.File, current, true);
                File.SetAttributes(current, FileAttributes.Normal);
                IntPtr f = OpenForm(exe, menu, first, Planner, cancelled);
                Thread.Sleep(700);
                if (!Press(f, "Start flight")) throw new LessonException("Condor's \"Start flight\" button was not found.");
            }
            else
            {
                IntPtr f = OpenForm(exe, menu, first, School, cancelled);
                Thread.Sleep(400);
                int groupSize = Directory.GetFiles(Path.GetDirectoryName(schoolFile), "*.rpy").Length;
                if (!SelectLesson(f, Path.GetFileNameWithoutExtension(schoolFile), groupSize)) throw new LessonException("Condor did not list this lesson.");
                if (!Press(f, watch ? "View lesson" : "Try lesson")) throw new LessonException("Condor's lesson buttons were not found.");
            }

            Wait(exe, 30, cancelled, "Condor did not start the flight.", delegate
            {
                if (VisibleForm(exe, MessageBoxForm) != IntPtr.Zero) throw new LessonException("Condor is showing a message.");
                return FlightWindow(exe) != IntPtr.Zero;
            });
            progress("Loading the scenery and glider");
            DateTime shown = DateTime.Now;
            Wait(exe, 300, cancelled, "The flight is taking too long to load.", delegate
            {
                bool? loaded = FlightLoaded(exe);
                if (loaded == null) return (DateTime.Now - shown).TotalSeconds > 45;   // no log to go by: allow it a fair time
                return loaded.Value;
            });
        }

        private static IntPtr OpenForm(string exe, IntPtr menu, string button, string form, Func<bool> cancelled)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!Press(menu, button)) break;
                DateTime end = DateTime.Now.AddSeconds(8);
                while (DateTime.Now < end)
                {
                    if (cancelled()) throw new OperationCanceledException();
                    IntPtr f = VisibleForm(exe, form);
                    if (f != IntPtr.Zero) return f;
                    Thread.Sleep(100);
                }
            }
            throw new LessonException("Condor's \"" + button + "\" page did not open.");
        }

        private static void Wait(string exe, int seconds, Func<bool> cancelled, string failure, Func<bool> ready)
        {
            DateTime end = DateTime.Now.AddSeconds(seconds), lastSeen = DateTime.Now;
            while (DateTime.Now < end)
            {
                if (cancelled()) throw new OperationCanceledException();
                if (ready()) return;
                // Condor vanishes for a moment while it restarts itself; longer than this and it has gone.
                if (Pids(exe).Count > 0) lastSeen = DateTime.Now;
                else if ((DateTime.Now - lastSeen).TotalSeconds > 15) throw new LessonException("Condor closed unexpectedly.");
                Thread.Sleep(150);
            }
            throw new LessonException(failure);
        }
    }

    public class LessonException : Exception { public LessonException(string message) : base(message) { } }
}
