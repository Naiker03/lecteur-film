// Fenetre d'informations : une liste "intitule / valeur", pour "A propos" et les raccourcis clavier.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class InfoForm : Form
{
    readonly StringBuilder copy = new StringBuilder();

    public InfoForm(string title, string heading, List<KeyValuePair<string, string>> rows, int labelWidth, bool canCopy, float scale)
    {
        Func<int, int> S = delegate(int v) { return (int)Math.Round(v * scale); };
        AutoScaleMode = AutoScaleMode.None;
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(28, 28, 32);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10f);
        int y = S(18), width = S(460), left = S(20), gap = S(12);
        if (heading != null)
        {
            Label h = new Label();
            h.Text = heading;
            h.Font = new Font("Segoe UI Semibold", 15f);
            h.SetBounds(left, y, width - 2 * left, S(34));
            Controls.Add(h);
            copy.AppendLine(heading);
            y += S(44);
        }
        foreach (KeyValuePair<string, string> r in rows)
        {
            int second = left + S(labelWidth) + gap, height = 0;
            for (int i = 0; i < 2; i++)
            {
                Label l = new Label();
                l.UseMnemonic = false;
                l.Text = i == 0 ? r.Key : r.Value;
                l.ForeColor = i == 0 ? Color.FromArgb(170, 170, 178) : Color.White;
                int w = i == 0 ? S(labelWidth) : width - left - second;
                int h = TextRenderer.MeasureText(l.Text, Font, new Size(w, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(2);
                l.SetBounds(i == 0 ? left : second, y, w, h);
                height = Math.Max(height, h);
                Controls.Add(l);
            }
            copy.AppendLine(r.Key + " : " + r.Value);
            y += height + S(7);
        }
        y += S(10);
        Button close = AddButton(L.T("close"), width - left - S(150), y, S(150), S(36));
        close.DialogResult = DialogResult.Cancel;
        CancelButton = AcceptButton = close;
        if (canCopy)
            AddButton(L.T("copy"), left, y, width - 2 * left - S(150) - gap, S(36)).Click += delegate
            {
                try { Clipboard.SetText(copy.ToString()); } catch (System.Runtime.InteropServices.ExternalException) { } // presse-papiers occupe
            };
        ClientSize = new Size(width, y + S(54));
    }

    Button AddButton(string text, int x, int y, int w, int h)
    {
        Button b = new Button();
        b.Text = text;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 98);
        b.SetBounds(x, y, w, h);
        Controls.Add(b);
        return b;
    }

    static void Add(List<KeyValuePair<string, string>> rows, string key, string value) { rows.Add(new KeyValuePair<string, string>(key, value)); }

    static string SystemName()
    {
        using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
        {
            string build = k == null ? "" : Convert.ToString(k.GetValue("CurrentBuildNumber"));
            int n;
            return "Windows " + (int.TryParse(build, out n) && n >= 22000 ? "11" : "10") + " (" + build + ")";
        }
    }

    public static InfoForm About(string engine, bool gpu, float scale)
    {
        List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>();
        Add(r, "Version", Installation.Version);
        Add(r, L.T("abengine"), engine);
        Add(r, L.T("abdecode"), L.T(gpu ? "gfx" : "cpu"));
        Add(r, L.T("absystem"), SystemName());
        Add(r, L.T("ablicence"), "GPL 3");
        return new InfoForm(L.T("about"), "Lecteur Film", r, 150, true, scale);
    }

    public static InfoForm Shortcuts(float scale)
    {
        List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>();
        Add(r, L.T("kspace"), L.T("play"));
        Add(r, "←", L.T("back"));
        Add(r, "→", L.T("fwd"));
        Add(r, "Ctrl + ← →", L.T("skipmin"));
        Add(r, "↑ ↓", L.T("volume"));
        Add(r, "F", L.T("full"));
        Add(r, L.T("kesc"), L.T("unfull"));
        Add(r, "M", L.T("mute"));
        Add(r, "A", L.T("format"));
        Add(r, "C", L.T("image"));
        Add(r, "P", L.T("share"));
        Add(r, "I", L.T("tech"));
        Add(r, "Ctrl + O", L.T("open"));
        Add(r, "F1", L.T("keys"));
        return new InfoForm(L.T("keys"), null, r, 110, false, scale);
    }
}
