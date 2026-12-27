// Langue audio et de sous-titres preferee pour les films.
using System;
using System.Collections.Generic;
using System.IO;
using System.Collections;
using System.Globalization;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class TrackLanguages
{
    // Codes possibles dans les fichiers video (ISO 639-1 et 639-2).
    static readonly Dictionary<string, string> aliases = new Dictionary<string, string>
    {
        { "fr", "fr,fre,fra" }, { "en", "en,eng" }, { "es", "es,spa" }, { "pt", "pt,por" }, { "it", "it,ita" }, { "de", "de,ger,deu" },
        { "nl", "nl,dut,nld" }, { "pl", "pl,pol" }, { "tr", "tr,tur" }, { "ru", "ru,rus" }, { "uk", "uk,ukr" }, { "ar", "ar,ara" },
        { "hi", "hi,hin" }, { "zh", "zh,chi,zho" }, { "ja", "ja,jpn" }, { "ko", "ko,kor" },
    };
    readonly string file;

    // Vide = langue de l'interface. Pour les sous-titres, "no" = jamais.
    public string Audio = "", Subs = "";

    public TrackLanguages(string dataDir)
    {
        file = Path.Combine(dataDir, "langues-films.txt");
        try
        {
            string[] p = File.Exists(file) ? File.ReadAllText(file).Trim().Split('|') : new string[0];
            if (p.Length != 2) return;
            if (aliases.ContainsKey(p[0])) Audio = p[0];
            if (aliases.ContainsKey(p[1]) || p[1] == "no") Subs = p[1];
        }
        catch (IOException) { }
    }

    public void Save() { try { File.WriteAllText(file, Audio + "|" + Subs); } catch (IOException) { } }

    static string List(string code) { return aliases[code == "" || code == "no" ? L.Current : code]; }

    public string AudioList { get { return List(Audio); } }
    public string SubsList { get { return List(Subs); } }
    public string SubsTrack { get { return Subs == "no" ? "no" : "auto"; } }

    // Pour le prochain film : mpv choisit les pistes au chargement.
    public void Apply(Player player)
    {
        player.Command("set", "alang", AudioList);
        player.Command("set", "slang", SubsList);
        player.Command("set", "aid", "auto");
        player.Command("set", "sid", SubsTrack);
    }

    static bool Match(string lang, string list)
    {
        return lang != "" && Array.IndexOf(list.Split(','), lang.Split('-')[0].ToLowerInvariant()) >= 0;
    }

    static bool Flag(Dictionary<string, object> t, string key) { return t.ContainsKey(key) && (bool)t[key]; }

    // Pour le film en cours : mpv ne refait pas son choix, on applique donc les memes regles ici.
    public void Select(Player player, string tracks)
    {
        string audio = null, audioLang = "", full = null, forced = null;
        List<Dictionary<string, object>> all = new List<Dictionary<string, object>>();
        foreach (object o in new JavaScriptSerializer().Deserialize<ArrayList>(tracks)) all.Add((Dictionary<string, object>)o);
        foreach (Dictionary<string, object> t in all)
        {
            string type = (string)t["type"], id = Convert.ToString(t["id"], CultureInfo.InvariantCulture);
            string lang = t.ContainsKey("lang") ? (string)t["lang"] : "";
            if (type == "audio")
            {
                if (audio == null && Match(lang, AudioList)) { audio = id; audioLang = lang; }
                else if (audio == null && Flag(t, "selected")) audioLang = lang;
            }
            else if (type == "sub" && Match(lang, SubsList))
            {
                if (Flag(t, "forced")) forced = forced ?? id; else full = full ?? id;
            }
        }
        if (audio != null) player.Command("set", "aid", audio);
        string sub = Subs == "no" ? null : Match(audioLang, SubsList) ? forced : full ?? forced;
        player.Command("set", "sid", sub ?? "no");
    }

    public ToolStripMenuItem Menu(bool subs, Action changed)
    {
        ToolStripMenuItem root = new ToolStripMenuItem(L.T("pref"));
        List<string> codes = new List<string>(L.Codes);
        codes.Insert(0, "");
        if (subs) codes.Insert(1, "no");
        foreach (string c in codes)
        {
            string code = c;
            string text = code == "" ? L.T("langauto") + " (" + L.Names[L.Current] + ")" : code == "no" ? L.T("nosub") : L.Names[code];
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Checked = (subs ? Subs : Audio) == code;
            item.Click += delegate
            {
                if (subs) Subs = code; else Audio = code;
                Save();
                changed();
            };
            root.DropDownItems.Add(item);
        }
        return root;
    }
}
