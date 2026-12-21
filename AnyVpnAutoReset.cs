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

        private static bool IsTargetCoreWindow(IntPtr hWnd, HashSet<uint> pids)
        {
            uint pid;
            GetWindowThreadProcessId(hWnd, out pid);
            if (!pids.Contains(pid))
            {
                return false;
            }

            StringBuilder cls = new StringBuilder(128);
            GetClassName(hWnd, cls, cls.Capacity);
            if (!string.Equals(cls.ToString(), "Windows.UI.Core.CoreWindow", StringComparison.Ordinal))
            {
                return false;
            }

            StringBuilder title = new StringBuilder(256);
            GetWindowText(hWnd, title, title.Capacity);
            return string.Equals(title.ToString(), "Any VPN", StringComparison.OrdinalIgnoreCase);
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

            IntPtr found = IntPtr.Zero;
            EnumWindowsProc childProc = delegate(IntPtr child, IntPtr lParam)
            {
                if (IsTargetCoreWindow(child, pids))
                {
                    found = child;
                    return false;
                }
                return true;
            };
            EnumWindowsProc topProc = delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (IsTargetCoreWindow(hWnd, pids))
                {
                    found = hWnd;
                    return false;
                }
                EnumChildWindows(hWnd, childProc, IntPtr.Zero);
                return found == IntPtr.Zero;
            };

            EnumWindows(topProc, IntPtr.Zero);
            return found;
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private const int ThresholdSeconds = 20;
        private const int PollMilliseconds = 1000;
        private const int RediscoverSeconds = 5;
        private const int DisconnectGraceSeconds = 10;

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
        private volatile string _lastReset = "hələ yoxdur";
        private string _shownStatus = string.Empty;
        private string _shownLastReset = string.Empty;
        private string _shownTrayText = string.Empty;

        public TrayContext()
        {
            Log("=== AnyVpnAutoReset başladı (PID " + Process.GetCurrentProcess().Id + ") ===");

            _trayIcon = CreateTrayIcon();

            _statusItem = new ToolStripMenuItem("VPN bağlantısı gözlənilir...");
            _statusItem.Enabled = false;

            _lastResetItem = new ToolStripMenuItem("Son reset: hələ yoxdur");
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
            _tray.Text = "Any VPN Auto Reset — aktiv";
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

            string trayText = "Any VPN Auto Reset — " + (lastReset == "hələ yoxdur" ? "aktiv" : "son reset " + lastReset);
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

        /// <summary>
        /// Any VPN özünü "Any VPN" adlı PPP şəbəkə interfeysi kimi göstərir.
        /// Bu interfeys "Up" olduqda VPN bağlantısı aktiv sayılır.
        /// </summary>
        private static bool IsVpnConnected()
        {
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface nic in nics)
                {
                    string name = nic.Name ?? string.Empty;
                    string description = nic.Description ?? string.Empty;
                    bool isAnyVpn = string.Equals(name, "Any VPN", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(description, "Any VPN", StringComparison.OrdinalIgnoreCase);
                    if (isAnyVpn && nic.OperationalStatus == OperationalStatus.Up)
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private void WorkerLoop()
        {
            IntPtr hwnd = IntPtr.Zero;
            DateTime lastDiscover = DateTime.MinValue;
            DateTime? vpnDownSince = null;
            bool? lastVpnUp = null;
            bool uiActive = false;

            while (_running && !_exitRequested)
            {
                try
                {
                    bool vpnUp = IsVpnConnected();
                    if (!lastVpnUp.HasValue || lastVpnUp.Value != vpnUp)
                    {
                        Log(vpnUp ? "VPN bağlantısı aktivdir" : "VPN bağlantısı yoxdur");
                        lastVpnUp = vpnUp;
                    }

                    if (!vpnUp)
                    {
                        _status = "VPN bağlantısı gözlənilir...";
                        uiActive = false;
                        if (!vpnDownSince.HasValue)
                        {
                            vpnDownSince = DateTime.UtcNow;
                        }
                        else if ((DateTime.UtcNow - vpnDownSince.Value).TotalSeconds >= DisconnectGraceSeconds)
                        {
                            RequestExit("VPN bağlantısı kəsildi");
                            break;
                        }
                    }
                    else
                    {
                        vpnDownSince = null;

                        if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd) ||
                            (DateTime.UtcNow - lastDiscover).TotalSeconds >= RediscoverSeconds)
                        {
                            hwnd = Native.DiscoverCoreWindow();
                            lastDiscover = DateTime.UtcNow;
                        }

                        if (hwnd == IntPtr.Zero)
                        {
                            _status = "Any VPN pəncərəsi gözlənilir...";
                            if (uiActive)
                            {
                                uiActive = false;
                                Log("UI əlçatan deyil (CoreWindow tapılmadı)");
                            }
                        }
                        else
                        {
                            bool active = ProcessTick(ref hwnd);
                            if (active != uiActive)
                            {
                                uiActive = active;
                                Log(active
                                    ? "UI aktivdir — reset düyməsi izlənir"
                                    : "UI gözlənilir — reset düyməsi əlçatan deyil");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _status = "Xəta: " + ex.GetType().Name;
                }

                int slices = Math.Max(1, PollMilliseconds / 100);
                for (int i = 0; i < slices && _running && !_exitRequested; i++)
                {
                    Thread.Sleep(100);
                }
            }
        }

        private bool ProcessTick(ref IntPtr hwnd)
        {
            AutomationElement core;
            try
            {
                core = AutomationElement.FromHandle(hwnd);
            }
            catch (Exception)
            {
                hwnd = IntPtr.Zero;
                return false;
            }

            AutomationElement button;
            try
            {
                button = core.FindFirst(TreeScope.Descendants, ButtonCondition);
            }
            catch (ElementNotAvailableException)
            {
                hwnd = IntPtr.Zero;
                return false;
            }
            catch (COMException)
            {
                hwnd = IntPtr.Zero;
                return false;
            }

            if (button == null)
            {
                return false;
            }

            string name;
            bool enabled;
            bool offscreen;
            try
            {
                AutomationElement.AutomationElementInformation info = button.Current;
                name = info.Name ?? string.Empty;
                enabled = info.IsEnabled;
                offscreen = info.IsOffscreen;
            }
            catch (ElementNotAvailableException)
            {
                hwnd = IntPtr.Zero;
                return false;
            }
            catch (COMException)
            {
                hwnd = IntPtr.Zero;
                return false;
            }

            if (!enabled || offscreen || name.Length == 0)
            {
                return false;
            }

            bool shouldClick = false;
            Match match = CountdownRegex.Match(name);
            if (match.Success)
            {
                int minutes = int.Parse(match.Groups[1].Value);
                int seconds = int.Parse(match.Groups[2].Value);
                int remaining = minutes * 60 + seconds;
                _status = "İzlənir: " + name;
                if (remaining <= ThresholdSeconds)
                {
                    shouldClick = true;
                }
            }
            else if (name.IndexOf("click to reset", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _status = "İzlənir: " + name;
                shouldClick = true;
            }
            else
            {
                _status = "Reset düyməsi: " + name;
            }

            if (!shouldClick)
            {
                return true;
            }

            try
            {
                object pattern;
                if (!button.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                {
                    Log("InvokePattern tapılmadı: " + name);
                    return true;
                }

                ((InvokePattern)pattern).Invoke();

                string when = DateTime.Now.ToString("HH:mm:ss");
                _lastReset = when;
                _status = "Son reset: " + when;
                Log("RESET  (" + name + ")");
            }
            catch (ElementNotAvailableException)
            {
                hwnd = IntPtr.Zero;
            }
            catch (ElementNotEnabledException)
            {
            }
            catch (COMException)
            {
                hwnd = IntPtr.Zero;
            }

            return true;
        }

        private void RequestExit(string reason)
        {
            if (_exitRequested)
            {
                return;
            }

            _exitRequested = true;
            _status = reason;
            Log("=== " + reason + " — proqram dayandırılır ===");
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
