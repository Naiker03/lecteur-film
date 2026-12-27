// Installateur : contient le lecteur et libmpv en ressources.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

class SetupForm : Form
{
    readonly Button go = new Button();
    readonly CheckBox desktop = new CheckBox();
    readonly Label text = new Label();
    readonly ProgressBar bar = new ProgressBar();
    bool done;

    SetupForm()
    {
        float scale;
        using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
        Func<int, int> S = delegate(int v) { return (int)Math.Round(v * scale); };
        AutoScaleMode = AutoScaleMode.None;
        Text = L.T("setup");
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(460), S(200));
        Font = new Font("Segoe UI", 10f);
        text.SetBounds(S(20), S(18), S(420), S(110));
        text.Text = L.T("setupintro");
        desktop.SetBounds(S(20), S(110), S(420), S(26));
        desktop.Text = L.T("desktop");
        desktop.Checked = true;
        bar.SetBounds(S(20), S(112), S(420), S(18));
        bar.Style = ProgressBarStyle.Marquee;
        bar.Visible = false;
        go.SetBounds(S(230), S(144), S(210), S(36));
        go.Text = L.T("install");
        go.Click += delegate { if (done) { ChooseDefault(); Close(); } else Start(); };
        Controls.AddRange(new Control[] { text, desktop, bar, go });
        AcceptButton = go;
    }

    static void ChooseDefault()
    {
        // Windows impose que ce choix soit fait par l'utilisateur dans les Parametres.
        Process.Start("ms-settings:defaultapps?registeredAppUser=LecteurFilm");
    }

    void Start()
    {
        if (Installation.PlayerRunning()) { MessageBox.Show(this, L.T("closefirst"), Text); return; }
        go.Enabled = false;
        desktop.Visible = false;
        bar.Visible = true;
        text.Text = L.T("installing");
        bool link = desktop.Checked;
        Thread t = new Thread(delegate()
        {
            string error = null;
            try { Install(link); } catch (Exception e) { error = e.Message; }
            BeginInvoke((Action)delegate
            {
                bar.Visible = false;
                go.Enabled = true;
                if (error != null) { text.Text = L.T("failed") + " " + error; go.Text = L.T("retry"); return; }
                done = true;
                go.Text = L.T("setdefault");
                text.Text = L.T("done");
            });
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
    }

    static void Extract(string resource, string target, bool compressed)
    {
        string temp = target + ".nouveau";
        using (Stream r = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
        using (Stream s = compressed ? new GZipStream(r, CompressionMode.Decompress) : r)
        using (FileStream f = File.Create(temp)) s.CopyTo(f);
        if (File.Exists(target)) File.Delete(target);
        File.Move(temp, target);
    }

    static void Install(bool link)
    {
        Directory.CreateDirectory(Installation.Folder);
        Extract("libmpv", Path.Combine(Installation.Folder, "libmpv-2.dll"), true);
        Extract("licence", Path.Combine(Installation.Folder, "LICENCE.txt"), false);
        Extract("lecteur", Installation.Exe, false);
        Installation.Register(link);
    }

    // Lance par le lecteur : attend sa fermeture, installe, puis le rouvre avec le meme film.
    static int UpdatePlayer(string pid, string film)
    {
        string error = null;
        try
        {
            try { using (Process p = Process.GetProcessById(int.Parse(pid))) p.WaitForExit(30000); }
            catch (ArgumentException) { } // deja ferme
            if (Installation.PlayerRunning()) throw new InvalidOperationException(L.T("closefirst"));
            for (int i = 0; ; i++)
            {
                // Un antivirus peut garder les fichiers ouverts un instant.
                try { Install(false); break; }
                catch (IOException) { if (i == 9) throw; }
                catch (UnauthorizedAccessException) { if (i == 9) throw; }
                Thread.Sleep(500);
            }
        }
        catch (Exception e) { error = e.Message; }
        if (error != null) MessageBox.Show(L.T("failed") + " " + error, L.T("setup"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        if (File.Exists(Installation.Exe))
        {
            ProcessStartInfo s = new ProcessStartInfo(Installation.Exe, film == null ? "" : "\"" + film + "\"");
            s.UseShellExecute = false;
            s.WorkingDirectory = Installation.Folder;
            if (error != null) s.EnvironmentVariables["LECTEURFILM_SANS_MAJ"] = "1"; // pas de boucle apres un echec
            Process.Start(s);
        }
        return error == null ? 0 : 1;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "/silencieux")
        {
            if (Installation.PlayerRunning()) return 2;
            Install(args.Length < 2 || args[1] != "/sansbureau");
            return 0;
        }
        Application.EnableVisualStyles();
        if (args.Length > 1 && args[0] == "/maj") return UpdatePlayer(args[1], args.Length > 2 ? args[2] : null);
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupForm());
        return 0;
    }
}
