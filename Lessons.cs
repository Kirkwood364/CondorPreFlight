using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace CondorPreFlight
{
    public enum LessonKind
    {
        Condor,     // in one of the groups Condor came with, in its FlightSchool folder
        Recorded,   // a Condor replay (.rpy) added by the club
        Plan        // added by the club from a Condor flight plan (.fpl)
    }

    public class Lesson
    {
        public LessonKind Kind;
        public string Title = "", Group = "", Icon = "glider", Blurb = "";
        public string File = "";        // the .rpy or .fpl
        public string IniPath = "";     // club lessons only: where its details are kept
        public bool CanWatch { get { return Kind != LessonKind.Plan; } }
    }

    // The lessons on offer: the club's own (kept in a Lessons folder next to the program,
    // one small .ini plus a copy of the Condor file each) followed by Condor's.
    public static class LessonStore
    {
        public const string DefaultGroup = "Club lessons";
        // A club recording is lent to Condor's Basic group under this name while it is being used,
        // because Condor does not show lesson groups it did not come with.
        private const string Borrowed = "zz Club lesson";
        private static readonly string[] GroupOrder = { "Basic", "Intermediate", "Advanced", "Acro" };

        public static string Dir { get { return Path.Combine(Settings.BaseDir, "Lessons"); } }

        // Clearer names, pictures and one-line descriptions for the lessons that come with Condor.
        private static readonly string[][] Known =
        {
            new string[] { "Preflight check procedure", "Pre-flight checks", "check", "Get to know the cockpit, controls and instruments before you fly." },
            new string[] { "Effects of controls", "Effects of controls", "stick", "What the stick and rudder pedals do to the glider." },
            new string[] { "Turns", "Turns", "turn", "Smooth, balanced turns using the stick and rudder together." },
            new string[] { "Winch launching", "Winch launching", "winch", "Take off on the winch, climb, and release the cable." },
            new string[] { "Aerotow launching", "Aerotow launching", "tow", "Take off behind a tug aircraft and follow it up to height." },
            new string[] { "Traffic pattern and landing", "Circuit and landing", "landing", "Fly the circuit around the airfield, then approach and land." },
            new string[] { "Winch launch emergency", "Winch launch failure", "warning", "What to do when the winch launch goes wrong." },
            new string[] { "Thermal soaring", "Thermal soaring", "thermal", "Find rising air under the clouds and circle up in it." },
            new string[] { "Ridge soaring", "Ridge soaring", "ridge", "Stay up in the wind blowing over a hill or ridge." },
            new string[] { "Wave enterance", "Getting into wave", "wave", "Find and climb into the smooth lift downwind of mountains." },
            new string[] { "Wave riding", "Wave flying", "wave", "Use wave lift to climb high and travel." },
            new string[] { "Upslope winds", "Upslope winds", "ridge", "Use the warm air that rises up sunny slopes." },
            new string[] { "Outlanding", "Field landing", "field", "Choose a field and land safely away from the airfield." },
            new string[] { "Adverse weather areas", "Difficult weather", "cloud", "Cope with poor weather areas on a cross-country flight." },
            new string[] { "Navigation and PDA options", "Navigation", "compass", "Find your way around a task using the moving map." },
            new string[] { "McCready theory and final glide", "Speed to fly and final glide", "flag", "Choose the right speed, and judge the glide home." },
            new string[] { "High performance gliders", "High performance gliders", "glider", "Fly one of the best-performing gliders in Condor." },
            new string[] { "Stalls and spins", "Stalls and spins", "spin", "Recognise a stall or a spin, and recover from it." },
            new string[] { "Loops and cuban eights", "Loops and Cuban eights", "loop", "Fly your first aerobatic figures." }
        };

        public static List<Lesson> Load(string condorExe)
        {
            List<Lesson> all = LoadClub();
            try
            {
                string school = CondorControl.SchoolDir(condorExe);
                if (school.Length == 0 || !Directory.Exists(school)) return all;
                List<string> groups = new List<string>(GroupOrder);
                foreach (string d in Directory.GetDirectories(school))
                {
                    string n = Path.GetFileName(d);
                    if (!groups.Exists(delegate(string g) { return string.Equals(g, n, StringComparison.OrdinalIgnoreCase); })) groups.Add(n);
                }
                foreach (string g in groups)
                {
                    string d = Path.Combine(school, g);
                    if (!Directory.Exists(d)) continue;
                    string[] files = Directory.GetFiles(d, "*.rpy");
                    Array.Sort(files, ByNumberThenName);
                    foreach (string f in files)
                        if (!string.Equals(Path.GetFileNameWithoutExtension(f), Borrowed, StringComparison.OrdinalIgnoreCase)) all.Add(FromCondor(f, g));
                }
            }
            catch (Exception ex) { Log.Write("Could not read Condor's lessons: " + ex.Message); }
            return all;
        }

        private static int ByNumberThenName(string a, string b)
        {
            a = Path.GetFileNameWithoutExtension(a); b = Path.GetFileNameWithoutExtension(b);
            int na = LeadingNumber(a), nb = LeadingNumber(b);
            return na != nb ? na.CompareTo(nb) : string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
        }

        private static int LeadingNumber(string s)
        {
            Match m = Regex.Match(s, @"^\s*(\d{1,6})");
            return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : int.MaxValue;
        }

        private static Lesson FromCondor(string file, string group)
        {
            Lesson l = new Lesson();
            // Condor only opens the groups it came with. Recordings in any other folder here
            // are handed to it the same way as the club's own.
            bool its = Array.Exists(GroupOrder, delegate(string g) { return string.Equals(g, group, StringComparison.OrdinalIgnoreCase); });
            l.Kind = its ? LessonKind.Condor : LessonKind.Recorded; l.File = file; l.Group = group;
            string bare = Regex.Replace(Path.GetFileNameWithoutExtension(file), @"^\s*\d+[\s._-]*", "");
            l.Title = bare;
            foreach (string[] k in Known)
                if (string.Equals(k[0], bare, StringComparison.OrdinalIgnoreCase)) { l.Title = k[1]; l.Icon = k[2]; l.Blurb = k[3]; return l; }
            return l;
        }

        // ---- the club's own lessons ------------------------------------------

        public static List<Lesson> LoadClub()
        {
            List<Lesson> list = new List<Lesson>();
            try
            {
                if (!Directory.Exists(Dir)) return list;
                foreach (string ini in Directory.GetFiles(Dir, "*.ini"))
                {
                    try
                    {
                        IniFile f = IniFile.Load(ini);
                        string file = f.Get("Lesson", "File", "");
                        if (file.Length == 0) continue;
                        Lesson l = new Lesson();
                        l.IniPath = ini;
                        l.File = Path.Combine(Dir, file);
                        l.Kind = file.EndsWith(".rpy", StringComparison.OrdinalIgnoreCase) ? LessonKind.Recorded : LessonKind.Plan;
                        l.Title = f.Get("Lesson", "Title", Path.GetFileNameWithoutExtension(ini));
                        l.Group = f.Get("Lesson", "Group", DefaultGroup);
                        l.Icon = f.Get("Lesson", "Icon", "glider");
                        l.Blurb = f.Get("Lesson", "Description", "");
                        list.Add(l);
                    }
                    catch (Exception ex) { Log.Write("Skipped lesson " + Path.GetFileName(ini) + ": " + ex.Message); }
                }
                list.Sort(delegate(Lesson a, Lesson b)
                {
                    int g = string.Compare(a.Group, b.Group, StringComparison.CurrentCultureIgnoreCase);
                    if (g != 0) return g;
                    int na = LeadingNumber(a.Title), nb = LeadingNumber(b.Title);
                    return na != nb ? na.CompareTo(nb) : string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase);
                });
            }
            catch (Exception ex) { Log.Write("Could not read the club lessons: " + ex.Message); }
            return list;
        }

        // Saves a club lesson, taking our own copy of the Condor file so that later
        // changes to the original do not alter the lesson.
        public static void Save(Lesson l, string sourceFile)
        {
            Directory.CreateDirectory(Dir);
            string ext = Path.GetExtension(sourceFile).ToLowerInvariant();
            if (l.IniPath.Length == 0)
            {
                string stem = Regex.Replace(l.Title, @"[^A-Za-z0-9]+", "-").Trim('-').ToLowerInvariant();
                if (stem.Length == 0) stem = "lesson";
                if (stem.Length > 40) stem = stem.Substring(0, 40);
                string name = stem;
                for (int i = 2; File.Exists(Path.Combine(Dir, name + ".ini")); i++) name = stem + "-" + i;
                l.IniPath = Path.Combine(Dir, name + ".ini");
            }
            string copy = Path.ChangeExtension(l.IniPath, ext);
            if (!string.Equals(Path.GetFullPath(copy), Path.GetFullPath(sourceFile), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(sourceFile, copy, true);
                File.SetAttributes(copy, FileAttributes.Normal);
            }
            IniFile f = File.Exists(l.IniPath) ? IniFile.Load(l.IniPath) : IniFile.NewUtf8(l.IniPath);
            f.Set("Lesson", "Title", OneLine(l.Title));
            f.Set("Lesson", "Group", OneLine(l.Group));
            f.Set("Lesson", "Icon", l.Icon);
            f.Set("Lesson", "Description", OneLine(l.Blurb));
            f.Set("Lesson", "File", Path.GetFileName(copy));
            f.Save();
            // Changed from a flight plan to a recording (or back): drop the old copy.
            if (l.File.Length > 0 && File.Exists(l.File) && InOurFolder(l.File) && !string.Equals(Path.GetFullPath(l.File), Path.GetFullPath(copy), StringComparison.OrdinalIgnoreCase)) File.Delete(l.File);
            l.File = copy;
            l.Kind = ext == ".rpy" ? LessonKind.Recorded : LessonKind.Plan;
        }

        public static void Delete(Lesson l)
        {
            if (l.IniPath.Length == 0) return;
            File.Delete(l.IniPath);
            if (InOurFolder(l.File) && File.Exists(l.File)) File.Delete(l.File);
        }

        private static bool InOurFolder(string file)
        {
            return string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFullPath(Dir), StringComparison.OrdinalIgnoreCase);
        }

        private static string OneLine(string s) { return Regex.Replace(s, @"\s+", " ").Trim(); }

        // ---- flight plans ----------------------------------------------------

        // "ASW20 from Burn GC", as a starting point for the description. "" if it cannot be read.
        public static string DescribePlan(string fpl)
        {
            try
            {
                IniFile f = IniFile.Load(fpl);
                string plane = f.Get("Plane", "Name", ""), from = f.Get("Task", "TPName0", "");
                if (plane.Length == 0) return from.Length == 0 ? "" : "From " + from + ".";
                return plane + (from.Length == 0 ? "." : " from " + from + ".");
            }
            catch { return ""; }
        }

        // The scenery a flight plan needs, if Condor does not have it ("" = fine, or cannot tell).
        public static string MissingScenery(string fpl, string condorExe)
        {
            try
            {
                string land = IniFile.Load(fpl).Get("Task", "Landscape", "");
                if (land.Length == 0 || condorExe.Length == 0) return "";
                string root = Path.Combine(Path.GetDirectoryName(condorExe), "Landscapes");
                return !Directory.Exists(root) || Directory.Exists(Path.Combine(root, land)) ? "" : land;
            }
            catch { return ""; }
        }

        // A lesson borrows the pilot's "current flight plan" file. Their own plan is set aside
        // first and put back when the lesson ends (or next time we start, if it never did).
        private static string SetAsidePlan { get { return Path.Combine(Path.Combine(Settings.BaseDir, "Backups"), "Set aside flight plan.fpl"); } }
        private static string SetAsideNote { get { return Path.ChangeExtension(SetAsidePlan, ".txt"); } }

        public static void SetOwnPlanAside(string current)
        {
            if (!File.Exists(current) || File.Exists(SetAsideNote)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(SetAsidePlan));
            File.Copy(current, SetAsidePlan, true);
            File.WriteAllText(SetAsideNote, current);
        }

        public static void PutOwnPlanBack()
        {
            try
            {
                if (!File.Exists(SetAsideNote)) return;
                string to = File.ReadAllText(SetAsideNote).Trim();
                if (File.Exists(SetAsidePlan) && Directory.Exists(Path.GetDirectoryName(to))) File.Copy(SetAsidePlan, to, true);
                File.Delete(SetAsideNote);
            }
            catch (Exception ex) { Log.Write("Could not put the pilot's own flight plan back: " + ex.Message); }
        }

        // ---- club recordings -------------------------------------------------

        private static string BorrowedPath(string condorExe, string ext) { return Path.Combine(Path.Combine(CondorControl.SchoolDir(condorExe), "Basic"), Borrowed + ext); }

        public static string PlaceInSchool(Lesson l, string condorExe)
        {
            if (!File.Exists(l.File)) throw new LessonException("The recording for this lesson is missing.");
            try
            {
                string to = BorrowedPath(condorExe, ".rpy");
                File.Copy(l.File, to, true);
                File.SetAttributes(to, FileAttributes.Normal);
                return to;
            }
            catch (Exception ex) { throw new LessonException("The recording could not be handed to Condor: " + ex.Message); }
        }

        public static void ClearBorrowed(string condorExe)
        {
            try
            {
                string f = BorrowedPath(condorExe, ".rpy");
                if (condorExe.Length > 0 && File.Exists(f)) File.Delete(f);
            }
            catch (Exception ex) { Log.Write("Could not tidy up after a recording: " + ex.Message); }
        }
    }
}
