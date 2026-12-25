using System.Runtime.InteropServices;
using System.Text;

namespace EvelWeb;

/// <summary>Legt heruntergeladene Dokumente sicher in „Downloads\EVEL Web“ ab. Geöffnet werden sie nie.</summary>
static class Ablage
{
    /// <summary>So viel darf im Ordner insgesamt liegen, damit eine irregeführte KI nicht die Festplatte füllt.</summary>
    public const long Hoechstens = 1_000_000_000;

    public static string Ordner()
    {
        Marshal.ThrowExceptionForHR(SHGetKnownFolderPath(new("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var zeiger));
        try { return Path.Combine(Marshal.PtrToStringUni(zeiger)!, "EVEL Web"); } finally { Marshal.FreeCoTaskMem(zeiger); }
    }

    /// <summary>Sicherer Dateiname aus einem fremden Vorschlag.</summary>
    public static string Name(string vorschlag)
    {
        var letzter = Schutz.OhneUnsichtbares(vorschlag.Split('/', '\\', ':')[^1]).Normalize(NormalizationForm.FormC);
        // Diese Zeichen verbietet Windows. Punkte und Leerzeichen am Ende ließe es still weg, dann stünde dort ein anderer Name.
        var s = string.Concat(letzter.Where(c => !char.IsControl(c) && c is not ('<' or '>' or '"' or '|' or '?' or '*' or '\u2028' or '\u2029'))).Trim().TrimStart('.', ' ').TrimEnd('.', ' ');
        // Die Endung bleibt beim Kürzen erhalten.
        var endung = s.Length > 120 && Path.GetExtension(s) is { Length: <= 60 } e ? e : "";
        if (s.Length > 120) s = s[..Seite.Schnitt(s, 119 - endung.Length)] + endung;
        // Hinter diesen Namen stecken in Windows Geräte, auch mit einer Endung dahinter.
        var stamm = s.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stamm is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" || stamm.Length == 4 && (stamm.StartsWith("COM", StringComparison.Ordinal) || stamm.StartsWith("LPT", StringComparison.Ordinal))) s = "datei " + s;
        return s == "" ? "datei" : s;
    }

    /// <summary>Der Name, unter dem ein Dokument gespeichert wird. Programme, Installationspakete und Archive werden abgelehnt. Es zählt der Inhalt: Ein Skript
    /// ist nur Text und bekommt die Endung `.txt`, damit es sich nicht starten lässt. Das gilt auch für HTML und XML: Im Browser geöffnet liefen darin Skripte.</summary>
    public static string DokumentName(string vorschlag, ReadOnlySpan<byte> inhalt)
    {
        string sauber = Name(vorschlag), endung = Path.GetExtension(sauber).TrimStart('.').ToLowerInvariant();
        (string[] erlaubt, string? ersatz) = Datei.Erkenne(inhalt) switch
        {
            Art.Pdf => (new[] { "pdf" }, "pdf"),
            Art.Rtf => (new[] { "rtf" }, "rtf"),
            Art.Text => (new[] { "txt", "md", "csv", "tsv", "json" }, "txt"),
            Art.Bild => (new[] { "png", "jpg", "jpeg", "gif", "tif", "tiff", "webp", "heic", "avif" }, "png"),
            // Dieselben Anfänge haben auch Archive und Installationspakete.
            Art.Office => (new[] { "docx", "xlsx", "pptx" }, null),
            Art.AltesOffice => (new[] { "doc", "xls", "ppt" }, (string?)null),
            _ => (Array.Empty<string>(), null),
        };
        if (erlaubt.Contains(endung)) return sauber;
        if (ersatz is null) throw new LeseFehler(Grund.Datei, T("Gespeichert werden nur Dokumente (PDF, Office, Text, Bilder), keine Programme und Archive.", "Only documents (PDF, Office, text, images) are saved, no programs or archives."));
        return $"{sauber}.{ersatz}";
    }

    public static void Platz(long bytes, string ordner)
    {
        if (Directory.Exists(ordner) && new DirectoryInfo(ordner).EnumerateFiles().Sum(d => d.Length) + bytes > Hoechstens)
            throw new LeseFehler(Grund.Datei, T("Der Ordner „EVEL Web“ ist voll (höchstens 1 GB). Erst müssen dort alte Dateien weg.", "The folder “EVEL Web” is full (1 GB at most). Remove old files there first."));
    }

    /// <summary>Überschreibt nie, setzt das Warnzeichen „aus dem Internet geladen“ und öffnet die Datei nicht.</summary>
    public static string Sichern(byte[] daten, string vorschlag, Uri quelle, string ordner)
    {
        // Eine Verknüpfung könnte die Dateien an einen fremden Ort lenken.
        if (new DirectoryInfo(ordner) is { Exists: true, LinkTarget: not null }) throw new LeseFehler(Grund.Datei, T("Der Ordner „EVEL Web“ ist nur eine Verknüpfung.", "The folder “EVEL Web” is only a link."));
        Directory.CreateDirectory(ordner);
        Platz(daten.Length, ordner);
        var voll = Name(vorschlag);
        string endung = Path.GetExtension(voll), stamm = voll[..^endung.Length];
        for (var i = 1; i <= 10_000; i++)
        {
            // Platz für die Nummer lassen, sonst fällt sie bei langen Namen dem Kürzen zum Opfer.
            var ziel = Path.Combine(ordner, i == 1 ? voll : $"{stamm[..Seite.Schnitt(stamm, Math.Max(1, 109 - endung.Length))]} {i}{endung}");
            // Zeigt eine Verknüpfung ins Leere, legte CreateNew die Datei an deren Ziel an.
            if (new FileInfo(ziel).LinkTarget is not null) continue;
            FileStream datei;
            // CreateNew überschreibt keine vorhandene Datei.
            try { datei = new FileStream(ziel, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite); }
            catch (IOException) when (Path.Exists(ziel)) { continue; }
            try
            {
                using (datei)
                {
                    File.WriteAllText(ziel + ":Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={QuellText(quelle)}\r\n");
                    datei.Write(daten);
                }
                return ziel;
            }
            catch { File.Delete(ziel); throw; }
        }
        throw new IOException();
    }

    /// <summary>Quelle ohne Benutzer, Passwort, Suchteil und Anker.</summary>
    public static string QuellText(Uri quelle) => $"{quelle.Scheme}://{quelle.Authority}{quelle.AbsolutePath}";

    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid ordner, uint flags, nint nutzer, out nint pfad);
}
