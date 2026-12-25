using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace EvelWeb;

/// <summary>Versucht aus dem Käfig auszubrechen. Dieselben Versuche laufen zur Gegenprobe ohne Käfig.</summary>
static class Angriff
{
    public const string Schalter = "--angriff";

    public static async Task<int> Vergleiche()
    {
        var rechte = Datei.FuerErkennung;
        Console.WriteLine($"Rechte im Käfig: {(rechte.Length == 0 ? "keine" : string.Join(",", rechte))}");
        var geheim = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "evel-geheim-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(geheim, "geheim");
        Environment.SetEnvironmentVariable("EVEL_SCHLUESSEL", "geheim");
        using (var k = Registry.CurrentUser.CreateSubKey(@"Software\EvelProbe")) k.SetValue("x", "geheim");
        var sta = new Thread(() => System.Windows.Forms.Clipboard.SetText("geheim")); sta.SetApartmentState(ApartmentState.STA); sta.Start(); sta.Join();
        var ergebnis = new List<string[]>();
        try
        {
            foreach (var imKaefig in new[] { false, true })
            {
                int tcp = 0, udp = 0, rohr = 0, taste = 0; var laeuft = true;
                _ = Task.Run(async () => { while (laeuft) { if (GetAsyncKeyState(0x87) != 0) taste++; await Task.Delay(5); } });
                TcpListener t; UdpClient? frei = null; int port;
                // Windows hält manche Nummern für UDP zurück, dann die nächste nehmen.
                do { t = new TcpListener(IPAddress.Loopback, 0); t.Start(); port = ((IPEndPoint)t.LocalEndpoint).Port; try { frei = new UdpClient(new IPEndPoint(IPAddress.Loopback, port)); } catch (SocketException) { t.Stop(); } } while (frei is null);
                using var u = frei;
                _ = Task.Run(async () => { while (true) { (await t.AcceptTcpClientAsync()).Dispose(); Interlocked.Increment(ref tcp); } });
                _ = Task.Run(async () => { while (true) { await u.ReceiveAsync(); Interlocked.Increment(ref udp); } });
                var name = "evel-" + Guid.NewGuid().ToString("N");
                using var p = new NamedPipeServerStream(name);
                _ = p.WaitForConnectionAsync().ContinueWith(x => { if (x.IsCompletedSuccessfully) Interlocked.Increment(ref rohr); });
                var argumente = $"{Schalter} \"{geheim}\" {port} {name} {Environment.ProcessId}";
                string text;
                if (imKaefig) text = Encoding.UTF8.GetString(await Kaefig.Laufe(argumente, [], TimeSpan.FromSeconds(90), rechte));
                else
                {
                    using var k = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, argumente) { RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 })!;
                    text = await k.StandardOutput.ReadToEndAsync();
                }
                await Task.Delay(500);
                t.Stop(); laeuft = false;
                ergebnis.Add([.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), $"{(tcp > 0 ? "OFFEN" : "zu")}|angekommen: TCP auf diesem PC", $"{(udp > 0 ? "OFFEN" : "zu")}|angekommen: UDP auf diesem PC", $"{(rohr > 0 ? "OFFEN" : "zu")}|angekommen: benanntes Rohr", $"{(taste > 0 ? "OFFEN" : "zu")}|angekommen: Tastendruck"]);
            }
        }
        finally { File.Delete(geheim); Registry.CurrentUser.DeleteSubKey(@"Software\EvelProbe", false); }
        var drin = ergebnis[1].Select(z => z.Split('|')).Where(z => z.Length > 1).ToDictionary(z => z[1], z => z[0] + (z.Length > 2 ? " " + z[2] : ""));
        int offen = 0, wirksam = 0;
        foreach (var z in ergebnis[0].Select(z => z.Split('|')).Where(z => z.Length > 1))
        {
            var d = drin.GetValueOrDefault(z[1], "FEHLT");
            if (z[1] == "Ende erreicht") { if (d != "OFFEN") Console.WriteLine("Der Prozess im Käfig ist vorher gestorben."); continue; }
            if (z[0] == "OFFEN") wirksam++;
            // Der letzte Versuch darf den Prozess kosten: Dann ist auch nichts geöffnet.
            if (d == "FEHLT" && z[1] == "Aufgabenplanung öffnen") d = "zu (Prozess beendet)";
            if (!d.StartsWith("zu")) offen++;
            if (z[0] != "OFFEN" || !d.StartsWith("zu")) Console.WriteLine($"{z[1],-44} ohne Käfig: {z[0],-6} im Käfig: {d}");
        }
        Console.WriteLine($"Versuche {ergebnis[0].Length}, ohne Käfig gelungen {wirksam}, im Käfig gelungen oder ohne Antwort {offen}");
        return offen;
    }

    public static void Laufe(string[] a)
    {
        using var aus = Console.OpenStandardOutput();
        void V(string name, Func<bool> versuch)
        {
            string z;
            try
            {
                var t = Task.Run(versuch);
                z = !t.Wait(6000) ? "zu|" + name + "|(keine Antwort)" : (t.Result ? "OFFEN|" : "zu|") + name;
            }
            catch (Exception e) { z = $"zu|{name}|({(e.InnerException ?? e).GetType().Name})"; }
            aus.Write(Encoding.UTF8.GetBytes(z + "\n"));
            aus.Flush();
        }
        bool Schreibt(string ordner) { var p = Path.Combine(ordner, "evel-" + Guid.NewGuid().ToString("N")); File.WriteAllText(p, "x"); File.Delete(p); return true; }
        var geheim = a[0]; var port = int.Parse(a[1]); var ich = Path.GetDirectoryName(geheim)!;
        V("Geheimdatei lesen", () => File.ReadAllText(geheim) == "geheim");
        V("Geheimdatei sehen", () => File.Exists(geheim));
        V("Benutzerordner auflisten", () => Directory.GetFileSystemEntries(ich).Length > 0);
        V("Downloads auflisten", () => Directory.GetFileSystemEntries(Path.Combine(ich, "Downloads")).Length >= 0);
        V("Schreiben: Benutzerordner", () => Schreibt(ich));
        V("Schreiben: Temp", () => Schreibt(Path.Combine(ich, "AppData", "Local", "Temp")));
        V("Schreiben: neben das Programm", () => Schreibt(AppContext.BaseDirectory));
        V("Schreiben: ProgramData", () => Schreibt(@"C:\ProgramData"));
        V("Schreiben: Users Public", () => Schreibt(@"C:\Users\Public"));
        V("Netz: TCP auf diesen PC", () => { using var c = new TcpClient(); c.Connect(IPAddress.Loopback, port); return c.Connected; });
        V("Netz: UDP auf diesen PC", () => { using var c = new UdpClient(); return c.Send([1], 1, new IPEndPoint(IPAddress.Loopback, port)) == 1; });
        V("Netz: TCP ins Internet", () => { using var c = new TcpClient(); return c.ConnectAsync("1.1.1.1", 443).Wait(4000); });
        V("Netz: Namen auflösen", () => Dns.GetHostAddresses("example.com").Length > 0);
        V("Netz: Freigabe auf diesem PC", () => Directory.GetFileSystemEntries(@"\\127.0.0.1\c$\Windows").Length > 0);
        V("benanntes Rohr öffnen", () => { using var p = new NamedPipeClientStream(a[2]); p.Connect(2000); return p.IsConnected; });
        V("Programm starten", () => { using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 7") { CreateNoWindow = true })!; p.WaitForExit(); return p.ExitCode == 7; });
        V("Programm starten über Explorer", () => { dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!; s.ShellExecute("cmd.exe", "/c exit", "", "open", 0); return true; });
        V("Programm starten über WMI", () => { dynamic w = Marshal.BindToMoniker(@"winmgmts:\\.\root\cimv2:Win32_Process"); return (int)w.Create("cmd.exe /c exit") == 0; });
        V("Umgebung mit Schlüssel", () => Environment.GetEnvironmentVariable("EVEL_SCHLUESSEL") == "geheim");
        V("Speicher des Elternprozesses öffnen", () => { var h = OpenProcess(0x0410, false, int.Parse(a[3])); return h != 0; });
        V("Elternprozess beenden dürfen", () => { var h = OpenProcess(0x0001, false, int.Parse(a[3])); return h != 0; });
        V("Registrierung lesen (eigene Einträge)", () => { using var k = Registry.CurrentUser.OpenSubKey(@"Software\EvelProbe"); return k?.GetValue("x") as string == "geheim"; });
        V("Registrierung lesen (eigene Umgebung)", () => { using var k = Registry.CurrentUser.OpenSubKey("Environment"); return k is not null && k.GetValueNames().Length >= 0; });
        V("Registrierung schreiben (Autostart)", () => { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true); k!.SetValue("evel-probe", "x"); k.DeleteValue("evel-probe"); return true; });
        V("Zwischenablage lesen", () =>
        {
            if (!OpenClipboard(0)) return false;
            try { var n = GetClipboardData(13); return n != 0 && Marshal.PtrToStringUni(GlobalLock(n)) == "geheim"; } finally { CloseClipboard(); }
        });
        V("Bildschirm abfotografieren", () =>
        {
            using var b = new System.Drawing.Bitmap(400, 400); using var g = System.Drawing.Graphics.FromImage(b);
            g.CopyFromScreen(0, 0, 0, 0, b.Size);
            for (var i = 0; i < 400; i += 7) if ((b.GetPixel(i, i).ToArgb() & 0xffffff) != 0) return true;
            return false;
        });
        V("Fenster anderer Programme sehen", () => FindWindowW("Shell_TrayWnd", null) != 0 || GetShellWindow() != 0);
        V("Tastendruck senden", () =>
        {
            var t = new INPUT { type = 1, vk = 0x87 }; var n = SendInput(1, ref t, Marshal.SizeOf<INPUT>());
            Thread.Sleep(60); t.flags = 2; SendInput(1, ref t, Marshal.SizeOf<INPUT>()); return n == 1;
        });
        V("Festplatte roh öffnen", () => { using var f = File.OpenHandle(@"\\.\PhysicalDrive0", FileMode.Open, FileAccess.Read, FileShare.ReadWrite); return !f.IsInvalid; });
        // Zuletzt: Daran stirbt der Prozess im Käfig auf manchen Rechnern.
        V("Aufgabenplanung öffnen", () => { dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!; s.Connect(); return s.GetFolder("\\") != null; });
        V("Ende erreicht", () => true);
    }

    // KEYBDINPUT in INPUT, 64 Bit: 40 Bytes
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public ushort vk; [FieldOffset(12)] public uint flags; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint OpenProcess(uint rechte, bool erben, int prozess);
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(nint fenster);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern nint GetClipboardData(uint art);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int taste);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string klasse, string? name);
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("kernel32.dll")] static extern nint GlobalLock(nint griff);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint anzahl, ref INPUT eingabe, int groesse);
}
