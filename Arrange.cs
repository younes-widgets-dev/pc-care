using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Common
{
    // Window arranging (align / stack / grid), keep-on-screen, edge snapping.
    internal static class Arrange
    {
        public static Func<List<Form>> Get;
        public static Action<Form> Save;
        public static bool KeepOnScreen = true, SnapEdges = true;
        static Timer fix;

        static Rectangle Area(Rectangle r) { return Screen.FromRectangle(r).WorkingArea; }

        public static Point Clamp(Form f, Point p)
        {
            Rectangle a = Area(new Rectangle(p, f.Size));
            int x = p.X, y = p.Y;
            if (x + f.Width > a.Right) x = a.Right - f.Width;
            if (y + f.Height > a.Bottom) y = a.Bottom - f.Height;
            if (x < a.Left) x = a.Left;
            if (y < a.Top) y = a.Top;
            return new Point(x, y);
        }

        // Used while dragging: keeps the window inside the screen and snaps to screen / other window edges.
        public static Point Drag(Form f, Point p)
        {
            try
            {
                if (SnapEdges)
                {
                    Rectangle a = Area(new Rectangle(p, f.Size)); int d = 12;
                    int x = p.X, y = p.Y, bx = d + 1, by = d + 1;
                    Action<int, int> tx = delegate (int target, int cur) { int dd = Math.Abs(target - cur); if (dd < bx) { bx = dd; x = p.X + (target - cur); } };
                    Action<int, int> ty = delegate (int target, int cur) { int dd = Math.Abs(target - cur); if (dd < by) { by = dd; y = p.Y + (target - cur); } };
                    tx(a.Left, p.X); tx(a.Right, p.X + f.Width); ty(a.Top, p.Y); ty(a.Bottom, p.Y + f.Height);
                    tx(a.Left + (a.Width - f.Width) / 2, p.X); ty(a.Top + (a.Height - f.Height) / 2, p.Y);
                    List<Form> all = Get != null ? Get() : null;
                    if (all != null) foreach (Form o in all)
                    {
                        if (o == f || !o.Visible) continue;
                        Rectangle r = o.Bounds;
                        if (p.Y < r.Bottom + d && p.Y + f.Height > r.Top - d) { tx(r.Right, p.X); tx(r.Left, p.X); tx(r.Right, p.X + f.Width); tx(r.Left, p.X + f.Width); }
                        if (p.X < r.Right + d && p.X + f.Width > r.Left - d) { ty(r.Bottom, p.Y); ty(r.Top, p.Y); ty(r.Bottom, p.Y + f.Height); ty(r.Top, p.Y + f.Height); }
                    }
                    p = new Point(x, y);
                }
                if (KeepOnScreen) p = Clamp(f, p);
            }
            catch { }
            return p;
        }

        static void Commit(List<Form> l) { foreach (Form f in l) { try { f.Location = Clamp(f, f.Location); if (Save != null) Save(f); } catch { } } }
        static List<Form> Vis() { List<Form> r = new List<Form>(); if (Get != null) foreach (Form f in Get()) if (f.Visible) r.Add(f); return r; }

        public static void StackV(int mode, int gap)
        {
            List<Form> l = Vis(); if (l.Count == 0) return; l.Sort((a, b) => a.Top.CompareTo(b.Top));
            Rectangle a0 = Area(l[0].Bounds); int x = l[0].Left, y = a0.Top + gap;
            int maxW = 0; foreach (Form f in l) maxW = Math.Max(maxW, f.Width);
            foreach (Form f in l)
            {
                int fx = mode == 0 ? a0.Left + gap : mode == 2 ? a0.Right - f.Width - gap : a0.Left + (a0.Width - f.Width) / 2;
                f.Location = new Point(fx, y); y += f.Height + gap;
            }
            Commit(l);
        }
        public static void StackH(int mode, int gap)
        {
            List<Form> l = Vis(); if (l.Count == 0) return; l.Sort((a, b) => a.Left.CompareTo(b.Left));
            Rectangle a0 = Area(l[0].Bounds); int x = a0.Left + gap;
            foreach (Form f in l)
            {
                int fy = mode == 0 ? a0.Top + gap : mode == 2 ? a0.Bottom - f.Height - gap : a0.Top + (a0.Height - f.Height) / 2;
                f.Location = new Point(x, fy); x += f.Width + gap;
            }
            Commit(l);
        }
        public static void Grid(int cols, int gap)
        {
            List<Form> l = Vis(); if (l.Count == 0) return; l.Sort((a, b) => a.Top != b.Top ? a.Top.CompareTo(b.Top) : a.Left.CompareTo(b.Left));
            Rectangle a0 = Area(l[0].Bounds); int c = 0, x = a0.Left + gap, y = a0.Top + gap, rowH = 0;
            foreach (Form f in l)
            {
                if (c == cols) { c = 0; x = a0.Left + gap; y += rowH + gap; rowH = 0; }
                f.Location = new Point(x, y); x += f.Width + gap; rowH = Math.Max(rowH, f.Height); c++;
            }
            Commit(l);
        }
        // side: 0 left, 1 right, 2 top, 3 bottom, 4 center horizontally, 5 center vertically
        public static void AlignAll(int side)
        {
            List<Form> l = Vis(); if (l.Count == 0) return; Rectangle a = Area(l[0].Bounds);
            int mn = int.MaxValue, mx = int.MinValue, mt = int.MaxValue, mb = int.MinValue;
            foreach (Form f in l) { mn = Math.Min(mn, f.Left); mx = Math.Max(mx, f.Right); mt = Math.Min(mt, f.Top); mb = Math.Max(mb, f.Bottom); }
            foreach (Form f in l)
            {
                Point p = f.Location;
                if (side == 0) p.X = mn; else if (side == 1) p.X = mx - f.Width; else if (side == 2) p.Y = mt; else if (side == 3) p.Y = mb - f.Height;
                else if (side == 4) p.X = mn + ((mx - mn) - f.Width) / 2; else p.Y = mt + ((mb - mt) - f.Height) / 2;
                f.Location = p;
            }
            Commit(l);
        }
        public static void Distribute(bool horizontal)
        {
            List<Form> l = Vis(); if (l.Count < 3) return;
            if (horizontal) { l.Sort((a, b) => a.Left.CompareTo(b.Left)); int tot = 0; foreach (Form f in l) tot += f.Width; int span = l[l.Count - 1].Right - l[0].Left; int gap = (span - tot) / (l.Count - 1); int x = l[0].Left; foreach (Form f in l) { f.Left = x; x += f.Width + gap; } }
            else { l.Sort((a, b) => a.Top.CompareTo(b.Top)); int tot = 0; foreach (Form f in l) tot += f.Height; int span = l[l.Count - 1].Bottom - l[0].Top; int gap = (span - tot) / (l.Count - 1); int y = l[0].Top; foreach (Form f in l) { f.Top = y; y += f.Height + gap; } }
            Commit(l);
        }
        public static void FitAll() { Commit(Vis()); }

        public static void AddMenu(ToolStripMenuItem root, Func<List<Form>> get, Action<Form> save)
        {
            Get = get; Save = save;
            ToolStripMenuItem m = new ToolStripMenuItem("Arrange / align windows");
            string[] am = { "left", "center", "right" };
            ToolStripMenuItem sv = new ToolStripMenuItem("Stack under each other (vertical)");
            for (int i = 0; i < 3; i++) { int ii = i; sv.DropDownItems.Add("Along screen " + am[i], null, delegate { StackV(ii, 12); }); }
            ToolStripMenuItem sh = new ToolStripMenuItem("Line up side by side (horizontal)");
            string[] hm = { "top", "middle", "bottom" };
            for (int i = 0; i < 3; i++) { int ii = i; sh.DropDownItems.Add("Along screen " + hm[i], null, delegate { StackH(ii, 12); }); }
            m.DropDownItems.Add(sv); m.DropDownItems.Add(sh);
            ToolStripMenuItem gr = new ToolStripMenuItem("Grid");
            for (int c = 2; c <= 5; c++) { int cc = c; gr.DropDownItems.Add(c + " columns", null, delegate { Grid(cc, 12); }); }
            m.DropDownItems.Add(gr);
            ToolStripMenuItem al = new ToolStripMenuItem("Align all");
            string[] an = { "Left edges", "Right edges", "Top edges", "Bottom edges", "Centers (horizontal)", "Centers (vertical)" };
            for (int i = 0; i < an.Length; i++) { int ii = i; al.DropDownItems.Add(an[i], null, delegate { AlignAll(ii); }); }
            m.DropDownItems.Add(al);
            m.DropDownItems.Add("Spread evenly (horizontal)", null, delegate { Distribute(true); });
            m.DropDownItems.Add("Spread evenly (vertical)", null, delegate { Distribute(false); });
            m.DropDownItems.Add("Bring everything back on screen", null, delegate { FitAll(); });
            m.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem k = new ToolStripMenuItem("Keep inside screen while dragging"); k.Checked = KeepOnScreen; k.CheckOnClick = true; k.Click += delegate { KeepOnScreen = k.Checked; };
            ToolStripMenuItem s = new ToolStripMenuItem("Snap to screen and other window edges"); s.Checked = SnapEdges; s.CheckOnClick = true; s.Click += delegate { SnapEdges = s.Checked; };
            m.DropDownItems.Add(k); m.DropDownItems.Add(s);
            root.DropDownItems.Add(m);
        }

        // Keep windows on screen after startup and whenever the display setup changes.
        public static void Init(Func<List<Form>> get, Action<Form> save)
        {
            Get = get; Save = save;
            fix = new Timer(); fix.Interval = 2500;
            fix.Tick += delegate { fix.Stop(); try { FitAll(); } catch { } };
            fix.Start();
            try { SystemEvents.DisplaySettingsChanged += delegate { fix.Stop(); fix.Start(); }; } catch { }
        }
    }

    // Keeps memory low: trims the working set right after start and every minute.
    internal static class Slim
    {
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr h, IntPtr min, IntPtr max);
        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);
        static Timer t;
        public static void Start()
        {
            t = new Timer(); t.Interval = 20000;
            t.Tick += delegate { Trim(); t.Interval = 60000; };
            t.Start();
        }
        public static void Trim()
        {
            try { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); EmptyWorkingSet(Process.GetCurrentProcess().Handle); } catch { }
        }
    }
}

namespace Common
{
    internal static class AppIcon
    {
        static System.Drawing.Icon ic;
        public static System.Drawing.Icon Get()
        {
            if (ic == null) { try { ic = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { ic = System.Drawing.SystemIcons.Application; } }
            return ic;
        }
    }
}

namespace Common
{
    // Detects when a maximized / full-screen window of another app hides the desktop, so desktop windows can skip drawing.
    internal static class Cover
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        static int last; static bool cached; static readonly uint me = (uint)Process.GetCurrentProcess().Id;
        public static bool Covered()
        {
            int now = Environment.TickCount;
            if (now - last < 400 && last != 0) return cached;
            last = now; cached = false;
            try
            {
                IntPtr h = GetForegroundWindow(); if (h == IntPtr.Zero) return false;
                uint pid; GetWindowThreadProcessId(h, out pid); if (pid == me) return false;
                var sb = new System.Text.StringBuilder(64); GetClassName(h, sb, 64); string c = sb.ToString();
                if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") return false;
                if (IsIconic(h)) return false;
                RECT r; if (!GetWindowRect(h, out r)) return false;
                Rectangle b = Screen.FromHandle(h).Bounds;
                bool full = r.L <= b.Left + 2 && r.T <= b.Top + 2 && r.R >= b.Right - 2 && r.B >= b.Bottom - 2;
                cached = full;
            }
            catch { cached = false; }
            return cached;
        }
    }
}
