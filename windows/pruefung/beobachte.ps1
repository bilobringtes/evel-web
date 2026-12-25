# Nur zur Fehlersuche: schreibt alle zwei Sekunden Speicher und Browserprozesse mit.
while ($true) {
  $o = Get-CimInstance Win32_OperatingSystem
  $p = Get-CimInstance Win32_Process
  $b = $p | ? Name -eq 'msedgewebview2.exe'
  $z = @("== $(Get-Date -Format HH:mm:ss) frei $([int]($o.FreePhysicalMemory/1024)) MB, zusagbar $([int]($o.FreeVirtualMemory/1024)) MB, Prozesse $($p.Count), Browser $($b.Count)")
  $z += $p | sort WorkingSetSize -Descending | select -First 4 | % { "   groß $($_.Name) $($_.ProcessId) $([int]($_.WorkingSetSize/1MB)) MB" }
  $z += $p | sort { $_.KernelModeTime + $_.UserModeTime } -Descending | select -First 5 | % { "   Zeit $($_.Name) $($_.ProcessId) $([int](($_.KernelModeTime + $_.UserModeTime)/1e7)) s" }
  $z += $b | % { $c = "$($_.CommandLine)"; "   Browser $($_.ProcessId) von $($_.ParentProcessId) $([regex]::Match($c, '--type=\S+').Value) Vorrang $($_.Priority) $([regex]::Match($c, 'utility-sub-type=\S+').Value) $([regex]::Match($c, 'evel-web-[^\\" ]+').Value) seit $($_.CreationDate.ToString('HH:mm:ss')) $([int]($_.WorkingSetSize/1MB)) MB" }
  $z | Out-File -Append -Encoding utf8 d/pc.txt
  Start-Sleep 2
}
