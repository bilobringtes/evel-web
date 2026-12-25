using System.Buffers.Binary;
using System.Text;

namespace EvelWeb;

/// <summary>Reiner Text aus alten Word-Dateien (.doc seit Word 97) und RTF. Läuft nur im Käfig.</summary>
static class Word97
{
    static readonly Encoding westlich = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    // .doc: eine Datei voller kleiner Dateien. Der Text steht in „WordDocument“, wo welches Stück liegt, steht in „0Table“ oder „1Table“.

    public static string Doc(byte[] d)
    {
        var teile = new Verbund(d);
        if (teile.Lies("EncryptedPackage") is not null) throw new OfficeFehler(Datei.Fehler.Passwort);
        if (teile.Lies("WordDocument") is not { } w || w.Length < 0x1aa || U16(w, 0) != 0xa5ec) throw new OfficeFehler(Datei.Fehler.Unbekannt);
        var angaben = U16(w, 0x0a);
        if ((angaben & 0x100) != 0) throw new OfficeFehler(Datei.Fehler.Passwort);
        var tabelle = teile.Lies((angaben & 0x200) != 0 ? "1Table" : "0Table") ?? throw new OfficeFehler(Datei.Fehler.Beschaedigt);
        int zeichen = I32(w, 0x4c), p = I32(w, 0x1a2), ende = checked(p + I32(w, 0x1a6));
        // Davor können Formatangaben stehen.
        while (tabelle[p] == 1) p += 3 + U16(tabelle, p + 1);
        if (tabelle[p] != 2 || ende > tabelle.Length) throw new OfficeFehler(Datei.Fehler.Beschaedigt);
        int laenge = I32(tabelle, p + 1), stuecke = (laenge - 4) / 12;
        p += 5;
        var text = new StringBuilder();
        for (var i = 0; i < stuecke; i++)
        {
            int von = I32(tabelle, p + 4 * i), bis = Math.Min(I32(tabelle, p + 4 * i + 4), zeichen), ort = I32(tabelle, p + 4 * (stuecke + 1) + 8 * i + 2);
            if (bis <= von) continue;
            text.Append((ort & 0x40000000) != 0 ? westlich.GetString(w, (ort & 0x3fffffff) / 2, bis - von) : Encoding.Unicode.GetString(w, ort, checked(2 * (bis - von))));
            if (text.Length > 2 * Seite.Hoechstens) break;
        }
        var aus = new StringBuilder();
        // Felder: zwischen 0x13 und 0x14 steht der Befehl, danach bis 0x15 das Ergebnis.
        var befehl = new Stack<bool>();
        foreach (var c in text.ToString())
        {
            if (c == 0x13) befehl.Push(true);
            else if (c == 0x14) { if (befehl.TryPop(out _)) befehl.Push(false); }
            else if (c == 0x15) befehl.TryPop(out _);
            else if (!befehl.Contains(true)) aus.Append(c switch { '\r' or '\v' or '\f' => "\n", '\a' => "\t", '\t' => "\t", '\u001e' => "-", < ' ' => "", _ => c.ToString() });
        }
        return aus.ToString().Trim();
    }

    static int U16(byte[] b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o));
    static int I32(byte[] b, int o) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(o));

    sealed class Verbund
    {
        readonly byte[] d;
        readonly int block, grenze;
        readonly int[] kette, kleineKette;
        readonly byte[] kleine;
        readonly Dictionary<string, (int Start, int Laenge)> dateien = [];

        public Verbund(byte[] daten)
        {
            d = daten;
            block = 1 << U16(d, 0x1e);
            if (block is not (512 or 4096)) throw new OfficeFehler(Datei.Fehler.Beschaedigt);
            grenze = I32(d, 0x38);
            var tafeln = Enumerable.Range(0, 109).Select(i => I32(d, 0x4c + 4 * i)).ToList();
            for (int weiter = I32(d, 0x44), n = 0; weiter >= 0 && n < d.Length / block; n++)
            {
                for (var i = 0; i < block / 4 - 1; i++) tafeln.Add(I32(d, Ort(weiter) + 4 * i));
                weiter = I32(d, Ort(weiter) + block - 4);
            }
            kette = [.. tafeln.Where(t => t >= 0).SelectMany(t => Enumerable.Range(0, block / 4).Select(i => I32(d, Ort(t) + 4 * i)))];
            kleineKette = Zahlen(Folge(I32(d, 0x3c)));
            var liste = Folge(I32(d, 0x30));
            var wurzel = (Start: -1, Laenge: 0);
            for (var o = 0; o + 128 <= liste.Length; o += 128)
            {
                var name = Encoding.Unicode.GetString(liste, o, Math.Clamp(U16(liste, o + 64) - 2, 0, 62));
                var eintrag = (I32(liste, o + 116), I32(liste, o + 120));
                if (liste[o + 66] == 5) wurzel = eintrag; else if (liste[o + 66] == 2) dateien.TryAdd(name, eintrag);
            }
            kleine = Folge(wurzel.Start);
        }

        int Ort(int nummer) => checked((nummer + 1) * block);

        byte[] Folge(int start)
        {
            var aus = new MemoryStream();
            // Eine Kette im Kreis endet, sobald sie länger ist als die ganze Datei.
            for (var n = 0; start >= 0 && n <= d.Length / block; n++)
            {
                aus.Write(d, Ort(start), Math.Min(block, d.Length - Ort(start)));
                start = kette[start];
            }
            return aus.ToArray();
        }

        static int[] Zahlen(byte[] b) => [.. Enumerable.Range(0, b.Length / 4).Select(i => I32(b, 4 * i))];

        public byte[]? Lies(string name)
        {
            if (!dateien.TryGetValue(name, out var e) || e.Laenge < 0) return null;
            byte[] ganz;
            if (e.Laenge >= grenze) ganz = Folge(e.Start);
            else
            {
                var aus = new MemoryStream();
                for (int k = e.Start, n = 0; k >= 0 && n <= kleineKette.Length; k = kleineKette[k], n++) aus.Write(kleine, 64 * k, Math.Min(64, kleine.Length - 64 * k));
                ganz = aus.ToArray();
            }
            return ganz[..Math.Min(e.Laenge, ganz.Length)];
        }
    }

    // RTF

    /// <summary>Gruppen, deren Inhalt kein Text des Dokuments ist.</summary>
    static readonly HashSet<string> stumm = ["fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "header", "headerl", "headerr", "headerf", "footer", "footerl", "footerr", "footerf", "fldinst", "themedata", "listtable", "listoverridetable", "generator", "xmlnstbl"];

    public static string Rtf(byte[] daten)
    {
        var s = Encoding.Latin1.GetString(daten);
        var aus = new StringBuilder();
        var stapel = new Stack<(bool Stumm, int Ersatz)>();
        var (still, ersatz, weg) = (false, 1, 0);
        var bytes = new List<byte>();
        var schrift = westlich;
        void Bytes() { if (bytes.Count > 0) aus.Append(schrift.GetString(bytes.ToArray())); bytes.Clear(); }
        void Schreibe(string t) { if (weg > 0) { weg--; return; } if (!still) { Bytes(); aus.Append(t); } }
        for (var i = 0; i < s.Length && aus.Length <= Seite.Hoechstens;)
        {
            var c = s[i++];
            if (c == '{') { stapel.Push((still, ersatz)); weg = 0; }
            else if (c == '}') { weg = 0; if (!stapel.TryPop(out var alt)) break; (still, ersatz) = alt; }
            else if (c is '\r' or '\n') { }
            else if (c != '\\') Schreibe(c < 0x80 ? c.ToString() : schrift.GetString([(byte)c]));
            else if (i >= s.Length) break;
            else if (!char.IsAsciiLetter(s[i]))
            {
                c = s[i++];
                if (c == '\'' && i + 2 <= s.Length && byte.TryParse(s.AsSpan(i, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
                {
                    i += 2;
                    if (weg > 0) weg--; else if (!still) bytes.Add(b);
                }
                else if (c == '*') still = true;
                else if (c is '\\' or '{' or '}') Schreibe(c.ToString());
                else if (c == '~') Schreibe(" ");
                else if (c == '_') Schreibe("-");
                else if (c is '\r' or '\n') Schreibe("\n");
            }
            else
            {
                var a = i;
                while (i < s.Length && char.IsAsciiLetter(s[i]) && i - a < 32) i++;
                var wort = s[a..i];
                a = i;
                if (i < s.Length && s[i] == '-') i++;
                while (i < s.Length && char.IsAsciiDigit(s[i]) && i - a < 11) i++;
                var hatZahl = int.TryParse(s.AsSpan(a, i - a), out var zahl);
                if (i < s.Length && s[i] == ' ') i++;
                if (stumm.Contains(wort)) still = true;
                else if (wort is "par" or "line" or "sect" or "page" or "row") Schreibe("\n");
                else if (wort is "tab" or "cell") Schreibe("\t");
                else if (wort == "emdash") Schreibe("—");
                else if (wort == "endash") Schreibe("–");
                else if (wort == "bullet") Schreibe("•");
                else if (wort == "lquote") Schreibe("‘");
                else if (wort == "rquote") Schreibe("’");
                else if (wort == "ldblquote") Schreibe("“");
                else if (wort == "rdblquote") Schreibe("”");
                else if (wort == "uc" && hatZahl) ersatz = Math.Max(0, zahl);
                else if (wort == "u" && hatZahl) { weg = 0; Schreibe(((char)(ushort)zahl).ToString()); weg = ersatz; }
                else if (wort == "bin" && hatZahl) i = Math.Min(s.Length, i + Math.Max(0, zahl));
                else if (wort == "ansicpg" && hatZahl) { try { schrift = CodePagesEncodingProvider.Instance.GetEncoding(zahl) ?? westlich; } catch (Exception) { } }
            }
        }
        Bytes();
        return aus.ToString().Trim();
    }
}
