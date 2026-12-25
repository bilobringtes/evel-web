using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EvelWeb;

/// <summary>Nur im Prüfprogramm: Welche Programme halten eine Datei fest? Fragt den „Restart Manager“ von Windows.</summary>
static class Halter
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Info
    {
        public int Nummer; public long Start;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Dienst;
        public int Art; public uint Zustand, Sitzung; [MarshalAs(UnmanagedType.Bool)] public bool Neustart;
    }
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint sitzung, int flags, char[] schluessel);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint sitzung, uint n, string[] dateien, uint a, nint b, uint c, nint d);
    [DllImport("rstrtmgr.dll")] static extern int RmGetList(uint sitzung, out uint braucht, ref uint n, [In, Out] Info[] liste, out uint gruende);
    [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint sitzung);

    public static string Von(string datei)
    {
        if (RmStartSession(out var s, 0, new char[33]) != 0) return "unbekannt";
        try
        {
            var liste = new Info[20]; var n = 20u;
            var r = RmRegisterResources(s, 1, [datei], 0, 0, 0, 0);
            if (r == 0) r = RmGetList(s, out _, ref n, liste, out _);
            return r != 0 ? $"unbekannt ({r})" : n == 0 ? "niemand" : string.Join(", ", liste.Take((int)n).Select(i => $"{i.Name} {i.Nummer} seit {DateTime.FromFileTime(i.Start):HH:mm:ss}"));
        }
        finally { RmEndSession(s); }
    }

    public static string Browser() => string.Join(", ", Process.GetProcessesByName("msedgewebview2").Select(p => { try { return $"{p.Id} seit {p.StartTime:HH:mm:ss}{(p.HasExited ? " beendet" : "")}"; } catch (Exception e) { return $"{p.Id} {e.GetType().Name}"; } }));
}
