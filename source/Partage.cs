// Partage des films sur le reseau local : petit serveur HTTP en lecture seule.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

class ShareServer
{
    const int MaxClients = 32, MaxTries = 5;
    readonly TcpListener listener;
    readonly string root;
    readonly string[] extensions;
    readonly string token = RandomHex(16);
    readonly object sync = new object();
    readonly List<TcpClient> clients = new List<TcpClient>();
    Dictionary<string, string> files = new Dictionary<string, string>();
    int tries;
    DateTime blockedUntil = DateTime.MinValue;
    volatile bool stopped;
    readonly Func<string> state;           // etat du lecteur en JSON
    readonly Action<string, string> remote; // commande, valeur

    public readonly string Code;
    public readonly string Address;
    public string DirectUrl { get { return Address + "/" + token + "/"; } } // contenu du QR code

    public ShareServer(IPAddress ip, int firstPort, string root, string[] extensions, Func<string> state, Action<string, string> remote)
    {
        this.state = state;
        this.remote = remote;
        this.root = Path.GetFullPath(root);
        this.extensions = extensions;
        byte[] b = new byte[4];
        using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(b);
        Code = (BitConverter.ToUInt32(b, 0) % 1000000).ToString("000000", CultureInfo.InvariantCulture);

        // Ecoute seulement sur l'adresse du reseau local, sur le premier port libre.
        for (int port = firstPort; ; port++)
        {
            listener = new TcpListener(ip, port);
            listener.ExclusiveAddressUse = true;
            try { listener.Start(); Address = "http://" + ip + ":" + port; break; }
            catch (SocketException) { if (port >= firstPort + 10) throw; }
        }
        StartThread(AcceptLoop);
    }

    static void StartThread(ThreadStart run)
    {
        Thread t = new Thread(run);
        t.IsBackground = true;
        t.Start();
    }

    static string RandomHex(int bytes)
    {
        byte[] b = new byte[bytes];
        using (RandomNumberGenerator r = RandomNumberGenerator.Create()) r.GetBytes(b);
        return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
    }

    // Adresse de la carte reseau reliee a la box (ignore VirtualBox, Hyper-V, VPN...).
    public static IPAddress FindLocalAddress()
    {
        foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up) continue;
            if (n.NetworkInterfaceType != NetworkInterfaceType.Ethernet && n.NetworkInterfaceType != NetworkInterfaceType.Wireless80211) continue;
            IPInterfaceProperties p = n.GetIPProperties();
            bool gateway = false;
            foreach (GatewayIPAddressInformation g in p.GatewayAddresses)
                if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) gateway = true;
            if (!gateway) continue;
            foreach (UnicastIPAddressInformation u in p.UnicastAddresses) if (IsPrivate(u.Address)) return u.Address;
        }
        return null;
    }

    static bool IsPrivate(IPAddress a)
    {
        if (a.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] b = a.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] < 32);
    }

    public void Stop()
    {
        stopped = true;
        listener.Stop();
        lock (sync) foreach (TcpClient c in clients) c.Close();
    }

    void AcceptLoop()
    {
        while (!stopped)
        {
            TcpClient c;
            try { c = listener.AcceptTcpClient(); }
            catch (SocketException) { if (stopped) return; Thread.Sleep(100); continue; }
            catch (InvalidOperationException) { return; }
            lock (sync)
            {
                IPEndPoint from = c.Client.RemoteEndPoint as IPEndPoint;
                if (stopped || clients.Count >= MaxClients || from == null || !IsPrivate(from.Address)) { c.Close(); continue; }
                clients.Add(c);
            }
            StartThread(delegate
            {
                try { Handle(c); }
                catch (IOException) { }
                catch (SocketException) { }
                catch (InvalidOperationException) { }
                catch (UnauthorizedAccessException) { }
                finally { lock (sync) clients.Remove(c); c.Close(); }
            });
        }
    }

    void Handle(TcpClient c)
    {
        c.ReceiveTimeout = 15000;
        c.SendTimeout = 30 * 60 * 1000; // un film en pause garde sa connexion ouverte
        NetworkStream net = c.GetStream();
        BufferedStream input = new BufferedStream(net, 4096);

        StringBuilder head = new StringBuilder();
        while (head.Length < 4 || head.ToString(head.Length - 4, 4) != "\r\n\r\n")
        {
            int x = input.ReadByte();
            if (x < 0 || head.Length > 16384) return;
            head.Append((char)x);
        }
        string[] lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        string[] request = lines[0].Split(' ');
        if (request.Length < 3) return;
        string method = request[0], path = request[1].Split('?')[0], range = null, cookie = null, accept = null;
        int length = 0;
        foreach (string l in lines)
        {
            if (l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) range = l.Substring(6).Trim();
            if (l.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase)) cookie = l.Substring(7);
            if (l.StartsWith("Accept-Language:", StringComparison.OrdinalIgnoreCase)) accept = l.Substring(16);
            if (l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) int.TryParse(l.Substring(15).Trim(), out length);
        }

        string lang = L.ForBrowser(cookie, accept);
        string prefix = "/" + token + "/";
        if (method == "POST")
        {
            if (length < 0 || length > 200) return;
            StringBuilder body = new StringBuilder();
            while (body.Length < length) { int x = input.ReadByte(); if (x < 0) return; body.Append((char)x); }
            if (path == "/") Login(net, body.ToString(), lang);
            else if (path != prefix + "cmd") Send(net, method, "404 Not Found", "", "");
            else Send(net, method, Remote(body.ToString()) ? "200 OK" : "400 Bad Request", "", "");
            return;
        }
        if (method != "GET" && method != "HEAD") { Send(net, method, "405 Method Not Allowed", "", ""); return; }
        if (path == "/") { Send(net, method, "200 OK", "", LoginPage(lang, "")); return; }

        if (!path.StartsWith(prefix, StringComparison.Ordinal)) { Send(net, method, "404 Not Found", "", LoginPage(lang, "expired")); return; }
        string id = path.Substring(prefix.Length).Split('/')[0];
        if (id == "") { Send(net, method, "200 OK", "", ListPage(lang)); return; }
        if (id == "telecommande") { Send(net, method, "200 OK", "", Page(lang, RemotePage.Body)); return; }
        if (id == "etat") { Send(net, method, "200 OK", "", state()); return; }
        string file;
        lock (sync) files.TryGetValue(id, out file); // seuls les films listes sont accessibles
        if (file == null || !File.Exists(file)) { Send(net, method, "404 Not Found", "", Page(lang, "<p>{{notfound}}</p>")); return; }
        SendFile(net, method, file, range);
    }

    // Seules ces commandes sont acceptees, avec une valeur verifiee.
    bool Remote(string body)
    {
        string[] p = body.Split('&');
        if (p.Length != 2 || !p[0].StartsWith("a=") || !p[1].StartsWith("v=")) return false;
        string action = p[0].Substring(2), value = p[1].Substring(2);
        int n;
        bool number = int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n);
        switch (action)
        {
            case "pause": case "muet": case "plein": break;
            case "saut": if (!number || Math.Abs((long)n) > 600) return false; break;
            case "aller": if (!number || n < 0) return false; break;
            case "volume": if (!number || n < 0 || n > 130) return false; break;
            case "mode": if (!number || n < 0 || n >= ImageSettings.PresetCount) return false; break;
            case "image0": case "image1": case "image2": case "image3": case "image4": case "image5": case "image6":
                if (!number || n < ImageSettings.Min(action[5] - '0') || n > 100) return false;
                break;
            case "audio": if (!number || n < 1) return false; break;
            case "sub": if (value != "no" && (!number || n < 1)) return false; break;
            case "ouvrir":
                lock (sync) if (!files.TryGetValue(value, out value)) return false;
                break;
            default: return false;
        }
        remote(action, value);
        return true;
    }

    void Login(Stream net, string body, string lang)
    {
        string message;
        bool ok = false;
        lock (sync)
        {
            if (DateTime.UtcNow < blockedUntil) message = "toomany";
            else if (body == "code=" + Code) { ok = true; tries = 0; message = ""; }
            else
            {
                message = "badcode";
                if (++tries >= MaxTries) { tries = 0; blockedUntil = DateTime.UtcNow.AddMinutes(1); }
            }
        }
        if (ok) Send(net, "POST", "303 See Other", "Location: /" + token + "/\r\n", "");
        else Send(net, "POST", "403 Forbidden", "", LoginPage(lang, message));
    }

    static void WriteHead(Stream s, string status, string headers)
    {
        byte[] b = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n" + headers + "\r\n");
        s.Write(b, 0, b.Length);
    }

    static void Send(Stream s, string method, string status, string headers, string html)
    {
        byte[] b = Encoding.UTF8.GetBytes(html);
        WriteHead(s, status, headers + "Cache-Control: no-store\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + b.Length + "\r\n");
        if (method != "HEAD") s.Write(b, 0, b.Length);
    }

    static string Mime(string file)
    {
        switch (Path.GetExtension(file).ToLowerInvariant())
        {
            case ".mkv": return "video/x-matroska";
            case ".mp4": case ".m4v": return "video/mp4";
            case ".webm": return "video/webm";
            case ".avi": return "video/x-msvideo";
            case ".mov": return "video/quicktime";
            case ".ts": case ".m2ts": return "video/mp2t";
            default: return "video/mpeg";
        }
    }

    static void SendFile(Stream net, string method, string file, string range)
    {
        using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan))
        {
            long size = f.Length, start = 0, end = size - 1;
            bool partial = false;
            if (range != null && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) && range.IndexOf(',') < 0)
            {
                string[] p = range.Substring(6).Split('-');
                long a = 0, b = 0;
                bool hasA = p.Length == 2 && long.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out a);
                bool hasB = p.Length == 2 && long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out b);
                if (hasA) { start = a; if (hasB) end = Math.Min(b, size - 1); partial = true; }
                else if (hasB) { start = Math.Max(0, size - b); partial = true; }
                if (partial && (start >= size || start > end))
                {
                    WriteHead(net, "416 Range Not Satisfiable", "Content-Range: bytes */" + size + "\r\nContent-Length: 0\r\n");
                    return;
                }
            }
            long left = end - start + 1;
            WriteHead(net, partial ? "206 Partial Content" : "200 OK",
                "Accept-Ranges: bytes\r\nContent-Type: " + Mime(file) + "\r\nContent-Length: " + left + "\r\n" +
                (partial ? "Content-Range: bytes " + start + "-" + end + "/" + size + "\r\n" : ""));
            if (method == "HEAD") return;
            f.Position = start;
            byte[] buffer = new byte[256 * 1024];
            while (left > 0)
            {
                int n = f.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (n <= 0) return;
                net.Write(buffer, 0, n);
                left -= n;
            }
        }
    }

    void Scan(string dir, List<string> found)
    {
        try
        {
            foreach (string f in Directory.GetFiles(dir))
                if (Array.IndexOf(extensions, Path.GetExtension(f).ToLowerInvariant()) >= 0) found.Add(f);
            foreach (string d in Directory.GetDirectories(dir))
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0) Scan(d, found);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static string Html(string s) { return WebUtility.HtmlEncode(s); }

    string ListPage(string lang)
    {
        List<string> found = new List<string>();
        Scan(root, found);
        found.Sort(StringComparer.CurrentCultureIgnoreCase);
        Dictionary<string, string> map = new Dictionary<string, string>();
        StringBuilder h = new StringBuilder("<h1>" + L.Fill(lang, "{{films}}</h1><p><a class=m href='telecommande'>{{remote}}</a></p>") + "<script>async function pc(i){try{const r=await fetch('cmd',{method:'POST',body:'a=ouvrir&v='+i});if(r.ok)location='telecommande'}catch(e){}}</script><input id=q type=search placeholder=\"" + Html(L.T(lang, "search")) + "\" oninput=\"for(const e of document.querySelectorAll('.f'))e.hidden=!e.textContent.toLowerCase().includes(this.value.toLowerCase())\">");
        using (SHA1 sha = SHA1.Create())
        {
            foreach (string f in found)
            {
                string id = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(f)), 0, 8).Replace("-", "").ToLowerInvariant();
                map[id] = f;
                string dir = Path.GetDirectoryName(f).Substring(root.TrimEnd('\\').Length).Trim('\\');
                string path = "/" + token + "/" + id + "/" + Uri.EscapeDataString(Path.GetFileName(f)).Replace("'", "%27").Replace("(", "%28").Replace(")", "%29");
                string intent = "intent://" + Address.Substring(7) + path + "#Intent;scheme=http;action=android.intent.action.VIEW;type=video/*;";
                string size = (new FileInfo(f).Length / 1073741824.0).ToString("0.0", CultureInfo.GetCultureInfo(lang)) + " " + L.T(lang, "gb");
                h.Append("<div class=f><b>" + Html(Path.GetFileNameWithoutExtension(f)) + "</b><small>" + Html(dir == "" ? size : dir + " · " + size) + "</small><p>" +
                    "<a class=m href='" + Html(intent + "package=org.videolan.vlc;end") + "'>" + Html(L.T(lang, "invlc")) + "</a>" +
                    "<a href='" + Html(intent + "end") + "'>" + Html(L.T(lang, "otherapp")) + "</a>" +
                    "<button onclick=\"pc('" + id + "')\" style='background:#3a3a42;color:#fff;font-weight:400'>" + Html(L.T(lang, "onpc")) + "</button>" +
                    "<a href='" + Html(path) + "'>" + Html(L.T(lang, "direct")) + "</a></p></div>");
            }
        }
        lock (sync) files = map;
        if (found.Count == 0) h.Append("<p>" + Html(L.T(lang, "empty")) + "</p>");
        // Les noms de fichiers ne passent pas par L.Fill : ils sont deja encodes et doivent rester intacts.
        return Frame(lang, h.ToString());
    }

    static string LoginPage(string lang, string message)
    {
        return Page(lang, "<h1>Lecteur Film</h1><p>{{entercode}}</p><form method=post action='/'><input name=code inputmode=numeric autocomplete=off maxlength=6 autofocus><button>{{openbtn}}</button></form><p class=e>" + (message == "" ? "" : "{{" + message + "}}") + "</p>");
    }

    static string Page(string lang, string body) { return Frame(lang, L.Fill(lang, body)); }

    static string Frame(string lang, string body)
    {
        StringBuilder menu = new StringBuilder("<p><label>" + Html(L.T(lang, "lang")) + " <select onchange=\"document.cookie='langue='+this.value+';path=/;max-age=31536000';location=location.pathname\" style='padding:8px;font-size:15px;background:#2a2a30;color:#fff;border:1px solid #555;border-radius:8px;width:auto;margin-top:16px'>");
        foreach (string c in L.Codes) menu.Append("<option value=" + c + (c == lang ? " selected" : "") + ">" + Html(L.Names[c]) + "</option>");
        body += menu + "</select></label></p>";
        return "<!DOCTYPE html><html lang=" + lang + (lang == "ar" ? " dir=rtl" : "") + "><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>Lecteur Film</title><style>" +
            "body{background:#1c1c20;color:#eee;font:16px system-ui,sans-serif;max-width:720px;margin:0 auto;padding:16px}h1{font-size:22px}" +
            "input{width:100%;box-sizing:border-box;padding:12px;font-size:18px;border-radius:8px;border:1px solid #555;background:#2a2a30;color:#fff;margin-bottom:12px}" +
            "button,a{display:inline-block;padding:11px 14px;border-radius:8px;border:0;background:#3a3a42;color:#fff;text-decoration:none;font-size:15px;margin:0 8px 8px 0}" +
            "button,.m{background:#ff8800;color:#000;font-weight:600}.f{padding:14px 0;border-top:1px solid #38383f}.f b{overflow-wrap:anywhere}.f p{margin:10px 0 0}" +
            "small{display:block;color:#aaa;margin-top:4px}.e{color:#ff9d9d}[hidden]{display:none}</style>" + body + "</html>";
    }
}

class ShareForm : Form
{
    public event Action StopRequested, FolderRequested;

    public ShareForm(ShareServer server, string folder, float scale)
    {
        Func<int, int> S = delegate(int v) { return (int)Math.Round(v * scale); };
        Text = L.T("wifi");
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(28, 28, 32);
        ForeColor = Color.White;
        ClientSize = new Size(S(620), S(330));

        PictureBox qr = new PictureBox();
        qr.SizeMode = PictureBoxSizeMode.CenterImage;
        qr.BackColor = Color.White;
        qr.SetBounds(S(20), S(20), S(230), S(230));
        qr.Image = QrCode.Draw(server.DirectUrl, S(230));
        Disposed += delegate { qr.Image.Dispose(); };
        Controls.Add(qr);

        int x = S(272), w = S(330);
        AddLabel(L.T("scan"), 10.5f, x, S(18), w, S(46));
        AddLabel(L.T("orurl"), 9f, x, S(72), w, S(20)).ForeColor = Color.Silver;
        TextBox url = new TextBox();
        url.ReadOnly = true;
        url.Text = server.Address;
        url.BorderStyle = BorderStyle.None;
        url.BackColor = BackColor;
        url.ForeColor = Color.FromArgb(255, 160, 50);
        url.Font = new Font("Segoe UI Semibold", 13f);
        url.SetBounds(x + S(3), S(94), w, S(28));
        url.TabStop = false;
        Controls.Add(url);
        AddLabel(L.T("thencode"), 9f, x, S(128), w, S(20)).ForeColor = Color.Silver;
        AddLabel(server.Code.Insert(3, " "), 20f, x - S(3), S(146), w, S(40)).RightToLeft = RightToLeft.No; // les chiffres ne doivent pas etre inverses
        AddLabel(L.T("folder") + " " + folder, 9f, x, S(194), w, S(20)).AutoEllipsis = true;
        AddLabel(L.T("keeps"), 9f, x, S(216), w, S(36)).ForeColor = Color.Silver;

        AddButton(L.T("stop"), S(20), S(276), S(210), S(36), delegate { StopRequested(); });
        AddButton(L.T("changefolder"), S(240), S(276), S(210), S(36), delegate { FolderRequested(); });
        AddButton(L.T("close"), S(460), S(276), S(140), S(36), delegate { Close(); });
    }

    Label AddLabel(string text, float size, int x, int y, int w, int h)
    {
        Label l = new Label();
        l.Text = text;
        l.UseMnemonic = false;
        if (L.RightToLeft) l.RightToLeft = RightToLeft.Yes;
        l.Font = new Font("Segoe UI", size);
        l.SetBounds(x, y, w, h);
        Controls.Add(l);
        return l;
    }

    void AddButton(string text, int x, int y, int w, int h, Action click)
    {
        Button b = new Button();
        b.Text = text;
        b.FlatStyle = FlatStyle.Flat;
        b.Font = new Font("Segoe UI", 9.5f);
        b.SetBounds(x, y, w, h);
        b.Click += delegate { click(); };
        Controls.Add(b);
    }
}
