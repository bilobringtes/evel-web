using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace EvelWeb;

/// <summary>Welche Adressen öffentlich sind. Dieselben Regeln wie auf dem Mac (WebAddress in WebPageReader.swift).</summary>
static class Adressen
{
    /// <summary>Alle Adressen des Namens, wenn ALLE öffentlich sind. Leer: eigenes Netz. Null: Den Namen gibt es nicht.</summary>
    public static async Task<IPAddress[]?> Oeffentliche(string name)
    {
        IPAddress[] alle;
        try { alle = await Dns.GetHostAddressesAsync(name.Trim('[', ']')); }
        catch (SocketException) { return null; }
        catch (ArgumentException) { return null; }
        if (alle.Length == 0) return null;
        var eigene = EigeneNetze();
        return alle.All(a => IstOeffentlich(a) && !(a.AddressFamily == AddressFamily.InterNetworkV6 && eigene.Contains(Netz(a)))) ? alle : [];
    }

    /// <summary>Unbekanntes gilt als nicht öffentlich.</summary>
    public static bool IstOeffentlich(IPAddress adresse) => IstOeffentlich(adresse.GetAddressBytes());

    static bool IstOeffentlich(byte[] b)
    {
        if (b.Length == 4)
            return (b[0], b[1], b[2]) switch
            {
                (0 or 10 or 127, _, _) or (169, 254, _) or (192, 168, _) or (192, 0, 0) or (192, 0, 2) or (198, 51, 100) or (203, 0, 113) => false,
                (100, >= 64 and <= 127, _) or (172, >= 16 and <= 31, _) or (198, 18 or 19, _) or ( >= 224, _, _) => false,
                _ => true,
            };
        if (b.Length != 16) return false;
        // Eingebettete IPv4-Adressen: ::ffff:a.b.c.d und 64:ff9b::a.b.c.d
        if (b[..10].All(x => x == 0) && b[10] == 0xff && b[11] == 0xff) return IstOeffentlich(b[12..]);
        if (b[..4].SequenceEqual(new byte[] { 0, 0x64, 0xff, 0x9b }) && b[4..12].All(x => x == 0)) return IstOeffentlich(b[12..]);
        // Öffentlich ist nur 2000::/3, ohne Teredo, 6to4 und Beispieladressen.
        if ((b[0] & 0xe0) != 0x20) return false;
        return !b[..4].SequenceEqual(new byte[] { 0x20, 1, 0, 0 }) && !b[..2].SequenceEqual(new byte[] { 0x20, 2 }) && !b[..4].SequenceEqual(new byte[] { 0x20, 1, 0x0d, 0xb8 });
    }

    static string Netz(IPAddress a) => Convert.ToHexString(a.GetAddressBytes()[..8]);

    /// <summary>Geräte im Heimnetz haben oft auch eine weltweit gültige IPv6-Adresse. Sie beginnt wie die eigene.</summary>
    static HashSet<string> EigeneNetze() => NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Where(u => u.Address.AddressFamily == AddressFamily.InterNetworkV6).Select(u => Netz(u.Address)).ToHashSet();
}
