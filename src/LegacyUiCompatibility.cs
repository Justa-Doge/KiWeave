using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;

namespace FunctionRowRemapper;

internal static class Program
{
    internal static bool IsElevated()
    {
        try { using WindowsIdentity identity = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator); }
        catch { return false; }
    }

    internal static bool RequestElevatedNetworkChange(bool enabled)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--elevated-network " + (enabled ? "on" : "off")) { UseShellExecute = true, Verb = "runas" });
            process?.WaitForExit();
            return process != null && process.ExitCode == 0;
        }
        catch { return false; }
    }

    internal static Icon AppIcon()
    {
        using Stream? stream = typeof(Program).Assembly.GetManifestResourceStream("KiWeave.AppIcon");
        if (stream != null) using (var icon = new Icon(stream)) return (Icon)icon.Clone();
        return Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
    }

    internal static Icon TrayIcon() => AppIcon();
}
