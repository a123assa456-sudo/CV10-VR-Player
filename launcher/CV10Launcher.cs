using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class CV10Launcher
{
    [STAThread]
    private static int Main()
    {
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        var player = Path.Combine(folder, "CV10Player.exe");
        var pack = Path.Combine(folder, "player.pck");
        if (!File.Exists(player) || !File.Exists(pack))
        {
            MessageBox.Show("播放器文件缺失，请检查 portable 文件夹。", "CV10 VR Player");
            return 1;
        }

        try
        {
            var launch = new ProcessStartInfo(player, "--main-pack \"" + pack + "\"")
            {
                UseShellExecute = false,
                WorkingDirectory = folder
            };

            using (var registry = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var openXr = registry.OpenSubKey(@"SOFTWARE\Khronos\OpenXR\1"))
            {
                var runtime = openXr == null ? null : openXr.GetValue("ActiveRuntime") as string;
                if (String.Equals(Path.GetFileName(runtime), "steamxr_win64.json", StringComparison.OrdinalIgnoreCase))
                {
                    var command = Path.Combine(Path.GetDirectoryName(runtime), "bin", "win64", "vrcmd.exe");
                    if (File.Exists(command))
                    {
                        launch.EnvironmentVariables["CV10_STEAMVR_VRCMD"] = command;
                    }
                }
            }

            using (var process = Process.Start(launch))
            {
                return process == null ? 1 : 0;
            }
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "CV10 VR Player");
            return 1;
        }
    }
}
