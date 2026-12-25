# Sicherheit / Security

## Eine Lücke melden

Bitte nicht als öffentliches Issue, sondern über „Report a vulnerability“ im Reiter „Security“ dieses Projekts. Please report vulnerabilities privately via "Report a vulnerability" in the Security tab, not as a public issue.

Tabelle und Liste beschreiben die Mac-Fassung. Schutz und Unterschiede der Windows-Fassung stehen in [windows/README.md](windows/README.md).

## Was geschützt ist

| Gefahr | Schutz | Test |
| --- | --- | --- |
| Zugriff auf das Heimnetz | eigener Proxy prüft jeden Namen und verbindet mit genau der geprüften Adresse, Sperrmuster, Blockierungsmodus von WebKit | `HomeNetworkTests` |
| Bösartige Dateien | eigener Prozess in der Sandbox von macOS, in der alles verboten ist, was die Texterkennung nicht braucht, Grenzen für Zeit, Speicher und Größe | `DateiTests`, `OfficeTests` |
| Vorgetäuschter Rahmen um den Text | zufällige Kennung, Titel und Hinweise einzeilig | `MCPTests`, `SchutzTests` |
| Abfluss von Geheimnissen über Adressen | erkennbare Schlüssel, Passwörter und sehr lange Adressen werden abgelehnt | `SchutzTests` |
| Zugangsschlüssel aus Umleitungen im Ergebnis | Zusätze, die nicht in der angefragten Adresse standen, werden entfernt | `SchutzTests` |
| Andere Programme nutzen den Proxy mit | Kennwort, das bei jedem Start neu entsteht | `HomeNetworkTests` |
| Seiten, die das Programm aufhängen oder den Arbeitsspeicher füllen | jede Antwort der Seite hat zehn Sekunden, und sie darf höchstens 2 GB belegen, danach wird ihr Prozess beendet | `WaitingTests` |
| Sätze an die KI außerhalb des Rahmens | Meldungen enthalten keinen Text von Servern oder aus Dateien | `DateiTests` |
| Downloads | nur Dokumente bis 200 MB und zusammen höchstens 1 GB, keine Programme und Archive, HTML und XML nur als `.txt`, nie überschreiben, keiner Verknüpfung folgen, Warnzeichen von macOS, nie öffnen | `DateiTests` |

## Was nicht geschützt ist

- Eine KI kann trotz Rahmen und Warnhinweis Anweisungen aus einer Seite befolgen.
- Kurze oder umgeschriebene Geheimnisse in einer Adresse werden nicht erkannt.
- Ein Zugangsschlüssel im Pfad einer Adresse wird nicht erkannt.
- Der Name einer geladenen Datei kommt von der Webseite. Er wird gesäubert und als fremd gekennzeichnet, kann aber einen Satz enthalten.
- Geladene ältere Office-Dateien (doc, xls, ppt) können Makros enthalten. Sie laufen erst, wenn jemand die Datei öffnet und Makros erlaubt.
- Der Arbeitsspeicher einer Seite wird alle 50 Millisekunden geprüft. Füllt sie ihn sehr schnell, kann sie die Grenze von 2 GB kurz überschreiten.
- Zeigt ein Name auf die eigene öffentliche IPv4-Adresse des Routers, gilt sie als öffentlich.
- Drei Schutzmaßnahmen nutzen Schalter von WebKit, die Apple nicht dokumentiert (Vorverbindung beim Klick, Beenden hängender Seiten, Grenze für den Arbeitsspeicher).
- Wer schon Programme auf dem Mac ausführen kann, wird nicht aufgehalten.
- Der Käfig nutzt `sandbox-exec`. Apple führt es als veraltet. Fällt es weg, werden Dateien nicht mehr gelesen, aber auch nie ungeschützt.
