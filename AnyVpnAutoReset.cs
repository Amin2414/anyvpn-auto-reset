using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace AnyVpnAutoReset
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\AnyVpnAutoReset_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayContext());
            }
        }
    }

    internal static class Native
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        public static string GetWindowTitle(IntPtr hWnd)
        {
            StringBuilder title = new StringBuilder(256);
            GetWindowText(hWnd, title, title.Capacity);
            return title.ToString();
        }

        private static string GetWindowClass(IntPtr hWnd)
        {
            StringBuilder cls = new StringBuilder(128);
            GetClassName(hWnd, cls, cls.Capacity);
            return cls.ToString();
        }

        private static bool IsAnyVpnCoreWindow(IntPtr hWnd, HashSet<uint> pids)
        {
            uint pid;
            GetWindowThreadProcessId(hWnd, out pid);
            if (!pids.Contains(pid))
            {
                return false;
            }

            if (!string.Equals(GetWindowClass(hWnd), "Windows.UI.Core.CoreWindow", StringComparison.Ordinal))
            {
                return false;
            }

            // The CoreWindow of VpnGui is the Any VPN window. The title is
            // usually "Any VPN", but accept any CoreWindow of the VpnGui
            // process so a title change on another Windows build cannot break
            // discovery; the titled window is preferred.
            return true;
        }

        /// <summary>
        /// Finds the CoreWindow of the Any VPN UWP app. The CoreWindow is a child of
        /// ApplicationFrameHost when the app is normal and becomes a top-level window
        /// when the app is minimized, so both cases are enumerated.
        /// </summary>
        public static IntPtr DiscoverCoreWindow()
        {
            HashSet<uint> pids = new HashSet<uint>();
            Process[] procs = Process.GetProcessesByName("VpnGui");
            try
            {
                foreach (Process p in procs)
                {
                    try
                    {
                        pids.Add((uint)p.Id);
                    }
                    catch
                    {
                    }
                }
            }
            finally
            {
                foreach (Process p in procs)
                {
                    p.Dispose();
                }
            }

            if (pids.Count == 0)
            {
                return IntPtr.Zero;
            }

            IntPtr preferred = IntPtr.Zero;
            IntPtr fallback = IntPtr.Zero;
            EnumWindowsProc childProc = delegate(IntPtr child, IntPtr lParam)
            {
                if (IsAnyVpnCoreWindow(child, pids))
                {
                    if (string.Equals(GetWindowTitle(child), "Any VPN", StringComparison.OrdinalIgnoreCase))
                    {
                        preferred = child;
                        return false;
                    }
                    if (fallback == IntPtr.Zero)
                    {
                        fallback = child;
                    }
                }
                return true;
            };
            EnumWindowsProc topProc = delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (IsAnyVpnCoreWindow(hWnd, pids))
                {
                    if (string.Equals(GetWindowTitle(hWnd), "Any VPN", StringComparison.OrdinalIgnoreCase))
                    {
                        preferred = hWnd;
                        return false;
                    }
                    if (fallback == IntPtr.Zero)
                    {
                        fallback = hWnd;
                    }
                }
                EnumChildWindows(hWnd, childProc, IntPtr.Zero);
                return preferred == IntPtr.Zero;
            };

            EnumWindows(topProc, IntPtr.Zero);
            return preferred != IntPtr.Zero ? preferred : fallback;
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private const int ThresholdSeconds = 20;
        private const int PollMilliseconds = 1000;
        private const int RediscoverSeconds = 5;
        private const int DisconnectGraceSeconds = 10;
        private const int UiMemorySeconds = 60;
        private const string NoResetYet = "hələ yoxdur";

        private static readonly Regex CountdownRegex = new Regex(
            @"(\d+):(\d{2})\s+left\s*-\s*click to reset",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly PropertyCondition ButtonCondition = new PropertyCondition(
            AutomationElement.AutomationIdProperty, "KeepFreeAliveButton");

        private static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AnyVpnAutoReset",
            "auto-reset.log");

        private static readonly object LogLock = new object();

        private struct UiProbe
        {
            public bool ButtonFound;
            public bool ResetSeen;
            public string ButtonName;
        }

        private readonly NotifyIcon _tray;
        private readonly Icon _trayIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _lastResetItem;
        private readonly System.Windows.Forms.Timer _uiTimer;
        private readonly Thread _worker;

        private volatile bool _running = true;
        private volatile bool _exitRequested = false;
        private volatile string _status = "VPN bağlantısı gözlənilir...";
        private volatile string _lastReset = NoResetYet;
        private string _shownStatus = string.Empty;
        private string _shownLastReset = string.Empty;
        private string _shownTrayText = string.Empty;

        // Yalnız worker thread istifadə edir.
        private string _lastUiError = string.Empty;
        private DateTime _lastUiErrorUtc = DateTime.MinValue;
        private string _lastInvokedName = string.Empty;
        private DateTime _lastInvokeUtc = DateTime.MinValue;

        public TrayContext()
        {
            string exePath = string.Empty;
            try
            {
                exePath = Process.GetCurrentProcess().MainModule.FileName;
            }
            catch
            {
            }

            Log("=== AnyVpnAutoReset başladı (PID " + Process.GetCurrentProcess().Id +
                ", istifadəçi " + Environment.UserName +
                ", " + Environment.OSVersion.VersionString +
                ", sessiya " + Process.GetCurrentProcess().SessionId + ") ===");
            if (exePath.Length > 0)
            {
                Log("Exe: " + exePath);
            }

            _trayIcon = CreateTrayIcon();

            _statusItem = new ToolStripMenuItem("VPN bağlantısı gözlənilir...");
            _statusItem.Enabled = false;

            _lastResetItem = new ToolStripMenuItem("Son reset: " + NoResetYet);
            _lastResetItem.Enabled = false;

            ToolStripMenuItem logItem = new ToolStripMenuItem("Jurnalı aç");
            logItem.Click += delegate { OpenLog(); };

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Çıxış");
            exitItem.Click += delegate { ExitApplication(); };

            _menu = new ContextMenuStrip();
            _menu.Items.Add(_statusItem);
            _menu.Items.Add(_lastResetItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(logItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(exitItem);

            _tray = new NotifyIcon();
            _tray.Icon = _trayIcon;
            _tray.Text = "Any VPN Auto Reset - aktiv";
            _tray.ContextMenuStrip = _menu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { OpenLog(); };

            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 500;
            _uiTimer.Tick += delegate { RefreshUi(); };
            _uiTimer.Start();

            _worker = new Thread(WorkerLoop);
            _worker.IsBackground = true;
            _worker.Name = "AnyVpnAutoReset.Worker";
            _worker.Start();
        }

        private static Icon CreateTrayIcon()
        {
            using (Bitmap bmp = new Bitmap(16, 16))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush brush = new SolidBrush(Color.FromArgb(39, 174, 96)))
                    {
                        g.FillEllipse(brush, 0, 0, 15, 15);
                    }
                    using (Pen pen = new Pen(Color.White, 2f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, new Point[]
                        {
                            new Point(4, 8),
                            new Point(7, 11),
                            new Point(12, 4)
                        });
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    Native.DestroyIcon(hIcon);
                }
            }
        }

        private void RefreshUi()
        {
            if (_exitRequested)
            {
                ExitApplication();
                return;
            }

            string status = _status;
            if (!string.Equals(status, _shownStatus, StringComparison.Ordinal))
            {
                _shownStatus = status;
                _statusItem.Text = status;
            }

            string lastReset = _lastReset;
            if (!string.Equals(lastReset, _shownLastReset, StringComparison.Ordinal))
            {
                _shownLastReset = lastReset;
                _lastResetItem.Text = "Son reset: " + lastReset;
            }

            string trayText = "Any VPN Auto Reset - " + (lastReset == NoResetYet ? "aktiv" : "son reset " + lastReset);
            if (trayText.Length > 63)
            {
                trayText = trayText.Substring(0, 63);
            }
            if (!string.Equals(trayText, _shownTrayText, StringComparison.Ordinal))
            {
                _shownTrayText = trayText;
                _tray.Text = trayText;
            }
        }

        private static bool ContainsAnyVpn(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            return text.IndexOf("Any VPN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("AnyVPN", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Any VPN özünü adətən "Any VPN" adlı PPP şəbəkə interfeysi kimi göstərir.
        /// Digər PC-də interfeys adı fərqli ola bilər, ona görə ad və ya təsvirdə
        /// "Any VPN" keçən istənilən aktiv interfeys VPN bağlı sayılır. Diaqnostika
        /// üçün aktiv interfeyslərin siyahısı qaytarılır.
        /// </summary>
        private static bool HasAnyVpnInterfaceUp(out string summary)
        {
            summary = null;
            bool anyVpnUp = false;
            StringBuilder sb = new StringBuilder();
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface nic in nics)
                {
                    try
                    {
                        string name = (nic.Name ?? string.Empty).Trim();
                        string description = (nic.Description ?? string.Empty).Trim();
                        bool isUp = nic.OperationalStatus == OperationalStatus.Up;
                        if (isUp)
                        {
                            if (sb.Length > 0)
                            {
                                sb.Append(", ");
                            }
                            sb.Append(name);
                            if (description.Length > 0 && !string.Equals(description, name, StringComparison.OrdinalIgnoreCase))
                            {
                                sb.Append(" [").Append(description).Append("]");
                            }
                            sb.Append("=").Append(nic.NetworkInterfaceType);
                        }

                        if (isUp && (ContainsAnyVpn(name) || ContainsAnyVpn(description)))
                        {
                            anyVpnUp = true;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            if (sb.Length > 0)
            {
                summary = sb.ToString();
            }
            return anyVpnUp;
        }

        /// <summary>
        /// Ehtiyat aşkarlama: VpnGui prosesi aktivdirsə və PPP tipli VPN interfeysi
        /// "Up"-dırsa (PPPoE internet bağlantısı deyil), Any VPN bağlı hesab edilir.
        /// Bu, interfeys adının gözlənilmədən fərqli olduğu PC-ləri əhatə edir.
        /// </summary>
        private static bool HasFallbackPppUp(out string description)
        {
            description = null;
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface nic in nics)
                {
                    try
                    {
                        if (nic.OperationalStatus != OperationalStatus.Up ||
                            nic.NetworkInterfaceType != NetworkInterfaceType.Ppp)
                        {
                            continue;
                        }

                        string name = (nic.Name ?? string.Empty).Trim();
                        string desc = (nic.Description ?? string.Empty).Trim();
                        string combined = (name + " " + desc).ToUpperInvariant();
                        if (combined.IndexOf("PPPOE", StringComparison.Ordinal) >= 0)
                        {
                            continue;
                        }

                        description = desc.Length > 0 && !string.Equals(desc, name, StringComparison.OrdinalIgnoreCase)
                            ? name + " [" + desc + "]"
                            : name;
                        return true;
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static bool ProcessExists(string processName)
        {
            Process[] procs = Process.GetProcessesByName(processName);
            try
            {
                return procs.Length > 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                foreach (Process p in procs)
                {
                    p.Dispose();
                }
            }
        }

        private void WorkerLoop()
        {
            IntPtr hwnd = IntPtr.Zero;
            DateTime lastDiscoverUtc = DateTime.MinValue;
            DateTime? downSinceUtc = null;
            DateTime lastResetSeenUtc = DateTime.MinValue;
            bool? lastConnectedLogged = null;
            bool lastUiResetLogged = false;
            bool lastWindowFoundLogged = false;
            bool hasLoggedMissingWindow = false;
            string lastButtonLabel = null;

            while (_running && !_exitRequested)
            {
                try
                {
                    DateTime now = DateTime.UtcNow;

                    if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd) ||
                        (now - lastDiscoverUtc).TotalSeconds >= RediscoverSeconds)
                    {
                        IntPtr discovered = Native.DiscoverCoreWindow();
                        lastDiscoverUtc = now;
                        if (discovered != hwnd)
                        {
                            hwnd = discovered;
                            if (hwnd != IntPtr.Zero)
                            {
                                uint pid;
                                Native.GetWindowThreadProcessId(hwnd, out pid);
                                Log("Any VPN pəncərəsi tapıldı: HWND=0x" + hwnd.ToInt64().ToString("X") +
                                    " PID=" + pid + " başlıq=\"" + Native.GetWindowTitle(hwnd) + "\"");
                                lastWindowFoundLogged = true;
                                hasLoggedMissingWindow = false;
                                lastButtonLabel = null;
                            }
                            else if (lastWindowFoundLogged || !hasLoggedMissingWindow)
                            {
                                Log("Any VPN pəncərəsi tapılmadı (VpnGui prosesi: " +
                                    (ProcessExists("VpnGui") ? "var" : "yoxdur") + ")");
                                hasLoggedMissingWindow = true;
                                lastWindowFoundLogged = false;
                            }
                        }
                    }

                    string ifaceSummary;
                    bool namedUp = HasAnyVpnInterfaceUp(out ifaceSummary);
                    string pppDescription;
                    bool fallbackPppUp = HasFallbackPppUp(out pppDescription);
                    bool vpnGuiRunning = ProcessExists("VpnGui");

                    UiProbe probe = new UiProbe();
                    if (hwnd != IntPtr.Zero)
                    {
                        probe = ProbeAndMaybeReset(ref hwnd, now);
                    }
                    if (probe.ResetSeen)
                    {
                        lastResetSeenUtc = now;
                    }

                    bool uiRecent = (now - lastResetSeenUtc).TotalSeconds <= UiMemorySeconds;
                    bool pppFallback = fallbackPppUp && vpnGuiRunning;
                    bool connected = namedUp || pppFallback || uiRecent;

                    if (!lastConnectedLogged.HasValue || lastConnectedLogged.Value != connected)
                    {
                        if (connected)
                        {
                            string why;
                            if (namedUp)
                            {
                                why = "interfeys: " + (ifaceSummary ?? "Any VPN");
                            }
                            else if (pppFallback)
                            {
                                why = "PPP interfeysi: " + pppDescription + " (VpnGui aktivdir)";
                            }
                            else
                            {
                                why = "UI: reset düyməsi görünür";
                            }
                            Log("VPN bağlantısı aktivdir (" + why + ")");
                        }
                        else
                        {
                            Log("VPN bağlantısı yoxdur" +
                                (ifaceSummary != null ? " [aktiv interfeyslər: " + ifaceSummary + "]" : " [aktiv interfeys yoxdur]"));
                        }
                        lastConnectedLogged = connected;
                    }

                    if (probe.ResetSeen != lastUiResetLogged)
                    {
                        lastUiResetLogged = probe.ResetSeen;
                        Log(probe.ResetSeen
                            ? "UI aktivdir - reset düyməsi izlənir"
                            : "UI gözlənilir - reset düyməsi hazırda əlçatan deyil");
                    }

                    if (probe.ButtonFound && !probe.ResetSeen)
                    {
                        string label = "Düymə mətni: " + (probe.ButtonName ?? string.Empty);
                        if (!string.Equals(label, lastButtonLabel, StringComparison.Ordinal))
                        {
                            lastButtonLabel = label;
                            Log(label);
                        }
                    }
                    else if (probe.ResetSeen)
                    {
                        lastButtonLabel = null;
                    }

                    if (connected)
                    {
                        downSinceUtc = null;
                        if (hwnd == IntPtr.Zero)
                        {
                            _status = "Any VPN pəncərəsi gözlənilir...";
                        }
                        else if (!probe.ResetSeen)
                        {
                            _status = "Reset düyməsi gözlənilir...";
                        }
                    }
                    else
                    {
                        _status = "VPN bağlantısı gözlənilir...";
                        if (!downSinceUtc.HasValue)
                        {
                            downSinceUtc = now;
                        }
                        else if ((now - downSinceUtc.Value).TotalSeconds >= DisconnectGraceSeconds)
                        {
                            RequestExit("VPN bağlantısı kəsildi");
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _status = "Xəta: " + ex.GetType().Name;
                    Log("Xəta: " + ex.GetType().Name + ": " + ex.Message);
                }

                int slices = Math.Max(1, PollMilliseconds / 100);
                for (int i = 0; i < slices && _running && !_exitRequested; i++)
                {
                    Thread.Sleep(100);
                }
            }
        }

        private UiProbe ProbeAndMaybeReset(ref IntPtr hwnd, DateTime now)
        {
            UiProbe probe = new UiProbe();

            AutomationElement core;
            try
            {
                core = AutomationElement.FromHandle(hwnd);
            }
            catch (Exception ex)
            {
                LogUiError("FromHandle", ex);
                hwnd = IntPtr.Zero;
                return probe;
            }

            AutomationElement button;
            try
            {
                button = core.FindFirst(TreeScope.Descendants, ButtonCondition);
            }
            catch (Exception ex)
            {
                LogUiError("FindFirst", ex);
                hwnd = IntPtr.Zero;
                return probe;
            }

            if (button == null)
            {
                return probe;
            }

            string name;
            bool enabled;
            try
            {
                AutomationElement.AutomationElementInformation info = button.Current;
                name = info.Name ?? string.Empty;
                enabled = info.IsEnabled;
            }
            catch (Exception ex)
            {
                LogUiError("Current", ex);
                hwnd = IntPtr.Zero;
                return probe;
            }

            probe.ButtonFound = true;
            probe.ButtonName = name;
            if (!enabled || name.Length == 0)
            {
                return probe;
            }

            bool shouldClick = false;
            Match match = CountdownRegex.Match(name);
            if (match.Success)
            {
                int minutes;
                int seconds;
                if (int.TryParse(match.Groups[1].Value, out minutes) &&
                    int.TryParse(match.Groups[2].Value, out seconds))
                {
                    int remaining = minutes * 60 + seconds;
                    probe.ResetSeen = true;
                    _status = "İzlənir: " + name;
                    if (remaining <= ThresholdSeconds)
                    {
                        shouldClick = true;
                    }
                }
            }
            else if (name.IndexOf("click to reset", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                probe.ResetSeen = true;
                _status = "İzlənir: " + name;
                shouldClick = true;
            }
            else
            {
                _status = "Reset düyməsi: " + name;
                return probe;
            }

            if (shouldClick)
            {
                // Invoke-dan sonra UI bir anlıq köhnə mətni göstərə bilər; eyni
                // mətni 2 saniyə ərzində təkrar klikləməmək üçün qısa qoruma.
                if (string.Equals(name, _lastInvokedName, StringComparison.Ordinal) &&
                    (now - _lastInvokeUtc).TotalSeconds < 2)
                {
                    shouldClick = false;
                }
            }

            if (shouldClick)
            {
                InvokeReset(ref hwnd, button, name, now);
            }

            return probe;
        }

        private void InvokeReset(ref IntPtr hwnd, AutomationElement button, string name, DateTime now)
        {
            try
            {
                object pattern;
                if (!button.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                {
                    Log("InvokePattern tapılmadı: " + name);
                    return;
                }

                ((InvokePattern)pattern).Invoke();
                _lastInvokedName = name;
                _lastInvokeUtc = now;

                string when = DateTime.Now.ToString("HH:mm:ss");
                _lastReset = when;
                _status = "Son reset: " + when;
                Log("RESET  (" + name + ")");
            }
            catch (ElementNotAvailableException ex)
            {
                LogUiError("Invoke", ex);
                hwnd = IntPtr.Zero;
            }
            catch (ElementNotEnabledException ex)
            {
                LogUiError("Invoke", ex);
            }
            catch (COMException ex)
            {
                LogUiError("Invoke", ex);
                hwnd = IntPtr.Zero;
            }
            catch (Exception ex)
            {
                LogUiError("Invoke", ex);
            }
        }

        private void LogUiError(string where, Exception ex)
        {
            string text = "UI xətası (" + where + "): " + ex.GetType().Name + ": " + ex.Message;
            DateTime now = DateTime.UtcNow;
            if (string.Equals(text, _lastUiError, StringComparison.Ordinal) &&
                (now - _lastUiErrorUtc).TotalSeconds < 30)
            {
                return;
            }
            _lastUiError = text;
            _lastUiErrorUtc = now;
            Log(text);
        }

        private void RequestExit(string reason)
        {
            if (_exitRequested)
            {
                return;
            }

            _exitRequested = true;
            _status = reason;
            Log("=== " + reason + " - proqram dayandırılır ===");
        }

        private void OpenLog()
        {
            try
            {
                Log("Jurnal açıldı");
                Process.Start("notepad.exe", "\"" + LogPath + "\"");
            }
            catch
            {
            }
        }

        private static void Log(string message)
        {
            lock (LogLock)
            {
                try
                {
                    string dir = Path.GetDirectoryName(LogPath);
                    if (!Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    FileInfo info = new FileInfo(LogPath);
                    if (info.Exists && info.Length > 1024 * 1024)
                    {
                        string old = LogPath + ".old";
                        if (File.Exists(old))
                        {
                            File.Delete(old);
                        }
                        File.Move(LogPath, old);
                    }

                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine;
                    File.AppendAllText(LogPath, line, new UTF8Encoding(false));
                }
                catch
                {
                }
            }
        }

        private void ExitApplication()
        {
            _running = false;
            try
            {
                _uiTimer.Stop();
            }
            catch
            {
            }

            Log("=== AnyVpnAutoReset dayandı ===");
            _tray.Visible = false;
            _tray.Dispose();
            _trayIcon.Dispose();
            ExitThread();
        }
    }
}
