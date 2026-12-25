using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace EvelWeb;

/// <summary>Eigener Proxy, nur auf 127.0.0.1 erreichbar: löst jeden Namen selbst auf und verbindet sich genau mit einer geprüften Adresse. So kann
/// ein Name nach der Prüfung nicht mehr ins Heimnetz wechseln. Er reicht nur verschlüsselte Bytes durch und liest nicht mit.</summary>
sealed class OeffentlicherProxy
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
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
            // Andere Programme auf diesem PC dürfen den Proxy nicht mitbenutzen.
            if (!StammtVon(Absender(((IPEndPoint)client.Client.RemoteEndPoint!).Port), Environment.ProcessId)) return;
            var teile = (await Kopf(von, frist.Token)).Split("\r\n")[0].Split(' ');
            var doppelpunkt = teile.Length == 3 ? teile[1].LastIndexOf(':') : -1;
            // Nur verschlüsselte Verbindungen: Unverschlüsselte Seiten kommen als GET an, unverschlüsselte WebSockets über Port 80.
            if (teile[0] != "CONNECT" || doppelpunkt < 1 || !ushort.TryParse(teile[1][(doppelpunkt + 1)..], out var port) || port is 0 or 80)
            {
                await Antwort(von, "403 Forbidden");
                return;
            }
            if (Adressen.IstSpaeher(teile[1][..doppelpunkt])) { await Antwort(von, "403 Forbidden"); return; }
            var adressen = await Adressen.Oeffentliche(teile[1][..doppelpunkt]);
            if (adressen is not { Length: > 0 }) { await Antwort(von, adressen is null ? "502 Bad Gateway" : "403 Forbidden"); return; }
            using var ziel = new TcpClient();
            try { await ziel.ConnectAsync(Adressen.Wohin(adressen), port, frist.Token); }
            catch (Exception e) when (e is SocketException or OperationCanceledException) { await Antwort(von, "504 Gateway Timeout"); return; }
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

    static async Task Antwort(NetworkStream s, string status) =>
        await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));

    /// <summary>Die Nummer des Programms am anderen Ende der Verbindung, 0 wenn unbekannt.</summary>
    unsafe int Absender(int vonPort)
    {
        for (var groesse = 65_536u; groesse <= 16_777_216; groesse *= 4)
        {
            var platz = new byte[groesse]; var g = groesse;
            fixed (byte* p = platz)
            {
                // Zeilen zu je sechs Zahlen: Zustand, eigene Adresse, eigener Port, fremde Adresse, fremder Port, Programm. Ports in Netzreihenfolge.
                var r = GetExtendedTcpTable(p, &g, false, 2, 4, 0);
                if (r == 122) continue;
                if (r != 0) return 0;
                var z = (uint*)p; var n = z[0];
                for (var i = 0u; i < n; i++)
                {
                    var e = z + 1 + 6 * i;
                    if (Port(e[2]) == vonPort && Port(e[4]) == this.Port) return (int)e[5];
                }
                return 0;
            }
        }
        return 0;
        static int Port(uint x) => (int)((x & 0xff) << 8 | (x >> 8 & 0xff));
    }

    /// <summary>Ob das Programm dieses selbst ist oder von ihm gestartet wurde. Der Browser-Kern besteht aus mehreren Programmen.</summary>
    public static bool StammtVon(int programm, int vorfahr)
    {
        var eltern = new Dictionary<int, int>();
        var bild = CreateToolhelp32Snapshot(2, 0);
        if (bild == -1) return false;
        var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
        for (var da = Process32FirstW(bild, ref e); da; da = Process32NextW(bild, ref e)) eltern[(int)e.th32ProcessID] = (int)e.th32ParentProcessID;
        CloseHandle(bild);
        for (var tiefe = 0; tiefe < 8 && programm != 0; tiefe++)
        {
            if (programm == vorfahr) return true;
            programm = eltern.GetValueOrDefault(programm);
        }
        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID; public nuint th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }
    [DllImport("iphlpapi.dll")] static extern unsafe uint GetExtendedTcpTable(void* tabelle, uint* groesse, bool sortiert, uint familie, int art, uint null0);
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint CreateToolhelp32Snapshot(uint art, uint prozess);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(nint bild, ref PROCESSENTRY32W e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(nint bild, ref PROCESSENTRY32W e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint griff);
}
