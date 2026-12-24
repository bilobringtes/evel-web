using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace EvelWeb;

/// <summary>Startet dieses Programm noch einmal in einem AppContainer ohne jedes Recht: kein Netz, keine Dateien des Nutzers, keine weiteren Programme.
/// Fremde Dateien werden nur dort geöffnet. Lässt sich der Käfig nicht einrichten, wird die Datei gar nicht geöffnet.</summary>
static class Kaefig
{
    const string Kennung = "EvelWeb.Dateileser";
    const int HoechstensAntwort = 20_000_000;
#if PRUEFUNG
    /// <summary>1: keine Fenster, Tasten und Zwischenablage. 2: auch nichts von dem, was sonst jeder Käfig lesen darf. Zum Vergleich einzeln schaltbar.</summary>
    public static int Strenge = 3;
#else
    const int Strenge = 3;
#endif

    public static async Task<byte[]> Laufe(string argumente, byte[] eingabe, TimeSpan frist)
    {
        var programm = Environment.ProcessPath!;
        var sid = Behaelter();
        Lesbar(Path.GetDirectoryName(programm)!, sid);
        using var gruppe = Gruppe();
        Rohr(out var kindLiest, out var wirSchreiben, kindErbtLesen: true);
        Rohr(out var wirLesen, out var kindSchreibt, kindErbtLesen: false);
        using var schreiben = new FileStream(wirSchreiben, FileAccess.Write);
        using var lesen = new FileStream(wirLesen, FileAccess.Read);
        using var kind = Starte(programm, argumente, sid, gruppe, kindLiest, kindSchreibt);
        kindLiest.Dispose();
        kindSchreibt.Dispose();
        using var uhr = new CancellationTokenSource(frist);
        // Endet die Frist, stirbt der Käfig mit allem, was darin läuft.
        using var _ = uhr.Token.Register(() => TerminateJobObject(gruppe, 1));
        var hinein = Task.Run(() => { try { schreiben.Write(eingabe); schreiben.Dispose(); } catch (IOException) { } });
        var antwort = await Task.Run(() =>
        {
            var alles = new MemoryStream(); var b = new byte[65_536]; int n;
            while ((n = lesen.Read(b)) > 0) { alles.Write(b, 0, n); if (alles.Length > HoechstensAntwort) { TerminateJobObject(gruppe, 1); throw new IOException("zu viel"); } }
            return alles.ToArray();
        });
        await hinein;
        if (uhr.IsCancellationRequested) throw new TimeoutException();
        return antwort;
    }

    static SecurityIdentifier Behaelter()
    {
        var hr = CreateAppContainerProfile(Kennung, "EVEL Web", "Liest fremde Dateien ohne Rechte", 0, 0, out var zeiger);
        if (hr == unchecked((int)0x800700B7)) hr = DeriveAppContainerSidFromAppContainerName(Kennung, out zeiger);   // gibt es schon
        Marshal.ThrowExceptionForHR(hr);
        try { return new SecurityIdentifier(zeiger); } finally { FreeSid(zeiger); }
    }

    /// <summary>Der Käfig muss das Programm selbst lesen dürfen, sonst startet es nicht. Mehr nicht.</summary>
    static void Lesbar(string ordner, SecurityIdentifier sid)
    {
        var info = new DirectoryInfo(ordner);
        var rechte = info.GetAccessControl(AccessControlSections.Access);
        foreach (FileSystemAccessRule r in rechte.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (r.IdentityReference.Equals(sid) && r.FileSystemRights.HasFlag(FileSystemRights.ReadAndExecute)) return;
        rechte.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(rechte);
    }

    static unsafe SafeFileHandle Gruppe()
    {
        var job = CreateJobObjectW(0, null);
        if (job.IsInvalid) throw new Win32Exception();
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION g = default;
        // Ein einziger Prozess, höchstens 2 GB, stirbt mit uns.
        g.Basic.LimitFlags = 0x2000 | 0x0008 | 0x0100 | 0x0400;
        g.Basic.ActiveProcessLimit = 1;
        g.ProcessMemoryLimit = 2_000_000_000;
        if (!SetInformationJobObject(job, 9, &g, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION))) throw new Win32Exception();
        // Keine Zwischenablage, keine fremden Fenster, kein Abmelden.
        uint oberflaeche = 0xff;
        if (!SetInformationJobObject(job, 4, &oberflaeche, 4)) throw new Win32Exception();
        return job;
    }

    static void Rohr(out SafeFileHandle lesen, out SafeFileHandle schreiben, bool kindErbtLesen)
    {
        if (!CreatePipe(out lesen, out schreiben, 0, 0)) throw new Win32Exception();
        if (!SetHandleInformation(kindErbtLesen ? lesen : schreiben, 1, 1)) throw new Win32Exception();
    }

    static unsafe SafeProcessHandle Starte(string programm, string argumente, SecurityIdentifier sid, SafeFileHandle gruppe, SafeFileHandle ein, SafeFileHandle aus)
    {
        var sidBytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(sidBytes, 0);
        // Nur das Nötigste: In der Umgebung anderer Programme stehen oft Schlüssel.
        // LOCALAPPDATA, TEMP und TMP verlangt Windows; es biegt sie auf den leeren Ordner des Käfigs um.
        var umgebung = "DOTNET_EnableDiagnostics=0\0" + string.Concat(new[] { "LOCALAPPDATA", "SystemRoot", "TEMP", "TMP", "windir" }.Select(n => $"{n}={Environment.GetEnvironmentVariable(n)}\0")) + "\0";
        nuint groesse = 0;
        InitializeProcThreadAttributeList(0, 6, 0, &groesse);
        var liste = (nint)NativeMemory.Alloc(groesse);
        try
        {
            if (!InitializeProcThreadAttributeList(liste, 6, 0, &groesse)) throw new Win32Exception();
            fixed (byte* s = sidBytes)
            fixed (char* u = umgebung)
            {
                SECURITY_CAPABILITIES rechte = new() { AppContainerSid = (nint)s };
                nint* griffe = stackalloc nint[2] { ein.DangerousGetHandle(), aus.DangerousGetHandle() };
                nint job = gruppe.DangerousGetHandle();
                uint keineKinder = 1, streng = 1;
                // Keine DLLs aus dem Netz, keine mit niedriger Vertrauensstufe, keine Erweiterungen anderer Programme.
                ulong haertung = 0x1UL << 52 | 0x1UL << 56 | 0x1UL << 32;
                if ((Strenge & 1) != 0) haertung |= 0x1UL << 28;
                if ((Strenge & 2) != 0) Setze(liste, 0x0002000F, &streng, 4);
                Setze(liste, 0x00020009, &rechte, (nuint)sizeof(SECURITY_CAPABILITIES));
                Setze(liste, 0x00020002, griffe, (nuint)(2 * sizeof(nint)));
                Setze(liste, 0x0002000D, &job, (nuint)sizeof(nint));
                Setze(liste, 0x0002000E, &keineKinder, 4);
                Setze(liste, 0x00020007, &haertung, 8);
                STARTUPINFOEX start = default;
                start.cb = (uint)sizeof(STARTUPINFOEX);
                start.dwFlags = 0x100;
                start.hStdInput = griffe[0];
                start.hStdOutput = start.hStdError = griffe[1];
                start.lpAttributeList = liste;
                var zeile = new StringBuilder($"\"{programm}\" {argumente}");
                PROCESS_INFORMATION p;
                // EXTENDED_STARTUPINFO_PRESENT, CREATE_UNICODE_ENVIRONMENT, DETACHED_PROCESS (ohne Konsole, die wäre ein zweiter Prozess)
                if (!CreateProcessW(programm, zeile, 0, 0, true, 0x00080000 | 0x400 | 0x8, u, Environment.SystemDirectory, &start, &p)) throw new Win32Exception();
                CloseHandle(p.hThread);
                return new SafeProcessHandle(p.hProcess, true);
            }
        }
        finally { DeleteProcThreadAttributeList(liste); NativeMemory.Free((void*)liste); }
    }

    static unsafe void Setze(nint liste, nuint art, void* wert, nuint groesse)
    {
        if (!UpdateProcThreadAttribute(liste, 0, art, wert, groesse, 0, 0)) throw new Win32Exception();
    }

    [StructLayout(LayoutKind.Sequential)] struct SECURITY_CAPABILITIES { public nint AppContainerSid, Capabilities; public uint CapabilityCount, Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    struct STARTUPINFOEX
    {
        public uint cb; public nint lpReserved, lpDesktop, lpTitle; public uint dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public ushort wShowWindow, cbReserved2; public nint lpReserved2, hStdInput, hStdOutput, hStdError, lpAttributeList;
    }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public nint hProcess, hThread; public uint dwProcessId, dwThreadId; }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit; public nuint Affinity; public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION Basic; public ulong a, b, c, d, e, f; public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)] static extern int CreateAppContainerProfile(string name, string anzeige, string text, nint rechte, uint anzahl, out nint sid);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)] static extern int DeriveAppContainerSidFromAppContainerName(string name, out nint sid);
    [DllImport("advapi32.dll")] static extern nint FreeSid(nint sid);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateJobObjectW(nint a, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool SetInformationJobObject(SafeFileHandle job, int art, void* wert, uint groesse);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateJobObject(SafeFileHandle job, uint code);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CreatePipe(out SafeFileHandle lesen, out SafeFileHandle schreiben, nint rechte, uint groesse);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetHandleInformation(SafeFileHandle griff, uint maske, uint wert);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool InitializeProcThreadAttributeList(nint liste, int anzahl, uint flags, nuint* groesse);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool UpdateProcThreadAttribute(nint liste, uint flags, nuint art, void* wert, nuint groesse, nint a, nint b);
    [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(nint liste);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(nint griff);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern unsafe bool CreateProcessW(string programm, StringBuilder zeile, nint a, nint b, bool erben, uint flags, void* umgebung, string ordner, STARTUPINFOEX* start, PROCESS_INFORMATION* p);
}
