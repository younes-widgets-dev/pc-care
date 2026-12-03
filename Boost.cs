using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PCCare
{
    class StartItem { public string Name, Cmd, Src, Hive, Sub, Approval; public bool Disabled, Locked; }
    class HkTweak
    {
        public string Id, Name, Desc, Path, Value, Data;
        public HkTweak(string id, string name, string desc, string path, string value, string data) { Id = id; Name = name; Desc = desc; Path = path; Value = value; Data = data; }
        string Full { get { return "HKEY_LOCAL_MACHINE\\" + Path; } }
        public bool On { get { object v = Registry.GetValue(Full, Value, null); return v != null && v.ToString() == Data; } }
        public string ApplyCmd()
        {
            object prev = Registry.GetValue(Full, Value, null); Cfg.Set("hk." + Id + ".prev", prev == null ? "<none>" : prev.ToString()); Cfg.Save();
            return "reg add \"HKLM\\" + Path + "\" /v " + Value + " /t REG_DWORD /d " + Data + " /f";
        }
        public string UndoCmd()
        {
            string p = Cfg.S("hk." + Id + ".prev", "<none>");
            return p == "<none>" ? "reg delete \"HKLM\\" + Path + "\" /v " + Value + " /f" : "reg add \"HKLM\\" + Path + "\" /v " + Value + " /t REG_DWORD /d " + p + " /f";
        }
        public static List<HkTweak> All = new List<HkTweak> {
            new HkTweak("throttle", "Stop Windows slowing background apps (power throttling)", "Windows can slow down apps it thinks are in the background, which can make heavy programs feel laggy. This turns that off. Uses more power on battery.", @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", "1"),
            new HkTweak("telemetry", "Reduce Windows data collection (telemetry)", "Lowers the diagnostic data Windows collects and sends, which means fewer background tasks. Windows keeps a minimum on some editions.", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", "0"),
            new HkTweak("dopt", "Stop Windows using your internet to share updates (Delivery Optimization)", "Stops background upload/download of Windows updates with other PCs. Can help Wi-Fi speed. Updates still install normally.", @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", "0"),
            new HkTweak("gamedvr", "Turn off background game recording", "Stops Xbox Game DVR from recording in the background, which can cost GPU and cause stutter.", @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", "0")
        };
    }
    class SvcItem { public string Name, Display; public int Start; public bool Delayed; }

    static class BoostCore
    {
        const string AppRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        static readonly string[] Lock = { "security", "defender", "pccare", "clipvault", "clockstudio", "desktopwidgets", "menustudio", "atk", "hotkey", "realtek", "audio", "synaptics", "touchpad", "igfx", "onedrive" };
        public static string Run(string file, string args, int waitMs)
        {
            try
            {
                ProcessStartInfo p = new ProcessStartInfo(file, args); p.CreateNoWindow = true; p.UseShellExecute = false; p.RedirectStandardOutput = true; p.StandardOutputEncoding = Encoding.Default;
                using (Process q = Process.Start(p)) { string o = q.StandardOutput.ReadToEnd(); q.WaitForExit(waitMs); return o; }
            }
            catch (Exception ex) { return "ERR " + ex.Message; }
        }
        // ---------- Startup items ----------
        public static List<StartItem> Startup()
        {
            List<StartItem> l = new List<StartItem>();
            Add(l, Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKCU", "Run");
            Add(l, Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKLM", "Run");
            Add(l, Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM32", "Run32");
            return l;
        }
        static void Add(List<StartItem> l, RegistryKey root, string sub, string src, string appr)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(sub))
                {
                    if (k == null) return;
                    foreach (string n in k.GetValueNames())
                    {
                        if (n == "") continue;
                        StartItem s = new StartItem(); s.Name = n; s.Cmd = Convert.ToString(k.GetValue(n)); s.Src = src; s.Approval = appr;
                        s.Disabled = IsOff(appr, n);
                        string low = (n + " " + s.Cmd).ToLowerInvariant();
                        foreach (string x in Lock) if (low.Contains(x)) s.Locked = true;
                        l.Add(s);
                    }
                }
            }
            catch { }
        }
        public static bool IsOff(string appr, string name)
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(AppRoot + appr)) { byte[] b = k == null ? null : k.GetValue(name) as byte[]; return b != null && b.Length > 0 && (b[0] & 1) == 1; } }
            catch { return false; }
        }
        public static bool SetStartup(StartItem s, bool disable)
        {
            try
            {
                string pk = "su." + s.Src + "." + s.Name + ".prev";
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(AppRoot + s.Approval))
                {
                    if (disable)
                    {
                        if (s.Locked) return false;
                        byte[] prev = k.GetValue(s.Name) as byte[];
                        Cfg.Set(pk, prev == null ? "<none>" : BitConverter.ToString(prev));
                        byte[] b = new byte[12]; b[0] = 3; long ft = DateTime.UtcNow.ToFileTimeUtc(); Array.Copy(BitConverter.GetBytes(ft), 0, b, 4, 8);
                        k.SetValue(s.Name, b, RegistryValueKind.Binary);
                        Cfg.Set("su." + s.Src + "." + s.Name + ".off", true);
                        Log.Add("Startup item disabled: " + s.Name);
                    }
                    else
                    {
                        string prev = Cfg.S(pk, "<none>");
                        if (prev == "<none>" || prev == "") { byte[] b = new byte[12]; b[0] = 2; k.SetValue(s.Name, b, RegistryValueKind.Binary); }
                        else
                        {
                            string[] p = prev.Split('-'); byte[] b = new byte[p.Length]; for (int i = 0; i < p.Length; i++) b[i] = Convert.ToByte(p[i], 16);
                            if (b.Length > 0 && (b[0] & 1) == 1) b[0] = 2; k.SetValue(s.Name, b, RegistryValueKind.Binary);
                        }
                        Cfg.Set("su." + s.Src + "." + s.Name + ".off", false);
                        Log.Add("Startup item restored: " + s.Name);
                    }
                }
                Cfg.Save(); return true;
            }
            catch (Exception ex) { Log.Add("Startup change failed: " + ex.Message); return false; }
        }
        // ---------- ASUS services (never disabled, only set to Manual) ----------
        static readonly string[] SvcExclude = { "atk", "hotkey", "acpi", "cert", "fan", "charge", "wmi", "driver", "hid", "keyboard", "audio", "ksc" };
        public static List<SvcItem> AsusServices()
        {
            List<SvcItem> l = new List<SvcItem>();
            try
            {
                using (RegistryKey r = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                {
                    foreach (string n in r.GetSubKeyNames())
                    {
                        string low = n.ToLowerInvariant();
                        if (!(low.StartsWith("asus") || low.StartsWith("armoury") || low.StartsWith("rog"))) continue;
                        bool ex = false; foreach (string x in SvcExclude) if (low.Contains(x)) ex = true; if (ex) continue;
                        using (RegistryKey k = r.OpenSubKey(n))
                        {
                            int type = Convert.ToInt32(k.GetValue("Type", 0)); if ((type & 0x30) == 0) continue;
                            SvcItem s = new SvcItem(); s.Name = n; s.Display = Convert.ToString(k.GetValue("DisplayName", n)); s.Start = Convert.ToInt32(k.GetValue("Start", 3)); s.Delayed = Convert.ToInt32(k.GetValue("DelayedAutostart", 0)) == 1;
                            l.Add(s);
                        }
                    }
                }
            }
            catch { }
            return l;
        }
        public static string ManualCmd(SvcItem s) { Cfg.Set("svc." + s.Name + ".orig", s.Start == 2 ? (s.Delayed ? "delayed-auto" : "auto") : (s.Start == 3 ? "demand" : "auto")); Cfg.Save(); return "sc config \"" + s.Name + "\" start= demand"; }
        public static string RestoreCmd(string name) { string o = Cfg.S("svc." + name + ".orig", ""); if (o == "") return null; return "sc config \"" + name + "\" start= " + o; }
        public static void Elevated(List<string> cmds)
        {
            if (cmds.Count == 0) return;
            string bat = Path.Combine(Cfg.Dir, "svc.cmd");
            File.WriteAllText(bat, "@echo off\r\n" + string.Join("\r\n", cmds.ToArray()) + "\r\n", Encoding.Default);
            ProcessStartInfo p = new ProcessStartInfo(bat); p.UseShellExecute = true; p.Verb = "runas"; p.WindowStyle = ProcessWindowStyle.Hidden;
            try { Process.Start(p); Log.Add("Service change requested: " + cmds.Count + " item(s)"); } catch (Exception ex) { Log.Add("Service change cancelled: " + ex.Message); }
        }
        // ---------- Faster shutdown: service kill timeout (HKLM, admin) ----------
        const string CtlKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control";
        public static string ShutdownCmd(bool on)
        {
            if (on)
            {
                object prev = Registry.GetValue(CtlKey, "WaitToKillServiceTimeout", null); Cfg.Set("shut.prev", prev == null ? "<none>" : prev.ToString()); Cfg.Set("shut.on", true); Cfg.Save();
                return "reg add \"HKLM\\SYSTEM\\CurrentControlSet\\Control\" /v WaitToKillServiceTimeout /t REG_SZ /d 2000 /f";
            }
            string p = Cfg.S("shut.prev", "<none>"); Cfg.Set("shut.on", false); Cfg.Save();
            return p == "<none>" ? "reg delete \"HKLM\\SYSTEM\\CurrentControlSet\\Control\" /v WaitToKillServiceTimeout /f" : "reg add \"HKLM\\SYSTEM\\CurrentControlSet\\Control\" /v WaitToKillServiceTimeout /t REG_SZ /d " + p + " /f";
        }
        // ---------- Power plan ----------
        public static string ActivePlan()
        {
            Match m = Regex.Match(Run("powercfg.exe", "/getactivescheme", 5000), @"([0-9a-fA-F]{8}-[0-9a-fA-F-]{27})\s+\(([^)]*)\)"); return m.Success ? m.Groups[1].Value + "|" + m.Groups[2].Value : "";
        }
        public static bool HighPlan(bool on)
        {
            if (on)
            {
                string cur = ActivePlan(); if (cur == "") return false;
                if (Cfg.S("power.prev", "") == "") Cfg.Set("power.prev", cur.Split('|')[0]);
                Run("powercfg.exe", "/setactive SCHEME_MIN", 8000); Cfg.Save(); Log.Add("Power plan set to High performance"); return true;
            }
            string prev = Cfg.S("power.prev", ""); if (prev == "") return false;
            Run("powercfg.exe", "/setactive " + prev, 8000); Cfg.Set("power.prev", ""); Cfg.Save(); Log.Add("Power plan restored"); return true;
        }
        // ---------- GPU preference for chosen exe ----------
        const string GpuKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
        public static void GpuSet(string exe, bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(GpuKey))
            {
                if (on) { k.SetValue(exe, "GpuPreference=2;", RegistryValueKind.String); Cfg.Set("gpu." + exe, true); }
                else { k.DeleteValue(exe, false); Cfg.Set("gpu." + exe, false); }
            }
            Cfg.Save(); Log.Add("GPU preference " + (on ? "set: " : "removed: ") + exe);
        }
        public static List<string> GpuList()
        {
            List<string> l = new List<string>();
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(GpuKey)) { if (k != null) foreach (string n in k.GetValueNames()) if (Cfg.B("gpu." + n, false)) l.Add(n); } } catch { }
            return l;
        }
        // ---------- Boot time ----------
        public static string BootInfo()
        {
            string s = "Windows uptime: " + TimeSpan.FromMilliseconds((uint)Environment.TickCount).ToString(@"d\.hh\:mm") + " (days.hours:min).";
            try
            {
                System.Diagnostics.Eventing.Reader.EventLogQuery q = new System.Diagnostics.Eventing.Reader.EventLogQuery("Microsoft-Windows-Diagnostics-Performance/Operational", System.Diagnostics.Eventing.Reader.PathType.LogName, "*[System[(EventID=100)]]"); q.ReverseDirection = true;
                using (System.Diagnostics.Eventing.Reader.EventLogReader r = new System.Diagnostics.Eventing.Reader.EventLogReader(q))
                {
                    System.Diagnostics.Eventing.Reader.EventRecord e = r.ReadEvent();
                    if (e != null) { s += " Last boot took " + (Convert.ToInt32(e.Properties[1].Value) / 1000) + " s (Windows' own measurement)."; e.Dispose(); }
                }
            }
            catch { s += " Boot time log not readable without admin."; }
            return s;
        }
        // ---------- CI self test (no UI) ----------
        public static string ArmTest()
        {
            StringBuilder o = new StringBuilder();
            foreach (string n in new string[] { "ArmouryCrateServiceZzTest", "LightingService", "ATKWMIACPIIOZzTest" }) Run("sc.exe", "create " + n + " binPath= \"" + Application.ExecutablePath + " --dummysvc\" start= auto", 15000);
            Run("sc.exe", "start ArmouryCrateServiceZzTest", 15000); System.Threading.Thread.Sleep(2000);
            o.AppendLine("RESULT arm found=" + ArmCtl.Find().Count + " atk-excluded=" + !ArmCtl.Match("ATKWMIACPIIOZzTest") + " fan-excluded=" + !ArmCtl.Match("AsusFanControl"));
            Func<string, object> st = delegate (string n) { return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + n, "Start", -1); };
            Func<string, bool> run = delegate (string n) { return ArmCtl.Find().Exists(x => x.Name == n && x.Running); };
            o.AppendLine(AtkLite.SelfTest());
            List<string> c = ArmCtl.PauseCmds(false); ArmCtl.Exec(c, true); System.Threading.Thread.Sleep(2500);
            o.AppendLine("RESULT arm default-pause start=" + st("ArmouryCrateServiceZzTest") + " running=" + run("ArmouryCrateServiceZzTest") + " atk-start=" + st("ATKWMIACPIIOZzTest"));
            ArmCtl.Exec(ArmCtl.ResumeCmds(), true); System.Threading.Thread.Sleep(2500);
            o.AppendLine("RESULT arm default-resume start=" + st("ArmouryCrateServiceZzTest") + " running=" + run("ArmouryCrateServiceZzTest") + " paused=" + ArmCtl.Paused);
            ArmCtl.PauseCmds(false); Cfg.Set("arm.persist", "0"); ArmCtl.Exec(ArmCtl.KillCmds(), true); Run("sc.exe", "stop ArmouryCrateServiceZzTest", 15000); System.Threading.Thread.Sleep(2000);
            Run("sc.exe", "start ArmouryCrateServiceZzTest", 15000); Run("sc.exe", "stop ArmouryCrateServiceZzTest", 15000); System.Threading.Thread.Sleep(2000);
            List<string> ar = ArmCtl.AutoResume(); ArmCtl.Exec(ar, true); System.Threading.Thread.Sleep(2500);
            o.AppendLine("RESULT arm auto-resume steps=" + ar.Count + " running=" + run("ArmouryCrateServiceZzTest") + " paused=" + ArmCtl.Paused);
            c = ArmCtl.PauseCmds(true); ArmCtl.Exec(c, true); System.Threading.Thread.Sleep(2500);
            o.AppendLine("RESULT arm persist-pause start=" + st("ArmouryCrateServiceZzTest") + " running=" + run("ArmouryCrateServiceZzTest") + " autoresume-steps=" + ArmCtl.AutoResume().Count.ToString().Replace("0", "0") + " atk-start=" + st("ATKWMIACPIIOZzTest"));
            ArmCtl.Exec(ArmCtl.ResumeCmds(), true); System.Threading.Thread.Sleep(2500);
            o.AppendLine("RESULT arm persist-resume start=" + st("ArmouryCrateServiceZzTest") + " running=" + run("ArmouryCrateServiceZzTest") + " paused=" + ArmCtl.Paused);
            foreach (string n in new string[] { "ArmouryCrateServiceZzTest", "LightingService", "ATKWMIACPIIOZzTest" }) Run("sc.exe", "stop " + n, 15000); System.Threading.Thread.Sleep(1500); foreach (string n in new string[] { "ArmouryCrateServiceZzTest", "LightingService", "ATKWMIACPIIOZzTest" }) Run("sc.exe", "delete " + n, 15000);
            return o.ToString();
        }
        public static void SelfTest()
        {
            StringBuilder o = new StringBuilder();
            try
            {
                Cfg.Load();
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) k.SetValue("ZzTestItem", "C:\\Windows\\notepad.exe");
                List<StartItem> l = Startup(); StartItem t = l.Find(x => x.Name == "ZzTestItem");
                o.AppendLine("RESULT startup listed=" + l.Count + " found=" + (t != null));
                if (t != null)
                {
                    bool a = SetStartup(t, true); bool off = IsOff(t.Approval, t.Name); bool b = SetStartup(t, false); bool on = !IsOff(t.Approval, t.Name);
                    o.AppendLine("RESULT startup disable=" + a + " off=" + off + " undo=" + b + " backOn=" + on);
                }
                Startup().ForEach(x => { if (x.Name == "ZzTestItem") { } });
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) k.DeleteValue("ZzTestItem", false);
                StartItem lk = new StartItem(); lk.Name = "SecurityHealth"; lk.Locked = true; lk.Src = "HKLM"; lk.Approval = "Run";
                o.AppendLine("RESULT locked-item-refused=" + (!SetStartup(lk, true)));
                string p0 = ActivePlan(); bool h = HighPlan(true); string p1 = ActivePlan(); bool u = HighPlan(false); string p2 = ActivePlan();
                o.AppendLine("RESULT power before=" + p0 + " high=" + h + " after=" + p1 + " restored=" + u + " now=" + p2);
                string ex = Path.Combine(Path.GetTempPath(), "fake.exe"); GpuSet(ex, true); bool in1 = GpuList().Contains(ex); GpuSet(ex, false); bool in2 = GpuList().Contains(ex);
                o.AppendLine("RESULT gpu set=" + in1 + " removedGone=" + !in2);
                o.AppendLine("RESULT boot " + BootInfo());
                o.AppendLine("RESULT asus-services-found=" + AsusServices().Count);
                // service round trip on a dummy service
                Run("sc.exe", "create PCCareDummy binPath= \"C:\\Windows\\System32\\svchost.exe\" start= auto", 8000);
                string c = ManualCmd(new SvcItem { Name = "PCCareDummy", Start = 2 }); Run("cmd.exe", "/c " + c, 8000);
                int s1 = Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\PCCareDummy", "Start", -1));
                Run("cmd.exe", "/c " + RestoreCmd("PCCareDummy"), 8000);
                int s2 = Convert.ToInt32(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\PCCareDummy", "Start", -1));
                Run("sc.exe", "delete PCCareDummy", 8000);
                o.AppendLine("RESULT service manual=" + (s1 == 3) + " restoredAuto=" + (s2 == 2));
                foreach (HkTweak ht in HkTweak.All) { Run("cmd.exe", "/c " + ht.ApplyCmd(), 8000); bool on1 = ht.On; Run("cmd.exe", "/c " + ht.UndoCmd(), 8000); o.AppendLine("RESULT hktweak " + ht.Id + " applied=" + on1 + " undone=" + !ht.On); }
                Run("cmd.exe", "/c " + ShutdownCmd(true), 8000); object sv = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", null); Run("cmd.exe", "/c " + ShutdownCmd(false), 8000); object sv2 = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", null);
                o.AppendLine("RESULT shutdown-timeout set=" + sv + " restored=" + sv2);
                Run("ipconfig.exe", "/flushdns", 8000); o.AppendLine("RESULT flushdns ok");
            }
            catch (Exception ex) { o.AppendLine("RESULT selftest EXCEPTION " + ex.Message); }
            File.WriteAllText(Path.Combine(Cfg.Dir, "selftest.txt"), o.ToString());
        }
    }

    class BoostTab : TabPage
    {
        ListView su, sv; Label boot, plan, gpuLbl; ListBox gpuList;
        public BoostTab() : base("Boost")
        {
            AutoScroll = true; int y = 8;
            Label h = new Label(); h.Text = "Speed up Windows. Every change below can be undone from this page. Nothing is deleted, and security and driver items are protected."; h.Left = 8; h.Top = y; h.Width = 700; h.Height = 34; Controls.Add(h); y += 38;
            boot = new Label(); boot.Left = 8; boot.Top = y; boot.Width = 700; boot.Height = 34; boot.Text = BoostCore.BootInfo(); Controls.Add(boot); y += 40;

            Label t1 = Head("1. Startup apps (tick the ones you do NOT need at startup)", y); y += 24;
            su = new ListView(); su.View = View.Details; su.CheckBoxes = true; su.FullRowSelect = true; su.Left = 8; su.Top = y; su.Width = 700; su.Height = 150;
            su.Columns.Add("Name", 190); su.Columns.Add("State", 80); su.Columns.Add("Command", 400); Controls.Add(su); y += 156;
            Button b1 = Btn("Disable ticked", 8, y, delegate { foreach (ListViewItem it in su.CheckedItems) { StartItem s = (StartItem)it.Tag; if (!s.Locked && !s.Disabled) BoostCore.SetStartup(s, true); } LoadSU(); });
            Button b2 = Btn("Re-enable ticked", 180, y, delegate { foreach (ListViewItem it in su.CheckedItems) { StartItem s = (StartItem)it.Tag; if (s.Disabled) BoostCore.SetStartup(s, false); } LoadSU(); });
            Label n1 = new Label(); n1.Text = "Gray = protected, cannot be changed."; n1.Left = 350; n1.Top = y + 8; n1.Width = 400; Controls.Add(n1); y += 44;

            Head("2. ASUS / Armoury Crate background services (set to Manual, not disabled)", y); y += 24;
            Label d2 = new Label(); d2.Text = "Manual means Windows starts the service only when something needs it, so the Armoury Crate app still works when you open it. Needs one admin approval."; d2.Left = 8; d2.Top = y; d2.Width = 700; d2.Height = 34; Controls.Add(d2); y += 36;
            sv = new ListView(); sv.View = View.Details; sv.CheckBoxes = true; sv.FullRowSelect = true; sv.Left = 8; sv.Top = y; sv.Width = 700; sv.Height = 130;
            sv.Columns.Add("Service", 220); sv.Columns.Add("Start type now", 120); sv.Columns.Add("Name", 340); Controls.Add(sv); y += 136;
            Btn("Set ticked to Manual", 8, y, delegate { List<string> c = new List<string>(); foreach (ListViewItem it in sv.CheckedItems) { SvcItem s = (SvcItem)it.Tag; if (s.Start == 2) c.Add(BoostCore.ManualCmd(s)); } BoostCore.Elevated(c); });
            Btn("Undo (restore original)", 180, y, delegate { List<string> c = new List<string>(); foreach (SvcItem s in BoostCore.AsusServices()) { string r = BoostCore.RestoreCmd(s.Name); if (r != null) c.Add(r); } BoostCore.Elevated(c); });
            Btn("Refresh", 350, y, delegate { LoadSV(); }); y += 44;

            Head("2b. Pause Armoury Crate (not uninstall)", y); y += 24;
            Label armSt = new Label(); armSt.Text = ArmCtl.Describe(); armSt.Left = 8; armSt.Top = y; armSt.Width = 700; Controls.Add(armSt); y += 24;
            Label armW = new Label(); armW.Text = ArmCtl.Warning; armW.Left = 8; armW.Top = y; armW.Width = 700; armW.Height = 96; armW.ForeColor = Color.DarkRed; Controls.Add(armW); y += 100;
            CheckBox armStrong = new CheckBox(); armStrong.Text = ArmCtl.PersistText; armStrong.Left = 8; armStrong.Top = y; armStrong.Width = 700; armStrong.Height = 36; Controls.Add(armStrong); y += 40;
            Btn("Pause Armoury Crate", 8, y, delegate { if (!ArmCtl.Paused) { ArmCtl.Exec(ArmCtl.PauseCmds(armStrong.Checked), false); armSt.Text = "Pause requested (admin). Press Refresh in a few seconds."; } });
            Btn("Resume Armoury Crate", 180, y, delegate { ArmCtl.Exec(ArmCtl.ResumeCmds(), false); armSt.Text = "Resume requested (admin)."; });
            Btn("Refresh status", 350, y, delegate { armSt.Text = ArmCtl.Describe(); }); y += 44;

            Head("2c. Performance mode and battery charge limit (without Armoury Crate)", y); y += 24;
            Label pmS = new Label(); pmS.Left = 8; pmS.Top = y; pmS.Width = 700; pmS.Height = 34; pmS.Text = "Press Read to see the current values."; Controls.Add(pmS); y += 38;
            Label pmN = new Label(); pmN.Left = 8; pmN.Top = y; pmN.Width = 700; pmN.Height = 64; pmN.ForeColor = Color.DarkRed; pmN.Text = "These send the same ASUS firmware settings Armoury Crate uses (Silent / Performance / Turbo, and the 60 / 80 / 100 % charge limit). Each press asks for one admin approval. NOT tested on a real laptop yet. Armoury Crate or a BIOS update may set them back. The Windows power plan below is separate."; Controls.Add(pmN); y += 68;
            Btn("Silent", 8, y, delegate { pmS.Text = AtkLite.RunElevated(AtkLite.PerfMode, 2); });
            Btn("Performance", 180, y, delegate { pmS.Text = AtkLite.RunElevated(AtkLite.PerfMode, 0); });
            Btn("Turbo", 350, y, delegate { pmS.Text = AtkLite.RunElevated(AtkLite.PerfMode, 1); });
            Btn("Read current", 520, y, delegate { pmS.Text = AtkLite.Current(); }); y += 38;
            Btn("Charge limit 60 %", 8, y, delegate { pmS.Text = AtkLite.RunElevated(AtkLite.BatLimit, 60); });
            Btn("Charge limit 80 %", 180, y, delegate { pmS.Text = AtkLite.RunElevated(AtkLite.BatLimit, 80); });
            Btn("Charge limit 100 %", 350, y, delegate { pmS.Text = AtkLite.RunElevated(AtkLite.BatLimit, 100); }); y += 44;

            Head("3. Power plan", y); y += 24;
            plan = new Label(); plan.Left = 8; plan.Top = y + 6; plan.Width = 330; plan.Height = 34; plan.Text = "Active: " + BoostCore.ActivePlan().Split('|').GetValue(BoostCore.ActivePlan().Contains("|") ? 1 : 0); Controls.Add(plan);
            Btn("High performance", 340, y, delegate { BoostCore.HighPlan(true); plan.Text = "Active: " + BoostCore.ActivePlan().Split('|').GetValue(BoostCore.ActivePlan().Contains("|") ? 1 : 0); });
            Btn("Undo", 510, y, delegate { BoostCore.HighPlan(false); plan.Text = "Active: " + BoostCore.ActivePlan().Split('|').GetValue(BoostCore.ActivePlan().Contains("|") ? 1 : 0); }); y += 36;
            Label pw = new Label(); pw.Text = "High performance can reduce battery life. Undo returns the plan you had."; pw.Left = 8; pw.Top = y; pw.Width = 700; Controls.Add(pw); y += 34;

            Head("4. Heavy programs (AutoCAD, Revit, 3ds Max, Photoshop): use the fast graphics card", y); y += 24;
            gpuList = new ListBox(); gpuList.Left = 8; gpuList.Top = y; gpuList.Width = 700; gpuList.Height = 70; Controls.Add(gpuList); y += 76;
            Btn("Add program (.exe)...", 8, y, delegate { using (OpenFileDialog d = new OpenFileDialog()) { d.Filter = "Programs|*.exe"; if (d.ShowDialog() == DialogResult.OK) { BoostCore.GpuSet(d.FileName, true); LoadGpu(); } } });
            Btn("Remove selected", 180, y, delegate { if (gpuList.SelectedItem != null) { BoostCore.GpuSet((string)gpuList.SelectedItem, false); LoadGpu(); } }); y += 44;

            Head("5. Faster shutdown", y); y += 24;
            Label sd = new Label(); sd.Text = "Lowers the wait for stuck services to 2 s (needs admin). Stuck-app waits are on the Speed tweaks tab. Undo restores your old value."; sd.Left = 8; sd.Top = y; sd.Width = 700; sd.Height = 34; Controls.Add(sd); y += 36;
            Btn("Faster shutdown ON", 8, y, delegate { List<string> c = new List<string>(); c.Add(BoostCore.ShutdownCmd(true)); BoostCore.Elevated(c); });
            Btn("Undo", 180, y, delegate { List<string> c = new List<string>(); c.Add(BoostCore.ShutdownCmd(false)); BoostCore.Elevated(c); }); y += 44;

            Head("6. Lag sources (admin, each with undo)", y); y += 24;
            foreach (HkTweak t in HkTweak.All)
            {
                HkTweak tt = t; CheckBox cb = new CheckBox(); cb.Text = t.Name; cb.Left = 8; cb.Top = y; cb.Width = 700; cb.Checked = t.On; cb.Font = new Font(Font, FontStyle.Bold); Controls.Add(cb); y += 24;
                Label d = new Label(); d.Text = t.Desc; d.Left = 28; d.Top = y; d.Width = 680; d.Height = 34; d.ForeColor = Color.DimGray; Controls.Add(d); y += 38;
                cb.Click += delegate { List<string> c = new List<string>(); c.Add(cb.Checked ? tt.ApplyCmd() : tt.UndoCmd()); BoostCore.Elevated(c); };
            }
            Head("7. Network", y); y += 24;
            Btn("Flush DNS cache", 8, y, delegate { BoostCore.Run("ipconfig.exe", "/flushdns", 8000); Log.Add("DNS cache flushed"); MessageBox.Show("DNS cache cleared."); });
            Label nw = new Label(); nw.Text = "Wi-Fi speed depends mostly on the router and signal. This only clears stale lookups."; nw.Left = 180; nw.Top = y + 8; nw.Width = 530; Controls.Add(nw); y += 44;
            LoadSU(); LoadSV(); LoadGpu();
        }
        Label Head(string s, int y) { Label l = new Label(); l.Text = s; l.Left = 8; l.Top = y; l.Width = 700; l.Font = new Font(Font, FontStyle.Bold); Controls.Add(l); return l; }
        Button Btn(string s, int x, int y, EventHandler h) { Button b = new Button(); b.Text = s; b.Left = x; b.Top = y; b.Width = 160; b.Height = 30; b.Click += h; Controls.Add(b); return b; }
        void LoadSU()
        {
            su.Items.Clear();
            foreach (StartItem s in BoostCore.Startup()) { ListViewItem it = new ListViewItem(s.Name); it.SubItems.Add(s.Locked ? "protected" : (s.Disabled ? "disabled" : "on")); it.SubItems.Add(s.Cmd); it.Tag = s; if (s.Locked) it.ForeColor = Color.Gray; su.Items.Add(it); }
        }
        void LoadSV()
        {
            sv.Items.Clear();
            foreach (SvcItem s in BoostCore.AsusServices()) { ListViewItem it = new ListViewItem(s.Display); it.SubItems.Add(s.Start == 2 ? (s.Delayed ? "Automatic (delayed)" : "Automatic") : (s.Start == 3 ? "Manual" : (s.Start == 4 ? "Disabled" : "Other"))); it.SubItems.Add(s.Name); it.Tag = s; sv.Items.Add(it); }
        }
        void LoadGpu() { gpuList.Items.Clear(); foreach (string s in BoostCore.GpuList()) gpuList.Items.Add(s); }
    }
}
