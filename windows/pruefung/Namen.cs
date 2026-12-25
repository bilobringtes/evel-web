using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace EvelWeb;

/// <summary>Nur im Prüfprogramm: erfundene Namen für den Angriffsserver, zum Beispiel
/// EVEL_NAMEN="gut.angriff.test=93.184.215.99;wechsel.angriff.test=93.184.215.98/127.0.0.1". Ein Schrägstrich trennt die Antworten auf die erste, zweite, … Frage.</summary>
static partial class Adressen
{
    static readonly Dictionary<string, string[]> erfunden = (Environment.GetEnvironmentVariable("EVEL_NAMEN") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(z => z.Split('=')).ToDictionary(z => z[0], z => z[1].Split('/'));
    static readonly ConcurrentDictionary<string, int> gefragt = new();

    static Task<IPAddress[]> Nachschlagen(string name)
    {
        // Jeder Fall nimmt einen eigenen Vornamen, damit die Zählung bei eins beginnt.
        var treffer = erfunden.FirstOrDefault(e => name == e.Key || name.EndsWith("." + e.Key, StringComparison.Ordinal)).Value;
        if (treffer is null) return Dns.GetHostAddressesAsync(name);
        var zahl = gefragt.AddOrUpdate(name, 1, (_, n) => n + 1);
        return Task.FromResult(treffer[Math.Min(zahl, treffer.Length) - 1].Split(',').Select(IPAddress.Parse).ToArray());
    }

    /// <summary>Hinter 93.184.215.99 steht der Angriffsserver auf diesem PC. 93.184.215.98 ist öffentlich, aber niemand antwortet.</summary>
    public static IPAddress[] Wohin(IPAddress[] adressen) => [.. adressen.Select(a => a.ToString() switch
    {
        "93.184.215.99" => IPAddress.Loopback,
        "93.184.215.98" => throw new SocketException((int)SocketError.ConnectionRefused),
        _ => a,
    })];
}
