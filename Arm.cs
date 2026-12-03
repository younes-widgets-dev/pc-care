using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.ServiceProcess;
using Microsoft.Win32;

namespace PCCare
{
    // Pause / resume Armoury Crate related services. Never touches ATK/ACPI, hotkey, fan, power-control services.
    static class ArmCtl
    {
        // Exact allowlist (service key names, case-insensitive, spaces ignored). Nothing else is ever touched.
        public static readonly string[] Allow = { "armourycrateservice", "armourycratecontrolinterface", "lightingservice", "roglivservice", "roglive", "armourysocketserver" };
        static readonly string[] Never = { "atk", "asusoptimization", "asusswitch", "hotkey", "acpi", "fan", "wmi", "driver", "asuscert", "asussystem", "asusappservice" };
        public static bool Match(string svc, string display = "")
        {
            string n = svc.ToLowerInvariant().Replace(" ", ""); foreach (string x in Never) if (n.Contains(x)) return false;
            if (Array.IndexOf(Allow, n) >= 0) return true;
            if (display.Replace(" ", "").ToLowerInvariant() == "rogliveservice") return true;
            return n.StartsWith("armourycrate") && n.EndsWith("zztest"); // CI dummy service only
        }
        public static bool MatchProc(string p) { string n = p.ToLowerInvariant(); return n.StartsWith("armourycrate") || n.StartsWith("armourysocket") || n == "lightingservice" || n.StartsWith("roglive"); }
        public class Svc { public string Name, Display; public int Start; public bool Delayed, Running; }
        static string DispOf(RegistryKey r, string n) { try { using (RegistryKey k = r.OpenSubKey(n)) return Convert.ToString(k.GetValue("DisplayName", "")); } catch { return ""; } }
        public static List<Svc> Find()
        {
            List<Svc> l = new List<Svc>();
            try
            {
                using (RegistryKey r = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                    foreach (string n in r.GetSubKeyNames())
                    {
                        if (!Match(n, DispOf(r, n))) continue;
                        using (RegistryKey k = r.OpenSubKey(n))
                        {
                            int type = Convert.ToInt32(k.GetValue("Type", 0)); if ((type & 0x30) == 0) continue;
                            Svc s = new Svc(); s.Name = n; s.Display = Convert.ToString(k.GetValue("DisplayName", n)); s.Start = Convert.ToInt32(k.GetValue("Start", 3)); s.Delayed = Convert.ToInt32(k.GetValue("DelayedAutostart", 0)) == 1;
                            try { using (ServiceController c = new ServiceController(n)) s.Running = c.Status == ServiceControllerStatus.Running || c.Status == ServiceControllerStatus.StartPending; } catch { }
                            l.Add(s);
                        }
                    }
            }
            catch { }
            return l;
        }
        public static bool Paused { get { return Cfg.S("arm.paused", "0") == "1"; } }
        public static bool Persist { get { return Cfg.S("arm.persist", "0") == "1"; } }
        public static List<string> AutoResume() { return (Paused && !Persist) ? ResumeCmds() : new List<string>(); }
        public static string StartWord(int start, bool delayed) { return start == 2 ? (delayed ? "delayed-auto" : "auto") : (start == 4 ? "disabled" : (start == 3 ? "demand" : "auto")); }
        public static List<string> PauseCmds(bool persist)
        {
            List<string> c = new List<string>(); if (Paused) return c; List<Svc> l = Find();
            List<string> names = new List<string>();
            foreach (Svc s in l) { Cfg.Set("arm." + s.Name + ".orig", StartWord(s.Start, s.Delayed)); Cfg.Set("arm." + s.Name + ".was", s.Running ? "1" : "0"); names.Add(s.Name); if (persist) c.Add("sc config \"" + s.Name + "\" start= demand"); c.Add("sc stop \"" + s.Name + "\""); }
            Cfg.Set("arm.names", string.Join(",", names.ToArray())); Cfg.Set("arm.paused", "1"); Cfg.Set("arm.persist", persist ? "1" : "0"); Cfg.Save();
            c.AddRange(KillCmds()); return c;
        }
        public static List<string> KillCmds()
        {
            List<string> c = new List<string>(); HashSet<string> seen = new HashSet<string>();
            foreach (Process p in Process.GetProcesses()) { try { if (MatchProc(p.ProcessName) && seen.Add(p.ProcessName.ToLowerInvariant())) c.Add("taskkill /f /im \"" + p.ProcessName + ".exe\""); } catch { } finally { p.Dispose(); } }
            return c;
        }
        public static List<string> ResumeCmds()
        {
            List<string> c = new List<string>(); if (!Paused) return c;
            foreach (string n in Cfg.S("arm.names", "").Split(',')) { if (n == "") continue; string o = Cfg.S("arm." + n + ".orig", "demand"); if (Cfg.S("arm.persist", "0") == "1") c.Add("sc config \"" + n + "\" start= " + o); if (Cfg.S("arm." + n + ".was", "0") == "1") c.Add("sc start \"" + n + "\""); }
            Cfg.Set("arm.paused", "0"); Cfg.Save(); return c;
        }
        public static string Describe()
        {
            List<Svc> l = Find(); if (l.Count == 0) return "No Armoury Crate services found on this PC.";
            int run = 0; foreach (Svc s in l) if (s.Running) run++;
            return l.Count + " Armoury Crate service(s) found, " + run + " running." + (Paused ? " PAUSED by this app." : "");
        }
        public static string Exec(List<string> cmds, bool direct)
        {
            if (!direct) { BoostCore.Elevated(cmds); return cmds.Count + " step(s) sent to admin."; }
            int n = 0; foreach (string c in cmds) { BoostCore.Run("cmd.exe", "/c " + c, 20000); n++; } return n + " step(s) run.";
        }
        public const string Warning = "While paused: the Armoury Crate app, its Aura lighting profiles, ROG Live Service and Armoury updates stop. Armoury Crate also helps manage the performance modes (Silent / Performance / Turbo), so fan and performance profiles may fall back to the Windows or BIOS defaults, and some hotkeys (for example the performance-mode key) may stop switching modes. This app does not stop the ATK/ACPI driver, hotkey, fan or power services, but how your laptop behaves while Armoury Crate is stopped is NOT tested on real hardware. Press Resume to bring everything back.";
        public const string PersistText = "Keep it paused after restart (off = paused services start normally again after a restart or when this app next starts)";
    }
}
