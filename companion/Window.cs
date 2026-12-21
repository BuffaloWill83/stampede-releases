// Stampede Companion 3 (Buffalo Studios): the window, in Stampede's liquid-glass look. Everything is sized from the
// screen's own scale, so it's the same size to the eye on a 1080p and a 4K screen.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;

namespace StampedeCompanion
{
    static class Look
    {
        public static float S = 1f;                                   // 1 = 100%, 2.5 = 250%
        public static readonly Color Orange = Color.FromArgb(242, 107, 29), Amber = Color.FromArgb(255, 178, 58), Text = Color.FromArgb(243, 238, 233),
            Muted = Color.FromArgb(184, 174, 167), Green = Color.FromArgb(143, 224, 176), Dark = Color.FromArgb(42, 18, 5);
        public static int Px(float v) { return (int)Math.Round(v * S); }
        public static Font F(float px, bool bold) { return new Font(bold ? "Segoe UI Semibold" : "Segoe UI", px * S, FontStyle.Regular, GraphicsUnit.Pixel); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Nice(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; }

        static void Glow(Graphics g, float cx, float cy, float r, Color c)
        {
            using (var p = new GraphicsPath())
            {
                p.AddEllipse(cx - r, cy - r, r * 2, r * 2);
                using (var b = new PathGradientBrush(p) { CenterColor = c, SurroundColors = new[] { Color.FromArgb(0, c) } }) { b.SetSigmaBellShape(1f); g.FillPath(b, p); }
            }
        }

        public static void Backdrop(Graphics g, Size z)
        {
            using (var b = new LinearGradientBrush(new Rectangle(0, 0, z.Width, z.Height + 1), Color.FromArgb(22, 17, 21), Color.FromArgb(12, 11, 13), 90f)) g.FillRectangle(b, 0, 0, z.Width, z.Height);
            Glow(g, z.Width * .30f, z.Height * 1.02f, z.Width * .62f, Color.FromArgb(92, 242, 107, 29));
            Glow(g, z.Width * 1.0f, z.Height * .30f, z.Width * .55f, Color.FromArgb(70, 118, 72, 190));
            Glow(g, 0, 0, z.Width * .40f, Color.FromArgb(38, 255, 150, 60));
        }

        public static void Card(Graphics g, Rectangle r)
        {
            var f = new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1);
            using (var p = Round(f, 18 * S))
            {
                using (var b = new LinearGradientBrush(new RectangleF(f.X, f.Y - 1, f.Width, f.Height + 2), Color.FromArgb(30, 255, 255, 255), Color.FromArgb(9, 255, 255, 255), 90f)) g.FillPath(b, p);
                using (var b = new LinearGradientBrush(new RectangleF(f.X, f.Y - 1, f.Width, f.Height + 2), Color.FromArgb(105, 255, 255, 255), Color.FromArgb(24, 255, 255, 255), 90f))
                using (var pen = new Pen(b, Math.Max(1f, S))) g.DrawPath(pen, p);
            }
        }
    }

    interface IBackdrop { Bitmap Backdrop { get; } }

    class GlassButton : Button
    {
        public bool Main;
        bool over, down;

        public GlassButton(string text, bool main)
        {
            Text = text; Main = main;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            Font = Look.F(main ? 16 : 14, true);
            Cursor = Cursors.Hand;
            Fit();
        }

        public void Fit() { Size = new Size(TextRenderer.MeasureText(Text, Font).Width + Look.Px(Main ? 52 : 34), Look.Px(Main ? 46 : 38)); }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var home = FindForm() as IBackdrop;
            if (home != null && home.Backdrop != null) g.DrawImageUnscaled(home.Backdrop, -Left, -Top);
            Look.Nice(g);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var p = Look.Round(r, r.Height / 2))
            {
                Color ink = Look.Text;
                if (Main)
                {
                    int a = Enabled ? 255 : 70;
                    Color c1 = over && Enabled ? Color.FromArgb(255, 194, 90) : Look.Amber, c2 = over && Enabled ? Color.FromArgb(255, 130, 64) : Look.Orange;
                    using (var b = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), Color.FromArgb(a, c1), Color.FromArgb(a, c2), 0f)) g.FillPath(b, p);
                    ink = Enabled ? Look.Dark : Color.FromArgb(130, 255, 255, 255);
                }
                else
                {
                    using (var b = new SolidBrush(Color.FromArgb(!Enabled ? 6 : down ? 40 : over ? 32 : 16, 255, 255, 255))) g.FillPath(b, p);
                    using (var pen = new Pen(Color.FromArgb(Enabled ? 62 : 28, 255, 255, 255), Math.Max(1f, Look.S))) g.DrawPath(pen, p);
                    if (!Enabled) ink = Color.FromArgb(110, 255, 255, 255);
                }
                if (Focused && ShowFocusCues) using (var pen = new Pen(Look.Amber, 2 * Look.S)) g.DrawPath(pen, p);
                using (var b = new SolidBrush(ink))
                using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) g.DrawString(Text, Font, b, new RectangleF(0, 0, Width, Height), f);
            }
        }
    }

    class FolderList : Control                                       // ticks in two columns; wheel, arrows and Space work
    {
        public readonly List<Folder> Items = new List<Folder>();
        public readonly HashSet<string> Ticked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int top, at = -1, hover = -1;
        bool dragging;

        public FolderList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.Opaque, true);
            TabStop = true;
        }

        int RowH { get { return Look.Px(38); } }
        int Rows { get { return (Items.Count + 1) / 2; } }
        int Most { get { return Math.Max(0, Rows * RowH - Height); } }
        int Col { get { return (Width - Look.Px(14)) / 2; } }
        public void Reset() { top = 0; at = -1; Invalidate(); }
        void To(int y) { top = Math.Max(0, Math.Min(Most, y)); Invalidate(); }

        int Hit(Point p)
        {
            if (p.X >= Col * 2) return -1;
            int i = (p.Y + top) / RowH * 2 + (p.X >= Col ? 1 : 0);
            return i >= 0 && i < Items.Count ? i : -1;
        }

        void Flip(int i) { if (i < 0 || !Enabled) return; if (!Ticked.Remove(Items[i].path)) Ticked.Add(Items[i].path); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { To(top - Math.Sign(e.Delta) * RowH * 2); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (Most > 0 && e.X >= Col * 2) { dragging = true; OnMouseMove(e); }
            else { at = Hit(e.Location); Flip(at); }
        }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) { To((int)((e.Y - Height * .15f) / (Height * .7f) * Most)); return; }
            int h = Hit(e.Location);
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != hover) { hover = h; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int d = e.KeyCode == Keys.Down ? 2 : e.KeyCode == Keys.Up ? -2 : e.KeyCode == Keys.Right ? 1 : e.KeyCode == Keys.Left ? -1 : 0;
            if (e.KeyCode == Keys.Space) Flip(at);
            else if (d != 0 && Items.Count > 0)
            {
                at = at < 0 ? 0 : Math.Max(0, Math.Min(Items.Count - 1, at + d));
                int y = at / 2 * RowH;
                To(y < top ? y : y + RowH > top + Height ? y + RowH - Height : top);
            }
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); }

        static string Kind(string k) { return k == "tv" ? "TV" : k == "movie" ? "Movies" : k == "music" ? "Music" : ""; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var home = FindForm() as IBackdrop;
            if (home != null && home.Backdrop != null) g.DrawImageUnscaled(home.Backdrop, -Left, -Top);
            Look.Nice(g);
            using (var name = Look.F(15, true)) using (var small = Look.F(13, false))
            using (var ink = new SolidBrush(Look.Text)) using (var dim = new SolidBrush(Look.Muted))
            using (var mid = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisPath })
            using (var right = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Far })
                for (int i = 0; i < Items.Count; i++)
                {
                    var r = new Rectangle(i % 2 * Col, i / 2 * RowH - top, Col - Look.Px(8), RowH);
                    if (r.Bottom < 0 || r.Top > Height) continue;
                    if (i == hover || (i == at && Focused))
                        using (var p = Look.Round(new RectangleF(r.X, r.Y + 1, r.Width, r.Height - 2), 10 * Look.S)) using (var b = new SolidBrush(Color.FromArgb(20, 255, 255, 255))) g.FillPath(b, p);
                    float q = 20 * Look.S;
                    var box = new RectangleF(r.X + 8 * Look.S, r.Y + (r.Height - q) / 2, q, q);
                    bool on = Ticked.Contains(Items[i].path);
                    using (var p = Look.Round(box, 6 * Look.S))
                    {
                        if (on)
                        {
                            using (var b = new LinearGradientBrush(new RectangleF(box.X - 1, box.Y - 1, q + 2, q + 2), Look.Amber, Look.Orange, 45f)) g.FillPath(b, p);
                            using (var pen = new Pen(Color.White, 2.2f * Look.S) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                                g.DrawLines(pen, new[] { new PointF(box.X + q * .25f, box.Y + q * .53f), new PointF(box.X + q * .43f, box.Y + q * .71f), new PointF(box.X + q * .76f, box.Y + q * .31f) });
                        }
                        else
                        {
                            using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillPath(b, p);
                            using (var pen = new Pen(Color.FromArgb(120, 255, 255, 255), Math.Max(1f, Look.S))) g.DrawPath(pen, p);
                        }
                    }
                    float x = box.Right + 10 * Look.S, tail = 62 * Look.S;
                    g.DrawString(Items[i].path, name, ink, new RectangleF(x, r.Y, r.Right - tail - x, r.Height), mid);
                    g.DrawString(Kind(Items[i].kind), small, dim, new RectangleF(r.Right - tail, r.Y, tail - 6 * Look.S, r.Height), right);
                }
            if (Most > 0)
            {
                float w = 5 * Look.S, h = Math.Max(30 * Look.S, Height * (float)Height / (Rows * RowH));
                using (var p = Look.Round(new RectangleF(Width - w - 1, (Height - h) * top / Most, w, h), w / 2)) using (var b = new SolidBrush(Color.FromArgb(110, 255, 255, 255))) g.FillPath(b, p);
            }
        }
    }

    class Window : Form, IBackdrop
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);
        const int W = 760, H = 660, M = 22;                                     // at 100%
        readonly GlassButton go, remove, add;
        readonly FolderList list = new FolderList();
        readonly List<Folder> found = new List<Folder>();
        readonly System.Windows.Forms.Timer spin = new System.Windows.Forms.Timer { Interval = 40 };
        Bitmap back, mascot;
        Rectangle statusCard, folderCard;
        string status = "Checking…", detail = "", foot = "", plexProblem = "";
        Color statusColour = Look.Text;
        bool working;
        int turn;
        Config saved;
        public Bitmap Backdrop { get { return back; } }

        public Window()
        {
            using (var g = CreateGraphics()) Look.S = g.DpiX / 96f;
            float want;
            if (float.TryParse(Environment.GetEnvironmentVariable("COMPANION_SCALE"), out want) && want > 0) Look.S = want;
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;             // never bigger than the screen
            Look.S = Math.Min(Look.S, Math.Min(area.Width / (W + 30f), area.Height / (H + 50f)));

            Text = "Stampede Companion";
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(18, 16, 20);
            ClientSize = new Size(Look.Px(W), Look.Px(H));
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
            try { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("mascot.png")) mascot = new Bitmap(s); } catch { }

            statusCard = Box(M, 116, W - 2 * M, 92);
            folderCard = Box(M, 222, W - 2 * M, 322);
            list.Bounds = Box(M + 14, 268, W - 2 * M - 28, 38 * 7);
            add = new GlassButton("Add folder…", false); go = new GlassButton("Set up", true); remove = new GlassButton("Remove Companion", false);
            Controls.AddRange(new Control[] { list, add, go, remove });
            Place();
            Draw();

            add.Click += (s, e) => AddFolder();
            go.Click += (s, e) => Work("Setting up…", say => Setup.Install(Chosen(), say), done => State("All set. You can close this window and leave this computer."));
            remove.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "Take Stampede Companion off this computer? Your files stay where they are.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Work("Removing…", say => { Setup.Remove(); return ""; }, done => State("Removed. Nothing is left running."));
            };
            spin.Tick += (s, e) => { turn = (turn + 12) % 360; Invalidate(statusCard); };
            Shown += (s, e) => Work("Asking Plex for its folders…", say => { Fill(); return ""; }, done => { ShowFolders(); State(null); });
        }

        static Rectangle Box(float x, float y, float w, float h) { return new Rectangle(Look.Px(x), Look.Px(y), Look.Px(w), Look.Px(h)); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int on = 1; if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4); } catch { }     // dark title bar
        }

        void Place()
        {
            go.Fit();
            add.Location = new Point(folderCard.Right - add.Width - Look.Px(14), folderCard.Top + Look.Px(5));
            go.Location = new Point(Look.Px(M), Look.Px(560));
            remove.Location = new Point(Look.Px(W - M) - remove.Width, go.Top + (go.Height - remove.Height) / 2);
        }

        void Draw()                                                             // backdrop, header and cards: once, not on every repaint
        {
            back = new Bitmap(ClientSize.Width, ClientSize.Height);
            using (var g = Graphics.FromImage(back))
            {
                Look.Nice(g);
                Look.Backdrop(g, ClientSize);
                var m = new RectangleF(Look.Px(M), Look.Px(20), Look.Px(80), Look.Px(80));
                using (var p = new GraphicsPath())
                {
                    p.AddEllipse(m);
                    if (mascot != null) { var keep = g.Clip; g.SetClip(p); g.DrawImage(mascot, m); g.Clip = keep; }
                    using (var pen = new Pen(Color.FromArgb(200, Look.Amber), 2.5f * Look.S)) g.DrawPath(pen, p);
                }
                using (var big = Look.F(29, false)) using (var small = Look.F(14.5f, false)) using (var ink = new SolidBrush(Look.Text)) using (var dim = new SolidBrush(Look.Muted))
                {
                    g.DrawString("Stampede Companion", big, ink, Look.Px(118), Look.Px(20));
                    g.DrawString("Puts files from Stampede on your other PC straight into your Plex folders.\nNothing is shared, and there's no code to type.", small, dim, new RectangleF(Look.Px(121), Look.Px(58), Look.Px(W - 121 - M), Look.Px(48)));
                    Look.Card(g, statusCard);
                    Look.Card(g, folderCard);
                    using (var head = Look.F(12, true)) g.DrawString("FOLDERS STAMPEDE MAY PUT FILES IN", head, dim, folderCard.Left + Look.Px(18), folderCard.Top + Look.Px(16));
                }
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { if (back != null) e.Graphics.DrawImageUnscaled(back, 0, 0); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Look.Nice(g);
            float d = 44 * Look.S;
            var o = new RectangleF(statusCard.X + 20 * Look.S, statusCard.Y + (statusCard.Height - d) / 2, d, d);
            using (var b = new SolidBrush(Color.FromArgb(38, statusColour))) g.FillEllipse(b, o);
            using (var pen = new Pen(statusColour, 3 * Look.S) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (working) { pen.Color = Look.Amber; g.DrawArc(pen, o, turn, 100); }
                else if (statusColour == Look.Green) g.DrawLines(pen, new[] { new PointF(o.X + d * .30f, o.Y + d * .52f), new PointF(o.X + d * .45f, o.Y + d * .66f), new PointF(o.X + d * .71f, o.Y + d * .36f) });
                else if (statusColour == Look.Amber) { g.DrawLine(pen, o.X + d / 2, o.Y + d * .28f, o.X + d / 2, o.Y + d * .54f); g.DrawLine(pen, o.X + d / 2, o.Y + d * .71f, o.X + d / 2, o.Y + d * .715f); }
                else g.DrawEllipse(pen, o.X + d * .40f, o.Y + d * .40f, d * .20f, d * .20f);
            }
            float x = o.Right + 16 * Look.S, w = statusCard.Right - 16 * Look.S - x;
            using (var big = Look.F(20, true)) using (var small = Look.F(14, false)) using (var tiny = Look.F(13, false))
            using (var c = new SolidBrush(working ? Look.Text : statusColour)) using (var dim = new SolidBrush(Look.Muted))
            using (var cut = new StringFormat { Trimming = StringTrimming.EllipsisWord })
            {
                float tall = detail == "" ? 0 : Math.Min(40 * Look.S, g.MeasureString(detail, small, (int)w).Height);
                float y = statusCard.Y + (statusCard.Height - 28 * Look.S - tall) / 2;
                g.DrawString(status, big, c, x - 2 * Look.S, y - 1 * Look.S);
                g.DrawString(detail, small, dim, new RectangleF(x, y + 28 * Look.S, w, 42 * Look.S), cut);
                g.DrawString(foot, tiny, dim, new RectangleF(Look.Px(M + 2), Look.Px(620), Look.Px(W - 2 * M), Look.Px(30)), cut);
            }
        }

        void Fill()
        {
            found.Clear();
            try { saved = File.Exists(Setup.ConfigFile) ? Config.Load(Setup.ConfigFile) : null; } catch { saved = null; }
            string demo = Environment.GetEnvironmentVariable("COMPANION_DEMO");
            if (demo != null) foreach (var x in demo.Split(';')) found.Add(new Folder { path = x, kind = x.Contains("TV") ? "tv" : x.Contains("Music") ? "music" : "movie" });
            else try { found.AddRange(Setup.PlexFolders().Where(f => f.kind != "other")); } catch (Exception e) { plexProblem = e.Message; }
            if (saved != null)
                foreach (var f in saved.folders)
                    if (!found.Any(x => string.Equals(x.path, f.path, StringComparison.OrdinalIgnoreCase))) found.Add(f);
        }

        void ShowFolders()
        {
            list.Items.Clear(); list.Ticked.Clear();
            list.Items.AddRange(found.OrderBy(f => f.kind == "tv" ? 0 : f.kind == "movie" ? 1 : 2).ThenBy(f => f.path, StringComparer.OrdinalIgnoreCase));
            foreach (var f in found) if (saved == null || saved.folders.Any(x => string.Equals(x.path, f.path, StringComparison.OrdinalIgnoreCase))) list.Ticked.Add(f.path);
            list.Reset();
        }

        List<Folder> Chosen()
        {
            var c = new List<Folder>();
            Invoke((Action)(() => c.AddRange(list.Items.Where(f => list.Ticked.Contains(f.path)))));
            if (c.Count == 0) throw new Exception("Tick at least one folder first.");
            return c;
        }

        void AddFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "A library folder Stampede may put files in" })
                if (d.ShowDialog(this) == DialogResult.OK && !list.Items.Any(f => string.Equals(f.path, d.SelectedPath, StringComparison.OrdinalIgnoreCase)))
                {
                    string l = d.SelectedPath.ToLowerInvariant();
                    list.Items.Add(new Folder { path = d.SelectedPath, kind = l.Contains("movie") ? "movie" : l.Contains("music") ? "music" : "tv" });
                    list.Ticked.Add(d.SelectedPath);
                    list.Invalidate();
                    detail = "Press " + go.Text + " to keep the folder you added.";
                    Invalidate();
                }
        }

        void State(string note)
        {
            bool on = false;
            try { using (var s = Setup.Find()) on = s != null && s.Status == ServiceControllerStatus.Running; } catch { }
            if (Environment.GetEnvironmentVariable("COMPANION_DEMO") != null) on = true;
            try { saved = File.Exists(Setup.ConfigFile) ? Config.Load(Setup.ConfigFile) : null; } catch { }
            string mine = Assembly.GetExecutingAssembly().Location;
            bool newer = on && note == null && File.Exists(Setup.Exe) && !string.Equals(mine, Setup.Exe, StringComparison.OrdinalIgnoreCase)
                && System.Diagnostics.FileVersionInfo.GetVersionInfo(mine).FileVersion != System.Diagnostics.FileVersionInfo.GetVersionInfo(Setup.Exe).FileVersion;
            status = newer ? "Running · update ready" : on ? "Running" : saved != null ? "Not running" : "Not set up yet";
            statusColour = on ? Look.Green : saved != null || list.Items.Count == 0 ? Look.Amber : Look.Text;
            detail = note ?? (newer ? "Press Update to use this newer Companion. Your folders and settings stay."
                : on ? "It starts with Windows. On your other PC, open Transfer in Stampede and it connects by itself."
                : list.Items.Count == 0 ? "Couldn't ask Plex for its folders. Is Plex running on this computer? " + plexProblem
                : "Untick any folder you don't want used, then press Set up.");
            go.Text = newer ? "Update" : on ? "Save changes" : "Set up";
            remove.Visible = on || saved != null;
            foot = on && saved != null ? "Stampede connects by itself. Only if it ever asks for a code: " + saved.code : "";
            Place();
            Invalidate(true);
        }

        void Work(string busy, Func<Action<string>, string> job, Action<string> after)
        {
            go.Enabled = remove.Enabled = add.Enabled = list.Enabled = false;
            status = busy; statusColour = Look.Text; detail = ""; working = true;
            spin.Start(); Invalidate(true);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string result = null; Exception bad = null;
                try { result = job(m => BeginInvoke((Action)(() => { detail = m; Invalidate(statusCard); }))); } catch (Exception e) { bad = e; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        spin.Stop(); working = false;
                        go.Enabled = remove.Enabled = add.Enabled = list.Enabled = true;
                        if (bad == null) after(result);
                        else { State("Something went wrong: " + bad.Message); statusColour = Look.Amber; Invalidate(true); }
                    }));
                }
                catch (InvalidOperationException) { }                              // the window was closed meanwhile
            });
        }
    }
}
