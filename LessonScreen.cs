using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CondorPreFlight
{
    // The full-screen lesson list on the instrument panel screen, and the "getting ready" page
    // that covers Condor's own menus while a lesson starts or ends. It never takes the keyboard,
    // so Condor keeps it, and it stays underneath the round corner button.
    public class LessonScreen : Form
    {
        public event Action<Lesson, bool> Chosen;   // lesson, true = watch the demonstration
        public event MethodInvoker Cancelled;

        private static readonly Color Back = Color.FromArgb(16, 24, 32);
        private static readonly Color RowBack = Color.FromArgb(30, 41, 53);
        private static readonly Color RowDown = Color.FromArgb(48, 64, 80);
        private static readonly Color Plain = Color.FromArgb(50, 62, 75);
        private static readonly Color Go = Color.FromArgb(40, 150, 90);
        private static readonly Color Watch = Color.FromArgb(45, 105, 165);
        private static readonly Color Soft = Color.FromArgb(175, 190, 205);
        private static readonly Color[] GroupColors =
        {
            Color.FromArgb(40, 150, 90), Color.FromArgb(45, 105, 165), Color.FromArgb(190, 120, 20),
            Color.FromArgb(150, 70, 150), Color.FromArgb(180, 70, 60), Color.FromArgb(30, 140, 150)
        };
        private const int RowsShown = 7;

        private class Spot { public Rectangle Area; public string Key; public MethodInvoker Action; }

        private List<Lesson> lessons = new List<Lesson>();
        private List<string> groups = new List<string>();
        private int group;
        private float scroll;          // in pixels
        private string warning = "";
        private Lesson busy;           // non-null or busyTitle set = the "getting ready" page
        private string busyTitle = "", busyLine = "", busyTip = "";
        private bool canCancel;
        private int footerTop;         // the round button lives below this line
        private int spin;
        private Timer anim = new Timer();

        private List<Spot> spots = new List<Spot>();
        private string downKey = "";
        private Point downAt;
        private float downScroll;
        private bool isDown, dragging;

        public LessonScreen()
        {
            Text = "Condor PreFlight lessons";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Back;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            anim.Interval = 60;
            anim.Tick += delegate { spin++; Invalidate(BarRect()); };
            VisibleChanged += delegate { anim.Enabled = Visible && Busy; };
        }

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        public bool Busy { get { return busyTitle.Length > 0; } }

        public void Arrange(Rectangle screen, int buttonTop)
        {
            footerTop = buttonTop - screen.Y;
            if (Bounds != screen) Bounds = screen;
            ClampScroll();
            Invalidate();
        }

        public void SetLessons(List<Lesson> all)
        {
            string was = group < groups.Count ? groups[group] : "";
            lessons = all;
            groups.Clear();
            foreach (Lesson l in all) if (GroupIndex(l.Group) < 0) groups.Add(l.Group);
            int i = GroupIndex(was);
            if (i != group) scroll = 0;
            group = Math.Max(0, i);
            ClampScroll();
            Invalidate();
        }

        private int GroupIndex(string name)
        {
            return groups.FindIndex(delegate(string g) { return string.Equals(g, name, StringComparison.CurrentCultureIgnoreCase); });
        }

        public void SetWarning(string text) { if (warning != text) { warning = text; Invalidate(); } }

        public void ShowList() { busy = null; busyTitle = ""; anim.Enabled = false; isDown = false; Invalidate(); }

        public void ShowBusy(Lesson lesson, string title, string line, string tip, bool cancel)
        {
            busy = lesson; busyTitle = title; busyLine = line; busyTip = tip; canCancel = cancel;
            isDown = false; anim.Enabled = Visible;
            Invalidate();
        }

        public void SetBusyLine(string line) { busyLine = line; Invalidate(); }

        // ---- measurements ----------------------------------------------------

        private int H { get { return ClientSize.Height; } }
        private int W { get { return ClientSize.Width; } }
        private int M { get { return Math.Max(10, H / 50); } }
        private Rectangle TabRect(int i)
        {
            int n = Math.Max(1, groups.Count), y = H / 10, h = H / 13, gap = M / 2;
            int w = Math.Min(H / 3, (W - 2 * M - gap * (n - 1)) / n);
            return new Rectangle(M + i * (w + gap), y, w, h);
        }
        private Rectangle ListRect() { int y = TabRect(0).Bottom + M; return new Rectangle(M, y, W - 2 * M, Math.Max(60, footerTop - M - y)); }
        private float RowH { get { return Math.Max(64f, ListRect().Height / (float)RowsShown); } }
        private Rectangle BarRect() { return new Rectangle(W / 4, H * 62 / 100, W / 2, Math.Max(10, H / 60)); }

        private List<Lesson> InGroup()
        {
            if (group >= groups.Count) return new List<Lesson>();
            string g = groups[group];
            return lessons.FindAll(delegate(Lesson l) { return string.Equals(l.Group, g, StringComparison.CurrentCultureIgnoreCase); });
        }

        private float MaxScroll() { return Math.Max(0, InGroup().Count * RowH - ListRect().Height); }
        private void ClampScroll() { float max = MaxScroll(); scroll = scroll < 0 || max < 1 ? 0 : Math.Min(scroll, max); }
        private void Page(int dir)
        {
            float step = Math.Max(1, (int)(ListRect().Height / RowH) - 1) * RowH;
            scroll = (float)Math.Round((scroll + dir * step) / RowH) * RowH;
            ClampScroll(); Invalidate();
        }

        // ---- drawing ----------------------------------------------------------

        private static Font F(float px, bool bold) { return new Font("Segoe UI", Math.Max(9f, px), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }

        private static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            using (GraphicsPath p = Round(r, rad)) using (Brush b = new SolidBrush(c)) g.FillPath(b, p);
        }

        private static void Write(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment h, StringAlignment v, bool wrap)
        {
            using (StringFormat sf = new StringFormat())
            using (Brush b = new SolidBrush(c))
            {
                sf.Alignment = h; sf.LineAlignment = v; sf.Trimming = StringTrimming.EllipsisCharacter;
                if (!wrap) sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(s, f, b, r, sf);
            }
        }

        private bool Held(string key) { return isDown && !dragging && downKey == key; }
        private static Color Lighter(Color c) { return Color.FromArgb(Math.Min(255, c.R + 35), Math.Min(255, c.G + 35), Math.Min(255, c.B + 35)); }

        private void Add(Rectangle r, string key, MethodInvoker action)
        {
            Spot s = new Spot(); s.Area = r; s.Key = key; s.Action = action; spots.Add(s);
        }

        private void DrawButton(Graphics g, Rectangle r, string text, Color c, string key, float px)
        {
            Fill(g, r, M * 0.6f, Held(key) ? Lighter(c) : c);
            using (Font f = F(px, true)) Write(g, text, f, Color.White, r, StringAlignment.Center, StringAlignment.Center, false);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            spots.Clear();
            if (Busy) PaintBusy(g); else PaintList(g);
        }

        private void PaintBusy(Graphics g)
        {
            int s = H / 5;
            RectangleF tile = new RectangleF((W - s) / 2f, H * 0.16f, s, s);
            Fill(g, tile, M, busy == null ? Plain : ColorOf(busy.Group));
            LessonIcon.Draw(g, busy == null ? "glider" : busy.Icon, tile);
            using (Font big = F(H * 0.062f, true)) Write(g, busyTitle, big, Color.White, new RectangleF(M, H * 0.40f, W - 2 * M, H * 0.10f), StringAlignment.Center, StringAlignment.Center, false);
            using (Font mid = F(H * 0.032f, false))
            {
                Write(g, busyLine, mid, Soft, new RectangleF(M, H * 0.51f, W - 2 * M, H * 0.07f), StringAlignment.Center, StringAlignment.Center, false);
                if (busyTip.Length > 0) Write(g, busyTip, mid, Color.White, new RectangleF(W * 0.1f, H * 0.66f, W * 0.8f, H * 0.11f), StringAlignment.Center, StringAlignment.Center, true);
            }
            Rectangle bar = BarRect();
            Fill(g, bar, bar.Height / 2f, Plain);
            float t = (spin % 60) / 60f, w = bar.Width * 0.25f;
            Region old = g.Clip;
            using (GraphicsPath p = Round(bar, bar.Height / 2f)) g.SetClip(p, CombineMode.Intersect);
            Fill(g, new RectangleF(bar.X - w + t * (bar.Width + w), bar.Y, w, bar.Height), bar.Height / 2f, Go);
            g.Clip = old;
            if (canCancel)
            {
                Rectangle c = new Rectangle((W - H / 3) / 2, (int)(H * 0.79f), H / 3, (int)(H * 0.085f));
                DrawButton(g, c, "Cancel", Plain, "cancel", H * 0.035f);
                Add(c, "cancel", delegate { if (Cancelled != null) Cancelled(); });
            }
        }

        private Color ColorOf(string groupName) { return GroupColors[Math.Max(0, GroupIndex(groupName)) % GroupColors.Length]; }

        private void PaintList(Graphics g)
        {
            using (Font big = F(H * 0.052f, true)) Write(g, "What would you like to fly?", big, Color.White, new RectangleF(M, 0, W * 0.6f, H / 10f), StringAlignment.Near, StringAlignment.Center, false);
            if (warning.Length > 0)
                using (Font f = F(H * 0.022f, true)) Write(g, warning, f, Color.FromArgb(245, 175, 70), new RectangleF(W * 0.6f, 0, W * 0.4f - M, H / 10f), StringAlignment.Far, StringAlignment.Center, true);

            if (groups.Count == 0)
            {
                using (Font f = F(H * 0.032f, false))
                    Write(g, "No lessons found.\r\nCheck that the Condor program is set correctly: round button > Admin > Settings file.", f, Soft, ListRect(), StringAlignment.Center, StringAlignment.Center, true);
                return;
            }

            for (int i = 0; i < groups.Count; i++)
            {
                Rectangle r = TabRect(i); int pick = i; string key = "tab" + i;
                Color c = i == group ? GroupColors[i % GroupColors.Length] : Plain;
                Fill(g, r, M * 0.6f, Held(key) ? Lighter(c) : c);
                float px = H * 0.034f;
                using (Font probe = F(px, true)) { float need = g.MeasureString(groups[i], probe).Width; if (need > r.Width - M) px *= (r.Width - M) / need; }
                using (Font f = F(px, true)) Write(g, groups[i], f, i == group ? Color.White : Soft, r, StringAlignment.Center, StringAlignment.Center, false);
                Add(r, key, delegate { if (group != pick) { group = pick; scroll = 0; } Invalidate(); });
            }

            List<Lesson> list = InGroup();
            Rectangle area = ListRect();
            float rowH = RowH;
            Color tint = GroupColors[group % GroupColors.Length];
            Region clip = g.Clip;
            g.SetClip(area);
            for (int i = 0; i < list.Count; i++)
            {
                float y = area.Y + i * rowH - scroll;
                if (y + rowH <= area.Y || y >= area.Bottom) continue;
                PaintRow(g, list[i], new RectangleF(area.X, y, area.Width, rowH - Math.Max(6, M / 2)), area, tint, i);
            }
            g.Clip = clip;
            PaintFooter(g, area);
        }

        private void PaintRow(Graphics g, Lesson l, RectangleF r, Rectangle area, Color tint, int i)
        {
            string key = "row" + i, watchKey = "watch" + i;
            Lesson chosen = l;
            float pad = r.Height * 0.10f, rad = M * 0.6f;
            Fill(g, r, rad, Held(key) ? RowDown : RowBack);
            RectangleF tile = new RectangleF(r.X + pad, r.Y + pad, r.Height - 2 * pad, r.Height - 2 * pad);
            Fill(g, tile, rad, tint);
            LessonIcon.Draw(g, l.Icon, tile);

            int bw = (int)Math.Min(r.Width * 0.14f, r.Height * 2.0f), gap = (int)pad;
            Rectangle fly = Rectangle.Round(new RectangleF(r.Right - pad - bw, r.Y + pad, bw, r.Height - 2 * pad));
            Rectangle see = new Rectangle(fly.X - gap - bw, fly.Y, bw, fly.Height);
            DrawButton(g, fly, "FLY", Go, key, r.Height * 0.32f);
            if (l.CanWatch) DrawButton(g, see, "WATCH", Watch, watchKey, r.Height * 0.28f);

            float x = tile.Right + pad * 2, w = see.X - pad - x;
            bool blurb = l.Blurb.Length > 0;
            using (Font f = F(r.Height * 0.38f, true))
                Write(g, l.Title, f, Color.White, new RectangleF(x, r.Y + (blurb ? r.Height * 0.07f : 0), w, blurb ? r.Height * 0.50f : r.Height), StringAlignment.Near, StringAlignment.Center, false);
            if (blurb)
                using (Font f = F(r.Height * 0.25f, false))
                    Write(g, l.Blurb, f, Soft, new RectangleF(x, r.Y + r.Height * 0.55f, w, r.Height * 0.38f), StringAlignment.Near, StringAlignment.Center, false);

            // Touching anywhere on the row flies it; WATCH is checked first because it is on top.
            if (l.CanWatch) Add(Rectangle.Intersect(see, area), watchKey, delegate { Pick(chosen, true); });
            Add(Rectangle.Intersect(Rectangle.Round(r), area), key, delegate { Pick(chosen, false); });
        }

        private void Pick(Lesson l, bool watch) { if (Chosen != null) Chosen(l, watch); }

        private void PaintFooter(Graphics g, Rectangle area)
        {
            int h = Math.Min(H - footerTop - M, H / 12);
            if (MaxScroll() > 1)
            {
                Rectangle up = new Rectangle(M, footerTop, h * 2, h), down = new Rectangle(M + h * 2 + M / 2, footerTop, h * 2, h);
                bool canUp = scroll > 1, canDown = scroll < MaxScroll() - 1;
                DrawArrow(g, up, true, canUp, "up"); DrawArrow(g, down, false, canDown, "down");
                Add(up, "up", delegate { Page(-1); }); Add(down, "down", delegate { Page(1); });
            }
        }

        private void DrawArrow(Graphics g, Rectangle r, bool up, bool on, string key)
        {
            Fill(g, r, M * 0.6f, on && Held(key) ? Lighter(Plain) : on ? Plain : RowBack);
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, s = r.Height * 0.22f * (up ? 1 : -1);
            using (Brush b = new SolidBrush(on ? Color.White : Plain))
                g.FillPolygon(b, new PointF[] { new PointF(cx, cy - s), new PointF(cx + Math.Abs(s) * 1.5f, cy + s), new PointF(cx - Math.Abs(s) * 1.5f, cy + s) });
        }

        // ---- touch and mouse --------------------------------------------------

        private const int WM_MOUSEACTIVATE = 0x0021, WM_POINTERUPDATE = 0x0245, WM_POINTERDOWN = 0x0246, WM_POINTERUP = 0x0247, WM_POINTERACTIVATE = 0x024B, WM_POINTERCAPTURECHANGED = 0x024C;

        // Touches are taken directly, as the corner button does, and not passed on as mouse clicks.
        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_MOUSEACTIVATE: m.Result = (IntPtr)3; return;
                case WM_POINTERACTIVATE: m.Result = (IntPtr)3; return;
                case WM_POINTERDOWN: Down(PointerAt(m)); m.Result = IntPtr.Zero; return;
                case WM_POINTERUPDATE: Moved(PointerAt(m)); m.Result = IntPtr.Zero; return;
                case WM_POINTERUP: Up(PointerAt(m)); m.Result = IntPtr.Zero; return;
                case WM_POINTERCAPTURECHANGED: isDown = false; Invalidate(); m.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref m);
        }

        private Point PointerAt(Message m)
        {
            int lp = unchecked((int)(long)m.LParam);
            return PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
        }

        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Down(e.Location); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Moved(e.Location); }
        protected override void OnMouseUp(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Up(e.Location); }
        protected override void OnMouseWheel(MouseEventArgs e) { if (!Busy) { scroll -= Math.Sign(e.Delta) * RowH; ClampScroll(); Invalidate(); } }

        private Spot SpotAt(Point p)
        {
            foreach (Spot s in spots) if (s.Area.Contains(p)) return s;
            return null;
        }

        private void Down(Point p)
        {
            Spot s = SpotAt(p);
            isDown = true; dragging = false; downAt = p; downScroll = scroll; downKey = s == null ? "" : s.Key;
            Invalidate();
        }

        private void Moved(Point p)
        {
            if (!isDown || Busy) return;
            int dy = p.Y - downAt.Y;
            if (!dragging && Math.Abs(dy) > H / 45 && ListRect().Contains(downAt)) { dragging = true; downAt = p; dy = 0; }
            if (dragging) { scroll = downScroll - dy; ClampScroll(); Invalidate(); }
        }

        private void Up(Point p)
        {
            if (!isDown) return;
            isDown = false;
            Invalidate();
            if (dragging) return;
            Spot s = SpotAt(p);
            // Only counts if the finger came up on the thing it went down on.
            if (s != null && s.Key == downKey) { Log.Write("lesson screen: " + s.Key); s.Action(); }
        }

        protected override void Dispose(bool disposing) { if (disposing) anim.Dispose(); base.Dispose(disposing); }
    }

    // Simple white line pictures, drawn rather than loaded so there are no image files to lose.
    public static class LessonIcon
    {
        public static readonly string[] Names =
        {
            "glider", "stick", "check", "turn", "winch", "tow", "landing", "warning", "thermal", "ridge",
            "wave", "cloud", "compass", "flag", "field", "spin", "loop", "star"
        };

        public static void Draw(Graphics g, string name, RectangleF r)
        {
            GraphicsState st = g.Save();
            float s = Math.Min(r.Width, r.Height) / 100f;
            g.TranslateTransform(r.X + (r.Width - 100 * s) / 2, r.Y + (r.Height - 100 * s) / 2);
            g.ScaleTransform(s, s);
            using (Pen p = new Pen(Color.White, 7))
            using (Pen thin = new Pen(Color.White, 4))
            using (Brush b = new SolidBrush(Color.White))
            {
                p.StartCap = p.EndCap = thin.StartCap = thin.EndCap = LineCap.Round; p.LineJoin = thin.LineJoin = LineJoin.Round;
                switch (name)
                {
                    case "stick":
                        g.DrawArc(p, 26, 62, 48, 34, 180, 180); g.DrawLine(p, 50, 64, 50, 34); g.FillEllipse(b, 40, 14, 20, 24);
                        Arrow(g, thin, 32, 44, 12, 44); Arrow(g, thin, 68, 44, 88, 44);
                        break;
                    case "check":
                        g.DrawRectangle(p, 22, 20, 56, 66); g.FillRectangle(b, 38, 12, 24, 14);
                        g.DrawLines(p, new Point[] { new Point(35, 56), new Point(46, 68), new Point(66, 42) });
                        break;
                    case "turn":
                        g.DrawArc(p, 20, 26, 56, 56, 100, 230); Arrow(g, p, 66, 33, 80, 52);
                        break;
                    case "winch":
                        g.DrawLine(thin, 8, 86, 92, 86); g.DrawEllipse(p, 12, 62, 22, 22); g.DrawLine(thin, 30, 65, 66, 34);
                        Plane(g, p, 74, 27, 0.42f, 45);
                        break;
                    case "tow":
                        Plane(g, p, 72, 30, 0.40f, 60); g.DrawLine(thin, 38, 62, 58, 42); Plane(g, p, 28, 68, 0.40f, 60);
                        break;
                    case "landing":
                        g.DrawLine(p, 10, 84, 90, 84); Arrow(g, p, 18, 24, 72, 66);
                        break;
                    case "warning":
                        g.DrawPolygon(p, new Point[] { new Point(50, 14), new Point(90, 84), new Point(10, 84) });
                        g.DrawLine(p, 50, 40, 50, 58); g.FillEllipse(b, 45, 67, 10, 10);
                        break;
                    case "thermal":
                        Cloud(g, b, 50, 24, 1f); Arrow(g, p, 50, 90, 50, 48); Arrow(g, thin, 26, 86, 26, 58); Arrow(g, thin, 74, 86, 74, 58);
                        break;
                    case "cloud":
                        Cloud(g, b, 50, 34, 1.25f);
                        g.DrawLine(p, 32, 62, 26, 82); g.DrawLine(p, 52, 62, 46, 82); g.DrawLine(p, 72, 62, 66, 82);
                        break;
                    case "ridge":
                        g.FillPolygon(b, new Point[] { new Point(34, 88), new Point(68, 40), new Point(94, 88) });
                        g.DrawLines(p, new Point[] { new Point(10, 70), new Point(28, 66), new Point(50, 34) }); Arrow(g, p, 40, 48, 56, 20);
                        break;
                    case "wave":
                        for (int i = 0; i < 3; i++) g.DrawBezier(p, 10, 34 + i * 20, 36, 4 + i * 20, 62, 64 + i * 20, 90, 28 + i * 20);
                        break;
                    case "compass":
                        g.DrawEllipse(p, 14, 14, 72, 72);
                        g.FillPolygon(b, new Point[] { new Point(66, 30), new Point(56, 56), new Point(34, 70), new Point(44, 44) });
                        break;
                    case "flag":
                        g.DrawLine(p, 28, 14, 28, 90);
                        g.FillPolygon(b, new Point[] { new Point(32, 16), new Point(84, 32), new Point(32, 52) });
                        break;
                    case "field":
                        g.DrawPolygon(p, new Point[] { new Point(30, 52), new Point(70, 52), new Point(92, 88), new Point(8, 88) });
                        g.DrawLine(thin, 45, 54, 37, 86); g.DrawLine(thin, 56, 54, 64, 86); Arrow(g, p, 50, 10, 50, 40);
                        break;
                    case "spin":
                        g.DrawArc(p, 22, 8, 56, 22, 160, 300); g.DrawArc(p, 28, 28, 44, 20, 160, 300); g.DrawArc(p, 34, 46, 32, 18, 160, 300);
                        Arrow(g, p, 50, 64, 50, 92);
                        break;
                    case "loop":
                        g.DrawEllipse(p, 26, 12, 54, 58); g.DrawLine(p, 8, 70, 54, 70); Arrow(g, p, 54, 70, 92, 70);
                        break;
                    case "star":
                        PointF[] pts = new PointF[10];
                        for (int i = 0; i < 10; i++)
                        {
                            double a = -Math.PI / 2 + i * Math.PI / 5, rad = i % 2 == 0 ? 42 : 18;
                            pts[i] = new PointF((float)(50 + rad * Math.Cos(a)), (float)(53 + rad * Math.Sin(a)));
                        }
                        g.FillPolygon(b, pts);
                        break;
                    default:
                        Plane(g, p, 50, 50, 0.95f, 35);
                        break;
                }
            }
            g.Restore(st);
        }

        // A glider from above, nose up, turned clockwise by the given angle.
        private static void Plane(Graphics g, Pen like, float x, float y, float scale, float angle)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(x, y); g.RotateTransform(angle); g.ScaleTransform(scale, scale);
            using (Pen p = new Pen(Color.White, like.Width * 1.2f))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                g.DrawLine(p, 0, -34, 0, 36); g.DrawLine(p, -46, -10, 46, -10); g.DrawLine(p, -15, 35, 15, 35);
            }
            g.Restore(st);
        }

        private static void Arrow(Graphics g, Pen p, float x1, float y1, float x2, float y2)
        {
            g.DrawLine(p, x1, y1, x2, y2);
            double a = Math.Atan2(y2 - y1, x2 - x1), h = p.Width * 2.2;
            for (int k = -1; k <= 1; k += 2)
                g.DrawLine(p, x2, y2, (float)(x2 - h * Math.Cos(a + k * 0.65)), (float)(y2 - h * Math.Sin(a + k * 0.65)));
        }

        private static void Cloud(Graphics g, Brush b, float cx, float cy, float s)
        {
            g.FillEllipse(b, cx - 34 * s, cy - 8 * s, 28 * s, 24 * s); g.FillEllipse(b, cx - 18 * s, cy - 18 * s, 34 * s, 34 * s);
            g.FillEllipse(b, cx + 4 * s, cy - 10 * s, 30 * s, 26 * s); g.FillRectangle(b, cx - 22 * s, cy + 2 * s, 42 * s, 14 * s);
        }
    }
}
