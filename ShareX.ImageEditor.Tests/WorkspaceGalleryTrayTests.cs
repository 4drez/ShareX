// SPDX-License-Identifier: GPL-3.0-or-later

using ShareX.Platform.Windows;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace ShareX.ImageEditor.Tests;

[Collection("Windows application verification")]
public sealed class WorkspaceGalleryTrayTests
{
    [WindowsApplicationSmokeFact]
    public async Task TrayDoubleClickKeepsTheCompactGalleryEvenWithTheLegacyAction()
    {
        if (!OperatingSystem.IsWindows()) return;
        using WindowsApplicationSmokeTests.ApplicationFiles files = new();
        File.WriteAllText(Path.Combine(files.SettingsPath, "ApplicationConfig.json"), """
            {
              "ShowStartScreen": false, "ShowIconPackPrompt": false, "AutoCheckUpdate": false,
              "ShowTray": true, "DisableUpload": true, "DisableHotkeys": true,
              "OpenWorkspaceGalleryOnClick": true, "TrayLeftDoubleClickAction": "OpenMainWindow"
            }
            """);
        using Process app = Assert.IsType<Process>(Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(files.DirectoryPath, "ShareX.exe"),
            WorkingDirectory = files.DirectoryPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            Arguments = "-portable -multi -silent -NoHotkeys"
        }));
        IntPtr tray = IntPtr.Zero;
        try
        {
            for (int i = 0; i < 400 && !app.HasExited; i++)
            {
                tray = Windows(app.Id).FirstOrDefault(w => w.Title == "ShareX - Tray").Handle;
                if (tray != IntPtr.Zero) break;
                await Task.Delay(50);
            }
            Assert.NotEqual(IntPtr.Zero, tray);
            Assert.True(app.WaitForInputIdle(10000));
            void DoubleClick()
            {
                // Native left button down, up, double-click, up. Only target this isolated instance.
                foreach (int message in new[] { 0x201, 0x202, 0x203, 0x202 })
                    Assert.True(PostMessage(tray, WindowsTraySession.CallbackMessage, 1, message));
            }
            DoubleClick();
            for (int i = 0; i < 200 && !Windows(app.Id).Any(w => w.Title == "ShareX · Galería" && IsWindowVisible(w.Handle)); i++)
                await Task.Delay(50);
            var gallery = Assert.Single(Windows(app.Id), w => w.Title == "ShareX · Galería" && IsWindowVisible(w.Handle));
            DoubleClick();
            DoubleClick();
            await Task.Delay((int)GetDoubleClickTime() + 200);
            var visible = Windows(app.Id).Where(w => IsWindowVisible(w.Handle) && w.Title.StartsWith("ShareX")).ToArray();
            Assert.Equal(gallery.Handle, Assert.Single(visible).Handle);
        }
        finally
        {
            if (tray != IntPtr.Zero && !app.HasExited) PostMessage(tray, 0x10, 0, 0);
            if (!app.HasExited && !app.WaitForExit(5000))
            {
                app.Kill(entireProcessTree: true);
                await app.WaitForExitAsync();
            }
        }
    }

    private static List<(IntPtr Handle, string Title)> Windows(int processId)
    {
        List<(IntPtr, string)> result = [];
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out int id);
            if (id == processId)
            {
                StringBuilder title = new(256);
                GetWindowText(window, title, title.Capacity);
                result.Add((window, title.ToString()));
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private delegate bool EnumCallback(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr window, uint message, nint id, nint value);
}
