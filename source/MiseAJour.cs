// Mise a jour : au demarrage, lit version.txt sur le site (version, version minimale, empreinte SHA-256).
// En dessous de la version minimale, la mise a jour est obligatoire. Sans reseau, le lecteur s'ouvre normalement.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

class AppUpdate
{
    static string infoUrl = "https://naiker03.github.io/lecteur-film/version.txt";
    static string fileUrl = "https://github.com/Naiker03/lecteur-film/releases/download/v{0}/Installer-LecteurFilm.exe";
    const long MaxSize = 300L * 1024 * 1024;
    public const string SkipVariable = "LECTEURFILM_SANS_MAJ";

    public Version Latest;
    public bool Required;
    string hash;

    static HttpWebResponse Get(string url, int timeout)
    {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
        r.UserAgent = "LecteurFilm";
        r.Timeout = r.ReadWriteTimeout = timeout;
        return (HttpWebResponse)r.GetResponse();
    }

    // Renvoie null si le lecteur est a jour.
    static AppUpdate Parse(string text, Version mine)
    {
        Match m = Regex.Match(text, @"\A(\d{1,4}(?:\.\d{1,4}){1,3})\s+(\d{1,4}(?:\.\d{1,4}){1,3})\s+([0-9a-f]{64})\s*\z");
        if (!m.Success) throw new FormatException("version.txt");
        AppUpdate u = new AppUpdate();
        u.Latest = new Version(m.Groups[1].Value);
        u.Required = mine < new Version(m.Groups[2].Value);
        u.hash = m.Groups[3].Value;
        return u.Latest > mine ? u : null;
    }

    // "none" n'est fourni que pour une verification demandee par l'utilisateur : vrai = a jour, faux = echec.
    public static void Check(Form owner, Action<AppUpdate> found, Action<bool> none)
    {
        if (none == null && Environment.GetEnvironmentVariable(SkipVariable) != null) return;
        Thread t = new Thread(delegate()
        {
            AppUpdate u = null;
            bool ok = false;
            try
            {
                using (HttpWebResponse r = Get(infoUrl, 8000))
                using (StreamReader s = new StreamReader(r.GetResponseStream()))
                {
                    char[] c = new char[300];
                    u = Parse(new string(c, 0, s.ReadBlock(c, 0, c.Length)), new Version(Installation.Version));
                }
                ok = true;
            }
            catch (Exception) { } // hors ligne ou site indisponible : on reessaiera au prochain demarrage
            try
            {
                if (u != null) owner.BeginInvoke((Action)delegate { found(u); });
                else if (none != null) owner.BeginInvoke((Action)delegate { none(ok); });
            }
            catch (InvalidOperationException) { } // lecteur ferme entre-temps
        });
        t.IsBackground = true;
        t.Start();
    }

    // Telecharge puis verifie l'empreinte : un fichier different n'est jamais lance.
    public string Download(string folder, Action<int> progress, Func<bool> cancelled)
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "Installer-LecteurFilm.exe");
        using (HttpWebResponse r = Get(string.Format(fileUrl, Latest), 30000))
        using (Stream s = r.GetResponseStream())
        using (FileStream f = File.Create(file))
        {
            byte[] b = new byte[81920];
            long total = r.ContentLength, sum = 0;
            for (int n; (n = s.Read(b, 0, b.Length)) > 0; )
            {
                if (cancelled()) return null;
                if ((sum += n) > MaxSize) throw new InvalidDataException("size");
                f.Write(b, 0, n);
                if (total > 0) progress((int)(sum * 100 / total));
            }
        }
        using (SHA256 sha = SHA256.Create())
        using (FileStream f = File.OpenRead(file))
            if (BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant() == hash) return file;
        File.Delete(file);
        throw new InvalidDataException("SHA-256");
    }

    public static void Launch(string file, string film)
    {
        ProcessStartInfo i = new ProcessStartInfo(file, "/maj " + Process.GetCurrentProcess().Id + (film == null ? "" : " \"" + film + "\""));
        i.UseShellExecute = false;
        Process.Start(i);
    }
}

// Resultat : OK = installateur lance, Ignore = continuer, Abort = quitter.
class UpdateForm : Form
{
    readonly Button go = new Button(), other = new Button();
    readonly Label text = new Label();
    readonly ProgressBar bar = new ProgressBar();
    readonly AppUpdate update;
    readonly string folder, film;
    DialogResult otherResult;
    volatile bool cancelled;

    public UpdateForm(AppUpdate update, string folder, string film, float scale)
    {
        this.update = update;
        this.folder = folder;
        this.film = film;
        Func<int, int> S = delegate(int v) { return (int)Math.Round(v * scale); };
        AutoScaleMode = AutoScaleMode.None;
        Text = "Lecteur Film";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(S(460), S(236));
        Font = new Font("Segoe UI", 10f);
        text.SetBounds(S(20), S(18), S(420), S(140));
        text.Text = string.Format(L.T("updavail"), update.Latest, Installation.Version) + (update.Required ? "\n\n" + L.T("updmust") : "");
        bar.SetBounds(S(20), S(60), S(420), S(16));
        bar.Visible = false;
        go.SetBounds(S(235), S(182), S(205), S(36));
        go.Text = L.T("updgo");
        go.Click += delegate { Start(); };
        other.SetBounds(S(20), S(182), S(205), S(36));
        SetOther(update.Required ? "updquit" : "updlater", update.Required ? DialogResult.Abort : DialogResult.Ignore);
        other.Click += delegate { DialogResult = otherResult; };
        Controls.AddRange(new Control[] { bar, text, go, other });
        AcceptButton = go;
        FormClosing += delegate
        {
            cancelled = true;
            if (DialogResult == DialogResult.Cancel || DialogResult == DialogResult.None) DialogResult = otherResult;
        };
    }

    void SetOther(string key, DialogResult result) { other.Text = L.T(key); otherResult = result; }

    void Start()
    {
        go.Enabled = false;
        bar.Value = 0;
        bar.Visible = true;
        text.Text = L.T("upddown");
        Thread t = new Thread(delegate()
        {
            string file = null, error = null;
            try
            {
                file = update.Download(folder, delegate(int p) { Post(delegate { bar.Value = Math.Min(100, p); }); }, delegate { return cancelled; });
            }
            catch (Exception e) { error = e.Message; }
            Post(delegate
            {
                if (cancelled) return;
                if (error == null)
                {
                    try { AppUpdate.Launch(file, film); DialogResult = DialogResult.OK; return; }
                    catch (Exception e) { error = e.Message; }
                }
                // Une panne ne doit jamais empecher de regarder un film, meme si la mise a jour est obligatoire.
                text.Text = string.Format(L.T("updfail"), error);
                bar.Visible = false;
                go.Enabled = true;
                go.Text = L.T("retry");
                SetOther("updskip", DialogResult.Ignore);
            });
        });
        t.IsBackground = true;
        t.Start();
    }

    void Post(Action a) { try { BeginInvoke(a); } catch (InvalidOperationException) { } }
}
