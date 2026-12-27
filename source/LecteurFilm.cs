// LecteurFilm : petit lecteur video base sur libmpv.
// Compile avec le compilateur C# fourni avec Windows (voir compiler.bat).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class Native
{
    const string Mpv = "libmpv-2.dll";
    const CallingConvention C = CallingConvention.Cdecl;

    [DllImport(Mpv, CallingConvention = C)] public static extern IntPtr mpv_create();
    [DllImport(Mpv, CallingConvention = C)] public static extern int mpv_initialize(IntPtr h);
    [DllImport(Mpv, CallingConvention = C)] public static extern void mpv_terminate_destroy(IntPtr h);
    [DllImport(Mpv, CallingConvention = C)] public static extern int mpv_set_option_string(IntPtr h, byte[] name, byte[] value);
    [DllImport(Mpv, CallingConvention = C)] public static extern int mpv_command_async(IntPtr h, ulong id, IntPtr[] args);
    [DllImport(Mpv, CallingConvention = C)] public static extern int mpv_observe_property(IntPtr h, ulong id, byte[] name, int format);
    [DllImport(Mpv, CallingConvention = C)] public static extern IntPtr mpv_wait_event(IntPtr h, double timeout);
    [DllImport(Mpv, CallingConvention = C)] public static extern IntPtr mpv_error_string(int error);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] public static extern bool EnableWindow(IntPtr h, bool enable);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    [StructLayout(LayoutKind.Sequential)] public struct Event { public int Id; public int Error; public ulong UserData; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] public struct Property { public IntPtr Name; public int Format; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] public struct EndFile { public int Reason; public int Error; }

    public static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }

    public static string FromUtf8(IntPtr p)
    {
        if (p == IntPtr.Zero) return null;
        int n = 0;
        while (Marshal.ReadByte(p, n) != 0) n++;
        byte[] b = new byte[n];
        Marshal.Copy(p, b, 0, n);
        return Encoding.UTF8.GetString(b);
    }
}

// Moteur de lecture. Tous les appels sont asynchrones : l'interface n'attend jamais le decodeur.
class Player
{
    const int FmtString = 1, FmtFlag = 3, FmtDouble = 5;
    readonly IntPtr handle;
    readonly Control ui;

    public event Action<string, object> PropertyChanged;
    public event Action<string> LoadFailed;
    public event Action Closed;

    public Player(Control ui, IntPtr window, IEnumerable<KeyValuePair<string, string>> options)
    {
        this.ui = ui;
        handle = Native.mpv_create();
        if (handle == IntPtr.Zero) throw new Exception(L.T("engine"));
        Option("wid", window.ToInt64().ToString(CultureInfo.InvariantCulture));
        foreach (KeyValuePair<string, string> o in options) Option(o.Key, o.Value);
        int err = Native.mpv_initialize(handle);
        if (err < 0) throw new Exception(L.T("engine") + "\n" + Native.FromUtf8(Native.mpv_error_string(err)));

        foreach (string p in new[] { "time-pos", "duration", "volume" }) Observe(p, FmtDouble);
        foreach (string p in new[] { "pause", "mute", "eof-reached" }) Observe(p, FmtFlag);
        foreach (string p in new[] { "track-list", "media-title", "mpv-version" }) Observe(p, FmtString);

        Thread t = new Thread(EventLoop);
        t.IsBackground = true;
        t.Start();
    }

    void Option(string name, string value)
    {
        int err = Native.mpv_set_option_string(handle, Native.Utf8(name), Native.Utf8(value));
        if (err < 0) System.Diagnostics.Trace.WriteLine("option " + name + " : " + err);
    }

    void Observe(string name, int format) { Native.mpv_observe_property(handle, 0, Native.Utf8(name), format); }

    public void Command(params string[] args)
    {
        IntPtr[] p = new IntPtr[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                byte[] b = Native.Utf8(args[i]);
                p[i] = Marshal.AllocHGlobal(b.Length);
                Marshal.Copy(b, 0, p[i], b.Length);
            }
            Native.mpv_command_async(handle, 0, p);
        }
        finally { foreach (IntPtr x in p) if (x != IntPtr.Zero) Marshal.FreeHGlobal(x); }
    }

    void Post(Action a)
    {
        try { ui.BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    void EventLoop()
    {
        while (true)
        {
            Native.Event e = (Native.Event)Marshal.PtrToStructure(Native.mpv_wait_event(handle, -1), typeof(Native.Event));
            if (e.Id == 1) break; // arret du moteur
            if (e.Id == 7) // fin de fichier
            {
                Native.EndFile end = (Native.EndFile)Marshal.PtrToStructure(e.Data, typeof(Native.EndFile));
                if (end.Reason == 4)
                {
                    string msg = Native.FromUtf8(Native.mpv_error_string(end.Error));
                    Post(delegate { LoadFailed(msg); });
                }
            }
            else if (e.Id == 22) // propriete modifiee
            {
                Native.Property p = (Native.Property)Marshal.PtrToStructure(e.Data, typeof(Native.Property));
                string name = Native.FromUtf8(p.Name);
                object value = null;
                if (p.Format == FmtDouble) value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p.Data));
                else if (p.Format == FmtFlag) value = Marshal.ReadInt32(p.Data) != 0;
                else if (p.Format == FmtString) value = Native.FromUtf8(Marshal.ReadIntPtr(p.Data));
                Post(delegate { PropertyChanged(name, value); });
            }
        }
        Native.mpv_terminate_destroy(handle);
        Post(delegate { Closed(); });
    }
}

class Slider : Control
{
    public double Maximum = 1;
    double value;
    public bool Dragging { get; private set; }
    public event Action<double, bool> Changed; // valeur, relachement de la souris
    public Func<double, string> Hint;
    readonly ToolTip tip = new ToolTip();
    int lastTipX = -1;

    public Slider()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Cursor = Cursors.Hand;
    }

    public double Value
    {
        get { return value; }
        set { if (!Dragging && value != this.value) { this.value = value; Invalidate(); } }
    }

    int Knob { get { return Height / 4; } }

    double At(int x) { return Math.Max(0, Math.Min(1, (x - Knob) / (double)Math.Max(1, Width - 2 * Knob))) * Maximum; }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int k = Knob, h = Math.Max(3, Height / 6), y = Height / 2;
        float w = Width - 2 * k;
        float pos = Maximum > 0 ? (float)(Math.Max(0, Math.Min(1, value / Maximum)) * w) : 0;
        using (Brush b = new SolidBrush(Color.FromArgb(75, 75, 80))) g.FillRectangle(b, k, y - h / 2f, w, h);
        using (Brush b = new SolidBrush(Color.FromArgb(255, 136, 0)))
        {
            g.FillRectangle(b, k, y - h / 2f, pos, h);
            g.FillEllipse(b, pos, y - k, 2 * k, 2 * k);
        }
    }

    void Set(int x, bool done) { value = At(x); Invalidate(); if (Changed != null) Changed(value, done); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Dragging = true; Set(e.X, false); } }
    protected override void OnMouseUp(MouseEventArgs e) { if (Dragging) { Dragging = false; Set(e.X, true); } }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (e.X == lastTipX) return;
        lastTipX = e.X;
        if (Dragging) Set(e.X, false);
        if (Hint != null) tip.Show(Hint(At(e.X)), this, e.X - 20, -Height - 8);
    }
    protected override void OnMouseLeave(EventArgs e) { tip.Hide(this); lastTipX = -1; }
}

class IconButton : Button
{
    public IconButton(string glyph, float size)
    {
        SetStyle(ControlStyles.Selectable, false);
        Text = glyph;
        Font = new Font("Segoe MDL2 Assets", size);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Color.FromArgb(60, 60, 66);
        ForeColor = Color.White;
        TabStop = false;
    }
}

// Fenetre flottante qui porte la barre de controle en plein ecran.
class OverlayForm : Form
{
    public Func<Keys, bool> KeyHandler;
    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override bool ProcessCmdKey(ref Message m, Keys k) { return KeyHandler(k) || base.ProcessCmdKey(ref m, k); }
}

class MainForm : Form
{
    static readonly string[] Extensions = Installation.Extensions;
    static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LecteurFilm");
    const string Play = "\uE768", Pause = "\uE769";

    readonly Panel video = new Panel();
    readonly Panel bar = new Panel();
    readonly Slider seek = new Slider(), volume = new Slider();
    readonly Label time = new Label(), total = new Label();
    readonly OverlayForm overlay = new OverlayForm();
    readonly ToolTip tips = new ToolTip();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly float scale;
    IconButton btnOpen, btnBack, btnPlay, btnFwd, btnAudio, btnSubs, btnMute, btnFull, btnFormat, btnShare, btnImage, btnLang, btnMenu;

    Player player;
    readonly string firstFile;
    readonly List<KeyValuePair<string, string>> extra = new List<KeyValuePair<string, string>>();
    const int FormatCount = 3;
    int format;
    double savedPos;
    DateTime lastSave = DateTime.Now;
    string current, tracks;
    double pos, duration, vol = 100;
    bool paused, muted, eof, fullscreen, closing, closed, cursorHidden;
    FormWindowState oldState;
    Rectangle oldBounds;
    Point lastMouse;
    DateTime lastMove = DateTime.Now, lastSeek = DateTime.MinValue;

    public MainForm(string[] args)
    {
        foreach (string a in args)
        {
            int eq = a.IndexOf('=');
            if (a.StartsWith("--") && eq > 2) extra.Add(new KeyValuePair<string, string>(a.Substring(2, eq - 2), a.Substring(eq + 1)));
            else if (firstFile == null) firstFile = a;
        }

        using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
        AutoScaleMode = AutoScaleMode.None;
        Text = "Lecteur Film";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = Color.Black;
        ClientSize = new Size(S(1100), S(690));
        MinimumSize = new Size(S(760), S(360));
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        video.Dock = DockStyle.Fill;
        video.BackColor = Color.Black;
        video.Paint += PaintWelcome;
        video.Resize += delegate { video.Invalidate(); };
        video.MouseDoubleClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left && current != null) ToggleFullscreen(); };
        video.MouseClick += delegate(object s, MouseEventArgs e) { if (current == null && e.Button == MouseButtons.Left) OpenDialog(); };

        BuildBar();
        Controls.Add(video);
        Controls.Add(bar);

        overlay.BackColor = bar.BackColor;
        overlay.KeyHandler = HandleKey;
        overlay.MouseWheel += delegate(object s, MouseEventArgs e) { AddVolume(Math.Sign(e.Delta) * 5); };

        DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
        DragDrop += delegate(object s, DragEventArgs e)
        {
            string f = ((string[])e.Data.GetData(DataFormats.FileDrop))[0];
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (current != null && (ext == ".srt" || ext == ".ass" || ext == ".sub" || ext == ".sup")) player.Command("sub-add", f, "select");
            else Open(f);
        };

        timer.Interval = 100;
        timer.Tick += Tick;
    }

    int S(int v) { return (int)Math.Round(v * scale); }

    // Info-bulle : "cle de traduction|raccourci clavier".
    readonly Dictionary<Control, string> hints = new Dictionary<Control, string>();

    void UpdateTexts()
    {
        foreach (KeyValuePair<Control, string> h in hints)
        {
            string[] p = h.Value.Split('|');
            string shortcut = p.Length < 2 ? "" : " (" + (p[1] == "Space" && L.Current == "fr" ? "Espace" : p[1]) + ")";
            tips.SetToolTip(h.Key, L.T(p[0]) + shortcut);
        }
        if (shareForm != null) { shareForm.Close(); ShowShare(); }
        if (imageForm != null) { imageForm.Close(); ShowImage(); }
        video.Invalidate();
    }

    void LanguageMenu()
    {
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Font = new Font("Segoe UI", 10f);
        List<string> codes = new List<string>(L.Codes);
        codes.Insert(0, "");
        foreach (string c in codes)
        {
            string code = c;
            ToolStripMenuItem item = new ToolStripMenuItem(code == "" ? L.T("langauto") : L.Names[code]);
            item.Checked = L.Choice == code;
            item.Click += delegate { L.Choose(code); UpdateTexts(); if (languages.Audio == "" || languages.Subs == "") ApplyLanguages(); };
            menu.Items.Add(item);
        }
        menu.Show(btnLang, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        menuOpen = menu;
    }

    string engine = "";

    void ToggleStats() { player.Command("script-binding", "stats/display-stats-toggle"); }

    void ShowInfo(Form f)
    {
        if (fullscreen) ToggleFullscreen();
        using (f) f.ShowDialog(this);
    }

    static void OpenLink(string url)
    {
        try { System.Diagnostics.Process.Start(url); } catch (System.ComponentModel.Win32Exception) { } // aucun navigateur
    }

    void MainMenu()
    {
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Font = new Font("Segoe UI", 10f);
        Func<string, string, Action, ToolStripMenuItem> add = delegate(string key, string shortcut, Action click)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(L.T(key));
            item.ShortcutKeyDisplayString = shortcut;
            item.Click += delegate { click(); };
            menu.Items.Add(item);
            return item;
        };
        add("keys", "F1", delegate { ShowInfo(InfoForm.Shortcuts(scale)); });
        add("tech", "I", ToggleStats).Enabled = current != null;
        ToolStripMenuItem decoding = new ToolStripMenuItem(L.T("abdecode"));
        foreach (bool g in new[] { true, false })
        {
            bool gpu = g;
            ToolStripMenuItem item = new ToolStripMenuItem(L.T(gpu ? "gfx" : "cpu"));
            item.Checked = GpuDecoding == gpu;
            item.Click += delegate { SetDecoding(gpu); };
            decoding.DropDownItems.Add(item);
        }
        menu.Items.Add(decoding);
        menu.Items.Add(new ToolStripSeparator());
        add("checkupd", null, delegate
        {
            AppUpdate.Check(this, ShowUpdate, delegate(bool ok)
            {
                if (closing) return;
                if (fullscreen) ToggleFullscreen();
                MessageBox.Show(this, ok ? string.Format(L.T("uptodate"), Installation.Version) : L.T("updcheckfail"), "Lecteur Film", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            });
        });
        add("website", null, delegate { OpenLink("https://naiker03.github.io/lecteur-film/?lang=" + L.Current); });
        add("report", null, delegate { OpenLink("https://github.com/Naiker03/lecteur-film/issues/new"); });
        menu.Items.Add(new ToolStripSeparator());
        add("about", null, delegate { ShowInfo(InfoForm.About(engine, GpuDecoding, scale)); });
        menu.Show(btnMenu, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        menuOpen = menu;
    }

    IconButton AddButton(string glyph, string hint, Action click)
    {
        IconButton b = new IconButton(glyph, 13);
        b.Size = new Size(S(42), S(36));
        b.Click += delegate { click(); };
        hints[b] = hint;
        bar.Controls.Add(b);
        return b;
    }

    void BuildBar()
    {
        bar.Dock = DockStyle.Bottom;
        bar.Height = S(76);
        bar.BackColor = Color.FromArgb(28, 28, 32);

        btnPlay = AddButton(Play, "play|Space", TogglePause);
        btnBack = AddButton("\uEB9E", "back|←", delegate { SeekBy(-10); });
        btnFwd = AddButton("\uEB9D", "fwd|→", delegate { SeekBy(10); });
        btnOpen = AddButton("\uE8E5", "open|Ctrl+O", OpenDialog);
        btnAudio = AddButton("\uE8D6", "audio", delegate { TrackMenu("audio", btnAudio); });
        btnSubs = AddButton("\uE8BD", "subs", delegate { TrackMenu("sub", btnSubs); });
        btnShare = AddButton("\uE701", "share|P", ShowShare);
        btnFormat = AddButton("\uE799", "format|A", FormatMenu);
        btnImage = AddButton("\uE706", "image|C", ShowImage);
        btnLang = AddButton("\uE774", "lang", LanguageMenu);
        btnMenu = AddButton("\uE700", "menu", MainMenu);
        btnMute = AddButton("\uE767", "mute|M", delegate { player.Command("cycle", "mute"); });
        btnFull = AddButton("\uE740", "full|F", ToggleFullscreen);
        UpdateTexts();

        foreach (Label l in new[] { time, total })
        {
            l.ForeColor = Color.Gainsboro;
            l.Font = new Font("Segoe UI", 9.5f);
            l.Text = "0:00:00";
            l.TextAlign = ContentAlignment.MiddleCenter;
            l.Size = new Size(S(70), S(24));
            bar.Controls.Add(l);
        }

        seek.Height = S(24);
        seek.Hint = delegate(double v) { return Format(v); };
        seek.Changed += delegate(double v, bool done)
        {
            if (current == null) return;
            time.Text = Format(v);
            // Pendant le glissement : sauts rapides et espaces, puis saut precis au relachement.
            if (!done && (DateTime.Now - lastSeek).TotalMilliseconds < 120) return;
            lastSeek = DateTime.Now;
            player.Command("seek", Num(v), done ? "absolute+exact" : "absolute+keyframes");
        };
        volume.Size = new Size(S(120), S(24));
        volume.Maximum = 130;
        volume.Value = vol;
        volume.Hint = delegate(double v) { return (int)v + " %"; };
        volume.Changed += delegate(double v, bool done) { player.Command("set", "volume", Num(v)); };
        bar.Controls.Add(seek);
        bar.Controls.Add(volume);
        bar.Resize += delegate { LayoutBar(); };
        LayoutBar();
    }

    void LayoutBar()
    {
        int m = S(8), w = bar.Width;
        time.Location = new Point(m, S(6));
        total.Location = new Point(w - m - total.Width, S(6));
        seek.SetBounds(time.Right, S(6), Math.Max(10, total.Left - time.Right), S(24));
        int y = S(34), x = m;
        foreach (Control c in new Control[] { btnPlay, btnBack, btnFwd, btnOpen, btnShare, btnLang, btnMenu }) { c.Location = new Point(x, y); x = c.Right + S(2); }
        x = w - m;
        foreach (Control c in new Control[] { btnFull, btnFormat, btnImage, btnSubs, btnAudio, volume, btnMute })
        {
            x -= c.Width;
            c.Location = new Point(x, c == volume ? y + S(6) : y);
            x -= S(2);
        }
    }

    void PaintWelcome(object sender, PaintEventArgs e)
    {
        if (current != null) return;
        using (Font f = new Font("Segoe UI", 15f))
            TextRenderer.DrawText(e.Graphics, L.T("drop"), f, video.ClientRectangle, Color.Gray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1;
        Native.DwmSetWindowAttribute(Handle, 20, ref on, 4); // barre de titre sombre
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            Directory.CreateDirectory(Path.Combine(DataDir, "positions"));
            string saved = Path.Combine(DataDir, "volume.txt");
            double v;
            if (File.Exists(saved) && double.TryParse(File.ReadAllText(saved), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) vol = v;

            saved = Path.Combine(DataDir, "format.txt");
            int savedFormat;
            if (File.Exists(saved) && int.TryParse(File.ReadAllText(saved), out savedFormat) && savedFormat >= 0 && savedFormat < FormatCount) format = savedFormat;

            Dictionary<string, string> o = new Dictionary<string, string>();
            o["config"] = "no";
            o["vo"] = "gpu-next";                 // rendu GPU : HDR et Dolby Vision corrects
            o["gpu-api"] = "d3d11";
            o["hwdec"] = GpuDecoding ? "auto-safe" : "no";
            o["cache"] = "yes";                   // lecture anticipee en memoire
            o["demuxer-max-bytes"] = "512MiB";
            o["demuxer-readahead-secs"] = "60";
            o["keep-open"] = "yes";
            o["osc"] = "no";
            o["input-default-bindings"] = "no";
            o["input-vo-keyboard"] = "no";
            o["volume-max"] = "130";
            o["volume"] = Num(vol);
            o["keepaspect"] = format == 2 ? "no" : "yes";
            o["panscan"] = format == 1 ? "1" : "0";
            languages = new TrackLanguages(DataDir);
            o["alang"] = languages.AudioList;
            o["slang"] = languages.SubsList;
            o["sid"] = languages.SubsTrack;
            o["subs-with-matching-audio"] = "forced"; // audio deja dans la bonne langue : seulement les sous-titres forces
            o["sub-auto"] = "fuzzy";
            o["watch-later-dir"] = Path.Combine(DataDir, "positions");
            o["watch-later-options"] = "start,aid,sid";
            foreach (KeyValuePair<string, string> x in extra) o[x.Key] = x.Value;

            player = new Player(this, video.Handle, o);
            player.PropertyChanged += OnProperty;
            image = new ImageSettings(DataDir);
            image.Apply(player);
            player.LoadFailed += delegate(string msg)
            {
                string f = current;
                current = null;
                Text = "Lecteur Film";
                video.Invalidate();
                MessageBox.Show(this, L.T("cantread") + "\n" + f + "\n\n" + msg, "Lecteur Film", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            player.Closed += delegate { closed = true; Close(); };
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Lecteur Film", MessageBoxButtons.OK, MessageBoxIcon.Error);
            closed = true;
            Close();
            return;
        }
        timer.Start();
        if (extra.Count == 0)
        {
            try { if (Directory.Exists(UpdateFolder)) Directory.Delete(UpdateFolder, true); }
            catch (IOException) { } catch (UnauthorizedAccessException) { } // installateur encore ouvert
            AppUpdate.Check(this, ShowUpdate, null);
        }
        if (extra.Count == 0) SingleInstance.Listen(delegate(string f)
        {
            try { BeginInvoke((Action)delegate { if (closing) return; if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; if (f != "") Open(f); else Activate(); }); }
            catch (InvalidOperationException) { }
        });
        if (firstFile != null) Open(firstFile);
    }

    void OnProperty(string name, object v)
    {
        switch (name)
        {
            case "time-pos":
                pos = v == null ? 0 : (double)v;
                if (!seek.Dragging) { seek.Value = pos; time.Text = Format(pos); }
                break;
            case "mpv-version": engine = v as string ?? ""; break;
            case "duration":
                duration = v == null ? 0 : (double)v;
                seek.Maximum = Math.Max(1, duration);
                seek.Invalidate();
                total.Text = Format(duration);
                break;
            case "volume": if (v != null) { vol = (double)v; volume.Value = vol; } break;
            case "mute": muted = v != null && (bool)v; btnMute.Text = muted ? "\uE74F" : "\uE767"; break;
            case "pause": paused = v != null && (bool)v; UpdatePlaying(); break;
            case "eof-reached": eof = v != null && (bool)v; break;
            case "track-list": tracks = (string)v; break;
            case "media-title": if (current != null && v != null) Text = Path.GetFileNameWithoutExtension(current) + " - Lecteur Film"; break;
        }
    }

    void UpdatePlaying()
    {
        bool playing = current != null && !paused;
        btnPlay.Text = playing ? Pause : Play;
        // Empeche la mise en veille pendant la lecture.
        Native.SetThreadExecutionState(playing ? 0x80000003u : share != null ? 0x80000001u : 0x80000000u);
    }

    void OpenDialog()
    {
        using (OpenFileDialog d = new OpenFileDialog())
        {
            d.Title = L.T("choose");
            d.Filter = L.T("videos") + "|*" + string.Join(";*", Extensions) + "|" + L.T("allfiles") + "|*.*";
            if (current != null) d.InitialDirectory = Path.GetDirectoryName(current);
            if (d.ShowDialog(this) == DialogResult.OK) Open(d.FileName);
        }
    }

    void Open(string file)
    {
        if (player == null || closing) return;
        SavePosition();
        languages.Apply(player); // oublie les pistes choisies a la main pour le film precedent
        current = Path.GetFullPath(file);
        player.Command("loadfile", current);
        player.Command("set", "pause", "no");
        paused = false;
        UpdatePlaying();
        Activate();
    }

    // Memorise la position, sauf si le film est (presque) termine.
    void SavePosition()
    {
        if (current == null) return;
        bool finished = eof || (duration > 0 && pos > duration * 0.97);
        player.Command(finished ? "delete-watch-later-config" : "write-watch-later-config");
    }

    void TogglePause()
    {
        if (current == null) { OpenDialog(); return; }
        if (eof) { player.Command("seek", "0", "absolute"); player.Command("set", "pause", "no"); }
        else player.Command("cycle", "pause");
    }

    void SeekBy(int seconds)
    {
        if (current == null) return;
        player.Command("seek", seconds.ToString(CultureInfo.InvariantCulture), "relative+exact");
        player.Command("show-text", (seconds > 0 ? "+" : "") + seconds + " " + L.T("sec"), "900");
    }

    void AddVolume(int d)
    {
        if (player == null) return;
        // Valeur calculee ici : mpv n'interprete pas ${volume} dans les commandes envoyees par l'API.
        vol = Math.Max(0, Math.Min(130, Math.Round(vol) + d));
        volume.Value = vol;
        player.Command("set", "volume", Num(vol));
        player.Command("show-text", L.T("volume") + (L.Current == "fr" ? " : " : ": ") + Num(vol) + " %", "900");
    }

    TrackLanguages languages;

    void ApplyLanguages()
    {
        languages.Apply(player);
        if (current != null && !string.IsNullOrEmpty(tracks)) languages.Select(player, tracks);
    }

    void TrackMenu(string type, Control anchor)
    {
        if (player == null) return;
        string prop = type == "audio" ? "aid" : "sid";
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Font = new Font("Segoe UI", 10f);
        bool any = false;
        if (current != null && !string.IsNullOrEmpty(tracks))
        {
            foreach (object o in new JavaScriptSerializer().Deserialize<ArrayList>(tracks))
            {
                Dictionary<string, object> t = (Dictionary<string, object>)o;
                if ((string)t["type"] != type) continue;
                string id = Convert.ToString(t["id"], CultureInfo.InvariantCulture);
                List<string> parts = new List<string>();
                foreach (string k in new[] { "lang", "title", "codec" }) if (t.ContainsKey(k)) parts.Add(Convert.ToString(t[k]));
                ToolStripMenuItem item = new ToolStripMenuItem(string.Join("  ·  ", parts.ToArray()).Replace("&", "&&"));
                item.Checked = t.ContainsKey("selected") && (bool)t["selected"];
                any |= item.Checked;
                item.Click += delegate { player.Command("set", prop, id); };
                menu.Items.Add(item);
            }
        }
        if (type == "sub")
        {
            ToolStripMenuItem none = new ToolStripMenuItem(L.T("nosub"));
            none.Checked = !any;
            none.Click += delegate { player.Command("set", "sid", "no"); };
            menu.Items.Insert(0, none);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(L.T("loadsub"), null, delegate
            {
                using (OpenFileDialog d = new OpenFileDialog())
                {
                    d.Filter = L.T("subs") + "|*.srt;*.ass;*.ssa;*.sub;*.sup;*.vtt|" + L.T("allfiles") + "|*.*";
                    if (d.ShowDialog(this) == DialogResult.OK) player.Command("sub-add", d.FileName, "select");
                }
            }).Enabled = current != null;
        }
        else if (menu.Items.Count == 0) menu.Items.Add(L.T("noaudio")).Enabled = false;
        if (type == "audio") menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(languages.Menu(type == "sub", ApplyLanguages));
        menu.Show(anchor, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        menuOpen = menu;
    }
    ContextMenuStrip menuOpen;

    // Decodage par la carte graphique : actif par defaut, a couper si le pilote graphique est instable.
    static bool GpuDecoding
    {
        get
        {
            string f = Path.Combine(DataDir, "decodage.txt");
            try { return !File.Exists(f) || File.ReadAllText(f).Trim() != "processeur"; } catch (IOException) { return true; }
        }
        set { try { File.WriteAllText(Path.Combine(DataDir, "decodage.txt"), value ? "carte graphique" : "processeur"); } catch (IOException) { } }
    }

    static readonly string UpdateFolder = Path.Combine(DataDir, "mise-a-jour");

    void ShowUpdate(AppUpdate update)
    {
        if (closing) return;
        if (fullscreen) ToggleFullscreen();
        bool playing = current != null && !paused;
        if (playing) player.Command("set", "pause", "yes");
        DialogResult r;
        using (UpdateForm f = new UpdateForm(update, UpdateFolder, current, scale)) r = f.ShowDialog(this);
        if (r != DialogResult.Ignore) Close();
        else if (playing) player.Command("set", "pause", "no");
    }

    // Change le decodage tout de suite, meme pendant un film, et garde le choix.
    void SetDecoding(bool gpu)
    {
        GpuDecoding = gpu;
        player.Command("set", "hwdec", gpu ? "auto-safe" : "no");
        if (imageForm != null) imageForm.ShowDecoding(gpu);
    }

    ImageSettings image;
    ImageForm imageForm;

    void ShowImage()
    {
        if (image == null) return;
        if (imageForm != null) { imageForm.Close(); return; }
        imageForm = new ImageForm(image, scale, delegate { image.Apply(player); }, GpuDecoding, SetDecoding);
        imageForm.FormClosed += delegate { imageForm = null; };
        Rectangle r = RectangleToScreen(ClientRectangle);
        imageForm.Location = new Point(r.Right - imageForm.Width - S(16), Math.Max(r.Top + S(8), r.Bottom - S(92) - imageForm.Height));
        imageForm.Show(this);
    }

    ShareServer share;
    ShareForm shareForm;

    static string ShareFolder()
    {
        string saved = Path.Combine(DataDir, "partage.txt");
        string folder = File.Exists(saved) ? File.ReadAllText(saved) : "";
        return Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    }

    // Etat envoye au telephone, prepare par l'interface et lu par le serveur.
    volatile string remoteState = "{}";
    DateTime lastState = DateTime.MinValue;

    ShareServer NewShare(System.Net.IPAddress ip, int port, string folder)
    {
        UpdateRemoteState();
        return new ShareServer(ip, port, folder, Extensions, delegate { return remoteState; }, delegate(string a, string v)
        {
            try { BeginInvoke((Action)delegate { RemoteCommand(a, v); }); } catch (InvalidOperationException) { }
        });
    }

    void UpdateRemoteState()
    {
        lastState = DateTime.Now;
        List<object> audio = new List<object>(), subs = new List<object>();
        if (current != null && !string.IsNullOrEmpty(tracks))
            foreach (object o in new JavaScriptSerializer().Deserialize<ArrayList>(tracks))
            {
                Dictionary<string, object> t = (Dictionary<string, object>)o;
                string type = (string)t["type"];
                if (type != "audio" && type != "sub") continue;
                List<string> parts = new List<string>();
                foreach (string k in new[] { "lang", "title", "codec" }) if (t.ContainsKey(k)) parts.Add(Convert.ToString(t[k]));
                Dictionary<string, object> item = new Dictionary<string, object>();
                item["id"] = t["id"];
                item["nom"] = string.Join(" · ", parts.ToArray());
                item["sel"] = t.ContainsKey("selected") && (bool)t["selected"];
                (type == "audio" ? audio : subs).Add(item);
            }
        Dictionary<string, object> s = new Dictionary<string, object>();
        s["titre"] = current == null ? "" : Path.GetFileNameWithoutExtension(current);
        s["pos"] = (int)pos;
        s["duree"] = (int)duration;
        s["pause"] = paused || eof;
        s["volume"] = (int)Math.Round(vol);
        s["muet"] = muted;
        s["plein"] = fullscreen;
        s["audio"] = audio;
        s["sub"] = subs;
        if (image != null)
        {
            s["image"] = image.Values;
            s["mode"] = image.Preset();
        }
        remoteState = new JavaScriptSerializer().Serialize(s);
    }

    void RemoteCommand(string action, string value)
    {
        if (closing || player == null || share == null) return;
        if (action == "ouvrir") { Open(value); return; }
        if (action == "volume") { player.Command("set", "volume", value); return; }
        if (action == "muet") { player.Command("cycle", "mute"); return; }
        if (action == "mode" || action.StartsWith("image", StringComparison.Ordinal))
        {
            int n = int.Parse(value, CultureInfo.InvariantCulture);
            if (action == "mode") image.Load(n); else image.Values[action[5] - '0'] = n;
            image.Apply(player);
            image.Save();
            if (imageForm != null) imageForm.Display();
            return;
        }
        if (current == null) return;
        switch (action)
        {
            case "pause": TogglePause(); break;
            case "saut": SeekBy(int.Parse(value, CultureInfo.InvariantCulture)); break;
            case "aller": player.Command("seek", value, "absolute+exact"); break;
            case "plein": ToggleFullscreen(); break;
            case "audio": player.Command("set", "aid", value); break;
            case "sub": player.Command("set", "sid", value); break;
        }
    }

    void ShowShare()
    {
        if (shareForm != null) { shareForm.Activate(); return; }
        if (fullscreen) ToggleFullscreen();
        string folder = ShareFolder();
        if (share == null)
        {
            System.Net.IPAddress ip = ShareServer.FindLocalAddress();
            if (ip == null) { MessageBox.Show(this, L.T("nonet"), L.T("wifi")); return; }
            try { share = NewShare(ip, 8090, folder); }
            catch (System.Net.Sockets.SocketException ex) { MessageBox.Show(this, L.T("shareerr") + " " + ex.Message, L.T("wifi")); return; }
            btnShare.ForeColor = Color.FromArgb(255, 136, 0);
            UpdatePlaying();
        }
        shareForm = new ShareForm(share, folder, scale);
        shareForm.FormClosed += delegate { shareForm = null; };
        shareForm.StopRequested += StopShare;
        shareForm.FolderRequested += delegate
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = L.T("pickfolder");
                d.SelectedPath = folder;
                if (d.ShowDialog(shareForm) != DialogResult.OK) return;
                try { File.WriteAllText(Path.Combine(DataDir, "partage.txt"), d.SelectedPath); } catch (IOException) { }
            }
            StopShare();
            ShowShare();
        };
        shareForm.Show(this);
    }

    void StopShare()
    {
        if (shareForm != null) shareForm.Close();
        if (share == null) return;
        share.Stop();
        share = null;
        btnShare.ForeColor = Color.White;
        UpdatePlaying();
    }

    void FormatMenu()
    {
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Font = new Font("Segoe UI", 10f);
        for (int i = 0; i < FormatCount; i++)
        {
            int choice = i;
            ToolStripMenuItem item = new ToolStripMenuItem(L.T("fmt" + i));
            item.Checked = i == format;
            item.Click += delegate { SetFormat(choice); };
            menu.Items.Add(item);
        }
        menu.Show(btnFormat, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        menuOpen = menu;
    }

    void SetFormat(int f)
    {
        format = f;
        player.Command("set", "keepaspect", f == 2 ? "no" : "yes");
        player.Command("set", "panscan", f == 1 ? "1" : "0");
        player.Command("show-text", L.T("fmt" + f), "1200");
        try { File.WriteAllText(Path.Combine(DataDir, "format.txt"), f.ToString(CultureInfo.InvariantCulture)); } catch (IOException) { }
    }

    void ToggleFullscreen()
    {
        fullscreen = !fullscreen;
        if (fullscreen && shareForm != null) shareForm.Close(); // sinon elle resterait devant le film
        SuspendLayout();
        if (fullscreen)
        {
            oldState = WindowState;
            oldBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            Rectangle r = Screen.FromControl(this).Bounds;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = r;
            overlay.Bounds = new Rectangle(r.Left, r.Bottom - bar.Height, r.Width, bar.Height);
            overlay.Controls.Add(bar);
            bar.Dock = DockStyle.Fill;
            lastMove = DateTime.Now;
            lastMouse = Cursor.Position;
            overlay.Show(this);
        }
        else
        {
            ShowCursor(true);
            overlay.Hide();
            bar.Dock = DockStyle.Bottom;
            bar.Height = S(76);
            Controls.Add(bar);
            bar.SendToBack();
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = oldBounds;
            WindowState = oldState;
        }
        btnFull.Text = fullscreen ? "\uE73F" : "\uE740";
        ResumeLayout(true);
        Activate();
    }

    void ShowCursor(bool show)
    {
        if (show != cursorHidden) return;
        cursorHidden = !show;
        if (show) Cursor.Show(); else Cursor.Hide();
    }

    void Tick(object sender, EventArgs e)
    {
        // La fenetre interne de mpv est desactivee pour que la souris arrive a notre panneau.
        IntPtr child = Native.FindWindowEx(video.Handle, IntPtr.Zero, null, null);
        if (child != IntPtr.Zero && Native.IsWindowEnabled(child)) Native.EnableWindow(child, false);

        if (share != null && (DateTime.Now - lastState).TotalMilliseconds >= 300) UpdateRemoteState();

        // Sauvegarde reguliere : la position survit a un plantage du PC.
        if (current != null && duration > 0 && pos != savedPos && (DateTime.Now - lastSave).TotalSeconds >= 15)
        {
            lastSave = DateTime.Now;
            savedPos = pos;
            SavePosition();
        }

        if (!fullscreen) return;
        Point p = Cursor.Position;
        if (p != lastMouse) { lastMouse = p; lastMove = DateTime.Now; }
        bool focused = ActiveForm == this || ActiveForm == overlay;
        bool busy = seek.Dragging || volume.Dragging || (menuOpen != null && menuOpen.Visible) || (overlay.Visible && overlay.Bounds.Contains(p));
        bool show = busy || (DateTime.Now - lastMove).TotalSeconds < 2.5;
        if (show && focused && !overlay.Visible) overlay.Show(this);
        else if (!show && overlay.Visible) { overlay.Hide(); if (focused) Activate(); }
        ShowCursor(show || !focused);
    }

    bool HandleKey(Keys k)
    {
        if (player == null) return false;
        switch (k)
        {
            case Keys.Space: TogglePause(); return true;
            case Keys.Left: SeekBy(-10); return true;
            case Keys.Right: SeekBy(10); return true;
            case Keys.Control | Keys.Left: SeekBy(-60); return true;
            case Keys.Control | Keys.Right: SeekBy(60); return true;
            case Keys.Up: AddVolume(5); return true;
            case Keys.Down: AddVolume(-5); return true;
            case Keys.M: player.Command("cycle", "mute"); return true;
            case Keys.C: ShowImage(); return true;
            case Keys.P: ShowShare(); return true;
            case Keys.A: SetFormat((format + 1) % FormatCount); return true;
            case Keys.F: case Keys.F11: ToggleFullscreen(); return true;
            case Keys.Escape: if (fullscreen) ToggleFullscreen(); return true;
            case Keys.Control | Keys.O: OpenDialog(); return true;
            case Keys.I: ToggleStats(); return true;
            case Keys.F1: ShowInfo(InfoForm.Shortcuts(scale)); return true;
        }
        return false;
    }

    protected override bool ProcessCmdKey(ref Message m, Keys k) { return HandleKey(k) || base.ProcessCmdKey(ref m, k); }
    protected override void OnMouseWheel(MouseEventArgs e) { AddVolume(Math.Sign(e.Delta) * 5); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (closed || player == null) return;
        // On laisse mpv s'arreter proprement avant de detruire la fenetre video.
        e.Cancel = true;
        if (closing) return;
        closing = true;
        timer.Stop();
        StopShare();
        ShowCursor(true);
        SavePosition();
        try { File.WriteAllText(Path.Combine(DataDir, "volume.txt"), Num(vol)); } catch (IOException) { }
        player.Command("quit");
        overlay.Hide();
        Hide();
        System.Windows.Forms.Timer failsafe = new System.Windows.Forms.Timer();
        failsafe.Interval = 5000;
        failsafe.Tick += delegate { Environment.Exit(0); };
        failsafe.Start();
    }

    static string Num(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
    static string Format(double s)
    {
        TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, s));
        return string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
    }
}

// Un seul lecteur a la fois : un film ouvert depuis l'explorateur est envoye a la fenetre deja ouverte.
static class SingleInstance
{
    static readonly string PipeName = "LecteurFilm-" + Environment.UserName;
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

    public static bool Send(string file)
    {
        if (!Installation.PlayerRunning()) return false;
        try
        {
            using (NamedPipeClientStream p = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
            {
                p.Connect(1500);
                AllowSetForegroundWindow(-1);
                byte[] b = Encoding.UTF8.GetBytes(file);
                p.Write(b, 0, b.Length);
                return true;
            }
        }
        catch (TimeoutException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static void Listen(Action<string> open)
    {
        Thread t = new Thread(delegate()
        {
            while (true)
            {
                try
                {
                    using (NamedPipeServerStream p = new NamedPipeServerStream(PipeName, PipeDirection.In, 1))
                    {
                        p.WaitForConnection();
                        using (StreamReader r = new StreamReader(p, Encoding.UTF8)) open(r.ReadToEnd());
                    }
                }
                catch (IOException) { Thread.Sleep(1000); }
                catch (UnauthorizedAccessException) { return; }
            }
        });
        t.IsBackground = true;
        t.Start();
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length > 0 && args[0] == "/desinstaller") { Installation.Uninstall(args.Length > 1 && args[1] == "/silencieux"); return; }
        if (args.Length <= 1 && (args.Length == 0 || !args[0].StartsWith("--")) && SingleInstance.Send(args.Length == 0 ? "" : Path.GetFullPath(args[0]))) return;
        Application.Run(new MainForm(args));
    }
}
