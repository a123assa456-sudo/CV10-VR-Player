using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class NoloRegister
{
    private const string AppKey = "local.cv10.vrplayer";
    private const string ManifestFileName = "cv10_vr_player.vrmanifest";
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    [STAThread]
    private static int Main(string[] args)
    {
        bool uninstall = false;
        bool ensure = false;
        bool silent = false;
        bool noElevate = false;
        bool elevated = false;
        bool checkNolo = false;
        bool restartNolo = false;
        string noloExeHint = null;
        string appDir = TrimTrailingSeparator(AppDomain.CurrentDomain.BaseDirectory);
        string steamConfigOverride = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (String.Equals(arg, "--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                uninstall = true;
                ensure = false;
            }
            else if (String.Equals(arg, "--install", StringComparison.OrdinalIgnoreCase))
            {
                uninstall = false;
                ensure = false;
            }
            else if (String.Equals(arg, "--ensure", StringComparison.OrdinalIgnoreCase))
            {
                ensure = true;
                uninstall = false;
            }
            else if (String.Equals(arg, "--silent", StringComparison.OrdinalIgnoreCase))
            {
                silent = true;
            }
            else if (String.Equals(arg, "--no-elevate", StringComparison.OrdinalIgnoreCase))
            {
                noElevate = true;
            }
            else if (String.Equals(arg, "--elevated", StringComparison.OrdinalIgnoreCase))
            {
                elevated = true;
            }
            else if (String.Equals(arg, "--check-nolo", StringComparison.OrdinalIgnoreCase))
            {
                checkNolo = true;
            }
            else if (String.Equals(arg, "--restart-nolo", StringComparison.OrdinalIgnoreCase))
            {
                restartNolo = true;
            }
            else if (String.Equals(arg, "--nolo-exe", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                noloExeHint = args[++i];
            }
            else if (String.Equals(arg, "--app-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                appDir = TrimTrailingSeparator(SafeNormalizePath(args[++i]));
            }
            else if (String.Equals(arg, "--steam-config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                steamConfigOverride = TrimTrailingSeparator(SafeNormalizePath(args[++i]));
            }
        }

        try
        {
            if (checkNolo)
            {
                int state = CheckNoloState();
                Log("CheckNoloState -> " + state);
                return state;
            }

            if (restartNolo)
            {
                Log("RestartNoloHome requested (silent=" + silent + ", elevated=" + elevated + ")");
                return RestartNoloHome(noloExeHint, silent, elevated || IsAdministrator(), noElevate);
            }

            if (uninstall)
            {
                Log("Uninstall started (appDir=" + appDir + ", steamConfigOverride=" + (steamConfigOverride ?? "") + ", silent=" + silent + ")");
                return Uninstall(appDir, steamConfigOverride, silent, noElevate, elevated || IsAdministrator(), args);
            }

            if (ensure)
            {
                Log("Ensure started (appDir=" + appDir + ", steamConfigOverride=" + (steamConfigOverride ?? "") + ")");
                return Ensure(appDir, steamConfigOverride, silent, noElevate, elevated || IsAdministrator(), args);
            }

            Log("Install started (appDir=" + appDir + ", steamConfigOverride=" + (steamConfigOverride ?? "") + ", silent=" + silent + ")");
            return Install(appDir, steamConfigOverride, silent, noElevate, elevated || IsAdministrator(), args);
        }
        catch (Exception ex)
        {
            Log("Unhandled exception: " + ex);
            if (!silent)
            {
                MessageBox.Show("操作失败：\n" + ex.Message, "CV10 VR Player", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return 1;
        }
    }

    private static int Ensure(
        string appDir,
        string steamConfigOverride,
        bool silent,
        bool noElevate,
        bool alreadyElevated,
        string[] rawArgs)
    {
        string playerExe = Path.Combine(appDir, "CV10Player.exe");
        if (!File.Exists(playerExe))
        {
            Log("Ensure: CV10Player.exe missing at " + playerExe);
            return 1;
        }

        string manifestPath = Path.Combine(appDir, ManifestFileName);
        if (!IsLocalManifestValid(manifestPath, playerExe))
        {
            Log("Ensure: local manifest missing or outdated, repairing...");
            return Install(appDir, steamConfigOverride, silent, noElevate, alreadyElevated, rawArgs);
        }

        List<string> steamConfigs = ResolveSteamConfigDirs(steamConfigOverride, true);
        if (steamConfigs.Count == 0)
        {
            Log("Ensure: no Steam config directory resolved.");
            return 0;
        }

        foreach (string steamConfig in steamConfigs)
        {
            string appConfigPath = Path.Combine(steamConfig, "appconfig.json");
            string steamAppsManifest = Path.Combine(steamConfig, "steamapps.vrmanifest");
            if (!IsAppConfigValid(appConfigPath, manifestPath, steamAppsManifest) ||
                !IsSteamAppsManifestValid(steamAppsManifest, playerExe))
            {
                Log("Ensure: registration missing or stale in " + steamConfig + ", repairing...");
                return Install(appDir, steamConfigOverride, silent, noElevate, alreadyElevated, rawArgs);
            }
        }

        Log("Ensure: registration already valid, no writes needed.");
        return 0;
    }

    private static int Install(
        string appDir,
        string steamConfigOverride,
        bool silent,
        bool noElevate,
        bool alreadyElevated,
        string[] rawArgs)
    {
        string playerExe = Path.Combine(appDir, "CV10Player.exe");
        if (!File.Exists(playerExe))
        {
            Log("Install: playerExe not found: " + playerExe);
            if (!silent)
            {
                MessageBox.Show("未找到播放器主程序：\n" + playerExe, "CV10 VR Player", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return 1;
        }

        string manifestPath = Path.Combine(appDir, ManifestFileName);
        var entry = BuildAppEntry(appDir, playerExe);
        bool needElevation = false;

        try
        {
            WriteManifestFile(manifestPath, entry);
            Log("Wrote local manifest: " + manifestPath);
        }
        catch (UnauthorizedAccessException ex)
        {
            Log("Unauthorized writing local manifest: " + ex.Message);
            needElevation = true;
        }

        List<string> steamConfigs = ResolveSteamConfigDirs(steamConfigOverride, true);
        Log("Resolved Steam config dirs (" + steamConfigs.Count + "): " + String.Join("; ", steamConfigs.ToArray()));

        if (steamConfigs.Count == 0)
        {
            if (needElevation)
            {
                return TryRetryElevated(rawArgs, silent, noElevate, alreadyElevated);
            }
            if (!silent)
            {
                MessageBox.Show(
                    "未检测到 Steam / SteamVR 配置目录。\n\n" +
                    "请先安装并运行一次 Steam 和 SteamVR，然后再通过开始菜单中的「添加或修复 NOLO HOME 列表」重新注册。",
                    "CV10 VR Player",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            return 0;
        }

        bool anySteamAppsUpdated = false;
        foreach (string steamConfig in steamConfigs)
        {
            string appConfigPath = Path.Combine(steamConfig, "appconfig.json");
            string steamAppsManifest = Path.Combine(steamConfig, "steamapps.vrmanifest");

            try
            {
                if (!Directory.Exists(steamConfig))
                {
                    Directory.CreateDirectory(steamConfig);
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                Log("Unauthorized creating Steam config dir " + steamConfig + ": " + ex.Message);
                needElevation = true;
                continue;
            }
            catch (Exception ex)
            {
                Log("Failed creating Steam config dir " + steamConfig + ": " + ex.Message);
                continue;
            }

            try
            {
                UpdateAppConfig(appConfigPath, manifestPath, steamAppsManifest, true);
                Log("Updated appconfig.json: " + appConfigPath);
            }
            catch (UnauthorizedAccessException ex)
            {
                Log("Unauthorized updating appconfig.json " + appConfigPath + ": " + ex.Message);
                needElevation = true;
            }
            catch (Exception ex)
            {
                Log("Failed updating appconfig.json " + appConfigPath + ": " + ex.Message);
            }

            try
            {
                UpdateSteamAppsManifest(steamAppsManifest, entry, appDir, true);
                Log("Updated steamapps.vrmanifest: " + steamAppsManifest);
                anySteamAppsUpdated = true;
            }
            catch (UnauthorizedAccessException ex)
            {
                Log("Unauthorized updating steamapps.vrmanifest " + steamAppsManifest + ": " + ex.Message);
                needElevation = true;
            }
            catch (Exception ex)
            {
                Log("Failed updating steamapps.vrmanifest " + steamAppsManifest + ": " + ex.Message);
            }
        }

        if (needElevation)
        {
            return TryRetryElevated(rawArgs, silent, noElevate, alreadyElevated);
        }

        if (!anySteamAppsUpdated)
        {
            Log("Install: no steamapps.vrmanifest could be updated.");
            if (!silent)
            {
                MessageBox.Show(
                    "未能写入 SteamVR 应用清单（steamapps.vrmanifest）。\n请检查 Steam 目录写入权限，或查看日志：\n" + GetLogFilePath(),
                    "CV10 VR Player",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            return 1;
        }

        if (!silent)
        {
            int noloState = CheckNoloState();
            if (noloState > 0)
            {
                string prompt =
                    "已成功注册到 SteamVR 与 NOLO HOME 应用列表。\n\n" +
                    "检测到 NOLO HOME 正在运行（NOLO HOME 仅在启动时读取应用列表，需要重启才能显示 CV10 VR Player）。\n\n" +
                    "是否立即重启 NOLO HOME？";
                if (noloState == 2)
                {
                    prompt += "\n\n注意：当前 SteamVR 正在运行，重启 NOLO HOME 将断开当前 VR 连接。";
                }

                DialogResult answer = MessageBox.Show(
                    prompt,
                    "CV10 VR Player",
                    MessageBoxButtons.YesNo,
                    noloState == 2 ? MessageBoxIcon.Warning : MessageBoxIcon.Question);

                if (answer == DialogResult.Yes)
                {
                    RestartNoloHome(null, false, alreadyElevated, noElevate);
                }
            }
            else
            {
                MessageBox.Show(
                    "已成功注册到 SteamVR 与 NOLO HOME 应用列表。\n\n" +
                    "启动 NOLO HOME 后即可在「我的 -> 游戏」中查看 CV10 VR Player。",
                    "CV10 VR Player",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }
        return 0;
    }

    private static int Uninstall(
        string appDir,
        string steamConfigOverride,
        bool silent,
        bool noElevate,
        bool alreadyElevated,
        string[] rawArgs)
    {
        string manifestPath = Path.Combine(appDir, ManifestFileName);
        List<string> steamConfigs = ResolveSteamConfigDirs(steamConfigOverride, false);
        bool needElevation = false;

        foreach (string steamConfig in steamConfigs)
        {
            string appConfigPath = Path.Combine(steamConfig, "appconfig.json");
            if (File.Exists(appConfigPath))
            {
                try
                {
                    UpdateAppConfig(appConfigPath, manifestPath, null, false);
                    Log("Cleaned appconfig.json: " + appConfigPath);
                }
                catch (UnauthorizedAccessException ex)
                {
                    Log("Unauthorized cleaning appconfig.json " + appConfigPath + ": " + ex.Message);
                    needElevation = true;
                }
                catch (Exception ex)
                {
                    Log("Failed cleaning appconfig.json " + appConfigPath + ": " + ex.Message);
                }
            }

            string steamAppsManifest = Path.Combine(steamConfig, "steamapps.vrmanifest");
            if (File.Exists(steamAppsManifest))
            {
                try
                {
                    UpdateSteamAppsManifest(steamAppsManifest, null, appDir, false);
                    Log("Cleaned steamapps.vrmanifest: " + steamAppsManifest);
                }
                catch (UnauthorizedAccessException ex)
                {
                    Log("Unauthorized cleaning steamapps.vrmanifest " + steamAppsManifest + ": " + ex.Message);
                    needElevation = true;
                }
                catch (Exception ex)
                {
                    Log("Failed cleaning steamapps.vrmanifest " + steamAppsManifest + ": " + ex.Message);
                }
            }
        }

        if (File.Exists(manifestPath))
        {
            try
            {
                File.Delete(manifestPath);
                Log("Deleted local manifest: " + manifestPath);
            }
            catch (UnauthorizedAccessException ex)
            {
                Log("Unauthorized deleting local manifest: " + ex.Message);
                needElevation = true;
            }
            catch (Exception ex)
            {
                Log("Failed deleting local manifest: " + ex.Message);
            }
        }

        if (needElevation)
        {
            return TryRetryElevated(rawArgs, silent, noElevate, alreadyElevated);
        }

        if (!silent)
        {
            MessageBox.Show("已从 NOLO HOME / SteamVR 应用列表中移除 CV10 VR Player。", "CV10 VR Player", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        return 0;
    }

    private static int TryRetryElevated(string[] rawArgs, bool silent, bool noElevate, bool alreadyElevated)
    {
        if (noElevate || alreadyElevated)
        {
            Log("Elevation required but skipped (noElevate=" + noElevate + ", alreadyElevated=" + alreadyElevated + ")");
            if (!silent)
            {
                MessageBox.Show(
                    "需要管理员权限才能写入 Steam 配置目录。\n请右键以管理员身份运行安装程序或「添加或修复 NOLO HOME 列表」。",
                    "CV10 VR Player",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            return 1;
        }

        var forwardArgs = new List<string>();
        forwardArgs.Add("--elevated");
        foreach (string a in rawArgs)
        {
            if (!String.Equals(a, "--elevated", StringComparison.OrdinalIgnoreCase))
            {
                forwardArgs.Add(QuoteArg(a));
            }
        }

        try
        {
            string selfExe = Process.GetCurrentProcess().MainModule.FileName;
            var psi = new ProcessStartInfo(selfExe, String.Join(" ", forwardArgs.ToArray()))
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            Log("Retrying elevated: " + selfExe + " " + psi.Arguments);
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
            Log("Elevation prompt failed or canceled (code=" + ex.NativeErrorCode + "): " + ex.Message);
            if (!silent && ex.NativeErrorCode != 1223)
            {
                MessageBox.Show("请求管理员权限失败：\n" + ex.Message, "CV10 VR Player", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return 1;
        }
    }

    private static Dictionary<string, object> BuildAppEntry(string appDir, string playerExe)
    {
        string iconPath = Path.Combine(appDir, "icon.png");
        var entry = new Dictionary<string, object>
        {
            { "app_key", AppKey },
            { "launch_type", "binary" },
            { "binary_path_windows", playerExe },
            { "working_directory", appDir },
            { "arguments", "" },
            { "strings", new Dictionary<string, object>
                {
                    { "en_us", new Dictionary<string, object> { { "name", "CV10 VR Player" } } },
                    { "zh_cn", new Dictionary<string, object> { { "name", "CV10 VR Player" } } }
                }
            }
        };
        if (File.Exists(iconPath))
        {
            entry["image_path"] = iconPath;
        }
        return entry;
    }

    private static void WriteManifestFile(string manifestPath, Dictionary<string, object> entry)
    {
        var manifest = new Dictionary<string, object>
        {
            { "source", "builtin" },
            { "applications", new List<object> { entry } }
        };
        WriteJsonFile(manifestPath, manifest);
    }

    private static bool IsLocalManifestValid(string manifestPath, string expectedPlayerExe)
    {
        try
        {
            if (!File.Exists(manifestPath))
            {
                return false;
            }
            Dictionary<string, object> root = ReadJsonDict(manifestPath);
            if (root == null || !root.ContainsKey("applications"))
            {
                return false;
            }
            var apps = root["applications"] as IEnumerable;
            if (apps == null)
            {
                return false;
            }
            foreach (object item in apps)
            {
                var dict = item as IDictionary;
                if (dict != null && dict.Contains("app_key") &&
                    String.Equals(dict["app_key"] as string, AppKey, StringComparison.OrdinalIgnoreCase))
                {
                    string bin = dict.Contains("binary_path_windows") ? dict["binary_path_windows"] as string : null;
                    return SafePathsEqual(bin, expectedPlayerExe);
                }
            }
        }
        catch (Exception ex)
        {
            Log("IsLocalManifestValid error: " + ex.Message);
        }
        return false;
    }

    private static bool IsAppConfigValid(string appConfigPath, string manifestPath, string steamAppsManifest)
    {
        try
        {
            if (!File.Exists(appConfigPath))
            {
                return false;
            }
            Dictionary<string, object> config = ReadJsonDict(appConfigPath);
            if (config == null || !config.ContainsKey("manifest_paths"))
            {
                return false;
            }
            var paths = config["manifest_paths"] as IEnumerable;
            if (paths == null)
            {
                return false;
            }
            bool hasManifest = false;
            bool hasSteamApps = String.IsNullOrEmpty(steamAppsManifest);
            foreach (object item in paths)
            {
                string path = item as string;
                if (String.IsNullOrEmpty(path))
                {
                    continue;
                }
                if (SafePathsEqual(path, manifestPath))
                {
                    hasManifest = true;
                }
                if (!hasSteamApps && SafePathsEqual(path, steamAppsManifest))
                {
                    hasSteamApps = true;
                }
            }
            return hasManifest && hasSteamApps;
        }
        catch (Exception ex)
        {
            Log("IsAppConfigValid error: " + ex.Message);
            return false;
        }
    }

    private static bool IsSteamAppsManifestValid(string steamAppsPath, string expectedPlayerExe)
    {
        try
        {
            if (!File.Exists(steamAppsPath))
            {
                return false;
            }
            Dictionary<string, object> root = ReadJsonDict(steamAppsPath);
            if (root == null || !root.ContainsKey("applications"))
            {
                return false;
            }
            var apps = root["applications"] as IEnumerable;
            if (apps == null)
            {
                return false;
            }
            foreach (object item in apps)
            {
                var dict = item as IDictionary;
                if (dict != null && dict.Contains("app_key") &&
                    String.Equals(dict["app_key"] as string, AppKey, StringComparison.OrdinalIgnoreCase))
                {
                    string bin = dict.Contains("binary_path_windows") ? dict["binary_path_windows"] as string : null;
                    return SafePathsEqual(bin, expectedPlayerExe);
                }
            }
        }
        catch (Exception ex)
        {
            Log("IsSteamAppsManifestValid error: " + ex.Message);
        }
        return false;
    }

    private static void UpdateAppConfig(string appConfigPath, string manifestPath, string steamAppsManifest, bool add)
    {
        Dictionary<string, object> config = null;
        if (File.Exists(appConfigPath))
        {
            try
            {
                config = ReadJsonDict(appConfigPath);
            }
            catch (Exception ex)
            {
                Log("Malformed appconfig.json at " + appConfigPath + ": " + ex.Message);
                if (!add)
                {
                    return;
                }
                BackupCorruptFileOnce(appConfigPath);
                config = null;
            }
        }
        if (config == null)
        {
            if (!add)
            {
                return;
            }
            config = new Dictionary<string, object>();
        }

        var updatedPaths = new List<object>();
        bool hasSteamApps = String.IsNullOrEmpty(steamAppsManifest);
        var existingPaths = config.ContainsKey("manifest_paths") ? config["manifest_paths"] as IEnumerable : null;
        if (existingPaths != null)
        {
            foreach (object item in existingPaths)
            {
                string path = item as string;
                if (String.IsNullOrEmpty(path))
                {
                    continue;
                }

                if (add)
                {
                    if (path.EndsWith(ManifestFileName, StringComparison.OrdinalIgnoreCase) ||
                        SafePathsEqual(path, manifestPath))
                    {
                        continue;
                    }
                    if (!hasSteamApps && SafePathsEqual(path, steamAppsManifest))
                    {
                        hasSteamApps = true;
                    }
                    updatedPaths.Add(path);
                }
                else
                {
                    if (SafePathsEqual(path, manifestPath) ||
                        (path.EndsWith(ManifestFileName, StringComparison.OrdinalIgnoreCase) && !File.Exists(path)))
                    {
                        continue;
                    }
                    updatedPaths.Add(path);
                }
            }
        }

        if (add)
        {
            if (!hasSteamApps)
            {
                updatedPaths.Insert(0, steamAppsManifest);
            }
            updatedPaths.Add(manifestPath);
        }

        config["manifest_paths"] = updatedPaths;
        WriteJsonFile(appConfigPath, config);
    }

    private static void UpdateSteamAppsManifest(string steamAppsPath, Dictionary<string, object> entry, string appDir, bool add)
    {
        Dictionary<string, object> root = null;
        if (File.Exists(steamAppsPath))
        {
            try
            {
                root = ReadJsonDict(steamAppsPath);
            }
            catch (Exception ex)
            {
                Log("Malformed steamapps.vrmanifest at " + steamAppsPath + ": " + ex.Message);
                if (!add)
                {
                    return;
                }
                BackupCorruptFileOnce(steamAppsPath);
                root = null;
            }
        }

        if (root == null)
        {
            if (!add)
            {
                return;
            }
            root = new Dictionary<string, object>
            {
                { "source", "steam" },
                { "applications", new List<object>() }
            };
        }

        if (!root.ContainsKey("source"))
        {
            root["source"] = "steam";
        }

        var updatedApps = new List<object>();
        if (add && entry != null)
        {
            updatedApps.Add(entry);
        }

        var existingApps = root.ContainsKey("applications") ? root["applications"] as IEnumerable : null;
        if (existingApps != null)
        {
            foreach (object item in existingApps)
            {
                var dict = item as IDictionary;
                if (dict != null && dict.Contains("app_key") &&
                    String.Equals(dict["app_key"] as string, AppKey, StringComparison.OrdinalIgnoreCase))
                {
                    if (add)
                    {
                        continue;
                    }

                    string existingBin = dict.Contains("binary_path_windows") ? dict["binary_path_windows"] as string : null;
                    if (ShouldRemoveOnUninstall(existingBin, appDir))
                    {
                        continue;
                    }
                }
                updatedApps.Add(item);
            }
        }

        root["applications"] = updatedApps;
        WriteJsonFile(steamAppsPath, root);
    }

    private static bool ShouldRemoveOnUninstall(string registeredBinPath, string uninstallAppDir)
    {
        if (String.IsNullOrEmpty(registeredBinPath))
        {
            return true;
        }
        if (SafePathIsSameOrUnderDir(registeredBinPath, uninstallAppDir))
        {
            return true;
        }
        return !File.Exists(registeredBinPath);
    }

    private static List<string> ResolveSteamConfigDirs(string steamConfigOverride, bool allowCreate)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!String.IsNullOrEmpty(steamConfigOverride))
        {
            AddUniqueConfigDir(result, seen, steamConfigOverride, true);
            return result;
        }

        // 1. Match NOLO HOME's exact resolution order first: HKCR\steam\Shell\Open\Command
        string fromHkcr = ReadSteamConfigFromShellCommand();
        if (!String.IsNullOrEmpty(fromHkcr))
        {
            AddUniqueConfigDir(result, seen, fromHkcr, allowCreate);
        }

        // 2. OpenVR openvrpaths.vrpath
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!String.IsNullOrEmpty(localAppData))
        {
            string vrpath = Path.Combine(localAppData, "openvr", "openvrpaths.vrpath");
            if (File.Exists(vrpath))
            {
                try
                {
                    var parsed = ReadJsonDict(vrpath);
                    var configs = (parsed != null && parsed.ContainsKey("config")) ? parsed["config"] as IEnumerable : null;
                    if (configs != null)
                    {
                        foreach (object item in configs)
                        {
                            string dir = item as string;
                            if (!String.IsNullOrEmpty(dir))
                            {
                                AddUniqueConfigDir(result, seen, dir, allowCreate);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log("Failed reading openvrpaths.vrpath: " + ex.Message);
                }
            }
        }

        // 3. HKCU & HKLM Steam registry paths
        AddUniqueConfigDir(result, seen, ReadSteamConfigFromRegistry(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath", allowCreate), allowCreate);
        AddUniqueConfigDir(result, seen, ReadSteamConfigFromRegistry(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath", allowCreate), allowCreate);
        AddUniqueConfigDir(result, seen, ReadSteamConfigFromRegistry(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath", allowCreate), allowCreate);

        return result;
    }

    private static void AddUniqueConfigDir(List<string> list, HashSet<string> seen, string rawDir, bool allowCreate)
    {
        if (String.IsNullOrEmpty(rawDir))
        {
            return;
        }

        string normalized = TrimTrailingSeparator(SafeNormalizePath(rawDir));
        if (String.IsNullOrEmpty(normalized))
        {
            return;
        }

        if (!Directory.Exists(normalized))
        {
            if (!allowCreate)
            {
                return;
            }
            string parent = Path.GetDirectoryName(normalized);
            if (String.IsNullOrEmpty(parent) || !Directory.Exists(parent))
            {
                return;
            }
        }

        if (seen.Add(normalized))
        {
            list.Add(normalized);
        }
    }

    private static string ReadSteamConfigFromShellCommand()
    {
        try
        {
            using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(@"steam\Shell\Open\Command", false))
            {
                if (key == null)
                {
                    return null;
                }
                string command = key.GetValue("") as string;
                if (String.IsNullOrEmpty(command))
                {
                    return null;
                }

                string steamRoot = null;
                string[] parts = command.Split('"');
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i].Trim();
                    int exeIdx = part.IndexOf("steam.exe", StringComparison.OrdinalIgnoreCase);
                    if (exeIdx >= 0)
                    {
                        string exePath = part.Substring(0, exeIdx + "steam.exe".Length).Trim();
                        steamRoot = Path.GetDirectoryName(exePath);
                        break;
                    }
                }

                if (String.IsNullOrEmpty(steamRoot))
                {
                    int exeIdx = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                    if (exeIdx > 0)
                    {
                        string exePath = command.Substring(0, exeIdx + 4).Trim().Trim('"');
                        steamRoot = Path.GetDirectoryName(exePath);
                    }
                }

                if (String.IsNullOrEmpty(steamRoot) || !Directory.Exists(steamRoot))
                {
                    return null;
                }
                return Path.Combine(steamRoot, "config");
            }
        }
        catch (Exception ex)
        {
            Log("ReadSteamConfigFromShellCommand error: " + ex.Message);
            return null;
        }
    }

    private static string ReadSteamConfigFromRegistry(RegistryHive hive, RegistryView view, string subKey, string valueName, bool allowCreate)
    {
        try
        {
            using (var baseKey = RegistryKey.OpenBaseKey(hive, view))
            using (var key = baseKey.OpenSubKey(subKey))
            {
                string root = key == null ? null : key.GetValue(valueName) as string;
                if (String.IsNullOrEmpty(root))
                {
                    return null;
                }
                string cleanRoot = TrimTrailingSeparator(root.Replace('/', Path.DirectorySeparatorChar));
                if (!Directory.Exists(cleanRoot))
                {
                    return null;
                }
                string configDir = Path.Combine(cleanRoot, "config");
                if (Directory.Exists(configDir) || allowCreate)
                {
                    return TrimTrailingSeparator(configDir);
                }
                return null;
            }
        }
        catch
        {
            return null;
        }
    }

    private static int CheckNoloState()
    {
        if (!IsProcessRunning("NOLO_HOME"))
        {
            return 0;
        }
        return IsProcessRunning("vrserver") ? 2 : 1;
    }

    private static bool IsProcessRunning(string processName)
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
                for (int i = 0; i < procs.Length; i++)
                {
                    procs[i].Dispose();
                }
            }
        }
    }

    private static string FindNoloHomeExe(string hintPath)
    {
        if (!String.IsNullOrEmpty(hintPath) && File.Exists(hintPath))
        {
            return hintPath;
        }

        // 1. From running NOLO_HOME process
        Process[] procs = null;
        try
        {
            procs = Process.GetProcessesByName("NOLO_HOME");
            foreach (Process proc in procs)
            {
                try
                {
                    string exe = proc.MainModule.FileName;
                    if (!String.IsNullOrEmpty(exe) && File.Exists(exe))
                    {
                        return exe;
                    }
                }
                catch
                {
                    // MainModule may throw Win32Exception if running elevated while we are not.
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
                for (int i = 0; i < procs.Length; i++)
                {
                    procs[i].Dispose();
                }
            }
        }

        // 2. From Windows Uninstall registry keys
        string fromReg = FindNoloExeInUninstallRegistry(RegistryHive.LocalMachine, RegistryView.Registry32)
            ?? FindNoloExeInUninstallRegistry(RegistryHive.LocalMachine, RegistryView.Registry64)
            ?? FindNoloExeInUninstallRegistry(RegistryHive.CurrentUser, RegistryView.Default);
        if (!String.IsNullOrEmpty(fromReg))
        {
            return fromReg;
        }

        // 3. From openvrpaths.vrpath external_drivers (e.g., E:\NOLO HOME\NoloAllDrivers\nolo\)
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!String.IsNullOrEmpty(localAppData))
        {
            string vrpath = Path.Combine(localAppData, "openvr", "openvrpaths.vrpath");
            if (File.Exists(vrpath))
            {
                try
                {
                    var parsed = ReadJsonDict(vrpath);
                    var drivers = (parsed != null && parsed.ContainsKey("external_drivers")) ? parsed["external_drivers"] as IEnumerable : null;
                    if (drivers != null)
                    {
                        foreach (object item in drivers)
                        {
                            string dir = TrimTrailingSeparator(item as string);
                            while (!String.IsNullOrEmpty(dir))
                            {
                                string candidate = Path.Combine(dir, "NOLO_HOME.exe");
                                if (File.Exists(candidate))
                                {
                                    return candidate;
                                }
                                string parent = Path.GetDirectoryName(dir);
                                if (String.Equals(parent, dir, StringComparison.OrdinalIgnoreCase))
                                {
                                    break;
                                }
                                dir = parent;
                            }
                        }
                    }
                }
                catch
                {
                }
            }
        }

        // 4. Common install locations
        string[] defaults = new string[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NOLO HOME", "NOLO_HOME.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "NOLO HOME", "NOLO_HOME.exe")
        };
        foreach (string candidate in defaults)
        {
            if (!String.IsNullOrEmpty(candidate) && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string FindNoloExeInUninstallRegistry(RegistryHive hive, RegistryView view)
    {
        try
        {
            using (var baseKey = RegistryKey.OpenBaseKey(hive, view))
            using (var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
            {
                if (uninstall == null)
                {
                    return null;
                }
                foreach (string subName in uninstall.GetSubKeyNames())
                {
                    using (var sub = uninstall.OpenSubKey(subName))
                    {
                        if (sub == null)
                        {
                            continue;
                        }
                        string displayName = sub.GetValue("DisplayName") as string;
                        if (String.IsNullOrEmpty(displayName) ||
                            (displayName.IndexOf("NOLO_HOME", StringComparison.OrdinalIgnoreCase) < 0 &&
                             displayName.IndexOf("NOLO HOME", StringComparison.OrdinalIgnoreCase) < 0))
                        {
                            continue;
                        }
                        string loc = sub.GetValue("InstallLocation") as string;
                        if (!String.IsNullOrEmpty(loc))
                        {
                            string candidate = Path.Combine(TrimTrailingSeparator(loc), "NOLO_HOME.exe");
                            if (File.Exists(candidate))
                            {
                                return candidate;
                            }
                        }
                    }
                }
            }
        }
        catch
        {
        }
        return null;
    }

    private static int RestartNoloHome(string hintPath, bool silent, bool alreadyElevated, bool noElevate)
    {
        string noloExe = FindNoloHomeExe(hintPath);
        bool needElevation = false;

        Process[] procs = null;
        try
        {
            procs = Process.GetProcessesByName("NOLO_HOME");
            foreach (Process proc in procs)
            {
                try
                {
                    if (String.IsNullOrEmpty(noloExe))
                    {
                        try
                        {
                            string modPath = proc.MainModule.FileName;
                            if (!String.IsNullOrEmpty(modPath) && File.Exists(modPath))
                            {
                                noloExe = modPath;
                            }
                        }
                        catch
                        {
                        }
                    }

                    try
                    {
                        proc.CloseMainWindow();
                        proc.WaitForExit(300);
                    }
                    catch
                    {
                    }

                    if (!proc.HasExited)
                    {
                        proc.Kill();
                        proc.WaitForExit(5000);
                    }
                }
                catch (Win32Exception ex)
                {
                    Log("Win32Exception stopping NOLO_HOME: " + ex.Message);
                    needElevation = true;
                }
                catch (UnauthorizedAccessException ex)
                {
                    Log("UnauthorizedAccessException stopping NOLO_HOME: " + ex.Message);
                    needElevation = true;
                }
            }
        }
        finally
        {
            if (procs != null)
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    procs[i].Dispose();
                }
            }
        }

        if (needElevation)
        {
            if (noElevate || alreadyElevated)
            {
                if (!silent)
                {
                    MessageBox.Show(
                        "无法关闭正在以管理员权限运行的 NOLO HOME，请手动右键系统托盘中的 NOLO HOME 图标退出后重新打开。",
                        "CV10 VR Player",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                return 1;
            }

            var retryArgs = new List<string> { "--restart-nolo", "--elevated" };
            if (silent)
            {
                retryArgs.Add("--silent");
            }
            if (!String.IsNullOrEmpty(noloExe))
            {
                retryArgs.Add("--nolo-exe");
                retryArgs.Add(QuoteArg(noloExe));
            }

            try
            {
                string selfExe = Process.GetCurrentProcess().MainModule.FileName;
                var psi = new ProcessStartInfo(selfExe, String.Join(" ", retryArgs.ToArray()))
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Log("Elevating to restart NOLO_HOME: " + selfExe + " " + psi.Arguments);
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
                Log("UAC elevation for NOLO_HOME restart failed/canceled (code=" + ex.NativeErrorCode + "): " + ex.Message);
                if (!silent)
                {
                    string msg = ex.NativeErrorCode == 1223
                        ? "已取消管理员授权，请手动退出并重新打开 NOLO HOME 以刷新应用列表。"
                        : "请求管理员权限重启 NOLO HOME 失败：\n" + ex.Message;
                    MessageBox.Show(msg, "CV10 VR Player", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return 1;
            }
        }

        Thread.Sleep(500);

        if (String.IsNullOrEmpty(noloExe) || !File.Exists(noloExe))
        {
            Log("RestartNoloHome: NOLO_HOME.exe path not found.");
            if (!silent)
            {
                MessageBox.Show(
                    "已关闭旧的 NOLO HOME 进程，但未找到 NOLO_HOME.exe 启动路径，请手动启动 NOLO HOME。",
                    "CV10 VR Player",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            return 1;
        }

        try
        {
            var startInfo = new ProcessStartInfo(noloExe)
            {
                WorkingDirectory = Path.GetDirectoryName(noloExe),
                UseShellExecute = true
            };
            Process.Start(startInfo);
            Log("Relaunched NOLO_HOME: " + noloExe);
            return 0;
        }
        catch (Exception ex)
        {
            Log("Failed relaunching NOLO_HOME (" + noloExe + "): " + ex.Message);
            if (!silent)
            {
                MessageBox.Show("启动 NOLO HOME 失败：\n" + ex.Message, "CV10 VR Player", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return 1;
        }
    }

    private static bool IsAdministrator()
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

    private static string SafeNormalizePath(string path)
    {
        if (String.IsNullOrEmpty(path))
        {
            return "";
        }
        string trimmed = path.Trim().Trim('"');
        try
        {
            return TrimTrailingSeparator(Path.GetFullPath(trimmed));
        }
        catch
        {
            return TrimTrailingSeparator(trimmed.Replace('/', Path.DirectorySeparatorChar));
        }
    }

    private static bool SafePathsEqual(string a, string b)
    {
        string na = SafeNormalizePath(a);
        string nb = SafeNormalizePath(b);
        return !String.IsNullOrEmpty(na) && String.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SafePathIsSameOrUnderDir(string filePath, string dirPath)
    {
        string nf = SafeNormalizePath(filePath);
        string nd = SafeNormalizePath(dirPath);
        if (String.IsNullOrEmpty(nf) || String.IsNullOrEmpty(nd))
        {
            return false;
        }
        if (String.Equals(nf, nd, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        string prefix = nd + Path.DirectorySeparatorChar;
        return nf.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string QuoteArg(string arg)
    {
        if (String.IsNullOrEmpty(arg))
        {
            return "\"\"";
        }
        if (arg.IndexOf(' ') < 0 && arg.IndexOf('"') < 0)
        {
            return arg;
        }
        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }

    private static void BackupCorruptFileOnce(string path)
    {
        try
        {
            string bak = path + ".bak";
            if (File.Exists(path) && !File.Exists(bak))
            {
                File.Copy(path, bak, false);
            }
        }
        catch
        {
        }
    }

    private static string GetLogFilePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "CV10 VR Player", "nolo_register.log");
    }

    private static void Log(string message)
    {
        try
        {
            string logPath = GetLogFilePath();
            string dir = Path.GetDirectoryName(logPath);
            if (!String.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine;
            File.AppendAllText(logPath, line, Utf8NoBom);
        }
        catch
        {
        }
    }

    private static Dictionary<string, object> ReadJsonDict(string path)
    {
        string text = File.ReadAllText(path, Utf8NoBom);
        if (String.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        return serializer.Deserialize<Dictionary<string, object>>(text);
    }

    private static void WriteJsonFile(string path, object data)
    {
        string dir = Path.GetDirectoryName(path);
        if (!String.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
        var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        string compact = serializer.Serialize(data);
        string formatted = FormatJson(compact);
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
                    if (!Char.IsWhiteSpace(ch))
                    {
                        sb.Append(ch);
                    }
                    break;
            }
        }
        return sb.ToString();
    }

    private static int NextNonWhitespace(string text, int index)
    {
        while (index < text.Length && Char.IsWhiteSpace(text[index]))
        {
            index++;
        }
        return index < text.Length ? index : -1;
    }

    private static void AppendIndent(StringBuilder sb, int indent)
    {
        for (int i = 0; i < indent; i++)
        {
            sb.Append("  ");
        }
    }

    private static string TrimTrailingSeparator(string path)
    {
        return String.IsNullOrEmpty(path) ? path : path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
