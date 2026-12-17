using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace CondorPreFlight
{
    // Admin > Add / edit lessons: the club's own lessons, with Add / Change / Remove.
    public class LessonListDialog : Form
    {
        private Settings settings;
        private Rectangle area;
        private ListBox box;
        private List<Lesson> club = new List<Lesson>();
        private Button change, remove;

        public LessonListDialog(Settings s, Rectangle area)
        {
            settings = s; this.area = area;
            Ui.Prepare(this, "Club lessons", area, 1.15, 0.80);
            float px = area.Height / 30f;
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill; t.Padding = new Padding(8); t.ColumnCount = 4; t.RowCount = 3;
            for (int c = 0; c < 4; c++) t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 15)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 70)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 15));

            Label help = Ui.Label("Lessons the club has added. The ones that come with Condor are always listed too.", px * 0.62f);
            t.Controls.Add(help, 0, 0); t.SetColumnSpan(help, 4);

            box = new ListBox();
            box.Dock = DockStyle.Fill; box.IntegralHeight = false; box.BorderStyle = BorderStyle.None;
            box.BackColor = Color.FromArgb(30, 41, 53); box.ForeColor = Color.White;
            box.Font = new Font("Segoe UI", px * 0.85f, FontStyle.Regular, GraphicsUnit.Pixel);
            box.SelectedIndexChanged += delegate { Enable(); };
            box.DoubleClick += delegate { Edit(Selected()); };
            t.Controls.Add(box, 0, 1); t.SetColumnSpan(box, 4);

            Button add = Ui.Button("Add", px, Ui.Go), close = Ui.Button("Close", px, Ui.Plain);
            change = Ui.Button("Change", px, Ui.Plain); remove = Ui.Button("Remove", px, Ui.Plain);
            add.Click += delegate { Edit(null); };
            change.Click += delegate { Edit(Selected()); };
            remove.Click += delegate { Remove(Selected()); };
            close.Click += delegate { DialogResult = DialogResult.OK; };
            t.Controls.Add(add, 0, 2); t.Controls.Add(change, 1, 2); t.Controls.Add(remove, 2, 2); t.Controls.Add(close, 3, 2);
            Controls.Add(t);
            Fill("");
        }

        private Lesson Selected() { return box.SelectedIndex < 0 ? null : club[box.SelectedIndex]; }
        private void Enable() { change.Enabled = remove.Enabled = box.SelectedIndex >= 0; }

        private void Fill(string select)
        {
            club = LessonStore.LoadClub();
            box.Items.Clear();
            foreach (Lesson l in club)
            {
                box.Items.Add(l.Group + "  -  " + l.Title + (File.Exists(l.File) ? "" : "   (file missing)"));
                if (l.IniPath == select) box.SelectedIndex = box.Items.Count - 1;
            }
            Enable();
        }

        private void Edit(Lesson l)
        {
            using (LessonEditDialog d = new LessonEditDialog(settings, l, area))
                if (d.ShowDialog(this) == DialogResult.OK) Fill(d.SavedAs);
        }

        private void Remove(Lesson l)
        {
            if (l == null) return;
            if (MessageBox.Show(this, "Remove \"" + l.Title + "\" from the lesson list?\r\n\r\nThe original flight plan in Condor is not touched.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { LessonStore.Delete(l); }
            catch (Exception ex) { MessageBox.Show(this, "Could not remove it: " + ex.Message, Text); }
            Fill("");
        }
    }

    // One club lesson: the Condor file behind it, its name, group, picture and description.
    public class LessonEditDialog : Form
    {
        public string SavedAs = "";
        private Settings settings;
        private Lesson lesson;
        private string source = "", icon;
        private TextBox title, blurb;
        private ComboBox group;
        private Label file, message;
        private Panel icons;

        public LessonEditDialog(Settings s, Lesson existing, Rectangle area)
        {
            settings = s;
            lesson = existing ?? new Lesson();
            Ui.Prepare(this, existing == null ? "Add a lesson" : "Change lesson", area, 1.20, 0.86);
            float px = area.Height / 34f;
            icon = existing == null ? "star" : lesson.Icon;
            if (existing != null) source = lesson.File;

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill; t.Padding = new Padding(10); t.ColumnCount = 3; t.RowCount = 7;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
            float[] rows = { 13, 11, 11, 13, 28, 11, 13 };
            foreach (float r in rows) t.RowStyles.Add(new RowStyle(SizeType.Percent, r));

            Caption(t, "Condor file", 0, px);
            file = Ui.Label("", px * 0.75f); file.TextAlign = ContentAlignment.MiddleLeft; file.AutoEllipsis = true;
            t.Controls.Add(file, 1, 0);
            Button choose = Ui.Button("Choose...", px * 0.9f, Ui.Plain);
            choose.Click += delegate { Choose(); };
            t.Controls.Add(choose, 2, 0);

            Caption(t, "Name", 1, px);
            title = Box(px, 60); title.Text = lesson.Title; t.Controls.Add(title, 1, 1); t.SetColumnSpan(title, 2);

            Caption(t, "Group", 2, px);
            group = new ComboBox();
            group.Font = new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel);
            group.Anchor = AnchorStyles.Left | AnchorStyles.Right; group.MaxLength = 24;
            group.Items.Add(LessonStore.DefaultGroup);
            foreach (Lesson l in LessonStore.Load(s.CondorExe)) if (!group.Items.Contains(l.Group)) group.Items.Add(l.Group);
            group.Text = existing == null ? LessonStore.DefaultGroup : lesson.Group;
            t.Controls.Add(group, 1, 2); t.SetColumnSpan(group, 2);

            Caption(t, "Description", 3, px);
            blurb = Box(px * 0.85f, 120); blurb.Text = lesson.Blurb; t.Controls.Add(blurb, 1, 3); t.SetColumnSpan(blurb, 2);

            Caption(t, "Picture", 4, px);
            icons = new Panel(); icons.Dock = DockStyle.Fill;
            icons.Paint += PaintIcons;
            icons.Resize += delegate { icons.Invalidate(); };
            icons.MouseDown += delegate(object o, MouseEventArgs e)
            {
                for (int i = 0; i < LessonIcon.Names.Length; i++) if (IconRect(i).Contains(e.Location)) { icon = LessonIcon.Names[i]; icons.Invalidate(); }
            };
            t.Controls.Add(icons, 1, 4); t.SetColumnSpan(icons, 2);

            message = Ui.Label("", px * 0.75f); message.ForeColor = Color.FromArgb(245, 175, 70);
            t.Controls.Add(message, 0, 5); t.SetColumnSpan(message, 3);

            TableLayoutPanel foot = new TableLayoutPanel();
            foot.Dock = DockStyle.Fill; foot.Margin = Padding.Empty; foot.ColumnCount = 2; foot.RowCount = 1;
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            foot.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Button save = Ui.Button("Save", px, Ui.Go), cancel = Ui.Button("Cancel", px, Ui.Plain);
            save.Click += delegate { SaveLesson(); };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            foot.Controls.Add(save, 0, 0); foot.Controls.Add(cancel, 1, 0);
            t.Controls.Add(foot, 0, 6); t.SetColumnSpan(foot, 3);
            Controls.Add(t);
            CancelButton = cancel;
            ShowFile();
        }

        private static void Caption(TableLayoutPanel t, string text, int row, float px)
        {
            Label l = Ui.Label(text, px * 0.85f); l.TextAlign = ContentAlignment.MiddleLeft;
            t.Controls.Add(l, 0, row);
        }

        private static TextBox Box(float px, int max)
        {
            TextBox b = new TextBox();
            b.Font = new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel);
            b.Anchor = AnchorStyles.Left | AnchorStyles.Right; b.MaxLength = max;
            return b;
        }

        private void ShowFile()
        {
            file.Text = source.Length == 0 ? "Choose a flight plan saved in Condor" : Path.GetFileName(source);
            string missing = source.Length > 0 && source.EndsWith(".fpl", StringComparison.OrdinalIgnoreCase) ? LessonStore.MissingScenery(source, settings.CondorExe) : "";
            message.Text = missing.Length > 0 ? "This flight plan needs the \"" + missing + "\" scenery, which is not installed on this PC." : "";
        }

        private void Choose()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Choose a Condor flight plan or recorded lesson";
                d.Filter = "Flight plans and recordings (*.fpl, *.rpy)|*.fpl;*.rpy";
                string plans = Path.Combine(Path.GetDirectoryName(settings.CondorPilotsDir.TrimEnd('\\')) ?? "", "FlightPlans");
                if (Directory.Exists(plans)) d.InitialDirectory = plans;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                source = d.FileName;
            }
            if (title.Text.Trim().Length == 0) title.Text = Path.GetFileNameWithoutExtension(source);
            if (blurb.Text.Trim().Length == 0 && source.EndsWith(".fpl", StringComparison.OrdinalIgnoreCase)) blurb.Text = LessonStore.DescribePlan(source);
            ShowFile();
        }

        private void SaveLesson()
        {
            string ext = source.Length == 0 ? "" : Path.GetExtension(source).ToLowerInvariant();
            if (ext != ".fpl" && ext != ".rpy") { message.Text = "Choose the Condor flight plan first."; return; }
            if (!File.Exists(source)) { message.Text = "That file can no longer be found. Choose it again."; return; }
            if (title.Text.Trim().Length == 0) { message.Text = "Give the lesson a name."; title.Focus(); return; }
            lesson.Title = title.Text;
            lesson.Group = group.Text.Trim().Length == 0 ? LessonStore.DefaultGroup : group.Text;
            lesson.Blurb = blurb.Text; lesson.Icon = icon;
            try { LessonStore.Save(lesson, source); }
            catch (Exception ex) { message.Text = "Could not save: " + ex.Message; return; }
            SavedAs = lesson.IniPath;
            DialogResult = DialogResult.OK;
        }

        private Rectangle IconRect(int i)
        {
            int across = (LessonIcon.Names.Length + 1) / 2, gap = 6;
            int s = Math.Max(10, Math.Min((icons.ClientSize.Width - gap * (across + 1)) / across, (icons.ClientSize.Height - gap * 3) / 2));
            return new Rectangle(gap + (i % across) * (s + gap), gap + (i / across) * (s + gap), s, s);
        }

        private void PaintIcons(object sender, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (Brush on = new SolidBrush(Ui.Go)) using (Brush off = new SolidBrush(Ui.Plain))
                for (int i = 0; i < LessonIcon.Names.Length; i++)
                {
                    Rectangle r = IconRect(i);
                    e.Graphics.FillRectangle(LessonIcon.Names[i] == icon ? on : off, r);
                    LessonIcon.Draw(e.Graphics, LessonIcon.Names[i], r);
                }
        }
    }
}
