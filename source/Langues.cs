// Traductions : lues dans Langues.txt, integre au programme.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

static class L
{
    public static readonly List<string> Codes = new List<string>();
    public static readonly Dictionary<string, string> Names = new Dictionary<string, string>();
    static readonly Dictionary<string, Dictionary<string, string>> texts = new Dictionary<string, Dictionary<string, string>>();
    static readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LecteurFilm", "langue.txt");

    public static string Current { get; private set; }  // langue affichee
    public static string Choice { get; private set; }   // choix de l'utilisateur, vide = automatique

    static L()
    {
        List<string> keys = new List<string>();
        Dictionary<string, string> block = null;
        int n = 0;
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("langues"))
        using (StreamReader r = new StreamReader(s, Encoding.UTF8))
            for (string line; (line = r.ReadLine()) != null; )
            {
                if (line.Length == 0) continue;
                if (line[0] == '[')
                {
                    string[] p = line.Trim('[', ']').Split('=');
                    n = 0;
                    if (p.Length < 2) continue;
                    block = new Dictionary<string, string>();
                    texts[p[0]] = block;
                    Names[p[0]] = p[1];
                    Codes.Add(p[0]);
                }
                else if (block == null) keys.Add(line);
                else if (n < keys.Count) block[keys[n++]] = line.Replace("\\n", "\n");
            }
        string saved = "";
        try { if (File.Exists(file)) saved = File.ReadAllText(file).Trim(); } catch (IOException) { }
        Use(saved);
    }

    static void Use(string code)
    {
        Choice = texts.ContainsKey(code) ? code : "";
        string system = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        Current = Choice != "" ? Choice : texts.ContainsKey(system) ? system : "en";
    }

    public static void Choose(string code)
    {
        Use(code);
        try { File.WriteAllText(file, Choice); } catch (IOException) { }
    }

    public static bool RightToLeft { get { return Current == "ar"; } }

    public static string T(string key) { return T(Current, key); }

    public static string T(string lang, string key)
    {
        string s;
        return texts[lang].TryGetValue(key, out s) || texts["fr"].TryGetValue(key, out s) ? s : key;
    }

    // Langue du telephone : choix memorise (cookie), sinon langue du navigateur.
    public static string ForBrowser(string cookie, string accept)
    {
        Match m = Regex.Match(cookie ?? "", @"(?:^|;)\s*langue=([a-z]{2})");
        if (m.Success && texts.ContainsKey(m.Groups[1].Value)) return m.Groups[1].Value;
        foreach (string part in (accept ?? "").Split(','))
        {
            string code = part.Trim().Split(';', '-')[0].ToLowerInvariant();
            if (texts.ContainsKey(code)) return code;
        }
        return Current;
    }

    // Remplace {{cle}} par le texte pour du HTML, et [[cle]] par une chaine JavaScript.
    public static string Fill(string lang, string template)
    {
        template = Regex.Replace(template, @"\{\{(\w+)\}\}", delegate(Match m) { return WebUtility.HtmlEncode(T(lang, m.Groups[1].Value)); });
        return Regex.Replace(template, @"\[\[(\w+)\]\]", delegate(Match m)
        {
            return "'" + T(lang, m.Groups[1].Value).Replace("\\", "\\\\").Replace("'", "\\'").Replace("<", "\\x3c").Replace("\n", "\\n") + "'";
        });
    }
}
