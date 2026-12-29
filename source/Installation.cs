// Installation pour l'utilisateur courant (sans droits administrateur) et desinstallation.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class Installation
{
    public static readonly string[] Extensions = { ".mkv", ".mp4", ".avi", ".mov", ".m4v", ".ts", ".m2ts", ".webm", ".wmv", ".mpg", ".mpeg", ".flv" };
    public const string Version = "1.7.2";
    const string ProgId = "LecteurFilm.Video", AppName = "Lector Film", OldName = "Lecteur Film", ExeName = "LecteurFilm.exe", DllName = "libmpv-2.dll", LicenceName = "LICENCE.txt";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LecteurFilm";
    const string AppPathKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\" + ExeName;

    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "LecteurFilm");
    public static readonly string Exe = Path.Combine(Folder, ExeName);
    static readonly string StartLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
    static readonly string DesktopLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");

    // Raccourcis crees avant la 1.7.2, quand l'application s'appelait encore "Lecteur Film".
    static string OldLink(string link) { return Path.Combine(Path.GetDirectoryName(link), OldName + ".lnk"); }

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int evt, uint flags, IntPtr a, IntPtr b);

    static void Set(string key, string name, object value)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue(name, value);
    }

    // .ts est aussi l'extension des fichiers TypeScript : le lecteur les ouvre, mais ne s'y associe pas.
    static bool Associated(string ext) { return ext != ".ts"; }

    public static void Register(bool desktop)
    {
        string command = "\"" + Exe + "\" \"%1\"", icon = "\"" + Exe + "\",0";
        const string classes = @"Software\Classes\", caps = @"Software\LecteurFilm\Capabilities";

        Set(classes + ProgId, "", "Vidéo (Lector Film)");
        Set(classes + ProgId + @"\DefaultIcon", "", icon);
        Set(classes + ProgId + @"\shell\open\command", "", command);
        Set(classes + @"Applications\" + ExeName, "FriendlyAppName", AppName);
        Set(classes + @"Applications\" + ExeName + @"\DefaultIcon", "", icon);
        Set(classes + @"Applications\" + ExeName + @"\shell\open\command", "", command);
        Set(caps, "ApplicationName", AppName);
        Set(caps, "ApplicationDescription", "Lecteur vidéo avec partage Wi-Fi");
        Set(caps, "ApplicationIcon", icon);
        foreach (string ext in Extensions)
        {
            if (!Associated(ext)) continue;
            Set(classes + ext + @"\OpenWithProgids", ProgId, "");
            Set(classes + @"Applications\" + ExeName + @"\SupportedTypes", ext, "");
            Set(caps + @"\FileAssociations", ext, ProgId);
        }
        Set(@"Software\RegisteredApplications", "LecteurFilm", caps);
        Set(AppPathKey, "", Exe);

        Set(UninstallKey, "DisplayName", AppName);
        Set(UninstallKey, "DisplayIcon", icon);
        Set(UninstallKey, "DisplayVersion", Version);
        Set(UninstallKey, "Publisher", AppName);
        Set(UninstallKey, "InstallLocation", Folder);
        Set(UninstallKey, "UninstallString", "\"" + Exe + "\" /desinstaller");
        Set(UninstallKey, "EstimatedSize", 120500);
        Set(UninstallKey, "NoModify", 1);
        Set(UninstallKey, "NoRepair", 1);

        PlaceLink(StartLink, true);
        PlaceLink(DesktopLink, desktop);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    static void PlaceLink(string link, bool wanted)
    {
        string old = OldLink(link);
        bool renamed = File.Exists(old);
        if (wanted || renamed) Shortcut(link);
        if (renamed) File.Delete(old);
    }

    static void Shortcut(string link)
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        object s = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
        Type st = s.GetType();
        st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, s, new object[] { Exe });
        st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, s, new object[] { Folder });
        st.InvokeMember("Description", BindingFlags.SetProperty, null, s, new object[] { AppName });
        st.InvokeMember("Save", BindingFlags.InvokeMethod, null, s, null);
    }

    static void Unregister()
    {
        RegistryKey u = Registry.CurrentUser;
        const string classes = @"Software\Classes\";
        foreach (string key in new[] { classes + ProgId, classes + @"Applications\" + ExeName, @"Software\LecteurFilm", UninstallKey, AppPathKey })
            u.DeleteSubKeyTree(key, false);
        foreach (string ext in Extensions)
            using (RegistryKey k = u.OpenSubKey(classes + ext + @"\OpenWithProgids", true)) if (k != null) k.DeleteValue(ProgId, false);
        using (RegistryKey k = u.OpenSubKey(@"Software\RegisteredApplications", true)) if (k != null) k.DeleteValue("LecteurFilm", false);
        foreach (string link in new[] { StartLink, DesktopLink }) { File.Delete(link); File.Delete(OldLink(link)); }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    public static bool PlayerRunning()
    {
        int me = Process.GetCurrentProcess().Id;
        foreach (Process p in Process.GetProcessesByName("LecteurFilm")) if (p.Id != me) return true;
        return false;
    }

    public static void Uninstall(bool silent)
    {
        while (PlayerRunning())
        {
            if (silent) { Environment.ExitCode = 2; return; }
            if (MessageBox.Show(L.T("closefirst"), AppName, MessageBoxButtons.RetryCancel, MessageBoxIcon.Information) == DialogResult.Cancel) return;
        }
        if (!silent && MessageBox.Show(L.T("unask"), AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Unregister();
        // Un programme ne peut pas se supprimer lui-meme : cmd efface nos deux fichiers juste apres la fermeture,
        // puis le dossier seulement s'il est vide.
        if (File.Exists(Exe))
        {
            ProcessStartInfo i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/d /c ping -n 3 127.0.0.1 >nul & del \"" + Exe + "\" \"" + Path.Combine(Folder, DllName) + "\" \"" + Path.Combine(Folder, LicenceName) + "\" & rmdir \"" + Folder + "\"");
            i.WindowStyle = ProcessWindowStyle.Hidden;
            i.CreateNoWindow = true;
            i.UseShellExecute = false;
            i.WorkingDirectory = Environment.SystemDirectory;
            Process.Start(i);
        }
        if (!silent) MessageBox.Show(L.T("undone"), AppName);
    }
}
