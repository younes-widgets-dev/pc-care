using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace PCCare
{
    class ProcRow { public string Name; public int Count; public long Ws; public double Cpu; public bool Protected; public List<int> Ids = new List<int>(); }

    static class Mem
    {
        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);
        [StructLayout(LayoutKind.Sequential)] struct MEMSTAT { public uint len, load; public ulong totPhys, availPhys, totPage, availPage, totVirt, availVirt, ext; }
        static readonly string[] Prot = { "system", "idle", "registry", "memory compression", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost", "explorer", "dwm", "msmpeng", "nissrv", "securityhealth", "fontdrvhost", "audiodg", "runtimebroker", "sihost", "taskhostw", "ctfmon", "pccare", "searchhost", "startmenuexperiencehost", "shellexperiencehost", "textinputhost", "lockapp", "wudfhost", "dllhost", "conhost", "spoolsv", "msedgewebview2" };
        static readonly string[] ProtPrefix = { "nv", "nvidia", "igfx", "intel", "rtk", "realtek", "amd", "wlan", "bth", "asus" , "atk"};
        public static bool IsProtected(string name, int pid)
        {
            string n = name.ToLowerInvariant(); foreach (string p in Prot) if (n == p) return true; foreach (string p in ProtPrefix) if (n.StartsWith(p)) return true;
            if (pid <= 4) return true;
            try { using (Process q = Process.GetProcessById(pid)) { if (q.SessionId == 0) return true; string f = q.MainModule.FileName.ToLowerInvariant(); if (f.Contains("\\windows\\") || f.Contains("\\drivers\\") || f.Contains("\\windowsapps\\")) return true; } }
            catch { return true; }
            return false;
        }
        public static string Totals()
        {
            MEMSTAT m = new MEMSTAT(); m.len = (uint)Marshal.SizeOf(typeof(MEMSTAT)); if (!GlobalMemoryStatusEx(ref m)) return "";
            return "RAM in use: " + m.load + "% (" + ((m.totPhys - m.availPhys) / 1048576) + " MB of " + (m.totPhys / 1048576) + " MB)";
        }
        public static List<ProcRow> Top(int sampleMs)
        {
            Dictionary<int, double> c0 = new Dictionary<int, double>(); Process[] a = Process.GetProcesses();
            foreach (Process p in a) { try { c0[p.Id] = p.TotalProcessorTime.TotalMilliseconds; } catch { } }
            System.Threading.Thread.Sleep(sampleMs);
            Dictionary<string, ProcRow> d = new Dictionary<string, ProcRow>();
            foreach (Process p in a)
            {
                try
                {
                    p.Refresh(); string n = p.ProcessName; ProcRow r; if (!d.TryGetValue(n, out r)) { r = new ProcRow(); r.Name = n; r.Protected = IsProtected(n, p.Id); d[n] = r; }
                    r.Count++; r.Ws += p.WorkingSet64; r.Ids.Add(p.Id); double c; if (c0.TryGetValue(p.Id, out c)) r.Cpu += (p.TotalProcessorTime.TotalMilliseconds - c) / sampleMs * 100.0 / Environment.ProcessorCount;
                }
                catch { }
                finally { p.Dispose(); }
            }
            List<ProcRow> l = new List<ProcRow>(d.Values); l.Sort(delegate (ProcRow x, ProcRow y) { return y.Ws.CompareTo(x.Ws); }); return l;
        }
        public static int Trim(ProcRow r)
        {
            int n = 0; foreach (int id in r.Ids) { try { using (Process p = Process.GetProcessById(id)) { if (EmptyWorkingSet(p.Handle)) n++; } } catch { } }
            Log.Add("Trimmed memory of " + r.Name + " (" + n + " process(es))"); return n;
        }
        public static int Close(ProcRow r)
        {
            if (r.Protected) { Log.Add("Refused to close protected process: " + r.Name); return 0; }
            int n = 0;
            foreach (int id in r.Ids)
            {
                try { using (Process p = Process.GetProcessById(id)) { if (IsProtected(p.ProcessName, id)) continue; bool ok = p.MainWindowHandle != IntPtr.Zero && p.CloseMainWindow(); if (!p.WaitForExit(ok ? 4000 : 100)) p.Kill(); n++; } } catch { }
            }
            Log.Add("Closed " + r.Name + " (" + n + " process(es))"); return n;
        }
        public static int TrimIdle()
        {
            int n = 0; foreach (ProcRow r in Top(2000)) if (!r.Protected && r.Cpu < 1.0 && r.Ws > 20L * 1048576) n += Trim(r); return n;
        }
        public static string SelfTest()
        {
            StringBuilder o = new StringBuilder();
            string dum = Path.Combine(Path.GetTempPath(), "zzpingdummy.exe"); File.Copy(Environment.SystemDirectory + "\\PING.EXE", dum, true); ProcessStartInfo i = new ProcessStartInfo(dum, "-t 127.0.0.1"); i.CreateNoWindow = true; i.UseShellExecute = false;
            using (Process d = Process.Start(i))
            {
                System.Threading.Thread.Sleep(1000);
                List<ProcRow> t = Top(500); ProcRow ping = t.Find(x => string.Equals(x.Name, "zzpingdummy", StringComparison.OrdinalIgnoreCase)); ProcRow sys = t.Find(x => string.Equals(x.Name, "svchost", StringComparison.OrdinalIgnoreCase)); ProcRow me = t.Find(x => string.Equals(x.Name, "PCCare", StringComparison.OrdinalIgnoreCase));
                o.AppendLine("RESULT mem totals " + Totals() + " groups=" + t.Count + " pingFound=" + (ping != null) + " svchostProtected=" + (sys != null && sys.Protected) + " pccareProtected=" + (me != null && me.Protected));
                if (ping != null)
                {
                    d.Refresh(); long before = d.WorkingSet64; int n = Trim(ping); System.Threading.Thread.Sleep(300); d.Refresh();
                    o.AppendLine("RESULT trim ping ws_before_KB=" + before / 1024 + " after_KB=" + d.WorkingSet64 / 1024 + " trimmed=" + n);
                }
                ProcRow sv = t.Find(x => string.Equals(x.Name, "svchost", StringComparison.OrdinalIgnoreCase)); int closedSys = sv == null ? -1 : Close(sv); o.AppendLine("RESULT close-protected-refused=" + (closedSys == 0));
                if (ping != null) { int c = Close(ping); System.Threading.Thread.Sleep(500); d.Refresh(); o.AppendLine("RESULT close ping closed=" + c + " exited=" + d.HasExited); }
            }
            return o.ToString();
        }
    }

    class MemTab : TabPage
    {
        ListView lv; Label tot; Label info;
        public MemTab() : base("Memory")
        {
            AutoScroll = true; int y = 8;
            Label h = new Label(); h.Text = "See what uses your RAM and CPU. Apps are grouped by name. System, security and driver items are protected and cannot be closed."; h.Left = 8; h.Top = y; h.Width = 700; h.Height = 34; Controls.Add(h); y += 38;
            tot = new Label(); tot.Left = 8; tot.Top = y; tot.Width = 700; tot.Font = new Font(Font, FontStyle.Bold); Controls.Add(tot); y += 26;
            lv = new ListView(); lv.View = View.Details; lv.CheckBoxes = true; lv.FullRowSelect = true; lv.Left = 8; lv.Top = y; lv.Width = 700; lv.Height = 260;
            lv.Columns.Add("App", 220); lv.Columns.Add("Copies", 60); lv.Columns.Add("RAM (MB)", 90); lv.Columns.Add("CPU %", 70); lv.Columns.Add("State", 160); Controls.Add(lv); y += 268;
            Button r = new Button(); r.Text = "Refresh"; r.Left = 8; r.Top = y; r.Width = 110; r.Height = 30; r.Click += delegate { Load(); }; Controls.Add(r);
            Button t = new Button(); t.Text = "Trim ticked"; t.Left = 126; t.Top = y; t.Width = 120; t.Height = 30; t.Click += delegate { foreach (ListViewItem it in lv.CheckedItems) Mem.Trim((ProcRow)it.Tag); Load(); }; Controls.Add(t);
            Button c = new Button(); c.Text = "Close ticked apps"; c.Left = 254; c.Top = y; c.Width = 150; c.Height = 30; c.Click += delegate { if (MessageBox.Show("Close the ticked apps? Unsaved work in them can be lost.", "PC Care", MessageBoxButtons.OKCancel) != DialogResult.OK) return; foreach (ListViewItem it in lv.CheckedItems) Mem.Close((ProcRow)it.Tag); Load(); }; Controls.Add(c);
            Button a = new Button(); a.Text = "Trim all idle apps"; a.Left = 412; a.Top = y; a.Width = 150; a.Height = 30; a.Click += delegate { int n = Mem.TrimIdle(); Load(); info.Text = "Trimmed " + n + " idle process(es)."; }; Controls.Add(a); y += 40;
            info = new Label(); info.Left = 8; info.Top = y; info.Width = 700; info.Height = 60; info.Text = "Honest note: trimming moves a program's unused memory out of RAM. It comes back when you use that program, so the effect is temporary. Closing an app you do not need frees its RAM for real. For lasting savings, use the Boost tab to stop startup apps and ASUS background services."; Controls.Add(info);
            Load();
        }
        void Load()
        {
            lv.Items.Clear(); tot.Text = Mem.Totals(); int shown = 0;
            foreach (ProcRow r in Mem.Top(700)) { if (shown++ >= 40) break; ListViewItem it = new ListViewItem(r.Name); it.SubItems.Add(r.Count.ToString()); it.SubItems.Add((r.Ws / 1048576).ToString()); it.SubItems.Add(r.Cpu.ToString("0.0")); it.SubItems.Add(r.Protected ? "protected" : ""); it.Tag = r; if (r.Protected) it.ForeColor = Color.Gray; lv.Items.Add(it); }
        }
    }
}
