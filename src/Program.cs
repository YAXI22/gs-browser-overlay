using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace GSOverlay
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Native.EnableDpiAwareness();

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Local\GSBrowserOverlay.SingleInstance", out createdNew))
            {
                if (!createdNew) return;   // 已有一个在跑，静默退出
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try
                {
                    Application.Run(new OverlayForm());
                }
                catch (Exception ex)
                {
                    Log.Error("主循环异常", ex);
                }
                finally
                {
                    GC.KeepAlive(mutex);
                }
            }
        }
    }

    internal static class Log
    {
        private static readonly string File_ =
            Path.Combine(AppPaths.DataDir, "overlay.log");

        internal static void Write(string msg)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                FileInfo fi = new FileInfo(File_);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                File.AppendAllText(File_, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine,
                                   new UTF8Encoding(false));
            }
            catch { }
        }

        internal static void Error(string where, Exception ex)
        {
            Write("ERR " + where + ": " + (ex == null ? "未知" : ex.GetType().Name + ": " + ex.Message));
            if (ex != null) Write(ex.StackTrace ?? "");
        }
    }

    internal static class AppPaths
    {
        internal static string ExeDir
        {
            get { return Path.GetDirectoryName(Application.ExecutablePath); }
        }

        /// <summary>插件根目录（Overlay 的上一级，里面有 config.ini）。</summary>
        internal static string PluginDir
        {
            get
            {
                DirectoryInfo d = new DirectoryInfo(ExeDir).Parent;
                return d == null ? ExeDir : d.FullName;
            }
        }

        /// <summary>数据目录：%LOCALAPPDATA% → 系统临时目录 → 程序目录，逐级回退（应对只读/受限环境）。</summary>
        internal static string DataDir
        {
            get
            {
                string[] candidates =
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GSBrowserOverlay"),
                    Path.Combine(Path.GetTempPath(), "GSBrowserOverlay"),
                    Path.Combine(ExeDir, "data")
                };
                foreach (string dir in candidates)
                {
                    try
                    {
                        Directory.CreateDirectory(dir);
                        string probe = Path.Combine(dir, ".probe");
                        File.WriteAllText(probe, "1");
                        File.Delete(probe);
                        return dir;
                    }
                    catch { }
                }
                return ExeDir;
            }
        }
    }

    /// <summary>配置：先读插件根目录的 config.ini（启动器插件面板会写它），再用 overlay 自己的 settings.ini 覆盖。</summary>
    internal sealed class Settings
    {
        public string Url = "https://www.bilibili.com/";
        public double Speed = 1.0;
        public Rectangle Bounds = Rectangle.Empty;
        public int HotkeyShow = 0x42;      // Ctrl+Alt+B
        public int HotkeyPlay = 0x50;      // Ctrl+Alt+P
        public int HotkeySpeedUp = 0xBB;   // Ctrl+Alt+=
        public int HotkeySpeedDown = 0xBD; // Ctrl+Alt+-
        public int HotkeyMove = 0x56;      // Ctrl+Alt+V 移动窗口（M 常被输入法占用）
        public bool ClearCacheOnExit = true;   // 退出时清缓存（保留登录）
        public string ExtraArgs = "";          // 追加给 WebView2 内核的参数（调试用）
        public bool SoftwareCompositing = true;  // 软件合成：游戏在前台时不掉帧

        private static string SettingsFile
        {
            get { return Path.Combine(AppPaths.ExeDir, "settings.ini"); }
        }

        internal static Settings Load()
        {
            Settings s = new Settings();
            string pluginIni = Path.Combine(AppPaths.PluginDir, "config.ini");
            s.ApplyIni(pluginIni, true);
            s.ApplyIni(SettingsFile, false);
            return s;
        }

        private void ApplyIni(string path, bool isPluginConfig)
        {
            Dictionary<string, string> map = Ini.Read(path);
            if (map == null || map.Count == 0) return;

            string v;
            if (isPluginConfig)
            {
                if (map.TryGetValue("StartPage", out v) && v.Length > 0) Url = v;
                if (map.TryGetValue("DefaultSpeed", out v)) Speed = ParseSpeed(v, Speed);
            }
            else
            {
                if (map.TryGetValue("Url", out v) && v.Length > 0) Url = v;
                if (map.TryGetValue("Speed", out v)) Speed = ParseSpeed(v, Speed);
                if (map.TryGetValue("X", out v)) { int x; int.TryParse(v, out x); Bounds = new Rectangle(x, Bounds.Y, Bounds.Width, Bounds.Height); }
                if (map.TryGetValue("Y", out v)) { int y; int.TryParse(v, out y); Bounds = new Rectangle(Bounds.X, y, Bounds.Width, Bounds.Height); }
                if (map.TryGetValue("W", out v)) { int w; if (int.TryParse(v, out w) && w > 200) Bounds = new Rectangle(Bounds.X, Bounds.Y, w, Bounds.Height); }
                if (map.TryGetValue("H", out v)) { int h; if (int.TryParse(v, out h) && h > 150) Bounds = new Rectangle(Bounds.X, Bounds.Y, Bounds.Width, h); }
            }

            if (map.TryGetValue("HotkeyShow", out v)) { int k; if (int.TryParse(v, out k) && k > 0) HotkeyShow = k; }
            if (map.TryGetValue("HotkeyPlayPause", out v)) { int k; if (int.TryParse(v, out k) && k > 0) HotkeyPlay = k; }
            if (map.TryGetValue("HotkeySpeedUp", out v)) { int k; if (int.TryParse(v, out k) && k > 0) HotkeySpeedUp = k; }
            if (map.TryGetValue("HotkeySpeedDown", out v)) { int k; if (int.TryParse(v, out k) && k > 0) HotkeySpeedDown = k; }
            if (map.TryGetValue("HotkeyMove", out v)) { int k; if (int.TryParse(v, out k) && k > 0) HotkeyMove = k; }
            if (map.TryGetValue("ClearCacheOnExit", out v)) ClearCacheOnExit = (v != "0");
            if (map.TryGetValue("ExtraArgs", out v)) ExtraArgs = (v ?? "").Trim();
            if (map.TryGetValue("SoftwareCompositing", out v)) SoftwareCompositing = (v != "0");
        }

        private static double ParseSpeed(string v, double fallback)
        {
            double d;
            if (!double.TryParse(v, out d)) return fallback;
            if (d < 0.25) d = 0.25;
            if (d > 4.0) d = 4.0;
            return d;
        }

        internal void Save(Rectangle bounds)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; GSBrowserOverlay 运行时状态（由程序自动写入）");
            sb.AppendLine("Url=" + Url);
            sb.AppendLine("Speed=" + Speed.ToString("0.00"));
            sb.AppendLine("X=" + bounds.X);
            sb.AppendLine("Y=" + bounds.Y);
            sb.AppendLine("W=" + bounds.Width);
            sb.AppendLine("H=" + bounds.Height);
            sb.AppendLine("ClearCacheOnExit=" + (ClearCacheOnExit ? "1" : "0"));
            if (!string.IsNullOrEmpty(ExtraArgs)) sb.AppendLine("ExtraArgs=" + ExtraArgs);
            sb.AppendLine("SoftwareCompositing=" + (SoftwareCompositing ? "1" : "0"));
            try { File.WriteAllText(SettingsFile, sb.ToString(), new UTF8Encoding(false)); }
            catch (Exception ex) { Log.Error("保存设置", ex); }
        }
    }

    /// <summary>极简 ini 读取：只取 key=value，忽略 [节名] 与注释。</summary>
    internal static class Ini
    {
        internal static Dictionary<string, string> Read(string path)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(path)) return map;
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    map[key] = val;
                }
            }
            catch (Exception ex) { Log.Error("读取 ini " + path, ex); }
            return map;
        }
    }

    internal static class Native
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        internal static void EnableDpiAwareness()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
            }
            catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        internal static extern bool ReleaseCapture();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        internal static extern short GetAsyncKeyState(int vKey);

        /// <summary>让系统接管鼠标：进入「拖动标题栏」状态，鼠标一动窗口就跟着走。</summary>
        internal static void BeginDrag(IntPtr hWnd)
        {
            ReleaseCapture();
            SendMessage(hWnd, 0x00A1 /* WM_NCLBUTTONDOWN */, new IntPtr(2) /* HTCAPTION */, IntPtr.Zero);
        }

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int cmd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;

        /// <summary>强制窗口可见并置顶，不受启动信息里的隐藏标志影响。</summary>
        internal static void ForceShow(IntPtr hWnd)
        {
            ShowWindow(hWnd, 4);   // SW_SHOWNOACTIVATE，显示但不抢焦点
            SetWindowPos(hWnd, HWND_TOPMOST, 0, 0, 0, 0,
                         SWP_SHOWWINDOW | SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE);
        }

        internal const uint MOD_ALT = 0x0001;
        internal const uint MOD_CONTROL = 0x0002;
        internal const uint MOD_NOREPEAT = 0x4000;

        // ---- 提升子进程（WebView2 渲染器）优先级 ----
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        /// <summary>
        /// 把本进程的所有后代 msedgewebview2.exe（浏览器进程 / 渲染进程 / GPU 进程）优先级提到 HIGH。
        /// WebView2 的进程是三级结构：主程序 → 浏览器进程 → 渲染&GPU 进程，
        /// 只提直接子进程是不够的。
        /// </summary>
        internal static int BoostRendererChildren()
        {
            // 先建一张 PID -> (父PID, 名字) 表
            System.Collections.Generic.Dictionary<uint, uint> parentOf =
                new System.Collections.Generic.Dictionary<uint, uint>();
            System.Collections.Generic.List<uint> allPids = new System.Collections.Generic.List<uint>();

            IntPtr snap = CreateToolhelp32Snapshot(0x2, 0);
            if (snap == (IntPtr)(-1)) return 0;
            try
            {
                PROCESSENTRY32W e = new PROCESSENTRY32W();
                e.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                if (!Process32First(snap, ref e)) return 0;
                do
                {
                    allPids.Add(e.th32ProcessID);
                    parentOf[e.th32ProcessID] = e.th32ParentProcessID;
                }
                while (Process32Next(snap, ref e));
            }
            finally { CloseHandle(snap); }

            // 从自己出发，找出所有后代
            uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            System.Collections.Generic.HashSet<uint> mine = new System.Collections.Generic.HashSet<uint>();
            mine.Add(me);
            bool grew = true;
            while (grew)
            {
                grew = false;
                foreach (uint pid in allPids)
                {
                    if (mine.Contains(pid)) continue;
                    uint parent;
                    if (parentOf.TryGetValue(pid, out parent) && mine.Contains(parent))
                    {
                        mine.Add(pid);
                        grew = true;
                    }
                }
            }

            int boosted = 0;
            foreach (uint pid in mine)
            {
                if (pid == me) continue;
                IntPtr h = IntPtr.Zero;
                try
                {
                    // 只处理 WebView2 相关进程
                    System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById((int)pid);
                    if (!p.ProcessName.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase)) continue;
                    h = OpenProcess(0x0200 /* PROCESS_SET_INFORMATION */, false, pid);
                    if (h == IntPtr.Zero) continue;
                    if (SetPriorityClass(h, 0x0080 /* HIGH_PRIORITY_CLASS */)) boosted++;
                }
                catch { }
                finally { if (h != IntPtr.Zero) CloseHandle(h); }
            }
            return boosted;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }

        // ---- 电源节流（Windows 11 会把后台进程降成"能效模式"，视频就卡）----
        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_POWER_THROTTLING_STATE
        {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessInformation(IntPtr hProcess, int infoClass,
                                                         ref PROCESS_POWER_THROTTLING_STATE info, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetPriorityClass(IntPtr hProcess, uint priorityClass);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();


        // ---- 内存优先级（防止系统在内存紧张时把我们的工作集换出）----
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORY_PRIORITY_INFORMATION
        {
            public uint MemoryPriority;
        }

        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetProcessInformation")]
        private static extern bool SetProcessInformation(IntPtr hProcess, int infoClass,
                                                         ref MEMORY_PRIORITY_INFORMATION info, uint size);

        /// <summary>把本进程的内存优先级设为 NORMAL（最高一档），避免被系统当作后台进程换出。</summary>
        internal static void KeepMemoryResident()
        {
            try
            {
                MEMORY_PRIORITY_INFORMATION mi = new MEMORY_PRIORITY_INFORMATION();
                mi.MemoryPriority = 5;   // MEMORY_PRIORITY_NORMAL
                SetProcessInformation(GetCurrentProcess(), 5 /* ProcessMemoryPriority */, ref mi,
                                      (uint)Marshal.SizeOf(typeof(MEMORY_PRIORITY_INFORMATION)));
            }
            catch { }
        }
        /// <summary>关闭本进程的电源节流（EcoQoS），并把优先级提到「高于正常」。</summary>
        internal static void DisablePowerThrottling()
        {
            try
            {
                PROCESS_POWER_THROTTLING_STATE st = new PROCESS_POWER_THROTTLING_STATE();
                st.Version = 1;          // PROCESS_POWER_THROTTLING_CURRENT_VERSION
                st.ControlMask = 0x1;    // PROCESS_POWER_THROTTLING_EXECUTION_SPEED
                st.StateMask = 0;        // 0 = 不节流
                SetProcessInformation(GetCurrentProcess(), 4 /* ProcessPowerThrottling */, ref st,
                                      (uint)Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
            }
            catch { }
            try { SetPriorityClass(GetCurrentProcess(), 0x8000 /* ABOVE_NORMAL_PRIORITY_CLASS */); }
            catch { }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32First(IntPtr snap, ref PROCESSENTRY32W entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32Next(IntPtr snap, ref PROCESSENTRY32W entry);

        /// <summary>
        /// 指定名字的进程是否在运行。用进程快照而不是 Process.GetProcessesByName：
        /// 游戏常常是管理员权限启动的，普通权限下按名枚举可能看不到它。
        /// </summary>
        internal static bool IsProcessRunning(params string[] exeNames)
        {
            IntPtr snap = CreateToolhelp32Snapshot(0x2, 0);   // TH32CS_SNAPPROCESS
            if (snap == (IntPtr)(-1)) return false;
            try
            {
                PROCESSENTRY32W e = new PROCESSENTRY32W();
                e.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                if (!Process32First(snap, ref e)) return false;
                do
                {
                    if (string.IsNullOrEmpty(e.szExeFile)) continue;
                    foreach (string n in exeNames)
                        if (string.Equals(e.szExeFile, n, StringComparison.OrdinalIgnoreCase)) return true;
                }
                while (Process32Next(snap, ref e));
                return false;
            }
            finally { CloseHandle(snap); }
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESSENTRY32
        {
            public int dwSize;
            public int cntUsage;
            public int th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public int th32ModuleID;
            public int cntThreads;
            public int th32ParentProcessID;
            public int pcPriClassBase;
            public int dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(int flags, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32First(IntPtr snap, ref PROCESSENTRY32 entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32Next(IntPtr snap, ref PROCESSENTRY32 entry);

        /// <summary>进程是否还活着（用 Toolhelp 快照，不需要打开目标进程，受限令牌下也能用）。</summary>
        internal static bool ProcessExists(int pid)
        {
            if (pid <= 0) return false;
            IntPtr snap = CreateToolhelp32Snapshot(0x2, 0);
            if (snap == (IntPtr)(-1)) return true;   // 查不到就当作还活着，避免误退
            try
            {
                PROCESSENTRY32 e = new PROCESSENTRY32();
                e.dwSize = Marshal.SizeOf(typeof(PROCESSENTRY32));
                if (!Process32First(snap, ref e)) return true;
                do
                {
                    if (e.th32ProcessID == pid) return true;
                }
                while (Process32Next(snap, ref e));
                return false;
            }
            finally { CloseHandle(snap); }
        }

        internal static int GetParentProcessId(int pid)
        {
            IntPtr snap = CreateToolhelp32Snapshot(0x2, 0);   // TH32CS_SNAPPROCESS
            if (snap == (IntPtr)(-1)) return 0;
            try
            {
                PROCESSENTRY32 e = new PROCESSENTRY32();
                e.dwSize = Marshal.SizeOf(typeof(PROCESSENTRY32));
                if (!Process32First(snap, ref e)) return 0;
                do
                {
                    if (e.th32ProcessID == pid) return e.th32ParentProcessID;
                }
                while (Process32Next(snap, ref e));
                return 0;
            }
            finally { CloseHandle(snap); }
        }
    }
}
