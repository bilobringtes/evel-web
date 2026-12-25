using System.Globalization;
using System.Text;

namespace EvelWeb;

/// <summary>Passende Abschnitte zu Suchwörtern. Dieselbe Wertung wie auf dem Mac (Stellen.swift).</summary>
static class Stellen
{
    record Abschnitt(int Start, string Text, string Pfad, bool TabelleOderListe, bool Doppelpunkt);

    /// <summary>Nur die Abschnitte, die zu den Suchwörtern passen: die besten zuerst, bis `laenge` Zeichen voll sind, ausgegeben in der Reihenfolge des Textes. Null: Nichts passt.</summary>
    public static string? Finde(string suche, string text, int laenge)
    {
        var terme = SuchWorte(suche);
        if (terme.Length == 0 || laenge <= 0) return null;
        var bl = Bloecke(text);
        if (bl.Count == 0) return null;

        var bekannt = new Dictionary<string, List<(int, double)>>();
        List<(int I, double G)> Passend(string w)
        {
            if (bekannt.TryGetValue(w, out var c)) return c;
            var r = new List<(int, double)>();
            for (var i = 0; i < terme.Length; i++)
            {
                var q = terme[i];
                if (w == q) r.Add((i, 1));
                else if (q.Length >= 4 && w.Contains(q) || w.Length >= 4 && q.StartsWith(w, StringComparison.Ordinal)) r.Add((i, 0.6));
            }
            return bekannt[w] = r;
        }

        // Überschriften zählen doppelt.
        var tfs = new List<double[]>(); var laengen = new List<double>();
        var (pfad, imPfad) = ("", Array.Empty<string>());
        foreach (var b in bl)
        {
            var tf = new double[terme.Length];
            var koerper = Woerter(b.Text);
            foreach (var w in koerper) foreach (var (i, g) in Passend(w)) tf[i] += g;
            if (b.Pfad != pfad) (pfad, imPfad) = (b.Pfad, Woerter(b.Pfad));
            foreach (var w in imPfad) foreach (var (i, g) in Passend(w)) tf[i] += 2 * g;
            tfs.Add(tf); laengen.Add(Math.Max(koerper.Length, 1));
        }

        // BM25 (k1 = 1.2, b = 0.75). Mehr verschiedene Suchworte kommen vor Wiederholungen.
        double n = bl.Count, schnitt = Math.Max(laengen.Sum() / n, 1);
        var idf = terme.Select((_, i) => { var df = tfs.Count(tf => tf[i] > 0); return Math.Log(1 + (n - df + 0.5) / (df + 0.5)); }).ToArray();
        var rang = tfs.Select((tf, k) => (Idx: k, Anzahl: tf.Count(x => x > 0), Wert: tf.Select((x, i) => x > 0 ? idf[i] * x * 2.2 / (x + 1.2 * (0.25 + 0.75 * laengen[k] / schnitt)) : 0).Sum()))
            .Where(r => r.Anzahl > 0).OrderByDescending(r => r.Anzahl).ThenByDescending(r => r.Wert);

        var gewaehlt = new List<(int Von, int Bis, string Kopf, string Text)>();
        var belegt = new HashSet<int>();
        var verbraucht = 0;
        foreach (var r in rang)
        {
            if (belegt.Contains(r.Idx)) continue;
            var b = bl[r.Idx];
            var kopf = T($"[ab Zeichen {b.Start}, {(b.Pfad == "" ? "ohne Überschrift" : b.Pfad)}]", $"[from character {b.Start}, {(b.Pfad == "" ? "no heading" : b.Pfad)}]");
            var platz = laenge - verbraucht - (gewaehlt.Count == 0 ? 0 : 2) - kopf.Length - 1;
            if (platz < 3) continue;
            // Tabelle oder Liste direkt nach einem Hit mit Doppelpunkt gehört dazu.
            var bis = r.Idx + 1 < bl.Count && b.Doppelpunkt && bl[r.Idx + 1].TabelleOderListe && !belegt.Contains(r.Idx + 1) ? r.Idx + 1 : r.Idx;
            var koerper = bis > r.Idx ? b.Text + "\n\n" + bl[bis].Text : b.Text;
            if (koerper.Length > platz) (bis, koerper) = (r.Idx, b.Text);
            var voll = koerper.Length > platz;
            if (voll) koerper = koerper[..Seite.Schnitt(koerper, platz - 2)] + " …";
            belegt.Add(r.Idx); belegt.Add(bis);
            verbraucht += (gewaehlt.Count == 0 ? 0 : 2) + kopf.Length + 1 + koerper.Length;
            gewaehlt.Add((r.Idx, bis, kopf, koerper));
            if (voll) break;
        }
        if (gewaehlt.Count == 0) return null;
        // Was im Text direkt aufeinander folgt, bleibt ein Stück mit einer Fundstelle.
        var ausgabe = new StringBuilder(); var vorher = -2;
        foreach (var s in gewaehlt.OrderBy(s => s.Von))
        {
            if (ausgabe.Length > 0) ausgabe.Append("\n\n");
            if (vorher != s.Von - 1 || bl[s.Von].Pfad != bl[s.Von - 1].Pfad) ausgabe.Append(s.Kopf).Append('\n');
            ausgabe.Append(s.Text);
            vorher = s.Bis;
        }
        return ausgabe.ToString();
    }

    /// <summary>Geteilt an Leerzeilen. Code und Tabellen bleiben ganz, lange Blöcke werden an Zeilenenden geteilt.</summary>
    static List<Abschnitt> Bloecke(string text)
    {
        var aus = new List<Abschnitt>();
        var stapel = new List<(int Stufe, string Text)>();
        int start = -1, ende = 0; string erste = "", pfad = "", startPfad = ""; var code = false;

        void Schliessen()
        {
            if (start < 0) return;
            var t = text[start..ende];
            aus.Add(new(start, t, startPfad, erste.StartsWith('|') || ListenStart(erste), t.TrimEnd().EndsWith(':')));
            start = -1;
        }

        for (var a = 0; a <= text.Length;)
        {
            var b = text.IndexOf('\n', a);
            if (b < 0) b = text.Length;
            var t = text[a..b].Trim();
            if (!code && t == "") Schliessen();
            else
            {
                if (!code && Ueberschrift(t) is { } u)
                {
                    Schliessen();
                    while (stapel.Count > 0 && stapel[^1].Stufe >= u.Stufe) stapel.RemoveAt(stapel.Count - 1);
                    // Eine riesige Überschrift zählte sonst bei jedem Abschnitt mit, und die Suche dauerte Minuten.
                    stapel.Add((u.Stufe, u.Text[..Seite.Schnitt(u.Text, 200)]));
                    pfad = string.Join(" › ", stapel.Select(s => s.Text).Where(s => s != ""));
                }
                if (start >= 0 && b - start > 2000) Schliessen();
                if (start < 0) (start, startPfad, erste) = (a, pfad, t);
                ende = b;
                if (t.StartsWith("```", StringComparison.Ordinal)) code = !code;
            }
            a = b + 1;
        }
        Schliessen();
        return aus;
    }

    static (int Stufe, string Text)? Ueberschrift(string t)
    {
        var n = t.TakeWhile(c => c == '#').Count();
        return n is >= 1 and <= 6 && t.Length > n && t[n] == ' ' ? (n, t[n..].Trim()) : null;
    }

    static bool ListenStart(string t)
    {
        if (t.Length >= 2 && t[0] is '-' or '*' or '+' && t[1] == ' ') return true;
        var ziffern = t.TakeWhile(char.IsDigit).Count();
        return ziffern > 0 && t.Length > ziffern + 1 && t[ziffern] is '.' or ')' && t[ziffern + 1] == ' ';
    }

    /// <summary>Klein, ohne Punkte und Akzente, ß = ss.</summary>
    static string[] Woerter(string s)
    {
        var klar = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c == 'ß') klar.Append("ss"); else klar.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return klar.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    static readonly HashSet<string> stopp = [.. ("der die das den dem des ein eine einer einem einen und oder ist sind im in am an auf mit von zu zum zur fur auch nicht wie als bei es sie er "
        + "the and or of to is a for with on at by it be as that this").Split(' ')];

    static string[] SuchWorte(string s)
    {
        var alle = Woerter(s).Where(w => w.Length > 1).ToArray();
        var ohne = alle.Where(w => !stopp.Contains(w)).ToArray();
        return [.. (ohne.Length == 0 ? alle : ohne).Distinct()];
    }
}
