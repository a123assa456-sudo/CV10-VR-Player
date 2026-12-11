using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CV10HubApp
{
    internal static class Program
    {
        private const string WindowTitle = "CV10 VR 启动器";
        private const string SingleInstanceMutexName = "Local\\CV10_VR_HUB_SINGLE_INSTANCE_V1";

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                NativeMethods.SetProcessDPIAware();
            }
            catch
            {
            }

            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            }
            catch
            {
            }

            bool setupEnv = false;
            bool installSysDrivers = false;
            bool uninstallDriver = false;
            bool selfTest = false;
            bool silent = false;
            bool elevated = false;
            string vrpathOverride = null;
            string steamConfigOverride = null;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (String.Equals(arg, "--setup-env", StringComparison.OrdinalIgnoreCase))
                {
                    setupEnv = true;
                }
                else if (String.Equals(arg, "--install-system-drivers", StringComparison.OrdinalIgnoreCase))
                {
                    installSysDrivers = true;
                }
                else if (String.Equals(arg, "--uninstall-driver", StringComparison.OrdinalIgnoreCase))
                {
                    uninstallDriver = true;
                }
                else if (String.Equals(arg, "--self-test", StringComparison.OrdinalIgnoreCase))
                {
                    selfTest = true;
                }
                else if (String.Equals(arg, "--silent", StringComparison.OrdinalIgnoreCase))
                {
                    silent = true;
                }
                else if (String.Equals(arg, "--elevated", StringComparison.OrdinalIgnoreCase))
                {
                    elevated = true;
                }
                else if (String.Equals(arg, "--vrpath-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    vrpathOverride = args[++i];
                }
                else if (String.Equals(arg, "--steam-config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    steamConfigOverride = args[++i];
                }
            }

            if (setupEnv)
            {
                return RunSetupEnv(silent, vrpathOverride, steamConfigOverride);
            }
            if (installSysDrivers)
            {
                return RunInstallSystemDrivers(silent, elevated);
            }
            if (uninstallDriver)
            {
                return RunUninstallDriver(silent, vrpathOverride);
            }
            if (selfTest)
            {
                return RunSelfTest();
            }

            bool createdNew;
            using (var mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    ActivateExistingWindow();
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new HubForm(WindowTitle));
                GC.KeepAlive(mutex);
                return 0;
            }
        }

        private static void ActivateExistingWindow()
        {
            try
            {
                IntPtr hwnd = NativeMethods.FindWindow(null, WindowTitle);
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.ShowWindow(hwnd, 9); // SW_RESTORE
                    NativeMethods.SetForegroundWindow(hwnd);
                }
            }
            catch
            {
            }
        }

        private static int RunSetupEnv(bool silent, string vrpathOverride, string steamConfigOverride)
        {
            try
            {
                string driverDir = AppPaths.GetHuaweiDriverDir();
                if (!Directory.Exists(driverDir))
                {
                    HubLog.Write("SetupEnv: driver directory missing: " + driverDir);
                    if (!silent)
                    {
                        MessageBox.Show("未找到华为 VR Glass 驱动目录：\n" + driverDir, WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    return 1;
                }

                SteamEnv.RegisterExternalDriver(driverDir, vrpathOverride);
                SteamEnv.CleanConflictingDriverSettings(steamConfigOverride);
                SteamEnv.DisableSteamVrFullscreenOptimizations();
                HubLog.Write("SetupEnv completed successfully.");
                return 0;
            }
            catch (Exception ex)
            {
                HubLog.Write("SetupEnv failed: " + ex);
                if (!silent)
                {
                    MessageBox.Show("环境配置失败：\n" + ex.Message, WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return 1;
            }
        }

        private static int RunInstallSystemDrivers(bool silent, bool alreadyElevated)
        {
            if (!alreadyElevated && !SystemHelper.IsAdministrator())
            {
                try
                {
                    string selfExe = Process.GetCurrentProcess().MainModule.FileName;
                    string forward = "--install-system-drivers --elevated" + (silent ? " --silent" : "");
                    var psi = new ProcessStartInfo(selfExe, forward)
                    {
                        UseShellExecute = true,
                        Verb = "runas"
                    };
                    using (Process child = Process.Start(psi))
                    {
                        if (child == null)
                        {
                            return 1;
                        }
                        child.WaitForExit();
                        return child.ExitCode;
                    }
                }
                catch (Win32Exception ex)
                {
                    HubLog.Write("InstallSystemDrivers UAC canceled/failed: " + ex.Message);
                    if (!silent && ex.NativeErrorCode != 1223)
                    {
                        MessageBox.Show("请求管理员权限失败：\n" + ex.Message, WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    return 1;
                }
            }

            var report = new List<string>();
            try
            {
                string driverDir = AppPaths.GetHuaweiDriverDir();
                if (Directory.Exists(driverDir))
                {
                    SteamEnv.RegisterExternalDriver(driverDir, null);
                    report.Add("已注册 SteamVR 驱动路径: " + driverDir);
                }
                SteamEnv.CleanConflictingDriverSettings(null);
                SteamEnv.DisableSteamVrFullscreenOptimizations();
                report.Add("已清理 SteamVR 驱动冲突配置并设置全屏优化兼容项");

                bool nvUpdated = SteamEnv.EnsureNvidiaDirectModeWhitelist();
                report.Add(nvUpdated
                    ? "已配置 NVIDIA 直连模式白名单 (1641970VRWhiteList = HWV,*;)"
                    : "未检测到 NVIDIA 驱动注册表项或白名单无需修改");

                string dpinst = Path.Combine(AppPaths.GetUsbDriverDir(), "dpinst_amd64.exe");
                if (File.Exists(dpinst))
                {
                    var psi = new ProcessStartInfo(dpinst, "/S /SE /SW")
                    {
                        WorkingDirectory = AppPaths.GetUsbDriverDir(),
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (Process proc = Process.Start(psi))
                    {
                        if (proc != null)
                        {
                            proc.WaitForExit(30000);
                            report.Add("USB 驱动安装工具执行完成 (退出码 0x" + proc.ExitCode.ToString("X") + ")");
                        }
                    }
                }
                else
                {
                    report.Add("未附带 USB 驱动安装包，已跳过");
                }

                HubLog.Write("InstallSystemDrivers: " + String.Join(" | ", report.ToArray()));
                if (!silent)
                {
                    MessageBox.Show(
                        "华为 VR Glass 驱动环境修复完成：\n\n• " + String.Join("\n• ", report.ToArray()),
                        WindowTitle,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                return 0;
            }
            catch (Exception ex)
            {
                HubLog.Write("InstallSystemDrivers failed: " + ex);
                if (!silent)
                {
                    MessageBox.Show("修复驱动环境失败：\n" + ex.Message, WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return 1;
            }
        }

        private static int RunUninstallDriver(bool silent, string vrpathOverride)
        {
            try
            {
                string driverDir = AppPaths.GetHuaweiDriverDir();
                SteamEnv.UnregisterExternalDriver(driverDir, vrpathOverride);
                HubLog.Write("UninstallDriver completed for: " + driverDir);
                return 0;
            }
            catch (Exception ex)
            {
                HubLog.Write("UninstallDriver failed: " + ex);
                if (!silent)
                {
                    MessageBox.Show("移除驱动注册失败：\n" + ex.Message, WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return 1;
            }
        }

        private static int RunSelfTest()
        {
            var lines = new List<string>();
            bool ok = true;

            lines.Add("CV10Hub Self-Test @ " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            lines.Add("BaseDir: " + AppPaths.BaseDir);

            // 1. Architecture check
            bool is64 = (IntPtr.Size == 8);
            lines.Add("[1] Process 64-bit: " + is64);
            if (!is64) ok = false;

            // 2. Required bundled files
            string[] reqFiles = new string[]
            {
                Path.Combine(AppPaths.BaseDir, "Nolo_Device.dll"),
                Path.Combine(AppPaths.BaseDir, "libzmq-mt-4_3_3.dll"),
                Path.Combine(AppPaths.BaseDir, "CV10Player.exe"),
                Path.Combine(AppPaths.GetHuaweiDriverDir(), "driver.vrdrivermanifest"),
                Path.Combine(AppPaths.GetHuaweiDriverDir(), "bin", "win64", "driver_huaweicv1pro.dll")
            };
            bool filesOk = true;
            foreach (string f in reqFiles)
            {
                bool exists = File.Exists(f);
                lines.Add("    file " + f + " -> " + (exists ? "OK" : "MISSING"));
                if (!exists) filesOk = false;
            }
            lines.Add("[2] Required runtime/driver files: " + filesOk);
            if (!filesOk) ok = false;

            // 3. Huawei VR Glass WMI & Nolo_Device.dll probe (non-destructive)
            try
            {
                bool wmi = HuaweiVrRuntime.FindHuaweiGlassViaWmi();
                bool dllDisp = HuaweiVrRuntime.SafeIsHuaweiDisplayExist();
                lines.Add("[3] Nolo_Device.dll loaded & probed: OK (WMI=" + wmi + ", IsHuaweiDisplayExist=" + dllDisp + ")");
            }
            catch (Exception ex)
            {
                lines.Add("[3] Nolo_Device.dll probe FAILED: " + ex.Message);
                ok = false;
            }

            // 4. GPU driver version
            string gpuVer = HuaweiVrRuntime.GetNvidiaDriverVersion();
            lines.Add("[4] NVIDIA driver version: " + (String.IsNullOrEmpty(gpuVer) ? "(none/non-NVIDIA)" : gpuVer));

            // 5. DriverConfigure JSON + temp MemoryMappedFile test (never touches live ALVR_DRIVER_FILEMAPPING_*)
            try
            {
                string cfgJson = HuaweiVrRuntime.BuildDriverConfigJson(gpuVer);
                byte[] bytes = Encoding.UTF8.GetBytes(cfgJson);
                string testMapName = "CV10_HUB_SELFTEST_MMF_" + Process.GetCurrentProcess().Id;
                using (MemoryMappedFile mmf = MemoryMappedFile.CreateOrOpen(testMapName, 65536))
                using (MemoryMappedViewStream view = mmf.CreateViewStream())
                {
                    byte[] lenBytes = BitConverter.GetBytes(bytes.Length);
                    view.Write(lenBytes, 0, 4);
                    view.Write(bytes, 0, bytes.Length);
                }
                lines.Add("[5] DriverConfigure JSON & MMF serialization: OK (" + bytes.Length + " bytes)");
            }
            catch (Exception ex)
            {
                lines.Add("[5] DriverConfigure serialization FAILED: " + ex.Message);
                ok = false;
            }

            // 6. Steam & SteamVR apps discovery
            string steamRoot = SteamEnv.ResolveSteamRoot();
            string steamVrDir = SteamEnv.ResolveSteamVrDir();
            List<AppEntry> apps = AppCatalog.LoadAllApps();
            var names = new List<string>();
            foreach (AppEntry app in apps)
            {
                names.Add(app.Title + " [" + app.CategoryLabel + "]");
            }
            lines.Add("[6] SteamRoot=" + (steamRoot ?? "(null)") + ", SteamVR=" + (steamVrDir ?? "(null)") + ", Apps=" + apps.Count);
            lines.Add("    Apps: " + String.Join(", ", names.ToArray()));
            if (apps.Count < 2) ok = false;

            lines.Add("OVERALL: " + (ok ? "PASS" : "FAIL"));
            string summary = String.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine;

            try
            {
                string outPath = Path.Combine(AppPaths.DataDir, "hub_selftest.txt");
                Directory.CreateDirectory(AppPaths.DataDir);
                File.WriteAllText(outPath, summary, new UTF8Encoding(false));
            }
            catch
            {
            }

            Console.Write(summary);
            return ok ? 0 : 1;
        }
    }

    internal static class AppPaths
    {
        public static readonly string BaseDir = TrimSep(AppDomain.CurrentDomain.BaseDirectory);
        public static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CV10 VR Player");
        public static readonly string ThumbCacheDir = Path.Combine(DataDir, "ThumbCache");
        public static readonly string CustomAppsPath = Path.Combine(DataDir, "custom_apps.json");

        public static string GetHuaweiDriverDir()
        {
            return Path.Combine(Path.Combine(BaseDir, "drivers"), "huaweicv1pro");
        }

        public static string GetUsbDriverDir()
        {
            return Path.Combine(Path.Combine(BaseDir, "drivers"), "usb_driver");
        }

        public static string TrimSep(string path)
        {
            return String.IsNullOrEmpty(path) ? path : path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public static string SafeNormalize(string path)
        {
            if (String.IsNullOrEmpty(path)) return "";
            string trimmed = path.Trim().Trim('"');
            try
            {
                return TrimSep(Path.GetFullPath(trimmed));
            }
            catch
            {
                return TrimSep(trimmed.Replace('/', Path.DirectorySeparatorChar));
            }
        }
    }

    internal static class HubLog
    {
        private static readonly object Sync = new object();
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public static string LogFilePath
        {
            get { return Path.Combine(AppPaths.DataDir, "cv10_hub.log"); }
        }

        public static void Write(string message)
        {
            try
            {
                lock (Sync)
                {
                    if (!Directory.Exists(AppPaths.DataDir))
                    {
                        Directory.CreateDirectory(AppPaths.DataDir);
                    }
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine;
                    File.AppendAllText(LogFilePath, line, Utf8NoBom);
                }
            }
            catch
            {
            }
        }
    }

    internal static class SystemHelper
    {
        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsProcessRunning(string processName)
        {
            Process[] procs = null;
            try
            {
                procs = Process.GetProcessesByName(processName);
                return procs != null && procs.Length > 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (procs != null)
                {
                    for (int i = 0; i < procs.Length; i++) procs[i].Dispose();
                }
            }
        }

        public static void KillProcesses(params string[] processNames)
        {
            foreach (string name in processNames)
            {
                Process[] procs = null;
                try
                {
                    procs = Process.GetProcessesByName(name);
                    foreach (Process proc in procs)
                    {
                        try
                        {
                            if (!proc.HasExited)
                            {
                                proc.Kill();
                                proc.WaitForExit(3000);
                            }
                        }
                        catch (Exception ex)
                        {
                            HubLog.Write("KillProcess(" + name + ") error: " + ex.Message);
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    if (procs != null)
                    {
                        for (int i = 0; i < procs.Length; i++) procs[i].Dispose();
                    }
                }
            }
        }
    }

    internal static class NativeMethods
    {
        public const uint SDC_TOPOLOGY_EXTEND = 0x00000004;
        public const uint SDC_APPLY = 0x00000080;

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern int SetDisplayConfig(
            uint numPathArrayElements,
            IntPtr pathArray,
            uint numModeInfoArrayElements,
            IntPtr modeInfoArray,
            uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        // Nolo_Device.dll (x64)
        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        public static extern void OpenNoloDevice();

        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        public static extern void CloseNoloDevice();

        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        public static extern void EnableUsbDataMode();

        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        public static extern void EnableZMQData();

        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        public static extern void DisableZMQData();

        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool IsHuaweiDisplayExist();

        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        public static extern void CheckAndResetHwSolution();

        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool SetNvidiaVSynv([MarshalAs(UnmanagedType.I1)] bool bEnable);

        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        public static extern void SetHeadOriginPosition(double x, double y, double z);

        [DllImport("Nolo_Device.dll", CallingConvention = CallingConvention.Winapi)]
        public static extern void SetConfig_Bool([MarshalAs(UnmanagedType.LPStr)] string key, [MarshalAs(UnmanagedType.I1)] bool value);
    }

    internal static class JsonHelper
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public static Dictionary<string, object> ReadDict(string path)
        {
            if (!File.Exists(path)) return null;
            string text = File.ReadAllText(path, Utf8NoBom);
            if (String.IsNullOrWhiteSpace(text)) return null;
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return ser.Deserialize<Dictionary<string, object>>(text);
        }

        public static string Serialize(object data)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return ser.Serialize(data);
        }

        public static void WriteFormatted(string path, object data)
        {
            string dir = Path.GetDirectoryName(path);
            if (!String.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string formatted = FormatJson(Serialize(data));
            File.WriteAllText(path, formatted + Environment.NewLine, Utf8NoBom);
        }

        private static string FormatJson(string json)
        {
            var sb = new StringBuilder(json.Length * 2);
            bool inQuotes = false;
            bool escaped = false;
            int indent = 0;

            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (escaped)
                {
                    sb.Append(ch);
                    escaped = false;
                    continue;
                }
                if (ch == '\\' && inQuotes)
                {
                    sb.Append(ch);
                    escaped = true;
                    continue;
                }
                if (ch == '"')
                {
                    sb.Append(ch);
                    inQuotes = !inQuotes;
                    continue;
                }
                if (inQuotes)
                {
                    sb.Append(ch);
                    continue;
                }

                switch (ch)
                {
                    case '{':
                    case '[':
                        sb.Append(ch);
                        int next = NextNonWhitespace(json, i + 1);
                        if (next >= 0 && ((ch == '{' && json[next] == '}') || (ch == '[' && json[next] == ']')))
                        {
                            sb.Append(json[next]);
                            i = next;
                        }
                        else
                        {
                            indent++;
                            sb.AppendLine();
                            AppendIndent(sb, indent);
                        }
                        break;
                    case '}':
                    case ']':
                        indent = Math.Max(0, indent - 1);
                        sb.AppendLine();
                        AppendIndent(sb, indent);
                        sb.Append(ch);
                        break;
                    case ',':
                        sb.Append(',');
                        sb.AppendLine();
                        AppendIndent(sb, indent);
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!Char.IsWhiteSpace(ch)) sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        private static int NextNonWhitespace(string text, int index)
        {
            while (index < text.Length && Char.IsWhiteSpace(text[index])) index++;
            return index < text.Length ? index : -1;
        }

        private static void AppendIndent(StringBuilder sb, int indent)
        {
            for (int i = 0; i < indent; i++) sb.Append("  ");
        }
    }

    internal static class SteamEnv
    {
        public static string DefaultVrPathFile
        {
            get
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(Path.Combine(localAppData, "openvr"), "openvrpaths.vrpath");
            }
        }

        public static string ResolveSteamRoot()
        {
            // 1. HKCR\steam\Shell\Open\Command
            try
            {
                using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(@"steam\Shell\Open\Command", false))
                {
                    if (key != null)
                    {
                        string command = key.GetValue("") as string;
                        if (!String.IsNullOrEmpty(command))
                        {
                            string[] parts = command.Split('"');
                            for (int i = 0; i < parts.Length; i++)
                            {
                                string part = parts[i].Trim();
                                int idx = part.IndexOf("steam.exe", StringComparison.OrdinalIgnoreCase);
                                if (idx >= 0)
                                {
                                    string root = Path.GetDirectoryName(part.Substring(0, idx + "steam.exe".Length).Trim());
                                    if (!String.IsNullOrEmpty(root) && Directory.Exists(root)) return AppPaths.TrimSep(root);
                                }
                            }
                            int rawExe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                            if (rawExe > 0)
                            {
                                string root = Path.GetDirectoryName(command.Substring(0, rawExe + 4).Trim().Trim('"'));
                                if (!String.IsNullOrEmpty(root) && Directory.Exists(root)) return AppPaths.TrimSep(root);
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            // 2. HKCU\Software\Valve\Steam -> SteamPath
            string hkcu = ReadRegPath(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath");
            if (!String.IsNullOrEmpty(hkcu)) return hkcu;

            // 3. HKLM 32/64
            string wow = ReadRegPath(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath");
            if (!String.IsNullOrEmpty(wow)) return wow;

            return ReadRegPath(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath");
        }

        public static string ResolveSteamConfigDir(string overrideDir)
        {
            if (!String.IsNullOrEmpty(overrideDir)) return AppPaths.SafeNormalize(overrideDir);

            string steamRoot = ResolveSteamRoot();
            if (!String.IsNullOrEmpty(steamRoot))
            {
                string cfg = Path.Combine(steamRoot, "config");
                if (Directory.Exists(cfg)) return cfg;
            }

            try
            {
                var vr = JsonHelper.ReadDict(DefaultVrPathFile);
                var configs = (vr != null && vr.ContainsKey("config")) ? vr["config"] as IEnumerable : null;
                if (configs != null)
                {
                    foreach (object item in configs)
                    {
                        string dir = item as string;
                        if (!String.IsNullOrEmpty(dir) && Directory.Exists(dir)) return AppPaths.TrimSep(dir);
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        public static string ResolveSteamVrDir()
        {
            try
            {
                var vr = JsonHelper.ReadDict(DefaultVrPathFile);
                var runtimes = (vr != null && vr.ContainsKey("runtime")) ? vr["runtime"] as IEnumerable : null;
                if (runtimes != null)
                {
                    foreach (object item in runtimes)
                    {
                        string dir = AppPaths.SafeNormalize(item as string);
                        if (!String.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
                    }
                }
            }
            catch
            {
            }

            string steamRoot = ResolveSteamRoot();
            if (!String.IsNullOrEmpty(steamRoot))
            {
                string candidate = Path.Combine(Path.Combine(Path.Combine(steamRoot, "steamapps"), "common"), "SteamVR");
                if (Directory.Exists(candidate)) return candidate;
            }
            return null;
        }

        public static bool IsDriverRegistered(string driverDir, string vrpathOverride)
        {
            string vrpath = String.IsNullOrEmpty(vrpathOverride) ? DefaultVrPathFile : vrpathOverride;
            try
            {
                var parsed = JsonHelper.ReadDict(vrpath);
                if (parsed == null || !parsed.ContainsKey("external_drivers")) return false;
                var drivers = parsed["external_drivers"] as IEnumerable;
                if (drivers == null) return false;
                string expected = AppPaths.SafeNormalize(driverDir);
                foreach (object item in drivers)
                {
                    string norm = AppPaths.SafeNormalize(item as string);
                    if (String.Equals(norm, expected, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch
            {
            }
            return false;
        }

        public static void RegisterExternalDriver(string driverDir, string vrpathOverride)
        {
            string vrpath = String.IsNullOrEmpty(vrpathOverride) ? DefaultVrPathFile : vrpathOverride;
            Dictionary<string, object> data = null;
            if (File.Exists(vrpath))
            {
                try
                {
                    data = JsonHelper.ReadDict(vrpath);
                }
                catch
                {
                    data = null;
                }
            }
            if (data == null)
            {
                data = new Dictionary<string, object>
                {
                    { "jsonid", "vrpathreg" },
                    { "version", 1 }
                };
            }

            string normalizedTarget = AppPaths.SafeNormalize(driverDir);
            string targetWithSlash = normalizedTarget + "\\";

            var updated = new List<object>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var existing = data.ContainsKey("external_drivers") ? data["external_drivers"] as IEnumerable : null;
            if (existing != null)
            {
                foreach (object item in existing)
                {
                    string raw = item as string;
                    if (String.IsNullOrEmpty(raw)) continue;
                    string norm = AppPaths.SafeNormalize(raw);
                    if (IsStaleNoloOrHuaweiDriverPath(norm) && !String.Equals(norm, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (String.Equals(norm, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (seen.Add(norm))
                    {
                        updated.Add(raw);
                    }
                }
            }

            updated.Add(targetWithSlash);
            data["external_drivers"] = updated;
            JsonHelper.WriteFormatted(vrpath, data);
        }

        public static void UnregisterExternalDriver(string driverDir, string vrpathOverride)
        {
            string vrpath = String.IsNullOrEmpty(vrpathOverride) ? DefaultVrPathFile : vrpathOverride;
            if (!File.Exists(vrpath)) return;

            var data = JsonHelper.ReadDict(vrpath);
            if (data == null || !data.ContainsKey("external_drivers")) return;
            var existing = data["external_drivers"] as IEnumerable;
            if (existing == null) return;

            string normalizedTarget = AppPaths.SafeNormalize(driverDir);
            var updated = new List<object>();
            bool changed = false;
            foreach (object item in existing)
            {
                string raw = item as string;
                if (String.IsNullOrEmpty(raw)) continue;
                string norm = AppPaths.SafeNormalize(raw);
                if (String.Equals(norm, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    changed = true;
                    continue;
                }
                updated.Add(raw);
            }

            if (changed)
            {
                data["external_drivers"] = updated;
                JsonHelper.WriteFormatted(vrpath, data);
            }
        }

        private static bool IsStaleNoloOrHuaweiDriverPath(string normPath)
        {
            if (String.IsNullOrEmpty(normPath)) return false;
            return normPath.IndexOf("\\NoloAllDrivers", StringComparison.OrdinalIgnoreCase) >= 0
                || normPath.EndsWith("\\drivers\\huaweicv1pro", StringComparison.OrdinalIgnoreCase);
        }

        public static void CleanConflictingDriverSettings(string steamConfigOverride)
        {
            string cfgDir = ResolveSteamConfigDir(steamConfigOverride);
            if (String.IsNullOrEmpty(cfgDir)) return;

            string vrSettingsPath = Path.Combine(cfgDir, "steamvr.vrsettings");
            if (!File.Exists(vrSettingsPath)) return;

            try
            {
                var root = JsonHelper.ReadDict(vrSettingsPath);
                if (root == null) return;

                string[] keys = new string[]
                {
                    "driver_nolo_vr",
                    "driver_huaweicv1pro",
                    "driver_huaweinolo",
                    "driver_psvrnolo",
                    "driver_nolo"
                };

                bool changed = false;
                foreach (string k in keys)
                {
                    if (root.ContainsKey(k))
                    {
                        root.Remove(k);
                        changed = true;
                    }
                }

                var steamvrSection = root.ContainsKey("steamvr") ? root["steamvr"] as IDictionary : null;
                if (steamvrSection != null && steamvrSection.Contains("enableSafeMode"))
                {
                    steamvrSection.Remove("enableSafeMode");
                    changed = true;
                }

                if (changed)
                {
                    JsonHelper.WriteFormatted(vrSettingsPath, root);
                    HubLog.Write("Cleaned conflicting driver keys in steamvr.vrsettings");
                }
            }
            catch (Exception ex)
            {
                HubLog.Write("CleanConflictingDriverSettings warning: " + ex.Message);
            }
        }

        public static void DisableSteamVrFullscreenOptimizations()
        {
            string steamVrDir = ResolveSteamVrDir();
            if (String.IsNullOrEmpty(steamVrDir)) return;

            string binDir = Path.Combine(Path.Combine(steamVrDir, "bin"), "win64");
            string[] exes = new string[]
            {
                Path.Combine(binDir, "vrcompositor.exe"),
                Path.Combine(binDir, "vrmonitor.exe")
            };

            try
            {
                using (RegistryKey layers = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers"))
                {
                    if (layers == null) return;
                    foreach (string exe in exes)
                    {
                        if (!File.Exists(exe)) continue;
                        string cur = layers.GetValue(exe) as string;
                        if (String.IsNullOrEmpty(cur) || cur.IndexOf("DISABLEDXMAXIMIZEDWINDOWEDMODE", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            layers.SetValue(exe, "~ DISABLEDXMAXIMIZEDWINDOWEDMODE", RegistryValueKind.String);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                HubLog.Write("DisableSteamVrFullscreenOptimizations warning: " + ex.Message);
            }
        }

        public static bool EnsureNvidiaDirectModeWhitelist()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\nvlddmkm", true))
                {
                    if (key == null) return false;
                    string cur = key.GetValue("1641970VRWhiteList") as string;
                    if (String.Equals(cur, "HWV,*;", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                    key.SetValue("1641970VRWhiteList", "HWV,*;", RegistryValueKind.String);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string ReadRegPath(RegistryHive hive, RegistryView view, string subKey, string valueName)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (var key = baseKey.OpenSubKey(subKey))
                {
                    string val = key == null ? null : key.GetValue(valueName) as string;
                    if (String.IsNullOrEmpty(val)) return null;
                    string clean = AppPaths.TrimSep(val.Replace('/', Path.DirectorySeparatorChar));
                    return Directory.Exists(clean) ? clean : null;
                }
            }
            catch
            {
                return null;
            }
        }
    }

    internal static class HuaweiVrRuntime
    {
        private const string DriverMappingName = "ALVR_DRIVER_FILEMAPPING_0B124897-7730-4B84-AA32-088E9B92851F";
        private static MemoryMappedFile _sharedMemory;
        private static bool _noloDeviceOpened;

        public static bool FindHuaweiGlassViaWmi()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT PNPDeviceID, Name FROM Win32_PnPEntity"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    bool hasDisplay = false;
                    bool hasHuawei = false;
                    foreach (ManagementObject obj in results)
                    {
                        object pnpObj = obj["PNPDeviceID"];
                        if (pnpObj != null)
                        {
                            string pnp = pnpObj.ToString();
                            if (pnp.IndexOf("DISPLAY", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                (pnp.IndexOf("HW@1111", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 pnp.IndexOf("HWV0003", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                hasDisplay = true;
                            }
                        }

                        object nameObj = obj["Name"];
                        if (nameObj != null)
                        {
                            string clean = nameObj.ToString().ToLowerInvariant().Replace(" ", "");
                            if (clean.Contains("huawei"))
                            {
                                hasHuawei = true;
                            }
                            if (clean.Contains("huaweiglasscv10"))
                            {
                                hasDisplay = true;
                            }
                        }

                        if (hasDisplay && hasHuawei)
                        {
                            return true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                HubLog.Write("FindHuaweiGlassViaWmi error: " + ex.Message);
            }
            return false;
        }

        public static bool SafeIsHuaweiDisplayExist()
        {
            try
            {
                return NativeMethods.IsHuaweiDisplayExist();
            }
            catch (Exception ex)
            {
                HubLog.Write("IsHuaweiDisplayExist error: " + ex.Message);
                return false;
            }
        }

        public static bool DetectHuaweiGlass()
        {
            return FindHuaweiGlassViaWmi() || SafeIsHuaweiDisplayExist();
        }

        public static void PrepareDisplayOnDetect()
        {
            try
            {
                NativeMethods.CheckAndResetHwSolution();
                bool vsync = NativeMethods.SetNvidiaVSynv(true);
                HubLog.Write("PrepareDisplayOnDetect: CheckAndResetHwSolution + SetNvidiaVSynv(true) -> " + vsync);
            }
            catch (Exception ex)
            {
                HubLog.Write("PrepareDisplayOnDetect error: " + ex.Message);
            }
        }

        public static string GetNvidiaDriverVersion()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        string name = obj["Name"] == null ? "" : obj["Name"].ToString();
                        if (name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string raw = obj["DriverVersion"] == null ? "" : obj["DriverVersion"].ToString();
                        string digits = "";
                        for (int i = 0; i < raw.Length; i++)
                        {
                            if (Char.IsDigit(raw[i])) digits += raw[i];
                        }
                        if (digits.Length >= 5)
                        {
                            string tail = digits.Substring(digits.Length - 5);
                            return tail.Substring(0, 3) + "." + tail.Substring(3, 2);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                HubLog.Write("GetNvidiaDriverVersion error: " + ex.Message);
            }
            return "";
        }

        public static string BuildDriverConfigJson(string nvidiaVer)
        {
            bool lowVersion = !String.IsNullOrEmpty(nvidiaVer) && String.CompareOrdinal(nvidiaVer, "471.96") < 0;
            string debugDir = AppPaths.DataDir + "\\";

            var cfg = new Dictionary<string, object>
            {
                { "serialNumber", "NOLOVR-001" },
                { "modelNumber", "NOLOVR driver server" },
                { "adapterIndex", 0 },
                { "IPD", 0.064 },
                { "secondsFromVsyncToPhotons", 0.005 },
                { "displayFrequency", 72 },
                { "listenPort", 9944 },
                { "listenHost", "0.0.0.0" },
                { "sendingTimeslotUs", 500 },
                { "limitTimeslotPackets", 0 },
                { "controlListenPort", 9944 },
                { "controlListenHost", "127.0.0.1" },
                { "useKeyedMutex", true },
                { "nvencOptions", "-codec h264 -preset ll_hq -rc cbr_ll_hq -fps 60 -bitrate 30M -maxbitrate 30M" },
                { "renderWidth", 0 },
                { "renderHeight", 0 },
                { "enableSound", true },
                { "soundDevice", "" },
                { "debugOutputDir", debugDir },
                { "debugLog", false },
                { "debugFrameIndex", false },
                { "debugFrameOutput", false },
                { "debugCaptureOutput", false },
                { "clientRecvBufferSize", 300000 },
                { "WifiRemoteDevType", 0 },
                { "Language", "zh_CN" },
                { "Channel", "" },
                { "FovUp", 45 },
                { "FovDown", 45 },
                { "FovLeft", 45 },
                { "FovRight", 45 },
                { "codec", 1 },
                { "encodeFPS", 72 },
                { "encodeBitrateInMBits", 30 },
                { "frameQueueSize", 1 },
                { "enableController", false },
                { "controllerTriggerMode", 0 },
                { "controllerTrackpadClickMode", 0 },
                { "controllerTrackpadTouchMode", 0 },
                { "controllerBackMode", 0 },
                { "controllerRecenterButton", 0 },
                { "useTrackingReference", false },
                { "enableOffsetPos", false },
                { "offsetPosX", 0 },
                { "offsetPosY", 0 },
                { "offsetPosZ", 0 },
                { "trackingFrameOffset", 0 },
                { "controllerTrackingSystemName", "NOLO Remote Controller" },
                { "controllerManufacturerName", "NOLO" },
                { "controllerModelNumber", "NOLO Remote Controller" },
                { "controllerRenderModelName", "vr_controller_cv1" },
                { "controllerSerialNumber", "NOLO Remote Controller" },
                { "netDelay", 0 },
                { "netBandwidth", 0 },
                { "numberChannel", 2 },
                { "supportGpuEncoder", true },
                { "LastConnectedDeviceChannel", 0 },
                { "lowVersionDriver", lowVersion }
            };
            return JsonHelper.Serialize(cfg);
        }

        public static void WriteDriverConfigToMemory()
        {
            if (_sharedMemory == null)
            {
                _sharedMemory = MemoryMappedFile.CreateOrOpen(DriverMappingName, 4194304);
            }
            string json = BuildDriverConfigJson(GetNvidiaDriverVersion());
            byte[] payload = Encoding.UTF8.GetBytes(json);
            byte[] lengthBytes = BitConverter.GetBytes(payload.Length);
            using (MemoryMappedViewStream view = _sharedMemory.CreateViewStream())
            {
                view.Write(lengthBytes, 0, 4);
                view.Write(payload, 0, payload.Length);
            }
            HubLog.Write("WriteDriverConfigToMemory success (" + payload.Length + " bytes)");
        }

        public static bool ConnectSteamVr(out string errorMessage)
        {
            errorMessage = null;
            string steamRoot = SteamEnv.ResolveSteamRoot();
            string steamVrDir = SteamEnv.ResolveSteamVrDir();
            if (String.IsNullOrEmpty(steamRoot) || String.IsNullOrEmpty(steamVrDir))
            {
                errorMessage = "未检测到 Steam 或 SteamVR 安装目录，请先在 Steam 中安装 SteamVR。";
                return false;
            }

            string driverDir = AppPaths.GetHuaweiDriverDir();
            if (!Directory.Exists(driverDir))
            {
                errorMessage = "缺少华为 VR Glass 驱动文件：\n" + driverDir;
                return false;
            }

            // 0. Clean up leftover crashed/stale SteamVR processes before launching
            if (!SystemHelper.IsProcessRunning("vrserver"))
            {
                SystemHelper.KillProcesses("vrmonitor", "vrstartup", "vrcompositor", "vrdashboard", "VRGlassCompositor", "virtual_display");
                Thread.Sleep(300);
            }

            // 1. Register huaweicv1pro driver & clean conflicts
            SteamEnv.RegisterExternalDriver(driverDir, null);
            SteamEnv.CleanConflictingDriverSettings(null);

            // 2. Write DriverConfigure shared memory for driver_huaweicv1pro.dll
            WriteDriverConfigToMemory();

            // 3. Initialize Nolo_Device.dll USB + ZMQ IMU stream
            try
            {
                if (!_noloDeviceOpened)
                {
                    NativeMethods.OpenNoloDevice();
                    _noloDeviceOpened = true;
                    HubLog.Write("OpenNoloDevice() called");
                }
                NativeMethods.EnableUsbDataMode();
                NativeMethods.EnableZMQData();
                NativeMethods.SetHeadOriginPosition(1000.0, 1000.0, 1000.0);
                NativeMethods.SetConfig_Bool("bLogPackLost", true);
            }
            catch (Exception ex)
            {
                errorMessage = "初始化华为 VR Glass 数据通道失败：\n" + ex.Message;
                HubLog.Write("ConnectSteamVr Nolo_Device error: " + ex);
                return false;
            }

            // 4. Switch Windows display topology to Extend (required by VR Glass direct/extended output)
            try
            {
                int rc = NativeMethods.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, NativeMethods.SDC_TOPOLOGY_EXTEND | NativeMethods.SDC_APPLY);
                HubLog.Write("SetDisplayConfig(EXTEND) -> " + rc);
            }
            catch (Exception ex)
            {
                HubLog.Write("SetDisplayConfig warning: " + ex.Message);
            }

            // 5. Disable fullscreen optimizations for SteamVR executables
            SteamEnv.DisableSteamVrFullscreenOptimizations();

            // 6. Launch SteamVR
            try
            {
                Process.Start(new ProcessStartInfo("steam://rungameid/250820") { UseShellExecute = true });
                HubLog.Write("Launched SteamVR via steam://rungameid/250820");
                return true;
            }
            catch (Exception ex)
            {
                string vrMonitor = Path.Combine(Path.Combine(Path.Combine(steamVrDir, "bin"), "win64"), "vrmonitor.exe");
                if (File.Exists(vrMonitor))
                {
                    Process.Start(new ProcessStartInfo(vrMonitor) { UseShellExecute = true });
                    HubLog.Write("Launched SteamVR fallback vrmonitor.exe");
                    return true;
                }
                errorMessage = "启动 SteamVR 失败：\n" + ex.Message;
                return false;
            }
        }

        public static void DisconnectSteamVr()
        {
            try
            {
                if (_noloDeviceOpened)
                {
                    NativeMethods.SetConfig_Bool("bLogPackLost", false);
                }
            }
            catch
            {
            }

            SystemHelper.KillProcesses("vrcompositor", "vrmonitor", "vrserver", "vrdashboard", "VRGlassCompositor", "virtual_display");
            HubLog.Write("DisconnectSteamVr finished");
        }

        public static void ShutdownRuntime()
        {
            try
            {
                if (_noloDeviceOpened)
                {
                    NativeMethods.DisableZMQData();
                    NativeMethods.CloseNoloDevice();
                    _noloDeviceOpened = false;
                    HubLog.Write("CloseNoloDevice() called");
                }
            }
            catch (Exception ex)
            {
                HubLog.Write("ShutdownRuntime Nolo_Device error: " + ex.Message);
            }

            if (_sharedMemory != null)
            {
                try
                {
                    _sharedMemory.Dispose();
                }
                catch
                {
                }
                _sharedMemory = null;
            }
        }
    }

    internal enum AppKind
    {
        BuiltinPlayer,
        BuiltinSteamVr,
        SteamApp,
        CustomApp
    }

    internal sealed class AppEntry
    {
        public string Key;
        public string Title;
        public string Subtitle;
        public string CategoryLabel;
        public AppKind Kind;
        public string LaunchType; // "binary" or "url"
        public string BinaryPath;
        public string WorkingDirectory;
        public string Arguments;
        public string LaunchUrl;
        public string ImagePathOrUrl;
        public string CacheId;
        public Image Thumbnail;
    }

    internal static class AppCatalog
    {
        public static List<AppEntry> LoadAllApps()
        {
            var list = new List<AppEntry>();

            // 1. Default Built-in Apps (Always first)
            string playerExe = Path.Combine(AppPaths.BaseDir, "CV10Player.exe");
            string playerIcon = Path.Combine(AppPaths.BaseDir, "icon.png");
            list.Add(new AppEntry
            {
                Key = "builtin.cv10player",
                Title = "CV10 VR Player",
                Subtitle = "本地 2D/3D/VR 影片 · 虚拟超级屏",
                CategoryLabel = "默认应用",
                Kind = AppKind.BuiltinPlayer,
                LaunchType = "binary",
                BinaryPath = playerExe,
                WorkingDirectory = AppPaths.BaseDir,
                Arguments = "",
                ImagePathOrUrl = File.Exists(playerIcon) ? playerIcon : null,
                CacheId = "builtin_cv10player"
            });

            list.Add(new AppEntry
            {
                Key = "steam.app.250820",
                Title = "SteamVR",
                Subtitle = "SteamVR 主界面与设置",
                CategoryLabel = "默认应用",
                Kind = AppKind.BuiltinSteamVr,
                LaunchType = "url",
                LaunchUrl = "steam://launch/250820/VR",
                ImagePathOrUrl = "https://shared.steamstatic.com/store_item_assets/steam/apps/250820/library_header.jpg",
                CacheId = "250820"
            });

            // 2. Steam VR apps from <steam>\config\steamapps.vrmanifest
            LoadSteamApps(list);

            // 3. Custom local apps
            LoadCustomApps(list);

            return list;
        }

        private static void LoadSteamApps(List<AppEntry> target)
        {
            string cfgDir = SteamEnv.ResolveSteamConfigDir(null);
            if (String.IsNullOrEmpty(cfgDir)) return;

            string manifestPath = Path.Combine(cfgDir, "steamapps.vrmanifest");
            if (!File.Exists(manifestPath)) return;

            try
            {
                var root = JsonHelper.ReadDict(manifestPath);
                var apps = (root != null && root.ContainsKey("applications")) ? root["applications"] as IEnumerable : null;
                if (apps == null) return;

                var steamEntries = new List<AppEntry>();
                foreach (object item in apps)
                {
                    var dict = item as IDictionary;
                    if (dict == null) continue;

                    string key = dict.Contains("app_key") ? dict["app_key"] as string : null;
                    if (String.IsNullOrEmpty(key)) continue;

                    // Skip built-in duplicates and NOLO cinema entries
                    if (String.Equals(key, "local.cv10.vrplayer", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(key, "steam.app.250820", StringComparison.OrdinalIgnoreCase) ||
                        key.IndexOf("nolovideo", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    string name = ExtractAppName(dict);
                    if (String.IsNullOrEmpty(name)) continue;
                    if (name.IndexOf("NOLO影院", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("NOLO Cinema", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    string launchType = dict.Contains("launch_type") ? (dict["launch_type"] as string ?? "").Trim() : "";
                    string url = dict.Contains("url") ? dict["url"] as string : null;
                    string bin = dict.Contains("binary_path_windows") ? dict["binary_path_windows"] as string : null;
                    string workDir = dict.Contains("working_directory") ? dict["working_directory"] as string : null;
                    string args = dict.Contains("arguments") ? dict["arguments"] as string : "";
                    string img = dict.Contains("image_path") ? dict["image_path"] as string : null;

                    if (String.Equals(launchType, "url", StringComparison.OrdinalIgnoreCase) && String.IsNullOrEmpty(url))
                    {
                        continue;
                    }
                    if (String.Equals(launchType, "binary", StringComparison.OrdinalIgnoreCase) && String.IsNullOrEmpty(bin))
                    {
                        continue;
                    }

                    string cacheId = key.Replace("steam.app.", "").Replace("steam.overlay.", "").Replace(".", "_");
                    if (String.IsNullOrEmpty(img) && key.StartsWith("steam.app.", StringComparison.OrdinalIgnoreCase))
                    {
                        string appId = key.Substring("steam.app.".Length);
                        img = "https://shared.steamstatic.com/store_item_assets/steam/apps/" + appId + "/library_header.jpg";
                    }

                    steamEntries.Add(new AppEntry
                    {
                        Key = key,
                        Title = name,
                        Subtitle = "Steam VR 应用",
                        CategoryLabel = "Steam 应用",
                        Kind = AppKind.SteamApp,
                        LaunchType = String.IsNullOrEmpty(launchType) ? (!String.IsNullOrEmpty(url) ? "url" : "binary") : launchType,
                        BinaryPath = bin,
                        WorkingDirectory = workDir,
                        Arguments = args,
                        LaunchUrl = url,
                        ImagePathOrUrl = img,
                        CacheId = cacheId
                    });
                }

                steamEntries.Sort(delegate(AppEntry a, AppEntry b)
                {
                    return String.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase);
                });
                target.AddRange(steamEntries);
            }
            catch (Exception ex)
            {
                HubLog.Write("LoadSteamApps error: " + ex.Message);
            }
        }

        private static string ExtractAppName(IDictionary dict)
        {
            if (!dict.Contains("strings")) return null;
            var strings = dict["strings"] as IDictionary;
            if (strings == null) return null;

            foreach (string lang in new string[] { "zh_cn", "en_us" })
            {
                if (strings.Contains(lang))
                {
                    var langDict = strings[lang] as IDictionary;
                    if (langDict != null && langDict.Contains("name"))
                    {
                        string name = langDict["name"] as string;
                        if (!String.IsNullOrWhiteSpace(name)) return name.Trim();
                    }
                }
            }
            return null;
        }

        private static void LoadCustomApps(List<AppEntry> target)
        {
            if (!File.Exists(AppPaths.CustomAppsPath)) return;
            try
            {
                var root = JsonHelper.ReadDict(AppPaths.CustomAppsPath);
                var apps = (root != null && root.ContainsKey("apps")) ? root["apps"] as IEnumerable : null;
                if (apps == null) return;

                foreach (object item in apps)
                {
                    var dict = item as IDictionary;
                    if (dict == null) continue;
                    string bin = dict.Contains("path") ? dict["path"] as string : null;
                    string name = dict.Contains("name") ? dict["name"] as string : null;
                    if (String.IsNullOrEmpty(bin)) continue;
                    if (String.IsNullOrEmpty(name)) name = Path.GetFileNameWithoutExtension(bin);

                    target.Add(new AppEntry
                    {
                        Key = "custom." + bin.ToLowerInvariant(),
                        Title = name,
                        Subtitle = File.Exists(bin) ? "本地应用" : "路径不存在",
                        CategoryLabel = "本地应用",
                        Kind = AppKind.CustomApp,
                        LaunchType = "binary",
                        BinaryPath = bin,
                        WorkingDirectory = Path.GetDirectoryName(bin),
                        Arguments = "",
                        ImagePathOrUrl = bin,
                        CacheId = "custom_" + Math.Abs(bin.ToLowerInvariant().GetHashCode())
                    });
                }
            }
            catch (Exception ex)
            {
                HubLog.Write("LoadCustomApps error: " + ex.Message);
            }
        }

        public static void AddCustomApp(string exePath)
        {
            var list = ReadCustomAppList();
            foreach (var item in list)
            {
                string existing = item.ContainsKey("path") ? item["path"] as string : null;
                if (String.Equals(AppPaths.SafeNormalize(existing), AppPaths.SafeNormalize(exePath), StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            list.Add(new Dictionary<string, object>
            {
                { "name", Path.GetFileNameWithoutExtension(exePath) },
                { "path", exePath }
            });
            JsonHelper.WriteFormatted(AppPaths.CustomAppsPath, new Dictionary<string, object> { { "apps", list } });
        }

        public static void RemoveCustomApp(string exePath)
        {
            var list = ReadCustomAppList();
            var filtered = new List<Dictionary<string, object>>();
            string normTarget = AppPaths.SafeNormalize(exePath);
            foreach (var item in list)
            {
                string existing = item.ContainsKey("path") ? item["path"] as string : null;
                if (!String.Equals(AppPaths.SafeNormalize(existing), normTarget, StringComparison.OrdinalIgnoreCase))
                {
                    filtered.Add(item);
                }
            }
            JsonHelper.WriteFormatted(AppPaths.CustomAppsPath, new Dictionary<string, object> { { "apps", filtered } });
        }

        private static List<Dictionary<string, object>> ReadCustomAppList()
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                var root = JsonHelper.ReadDict(AppPaths.CustomAppsPath);
                var apps = (root != null && root.ContainsKey("apps")) ? root["apps"] as IEnumerable : null;
                if (apps != null)
                {
                    foreach (object item in apps)
                    {
                        var dict = item as IDictionary;
                        if (dict == null) continue;
                        result.Add(new Dictionary<string, object>
                        {
                            { "name", dict.Contains("name") ? dict["name"] as string : "" },
                            { "path", dict.Contains("path") ? dict["path"] as string : "" }
                        });
                    }
                }
            }
            catch
            {
            }
            return result;
        }

        public static Image LoadThumbnail(AppEntry entry)
        {
            // 1. Local image or exe icon
            if (!String.IsNullOrEmpty(entry.ImagePathOrUrl) && !entry.ImagePathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(entry.ImagePathOrUrl))
                {
                    try
                    {
                        if (entry.ImagePathOrUrl.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            using (Icon ico = Icon.ExtractAssociatedIcon(entry.ImagePathOrUrl))
                            {
                                if (ico != null) return ico.ToBitmap();
                            }
                        }
                        else
                        {
                            using (var fs = new FileStream(entry.ImagePathOrUrl, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            using (Image img = Image.FromStream(fs))
                            {
                                return new Bitmap(img);
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }

            // 2. Local ThumbCache or legacy NOLO_HOME GameImg cache
            try
            {
                if (!Directory.Exists(AppPaths.ThumbCacheDir))
                {
                    Directory.CreateDirectory(AppPaths.ThumbCacheDir);
                }
                string cacheFile = Path.Combine(AppPaths.ThumbCacheDir, entry.CacheId + ".jpg");
                if (File.Exists(cacheFile))
                {
                    using (var fs = new FileStream(cacheFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (Image img = Image.FromStream(fs))
                    {
                        return new Bitmap(img);
                    }
                }

                string noloImg = Path.Combine(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOLO_HOME\\GameImg"),
                    entry.CacheId + ".jpg");
                if (File.Exists(noloImg))
                {
                    using (var fs = new FileStream(noloImg, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (Image img = Image.FromStream(fs))
                    {
                        return new Bitmap(img);
                    }
                }

                // 3. Download remote cover image if URL
                if (!String.IsNullOrEmpty(entry.ImagePathOrUrl) && entry.ImagePathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    var req = (HttpWebRequest)WebRequest.Create(entry.ImagePathOrUrl);
                    req.Timeout = 4000;
                    req.ReadWriteTimeout = 4000;
                    using (WebResponse resp = req.GetResponse())
                    using (Stream stream = resp.GetResponseStream())
                    using (Image img = Image.FromStream(stream))
                    {
                        var bmp = new Bitmap(img);
                        try
                        {
                            bmp.Save(cacheFile, ImageFormat.Jpeg);
                        }
                        catch
                        {
                        }
                        return bmp;
                    }
                }
            }
            catch
            {
            }

            return null;
        }
    }

    internal sealed class HubForm : Form
    {
        private static readonly Color BgWindow = Color.FromArgb(15, 20, 29);
        private static readonly Color BgCard = Color.FromArgb(24, 32, 46);
        private static readonly Color BgCardHover = Color.FromArgb(33, 45, 64);
        private static readonly Color BgHeader = Color.FromArgb(20, 27, 38);
        private static readonly Color BorderSubtle = Color.FromArgb(44, 58, 82);
        private static readonly Color TextPrimary = Color.FromArgb(238, 243, 250);
        private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
        private static readonly Color AccentBlue = Color.FromArgb(45, 140, 255);
        private static readonly Color AccentBlueHover = Color.FromArgb(68, 155, 255);
        private static readonly Color StatusGreen = Color.FromArgb(34, 197, 94);
        private static readonly Color StatusAmber = Color.FromArgb(245, 158, 11);
        private static readonly Color StatusRed = Color.FromArgb(239, 68, 68);

        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly Panel _headerPanel;
        private readonly Panel _statusCard;
        private readonly Label _lblStatusTitle;
        private readonly Label _lblStatusDetail;
        private readonly Panel _statusDot;
        private readonly Button _btnConnect;
        private readonly FlowLayoutPanel _appsFlow;
        private readonly Label _lblFooter;
        private readonly LinkLabel _lnkLog;

        private bool _glassDetected;
        private bool _steamVrRunning;
        private bool _isConnecting;
        private DateTime _connectStartedUtc;
        private bool _preparedDisplayOnDetect;
        private AppEntry _pendingLaunchAfterConnect;
        private int _pollInFlight;
        private List<AppEntry> _apps = new List<AppEntry>();
        private readonly Dictionary<string, Panel> _cardThumbBoxes = new Dictionary<string, Panel>();

        public HubForm(string title)
        {
            Text = title;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(980, 680);
            MinimumSize = new Size(820, 560);
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            DoubleBuffered = true;

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);
            }
            catch
            {
            }

            // Header bar
            _headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 64,
                BackColor = BgHeader,
                Padding = new Padding(22, 12, 22, 12)
            };
            _headerPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(BorderSubtle, 1))
                {
                    e.Graphics.DrawLine(pen, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
                }
            };

            var lblBrand = new Label
            {
                Text = "CV10 VR 启动器",
                Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(22, 10)
            };
            var lblSubBrand = new Label
            {
                Text = "华为 VR Glass 专用 · 纯净版（无需 NOLO HOME）",
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
                ForeColor = TextMuted,
                AutoSize = true,
                Location = new Point(23, 37)
            };

            var btnAddApp = CreateSecondaryButton("+ 添加应用", 104);
            btnAddApp.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnAddApp.Location = new Point(_headerPanel.Width - 126, 15);
            btnAddApp.Click += OnAddAppClicked;

            var btnRepair = CreateSecondaryButton("环境修复", 92);
            btnRepair.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnRepair.Location = new Point(_headerPanel.Width - 226, 15);
            btnRepair.Click += OnRepairClicked;

            var btnRefresh = CreateSecondaryButton("刷新列表", 92);
            btnRefresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnRefresh.Location = new Point(_headerPanel.Width - 326, 15);
            btnRefresh.Click += delegate { LoadAppsAndThumbnails(); SetFooter("已刷新 Steam 与本地应用列表。"); };

            _headerPanel.Controls.Add(lblBrand);
            _headerPanel.Controls.Add(lblSubBrand);
            _headerPanel.Controls.Add(btnAddApp);
            _headerPanel.Controls.Add(btnRepair);
            _headerPanel.Controls.Add(btnRefresh);

            // Connection status banner container
            var statusHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = 112,
                Padding = new Padding(22, 16, 22, 8),
                BackColor = BgWindow
            };

            _statusCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = BgCard,
                Padding = new Padding(18, 14, 18, 14)
            };
            _statusCard.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(BorderSubtle, 1))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, _statusCard.Width - 1, _statusCard.Height - 1);
                }
            };

            _statusDot = new Panel
            {
                Size = new Size(14, 14),
                Location = new Point(20, 22),
                BackColor = Color.Transparent
            };
            _statusDot.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color dotColor = _steamVrRunning ? StatusGreen : (_isConnecting ? StatusAmber : (_glassDetected ? AccentBlue : StatusRed));
                using (var brush = new SolidBrush(dotColor))
                {
                    e.Graphics.FillEllipse(brush, 1, 1, 11, 11);
                }
            };

            _lblStatusTitle = new Label
            {
                Text = "正在检测华为 VR Glass...",
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(44, 17)
            };

            _lblStatusDetail = new Label
            {
                Text = "请通过数据线连接华为 VR Glass 至电脑",
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular),
                ForeColor = TextMuted,
                AutoSize = true,
                Location = new Point(44, 46)
            };

            _btnConnect = new Button
            {
                Text = "连接 SteamVR",
                Size = new Size(168, 44),
                FlatStyle = FlatStyle.Flat,
                BackColor = AccentBlue,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(_statusCard.Width - 188, 21)
            };
            _btnConnect.FlatAppearance.BorderSize = 0;
            _btnConnect.FlatAppearance.MouseOverBackColor = AccentBlueHover;
            _btnConnect.Click += OnConnectButtonClicked;

            _statusCard.Controls.Add(_statusDot);
            _statusCard.Controls.Add(_lblStatusTitle);
            _statusCard.Controls.Add(_lblStatusDetail);
            _statusCard.Controls.Add(_btnConnect);
            statusHost.Controls.Add(_statusCard);

            // Footer bar
            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 32,
                BackColor = BgHeader,
                Padding = new Padding(22, 6, 22, 6)
            };
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(BorderSubtle, 1))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
                }
            };

            _lblFooter = new Label
            {
                Text = "就绪",
                ForeColor = TextMuted,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            _lnkLog = new LinkLabel
            {
                Text = "打开日志目录",
                LinkColor = AccentBlue,
                ActiveLinkColor = AccentBlueHover,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
                Dock = DockStyle.Right,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleRight,
                Padding = new Padding(0, 3, 0, 0)
            };
            _lnkLog.LinkClicked += delegate
            {
                try
                {
                    if (!Directory.Exists(AppPaths.DataDir)) Directory.CreateDirectory(AppPaths.DataDir);
                    Process.Start("explorer.exe", AppPaths.DataDir);
                }
                catch
                {
                }
            };
            footer.Controls.Add(_lblFooter);
            footer.Controls.Add(_lnkLog);

            // Apps scroll area
            _appsFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = BgWindow,
                Padding = new Padding(22, 8, 22, 16),
                WrapContents = true
            };

            // Add controls in proper dock order: Fill first, then Top/Bottom
            Controls.Add(_appsFlow);
            Controls.Add(statusHost);
            Controls.Add(_headerPanel);
            Controls.Add(footer);

            _pollTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            _pollTimer.Tick += delegate { PollHardwareAndSteamVrAsync(); };

            Load += delegate
            {
                LoadAppsAndThumbnails();
                PollHardwareAndSteamVrAsync();
                _pollTimer.Start();
            };

            FormClosing += OnFormClosing;
        }

        private Button CreateSecondaryButton(string text, int width)
        {
            var btn = new Button
            {
                Text = text,
                Size = new Size(width, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = BgCard,
                ForeColor = TextPrimary,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderColor = BorderSubtle;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = BgCardHover;
            return btn;
        }

        private void SetFooter(string text)
        {
            if (InvokeRequired)
            {
                BeginInvoke((Action)(delegate { _lblFooter.Text = text; }));
            }
            else
            {
                _lblFooter.Text = text;
            }
        }

        private void PollHardwareAndSteamVrAsync()
        {
            if (Interlocked.CompareExchange(ref _pollInFlight, 1, 0) != 0)
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    bool glass = HuaweiVrRuntime.DetectHuaweiGlass();
                    bool vr = SystemHelper.IsProcessRunning("vrserver");

                    if (glass && !_preparedDisplayOnDetect)
                    {
                        _preparedDisplayOnDetect = true;
                        HuaweiVrRuntime.PrepareDisplayOnDetect();
                    }
                    else if (!glass)
                    {
                        _preparedDisplayOnDetect = false;
                    }

                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((Action)(delegate
                        {
                            _glassDetected = glass;
                            _steamVrRunning = vr;

                            if (_isConnecting)
                            {
                                if (vr)
                                {
                                    _isConnecting = false;
                                    SetFooter("SteamVR 已连接。");
                                    if (_pendingLaunchAfterConnect != null)
                                    {
                                        AppEntry pending = _pendingLaunchAfterConnect;
                                        _pendingLaunchAfterConnect = null;
                                        ExecuteAppLaunch(pending);
                                    }
                                }
                                else if ((DateTime.UtcNow - _connectStartedUtc).TotalSeconds > 25)
                                {
                                    _isConnecting = false;
                                    _pendingLaunchAfterConnect = null;
                                    SetFooter("等待 SteamVR 超时，请检查 SteamVR 窗口状态或点击「环境修复」。");
                                }
                            }

                            UpdateStatusBanner();
                        }));
                    }
                }
                catch
                {
                }
                finally
                {
                    Interlocked.Exchange(ref _pollInFlight, 0);
                }
            });
        }

        private void UpdateStatusBanner()
        {
            string gpu = HuaweiVrRuntime.GetNvidiaDriverVersion();
            bool driverOk = SteamEnv.IsDriverRegistered(AppPaths.GetHuaweiDriverDir(), null);
            bool steamVrOk = !String.IsNullOrEmpty(SteamEnv.ResolveSteamVrDir());

            string envSummary = String.Format(
                "驱动注册: {0}  |  SteamVR: {1}{2}",
                driverOk ? "已就绪" : "待修复",
                steamVrOk ? "已安装" : "未找到",
                String.IsNullOrEmpty(gpu) ? "" : ("  |  NVIDIA 驱动: " + gpu));

            if (_steamVrRunning)
            {
                _lblStatusTitle.Text = _glassDetected
                    ? "已连接华为 VR Glass · SteamVR 运行中"
                    : "SteamVR 运行中";
                _lblStatusDetail.Text = envSummary;
                _btnConnect.Text = "断开连接";
                _btnConnect.BackColor = Color.FromArgb(185, 48, 55);
                _btnConnect.FlatAppearance.MouseOverBackColor = Color.FromArgb(212, 63, 70);
                _btnConnect.Enabled = true;
            }
            else if (_isConnecting)
            {
                _lblStatusTitle.Text = "正在启动 SteamVR 并连接华为 VR Glass...";
                _lblStatusDetail.Text = envSummary;
                _btnConnect.Text = "正在连接...";
                _btnConnect.BackColor = StatusAmber;
                _btnConnect.FlatAppearance.MouseOverBackColor = StatusAmber;
                _btnConnect.Enabled = false;
            }
            else if (_glassDetected)
            {
                _lblStatusTitle.Text = "已检测到华为 VR Glass（待连接）";
                _lblStatusDetail.Text = envSummary;
                _btnConnect.Text = "连接 SteamVR";
                _btnConnect.BackColor = AccentBlue;
                _btnConnect.FlatAppearance.MouseOverBackColor = AccentBlueHover;
                _btnConnect.Enabled = true;
            }
            else
            {
                _lblStatusTitle.Text = "未检测到华为 VR Glass";
                _lblStatusDetail.Text = "请插入华为 VR Glass 数据线  ·  " + envSummary;
                _btnConnect.Text = "连接 SteamVR";
                _btnConnect.BackColor = Color.FromArgb(55, 65, 81);
                _btnConnect.FlatAppearance.MouseOverBackColor = Color.FromArgb(75, 85, 99);
                _btnConnect.Enabled = true;
            }

            _statusDot.Invalidate();
        }

        private void OnConnectButtonClicked(object sender, EventArgs e)
        {
            if (_steamVrRunning)
            {
                SetFooter("正在断开 SteamVR...");
                HuaweiVrRuntime.DisconnectSteamVr();
                _steamVrRunning = false;
                _isConnecting = false;
                UpdateStatusBanner();
                SetFooter("已断开 SteamVR 连接。");
                return;
            }

            StartConnectFlow(null);
        }

        private void StartConnectFlow(AppEntry launchAfterConnect)
        {
            if (SystemHelper.IsProcessRunning("NOLO_HOME"))
            {
                DialogResult res = MessageBox.Show(
                    "检测到旧版 NOLO HOME 正在运行，可能会与本启动器冲突或占用设备通道。\n\n是否先继续尝试连接？（建议退出并卸载 NOLO HOME）",
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (res != DialogResult.Yes)
                {
                    return;
                }
            }

            if (!_glassDetected)
            {
                bool recheck = HuaweiVrRuntime.DetectHuaweiGlass();
                if (!recheck)
                {
                    DialogResult ans = MessageBox.Show(
                        "当前未检测到华为 VR Glass 硬件连接。\n\n请检查数据线与显卡接口后重试；如果确定要强制启动 SteamVR，请点「是」。",
                        Text,
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Information);
                    if (ans != DialogResult.Yes)
                    {
                        return;
                    }
                }
                else
                {
                    _glassDetected = true;
                }
            }

            _pendingLaunchAfterConnect = launchAfterConnect;
            _isConnecting = true;
            _connectStartedUtc = DateTime.UtcNow;
            UpdateStatusBanner();
            SetFooter("正在配置驱动共享内存并启动 SteamVR...");

            string err;
            if (!HuaweiVrRuntime.ConnectSteamVr(out err))
            {
                _isConnecting = false;
                _pendingLaunchAfterConnect = null;
                UpdateStatusBanner();
                SetFooter("连接失败：" + err);
                MessageBox.Show(err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void LoadAppsAndThumbnails()
        {
            _apps = AppCatalog.LoadAllApps();
            _appsFlow.SuspendLayout();
            _appsFlow.Controls.Clear();
            _cardThumbBoxes.Clear();

            string currentCategory = null;
            foreach (AppEntry entry in _apps)
            {
                if (!String.Equals(currentCategory, entry.CategoryLabel, StringComparison.Ordinal))
                {
                    currentCategory = entry.CategoryLabel;
                    var sectionLabel = new Label
                    {
                        Text = currentCategory,
                        Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
                        ForeColor = TextPrimary,
                        Width = 880,
                        Height = 28,
                        Margin = new Padding(4, currentCategory == "默认应用" ? 4 : 16, 4, 6),
                        TextAlign = ContentAlignment.BottomLeft
                    };
                    _appsFlow.Controls.Add(sectionLabel);
                    _appsFlow.SetFlowBreak(sectionLabel, true);
                }

                Control card = CreateAppCard(entry);
                _appsFlow.Controls.Add(card);
            }
            _appsFlow.ResumeLayout(true);

            // Load thumbnails asynchronously
            foreach (AppEntry entry in _apps)
            {
                AppEntry captured = entry;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Image img = AppCatalog.LoadThumbnail(captured);
                    if (img != null && !IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((Action)(delegate
                        {
                            captured.Thumbnail = img;
                            Panel box;
                            if (_cardThumbBoxes.TryGetValue(captured.Key, out box) && !box.IsDisposed)
                            {
                                box.Invalidate();
                            }
                        }));
                    }
                });
            }
        }

        private Control CreateAppCard(AppEntry entry)
        {
            var card = new Panel
            {
                Size = new Size(214, 184),
                BackColor = BgCard,
                Margin = new Padding(6, 6, 10, 10),
                Cursor = Cursors.Hand,
                Tag = entry
            };

            var thumbBox = new Panel
            {
                Location = new Point(10, 10),
                Size = new Size(194, 106),
                BackColor = Color.FromArgb(30, 41, 59)
            };
            _cardThumbBoxes[entry.Key] = thumbBox;

            thumbBox.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;

                if (entry.Thumbnail != null)
                {
                    DrawCoverImage(e.Graphics, entry.Thumbnail, thumbBox.ClientRectangle);
                }
                else
                {
                    Color c1 = entry.Kind == AppKind.BuiltinPlayer
                        ? Color.FromArgb(30, 95, 190)
                        : (entry.Kind == AppKind.BuiltinSteamVr ? Color.FromArgb(36, 70, 130) : Color.FromArgb(38, 49, 68));
                    Color c2 = Color.FromArgb(18, 25, 38);
                    using (var brush = new LinearGradientBrush(thumbBox.ClientRectangle, c1, c2, 45f))
                    {
                        e.Graphics.FillRectangle(brush, thumbBox.ClientRectangle);
                    }
                    string badge = String.IsNullOrEmpty(entry.Title) ? "VR" : entry.Title.Substring(0, Math.Min(2, entry.Title.Length)).ToUpperInvariant();
                    using (var font = new Font("Microsoft YaHei UI", 22f, FontStyle.Bold))
                    using (var textBrush = new SolidBrush(Color.FromArgb(200, 235, 245, 255)))
                    {
                        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        e.Graphics.DrawString(badge, font, textBrush, thumbBox.ClientRectangle, sf);
                    }
                }
            };

            var lblTitle = new Label
            {
                Text = entry.Title,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                ForeColor = TextPrimary,
                Location = new Point(10, 124),
                Size = new Size(194, 22),
                AutoEllipsis = true
            };

            var lblSub = new Label
            {
                Text = entry.Subtitle ?? "",
                Font = new Font("Microsoft YaHei UI", 8.25f, FontStyle.Regular),
                ForeColor = TextMuted,
                Location = new Point(10, 149),
                Size = new Size(194, 20),
                AutoEllipsis = true
            };

            card.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(BorderSubtle, 1))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
                }
            };

            EventHandler onEnter = delegate { card.BackColor = BgCardHover; };
            EventHandler onLeave = delegate
            {
                Point pt = card.PointToClient(Cursor.Position);
                if (!card.ClientRectangle.Contains(pt))
                {
                    card.BackColor = BgCard;
                }
            };
            EventHandler onClick = delegate { OnAppCardClicked(entry); };

            if (entry.Kind == AppKind.CustomApp)
            {
                var ctx = new ContextMenuStrip();
                ctx.Items.Add("从列表移除", null, delegate
                {
                    AppCatalog.RemoveCustomApp(entry.BinaryPath);
                    LoadAppsAndThumbnails();
                    SetFooter("已移除本地应用：" + entry.Title);
                });
                card.ContextMenuStrip = ctx;
                thumbBox.ContextMenuStrip = ctx;
                lblTitle.ContextMenuStrip = ctx;
                lblSub.ContextMenuStrip = ctx;
            }

            foreach (Control c in new Control[] { card, thumbBox, lblTitle, lblSub })
            {
                c.MouseEnter += onEnter;
                c.MouseLeave += onLeave;
                c.Click += onClick;
            }

            card.Controls.Add(thumbBox);
            card.Controls.Add(lblTitle);
            card.Controls.Add(lblSub);
            return card;
        }

        private static void DrawCoverImage(Graphics g, Image img, Rectangle dest)
        {
            if (img.Width <= 0 || img.Height <= 0) return;

            // Keep square icons centered instead of stretching
            if (Math.Abs(img.Width - img.Height) <= 16)
            {
                using (var bg = new SolidBrush(Color.FromArgb(20, 28, 42)))
                {
                    g.FillRectangle(bg, dest);
                }
                int side = Math.Min(dest.Width - 20, dest.Height - 16);
                int x = dest.X + (dest.Width - side) / 2;
                int y = dest.Y + (dest.Height - side) / 2;
                g.DrawImage(img, new Rectangle(x, y, side, side));
                return;
            }

            float srcAspect = (float)img.Width / img.Height;
            float dstAspect = (float)dest.Width / dest.Height;
            Rectangle src;
            if (srcAspect > dstAspect)
            {
                int w = (int)(img.Height * dstAspect);
                src = new Rectangle((img.Width - w) / 2, 0, w, img.Height);
            }
            else
            {
                int h = (int)(img.Width / dstAspect);
                src = new Rectangle(0, (img.Height - h) / 2, img.Width, h);
            }
            g.DrawImage(img, dest, src, GraphicsUnit.Pixel);
        }

        private void OnAppCardClicked(AppEntry entry)
        {
            if (entry.Kind == AppKind.BuiltinPlayer)
            {
                if (!SystemHelper.IsProcessRunning("vrserver") && _glassDetected)
                {
                    DialogResult ans = MessageBox.Show(
                        "SteamVR 尚未连接。\n\n是否先自动连接华为 VR Glass，再在头显中启动 CV10 VR Player？\n（选择「否」将立即以桌面模式打开播放器）",
                        Text,
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question);
                    if (ans == DialogResult.Cancel) return;
                    if (ans == DialogResult.Yes)
                    {
                        StartConnectFlow(entry);
                        return;
                    }
                }
                ExecuteAppLaunch(entry);
                return;
            }

            if (entry.Kind == AppKind.BuiltinSteamVr)
            {
                if (!SystemHelper.IsProcessRunning("vrserver"))
                {
                    StartConnectFlow(null);
                }
                else
                {
                    SetFooter("SteamVR 已在运行中。");
                }
                return;
            }

            if (entry.Kind == AppKind.SteamApp)
            {
                if (!SystemHelper.IsProcessRunning("vrserver") && _glassDetected)
                {
                    StartConnectFlow(entry);
                    return;
                }
            }

            ExecuteAppLaunch(entry);
        }

        private void ExecuteAppLaunch(AppEntry entry)
        {
            try
            {
                if (String.Equals(entry.LaunchType, "url", StringComparison.OrdinalIgnoreCase) && !String.IsNullOrEmpty(entry.LaunchUrl))
                {
                    Process.Start(new ProcessStartInfo(entry.LaunchUrl) { UseShellExecute = true });
                    SetFooter("已启动：" + entry.Title);
                    return;
                }

                if (String.IsNullOrEmpty(entry.BinaryPath) || !File.Exists(entry.BinaryPath))
                {
                    MessageBox.Show("找不到程序文件：\n" + (entry.BinaryPath ?? ""), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var psi = new ProcessStartInfo(entry.BinaryPath, entry.Arguments ?? "")
                {
                    WorkingDirectory = !String.IsNullOrEmpty(entry.WorkingDirectory) && Directory.Exists(entry.WorkingDirectory)
                        ? entry.WorkingDirectory
                        : Path.GetDirectoryName(entry.BinaryPath),
                    UseShellExecute = true
                };
                Process.Start(psi);
                SetFooter("已启动：" + entry.Title);
            }
            catch (Exception ex)
            {
                SetFooter("启动失败：" + ex.Message);
                MessageBox.Show("启动「" + entry.Title + "」失败：\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnAddAppClicked(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择要添加的 VR 应用可执行文件";
                dlg.Filter = "可执行程序 (*.exe)|*.exe";
                if (dlg.ShowDialog(this) == DialogResult.OK && File.Exists(dlg.FileName))
                {
                    AppCatalog.AddCustomApp(dlg.FileName);
                    LoadAppsAndThumbnails();
                    SetFooter("已添加本地应用：" + Path.GetFileNameWithoutExtension(dlg.FileName));
                }
            }
        }

        private void OnRepairClicked(object sender, EventArgs e)
        {
            try
            {
                string selfExe = Process.GetCurrentProcess().MainModule.FileName;
                var psi = new ProcessStartInfo(selfExe, "--install-system-drivers")
                {
                    UseShellExecute = true
                };
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit();
                }
                UpdateStatusBanner();
                SetFooter("已完成华为 VR Glass 驱动与 SteamVR 环境检测/修复。");
            }
            catch (Exception ex)
            {
                MessageBox.Show("环境修复失败：\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && SystemHelper.IsProcessRunning("vrserver"))
            {
                DialogResult ans = MessageBox.Show(
                    "SteamVR 正在运行，退出启动器将停止设备数据服务并断开 VR 连接。\n\n确定要退出吗？",
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (ans != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                HuaweiVrRuntime.DisconnectSteamVr();
            }

            _pollTimer.Stop();
            HuaweiVrRuntime.ShutdownRuntime();
        }
    }
}
