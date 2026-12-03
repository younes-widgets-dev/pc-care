using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace PCCare
{
    // Talks to the ASUS ATK ACPI driver (same driver Armoury Crate and the open-source g-helper use).
    // Only two settings are ever written: performance mode (0x00120075) and battery charge limit (0x00120057).
    static class AtkLite
    {
        const uint CONTROL_CODE = 0x0022240C, DSTS = 0x53545344, DEVS = 0x53564544;
        public const uint PerfMode = 0x00120075, BatLimit = 0x00120057;
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sa, uint d, uint f, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(IntPtr h, uint code, byte[] i, uint il, byte[] o, uint ol, ref uint ret, IntPtr ov);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        public static string Last = "";
        public static byte[] Packet(uint method, byte[] args) { byte[] b = new byte[8 + args.Length]; BitConverter.GetBytes(method).CopyTo(b, 0); BitConverter.GetBytes((uint)args.Length).CopyTo(b, 4); args.CopyTo(b, 8); return b; }
        static byte[] Call(uint method, byte[] args)
        {
            IntPtr h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            if (h == new IntPtr(-1)) { Last = "ASUS ATK driver not available (error " + Marshal.GetLastWin32Error() + ")"; return null; }
            try
            {
                byte[] inb = Packet(method, args), o = new byte[16]; uint ret = 0;
                if (!DeviceIoControl(h, CONTROL_CODE, inb, (uint)inb.Length, o, (uint)o.Length, ref ret, IntPtr.Zero)) { Last = "ATK call failed (error " + Marshal.GetLastWin32Error() + ")"; return null; }
                return o;
            }
            finally { CloseHandle(h); }
        }
        public static int Get(uint dev) { byte[] a = new byte[8]; BitConverter.GetBytes(dev).CopyTo(a, 0); byte[] r = Call(DSTS, a); return r == null ? int.MinValue : BitConverter.ToInt32(r, 0) - 65536; }
        public static bool Set(uint dev, int v) { byte[] a = new byte[8]; BitConverter.GetBytes(dev).CopyTo(a, 0); BitConverter.GetBytes((uint)v).CopyTo(a, 4); byte[] r = Call(DEVS, a); return r != null && BitConverter.ToInt32(r, 0) == 1; }
        public static string ModeName(int m) { return m == 0 ? "Performance (balanced)" : m == 1 ? "Turbo" : m == 2 ? "Silent" : "unknown (" + m + ")"; }
        // Safe values only. Returns null when the request is allowed.
        public static string Validate(uint dev, int v)
        {
            if (dev == PerfMode) return (v >= 0 && v <= 2) ? null : "mode must be 0, 1 or 2";
            if (dev == BatLimit) return (v == 60 || v == 80 || v == 100) ? null : "charge limit must be 60, 80 or 100";
            return "this device id is not allowed";
        }
        // Runs with admin rights in a second copy of this program: writes the result to atk.txt
        public static string RunElevated(uint dev, int v)
        {
            string err = Validate(dev, v); if (err != null) return err;
            string f = Path.Combine(Cfg.Dir, "atk.txt"); try { File.Delete(f); } catch { }
            ProcessStartInfo p = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--atk " + dev + " " + v); p.UseShellExecute = true; p.Verb = "runas"; p.WindowStyle = ProcessWindowStyle.Hidden;
            try { using (Process q = Process.Start(p)) { if (q != null) q.WaitForExit(15000); } } catch (Exception ex) { return "Cancelled: " + ex.Message; }
            return File.Exists(f) ? File.ReadAllText(f).Trim() : "No answer from the admin helper.";
        }
        public static void Cli(string[] a)
        {
            string f = Path.Combine(Cfg.Dir, "atk.txt"); uint dev; int v;
            if (a.Length < 3 || !uint.TryParse(a[1], out dev) || !int.TryParse(a[2], out v)) { File.WriteAllText(f, "bad arguments"); return; }
            string err = Validate(dev, v); if (err != null) { File.WriteAllText(f, err); return; }
            bool ok = Set(dev, v); int back = ok ? Get(dev) : int.MinValue;
            File.WriteAllText(f, ok ? "Sent to the laptop. Read back: " + (dev == PerfMode ? ModeName(back) : back + "%") : "Not accepted. " + Last);
        }
        public static string Current()
        {
            int m = Get(PerfMode), b = Get(BatLimit);
            if (m == int.MinValue && b == int.MinValue) return "Current values could not be read without admin rights, or this laptop does not offer the ASUS interface. (" + Last + ")";
            return "Now: mode " + (m == int.MinValue ? "?" : ModeName(m)) + ", charge limit " + (b == int.MinValue ? "?" : b + "%");
        }
        public static string SelfTest()
        {
            string r = "RESULT atk packet-len=" + Packet(DEVS, new byte[8]).Length + " validate-mode9=" + (Validate(PerfMode, 9) != null) + " validate-limit80=" + (Validate(BatLimit, 80) == null) + " validate-limit95=" + (Validate(BatLimit, 95) != null) + " validate-otherdev=" + (Validate(0x00050021, 1) != null);
            int g = Get(PerfMode); r += "\nRESULT atk missing-driver-clean=" + (g == int.MinValue || g > -65536) + " note=" + Last; return r;
        }
    }
}
