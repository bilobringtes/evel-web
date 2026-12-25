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

    public static async Task<byte[]> Laufe(string argumente, byte[] eingabe, TimeSpan frist, string[]? rechte = null, long hoechstens = 20_000_000, CancellationToken ende = default)
    {
        var programm = Environment.ProcessPath!;
        var sid = Behaelter();
        Lesbar(Path.GetDirectoryName(programm)!, sid);
        using var gruppe = Gruppe();
        Rohr(out var kindLiest, out var wirSchreiben, kindErbtLesen: true);
        Rohr(out var wirLesen, out var kindSchreibt, kindErbtLesen: false);
        using var schreiben = new FileStream(wirSchreiben, FileAccess.Write);
        using var lesen = new FileStream(wirLesen, FileAccess.Read);
        using var kind = Starte(programm, argumente, sid, gruppe, kindLiest, kindSchreibt, rechte ?? []);
        kindLiest.Dispose();
        kindSchreibt.Dispose();
        using var uhr = CancellationTokenSource.CreateLinkedTokenSource(ende);
        uhr.CancelAfter(frist);
        // Endet die Frist, stirbt der Käfig mit allem, was darin läuft.
        using var _ = uhr.Token.Register(() => TerminateJobObject(gruppe, 1));
        using var fertig = new CancellationTokenSource();
        var wache = Bewache(kind, gruppe, fertig.Token);
        var hinein = Task.Run(() => { try { schreiben.Write(eingabe); schreiben.Dispose(); } catch (IOException) { } });
        var antwort = await Task.Run(() =>
        {
            var alles = new MemoryStream(); var b = new byte[65_536]; int n;
            while ((n = lesen.Read(b)) > 0) { alles.Write(b, 0, n); if (alles.Length > hoechstens) { TerminateJobObject(gruppe, 1); throw new IOException("zu viel"); } }
            return alles.ToArray();
        });
        await hinein;
        fertig.Cancel();
        await wache;
        ende.ThrowIfCancellationRequested();
        if (uhr.IsCancellationRequested) throw new TimeoutException();
        return antwort;
    }

    /// <summary>Nach einem harten Absturz wartet Windows auf seine Fehlermeldung, die der Käfig nicht zulässt, und das Lesen dauerte bis zur Frist.
    /// Ein ehrlicher Leser rechnet immer. Steht er zehn Sekunden still, ist er tot.</summary>
    static async Task Bewache(SafeProcessHandle kind, SafeFileHandle gruppe, CancellationToken fertig)
    {
        long vorher = -1; var steht = 0;
        while (steht < 20)
        {
            try { await Task.Delay(500, fertig); } catch (OperationCanceledException) { return; }
            if (!GetProcessTimes(kind, out _, out _, out var kern, out var nutzer)) return;
            steht = kern + nutzer == vorher ? steht + 1 : 0;
            vorher = kern + nutzer;
        }
        TerminateJobObject(gruppe, 1);
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessTimes(SafeProcessHandle prozess, out long anfang, out long ende, out long kern, out long nutzer);

    static SecurityIdentifier? behaelter;

    /// <summary>Meldet den Käfig einmal je Programmstart an. Gleichzeitige Anmeldungen stören sich in Windows, auch zwischen zwei Programmen, deshalb mehrere Versuche.</summary>
    static SecurityIdentifier Behaelter()
    {
        lock (schloss)
        {
            for (var versuch = 1; behaelter is null; versuch++)
            {
                var hr = CreateAppContainerProfile(Kennung, "EVEL Web", "Liest fremde Dateien ohne Rechte", 0, 0, out var zeiger);
                if (hr == unchecked((int)0x800700B7)) hr = DeriveAppContainerSidFromAppContainerName(Kennung, out zeiger);   // gibt es schon
                if (hr == 0) try { behaelter = new SecurityIdentifier(zeiger); } finally { FreeSid(zeiger); }
                else if (versuch == 20) Marshal.ThrowExceptionForHR(hr);
                else Thread.Sleep(50);
            }
            return behaelter;
        }
    }

    /// <summary>Der Käfig muss das Programm selbst lesen dürfen, sonst startet es nicht. Mehr nicht.</summary>
    static void Lesbar(string ordner, SecurityIdentifier sid)
    {
        var info = new DirectoryInfo(ordner);
        var rechte = info.GetAccessControl(AccessControlSections.Access);
        foreach (FileSystemAccessRule r in rechte.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            // S-1-15-2-2 heißt „jeder Käfig“. Für installierte Programme hat Windows das schon so eingestellt.
            if ((r.IdentityReference.Equals(sid) || r.IdentityReference.Value == "S-1-15-2-2") && r.FileSystemRights.HasFlag(FileSystemRights.ReadAndExecute)) return;
        rechte.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        // Darf dieser Nutzer das nicht ändern, scheitert gleich der Start, und die Datei bleibt zu.
        try { info.SetAccessControl(rechte); } catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Hält alle Prozesse eines Browsers zusammen. Sie kommen erst dran, wenn sonst nichts zu tun ist: Edge gibt einer Seite mehr Vorrang
    /// als anderen Programmen, und zwei Endlosschleifen hielten so einen PC mit zwei Kernen an. Stirbt dieses Programm, sterben sie mit.
    /// Muss geschehen, bevor der Browser Helfer startet: Die erben die Gruppe, lassen sich nachträglich aber nicht mehr aufnehmen.
    /// </summary>
    public static SafeFileHandle GruppeFuerBrowser(uint browser)
    {
        var job = CreateJobObjectW(0, null);
        if (job.IsInvalid) throw new Win32Exception();
        if (!Vorrang(job, 0x4000)) throw new Win32Exception(); // BELOW_NORMAL_PRIORITY_CLASS
        using var p = OpenProcess(0x0101, false, browser);
        if (!AssignProcessToJobObject(job, p)) throw new Win32Exception();
        return job;
    }

    /// <summary>Alle Browser, die dieses Programm gestartet hat.</summary>
    public static unsafe HashSet<uint> LaufendeBrowser()
    {
        var gefunden = new HashSet<uint>();
        var alle = CreateToolhelp32Snapshot(2, 0);
        if (alle == -1) throw new Win32Exception();
        PROCESSENTRY32W e = default; e.dwSize = (uint)sizeof(PROCESSENTRY32W);
        try { for (var da = Process32FirstW(alle, &e); da; da = Process32NextW(alle, &e)) if (e.th32ParentProcessID == Environment.ProcessId && new string(e.szExeFile).Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase)) gefunden.Add(e.th32ProcessID); }
        finally { CloseHandle(alle); }
        return gefunden;
    }

    static unsafe bool Vorrang(SafeFileHandle job, uint klasse)
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION g = default;
        // Zusammen höchstens 2 GB: Eine Seite, die nur Speicher sammelt, hielt sonst einen PC mit 8 GB an.
        g.Basic.LimitFlags = 0x2000 | 0x0020 | 0x0200;
        g.Basic.PriorityClass = klasse;
        g.JobMemoryLimit = 2_000_000_000;
        return SetInformationJobObject(job, 9, &g, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
    }

    public static bool Gehoert(SafeProcessHandle prozess, SafeFileHandle gruppe) => IsProcessInJob(prozess, gruppe, out var drin) ? drin : throw new Win32Exception();
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool IsProcessInJob(SafeProcessHandle prozess, SafeFileHandle gruppe, out bool drin);

    public static void Beende(SafeFileHandle gruppe)
    {
        // Auch das Sterben braucht Rechenzeit. Mit niedrigem Vorrang zöge es sich auf einem ausgelasteten PC hin.
        Vorrang(gruppe, 0x0020); // NORMAL_PRIORITY_CLASS
        TerminateJobObject(gruppe, 1);
        gruppe.Dispose();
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

    static unsafe SafeProcessHandle Starte(string programm, string argumente, SecurityIdentifier sid, SafeFileHandle gruppe, SafeFileHandle ein, SafeFileHandle aus, string[] namen)
    {
        var oberflaeche = Oberflaeche(sid);
        var sidBytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(sidBytes, 0);
        // Nur das Nötigste: In der Umgebung anderer Programme stehen oft Schlüssel.
        // LOCALAPPDATA, TEMP und TMP verlangt Windows; es biegt sie auf den leeren Ordner des Käfigs um.
        var umgebung = "DOTNET_EnableDiagnostics=0\0DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1\0EVEL_WEB_LANG=" + Sprache.Kuerzel + "\0" + string.Concat(new[] { "LOCALAPPDATA", "SystemRoot", "TEMP", "TMP", "windir" }.Select(n => $"{n}={Environment.GetEnvironmentVariable(n)}\0")) + "\0";
        nuint groesse = 0;
        InitializeProcThreadAttributeList(0, 6, 0, &groesse);
        var liste = (nint)NativeMemory.Alloc(groesse);
        try
        {
            if (!InitializeProcThreadAttributeList(liste, 6, 0, &groesse)) throw new Win32Exception();
            fixed (byte* s = sidBytes)
            fixed (char* u = umgebung)
            fixed (char* o = oberflaeche)
            {
                var erlaubt = stackalloc SID_AND_ATTRIBUTES[namen.Length + 1];
                for (var i = 0; i < namen.Length; i++)
                {
                    if (!DeriveCapabilitySidsFromName(namen[i], out _, out _, out var sids, out var anzahl) || anzahl != 1) throw new Win32Exception();
                    erlaubt[i] = new() { Sid = *(nint*)sids, Attributes = 4 };
                }
                SECURITY_CAPABILITIES rechte = new() { AppContainerSid = (nint)s, Capabilities = namen.Length == 0 ? 0 : (nint)erlaubt, CapabilityCount = (uint)namen.Length };
                nint* griffe = stackalloc nint[2] { ein.DangerousGetHandle(), aus.DangerousGetHandle() };
                nint job = gruppe.DangerousGetHandle();
                uint keineKinder = 1, streng = 1;
                // Keine DLLs aus dem Netz, keine mit niedriger Vertrauensstufe, keine Erweiterungen anderer Programme.
                ulong haertung = 0x1UL << 52 | 0x1UL << 56 | 0x1UL << 32;
                // Auch das nicht, was Windows sonst jedem Käfig zu lesen gibt, zum Beispiel Teile der Registrierung.
                Setze(liste, 0x0002000F, &streng, 4);
                Setze(liste, 0x00020009, &rechte, (nuint)sizeof(SECURITY_CAPABILITIES));
                Setze(liste, 0x00020002, griffe, (nuint)(2 * sizeof(nint)));
                Setze(liste, 0x0002000D, &job, (nuint)sizeof(nint));
                Setze(liste, 0x0002000E, &keineKinder, 4);
                Setze(liste, 0x00020007, &haertung, 8);
                STARTUPINFOEX start = default;
                start.cb = (uint)sizeof(STARTUPINFOEX);
                start.dwFlags = 0x100;
                start.hStdInput = griffe[0];
                // Keine Leitung für Fehlermeldungen: Der Bildleser von Windows schriebe dort Warnungen zu JPEGs hinein, mitten in die Antwort.
                start.hStdOutput = griffe[1];
                start.lpDesktop = (nint)o;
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

    static readonly object schloss = new();
    static string? oberflaecheName;

    /// <summary>Eine eigene leere Oberfläche ohne Bildschirm, Tastatur und Zwischenablage. Auf der des Nutzers könnte der Käfig abfotografieren und tippen.</summary>
    static unsafe string Oberflaeche(SecurityIdentifier sid)
    {
        lock (schloss)
        {
            if (oberflaecheName is not null) return oberflaecheName;
            var ich = WindowsIdentity.GetCurrent().User!;
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW($"D:(A;;GA;;;{ich})(A;;GA;;;{sid})S:(ML;;NW;;;LW)", 1, out var rechte, 0)) throw new Win32Exception();
            try
            {
                SECURITY_ATTRIBUTES a = new() { nLength = (uint)sizeof(SECURITY_ATTRIBUTES), lpSecurityDescriptor = rechte };
                var station = CreateWindowStationW(null, 0, 0x10000000, &a);
                if (station == 0) throw new Win32Exception();
                var vorher = GetProcessWindowStation();
                if (!SetProcessWindowStation(station)) throw new Win32Exception();
                nint tisch;
                // Bleibt offen, solange das Programm läuft, sonst verschwindet sie.
                try { tisch = CreateDesktopW("evel-web", 0, 0, 0, 0x10000000, &a); if (tisch == 0) throw new Win32Exception(); }
                finally { SetProcessWindowStation(vorher); }
                var name = stackalloc char[256]; uint n;
                if (!GetUserObjectInformationW(station, 2, name, 512, &n)) throw new Win32Exception();
                return oberflaecheName = new string(name) + "\\evel-web";
            }
            finally { LocalFree(rechte); }
        }
    }

    static unsafe void Setze(nint liste, nuint art, void* wert, nuint groesse)
    {
        if (!UpdateProcThreadAttribute(liste, 0, art, wert, groesse, 0, 0)) throw new Win32Exception();
    }

    [StructLayout(LayoutKind.Sequential)] struct SID_AND_ATTRIBUTES { public nint Sid; public uint Attributes; }
    [StructLayout(LayoutKind.Sequential)] struct SECURITY_ATTRIBUTES { public uint nLength; public nint lpSecurityDescriptor; public int bInheritHandle; }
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
    [DllImport("api-ms-win-security-base-l1-2-2.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool DeriveCapabilitySidsFromName(string name, out nint gruppen, out uint n1, out nint sids, out uint n2);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, uint fassung, out nint rechte, nint groesse);
    [DllImport("kernel32.dll")] static extern nint LocalFree(nint p);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern unsafe nint CreateWindowStationW(string? name, uint flags, uint zugriff, SECURITY_ATTRIBUTES* a);
    [DllImport("user32.dll", SetLastError = true)] static extern nint GetProcessWindowStation();
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetProcessWindowStation(nint station);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern unsafe nint CreateDesktopW(string name, nint a, nint b, uint flags, uint zugriff, SECURITY_ATTRIBUTES* r);
    [DllImport("user32.dll", SetLastError = true)] static extern unsafe bool GetUserObjectInformationW(nint objekt, int art, void* wohin, uint groesse, uint* braucht);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateJobObjectW(nint a, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool SetInformationJobObject(SafeFileHandle job, int art, void* wert, uint groesse);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateJobObject(SafeFileHandle job, uint code);
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct PROCESSENTRY32W { public uint dwSize, cntUsage, th32ProcessID; public nuint th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags; public fixed char szExeFile[260]; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint CreateToolhelp32Snapshot(uint art, uint prozess);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool Process32FirstW(nint alle, PROCESSENTRY32W* e);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool Process32NextW(nint alle, PROCESSENTRY32W* e);
    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeProcessHandle OpenProcess(uint zugriff, bool vererben, uint prozess);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle prozess);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CreatePipe(out SafeFileHandle lesen, out SafeFileHandle schreiben, nint rechte, uint groesse);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetHandleInformation(SafeFileHandle griff, uint maske, uint wert);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool InitializeProcThreadAttributeList(nint liste, int anzahl, uint flags, nuint* groesse);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool UpdateProcThreadAttribute(nint liste, uint flags, nuint art, void* wert, nuint groesse, nint a, nint b);
    [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(nint liste);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(nint griff);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern unsafe bool CreateProcessW(string programm, StringBuilder zeile, nint a, nint b, bool erben, uint flags, void* umgebung, string ordner, STARTUPINFOEX* start, PROCESS_INFORMATION* p);
}
