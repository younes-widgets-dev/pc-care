using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PCCare
{
    class Prog { public string Name, Publisher, Uninstall, Location, Key, Hive, Version; public bool Hidden, Broken, Protected; }
    class Left { public string Kind, Path, Info; public bool Admin; public bool Ok; }

    static class Uninst
    {
        static readonly string[] Deny = { "microsoft", "windows", "driver", "nvidia", "intel", "realtek", "amd ", "vcredist", "visual c++", ".net", "webview2", "asus system", "armoury" };
        static string Norm(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), @"[^a-z0-9]", ""); }
        static string Base(string n)
        {   // name without version numbers and bitness, e.g. "Foo 3.2 (x64)" -> "foo"
            string x = Regex.Replace(n ?? "", @"\(.*?\)|\bv?\d+(\.\d+)+\b|\bx(64|86)\b|\b64-bit\b|\b32-bit\b", " "); return Norm(x);
        }
        public static List<Prog> List(bool hidden)
        {
            List<Prog> l = new List<Prog>(); HashSet<string> seen = new HashSet<string>();
            Scan(l, seen, Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", "HKCU", hidden);
            Scan(l, seen, Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM", hidden);
            Scan(l, seen, Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM32", hidden);
            l.Sort(delegate (Prog a, Prog b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return l;
        }
        static void Scan(List<Prog> l, HashSet<string> seen, RegistryKey root, string sub, string hive, bool hidden)
        {
            try
            {
                using (RegistryKey r = root.OpenSubKey(sub))
                {
                    if (r == null) return;
                    foreach (string n in r.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey k = r.OpenSubKey(n))
                            {
                                string dn = k.GetValue("DisplayName") as string; if (string.IsNullOrEmpty(dn)) continue;
                                Prog p = new Prog(); p.Name = dn; p.Key = sub + "\\" + n; p.Hive = hive; p.Publisher = k.GetValue("Publisher") as string ?? ""; p.Version = k.GetValue("DisplayVersion") as string ?? "";
                                p.Uninstall = k.GetValue("UninstallString") as string ?? ""; p.Location = (k.GetValue("InstallLocation") as string ?? "").Trim().Trim('"');
                                p.Hidden = Convert.ToInt32(k.GetValue("SystemComponent", 0)) == 1 || k.GetValue("ParentKeyName") != null;
                                string low = (dn + " " + p.Publisher).ToLowerInvariant();
                                foreach (string d in Deny) if (low.Contains(d)) p.Protected = true;
                                if (p.Protected && !hidden) continue;
                                if (p.Hidden && !hidden) continue;
                                if (p.Uninstall != "") { string exe = ExeOf(p.Uninstall); if (exe != "" && !exe.ToLowerInvariant().Contains("msiexec") && !File.Exists(exe)) p.Broken = true; }
                                string id = Norm(dn) + "|" + p.Version; if (!seen.Add(id)) continue;
                                l.Add(p);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }
        static string ExeOf(string cmd)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim()); if (cmd.StartsWith("\"")) { int i = cmd.IndexOf('"', 1); return i > 0 ? cmd.Substring(1, i - 1) : ""; }
            Match m = Regex.Match(cmd, @"^(.*?\.exe)", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : "";
        }
        public static string RestorePoint()
        {
            try
            {
                ProcessStartInfo p = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"Checkpoint-Computer -Description 'PC Care before uninstall' -RestorePointType APPLICATION_UNINSTALL -ErrorAction Stop; 'ok'\"");
                p.UseShellExecute = true; p.Verb = "runas"; p.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process q = Process.Start(p)) { q.WaitForExit(90000); return q.ExitCode == 0 ? "requested" : "exit " + q.ExitCode; }
            }
            catch (Exception ex) { return "not created: " + ex.Message; }
        }
        public static string RestorePointDirect()
        {
            return BoostCore.Run("powershell.exe", "-NoProfile -Command \"try { Checkpoint-Computer -Description 'PC Care before uninstall' -RestorePointType APPLICATION_UNINSTALL -ErrorAction Stop; 'ok' } catch { 'fail ' + $_.Exception.Message }\"", 90000).Trim();
        }
        public static void RunUninstaller(Prog p)
        {
            Log.Add("Running official uninstaller: " + p.Name);
            ProcessStartInfo i = new ProcessStartInfo("cmd.exe", "/c \"" + p.Uninstall + "\""); i.UseShellExecute = false; i.CreateNoWindow = false;
            using (Process q = Process.Start(i)) q.WaitForExit();
        }
        // ---- leftovers ----
        static bool NameMatch(string folderName, Prog p)
        {
            string f = Norm(folderName); if (f.Length < 4) return false;
            if (f == Norm(p.Name) || f == Base(p.Name)) return true;
            return false;
        }
        static string[] Roots()
        {
            List<string> r = new List<string>();
            foreach (string s in new string[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
                if (!string.IsNullOrEmpty(s) && !r.Contains(s)) r.Add(s);
            return r.ToArray();
        }
        public static bool SafeFolder(string path)
        {
            try
            {
                string full = Path.GetFullPath(path).TrimEnd('\\'); string low = full.ToLowerInvariant();
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).ToLowerInvariant();
                if (low.StartsWith(win)) return false;
                if (low.Contains("\\microsoft") || low.Contains("\\windowsapps") || low.Contains("\\windows ") || low.Contains("\\drivers") || low.Contains("\\system32") || low.Contains("\\common files")) return false;
                foreach (string r in Roots()) if (string.Equals(full, r.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
                if (Path.GetPathRoot(full).TrimEnd('\\').Length == full.Length) return false;
                bool inRoot = false; foreach (string r in Roots()) if (low.StartsWith(r.TrimEnd('\\').ToLowerInvariant() + "\\")) inRoot = true;
                return inRoot;
            }
            catch { return false; }
        }
        public static bool SafeReg(string path)
        {
            string low = path.ToLowerInvariant().Replace("/", "\\");
            if (low.Contains("\\microsoft\\") || low.EndsWith("\\microsoft") || low.Contains("\\classes") || low.Contains("\\policies") || low.Contains("\\windows")) { if (!low.Contains("\\currentversion\\uninstall\\") && !low.Contains("\\currentversion\\run")) return false; }
            return low.Split('\\').Length >= 3;
        }
        public static List<Left> Leftovers(Prog p)
        {
            List<Left> l = new List<Left>(); HashSet<string> seen = new HashSet<string>(); string locLow = (p.Location ?? "").TrimEnd('\\').ToLowerInvariant();
            // folders
            if (locLow != "" && Directory.Exists(p.Location) && SafeFolder(p.Location)) AddL(l, seen, "Folder", p.Location, "install location", !IsUserPath(p.Location));
            foreach (string root in Roots())
            {
                try
                {
                    string[] subs = Directory.GetDirectories(root);
                    foreach (string d in subs)
                    {
                        string n = Path.GetFileName(d);
                        if (NameMatch(n, p) || (p.Publisher != "" && Norm(n) == Norm(p.Publisher) && Norm(p.Publisher).Length >= 4 && false))
                            if (SafeFolder(d)) AddL(l, seen, "Folder", d, "name matches", !IsUserPath(d));
                        if (p.Publisher != "" && Norm(n) == Norm(p.Publisher) && SafeFolder(d))
                        {   // publisher folder: only the app's own subfolder
                            foreach (string sd in Directory.GetDirectories(d)) if (NameMatch(Path.GetFileName(sd), p) && SafeFolder(sd)) AddL(l, seen, "Folder", sd, "publisher folder", !IsUserPath(sd));
                        }
                    }
                }
                catch { }
            }
            // registry
            string[] rr = { @"Software", @"Software\WOW6432Node" };
            foreach (RegistryKey hive in new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                bool hk = hive == Registry.CurrentUser;
                foreach (string baseSub in rr)
                {
                    if (hk && baseSub.Contains("WOW")) continue;
                    try
                    {
                        using (RegistryKey b = hive.OpenSubKey(baseSub))
                        {
                            if (b == null) continue;
                            foreach (string n in b.GetSubKeyNames())
                            {
                                if (NameMatch(n, p) && SafeReg(baseSub + "\\" + n)) AddL(l, seen, "Registry", (hk ? "HKCU\\" : "HKLM\\") + baseSub + "\\" + n, "name matches", !hk);
                                else if (p.Publisher != "" && Norm(n) == Norm(p.Publisher) && Norm(n).Length >= 4)
                                    using (RegistryKey pk = b.OpenSubKey(n)) { if (pk != null) foreach (string sn in pk.GetSubKeyNames()) if (NameMatch(sn, p) && SafeReg(baseSub + "\\" + n + "\\" + sn)) AddL(l, seen, "Registry", (hk ? "HKCU\\" : "HKLM\\") + baseSub + "\\" + n + "\\" + sn, "publisher key", !hk); }
                            }
                        }
                    }
                    catch { }
                }
            }
            if (p.Key != null && p.Key.Length > 0) { string h = p.Hive == "HKCU" ? "HKCU\\" : "HKLM\\"; try { using (RegistryKey t = (p.Hive == "HKCU" ? Registry.CurrentUser : Registry.LocalMachine).OpenSubKey(p.Key)) { if (t != null && SafeReg(p.Key)) AddL(l, seen, "Registry", h + p.Key, "uninstall entry still present", p.Hive != "HKCU"); } } catch { } }
            // startup entries
            foreach (StartItem s in BoostCore.Startup())
            {
                string low = (s.Cmd ?? "").ToLowerInvariant();
                if ((locLow != "" && low.Contains(locLow)) || NameMatch(s.Name, p))
                {
                    if (low.Contains("\\windows\\") || low.Contains("microsoft")) continue;
                    string hv = s.Src == "HKCU" ? "HKCU" : "HKLM"; string sub = s.Src == "HKLM32" ? @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" : @"Software\Microsoft\Windows\CurrentVersion\Run";
                    AddL(l, seen, "Startup entry", hv + "\\" + sub + "|" + s.Name, s.Cmd, s.Src != "HKCU");
                }
            }
            // services (non-driver only)
            try
            {
                using (RegistryKey r = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                    foreach (string n in r.GetSubKeyNames())
                        using (RegistryKey k = r.OpenSubKey(n))
                        {
                            int type = Convert.ToInt32(k.GetValue("Type", 0)); if ((type & 0x30) == 0 || (type & 0x0F) != 0) continue;
                            string img = (Convert.ToString(k.GetValue("ImagePath")) ?? "").ToLowerInvariant();
                            if (img.Contains("\\windows\\") || img.Contains("svchost")) continue;
                            if ((locLow != "" && img.Contains(locLow)) || NameMatch(n, p)) AddL(l, seen, "Service", n, img, true);
                        }
            }
            catch { }
            // scheduled tasks
            try
            {
                string td = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks");
                foreach (string f in Directory.GetFiles(td, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(td.Length + 1); if (rel.ToLowerInvariant().StartsWith("microsoft")) continue;
                    string txt; try { txt = File.ReadAllText(f).ToLowerInvariant(); } catch { continue; }
                    Match m = Regex.Match(txt, @"<command>(.*?)</command>"); string cmd = m.Success ? m.Groups[1].Value : "";
                    if ((locLow != "" && cmd.Contains(locLow)) || NameMatch(Path.GetFileName(f), p)) AddL(l, seen, "Scheduled task", "\\" + rel, cmd, true);
                }
            }
            catch { }
            return l;
        }
        static bool IsUserPath(string p) { string u = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).ToLowerInvariant(); return p.ToLowerInvariant().StartsWith(u + "\\"); }
        static void AddL(List<Left> l, HashSet<string> seen, string kind, string path, string info, bool admin) { if (seen.Add(kind + "|" + path.ToLowerInvariant())) { Left x = new Left(); x.Kind = kind; x.Path = path; x.Info = info; x.Admin = admin; l.Add(x); } }

        // Removes the ticked items. In-process where no admin is needed; the rest go through one elevated batch (or directly when already admin).
        public static string Remove(List<Left> items, bool direct)
        {
            List<string> cmds = new List<string>(); int done = 0, queued = 0;
            foreach (Left x in items)
            {
                try
                {
                    if (x.Kind == "Folder")
                    {
                        if (!SafeFolder(x.Path)) { Log.Add("Refused unsafe folder: " + x.Path); continue; }
                        if (!x.Admin || direct) { try { Directory.Delete(x.Path, true); done++; Log.Add("Removed folder: " + x.Path); } catch (Exception ex) { cmds.Add("rd /s /q \"" + x.Path + "\""); queued++; Log.Add("Folder needs admin: " + ex.Message); } }
                        else { cmds.Add("rd /s /q \"" + x.Path + "\""); queued++; }
                    }
                    else if (x.Kind == "Registry" || x.Kind == "Startup entry")
                    {
                        string path = x.Path, val = null; if (x.Kind == "Startup entry") { int i = path.IndexOf('|'); val = path.Substring(i + 1); path = path.Substring(0, i); }
                        bool hk = path.StartsWith("HKCU\\"); string sub = path.Substring(5);
                        if (x.Kind == "Registry" && !SafeReg(sub)) { Log.Add("Refused unsafe key: " + path); continue; }
                        if (hk || direct)
                        {
                            RegistryKey root = hk ? Registry.CurrentUser : Registry.LocalMachine;
                            if (val != null) { using (RegistryKey k = root.OpenSubKey(sub, true)) { if (k != null) k.DeleteValue(val, false); } }
                            else root.DeleteSubKeyTree(sub, false);
                            done++; Log.Add("Removed registry: " + path + (val != null ? " [" + val + "]" : ""));
                        }
                        else { cmds.Add(val != null ? "reg delete \"" + path + "\" /v \"" + val + "\" /f" : "reg delete \"" + path + "\" /f"); queued++; }
                    }
                    else if (x.Kind == "Service") { string c = "sc stop \"" + x.Path + "\" & sc delete \"" + x.Path + "\""; if (direct) { BoostCore.Run("cmd.exe", "/c " + c, 15000); done++; } else { cmds.Add(c); queued++; } }
                    else if (x.Kind == "Scheduled task") { string c = "schtasks /delete /tn \"" + x.Path.TrimStart('\\') + "\" /f"; if (direct) { BoostCore.Run("cmd.exe", "/c " + c, 15000); done++; } else { cmds.Add(c); queued++; } }
                }
                catch (Exception ex) { Log.Add("Could not remove " + x.Path + ": " + ex.Message); }
            }
            if (cmds.Count > 0) { if (direct) foreach (string c in cmds) BoostCore.Run("cmd.exe", "/c " + c, 15000); else BoostCore.Elevated(cmds); }
            return "removed now: " + done + ", sent to admin: " + queued;
        }

        public static string SelfTest()
        {
            StringBuilder o = new StringBuilder();
            string app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string inst = Path.Combine(lad, "ZzDummyApp"), ad = Path.Combine(app, "ZzDummyApp"), cd = Path.Combine(pd, "ZzDummyApp"), ms = Path.Combine(pd, "Microsoft", "ZzDummyApp"), keep = Path.Combine(app, "ZzDummyApp", "keepme");
            Directory.CreateDirectory(inst); File.WriteAllText(Path.Combine(inst, "a.dll"), "x"); File.WriteAllText(Path.Combine(inst, "svc.exe"), "x");
            Directory.CreateDirectory(ad); File.WriteAllText(Path.Combine(ad, "cfg.ini"), "x"); Directory.CreateDirectory(cd); File.WriteAllText(Path.Combine(cd, "d.bin"), "x");
            Directory.CreateDirectory(ms); File.WriteAllText(Path.Combine(ms, "m.bin"), "x");
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\ZzDummyCorp\ZzDummyApp")) k.SetValue("x", 1);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\ZzDummyApp"))
            { k.SetValue("DisplayName", "ZzDummyApp 1.2.3"); k.SetValue("Publisher", "ZzDummyCorp"); k.SetValue("InstallLocation", inst); k.SetValue("UninstallString", "cmd /c exit 0"); k.SetValue("DisplayVersion", "1.2.3"); }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) k.SetValue("ZzDummyApp", "\"" + Path.Combine(inst, "svc.exe") + "\"");
            BoostCore.Run("schtasks.exe", "/create /tn ZzDummyTask /tr \"" + Path.Combine(inst, "svc.exe") + "\" /sc onlogon /f", 15000);
            BoostCore.Run("sc.exe", "create ZzDummyApp binPath= \"" + Path.Combine(inst, "svc.exe") + "\" start= demand", 15000);
            List<Prog> ps = List(false); Prog p = ps.Find(x => x.Name.StartsWith("ZzDummyApp"));
            o.AppendLine("RESULT uninst listed=" + ps.Count + " dummyFound=" + (p != null) + (p != null ? " broken=" + p.Broken : ""));
            if (p == null) return o.ToString();
            o.AppendLine("RESULT restorepoint " + RestorePointDirect());
            RunUninstaller(p); o.AppendLine("RESULT official-uninstaller ran");
            List<Left> l = Leftovers(p); StringBuilder kinds = new StringBuilder(); foreach (Left x in l) kinds.Append(x.Kind + ":" + x.Path + "; ");
            o.AppendLine("RESULT leftovers count=" + l.Count + " " + kinds);
            bool msHit = l.Exists(x => x.Path.ToLowerInvariant().Contains("microsoft\\zz")); o.AppendLine("RESULT microsoft-folder-excluded=" + !msHit);
            Left decoy = l.Find(x => x.Kind == "Folder" && x.Path == cd); List<Left> sel = new List<Left>(l); if (decoy != null) sel.Remove(decoy);
            o.AppendLine("RESULT remove " + Remove(sel, true));
            Thread.Sleep(1500);
            bool gone = !Directory.Exists(inst) && !Directory.Exists(ad) && Registry.CurrentUser.OpenSubKey(@"Software\ZzDummyCorp\ZzDummyApp") == null && Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\ZzDummyApp") == null;
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) gone &= k.GetValue("ZzDummyApp") == null;
            string sq = BoostCore.Run("sc.exe", "query ZzDummyApp", 8000), tq = BoostCore.Run("schtasks.exe", "/query /tn ZzDummyTask", 8000);
            o.AppendLine("RESULT ticked-removed=" + gone + " service-gone=" + sq.Contains("1060") + " task-gone=" + !tq.Contains("ZzDummyTask"));
            o.AppendLine("RESULT unticked-kept=" + (decoy == null || Directory.Exists(cd)) + " microsoft-folder-kept=" + Directory.Exists(ms));
            try { Directory.Delete(cd, true); Directory.Delete(ms, true); } catch { }
            return o.ToString();
        }
    }

    class UninstTab : TabPage
    {
        ListView progs, left; CheckBox hid; Prog cur; Label status;
        public UninstTab() : base("Uninstaller")
        {
            int y = 8;
            Label h = new Label(); h.Text = "Deep uninstall: creates a restore point, runs the program's own uninstaller, then shows what it left behind. Only what you tick is removed. Windows, Microsoft and driver items are protected."; h.Left = 8; h.Top = y; h.Width = 700; h.Height = 34; Controls.Add(h); y += 38;
            hid = new CheckBox(); hid.Text = "Show hidden and broken entries"; hid.Left = 8; hid.Top = y; hid.Width = 260; hid.CheckedChanged += delegate { Load(); }; Controls.Add(hid); y += 28;
            progs = new ListView(); progs.View = View.Details; progs.FullRowSelect = true; progs.MultiSelect = false; progs.Left = 8; progs.Top = y; progs.Width = 700; progs.Height = 190;
            progs.Columns.Add("Program", 280); progs.Columns.Add("Version", 90); progs.Columns.Add("Publisher", 170); progs.Columns.Add("State", 130); Controls.Add(progs); y += 196;
            Button b = new Button(); b.Text = "Uninstall + scan leftovers"; b.Left = 8; b.Top = y; b.Width = 200; b.Height = 30; b.Click += delegate { DoUninstall(); }; Controls.Add(b);
            Button b2 = new Button(); b2.Text = "Scan leftovers only"; b2.Left = 220; b2.Top = y; b2.Width = 160; b2.Height = 30; b2.Click += delegate { if (Pick()) Scan(); }; Controls.Add(b2);
            status = new Label(); status.Left = 390; status.Top = y + 8; status.Width = 320; Controls.Add(status); y += 40;
            Label t = new Label(); t.Text = "Leftover preview (nothing is ticked by default)"; t.Left = 8; t.Top = y; t.Width = 500; t.Font = new Font(Font, FontStyle.Bold); Controls.Add(t); y += 22;
            left = new ListView(); left.View = View.Details; left.CheckBoxes = true; left.FullRowSelect = true; left.Left = 8; left.Top = y; left.Width = 700; left.Height = 160;
            left.Columns.Add("Type", 100); left.Columns.Add("Item", 420); left.Columns.Add("Why", 170); Controls.Add(left); y += 166;
            Button r = new Button(); r.Text = "Remove ticked"; r.Left = 8; r.Top = y; r.Width = 160; r.Height = 30; r.Click += delegate { Remove(); }; Controls.Add(r);
            AutoScroll = true; Load();
        }
        void Load()
        {
            progs.Items.Clear();
            foreach (Prog p in Uninst.List(hid.Checked)) { ListViewItem it = new ListViewItem(p.Name); it.SubItems.Add(p.Version); it.SubItems.Add(p.Publisher); it.SubItems.Add(p.Protected ? "protected" : (p.Broken ? "broken entry" : (p.Hidden ? "hidden" : ""))); it.Tag = p; if (p.Protected) it.ForeColor = Color.Gray; progs.Items.Add(it); }
        }
        bool Pick() { if (progs.SelectedItems.Count == 0) { MessageBox.Show("Select a program first."); return false; } cur = (Prog)progs.SelectedItems[0].Tag; if (cur.Protected) { MessageBox.Show("This item is protected and cannot be removed here."); return false; } return true; }
        void DoUninstall()
        {
            if (!Pick()) return;
            if (MessageBox.Show("Uninstall " + cur.Name + "?\nA restore point is created first, then the program's own uninstaller runs.", "PC Care", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            status.Text = "Creating restore point..."; Application.DoEvents(); string rp = Uninst.RestorePoint(); Log.Add("Restore point: " + rp);
            if (cur.Uninstall != "") { status.Text = "Running uninstaller..."; Application.DoEvents(); try { Uninst.RunUninstaller(cur); } catch (Exception ex) { Log.Add("Uninstaller error: " + ex.Message); } }
            Scan(); Load();
        }
        void Scan()
        {
            status.Text = "Scanning..."; Application.DoEvents(); left.Items.Clear();
            foreach (Left x in Uninst.Leftovers(cur)) { ListViewItem it = new ListViewItem(x.Kind); it.SubItems.Add(x.Path); it.SubItems.Add(x.Info); it.Tag = x; left.Items.Add(it); }
            status.Text = left.Items.Count + " leftover item(s) found.";
        }
        void Remove()
        {
            List<Left> sel = new List<Left>(); foreach (ListViewItem it in left.CheckedItems) sel.Add((Left)it.Tag);
            if (sel.Count == 0) { MessageBox.Show("Tick the items to remove."); return; }
            if (MessageBox.Show("Remove " + sel.Count + " ticked item(s)? This cannot be undone (the restore point can).", "PC Care", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            status.Text = Uninst.Remove(sel, false); Log.Add("Leftover removal: " + status.Text);
            if (cur != null) { Thread.Sleep(1500); Scan(); }
        }
    }
}
