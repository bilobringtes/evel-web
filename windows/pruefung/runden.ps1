# Nur zur Fehlersuche: mehrere Runden hintereinander.
[Console]::OutputEncoding = [Text.Encoding]::UTF8
foreach ($r in 1..4) {
  "== Runde $r $(Get-Date -Format HH:mm:ss)" | Out-File -Append -Encoding utf8 d/seiten.txt
  & aus/pruefung/pruefung.exe seiten 2>&1 | % { "$(Get-Date -Format HH:mm:ss) $_" | Out-File -Append -Encoding utf8 d/seiten.txt }
}
'x' > fertig
