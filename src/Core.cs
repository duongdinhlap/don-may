using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace DonMay
{
    static class Util
    {
        public static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DonMay");
        public static string LogFile => Path.Combine(DataDir, "nhat-ky.txt");

        public static void Log(string s)
        {
            try { Directory.CreateDirectory(DataDir); File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss  ") + s + Environment.NewLine, Encoding.UTF8); }
            catch { }
        }

        public static string Size(long b)
        {
            if (b <= 0) return "0 MB";
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0") + " MB";
            return "dưới 1 MB";
        }

        public static string SystemExe(string name) => Path.Combine(Environment.SystemDirectory, name);

        /// Chạy một lệnh ẩn, trả về mã thoát; -1 nếu không chạy được hoặc quá giờ.
        public static int Run(string exe, string args, out string output, int timeoutMs = 120000)
        {
            output = "";
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                var sb = new StringBuilder();
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { };
                    p.Start();
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return -1; }
                    p.WaitForExit();
                    lock (sb) output = sb.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { Log("Lỗi chạy " + exe + ": " + ex.Message); return -1; }
        }

        public static int PowerShell(string script, out string output, int timeoutMs = 120000)
        {
            script = "$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script;
            var enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            return Run(SystemExe(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc, out output, timeoutMs);
        }

        public static bool CreateRestorePoint()
        {
            var rc = PowerShell("try{Checkpoint-Computer -Description 'Truoc khi dung Don May' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop -WarningAction SilentlyContinue}catch{exit 1}", out _, 300000);
            Log("Tạo điểm khôi phục: " + (rc == 0 ? "được" : "không được"));
            return rc == 0;
        }

        public static bool AnyProcess(params string[] names)
        {
            foreach (var n in names)
            {
                var ps = Process.GetProcessesByName(n);
                foreach (var p in ps) p.Dispose();
                if (ps.Length > 0) return true;
            }
            return false;
        }
    }

    // ---------------------------------------------------------------- RÁC
    class JunkItem
    {
        public string Name, Note;
        public bool Default = true;
        public TimeSpan MinAge = TimeSpan.Zero;
        public List<string> Roots = new List<string>();   // thư mục: chỉ xoá phần bên trong
        public List<string> Files = new List<string>();
        public string[] BlockIfRunning = new string[0];
        public bool IsRecycleBin, IsWindowsUpdate;
        public long Size;
    }

    static class Junk
    {
        [StructLayout(LayoutKind.Sequential, Pack = 0)]
        struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref SHQUERYRBINFO i);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr h, string root, uint flags);

        public static List<JunkItem> Build()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var prog = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var day = TimeSpan.FromDays(1);
            var l = new List<JunkItem>();
            if (local == "" || win == "" || prog == "") return l;

            l.Add(new JunkItem { Name = "File tạm của các chương trình", Note = "Chỉ xoá file cũ hơn 1 ngày", MinAge = day, Roots = { Path.Combine(local, "Temp") } });
            l.Add(new JunkItem { Name = "File tạm của Windows", Note = "Chỉ xoá file cũ hơn 1 ngày", MinAge = day, Roots = { Path.Combine(win, "Temp") } });
            l.Add(new JunkItem { Name = "File cập nhật Windows đã tải về", Note = "Windows tự tải lại nếu cần", IsWindowsUpdate = true, Roots = { Path.Combine(win, @"SoftwareDistribution\Download") } });
            Browser(l, "Google Chrome", Path.Combine(local, @"Google\Chrome\User Data"), "chrome");
            Browser(l, "Microsoft Edge", Path.Combine(local, @"Microsoft\Edge\User Data"), "msedge");
            Browser(l, "Cốc Cốc", Path.Combine(local, @"CocCoc\Browser\User Data"), "browser");
            Browser(l, "Brave", Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"), "brave");
            var ff = new JunkItem { Name = "Bộ nhớ đệm Firefox", Note = "Không mất mật khẩu, dấu trang", BlockIfRunning = new[] { "firefox" } };
            foreach (var p in SubDirs(Path.Combine(local, @"Mozilla\Firefox\Profiles"))) AddDir(ff, Path.Combine(p, "cache2"));
            if (ff.Roots.Count > 0) l.Add(ff);
            l.Add(new JunkItem
            {
                Name = "Báo cáo lỗi và file ghi sự cố", Note = "Chỉ cần khi kỹ thuật viên tìm lỗi",
                Roots = { Path.Combine(local, "CrashDumps"), Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue"),
                          Path.Combine(prog, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(prog, @"Microsoft\Windows\WER\ReportQueue"), Path.Combine(win, "Minidump") },
                Files = { Path.Combine(win, "MEMORY.DMP") }
            });
            l.Add(new JunkItem { Name = "Thùng rác", Note = "Xoá hẳn, không lấy lại được. Hãy xem lại trước", IsRecycleBin = true, Default = false });
            return l;
        }

        static void Browser(List<JunkItem> l, string name, string userData, string proc)
        {
            var it = new JunkItem { Name = "Bộ nhớ đệm " + name, Note = "Không mất mật khẩu, dấu trang, lịch sử", BlockIfRunning = new[] { proc } };
            foreach (var p in SubDirs(userData))
                foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" }) AddDir(it, Path.Combine(p, c));
            foreach (var c in new[] { "ShaderCache", "GrShaderCache" }) AddDir(it, Path.Combine(userData, c));
            if (it.Roots.Count > 0) l.Add(it);
        }
        static void AddDir(JunkItem i, string d) { if (Directory.Exists(d)) i.Roots.Add(d); }
        static string[] SubDirs(string d) { try { return Directory.Exists(d) ? Directory.GetDirectories(d) : new string[0]; } catch { return new string[0]; } }

        public static void Measure(JunkItem it)
        {
            it.Size = 0;
            if (it.IsRecycleBin)
            {
                try { var q = new SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)) }; if (SHQueryRecycleBinW(null, ref q) == 0) it.Size = q.i64Size; } catch { }
                return;
            }
            it.Size = Walk(it, false);
        }

        /// Trả về số byte đã xoá. blocked = lý do bỏ qua cả mục.
        public static long Clean(JunkItem it, out string blocked)
        {
            blocked = null;
            if (it.BlockIfRunning.Length > 0 && Util.AnyProcess(it.BlockIfRunning)) { blocked = "đang mở, hãy đóng rồi dọn lại"; return 0; }
            if (it.IsRecycleBin)
            {
                Measure(it);
                if (it.Size == 0) return 0;
                int hr = SHEmptyRecycleBinW(IntPtr.Zero, null, 1 | 2 | 4);
                if (hr != 0) { blocked = "Windows không cho xoá"; return 0; }
                return it.Size;
            }
            bool restart = false;
            if (it.IsWindowsUpdate)
            {
                Util.Run(Util.SystemExe("sc.exe"), "query wuauserv", out var o);
                restart = o.Contains("RUNNING");
                if (restart) Util.Run(Util.SystemExe("net.exe"), "stop wuauserv /y", out _);
            }
            try { return Walk(it, true); }
            finally { if (restart) Util.Run(Util.SystemExe("net.exe"), "start wuauserv", out _); }
        }

        static long Walk(JunkItem it, bool delete)
        {
            long n = 0;
            var limit = DateTime.UtcNow - it.MinAge;
            foreach (var r in it.Roots)
            {
                var d = new DirectoryInfo(r);
                if (d.Exists && !IsLink(d)) n += WalkDir(d, limit, delete);
            }
            foreach (var f in it.Files) { var fi = new FileInfo(f); if (fi.Exists) n += OneFile(fi, limit, delete); }
            return n;
        }

        // Không bao giờ đi theo liên kết (junction/symlink): nó có thể trỏ tới dữ liệu thật của người dùng.
        static bool IsLink(FileSystemInfo f) => (f.Attributes & FileAttributes.ReparsePoint) != 0;

        static long WalkDir(DirectoryInfo dir, DateTime limit, bool delete)
        {
            long n = 0;
            FileSystemInfo[] items;
            try { items = dir.GetFileSystemInfos(); } catch { return 0; }
            foreach (var e in items)
            {
                try
                {
                    if (IsLink(e)) continue;
                    if (e is FileInfo f) { n += OneFile(f, limit, delete); continue; }
                    var d = (DirectoryInfo)e;
                    bool old = Newest(d) <= limit;
                    n += WalkDir(d, limit, delete);
                    if (delete && old) d.Delete(false);  // chỉ thành công khi thư mục đã trống
                }
                catch { }
            }
            return n;
        }

        static DateTime Newest(FileSystemInfo f) => f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc;

        static long OneFile(FileInfo f, DateTime limit, bool delete)
        {
            try
            {
                if (Newest(f) > limit) return 0;
                long len = f.Length;
                if (delete) { if (f.IsReadOnly) f.IsReadOnly = false; f.Delete(); }
                return len;
            }
            catch { return 0; } // đang được dùng: bỏ qua
        }
    }

    // ---------------------------------------------------------------- CHƯƠNG TRÌNH
    class AppItem
    {
        public string Name, Publisher = "", KeyPath, Uninstall, QuietUninstall, MsiCode, PackageFullName;
        public RegistryHive Hive; public RegistryView View;
        public long Size; public string Date = "";
        public bool Keep, Suggest;
        public bool IsStore => PackageFullName != null;
    }

    static class Apps
    {
        static readonly Regex KeepRx = new Regex(@"visual c\+\+|\.net |\.net$|driver|chipset|firmware|realtek|\bintel\b|nvidia|\bamd\b|radeon|synaptics|elan |bluetooth|webview2|microsoft edge|windows sdk|unikey|evkey|bitlocker|touchpad|hotkey|update health", RegexOptions.IgnoreCase);
        static readonly Regex SuggestRx = new Regex(@"toolbar|wildtangent|web ?companion|driver booster|driverpack|pc accelerate|reimage|mypc ?backup|segurazo|adobe flash|java\(tm\) 6|java 6 |java 7 |silverlight|ask search", RegexOptions.IgnoreCase);

        static readonly Dictionary<string, string> StoreNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"Microsoft.BingNews","Tin tức (Microsoft News)"},{"Microsoft.BingWeather","Thời tiết"},{"Microsoft.GetHelp","Trợ giúp (Get Help)"},{"Microsoft.Getstarted","Mẹo dùng Windows (Tips)"},
            {"Microsoft.MicrosoftSolitaireCollection","Trò chơi xếp bài (Solitaire)"},{"Microsoft.Microsoft3DViewer","Xem mô hình 3D (3D Viewer)"},{"Microsoft.MixedReality.Portal","Mixed Reality Portal"},
            {"Microsoft.WindowsFeedbackHub","Góp ý cho Microsoft (Feedback Hub)"},{"Microsoft.WindowsMaps","Bản đồ (Windows Maps)"},{"Microsoft.ZuneVideo","Phim & TV"},{"Microsoft.Print3D","Print 3D"},
            {"Microsoft.MicrosoftOfficeHub","Quảng cáo Office (Office Hub)"},{"Microsoft.SkypeApp","Skype"},{"Microsoft.People","Danh bạ (People)"},{"Clipchamp.Clipchamp","Dựng video Clipchamp"},
            {"Microsoft.XboxApp","Xbox"},{"Microsoft.GamingApp","Xbox"},{"Microsoft.Todos","Microsoft To Do"},{"Microsoft.PowerAutomateDesktop","Power Automate"},{"MicrosoftTeams","Teams (cá nhân)"},
            {"Microsoft.549981C3F5F10","Cortana"}
        };
        static readonly HashSet<string> NoSuggest = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Microsoft.SkypeApp", "Microsoft.Todos", "MicrosoftTeams", "Microsoft.BingWeather", "Microsoft.People", "Clipchamp.Clipchamp", "Microsoft.PowerAutomateDesktop" };
        static readonly Regex StoreSuggest = new Regex(@"CandyCrush|BubbleWitch|MarchofEmpires|Disney|HiddenCity|FarmVille|RoyalRevolt|Asphalt|Twitter|TikTok", RegexOptions.IgnoreCase);
        static readonly Regex StoreKeep = new Regex(@"WindowsStore|StorePurchaseApp|DesktopAppInstaller|SecHealthUI|Extension|LanguageExperience|WindowsNotepad|Windows\.Photos|WindowsCalculator|WindowsTerminal|WindowsCamera|ScreenSketch|Paint$|Realtek|NVIDIA|Intel|AdvancedMicro|AMD|Dolby|Synaptics|ELAN|WebExperience|CrossDevice|WindowsAppRuntime|XboxIdentityProvider|Edge", RegexOptions.IgnoreCase);

        public static List<AppItem> Desktop()
        {
            const string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            var list = new List<AppItem>();
            var src = new List<Tuple<RegistryHive, RegistryView>> { Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64), Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32), Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default) };
            if (!Environment.Is64BitOperatingSystem) src.RemoveAt(0);
            foreach (var s in src)
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(s.Item1, s.Item2))
                    using (var root = b.OpenSubKey(path))
                    {
                        if (root == null) continue;
                        foreach (var sub in root.GetSubKeyNames())
                            try { using (var k = root.OpenSubKey(sub)) { var a = Read(k, sub); if (a != null) { a.Hive = s.Item1; a.View = s.Item2; a.KeyPath = path + "\\" + sub; list.Add(a); } } }
                            catch { }
                    }
                }
                catch (Exception ex) { Util.Log("Đọc danh sách chương trình: " + ex.Message); }
            }
            return list.GroupBy(a => a.Name + "|" + (a.MsiCode ?? a.Uninstall)).Select(g => g.First()).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static AppItem Read(RegistryKey k, string sub)
        {
            string S(string n) => (k.GetValue(n) as string ?? "").Trim();
            int I(string n) { try { return Convert.ToInt32(k.GetValue(n) ?? 0); } catch { return 0; } }
            var name = S("DisplayName");
            if (name == "" || I("SystemComponent") == 1 || S("ParentKeyName") != "" || I("NoRemove") == 1) return null;
            var a = new AppItem { Name = name, Publisher = S("Publisher"), Uninstall = S("UninstallString"), QuietUninstall = S("QuietUninstallString") };
            if (I("WindowsInstaller") == 1 && Guid.TryParseExact(sub, "B", out _)) a.MsiCode = sub;
            if (a.Uninstall == "" && a.QuietUninstall == "" && a.MsiCode == null) return null;
            a.Size = (long)(uint)I("EstimatedSize") * 1024;
            var d = S("InstallDate");
            if (Regex.IsMatch(d, @"^\d{8}$")) a.Date = d.Substring(6) + "/" + d.Substring(4, 2) + "/" + d.Substring(0, 4);
            a.Suggest = SuggestRx.IsMatch(name);
            a.Keep = !a.Suggest && KeepRx.IsMatch(name + " ");
            return a;
        }

        public static List<AppItem> Store()
        {
            var list = new List<AppItem>();
            Util.PowerShell("Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and -not $_.IsResourcePackage -and $_.SignatureKind -ne 'System' } | ForEach-Object { $_.Name + '|' + $_.PackageFullName }", out var o);
            foreach (var line in o.Split('\n'))
            {
                var p = line.Trim().Split('|');
                if (p.Length != 2 || !Regex.IsMatch(p[1], @"^[\w.\-~]+$")) continue;
                bool known = StoreNames.TryGetValue(p[0], out var nice);
                var a = new AppItem { Name = known ? nice : p[0], PackageFullName = p[1], Publisher = "Ứng dụng Microsoft Store" };
                a.Suggest = (known && !NoSuggest.Contains(p[0])) || StoreSuggest.IsMatch(p[0]);
                a.Keep = !a.Suggest && !known && StoreKeep.IsMatch(p[0]);
                list.Add(a);
            }
            return list.OrderBy(a => a.Name).ToList();
        }

        public static bool Exists(AppItem a)
        {
            try { using (var b = RegistryKey.OpenBaseKey(a.Hive, a.View)) using (var k = b.OpenSubKey(a.KeyPath)) return k != null; }
            catch { return true; }
        }

        /// Tách "C:\Program Files\X\unins.exe /S" thành file và tham số.
        public static bool Split(string cmd, out string exe, out string args)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim()); exe = cmd; args = "";
            if (cmd.StartsWith("\""))
            {
                int e = cmd.IndexOf('"', 1);
                if (e < 0) return false;
                exe = cmd.Substring(1, e - 1); args = cmd.Substring(e + 1).Trim();
                return exe != "";
            }
            foreach (Match m in Regex.Matches(cmd, @"\.exe(?=\s|$)", RegexOptions.IgnoreCase))
            {
                var c = cmd.Substring(0, m.Index + 4);
                if (File.Exists(c) || !c.Contains("\\")) { exe = c; args = cmd.Substring(m.Index + 4).Trim(); return true; }
            }
            return false;
        }

        /// Trả về null nếu đã gỡ xong, ngược lại là lý do.
        public static string Remove(AppItem a, bool quiet, Func<bool> skip)
        {
            if (a.IsStore)
            {
                int rc = Util.PowerShell("try{Remove-AppxPackage -Package '" + a.PackageFullName + "' -ErrorAction Stop}catch{exit 1}", out _, 300000);
                return rc == 0 ? null : "Windows không cho gỡ";
            }
            string exe, args;
            if (a.MsiCode != null) { exe = Util.SystemExe("msiexec.exe"); args = "/x " + a.MsiCode + (quiet ? " /qb /norestart" : " /norestart"); }
            else
            {
                var cmd = (quiet && a.QuietUninstall != "") || a.Uninstall == "" ? a.QuietUninstall : a.Uninstall;
                if (!Split(cmd, out exe, out args)) return "không tìm thấy bộ gỡ cài đặt";
            }
            int code;
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true }))
                {
                    if (p == null) return "không mở được bộ gỡ cài đặt";
                    while (!p.WaitForExit(400)) if (skip()) return Exists(a) ? "bạn đã bỏ qua" : null;
                    code = p.ExitCode;
                }
            }
            catch (Exception ex) { return ex.Message; }
            if (a.MsiCode != null && (code == 0 || code == 3010 || code == 1641)) return null;
            // Nhiều bộ gỡ tự chép sang thư mục tạm rồi chạy tiếp, nên phải chờ tới khi mục trong registry biến mất.
            var idle = Stopwatch.StartNew();
            while (Exists(a))
            {
                if (skip()) return "bạn đã bỏ qua";
                if (Util.AnyProcess("Au_", "Un_A", "Un_B", "Un", "_iu14D2N", "_unins", "GLB")) idle.Restart();
                if (idle.Elapsed.TotalSeconds > 20) return "chưa gỡ xong hoặc đã bị huỷ (mã " + code + ")";
                Thread.Sleep(400);
            }
            return null;
        }
    }

    // ---------------------------------------------------------------- KHỞI ĐỘNG CÙNG WINDOWS
    class StartItem
    {
        public string Name, Command, Value; public bool Enabled;
        public RegistryHive Hive; public string Approved;
    }

    static class Startup
    {
        const string Base = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        static RegistryView Native => Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;

        public static List<StartItem> List()
        {
            var l = new List<StartItem>();
            const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
            FromRun(l, RegistryHive.CurrentUser, run, "Run");
            FromRun(l, RegistryHive.LocalMachine, run, "Run");
            if (Environment.Is64BitOperatingSystem) FromRun(l, RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32");
            FromFolder(l, RegistryHive.CurrentUser, Environment.SpecialFolder.Startup);
            FromFolder(l, RegistryHive.LocalMachine, Environment.SpecialFolder.CommonStartup);
            return l.OrderBy(x => x.Name).ToList();
        }

        static void FromRun(List<StartItem> l, RegistryHive h, string path, string approved)
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(h, Native))
                using (var k = b.OpenSubKey(path))
                    if (k != null)
                        foreach (var n in k.GetValueNames().Where(n => n != ""))
                            l.Add(Fill(new StartItem { Name = n, Value = n, Command = Convert.ToString(k.GetValue(n)), Hive = h, Approved = approved }));
            }
            catch (Exception ex) { Util.Log("Đọc mục khởi động: " + ex.Message); }
        }

        static void FromFolder(List<StartItem> l, RegistryHive h, Environment.SpecialFolder f)
        {
            try
            {
                var d = Environment.GetFolderPath(f);
                if (d == "" || !Directory.Exists(d)) return;
                foreach (var p in Directory.GetFiles(d).Where(p => !p.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                    l.Add(Fill(new StartItem { Name = Path.GetFileNameWithoutExtension(p), Value = Path.GetFileName(p), Command = p, Hive = h, Approved = "StartupFolder" }));
            }
            catch { }
        }

        static StartItem Fill(StartItem s)
        {
            s.Enabled = true;
            using (var b = RegistryKey.OpenBaseKey(s.Hive, Native))
            using (var k = b.OpenSubKey(Base + s.Approved))
                if (k?.GetValue(s.Value) is byte[] v && v.Length > 0) s.Enabled = (v[0] & 1) == 0;
            return s;
        }

        // Cùng cơ chế với Task Manager, nên bật lại được ở cả hai nơi.
        public static void Set(StartItem s, bool on)
        {
            var v = new byte[12]; v[0] = (byte)(on ? 2 : 3);
            if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(v, 4);
            using (var b = RegistryKey.OpenBaseKey(s.Hive, Native))
            using (var k = b.CreateSubKey(Base + s.Approved)) k.SetValue(s.Value, v, RegistryValueKind.Binary);
            s.Enabled = on;
            Util.Log((on ? "Bật" : "Tắt") + " khởi động cùng Windows: " + s.Name);
        }
    }

    // ---------------------------------------------------------------- TĂNG TỐC
    class RegSet { public string Key, Name; public object Value; }
    class Tweak { public string Id, Name, Note; public bool Default = true, Power, Animations; public RegSet[] Regs = new RegSet[0]; }

    static class Tweaks
    {
        const string Store = @"Software\DonMay";
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfoW(uint a, uint p, IntPtr v, uint f);
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "SystemParametersInfoW")] static extern bool SpiGet(uint a, uint p, ref int v, uint f);
        [StructLayout(LayoutKind.Sequential)] struct ANIMATIONINFO { public int cb, min; }
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "SystemParametersInfoW")] static extern bool SpiAnim(uint a, uint p, ref ANIMATIONINFO v, uint f);

        static RegSet R(string k, string n, object v) => new RegSet { Key = k, Name = n, Value = v };
        const string CDM = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

        public static readonly Tweak[] All =
        {
            new Tweak { Id = "hieu-ung", Name = "Bớt hiệu ứng chuyển động và trong suốt", Note = "Cửa sổ mở nhanh hơn trên máy yếu", Animations = true, Regs = new[] {
                R(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0),
                R(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0) } },
            new Tweak { Id = "quang-cao", Name = "Tắt gợi ý và ứng dụng quảng cáo tự cài", Note = "Windows ngừng tự cài ứng dụng gợi ý", Regs = new[] {
                R(CDM, "SilentInstalledAppsEnabled", 0), R(CDM, "SystemPaneSuggestionsEnabled", 0), R(CDM, "SoftLandingEnabled", 0),
                R(CDM, "SubscribedContent-338388Enabled", 0), R(CDM, "SubscribedContent-338389Enabled", 0) } },
            new Tweak { Id = "quay-game", Name = "Tắt quay màn hình trò chơi chạy ngầm", Note = "Không cần nếu bạn không quay game", Regs = new[] {
                R(@"System\GameConfigStore", "GameDVR_Enabled", 0),
                R(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0) } },
            new Tweak { Id = "nguon", Name = "Chế độ nguồn hiệu suất cao", Note = "Laptop sẽ nóng và tốn pin hơn", Power = true, Default = false },
        };

        public static bool Applied(Tweak t) { using (var k = Registry.CurrentUser.OpenSubKey(Store + "\\" + t.Id)) return k != null; }

        public static string Apply(Tweak t)
        {
            if (Applied(t)) return null;
            using (var bk = Registry.CurrentUser.CreateSubKey(Store + "\\" + t.Id))
            {
                if (t.Power)
                {
                    Util.Run(Util.SystemExe("powercfg.exe"), "/getactivescheme", out var o);
                    var m = Regex.Match(o, @"[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}");
                    if (m.Success) bk.SetValue("scheme", m.Value);
                    if (Util.Run(Util.SystemExe("powercfg.exe"), "/setactive SCHEME_MIN", out _) != 0)
                    { Registry.CurrentUser.DeleteSubKeyTree(Store + "\\" + t.Id, false); return "máy này không có chế độ hiệu suất cao"; }
                }
                for (int i = 0; i < t.Regs.Length; i++)
                    using (var k = Registry.CurrentUser.CreateSubKey(t.Regs[i].Key))
                    {
                        var old = k.GetValue(t.Regs[i].Name);
                        if (old is int) bk.SetValue("r" + i, old);
                        k.SetValue(t.Regs[i].Name, t.Regs[i].Value, RegistryValueKind.DWord);
                    }
                if (t.Animations)
                {
                    int client = 1; SpiGet(0x1042, 0, ref client, 0);
                    var ai = new ANIMATIONINFO { cb = 8, min = 1 }; SpiAnim(0x48, 8, ref ai, 0);
                    bk.SetValue("client", client); bk.SetValue("min", ai.min);
                    SetAnim(0, 0);
                }
            }
            Util.Log("Bật tối ưu: " + t.Name);
            return null;
        }

        static void SetAnim(int client, int min)
        {
            SystemParametersInfoW(0x1043, 0, (IntPtr)client, 3);
            var ai = new ANIMATIONINFO { cb = 8, min = min }; SpiAnim(0x49, 8, ref ai, 3);
        }

        public static string Revert(Tweak t)
        {
            using (var bk = Registry.CurrentUser.OpenSubKey(Store + "\\" + t.Id))
            {
                if (bk == null) return null;
                if (t.Power && Util.Run(Util.SystemExe("powercfg.exe"), "/setactive " + (bk.GetValue("scheme") as string ?? "SCHEME_BALANCED"), out _) != 0) return "không đổi lại được chế độ nguồn";
                for (int i = 0; i < t.Regs.Length; i++)
                    using (var k = Registry.CurrentUser.CreateSubKey(t.Regs[i].Key))
                    {
                        var old = bk.GetValue("r" + i);
                        if (old == null) k.DeleteValue(t.Regs[i].Name, false); else k.SetValue(t.Regs[i].Name, old, RegistryValueKind.DWord);
                    }
                if (t.Animations) SetAnim((int)bk.GetValue("client", 1), (int)bk.GetValue("min", 1));
            }
            Registry.CurrentUser.DeleteSubKeyTree(Store + "\\" + t.Id, false);
            Util.Log("Hoàn tác tối ưu: " + t.Name);
            return null;
        }
    }

    // ---------------------------------------------------------------- TÌNH TRẠNG MÁY
    static class Info
    {
        [StructLayout(LayoutKind.Sequential)]
        class MEMSTAT { public uint len = 64, load; public ulong total, avail, a, b, c, d, e; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MEMSTAT m);

        public static string Report()
        {
            var sb = new StringBuilder(); var tips = new List<string>();
            string RegS(string key, string n) { try { using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Default)) using (var k = b.OpenSubKey(key)) return Convert.ToString(k?.GetValue(n)); } catch { return ""; } }
            const string cv = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            var os = RegS(cv, "ProductName"); int.TryParse(RegS(cv, "CurrentBuildNumber"), out int build);
            if (build >= 22000) os = os.Replace("Windows 10", "Windows 11");
            sb.AppendLine("Windows:   " + os + " (bản dựng " + build + ")");
            sb.AppendLine("Bộ xử lý:   " + RegS(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString").Trim());

            var m = new MEMSTAT();
            try
            {
                if (GlobalMemoryStatusEx(m))
                {
                    sb.AppendLine("Bộ nhớ RAM:   " + Util.Size((long)m.total) + ", đang dùng " + m.load + "%");
                    if (m.total < 7UL << 30) tips.Add("RAM dưới 8 GB. Nếu máy cho phép, lắp thêm RAM sẽ giúp nhiều.");
                    else if (m.load > 80) tips.Add("RAM đang dùng trên 80%. Hãy tắt bớt chương trình ở thẻ \"Khởi động cùng máy\".");
                }
            }
            catch { }
            try
            {
                var c = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                sb.AppendLine("Ổ " + c.Name.TrimEnd('\\') + "   còn trống " + Util.Size(c.AvailableFreeSpace) + " trên " + Util.Size(c.TotalSize));
                if (c.AvailableFreeSpace < c.TotalSize * 0.15) tips.Add("Ổ cài Windows còn trống dưới 15%. Hãy dọn rác và gỡ bớt chương trình lớn.");
            }
            catch { }
            Util.PowerShell("Get-Partition -DriveLetter $env:SystemDrive[0] | Get-Disk | Get-PhysicalDisk | ForEach-Object { [string]$_.MediaType }", out var disk, 30000);
            if (disk.Contains("SSD")) sb.AppendLine("Loại ổ cứng:   SSD (nhanh)");
            else if (disk.Contains("HDD")) { sb.AppendLine("Loại ổ cứng:   HDD (chậm)"); tips.Insert(0, "Máy đang dùng ổ HDD, thường là nguyên nhân chính làm máy chậm. Thay bằng ổ SSD có tác dụng hơn mọi phần mềm dọn máy."); }
            else sb.AppendLine("Loại ổ cứng:   không xác định được");
            var up = TimeSpan.FromMilliseconds((uint)Environment.TickCount);
            if (up.TotalDays >= 7) tips.Add("Máy đã " + (int)up.TotalDays + " ngày chưa khởi động lại. Hãy chọn Restart.");

            sb.AppendLine().AppendLine("Chương trình đang dùng nhiều RAM nhất:");
            try
            {
                foreach (var g in Process.GetProcesses().GroupBy(p => p.ProcessName).Select(g => new { g.Key, S = g.Sum(p => { try { return p.WorkingSet64; } catch { return 0L; } }) }).OrderByDescending(x => x.S).Take(6))
                    sb.AppendLine("   •  " + g.Key + ":  " + Util.Size(g.S));
            }
            catch { }
            sb.AppendLine().AppendLine("Nên làm:");
            if (tips.Count == 0) tips.Add("Chưa thấy vấn đề lớn. Hãy dọn rác và tắt bớt chương trình khởi động cùng máy.");
            foreach (var t in tips) sb.AppendLine("   •  " + t);
            return sb.ToString();
        }
    }
}
