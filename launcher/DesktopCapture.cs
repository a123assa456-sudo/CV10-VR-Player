using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class DesktopCaptureProgram
{
    private const uint MSG_MONITORS = 1;
    private const uint MSG_FRAME = 2;
    private const uint MSG_HOTKEY = 3;
    private const uint MSG_STATUS = 4;
    private const uint MSG_DISPLAY_INFO = 5;

    private const uint CMD_ACK = 10;
    private const uint CMD_CONFIG = 11;
    private const uint CMD_REFRESH_MONITORS = 12;
    private const uint CMD_FOCUS_GODOT = 13;
    private const uint CMD_FOCUS_DESKTOP = 14;
    private const uint CMD_STOP = 15;
    private const uint CMD_APPLY_SUPER_SCREEN = 16;
    private const uint CMD_SET_BLACKOUT = 17;

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    private static IntPtr GetWindowLongPtrCompat(IntPtr hWnd, int nIndex)
    {
        return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));
    }

    private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
    {
        return IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
    }

    private const int SW_RESTORE = 9;
    private const int WM_HOTKEY = 0x0312;
    private const int GWL_EXSTYLE = -20;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const uint LWA_ALPHA = 0x00000002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    [STAThread]
    private static int Main(string[] args)
    {
        EnablePerMonitorDpi();

        int port = 0;
        int parentPid = 0;
        IntPtr godotHwnd = IntPtr.Zero;
        bool selfTest = false;
        bool forceGdi = false;
        string outPath = null;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--port" && i + 1 < args.Length)
                int.TryParse(args[++i], out port);
            else if (a == "--parent-pid" && i + 1 < args.Length)
                int.TryParse(args[++i], out parentPid);
            else if (a == "--godot-hwnd" && i + 1 < args.Length)
            {
                long hv;
                if (long.TryParse(args[++i], out hv))
                    godotHwnd = new IntPtr(hv);
            }
            else if (a == "--self-test")
                selfTest = true;
            else if (a == "--force-gdi")
                forceGdi = true;
            else if (a == "--out" && i + 1 < args.Length)
                outPath = args[++i];
        }

        if (selfTest)
            return RunSelfTest(forceGdi, outPath);

        if (port <= 0)
            return 2;

        var session = new CaptureSession(port, parentPid, godotHwnd, forceGdi);
        return session.Run();
    }

    private static void EnablePerMonitorDpi()
    {
        try
        {
            // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
            if (SetProcessDpiAwarenessContext(new IntPtr(-4)) == IntPtr.Zero)
                SetProcessDPIAware();
        }
        catch
        {
            try { SetProcessDPIAware(); } catch { }
        }
    }

    private static int RunSelfTest(bool forceGdi, string outPath)
    {
        var log = new StringBuilder();
        var monitors = MonitorHelper.EnumerateMonitors();
        log.AppendLine("Monitors: " + Json.Serialize(monitors));
        if (monitors.Count == 0)
        {
            log.AppendLine("ERROR: No monitors enumerated");
            WriteSelfTestLog(log.ToString(), outPath);
            return 1;
        }

        var mon = monitors[0];
        using (var display = new DisplayController())
        {
            var dispInfo = display.GetDisplayInfo(mon.name, false);
            log.AppendLine("DisplayInfo: " + Json.Serialize(dispInfo));
            int curDpi = Convert.ToInt32(dispInfo["cur_dpi"]);
            int dpiSetHr = display.TestSetDpiNoOp(mon.name, curDpi);
            log.AppendLine("NoOpSetDpiHr=" + dpiSetHr);
            bool affinityOk = BlackoutForm.TestExclusionAffinity();
            log.AppendLine("ExclusionAffinityOk=" + affinityOk);
        }

        using (var capturer = new DesktopCapturer(forceGdi))
        using (var cursor = new CursorRenderer())
        {
            capturer.SetMonitor(mon);
            capturer.SetMaxWidth(2560);

            byte[] cleanRgb = null;
            byte[] workRgb = null;
            int w = 0, h = 0, srcW = 0, srcH = 0;
            int frames = 0;
            bool nonBlack = false;
            var sw = Stopwatch.StartNew();

            for (int attempt = 0; attempt < 150 && frames < 10; attempt++)
            {
                bool updated;
                if (!capturer.CaptureCleanFrame(ref cleanRgb, out w, out h, out srcW, out srcH, out updated))
                {
                    Thread.Sleep(16);
                    continue;
                }

                int len = w * h * 3;
                if (workRgb == null || workRgb.Length != len)
                    workRgb = new byte[len];
                Buffer.BlockCopy(cleanRgb, 0, workRgb, 0, len);

                cursor.CompositeOntoRgb(workRgb, w, h, mon, srcW, srcH);

                if (!nonBlack)
                {
                    int step = Math.Max(3, len / 4096);
                    for (int idx = 0; idx < len - 2; idx += step)
                    {
                        if (workRgb[idx] != 0 || workRgb[idx + 1] != 0 || workRgb[idx + 2] != 0)
                        {
                            nonBlack = true;
                            break;
                        }
                    }
                }

                frames++;
                Thread.Sleep(12);
            }
            sw.Stop();
            double fps = sw.Elapsed.TotalSeconds > 0 ? frames / sw.Elapsed.TotalSeconds : 0;
            log.AppendLine(string.Format(
                "Engine={0} Frames={1} Output={2}x{3} Source={4}x{5} NonBlack={6} ElapsedMs={7:F1} FPS={8:F1} LastError={9}",
                capturer.EngineName, frames, w, h, srcW, srcH, nonBlack, sw.Elapsed.TotalMilliseconds, fps, capturer.LastError ?? ""));

            WriteSelfTestLog(log.ToString(), outPath);
            return (frames >= 10 && w > 0 && h > 0 && nonBlack) ? 0 : 1;
        }
    }

    private static void WriteSelfTestLog(string text, string outPath)
    {
        Console.Write(text);
        if (!string.IsNullOrEmpty(outPath))
        {
            try { File.WriteAllText(outPath, text, Encoding.UTF8); } catch { }
        }
    }

    private sealed class CaptureSession
    {
        private readonly int _port;
        private readonly int _parentPid;
        private readonly IntPtr _godotHwnd;
        private readonly bool _forceGdi;

        private TcpClient _client;
        private NetworkStream _stream;
        private readonly object _sendLock = new object();

        private volatile bool _running = true;
        private volatile int _monitorIndex = 0;
        private volatile int _maxWidth = 2560;
        private volatile int _targetFps = 60;
        private volatile bool _hotkeysEnabled = true;
        private volatile bool _configDirty = true;
        private volatile bool _refreshMonitors = false;

        private uint _lastSentSeq = 0;
        private uint _lastAckSeq = 0;
        private readonly AutoResetEvent _ackEvent = new AutoResetEvent(false);

        private IntPtr _savedDesktopHwnd = IntPtr.Zero;
        private bool _hasOrigGodotExStyle = false;
        private long _origGodotExStyle = 0;
        private HotkeyWindow _hotkeyWindow;
        private Thread _hotkeyThread;
        private readonly DisplayController _display = new DisplayController();
        private readonly object _superLock = new object();
        private Dictionary<string, object> _pendingSuperCmd = null;
        private bool? _pendingBlackoutCmd = null;
        private volatile bool _sendDisplayInfo = true;
        private volatile bool _blackoutActive = false;
        private bool? _blackoutSupported = null;

        public CaptureSession(int port, int parentPid, IntPtr godotHwnd, bool forceGdi)
        {
            _port = port;
            _parentPid = parentPid;
            _godotHwnd = godotHwnd;
            _forceGdi = forceGdi;
        }

        public int Run()
        {
            try
            {
                _client = new TcpClient();
                _client.NoDelay = true;
                _client.SendBufferSize = 1024 * 1024 * 4;
                _client.Connect(IPAddress.Loopback, _port);
                _stream = _client.GetStream();
            }
            catch
            {
                return 1;
            }

            if (_parentPid > 0)
            {
                var watchdog = new Thread(WatchParentProcess) { IsBackground = true };
                watchdog.Start();
            }

            StartHotkeyLoop();

            var reader = new Thread(ReadCommandsLoop) { IsBackground = true };
            reader.Start();

            try
            {
                CaptureLoop();
            }
            finally
            {
                try
                {
                    if (_hotkeyWindow != null)
                        _hotkeyWindow.SetBlackout(false);
                }
                catch { }
                try
                {
                    if (_hotkeyWindow != null)
                        _hotkeyWindow.PostFocusGodotRestoreStyleOnly();
                    else
                        RestoreGodotWindowStyle();
                }
                catch { }
                try { _display.RestoreOriginal(); } catch { }
                try { _display.Dispose(); } catch { }
                StopHotkeyLoop();
                try { if (_stream != null) _stream.Close(); } catch { }
                try { if (_client != null) _client.Close(); } catch { }
            }
            return 0;
        }

        private void WatchParentProcess()
        {
            while (_running)
            {
                try
                {
                    using (var proc = Process.GetProcessById(_parentPid))
                    {
                        if (proc.HasExited)
                        {
                            _running = false;
                            _ackEvent.Set();
                            break;
                        }
                    }
                }
                catch
                {
                    _running = false;
                    _ackEvent.Set();
                    break;
                }
                Thread.Sleep(350);
            }
        }

        private void StartHotkeyLoop()
        {
            var ready = new ManualResetEventSlim(false);
            _hotkeyThread = new Thread(() =>
            {
                _hotkeyWindow = new HotkeyWindow(
                    _parentPid,
                    action =>
                    {
                        if (action == "toggle_menu" || action == "home")
                        {
                            IntPtr fg = GetForegroundWindow();
                            if (fg != IntPtr.Zero && fg != _godotHwnd)
                                _savedDesktopHwnd = fg;
                        }
                        SendPacket(MSG_HOTKEY, Encoding.UTF8.GetBytes(action));
                    },
                    FocusGodotWindowImmediate,
                    FocusDesktopWindowImmediate,
                    RestoreGodotWindowStyle
                );
                _hotkeyWindow.UpdateRegistration(_hotkeysEnabled);
                ready.Set();
                Application.Run();
            });
            _hotkeyThread.SetApartmentState(ApartmentState.STA);
            _hotkeyThread.IsBackground = true;
            _hotkeyThread.Start();
            ready.Wait(1500);
        }

        private void StopHotkeyLoop()
        {
            try
            {
                if (_hotkeyWindow != null)
                {
                    _hotkeyWindow.RequestExit();
                }
            }
            catch { }
        }

        private void ReadCommandsLoop()
        {
            var hdr = new byte[8];
            while (_running)
            {
                if (!ReadExact(_stream, hdr, 0, 8))
                {
                    _running = false;
                    _ackEvent.Set();
                    break;
                }
                uint type = BitConverter.ToUInt32(hdr, 0);
                uint len = BitConverter.ToUInt32(hdr, 4);
                if (len > 4 * 1024 * 1024)
                {
                    _running = false;
                    _ackEvent.Set();
                    break;
                }
                byte[] payload = len > 0 ? new byte[len] : Array.Empty<byte>();
                if (len > 0 && !ReadExact(_stream, payload, 0, (int)len))
                {
                    _running = false;
                    _ackEvent.Set();
                    break;
                }

                switch (type)
                {
                    case CMD_ACK:
                        if (payload.Length >= 4)
                        {
                            uint ack = BitConverter.ToUInt32(payload, 0);
                            _lastAckSeq = ack;
                            _ackEvent.Set();
                        }
                        break;

                    case CMD_CONFIG:
                        ApplyConfigJson(Encoding.UTF8.GetString(payload));
                        break;

                    case CMD_REFRESH_MONITORS:
                        _refreshMonitors = true;
                        break;

                    case CMD_FOCUS_GODOT:
                        FocusGodotWindow();
                        break;

                    case CMD_FOCUS_DESKTOP:
                        FocusDesktopWindow();
                        break;

                    case CMD_APPLY_SUPER_SCREEN:
                        QueueSuperScreenJson(Encoding.UTF8.GetString(payload));
                        break;

                    case CMD_SET_BLACKOUT:
                        QueueBlackoutJson(Encoding.UTF8.GetString(payload));
                        break;

                    case CMD_STOP:
                        _running = false;
                        _ackEvent.Set();
                        return;
                }
            }
        }

        private void QueueSuperScreenJson(string jsonText)
        {
            try
            {
                var dict = Json.DeserializeObject(jsonText) as Dictionary<string, object>;
                if (dict == null) return;
                lock (_superLock)
                {
                    _pendingSuperCmd = dict;
                }
            }
            catch { }
        }

        private void QueueBlackoutJson(string jsonText)
        {
            try
            {
                var dict = Json.DeserializeObject(jsonText) as Dictionary<string, object>;
                if (dict == null || !dict.ContainsKey("blackout")) return;
                bool blk = Convert.ToBoolean(dict["blackout"]);
                lock (_superLock)
                {
                    _pendingBlackoutCmd = blk;
                }
            }
            catch { }
        }

        private void ApplyConfigJson(string jsonText)
        {
            try
            {
                var dict = Json.DeserializeObject(jsonText) as Dictionary<string, object>;
                if (dict == null) return;
                if (dict.ContainsKey("monitor"))
                    _monitorIndex = Convert.ToInt32(dict["monitor"]);
                if (dict.ContainsKey("max_width"))
                    _maxWidth = Math.Max(640, Math.Min(3840, Convert.ToInt32(dict["max_width"])));
                if (dict.ContainsKey("fps"))
                    _targetFps = Math.Max(10, Math.Min(120, Convert.ToInt32(dict["fps"])));
                if (dict.ContainsKey("hotkeys"))
                {
                    bool hk = Convert.ToBoolean(dict["hotkeys"]);
                    _hotkeysEnabled = hk;
                    if (_hotkeyWindow != null)
                        _hotkeyWindow.UpdateRegistration(hk);
                }
                _configDirty = true;
            }
            catch { }
        }

        private void FocusGodotWindow()
        {
            if (_hotkeyWindow != null)
                _hotkeyWindow.PostFocusGodot();
            else
                FocusGodotWindowImmediate();
        }

        private void FocusDesktopWindow()
        {
            if (_hotkeyWindow != null)
                _hotkeyWindow.PostFocusDesktop();
            else
                FocusDesktopWindowImmediate();
        }

        private void SaveOrigGodotStyleIfNeeded()
        {
            if (_hasOrigGodotExStyle || _godotHwnd == IntPtr.Zero || !IsWindow(_godotHwnd))
                return;
            _origGodotExStyle = GetWindowLongPtrCompat(_godotHwnd, GWL_EXSTYLE).ToInt64();
            _hasOrigGodotExStyle = true;
        }

        private void RestoreGodotWindowStyle()
        {
            if (!_hasOrigGodotExStyle || _godotHwnd == IntPtr.Zero || !IsWindow(_godotHwnd))
                return;
            try
            {
                SetWindowLongPtrCompat(_godotHwnd, GWL_EXSTYLE, new IntPtr(_origGodotExStyle));
                SetWindowPos(_godotHwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
            catch { }
        }

        private void FocusGodotWindowImmediate()
        {
            if (_godotHwnd == IntPtr.Zero || !IsWindow(_godotHwnd))
                return;
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero && fg != _godotHwnd)
                    _savedDesktopHwnd = fg;
                RestoreGodotWindowStyle();
                ForceForeground(_godotHwnd);
            }
            catch { }
        }

        private void FocusDesktopWindowImmediate()
        {
            try
            {
                if (_godotHwnd != IntPtr.Zero && IsWindow(_godotHwnd))
                {
                    SaveOrigGodotStyleIfNeeded();
                    long parkedStyle = (_origGodotExStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
                    SetWindowLongPtrCompat(_godotHwnd, GWL_EXSTYLE, new IntPtr(parkedStyle));
                    SetWindowPos(_godotHwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
                }

                IntPtr target = _savedDesktopHwnd;
                if (target == IntPtr.Zero || target == _godotHwnd || !IsWindow(target))
                    target = GetShellWindow();
                if (target != IntPtr.Zero && IsWindow(target))
                    ForceForeground(target);
            }
            catch { }
        }

        private static void ForceForeground(IntPtr targetHwnd)
        {
            IntPtr fg = GetForegroundWindow();
            uint pid;
            uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out pid) : 0;
            uint targetThread = GetWindowThreadProcessId(targetHwnd, out pid);
            uint curThread = GetCurrentThreadId();
            bool attachedFg = false;
            bool attachedTarget = false;
            try
            {
                AllowSetForegroundWindow(0xFFFFFFFF);
                if (fgThread != 0 && fgThread != curThread)
                    attachedFg = AttachThreadInput(curThread, fgThread, true);
                if (targetThread != 0 && targetThread != curThread && targetThread != fgThread)
                    attachedTarget = AttachThreadInput(curThread, targetThread, true);
                ShowWindow(targetHwnd, SW_RESTORE);
                SetWindowPos(targetHwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                BringWindowToTop(targetHwnd);
                SetForegroundWindow(targetHwnd);
                SetActiveWindow(targetHwnd);
            }
            finally
            {
                if (attachedTarget)
                    AttachThreadInput(curThread, targetThread, false);
                if (attachedFg)
                    AttachThreadInput(curThread, fgThread, false);
            }
        }

        private void CaptureLoop()
        {
            List<MonitorInfo> monitors = MonitorHelper.EnumerateMonitors();
            SendPacket(MSG_MONITORS, Encoding.UTF8.GetBytes(Json.Serialize(monitors)));
            _sendDisplayInfo = true;

            using (var capturer = new DesktopCapturer(_forceGdi))
            using (var cursor = new CursorRenderer())
            {
                byte[] cleanRgb = null;
                byte[] workRgb = null;
                byte[] packetBuf = null;
                int w = 0, h = 0, srcW = 0, srcH = 0;
                uint seq = 0;
                int appliedMonitor = -1;
                int appliedMaxWidth = -1;

                var fpsWatch = Stopwatch.StartNew();
                int fpsFrames = 0;
                double measuredFps = 0.0;
                long lastStatusTicks = 0;
                string lastReportedEngine = "";

                var frameTimer = Stopwatch.StartNew();

                while (_running)
                {
                    if (_refreshMonitors)
                    {
                        _refreshMonitors = false;
                        monitors = MonitorHelper.EnumerateMonitors();
                        SendPacket(MSG_MONITORS, Encoding.UTF8.GetBytes(Json.Serialize(monitors)));
                        _configDirty = true;
                        _sendDisplayInfo = true;
                    }

                    Dictionary<string, object> superCmd = null;
                    bool? blackoutCmd = null;
                    lock (_superLock)
                    {
                        if (_pendingSuperCmd != null)
                        {
                            superCmd = _pendingSuperCmd;
                            _pendingSuperCmd = null;
                        }
                        if (_pendingBlackoutCmd.HasValue)
                        {
                            blackoutCmd = _pendingBlackoutCmd;
                            _pendingBlackoutCmd = null;
                        }
                    }

                    if (superCmd != null && monitors.Count > 0)
                    {
                        int curIdx = Math.Max(0, Math.Min(monitors.Count - 1, _monitorIndex));
                        MonitorInfo targetMon = monitors[curIdx];
                        bool enabled = superCmd.ContainsKey("enabled") && Convert.ToBoolean(superCmd["enabled"]);
                        int targetW = superCmd.ContainsKey("w") ? Convert.ToInt32(superCmd["w"]) : 1920;
                        int targetH = superCmd.ContainsKey("h") ? Convert.ToInt32(superCmd["h"]) : 1080;
                        int targetDpi = superCmd.ContainsKey("dpi") ? Convert.ToInt32(superCmd["dpi"]) : 150;
                        bool blk = superCmd.ContainsKey("blackout") && Convert.ToBoolean(superCmd["blackout"]);

                        if (enabled)
                        {
                            _display.ApplySuperScreen(targetMon.name, targetW, targetH, targetDpi);
                            SetBlackoutState(blk);
                        }
                        else
                        {
                            SetBlackoutState(false);
                            _display.RestoreOriginal();
                        }

                        monitors = MonitorHelper.EnumerateMonitors();
                        SendPacket(MSG_MONITORS, Encoding.UTF8.GetBytes(Json.Serialize(monitors)));
                        if (monitors.Count > 0)
                        {
                            int idx = Math.Max(0, Math.Min(monitors.Count - 1, _monitorIndex));
                            capturer.SetMonitor(monitors[idx]);
                            appliedMonitor = idx;
                            cleanRgb = null;
                        }
                        _sendDisplayInfo = true;
                    }
                    else if (blackoutCmd.HasValue)
                    {
                        SetBlackoutState(blackoutCmd.Value);
                        _sendDisplayInfo = true;
                    }

                    if (_configDirty || appliedMonitor != _monitorIndex || appliedMaxWidth != _maxWidth)
                    {
                        _configDirty = false;
                        if (monitors.Count == 0)
                            monitors = MonitorHelper.EnumerateMonitors();
                        if (monitors.Count > 0)
                        {
                            int idx = Math.Max(0, Math.Min(monitors.Count - 1, _monitorIndex));
                            if (idx != appliedMonitor)
                            {
                                if (appliedMonitor >= 0 && _display.SuperActive)
                                {
                                    SetBlackoutState(false);
                                    _display.RestoreOriginal();
                                    monitors = MonitorHelper.EnumerateMonitors();
                                    SendPacket(MSG_MONITORS, Encoding.UTF8.GetBytes(Json.Serialize(monitors)));
                                    idx = Math.Max(0, Math.Min(monitors.Count - 1, _monitorIndex));
                                }
                                capturer.SetMonitor(monitors[idx]);
                                appliedMonitor = idx;
                                cleanRgb = null;
                                _sendDisplayInfo = true;
                            }
                        }
                        if (_maxWidth != appliedMaxWidth)
                        {
                            capturer.SetMaxWidth(_maxWidth);
                            appliedMaxWidth = _maxWidth;
                            cleanRgb = null;
                        }
                    }

                    if (_sendDisplayInfo && monitors.Count > 0)
                    {
                        _sendDisplayInfo = false;
                        int idx = Math.Max(0, Math.Min(monitors.Count - 1, appliedMonitor >= 0 ? appliedMonitor : _monitorIndex));
                        var info = _display.GetDisplayInfo(monitors[idx].name, _blackoutActive);
                        SendPacket(MSG_DISPLAY_INFO, Encoding.UTF8.GetBytes(Json.Serialize(info)));
                    }

                    // Wait for ACK if previous frame hasn't been acknowledged yet
                    if (_lastSentSeq > _lastAckSeq)
                    {
                        _ackEvent.WaitOne(100);
                        if (!_running) break;
                        if (_lastSentSeq > _lastAckSeq)
                        {
                            Thread.Sleep(2);
                            continue;
                        }
                    }

                    int intervalMs = Math.Max(8, 1000 / Math.Max(10, _targetFps));
                    long elapsedMs = frameTimer.ElapsedMilliseconds;
                    if (elapsedMs < intervalMs)
                    {
                        Thread.Sleep((int)Math.Min(8, intervalMs - elapsedMs));
                        continue;
                    }
                    frameTimer.Restart();

                    if (monitors.Count == 0)
                    {
                        Thread.Sleep(100);
                        continue;
                    }

                    MonitorInfo activeMon = monitors[Math.Max(0, Math.Min(monitors.Count - 1, appliedMonitor))];
                    bool desktopUpdated;
                    bool haveClean = capturer.CaptureCleanFrame(ref cleanRgb, out w, out h, out srcW, out srcH, out desktopUpdated);
                    if (!haveClean || cleanRgb == null || w <= 0 || h <= 0)
                    {
                        if (fpsWatch.ElapsedMilliseconds - lastStatusTicks > 800)
                        {
                            lastStatusTicks = fpsWatch.ElapsedMilliseconds;
                            SendStatus(capturer.EngineName, measuredFps, capturer.LastError ?? "等待桌面画面");
                        }
                        Thread.Sleep(10);
                        continue;
                    }

                    bool cursorChanged = cursor.HasCursorChanged();
                    if (!desktopUpdated && !cursorChanged && seq > 0)
                    {
                        // Nothing changed visually; send status periodically if needed and skip duplicate frame
                        if (fpsWatch.ElapsedMilliseconds - lastStatusTicks > 800)
                        {
                            lastStatusTicks = fpsWatch.ElapsedMilliseconds;
                            SendStatus(capturer.EngineName, measuredFps, "");
                        }
                        continue;
                    }

                    int rgbLen = w * h * 3;
                    if (workRgb == null || workRgb.Length != rgbLen)
                        workRgb = new byte[rgbLen];
                    Buffer.BlockCopy(cleanRgb, 0, workRgb, 0, rgbLen);

                    cursor.CompositeOntoRgb(workRgb, w, h, activeMon, srcW, srcH);

                    int totalLen = 20 + rgbLen;
                    if (packetBuf == null || packetBuf.Length != totalLen)
                        packetBuf = new byte[totalLen];

                    seq++;
                    WriteUInt32(packetBuf, 0, seq);
                    WriteUInt32(packetBuf, 4, (uint)w);
                    WriteUInt32(packetBuf, 8, (uint)h);
                    WriteUInt32(packetBuf, 12, (uint)srcW);
                    WriteUInt32(packetBuf, 16, (uint)srcH);
                    Buffer.BlockCopy(workRgb, 0, packetBuf, 20, rgbLen);

                    _lastSentSeq = seq;
                    if (!SendPacket(MSG_FRAME, packetBuf, totalLen))
                    {
                        _running = false;
                        break;
                    }

                    fpsFrames++;
                    long nowMs = fpsWatch.ElapsedMilliseconds;
                    if (nowMs - lastStatusTicks >= 1000 || capturer.EngineName != lastReportedEngine)
                    {
                        double secs = Math.Max(0.1, (nowMs - lastStatusTicks) / 1000.0);
                        if (nowMs - lastStatusTicks >= 500)
                        {
                            measuredFps = fpsFrames / secs;
                            fpsFrames = 0;
                            lastStatusTicks = nowMs;
                        }
                        lastReportedEngine = capturer.EngineName;
                        SendStatus(capturer.EngineName, measuredFps, "");
                    }
                }
            }
        }

        private void SetBlackoutState(bool enable)
        {
            if (enable)
            {
                if (!_blackoutSupported.HasValue)
                    _blackoutSupported = BlackoutForm.TestExclusionAffinity();
                if (!_blackoutSupported.Value)
                {
                    _blackoutActive = false;
                    return;
                }
            }
            _blackoutActive = enable;
            if (_hotkeyWindow != null)
                _hotkeyWindow.SetBlackout(enable);
        }

        private void SendStatus(string engine, double fps, string err)
        {
            var status = new Dictionary<string, object>
            {
                { "engine", engine ?? "" },
                { "fps", Math.Round(fps, 1) },
                { "error", err ?? "" }
            };
            SendPacket(MSG_STATUS, Encoding.UTF8.GetBytes(Json.Serialize(status)));
        }

        private bool SendPacket(uint type, byte[] payload, int count = -1)
        {
            int len = count >= 0 ? count : payload.Length;
            var hdr = new byte[8];
            WriteUInt32(hdr, 0, type);
            WriteUInt32(hdr, 4, (uint)len);
            lock (_sendLock)
            {
                try
                {
                    if (_stream == null || !_running) return false;
                    _stream.Write(hdr, 0, 8);
                    if (len > 0)
                        _stream.Write(payload, 0, len);
                    return true;
                }
                catch
                {
                    return false;
                }
            }
        }

        private static bool ReadExact(Stream s, byte[] buf, int offset, int count)
        {
            int readTotal = 0;
            while (readTotal < count)
            {
                try
                {
                    int n = s.Read(buf, offset + readTotal, count - readTotal);
                    if (n <= 0) return false;
                    readTotal += n;
                }
                catch
                {
                    return false;
                }
            }
            return true;
        }

        private static void WriteUInt32(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)(val & 0xFF);
            buf[offset + 1] = (byte)((val >> 8) & 0xFF);
            buf[offset + 2] = (byte)((val >> 16) & 0xFF);
            buf[offset + 3] = (byte)((val >> 24) & 0xFF);
        }

        private sealed class HotkeyWindow : NativeWindow
        {
            private const int WM_APP_REGISTER = 0x8001;
            private const int WM_APP_EXIT = 0x8002;
            private const int WM_APP_BLACKOUT = 0x8003;
            private const int WM_APP_FOCUS_GODOT = 0x8004;
            private const int WM_APP_FOCUS_DESKTOP = 0x8005;
            private const int WM_APP_RESTORE_STYLE = 0x8006;

            private readonly int _parentPid;
            private readonly Action<string> _onHotkey;
            private readonly Action _focusGodot;
            private readonly Action _focusDesktop;
            private readonly Action _restoreStyle;
            private bool _registered = false;
            private bool _desiredEnabled = false;
            private BlackoutForm _blackoutForm;

            public HotkeyWindow(int parentPid, Action<string> onHotkey, Action focusGodot, Action focusDesktop, Action restoreStyle)
            {
                _parentPid = parentPid;
                _onHotkey = onHotkey;
                _focusGodot = focusGodot;
                _focusDesktop = focusDesktop;
                _restoreStyle = restoreStyle;
                var cp = new CreateParams { Caption = "CV10DesktopHotkeySink", Width = 0, Height = 0 };
                CreateHandle(cp);
            }

            public void UpdateRegistration(bool enabled)
            {
                _desiredEnabled = enabled;
                if (Handle != IntPtr.Zero)
                    PostMessage(Handle, WM_APP_REGISTER, enabled ? new IntPtr(1) : IntPtr.Zero, IntPtr.Zero);
            }

            public void SetBlackout(bool enabled)
            {
                if (Handle != IntPtr.Zero)
                    PostMessage(Handle, WM_APP_BLACKOUT, enabled ? new IntPtr(1) : IntPtr.Zero, IntPtr.Zero);
            }

            public void PostFocusGodot()
            {
                if (Handle != IntPtr.Zero)
                    PostMessage(Handle, WM_APP_FOCUS_GODOT, IntPtr.Zero, IntPtr.Zero);
            }

            public void PostFocusDesktop()
            {
                if (Handle != IntPtr.Zero)
                    PostMessage(Handle, WM_APP_FOCUS_DESKTOP, IntPtr.Zero, IntPtr.Zero);
            }

            public void PostFocusGodotRestoreStyleOnly()
            {
                if (Handle != IntPtr.Zero)
                    PostMessage(Handle, WM_APP_RESTORE_STYLE, IntPtr.Zero, IntPtr.Zero);
            }

            public void RequestExit()
            {
                if (Handle != IntPtr.Zero)
                    PostMessage(Handle, WM_APP_EXIT, IntPtr.Zero, IntPtr.Zero);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_HOTKEY)
                {
                    switch (m.WParam.ToInt32())
                    {
                        case 1:
                        case 2:
                            AllowSetForegroundWindow(_parentPid > 0 ? (uint)_parentPid : 0xFFFFFFFF);
                            _onHotkey("toggle_menu");
                            break;
                        case 3:
                            _onHotkey("recenter");
                            break;
                        case 4:
                            _onHotkey("zoom_in");
                            break;
                        case 5:
                            _onHotkey("zoom_out");
                            break;
                        case 6:
                            AllowSetForegroundWindow(_parentPid > 0 ? (uint)_parentPid : 0xFFFFFFFF);
                            _onHotkey("home");
                            break;
                        case 7:
                            _onHotkey("toggle_blackout");
                            break;
                    }
                }
                else if (m.Msg == WM_APP_REGISTER)
                {
                    ApplyRegistration(m.WParam != IntPtr.Zero);
                }
                else if (m.Msg == WM_APP_BLACKOUT)
                {
                    ApplyBlackout(m.WParam != IntPtr.Zero);
                }
                else if (m.Msg == WM_APP_FOCUS_GODOT)
                {
                    if (_focusGodot != null)
                        _focusGodot();
                }
                else if (m.Msg == WM_APP_FOCUS_DESKTOP)
                {
                    if (_focusDesktop != null)
                        _focusDesktop();
                }
                else if (m.Msg == WM_APP_RESTORE_STYLE)
                {
                    if (_restoreStyle != null)
                        _restoreStyle();
                }
                else if (m.Msg == WM_APP_EXIT)
                {
                    if (_restoreStyle != null)
                        _restoreStyle();
                    ApplyBlackout(false);
                    ApplyRegistration(false);
                    DestroyHandle();
                    Application.ExitThread();
                    return;
                }
                base.WndProc(ref m);
            }

            private void ApplyBlackout(bool enable)
            {
                if (enable)
                {
                    if (_blackoutForm == null || _blackoutForm.IsDisposed)
                        _blackoutForm = new BlackoutForm();
                    _blackoutForm.SetActive(true);
                }
                else if (_blackoutForm != null)
                {
                    _blackoutForm.SetActive(false);
                    if (!_blackoutForm.IsDisposed)
                        _blackoutForm.Dispose();
                    _blackoutForm = null;
                }
            }

            private void ApplyRegistration(bool enable)
            {
                if (enable == _registered)
                    return;
                if (enable)
                {
                    // 1: F10
                    RegisterHotKey(Handle, 1, MOD_NOREPEAT, 0x79);
                    // 2: Ctrl+Alt+M
                    RegisterHotKey(Handle, 2, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x4D);
                    // 3: Ctrl+Alt+R
                    RegisterHotKey(Handle, 3, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x52);
                    // 4: Ctrl+Alt+=
                    RegisterHotKey(Handle, 4, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0xBB);
                    // 5: Ctrl+Alt+-
                    RegisterHotKey(Handle, 5, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0xBD);
                    // 6: Ctrl+Alt+H
                    RegisterHotKey(Handle, 6, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x48);
                    // 7: Ctrl+Alt+B
                    RegisterHotKey(Handle, 7, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x42);
                    _registered = true;
                }
                else
                {
                    for (int id = 1; id <= 7; id++)
                        UnregisterHotKey(Handle, id);
                    _registered = false;
                }
            }

            [DllImport("user32.dll")]
            private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        }
    }

    private sealed class MonitorInfo
    {
        public int index { get; set; }
        public string name { get; set; }
        public int x { get; set; }
        public int y { get; set; }
        public int w { get; set; }
        public int h { get; set; }
        public bool primary { get; set; }
    }

    private static class MonitorHelper
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left, top, right, bottom;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        public static List<MonitorInfo> EnumerateMonitors()
        {
            var list = new List<MonitorInfo>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data) =>
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                if (GetMonitorInfo(hMon, ref mi))
                {
                    list.Add(new MonitorInfo
                    {
                        index = list.Count,
                        name = mi.szDevice,
                        x = mi.rcMonitor.left,
                        y = mi.rcMonitor.top,
                        w = mi.rcMonitor.right - mi.rcMonitor.left,
                        h = mi.rcMonitor.bottom - mi.rcMonitor.top,
                        primary = (mi.dwFlags & 1) != 0
                    });
                }
                return true;
            }, IntPtr.Zero);

            list.Sort((a, b) =>
            {
                if (a.primary != b.primary) return a.primary ? -1 : 1;
                if (a.x != b.x) return a.x.CompareTo(b.x);
                return a.y.CompareTo(b.y);
            });
            for (int i = 0; i < list.Count; i++)
                list[i].index = i;
            return list;
        }
    }

    private sealed unsafe class DesktopCapturer : IDisposable
    {
        private readonly bool _forceGdi;
        private MonitorInfo _monitor;
        private int _maxWidth = 2560;
        private bool _hasCleanFrame = false;

        private DxgiDuplicator _dxgi;
        private bool _dxgiFailed = false;
        private long _dxgiRetryAtTicks = 0;
        private int _dxgiTimeoutRetries = 0;

        // GDI state
        private IntPtr _gdiMemDc = IntPtr.Zero;
        private IntPtr _gdiDib = IntPtr.Zero;
        private IntPtr _gdiBits = IntPtr.Zero;
        private IntPtr _gdiOldObj = IntPtr.Zero;
        private int _gdiW = 0;
        private int _gdiH = 0;

        public string EngineName { get; private set; }
        public string LastError { get; private set; }

        public DesktopCapturer(bool forceGdi)
        {
            _forceGdi = forceGdi;
            EngineName = forceGdi ? "gdi" : "dxgi";
        }

        public void SetMonitor(MonitorInfo monitor)
        {
            _monitor = monitor;
            _hasCleanFrame = false;
            _dxgiFailed = false;
            _dxgiRetryAtTicks = 0;
            _dxgiTimeoutRetries = 0;
            ReleaseDxgi();
            ReleaseGdi();
        }

        public void SetMaxWidth(int maxWidth)
        {
            _maxWidth = Math.Max(640, maxWidth);
            _hasCleanFrame = false;
        }

        public bool CaptureCleanFrame(ref byte[] cleanRgb, out int outW, out int outH, out int srcW, out int srcH, out bool desktopUpdated)
        {
            outW = 0;
            outH = 0;
            srcW = _monitor != null ? _monitor.w : 0;
            srcH = _monitor != null ? _monitor.h : 0;
            desktopUpdated = false;

            if (_monitor == null || _monitor.w <= 0 || _monitor.h <= 0)
                return false;

            ComputeTargetSize(_monitor.w, _monitor.h, _maxWidth, out outW, out outH);
            int needed = outW * outH * 3;
            if (cleanRgb == null || cleanRgb.Length != needed)
            {
                cleanRgb = new byte[needed];
                _hasCleanFrame = false;
            }

            if (!_forceGdi && _dxgiFailed && _dxgiRetryAtTicks > 0 && DateTime.UtcNow.Ticks >= _dxgiRetryAtTicks)
            {
                _dxgiFailed = false;
                _dxgiRetryAtTicks = 0;
            }

            if (!_forceGdi && !_dxgiFailed)
            {
                if (_dxgi == null)
                {
                    string err;
                    _dxgi = DxgiDuplicator.TryCreate(_monitor.name, out err);
                    if (_dxgi == null)
                    {
                        LastError = err;
                        _dxgiFailed = true;
                        if (err != null && err.Contains("0x80070005"))
                            _dxgiRetryAtTicks = DateTime.UtcNow.Ticks + TimeSpan.TicksPerSecond * 3;
                    }
                    else
                    {
                        EngineName = "dxgi";
                        LastError = "";
                    }
                }

                if (_dxgi != null)
                {
                    bool timedOut;
                    bool accessLost;
                    string err;
                    IntPtr mapBits;
                    int rowPitch;
                    int dxW, dxH;
                    if (_dxgi.TryAcquireFrame(out mapBits, out rowPitch, out dxW, out dxH, out timedOut, out accessLost, out err))
                    {
                        srcW = dxW;
                        srcH = dxH;
                        ComputeTargetSize(dxW, dxH, _maxWidth, out outW, out outH);
                        needed = outW * outH * 3;
                        if (cleanRgb.Length != needed)
                            cleanRgb = new byte[needed];
                        ConvertBgraToRgbScaled(mapBits, rowPitch, dxW, dxH, cleanRgb, outW, outH);
                        _dxgi.EndFrame();
                        _hasCleanFrame = true;
                        desktopUpdated = true;
                        _dxgiTimeoutRetries = 0;
                        EngineName = "dxgi";
                        LastError = "";
                        return true;
                    }
                    if (accessLost)
                    {
                        ReleaseDxgi();
                        LastError = err;
                    }
                    else if (timedOut)
                    {
                        if (_hasCleanFrame)
                        {
                            desktopUpdated = false;
                            EngineName = "dxgi";
                            return true;
                        }
                        _dxgiTimeoutRetries++;
                        // If initial frame hasn't arrived after a few attempts, grab one GDI seed frame
                        if (_dxgiTimeoutRetries >= 4)
                        {
                            if (CaptureGdi(cleanRgb, outW, outH))
                            {
                                _hasCleanFrame = true;
                                desktopUpdated = true;
                                EngineName = "dxgi";
                                return true;
                            }
                        }
                        return false;
                    }
                    else
                    {
                        LastError = err;
                        ReleaseDxgi();
                        _dxgiFailed = true;
                    }
                }
            }

            // GDI Fallback
            EngineName = "gdi";
            if (CaptureGdi(cleanRgb, outW, outH))
            {
                _hasCleanFrame = true;
                desktopUpdated = true;
                LastError = "";
                return true;
            }
            return false;
        }

        private static void ComputeTargetSize(int srcW, int srcH, int maxW, out int outW, out int outH)
        {
            if (srcW <= maxW)
            {
                outW = srcW;
                outH = srcH;
            }
            else
            {
                outW = maxW;
                outH = Math.Max(2, (int)Math.Round(srcH * (double)maxW / srcW));
            }
            // Keep even dimensions
            if ((outW & 1) == 1) outW--;
            if ((outH & 1) == 1) outH--;
            outW = Math.Max(2, outW);
            outH = Math.Max(2, outH);
        }

        private static void ConvertBgraToRgbScaled(IntPtr srcPtr, int srcPitch, int srcW, int srcH, byte[] dstRgb, int dstW, int dstH)
        {
            byte* baseSrc = (byte*)srcPtr.ToPointer();
            int dstStride = dstW * 3;
            bool exact = (srcW == dstW && srcH == dstH);

            fixed (byte* dstBase = dstRgb)
            {
                byte* pDstBase = dstBase;
                if (exact)
                {
                    Parallel.For(0, dstH, y =>
                    {
                        byte* row = baseSrc + y * srcPitch;
                        byte* d = pDstBase + y * dstStride;
                        for (int x = 0; x < dstW; x++)
                        {
                            int sIdx = x * 4;
                            int dIdx = x * 3;
                            d[dIdx] = row[sIdx + 2];
                            d[dIdx + 1] = row[sIdx + 1];
                            d[dIdx + 2] = row[sIdx];
                        }
                    });
                    return;
                }

                // Fast box/area sampling when downscaling
                Parallel.For(0, dstH, y =>
                {
                    int y0 = (int)((long)y * srcH / dstH);
                    int y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * srcH / dstH));
                    if (y1 > srcH) y1 = srcH;
                    int rows = y1 - y0;
                    byte* d = pDstBase + y * dstStride;

                    for (int x = 0; x < dstW; x++)
                    {
                        int x0 = (int)((long)x * srcW / dstW);
                        int x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * srcW / dstW));
                        if (x1 > srcW) x1 = srcW;
                        int cols = x1 - x0;
                        int count = rows * cols;

                        int rSum = 0, gSum = 0, bSum = 0;
                        for (int sy = y0; sy < y1; sy++)
                        {
                            byte* row = baseSrc + sy * srcPitch + x0 * 4;
                            for (int sx = 0; sx < cols; sx++)
                            {
                                bSum += row[0];
                                gSum += row[1];
                                rSum += row[2];
                                row += 4;
                            }
                        }

                        int dIdx = x * 3;
                        d[dIdx] = (byte)(rSum / count);
                        d[dIdx + 1] = (byte)(gSum / count);
                        d[dIdx + 2] = (byte)(bSum / count);
                    }
                });
            }
        }

        private bool CaptureGdi(byte[] dstRgb, int dstW, int dstH)
        {
            int srcW = _monitor.w;
            int srcH = _monitor.h;
            if (_gdiMemDc == IntPtr.Zero || _gdiW != srcW || _gdiH != srcH)
            {
                ReleaseGdi();
                IntPtr screenDc = GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero) return false;
                _gdiMemDc = CreateCompatibleDC(screenDc);
                var bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = srcW;
                bmi.bmiHeader.biHeight = -srcH; // top-down
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0; // BI_RGB
                _gdiDib = CreateDIBSection(_gdiMemDc, ref bmi, 0, out _gdiBits, IntPtr.Zero, 0);
                ReleaseDC(IntPtr.Zero, screenDc);
                if (_gdiDib == IntPtr.Zero || _gdiBits == IntPtr.Zero)
                {
                    ReleaseGdi();
                    return false;
                }
                _gdiOldObj = SelectObject(_gdiMemDc, _gdiDib);
                _gdiW = srcW;
                _gdiH = srcH;
            }

            IntPtr desktopDc = GetDC(IntPtr.Zero);
            if (desktopDc == IntPtr.Zero) return false;
            bool ok = BitBlt(_gdiMemDc, 0, 0, srcW, srcH, desktopDc, _monitor.x, _monitor.y, 0x00CC0020 /* SRCCOPY */);
            ReleaseDC(IntPtr.Zero, desktopDc);
            if (!ok) return false;

            ConvertBgraToRgbScaled(_gdiBits, srcW * 4, srcW, srcH, dstRgb, dstW, dstH);
            return true;
        }

        private void ReleaseDxgi()
        {
            if (_dxgi != null)
            {
                _dxgi.Dispose();
                _dxgi = null;
            }
        }

        private void ReleaseGdi()
        {
            if (_gdiMemDc != IntPtr.Zero)
            {
                if (_gdiOldObj != IntPtr.Zero)
                    SelectObject(_gdiMemDc, _gdiOldObj);
                if (_gdiDib != IntPtr.Zero)
                    DeleteObject(_gdiDib);
                DeleteDC(_gdiMemDc);
            }
            _gdiMemDc = IntPtr.Zero;
            _gdiDib = IntPtr.Zero;
            _gdiBits = IntPtr.Zero;
            _gdiOldObj = IntPtr.Zero;
            _gdiW = 0;
            _gdiH = 0;
        }

        public void Dispose()
        {
            ReleaseDxgi();
            ReleaseGdi();
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr ho);
        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, uint rop);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }
    }

    private sealed unsafe class DxgiDuplicator : IDisposable
    {
        private const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
        private const int DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026);
        private const int DXGI_FORMAT_B8G8R8A8_UNORM = 87;

        private static readonly Guid IID_IDXGIFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        private static readonly Guid IID_IDXGIOutput1 = new Guid("00cddea8-939b-4b83-a340-a685226666cc");
        private static readonly Guid IID_ID3D11Texture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

        private IntPtr _device = IntPtr.Zero;
        private IntPtr _context = IntPtr.Zero;
        private IntPtr _dupl = IntPtr.Zero;
        private IntPtr _staging = IntPtr.Zero;
        private int _texW = 0;
        private int _texH = 0;
        private bool _frameAcquired = false;
        private bool _isMapped = false;

        private DxgiDuplicator() { }

        public static DxgiDuplicator TryCreate(string targetDeviceName, out string error)
        {
            error = "";
            IntPtr factory = IntPtr.Zero;
            Guid iidFactory = IID_IDXGIFactory1;
            int hr = CreateDXGIFactory1(ref iidFactory, out factory);
            if (hr < 0 || factory == IntPtr.Zero)
            {
                error = string.Format("CreateDXGIFactory1 failed: 0x{0:X8}", hr);
                return null;
            }

            try
            {
                var enumAdapters1 = Vtbl<EnumAdapters1Fn>(factory, 12);
                for (uint a = 0; ; a++)
                {
                    IntPtr adapter = IntPtr.Zero;
                    hr = enumAdapters1(factory, a, out adapter);
                    if (hr < 0 || adapter == IntPtr.Zero)
                        break;

                    try
                    {
                        var enumOutputs = Vtbl<EnumOutputsFn>(adapter, 7);
                        for (uint o = 0; ; o++)
                        {
                            IntPtr output = IntPtr.Zero;
                            hr = enumOutputs(adapter, o, out output);
                            if (hr < 0 || output == IntPtr.Zero)
                                break;

                            try
                            {
                                var getDesc = Vtbl<OutputGetDescFn>(output, 7);
                                DXGI_OUTPUT_DESC desc;
                                if (getDesc(output, out desc) >= 0 && desc.AttachedToDesktop != 0)
                                {
                                    if (string.Equals(desc.DeviceName, targetDeviceName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        if (desc.Rotation != 1)
                                        {
                                            error = "Monitor rotated; using GDI";
                                            return null;
                                        }
                                        return CreateOnOutput(adapter, output, desc, out error);
                                    }
                                }
                            }
                            finally
                            {
                                Marshal.Release(output);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.Release(adapter);
                    }
                }
                error = "Target output not found in DXGI";
                return null;
            }
            finally
            {
                Marshal.Release(factory);
            }
        }

        private static DxgiDuplicator CreateOnOutput(IntPtr adapter, IntPtr output, DXGI_OUTPUT_DESC desc, out string error)
        {
            error = "";
            IntPtr device = IntPtr.Zero;
            IntPtr context = IntPtr.Zero;
            uint[] levels = { 0xb100, 0xb000, 0xa100, 0xa000 }; // 11.1, 11.0, 10.1, 10.0
            uint featureLevel = 0;
            // D3D_DRIVER_TYPE_UNKNOWN = 0 when pAdapter != null, D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20
            int hr = D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0x20, levels, (uint)levels.Length, 7, out device, out featureLevel, out context);
            if (hr < 0 || device == IntPtr.Zero || context == IntPtr.Zero)
            {
                if (context != IntPtr.Zero) Marshal.Release(context);
                if (device != IntPtr.Zero) Marshal.Release(device);
                error = string.Format("D3D11CreateDevice failed: 0x{0:X8}", hr);
                return null;
            }

            IntPtr output1 = IntPtr.Zero;
            Guid iidOut1 = IID_IDXGIOutput1;
            hr = Marshal.QueryInterface(output, ref iidOut1, out output1);
            if (hr < 0 || output1 == IntPtr.Zero)
            {
                Marshal.Release(context);
                Marshal.Release(device);
                error = string.Format("QueryInterface IDXGIOutput1 failed: 0x{0:X8}", hr);
                return null;
            }

            IntPtr dupl = IntPtr.Zero;
            try
            {
                var duplicateOutput = Vtbl<DuplicateOutputFn>(output1, 22);
                hr = duplicateOutput(output1, device, out dupl);
            }
            finally
            {
                Marshal.Release(output1);
            }

            if (hr < 0 || dupl == IntPtr.Zero)
            {
                Marshal.Release(context);
                Marshal.Release(device);
                error = string.Format("DuplicateOutput failed: 0x{0:X8}", hr);
                return null;
            }

            var dupObj = new DxgiDuplicator
            {
                _device = device,
                _context = context,
                _dupl = dupl,
                _texW = desc.DesktopCoordinates.right - desc.DesktopCoordinates.left,
                _texH = desc.DesktopCoordinates.bottom - desc.DesktopCoordinates.top
            };
            return dupObj;
        }

        public bool TryAcquireFrame(out IntPtr mapBits, out int rowPitch, out int width, out int height, out bool timedOut, out bool accessLost, out string error)
        {
            mapBits = IntPtr.Zero;
            rowPitch = 0;
            width = _texW;
            height = _texH;
            timedOut = false;
            accessLost = false;
            error = "";

            var acquire = Vtbl<AcquireNextFrameFn>(_dupl, 8);
            DXGI_OUTDUPL_FRAME_INFO frameInfo;
            IntPtr desktopRes = IntPtr.Zero;
            int hr = acquire(_dupl, 0, out frameInfo, out desktopRes);
            if (hr == DXGI_ERROR_WAIT_TIMEOUT)
            {
                timedOut = true;
                return false;
            }
            if (hr == DXGI_ERROR_ACCESS_LOST)
            {
                accessLost = true;
                error = "DXGI_ERROR_ACCESS_LOST";
                return false;
            }
            if (hr < 0 || desktopRes == IntPtr.Zero)
            {
                error = string.Format("AcquireNextFrame failed: 0x{0:X8}", hr);
                return false;
            }

            _frameAcquired = true;
            if (frameInfo.LastPresentTime == 0)
            {
                ReleaseAcquiredFrame();
                timedOut = true;
                return false;
            }

            IntPtr srcTex = IntPtr.Zero;
            try
            {
                Guid iidTex = IID_ID3D11Texture2D;
                hr = Marshal.QueryInterface(desktopRes, ref iidTex, out srcTex);
            }
            finally
            {
                Marshal.Release(desktopRes);
            }

            if (hr < 0 || srcTex == IntPtr.Zero)
            {
                ReleaseAcquiredFrame();
                error = string.Format("QueryInterface ID3D11Texture2D failed: 0x{0:X8}", hr);
                return false;
            }

            try
            {
                var getTexDesc = Vtbl<TexGetDescFn>(srcTex, 10);
                D3D11_TEXTURE2D_DESC texDesc;
                getTexDesc(srcTex, out texDesc);
                if (texDesc.Format != DXGI_FORMAT_B8G8R8A8_UNORM)
                {
                    error = string.Format("Unsupported DXGI format {0}; falling back to GDI", texDesc.Format);
                    ReleaseAcquiredFrame();
                    return false;
                }

                if (_staging == IntPtr.Zero || _texW != (int)texDesc.Width || _texH != (int)texDesc.Height)
                {
                    if (_staging != IntPtr.Zero)
                    {
                        Marshal.Release(_staging);
                        _staging = IntPtr.Zero;
                    }
                    _texW = (int)texDesc.Width;
                    _texH = (int)texDesc.Height;

                    var stgDesc = new D3D11_TEXTURE2D_DESC
                    {
                        Width = texDesc.Width,
                        Height = texDesc.Height,
                        MipLevels = 1,
                        ArraySize = 1,
                        Format = texDesc.Format,
                        SampleDescCount = 1,
                        SampleDescQuality = 0,
                        Usage = 3, // D3D11_USAGE_STAGING
                        BindFlags = 0,
                        CPUAccessFlags = 0x20000, // D3D11_CPU_ACCESS_READ
                        MiscFlags = 0
                    };
                    var createTex = Vtbl<CreateTexture2DFn>(_device, 5);
                    hr = createTex(_device, ref stgDesc, IntPtr.Zero, out _staging);
                    if (hr < 0 || _staging == IntPtr.Zero)
                    {
                        error = string.Format("CreateTexture2D staging failed: 0x{0:X8}", hr);
                        ReleaseAcquiredFrame();
                        return false;
                    }
                }

                var copyResource = Vtbl<CopyResourceFn>(_context, 47);
                copyResource(_context, _staging, srcTex);
            }
            finally
            {
                Marshal.Release(srcTex);
            }

            // Release desktop frame right after CopyResource so DWM doesn't stall
            ReleaseAcquiredFrame();

            var mapFn = Vtbl<MapFn>(_context, 14);
            D3D11_MAPPED_SUBRESOURCE mapped;
            hr = mapFn(_context, _staging, 0, 1 /* D3D11_MAP_READ */, 0, out mapped);
            if (hr < 0 || mapped.pData == IntPtr.Zero)
            {
                error = string.Format("Map staging texture failed: 0x{0:X8}", hr);
                return false;
            }

            _isMapped = true;
            mapBits = mapped.pData;
            rowPitch = (int)mapped.RowPitch;
            width = _texW;
            height = _texH;
            return true;
        }

        public void EndFrame()
        {
            if (_isMapped && _staging != IntPtr.Zero && _context != IntPtr.Zero)
            {
                var unmapFn = Vtbl<UnmapFn>(_context, 15);
                unmapFn(_context, _staging, 0);
                _isMapped = false;
            }
            ReleaseAcquiredFrame();
        }

        private void ReleaseAcquiredFrame()
        {
            if (_frameAcquired && _dupl != IntPtr.Zero)
            {
                var rel = Vtbl<ReleaseFrameFn>(_dupl, 14);
                rel(_dupl);
                _frameAcquired = false;
            }
        }

        public void Dispose()
        {
            ReleaseAcquiredFrame();
            if (_staging != IntPtr.Zero) { Marshal.Release(_staging); _staging = IntPtr.Zero; }
            if (_dupl != IntPtr.Zero) { Marshal.Release(_dupl); _dupl = IntPtr.Zero; }
            if (_context != IntPtr.Zero) { Marshal.Release(_context); _context = IntPtr.Zero; }
            if (_device != IntPtr.Zero) { Marshal.Release(_device); _device = IntPtr.Zero; }
        }

        private static T Vtbl<T>(IntPtr comPtr, int index) where T : class
        {
            IntPtr vtbl = Marshal.ReadIntPtr(comPtr);
            IntPtr fnPtr = Marshal.ReadIntPtr(vtbl, index * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer(fnPtr, typeof(T)) as T;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumAdapters1Fn(IntPtr factory, uint index, out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumOutputsFn(IntPtr adapter, uint index, out IntPtr output);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int OutputGetDescFn(IntPtr output, out DXGI_OUTPUT_DESC desc);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int DuplicateOutputFn(IntPtr output1, IntPtr device, out IntPtr dupl);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AcquireNextFrameFn(IntPtr dupl, uint timeoutMs, out DXGI_OUTDUPL_FRAME_INFO frameInfo, out IntPtr desktopResource);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ReleaseFrameFn(IntPtr dupl);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void TexGetDescFn(IntPtr tex, out D3D11_TEXTURE2D_DESC desc);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTexture2DFn(IntPtr device, ref D3D11_TEXTURE2D_DESC desc, IntPtr initialData, out IntPtr texture);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void CopyResourceFn(IntPtr context, IntPtr dst, IntPtr src);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MapFn(IntPtr context, IntPtr res, uint subresource, uint mapType, uint mapFlags, out D3D11_MAPPED_SUBRESOURCE mapped);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void UnmapFn(IntPtr context, IntPtr res, uint subresource);

        [DllImport("dxgi.dll")]
        private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

        [DllImport("d3d11.dll")]
        private static extern int D3D11CreateDevice(
            IntPtr pAdapter, uint DriverType, IntPtr Software, uint Flags,
            uint[] pFeatureLevels, uint FeatureLevels, uint SDKVersion,
            out IntPtr ppDevice, out uint pFeatureLevel, out IntPtr ppImmediateContext);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DXGI_OUTPUT_DESC
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            public RECT DesktopCoordinates;
            public int AttachedToDesktop;
            public int Rotation;
            public IntPtr Monitor;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DXGI_OUTDUPL_POINTER_POSITION
        {
            public POINT Position;
            public int Visible;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DXGI_OUTDUPL_FRAME_INFO
        {
            public long LastPresentTime;
            public long LastMouseUpdateTime;
            public uint AccumulatedFrames;
            public int RectsCoalesced;
            public int ProtectedContentMaskedOut;
            public DXGI_OUTDUPL_POINTER_POSITION PointerPosition;
            public uint TotalMetadataBufferSize;
            public uint PointerShapeBufferSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3D11_TEXTURE2D_DESC
        {
            public uint Width;
            public uint Height;
            public uint MipLevels;
            public uint ArraySize;
            public uint Format;
            public uint SampleDescCount;
            public uint SampleDescQuality;
            public uint Usage;
            public uint BindFlags;
            public uint CPUAccessFlags;
            public uint MiscFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3D11_MAPPED_SUBRESOURCE
        {
            public IntPtr pData;
            public uint RowPitch;
            public uint DepthPitch;
        }
    }

    private sealed unsafe class CursorRenderer : IDisposable
    {
        private sealed class CachedCursor
        {
            public int Width;
            public int Height;
            public int HotX;
            public int HotY;
            public byte[] BlackPixels; // 4 bytes BGRA per pixel on black bg
            public byte[] WhitePixels; // 4 bytes BGRA per pixel on white bg
        }

        private readonly Dictionary<IntPtr, CachedCursor> _cache = new Dictionary<IntPtr, CachedCursor>();
        private IntPtr _lastCursor = IntPtr.Zero;
        private int _lastX = int.MinValue;
        private int _lastY = int.MinValue;
        private bool _lastVisible = false;

        public bool HasCursorChanged()
        {
            var ci = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
            if (!GetCursorInfo(out ci))
                return false;
            bool vis = (ci.flags & 1) != 0;
            return vis != _lastVisible || ci.ptScreenPos.x != _lastX || ci.ptScreenPos.y != _lastY || ci.hCursor != _lastCursor;
        }

        public void CompositeOntoRgb(byte[] dstRgb, int dstW, int dstH, MonitorInfo mon, int srcW, int srcH)
        {
            var ci = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
            if (!GetCursorInfo(out ci))
                return;

            bool vis = (ci.flags & 1) != 0;
            _lastVisible = vis;
            _lastX = ci.ptScreenPos.x;
            _lastY = ci.ptScreenPos.y;
            _lastCursor = ci.hCursor;

            if (!vis || ci.hCursor == IntPtr.Zero)
                return;

            // Check if cursor is within this monitor's bounds
            if (ci.ptScreenPos.x < mon.x - 64 || ci.ptScreenPos.x >= mon.x + mon.w + 64 ||
                ci.ptScreenPos.y < mon.y - 64 || ci.ptScreenPos.y >= mon.y + mon.h + 64)
                return;

            CachedCursor cached;
            if (!_cache.TryGetValue(ci.hCursor, out cached))
            {
                cached = BuildCursorCache(ci.hCursor);
                if (cached != null)
                {
                    if (_cache.Count > 32)
                        _cache.Clear();
                    _cache[ci.hCursor] = cached;
                }
            }
            if (cached == null)
                return;

            double scaleX = (double)dstW / Math.Max(1, srcW);
            double scaleY = (double)dstH / Math.Max(1, srcH);

            int curScreenX = ci.ptScreenPos.x - mon.x - cached.HotX;
            int curScreenY = ci.ptScreenPos.y - mon.y - cached.HotY;

            int drawW = Math.Max(1, (int)Math.Round(cached.Width * scaleX));
            int drawH = Math.Max(1, (int)Math.Round(cached.Height * scaleY));
            int dstX0 = (int)Math.Round(curScreenX * scaleX);
            int dstY0 = (int)Math.Round(curScreenY * scaleY);

            fixed (byte* bPtr = cached.BlackPixels, wPtr = cached.WhitePixels, dPtr = dstRgb)
            {
                for (int dy = 0; dy < drawH; dy++)
                {
                    int py = dstY0 + dy;
                    if (py < 0 || py >= dstH) continue;
                    int sy = Math.Min(cached.Height - 1, dy * cached.Height / drawH);

                    for (int dx = 0; dx < drawW; dx++)
                    {
                        int px = dstX0 + dx;
                        if (px < 0 || px >= dstW) continue;
                        int sx = Math.Min(cached.Width - 1, dx * cached.Width / drawW);

                        int sIdx = (sy * cached.Width + sx) * 4;
                        byte bb = bPtr[sIdx];
                        byte bg = bPtr[sIdx + 1];
                        byte br = bPtr[sIdx + 2];

                        byte wb = wPtr[sIdx];
                        byte wg = wPtr[sIdx + 1];
                        byte wr = wPtr[sIdx + 2];

                        // 2-pass black/white difference accurately detects:
                        // 1) transparent pixels (black=0, white=255)
                        // 2) solid / alpha-blended pixels (alpha = 255 - (white - black))
                        // 3) XOR / inverted pixels like I-beam (black=255, white=0)
                        int dIdx = (py * dstW + px) * 3;
                        if (br == 0 && bg == 0 && bb == 0 && wr == 255 && wg == 255 && wb == 255)
                            continue;

                        if (br > wr && bg > wg && bb > wb)
                        {
                            // XOR region (e.g. text I-beam cursor)
                            dPtr[dIdx] ^= br;
                            dPtr[dIdx + 1] ^= bg;
                            dPtr[dIdx + 2] ^= bb;
                        }
                        else
                        {
                            int aR = 255 - Math.Max(0, wr - br);
                            int aG = 255 - Math.Max(0, wg - bg);
                            int aB = 255 - Math.Max(0, wb - bb);
                            int alpha = Math.Max(aR, Math.Max(aG, aB));
                            if (alpha <= 0) continue;
                            if (alpha >= 254)
                            {
                                dPtr[dIdx] = br;
                                dPtr[dIdx + 1] = bg;
                                dPtr[dIdx + 2] = bb;
                            }
                            else
                            {
                                int inv = 255 - alpha;
                                dPtr[dIdx] = (byte)Math.Min(255, br + (dPtr[dIdx] * inv) / 255);
                                dPtr[dIdx + 1] = (byte)Math.Min(255, bg + (dPtr[dIdx + 1] * inv) / 255);
                                dPtr[dIdx + 2] = (byte)Math.Min(255, bb + (dPtr[dIdx + 2] * inv) / 255);
                            }
                        }
                    }
                }
            }
        }

        private CachedCursor BuildCursorCache(IntPtr hCursor)
        {
            ICONINFO ii;
            if (!GetIconInfo(hCursor, out ii))
                return null;

            int cw = 32, ch = 32;
            try
            {
                BITMAP bm;
                if (ii.hbmColor != IntPtr.Zero && GetObject(ii.hbmColor, Marshal.SizeOf(typeof(BITMAP)), out bm) != 0)
                {
                    cw = bm.bmWidth;
                    ch = bm.bmHeight;
                }
                else if (ii.hbmMask != IntPtr.Zero && GetObject(ii.hbmMask, Marshal.SizeOf(typeof(BITMAP)), out bm) != 0)
                {
                    cw = bm.bmWidth;
                    ch = ii.hbmColor == IntPtr.Zero ? bm.bmHeight / 2 : bm.bmHeight;
                }
                cw = Math.Max(16, Math.Min(128, cw));
                ch = Math.Max(16, Math.Min(128, ch));

                byte[] black = RenderCursorOnBackground(hCursor, cw, ch, 0x00000000);
                byte[] white = RenderCursorOnBackground(hCursor, cw, ch, 0xFFFFFFFF);
                if (black == null || white == null)
                    return null;

                return new CachedCursor
                {
                    Width = cw,
                    Height = ch,
                    HotX = ii.xHotspot,
                    HotY = ii.yHotspot,
                    BlackPixels = black,
                    WhitePixels = white
                };
            }
            finally
            {
                if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            }
        }

        private byte[] RenderCursorOnBackground(IntPtr hCursor, int w, int h, uint fillBgra)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return null;
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr bits;
            var bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = w;
            bmi.bmiHeader.biHeight = -h;
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = 0;

            IntPtr dib = CreateDIBSection(memDc, ref bmi, 0, out bits, IntPtr.Zero, 0);
            ReleaseDC(IntPtr.Zero, screenDc);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero)
            {
                if (dib != IntPtr.Zero) DeleteObject(dib);
                DeleteDC(memDc);
                return null;
            }

            IntPtr old = SelectObject(memDc, dib);
            try
            {
                uint* p = (uint*)bits.ToPointer();
                int count = w * h;
                for (int i = 0; i < count; i++)
                    p[i] = fillBgra;

                DrawIconEx(memDc, 0, 0, hCursor, w, h, 0, IntPtr.Zero, 0x0003 /* DI_NORMAL */);

                var outBytes = new byte[count * 4];
                Marshal.Copy(bits, outBytes, 0, outBytes.Length);
                return outBytes;
            }
            finally
            {
                SelectObject(memDc, old);
                DeleteObject(dib);
                DeleteDC(memDc);
            }
        }

        public void Dispose()
        {
            _cache.Clear();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct CURSORINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hCursor;
            public POINT ptScreenPos;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO
        {
            public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAP
        {
            public int bmType;
            public int bmWidth;
            public int bmHeight;
            public int bmWidthBytes;
            public short bmPlanes;
            public short bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorInfo(out CURSORINFO pci);
        [DllImport("user32.dll")]
        private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
        [DllImport("user32.dll")]
        private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyHeight, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);
        [DllImport("gdi32.dll")]
        private static extern int GetObject(IntPtr h, int c, out BITMAP pv);
        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr ho);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    }

    private sealed class BlackoutForm : Form
    {
        private readonly System.Windows.Forms.Timer _topTimer;
        private bool _affinityOk = false;

        public bool AffinityOk { get { return _affinityOk; } }

        public BlackoutForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.Black;
            Bounds = SystemInformation.VirtualScreen;

            _topTimer = new System.Windows.Forms.Timer();
            _topTimer.Interval = 800;
            _topTimer.Tick += delegate
            {
                if (Visible && _affinityOk)
                {
                    Rectangle vs = SystemInformation.VirtualScreen;
                    if (Bounds != vs)
                        Bounds = vs;
                    SetWindowPos(Handle, HWND_TOPMOST, vs.X, vs.Y, vs.Width, vs.Height, SWP_NOACTIVATE);
                }
            };
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000008 /* WS_EX_TOPMOST */
                           | 0x00000020 /* WS_EX_TRANSPARENT */
                           | 0x00000080 /* WS_EX_TOOLWINDOW */
                           | 0x00080000 /* WS_EX_LAYERED */
                           | 0x08000000 /* WS_EX_NOACTIVATE */;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetLayeredWindowAttributes(Handle, 0, 255, LWA_ALPHA);
            _affinityOk = SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE);
        }

        public void SetActive(bool enable)
        {
            if (enable)
            {
                CreateHandle();
                if (!_affinityOk)
                    return;
                Rectangle vs = SystemInformation.VirtualScreen;
                Bounds = vs;
                Show();
                SetWindowPos(Handle, HWND_TOPMOST, vs.X, vs.Y, vs.Width, vs.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                _topTimer.Start();
            }
            else
            {
                _topTimer.Stop();
                if (Visible)
                    Hide();
            }
        }

        public static bool TestExclusionAffinity()
        {
            using (var test = new BlackoutForm())
            {
                test.CreateHandle();
                return test.AffinityOk;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _topTimer.Stop();
                _topTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private sealed class DisplayController : IDisposable
    {
        private const int ENUM_CURRENT_SETTINGS = -1;
        private const uint DM_BITSPERPEL = 0x00040000;
        private const uint DM_PELSWIDTH = 0x00080000;
        private const uint DM_PELSHEIGHT = 0x00100000;
        private const uint DM_DISPLAYFREQUENCY = 0x00400000;
        private const uint QDC_ONLY_ACTIVE_PATHS = 2;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE = -3;
        private const int DISPLAYCONFIG_DEVICE_INFO_SET_DPI_SCALE = -4;

        private static readonly int[] DpiScaleTable = { 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500 };

        private readonly object _lock = new object();
        private bool _hasOriginal = false;
        private string _origDevice = "";
        private DEVMODE _origDm;
        private int _origDpi = 100;
        private bool _superActive = false;

        public bool SuperActive
        {
            get { lock (_lock) { return _superActive; } }
        }

        public void ApplySuperScreen(string deviceName, int targetW, int targetH, int targetDpi)
        {
            lock (_lock)
            {
                if (string.IsNullOrEmpty(deviceName))
                    return;
                SaveOriginalIfNeededLocked(deviceName);

                var modes = EnumerateModesLocked(deviceName, (int)_origDm.dmPelsWidth, (int)_origDm.dmPelsHeight);
                ModeEntry chosen = PickBestMode(modes, targetW, targetH);
                if (chosen != null)
                {
                    if (!SetResolutionLocked(deviceName, chosen.w, chosen.h, chosen.hz))
                        SetResolutionLocked(deviceName, chosen.w, chosen.h, 0);
                    Thread.Sleep(150);
                }

                SetDpiScaleLocked(deviceName, targetDpi);
                _superActive = true;
            }
        }

        public void RestoreOriginal()
        {
            lock (_lock)
            {
                RestoreOriginalLocked();
            }
        }

        public int TestSetDpiNoOp(string deviceName, int dpi)
        {
            lock (_lock)
            {
                return SetDpiScaleLocked(deviceName, dpi);
            }
        }

        public Dictionary<string, object> GetDisplayInfo(string deviceName, bool blackoutActive)
        {
            lock (_lock)
            {
                DEVMODE cur = new DEVMODE { dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE)) };
                if (!string.IsNullOrEmpty(deviceName))
                    EnumDisplaySettingsEx(deviceName, ENUM_CURRENT_SETTINGS, ref cur, 0);

                int origW = _hasOriginal ? (int)_origDm.dmPelsWidth : (int)cur.dmPelsWidth;
                int origH = _hasOriginal ? (int)_origDm.dmPelsHeight : (int)cur.dmPelsHeight;
                int curDpi;
                List<int> dpiOptions;
                GetDpiInfoLocked(deviceName, out curDpi, out dpiOptions);
                int origDpi = _hasOriginal ? _origDpi : curDpi;

                var modes = EnumerateModesLocked(deviceName, origW, origH);
                var modeList = new List<Dictionary<string, object>>(modes.Count);
                foreach (var m in modes)
                {
                    modeList.Add(new Dictionary<string, object>
                    {
                        { "w", m.w },
                        { "h", m.h },
                        { "hz", m.hz },
                        { "aspect", m.aspect },
                        { "native", m.native }
                    });
                }

                return new Dictionary<string, object>
                {
                    { "device", deviceName ?? "" },
                    { "orig_w", origW },
                    { "orig_h", origH },
                    { "orig_dpi", origDpi },
                    { "cur_w", (int)cur.dmPelsWidth },
                    { "cur_h", (int)cur.dmPelsHeight },
                    { "cur_hz", (int)cur.dmDisplayFrequency },
                    { "cur_dpi", curDpi },
                    { "blackout", blackoutActive },
                    { "super_active", _superActive },
                    { "dpi_options", dpiOptions },
                    { "modes", modeList }
                };
            }
        }

        private void SaveOriginalIfNeededLocked(string deviceName)
        {
            if (_hasOriginal)
            {
                if (string.Equals(_origDevice, deviceName, StringComparison.OrdinalIgnoreCase))
                    return;
                RestoreOriginalLocked();
            }

            DEVMODE dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE)) };
            if (!EnumDisplaySettingsEx(deviceName, ENUM_CURRENT_SETTINGS, ref dm, 0))
                return;

            int curDpi;
            List<int> opts;
            GetDpiInfoLocked(deviceName, out curDpi, out opts);

            _origDevice = deviceName;
            _origDm = dm;
            _origDpi = curDpi;
            _hasOriginal = true;
        }

        private void RestoreOriginalLocked()
        {
            if (!_hasOriginal || string.IsNullOrEmpty(_origDevice))
                return;
            try { SetDpiScaleLocked(_origDevice, _origDpi); } catch { }
            try
            {
                DEVMODE dm = _origDm;
                dm.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE));
                dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL | DM_DISPLAYFREQUENCY;
                int r = ChangeDisplaySettingsEx(_origDevice, ref dm, IntPtr.Zero, 0, IntPtr.Zero);
                if (r != 0)
                    ChangeDisplaySettingsEx(_origDevice, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
            }
            catch { }

            Thread.Sleep(250);
            try { SetDpiScaleLocked(_origDevice, _origDpi); } catch { }

            try
            {
                int verifyDpi;
                List<int> opts;
                GetDpiInfoLocked(_origDevice, out verifyDpi, out opts);
                if (verifyDpi != _origDpi)
                {
                    Thread.Sleep(250);
                    SetDpiScaleLocked(_origDevice, _origDpi);
                }
            }
            catch { }

            _superActive = false;
            _hasOriginal = false;
            _origDevice = "";
        }

        private static bool SetResolutionLocked(string deviceName, int w, int h, int hz)
        {
            DEVMODE dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE)) };
            if (!EnumDisplaySettingsEx(deviceName, ENUM_CURRENT_SETTINGS, ref dm, 0))
                return false;
            dm.dmPelsWidth = (uint)w;
            dm.dmPelsHeight = (uint)h;
            dm.dmBitsPerPel = 32;
            dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL;
            if (hz > 0)
            {
                dm.dmDisplayFrequency = (uint)hz;
                dm.dmFields |= DM_DISPLAYFREQUENCY;
            }
            return ChangeDisplaySettingsEx(deviceName, ref dm, IntPtr.Zero, 0, IntPtr.Zero) == 0;
        }

        private sealed class ModeEntry
        {
            public int w;
            public int h;
            public int hz;
            public string aspect;
            public bool native;
        }

        private static List<ModeEntry> EnumerateModesLocked(string deviceName, int origW, int origH)
        {
            var bestBySize = new Dictionary<string, ModeEntry>();
            if (string.IsNullOrEmpty(deviceName))
                return new List<ModeEntry>();

            DEVMODE dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODE)) };
            for (int i = 0; EnumDisplaySettingsEx(deviceName, i, ref dm, 0); i++)
            {
                if (dm.dmBitsPerPel != 32)
                    continue;
                int w = (int)dm.dmPelsWidth;
                int h = (int)dm.dmPelsHeight;
                int hz = (int)dm.dmDisplayFrequency;
                bool isNative = (w == origW && h == origH);
                if (!isNative && (w < 800 || h < 600))
                    continue;

                string key = w + "x" + h;
                ModeEntry existing;
                if (!bestBySize.TryGetValue(key, out existing) || hz > existing.hz)
                {
                    bestBySize[key] = new ModeEntry
                    {
                        w = w,
                        h = h,
                        hz = hz,
                        aspect = ClassifyAspect(w, h),
                        native = isNative
                    };
                }
            }

            var result = new List<ModeEntry>(bestBySize.Values);
            result.Sort((a, b) =>
            {
                int cmp = b.w.CompareTo(a.w);
                return cmp != 0 ? cmp : b.h.CompareTo(a.h);
            });
            return result;
        }

        private static string ClassifyAspect(int w, int h)
        {
            if (h <= 0) return "其它";
            double r = (double)w / h;
            if (Math.Abs(r - 16.0 / 9.0) < 0.04) return "16:9";
            if (Math.Abs(r - 16.0 / 10.0) < 0.04) return "16:10";
            if (Math.Abs(r - 21.0 / 9.0) < 0.08) return "21:9";
            if (Math.Abs(r - 4.0 / 3.0) < 0.04) return "4:3";
            return "其它";
        }

        private static ModeEntry PickBestMode(List<ModeEntry> modes, int targetW, int targetH)
        {
            if (modes.Count == 0)
                return null;
            foreach (var m in modes)
            {
                if (m.w == targetW && m.h == targetH)
                    return m;
            }
            // Fallback to closest 16:9 mode near targetW, or closest overall resolution
            double targetRatio = targetH > 0 ? (double)targetW / targetH : (16.0 / 9.0);
            ModeEntry best = modes[0];
            double bestScore = double.MaxValue;
            foreach (var m in modes)
            {
                double r = m.h > 0 ? (double)m.w / m.h : 1.0;
                double score = Math.Abs(r - targetRatio) * 5000.0 + Math.Abs(m.w - targetW) + Math.Abs(m.h - targetH);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = m;
                }
            }
            return best;
        }

        private static bool FindDisplayConfigTarget(string deviceName, out LUID adapterId, out uint sourceId, out DISPLAYCONFIG_SOURCE_DPI_SCALE_GET dpiInfo)
        {
            adapterId = new LUID();
            sourceId = 0;
            dpiInfo = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET();

            uint np = 0, nm = 0;
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out np, out nm) != 0 || np == 0)
                return false;

            var paths = new DISPLAYCONFIG_PATH_INFO[np];
            var modes = new DISPLAYCONFIG_MODE_INFO[nm];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0)
                return false;

            for (int i = 0; i < np; i++)
            {
                var nameReq = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                nameReq.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                nameReq.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
                nameReq.header.adapterId = paths[i].sourceInfo.adapterId;
                nameReq.header.id = paths[i].sourceInfo.id;
                if (DisplayConfigGetDeviceInfo(ref nameReq) != 0)
                    continue;

                if (!string.IsNullOrEmpty(deviceName) &&
                    !string.Equals(nameReq.viewGdiDeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
                    continue;

                var getReq = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET();
                getReq.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE;
                getReq.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DPI_SCALE_GET));
                getReq.header.adapterId = paths[i].sourceInfo.adapterId;
                getReq.header.id = paths[i].sourceInfo.id;
                if (DisplayConfigGetDeviceInfo(ref getReq) != 0)
                    continue;

                adapterId = paths[i].sourceInfo.adapterId;
                sourceId = paths[i].sourceInfo.id;
                dpiInfo = getReq;
                return true;
            }
            return false;
        }

        private static void GetDpiInfoLocked(string deviceName, out int curDpi, out List<int> options)
        {
            curDpi = 100;
            options = new List<int> { 100, 125, 150, 175, 200 };

            LUID adapterId;
            uint sourceId;
            DISPLAYCONFIG_SOURCE_DPI_SCALE_GET dpiInfo;
            if (!FindDisplayConfigTarget(deviceName, out adapterId, out sourceId, out dpiInfo))
                return;

            int recIdx = -dpiInfo.minScaleRel;
            int minIdx = Math.Max(0, recIdx + dpiInfo.minScaleRel);
            int maxIdx = Math.Min(DpiScaleTable.Length - 1, recIdx + dpiInfo.maxScaleRel);
            int curIdx = Math.Max(minIdx, Math.Min(maxIdx, recIdx + dpiInfo.curScaleRel));

            curDpi = DpiScaleTable[curIdx];
            options.Clear();
            for (int idx = minIdx; idx <= maxIdx; idx++)
                options.Add(DpiScaleTable[idx]);
        }

        private static int SetDpiScaleLocked(string deviceName, int targetDpi)
        {
            LUID adapterId;
            uint sourceId;
            DISPLAYCONFIG_SOURCE_DPI_SCALE_GET dpiInfo;
            if (!FindDisplayConfigTarget(deviceName, out adapterId, out sourceId, out dpiInfo))
                return -1;

            int recIdx = -dpiInfo.minScaleRel;
            int minIdx = Math.Max(0, recIdx + dpiInfo.minScaleRel);
            int maxIdx = Math.Min(DpiScaleTable.Length - 1, recIdx + dpiInfo.maxScaleRel);

            int bestIdx = minIdx;
            int bestDiff = int.MaxValue;
            for (int idx = minIdx; idx <= maxIdx; idx++)
            {
                int diff = Math.Abs(DpiScaleTable[idx] - targetDpi);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestIdx = idx;
                }
            }

            int rel = bestIdx - recIdx;
            if (rel < dpiInfo.minScaleRel) rel = dpiInfo.minScaleRel;
            if (rel > dpiInfo.maxScaleRel) rel = dpiInfo.maxScaleRel;

            var setReq = new DISPLAYCONFIG_SOURCE_DPI_SCALE_SET();
            setReq.header.type = DISPLAYCONFIG_DEVICE_INFO_SET_DPI_SCALE;
            setReq.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DPI_SCALE_SET));
            setReq.header.adapterId = adapterId;
            setReq.header.id = sourceId;
            setReq.scaleRel = rel;
            return DisplayConfigSetDeviceInfo(ref setReq);
        }

        public void Dispose()
        {
            RestoreOriginal();
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public uint dmFields;
            public int dmPositionX, dmPositionY;
            public uint dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL { public uint Numerator, Denominator; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public int targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            public uint infoType;
            public uint id;
            public LUID adapterId;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 48)]
            public byte[] pad;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
        {
            public int type;
            public uint size;
            public LUID adapterId;
            public uint id;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string viewGdiDeviceName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SOURCE_DPI_SCALE_GET
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public int minScaleRel;
            public int curScaleRel;
            public int maxScaleRel;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SOURCE_DPI_SCALE_SET
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public int scaleRel;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettingsEx(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string lpszDeviceName, IntPtr lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray, ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DPI_SCALE_GET requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DPI_SCALE_SET setPacket);
    }
}
