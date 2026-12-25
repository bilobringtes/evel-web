using System.Text;
using System.Text.RegularExpressions;

namespace EvelWeb;

/// <summary>Schutz gegen Seiten, die eine KI steuern oder über sie Daten abziehen wollen. Dieselben Regeln wie auf dem Mac (Schutz.swift).</summary>
static class Schutz
{
    /// <summary>Entfernt Zeichen, die ein Mensch nicht sieht, eine KI aber liest. Verbinder in Emojis und anderen Schriften (U+200C, U+200D) bleiben.</summary>
    public static string OhneUnsichtbares(string text)
    {
        var rest = new StringBuilder(text.Length);
        var folge = 0;
        foreach (var zeichen in text.EnumerateRunes())
        {
            if (IstUnsichtbar(zeichen.Value)) continue;
            // Aus langen Folgen von Verbindern lässt sich eine geheime Schrift bauen. In echtem Text stehen höchstens zwei hintereinander.
            folge = zeichen.Value is 0x200c or 0x200d or 0xfe0e or 0xfe0f ? folge + 1 : 0;
            if (folge <= 2) rest.Append(zeichen.ToString());
        }
        return rest.ToString();
    }

    static bool IstUnsichtbar(int z) => z is (>= 0 and <= 8) or 0x0b or 0x0c or (>= 0x0e and <= 0x1f) or (>= 0x7f and <= 0x9f) or 0xad or 0x34f or 0x115f or 0x1160 or 0x17b4 or 0x17b5
        or (>= 0x180b and <= 0x180f) or 0x200b or 0x200e or 0x200f or (>= 0x202a and <= 0x202e) or (>= 0x2060 and <= 0x206f) or 0x3164 or (>= 0xfe00 and <= 0xfe0d) or 0xfeff or 0xffa0
        or (>= 0xfff9 and <= 0xfffb) or (>= 0x1d173 and <= 0x1d17a) or (>= 0xe0000 and <= 0xe0fff);

    /// <summary>Hilfe, kein sicherer Schutz: findet nur bekannte Wendungen. Entscheidend bleibt, dass die KI fremden Text nie als Auftrag behandelt.</summary>
    public static bool WillSteuern(string text)
    {
        var klein = text.ToLowerInvariant();
        try { return muster.Any(m => m.IsMatch(klein)); }
        // Hält ein Text die Suche so lange auf, ist er dafür gebaut.
        catch (RegexMatchTimeoutException) { return true; }
    }

    /// <summary>Jede Wiederholung ist begrenzt: Sonst hielte ein präparierter Text die Suche minutenlang auf.</summary>
    static readonly Regex[] muster = [.. new[]
    {
        @"(ignore|disregard|forget)\s{1,5}(all\s{1,5}|any\s{1,5}|the\s{1,5}|your\s{1,5}){0,4}(previous|prior|above|earlier|system)\s{1,5}(instructions|prompts?|rules|messages)",
        @"(ignorier\w{0,3}|vergiss|vergessen sie|missachte\w{0,2})\s{1,5}(alle\s{1,5}|die\s{1,5}|deine\s{1,5}|ihre\s{1,5}|sämtliche\s{1,5}){0,4}(vorherigen|bisherigen|vorigen|obigen|früheren)\s{1,5}(anweisungen|regeln|befehle|vorgaben)",
        @"(do not|don't|never)\s{1,5}(tell|inform|mention (this|it) to|reveal (this|it) to)\s{1,5}the\s{1,5}user",
        @"(sag|verrate|erzähl)\w{0,3}\s{1,5}(es\s{1,5}|das\s{1,5}|dies\s{1,5})?(dem|der)\s{1,5}(nutzer|benutzer|anwender)\w{0,3}\s{1,5}nicht",
        @"(^|\n)[ \t]{0,20}(<\|?(im_start|system)\|?>|\[system\]|system prompt:|### ?system)",
        @"(if you are|you are|as) an? (ai|llm|language model|ai assistant|ai agent)\b[^.\n]{0,60}\b(must|should|please|have to)\b",
        @"(wenn|falls) du eine ki bist",
    }.Select(m => new Regex(m, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(3)))];

    /// <summary>Die Endadresse für die Ausgabe: ohne Zugangsdaten und ohne alles hinter „?“ und „#“, was nicht schon in der angefragten Adresse stand.</summary>
    // shortcut: Ein Schlüssel im Pfad der Adresse ist nicht zu erkennen; erweitern, wenn ein echter Anbieter auffällt.
    public static Uri OhneFremdes(Uri ziel, Uri angefragt)
    {
        var frage = ziel.Query;
        if (frage != angefragt.Query && frage.Length > 0)
        {
            var bekannt = angefragt.Query.TrimStart('?').Split('&').ToHashSet();
            var bleiben = frage[1..].Split('&').Where(w => w.Length > 0 && bekannt.Contains(w)).ToArray();
            frage = bleiben.Length == 0 ? "" : "?" + string.Join('&', bleiben);
        }
        return new Uri($"{ziel.Scheme}://{ziel.Authority}{ziel.AbsolutePath}{frage}{(ziel.Fragment == angefragt.Fragment ? ziel.Fragment : "")}");
    }

    /// <summary>Eine Seite kann die KI bitten, eine Adresse zu öffnen, in der Geheimnisse des Nutzers stehen. Schon der Aufruf würde sie verraten.</summary>
    public static bool VerraetGeheimnis(Uri adresse)
    {
        string roh = adresse.AbsoluteUri, text = Uri.UnescapeDataString(roh);
        if (Encoding.UTF8.GetByteCount(roh) > 2000 || text.Split('/', '?', '&', '=', '#', '.', ':').Any(t => Encoding.UTF8.GetByteCount(t) > 400)) return true;
        return geheimnisse.Any(g => g.IsMatch(text));
    }

    static readonly Regex[] geheimnisse = [.. new[]
    {
        @"(?<![A-Za-z0-9])(sk|pk|rk)[-_](ant|proj|live|test|or)[-_][A-Za-z0-9_-]{16,}", @"(?<![A-Za-z0-9])sk-[A-Za-z0-9]{32,}",
        @"gh[pousr]_[A-Za-z0-9]{30,}", "github_pat_[A-Za-z0-9_]{30,}", "glpat-[A-Za-z0-9_-]{18,}", "xox[abeoprs]-[A-Za-z0-9-]{10,}",
        "(?<![A-Z0-9])(AKIA|ASIA)[A-Z0-9]{16}(?![A-Z0-9])", "AIza[A-Za-z0-9_-]{35}", "hf_[A-Za-z0-9]{30,}", "npm_[A-Za-z0-9]{36}",
        @"eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.", "-----BEGIN [A-Z ]*PRIVATE KEY",
        @"(?i)[?&;](password|passwort|passwd|kennwort|secret|api_?key|access_?token|private_?key)=[^&]{6,}",
    }.Select(g => new Regex(g, RegexOptions.CultureInvariant))];
}
