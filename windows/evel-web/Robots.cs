using System.Collections.Concurrent;
using System.Text;

namespace EvelWeb;

/// <summary>Holt und merkt sich die Regeln, die ein Anbieter automatischen Lesern gibt. Sie gelten für die gelesene Seite selbst, nicht für das, was sie nachlädt.</summary>
static class Robots
{
    public static readonly ConcurrentDictionary<string, (RobotsRegeln Regeln, DateTime Gelesen)> Bekannt = new();

    /// <summary>Wirft, wenn der Anbieter nicht antwortet.</summary>
    public static async Task<bool> Erlaubt(Uri adresse, CancellationToken ende = default)
    {
        var ort = new Uri(adresse, "/robots.txt");
        if (Bekannt.TryGetValue(ort.AbsoluteUri, out var alt) && DateTime.UtcNow - alt.Gelesen < TimeSpan.FromHours(1)) return alt.Regeln.Erlaubt(adresse);
        var antwort = await Laden.Hole(ort, 500_000, TimeSpan.FromSeconds(8), mitRegeln: false, ende: ende);
        // Nach RFC 9309 gilt: Gibt es keine Datei (4xx), ist alles erlaubt. Ist der Anbieter gestört (5xx), wird nicht gelesen.
        if (antwort.Status >= 500) throw new LeseFehler(Grund.Status, status: antwort.Status);
        var regeln = new RobotsRegeln(antwort.Status == 200 ? Encoding.UTF8.GetString(antwort.Daten) : "", Browser.Name);
        if (Bekannt.Count >= 200) Bekannt.Clear();
        Bekannt[ort.AbsoluteUri] = (regeln, DateTime.UtcNow);
        return regeln.Erlaubt(adresse);
    }
}

/// <summary>Die Regeln einer robots.txt nach RFC 9309. Ohne reguläre Ausdrücke, damit eine böswillige Datei das Programm nicht aufhält.</summary>
sealed class RobotsRegeln
{
    sealed class Regel
    {
        public readonly bool Erlaubt;
        /// <summary>Bytes des Musters: Das längste passende gewinnt.</summary>
        public readonly int Laenge;
        readonly bool amEnde;
        readonly byte[][] stuecke;

        public Regel(string wert, bool erlaubt)
        {
            Erlaubt = erlaubt;
            var bytes = Prozent(wert);
            Laenge = bytes.Length;
            amEnde = bytes[^1] == '$';
            stuecke = [.. Encoding.ASCII.GetString(amEnde ? bytes[..^1] : bytes).Split('*').Select(s => Encoding.ASCII.GetBytes(s))];
        }

        // Die früheste Fundstelle je Stück genügt: Sie lässt den folgenden Stücken am meisten Platz.
        public bool Passt(ReadOnlySpan<byte> text)
        {
            if (!text.StartsWith(stuecke[0])) return false;
            if (stuecke.Length == 1) return !amEnde || stuecke[0].Length == text.Length;
            text = text[stuecke[0].Length..];
            foreach (var mitte in stuecke.AsSpan(1, stuecke.Length - 2))
            {
                var stelle = text.IndexOf(mitte);
                if (stelle < 0) return false;
                text = text[(stelle + mitte.Length)..];
            }
            return amEnde ? text.EndsWith(stuecke[^1]) : text.IndexOf(stuecke[^1]) >= 0;
        }
    }

    readonly Regel[] regeln;

    public RobotsRegeln(string text, string produkt)
    {
        var gruppen = new List<(List<string> Namen, List<Regel> Regeln)>();
        var inRegeln = false;
        foreach (var roh in text.TrimStart('\ufeff').Split('\r', '\n', '\v', '\f', '\u0085', '\u2028', '\u2029'))
        {
            var zeile = roh.Split('#')[0];
            var doppelpunkt = zeile.IndexOf(':');
            if (doppelpunkt < 0) continue;
            string was = zeile[..doppelpunkt].Trim().ToLowerInvariant(), wert = zeile[(doppelpunkt + 1)..].Trim();
            if (was == "user-agent")
            {
                if (gruppen.Count == 0 || inRegeln) { gruppen.Add(([], [])); inRegeln = false; }
                // Nur der Name ohne Version: "evel-web/1.0" wird "evel-web".
                gruppen[^1].Namen.Add(wert == "*" ? "*" : string.Concat(wert.TakeWhile(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')).ToLowerInvariant());
            }
            else if (was is "allow" or "disallow" && gruppen.Count > 0)
            {
                inRegeln = true;
                if (wert.Length > 0) gruppen[^1].Regeln.Add(new Regel(wert, was == "allow"));
            }
        }
        // Eigene Regeln gehen vor; "*" gilt nur, wenn es keine gibt.
        var eigene = gruppen.Where(g => g.Namen.Contains(produkt.ToLowerInvariant())).ToList();
        regeln = [.. (eigene.Count == 0 ? gruppen.Where(g => g.Namen.Contains("*")) : eigene).SelectMany(g => g.Regeln)];
    }

    public bool Erlaubt(Uri adresse)
    {
        if (adresse.AbsolutePath == "/robots.txt") return true;
        var ziel = Prozent(adresse.PathAndQuery);
        Regel? beste = null;
        foreach (var r in regeln)
            if (r.Passt(ziel) && (beste is null || r.Laenge > beste.Laenge || r.Laenge == beste.Laenge && r.Erlaubt)) beste = r;
        return beste?.Erlaubt ?? true;
    }

    /// <summary>Jedes Byte außerhalb von ASCII wird zu %XX. Vorhandenes %XX bleibt.</summary>
    static byte[] Prozent(string s) => Encoding.ASCII.GetBytes(string.Concat(Encoding.UTF8.GetBytes(s).Select(b => b < 0x80 ? ((char)b).ToString() : $"%{b:X2}")));
}
