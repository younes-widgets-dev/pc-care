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
        static readonly string[] Never = { "atk", "asusoptimization", "asusswitch", "hotkey", "acpi", "fan", "wmi", "driver", "asuscert", "asussystem" };
        public static bool Match(string svc)
        {
            string n = svc.ToLowerInvariant(); foreach (string x in Never) if (n.Contains(x)) return false;
            return n.StartsWith("armourycrate") || n == "lightingservice" || n.StartsWith("roglive") || n.StartsWith("rog live") || n.StartsWith("armourysocket");
        }
        public static bool MatchProc(string p) { string n = p.ToLowerInvariant(); return n.StartsWith("armourycrate") || n.StartsWith("armourysocket") || n == "lightingservice" || n.StartsWith("roglive") || n.StartsWith("armoury"); }
        public class Svc { public string Name, Display; public int Start; public bool Delayed, Running; }
        public static List<Svc> Find()
        {
            List<Svc> l = new List<Svc>();
            try
            {
                using (RegistryKey r = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                    foreach (string n in r.GetSubKeyNames())
                    {
                        if (!Match(n)) continue;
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
        public static string StartWord(int start, bool delayed) { return start == 2 ? (delayed ? "delayed-auto" : "auto") : (start == 4 ? "disabled" : (start == 3 ? "demand" : "auto")); }
        public static List<string> PauseCmds(bool strong)
        {
            List<string> c = new List<string>(); if (Paused) return c; List<Svc> l = Find();
            List<string> names = new List<string>();
            foreach (Svc s in l) { Cfg.Set("arm." + s.Name + ".orig", StartWord(s.Start, s.Delayed)); Cfg.Set("arm." + s.Name + ".was", s.Running ? "1" : "0"); names.Add(s.Name); c.Add("sc config \"" + s.Name + "\" start= " + (strong ? "disabled" : "demand")); c.Add("sc stop \"" + s.Name + "\""); }
            Cfg.Set("arm.names", string.Join(",", names.ToArray())); Cfg.Set("arm.paused", "1"); Cfg.Save();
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
            foreach (string n in Cfg.S("arm.names", "").Split(',')) { if (n == "") continue; string o = Cfg.S("arm." + n + ".orig", "demand"); c.Add("sc config \"" + n + "\" start= " + o); if (Cfg.S("arm." + n + ".was", "0") == "1") c.Add("sc start \"" + n + "\""); }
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
        public const string Warning = "While paused: the Armoury Crate app, its Aura lighting profiles, ROG Live Service and Armoury updates stop. Fn keys, fans and power control keep working, because those drivers and services are not touched. Press Resume to bring everything back as it was.";
    }
}
