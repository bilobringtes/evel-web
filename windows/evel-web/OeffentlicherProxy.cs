using System.Net;
using System.Net.Sockets;
using System.Text;

namespace EvelWeb;

/// <summary>Eigener Proxy, nur auf 127.0.0.1 erreichbar: löst jeden Namen selbst auf und verbindet sich genau mit einer geprüften Adresse. So kann
/// ein Name nach der Prüfung nicht mehr ins Heimnetz wechseln. Er reicht nur verschlüsselte Bytes durch und liest nicht mit.</summary>
sealed class OeffentlicherProxy
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    /// <summary>Beides ist bei jedem Start neu. Am Bereich erkennt der Browser, dass wirklich dieser Proxy nach dem Kennwort fragt.</summary>
    public readonly string Bereich = Guid.NewGuid().ToString("N"), Kennwort = Guid.NewGuid().ToString("N");
    public const string Name = "evel-web";
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public OeffentlicherProxy()
    {
        listener.Start();
        _ = Task.Run(async () => { while (true) { var c = await listener.AcceptTcpClientAsync(); _ = Task.Run(() => Bediene(c)); } });
    }

    async Task Bediene(TcpClient client)
    {
        using (client)
        try
        {
            var von = client.GetStream();
            using var frist = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var kopf = await Kopf(von, frist.Token);
            var zeilen = kopf.Split("\r\n");
            var teile = zeilen[0].Split(' ');
            var erwartet = "Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Name}:{Kennwort}"));
            if (!zeilen.Any(z => string.Equals(z, erwartet, StringComparison.Ordinal)))
            {
                await Antwort(von, "407 Proxy Authentication Required", $"Proxy-Authenticate: Basic realm=\"{Bereich}\"\r\n");
                return;
            }
            var doppelpunkt = teile.Length == 3 ? teile[1].LastIndexOf(':') : -1;
            // Nur verschlüsselte Verbindungen: Unverschlüsselte Seiten kommen als GET an, unverschlüsselte WebSockets über Port 80.
            if (teile[0] != "CONNECT" || doppelpunkt < 1 || !ushort.TryParse(teile[1][(doppelpunkt + 1)..], out var port) || port is 0 or 80)
            {
                await Antwort(von, "403 Forbidden");
                return;
            }
            var adressen = await Adressen.Oeffentliche(teile[1][..doppelpunkt]);
            if (adressen is not { Length: > 0 }) { await Antwort(von, adressen is null ? "502 Bad Gateway" : "403 Forbidden"); return; }
            using var ziel = new TcpClient();
            await ziel.ConnectAsync(adressen, port, frist.Token);
            var nach = ziel.GetStream();
            await von.WriteAsync("HTTP/1.1 200 OK\r\n\r\n"u8.ToArray());
            await Task.WhenAny(von.CopyToAsync(nach), nach.CopyToAsync(von));
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    static async Task<string> Kopf(NetworkStream s, CancellationToken frist)
    {
        // Byte für Byte, damit nichts verschluckt wird, was schon zur verschlüsselten Verbindung gehört.
        var b = new List<byte>(512); var eins = new byte[1];
        while (b.Count < 16_384)
        {
            if (await s.ReadAsync(eins, frist) == 0) throw new IOException();
            b.Add(eins[0]);
            if (b.Count >= 4 && b[^1] == 10 && b[^2] == 13 && b[^3] == 10 && b[^4] == 13) return Encoding.Latin1.GetString(b.ToArray());
        }
        throw new IOException();
    }

    static async Task Antwort(NetworkStream s, string status, string mehr = "") =>
        await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n{mehr}Content-Length: 0\r\nConnection: close\r\n\r\n"));
}
