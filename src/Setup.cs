using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

// Per-user installer, no admin rights. The same file, copied next to the app, is the uninstaller.
static class Setup
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Typefix";
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Typefix");
    static readonly string Exe = Path.Combine(Dir, "Typefix.exe"), Remover = Path.Combine(Dir, "Uninstall.exe"), Harper = Path.Combine(Dir, "harper-ls.exe"), License = Path.Combine(Dir, "HARPER-LICENSE.txt");
    static readonly string Link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Typefix.lnk");

    [STAThread]
    static int Main(string[] args)
    {
        bool quiet = args.Contains("/S");
        try
        {
            if (args.Contains("/uninstall")) Uninstall(quiet); else Install(quiet);
            return 0;
        }
        catch (Exception e)
        {
            if (!quiet) MessageBox.Show(e.Message, "Typefix", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    static void Install(bool quiet)
    {
        if (!quiet && MessageBox.Show("Install Typefix for your account?\n\n" + Dir, "Typefix", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        CloseApp();
        Directory.CreateDirectory(Dir);
        using (var from = Assembly.GetExecutingAssembly().GetManifestResourceStream("Typefix.exe"))
        using (var to = File.Create(Exe)) from.CopyTo(to);
        using (var zip = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("harper-ls.zip")))
        using (var from = zip.GetEntry("harper-ls.exe").Open())
        using (var to = File.Create(Harper)) from.CopyTo(to);
        using (var from = Assembly.GetExecutingAssembly().GetManifestResourceStream("HARPER-LICENSE.txt"))
        using (var to = File.Create(License)) from.CopyTo(to);
        string me = Application.ExecutablePath;
        if (!me.Equals(Remover, StringComparison.OrdinalIgnoreCase)) File.Copy(me, Remover, true);

        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link = shell.CreateShortcut(Link);
        link.TargetPath = Exe;
        link.Save();
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "Typefix");
            k.SetValue("DisplayVersion", Application.ProductVersion);
            k.SetValue("DisplayIcon", Exe);
            k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", "\"" + Remover + "\" /uninstall");
            k.SetValue("QuietUninstallString", "\"" + Remover + "\" /uninstall /S");
            k.SetValue("NoModify", 1);
            k.SetValue("NoRepair", 1);
        }
        if (!quiet) Process.Start(Exe);
    }

    static void Uninstall(bool quiet)
    {
        if (!quiet && MessageBox.Show("Remove Typefix and its settings?", "Typefix", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        CloseApp();
        File.Delete(Exe);
        File.Delete(Harper);
        File.Delete(License);
        File.Delete(Link);
        using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) k.DeleteValue("Typefix", false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Typefix", false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        // A running program cannot delete itself; rd without /s only removes the folder when it is empty.
        Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + Remover + "\" & rd \"" + Dir + "\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }

    // Only the installed copy, found by its path.
    static void CloseApp()
    {
        foreach (var p in Process.GetProcessesByName("Typefix").Concat(Process.GetProcessesByName("harper-ls")))
            using (p)
                if (Path.GetDirectoryName(p.MainModule.FileName).Equals(Dir, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); }
    }
}
