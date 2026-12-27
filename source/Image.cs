// Reglages de l'image : equaliseur de mpv, plus un petit shader pour la chaleur et le contraste dynamique.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

class ImageSettings
{
    public const int Count = 7, PresetCount = 4;
    static readonly string[] Properties = { "brightness", "contrast", "saturation", "gamma", "hue" };
    public const int Warmth = 5, Dynamic = 6;

    static readonly int[][] Presets =
    {
        new[] { 0, 0, 0, 0, 0, 0, 0 },
        new[] { 0, 8, 18, 0, 0, -8, 60 },
        new[] { 0, 2, 4, -3, 0, 18, 0 },
        new[] { 2, 0, 5, 12, 0, 0, 70 },
    };

    public readonly int[] Values = new int[Count];
    readonly string file, shader;
    bool shaderLoaded;

    public ImageSettings(string dataDir)
    {
        file = Path.Combine(dataDir, "image.txt");
        shader = Path.Combine(dataDir, "image.glsl");
        if (!File.Exists(file)) return;
        string[] p = File.ReadAllText(file).Split(' ');
        for (int i = 0; i < Values.Length && i < p.Length; i++)
        {
            int v;
            if (int.TryParse(p[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v)) Values[i] = Math.Max(Min(i), Math.Min(100, v));
        }
    }

    public static int Min(int i) { return i == Dynamic ? 0 : -100; }

    public void Load(int preset) { Presets[preset].CopyTo(Values, 0); }

    // Mode dont les valeurs sont exactement celles en cours, ou -1.
    public int Preset()
    {
        return Array.FindIndex(Presets, delegate(int[] p)
        {
            for (int i = 0; i < Count; i++) if (p[i] != Values[i]) return false;
            return true;
        });
    }

    public void Save()
    {
        string[] s = Array.ConvertAll(Values, delegate(int v) { return v.ToString(CultureInfo.InvariantCulture); });
        try { File.WriteAllText(file, string.Join(" ", s)); } catch (IOException) { }
    }

    public void Apply(Player player)
    {
        for (int i = 0; i < Properties.Length; i++) player.Command("set", Properties[i], Values[i].ToString(CultureInfo.InvariantCulture));
        bool need = Values[Warmth] != 0 || Values[Dynamic] != 0;
        if (need)
            player.Command("set", "glsl-shader-opts", string.Format(CultureInfo.InvariantCulture, "chaleur={0:0.00},dynamique={1:0.00}", Values[Warmth] / 100.0, Values[Dynamic] / 100.0));
        if (need == shaderLoaded) return;
        if (need)
        {
            File.WriteAllText(shader, Shader);
            player.Command("change-list", "glsl-shaders", "append", shader);
        }
        else player.Command("change-list", "glsl-shaders", "clr", "");
        shaderLoaded = need;
    }

    // Premiere passe : mesure la luminosite de la scene sur une grille de points, lissee dans le temps.
    // Seconde passe : eclaircit les scenes sombres et renforce les noirs delaves, sans ecraser les blancs.
    const string Shader = @"//!PARAM chaleur
//!TYPE float
//!MINIMUM -1.0
//!MAXIMUM 1.0
0.0

//!PARAM dynamique
//!TYPE float
//!MINIMUM 0.0
//!MAXIMUM 1.0
0.0

//!BUFFER SCENE
//!VAR float moyenne
//!VAR float ecart
//!VAR float pret
//!STORAGE

//!HOOK OUTPUT
//!BIND HOOKED
//!BIND SCENE
//!SAVE MESURE
//!WIDTH 1
//!HEIGHT 1
//!COMPONENTS 4
//!COMPUTE 1 1
//!DESC Lecteur Film : mesure de la scene
void hook() {
    float s = 0.0, s2 = 0.0;
    for (int y = 0; y < 18; y++)
        for (int x = 0; x < 32; x++) {
            vec3 c = clamp(HOOKED_tex((vec2(x, y) + 0.5) / vec2(32.0, 18.0)).rgb, 0.0, 1.0);
            float l = dot(c, vec3(0.2126, 0.7152, 0.0722));
            s += l;
            s2 += l * l;
        }
    float m = s / 576.0;
    float e = sqrt(max(s2 / 576.0 - m * m, 0.0));
    if (pret != 1.0) {
        moyenne = m;
        ecart = e;
        pret = 1.0;
    } else {
        float k = abs(m - moyenne) > 0.12 ? 0.5 : 0.05;
        moyenne = mix(moyenne, m, k);
        ecart = mix(ecart, e, k);
    }
    imageStore(out_image, ivec2(0, 0), vec4(moyenne, ecart, 0.0, 1.0));
}

//!HOOK OUTPUT
//!BIND HOOKED
//!BIND MESURE
//!DESC Lecteur Film : chaleur et contraste dynamique
vec4 hook() {
    vec4 c = HOOKED_tex(HOOKED_pos);
    vec3 v = c.rgb * vec3(1.0 + 0.12 * chaleur, 1.0, 1.0 - 0.18 * chaleur);
    v /= max(1.0, 1.0 + 0.12 * chaleur);
    v /= max(1.0, 1.0 - 0.18 * chaleur);
    vec2 m = MESURE_tex(vec2(0.5)).rg;
    float bas = clamp(m.x - 2.0 * m.y, 0.0, 0.10) * dynamique;
    float haut = clamp(m.x + 2.0 * m.y, 0.35, 1.0);
    float g = mix(1.0, 1.0 / haut, 0.6 * dynamique);
    float l = max(dot(v, vec3(0.2126, 0.7152, 0.0722)), 1e-5);
    float n = max(l - bas, 0.0) / (1.0 - bas);
    n = g * n / (1.0 + (g - 1.0) * n);
    return vec4(clamp(v * (n / l), 0.0, 1.0), c.a);
}
";
}

class ImageForm : Form
{
    readonly Slider[] sliders = new Slider[ImageSettings.Count];
    readonly Label[] numbers = new Label[ImageSettings.Count];
    readonly ImageSettings settings;
    readonly CheckBox box = new CheckBox();

    public ImageForm(ImageSettings settings, float scale, Action changed, bool gpu, Action<bool> gpuChanged)
    {
        this.settings = settings;
        Func<int, int> S = delegate(int v) { return (int)Math.Round(v * scale); };
        Text = L.T("image");
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(28, 28, 32);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9.5f);
        KeyPreview = true;
        KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };

        for (int i = 0; i < ImageSettings.PresetCount; i++)
        {
            int preset = i;
            Button b = new Button();
            b.Text = L.T("pre" + i);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 98);
            b.SetBounds(S(14) + i * S(108), S(14), S(102), S(32));
            b.Click += delegate { settings.Load(preset); Display(); changed(); settings.Save(); };
            Controls.Add(b);
        }
        for (int i = 0; i < sliders.Length; i++)
        {
            int index = i, y = S(62) + i * S(34), min = ImageSettings.Min(i);
            Label l = new Label();
            l.Text = L.T("img" + i);
            l.SetBounds(S(14), y, S(172), S(24));
            Slider s = new Slider();
            s.Maximum = 100 - min;
            s.SetBounds(S(188), y, S(200), S(24));
            s.Changed += delegate(double v, bool done)
            {
                int n = (int)Math.Round(v) + min;
                if (min < 0 && Math.Abs(n) <= 2) n = 0; // le zero est facile a retrouver
                settings.Values[index] = n;
                numbers[index].Text = n.ToString(CultureInfo.InvariantCulture);
                changed();
                if (done) settings.Save();
            };
            Label k = new Label();
            k.TextAlign = ContentAlignment.TopRight;
            k.SetBounds(S(390), y, S(46), S(24));
            sliders[i] = s;
            numbers[i] = k;
            Controls.AddRange(new Control[] { l, s, k });
        }
        box.Text = L.T("gpu");
        box.Checked = gpu;
        box.SetBounds(S(16), S(66) + sliders.Length * S(34), S(424), S(28));
        box.CheckedChanged += delegate { gpuChanged(box.Checked); };
        Controls.Add(box);
        ClientSize = new Size(S(450), S(62) + sliders.Length * S(34) + S(42));
        Display();
    }

    public void ShowDecoding(bool gpu) { box.Checked = gpu; }

    public void Display()
    {
        for (int i = 0; i < sliders.Length; i++)
        {
            sliders[i].Value = settings.Values[i] - ImageSettings.Min(i);
            numbers[i].Text = settings.Values[i].ToString(CultureInfo.InvariantCulture);
        }
    }
}
