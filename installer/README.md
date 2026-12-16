# Windows-Setup

`LowBaller-Setup-<version>.exe` richtet LowBaller auf einem Windows-PC (x64) ein. Gebaut wird es von
`.github/workflows/installer.yml` (Artefakt bei jedem Lauf, bei Tags `v*` am GitHub-Release).

## Die vier Wege

| Auswahl | Installiert | Danach |
|---|---|---|
| KI-Server für andere Geräte | Dienst `LowBaller` + Ollama + Qwen (oder Anthropic-Key), `tailscale serve --bg 5080` | Adresse `https://<pc>.<tailnet>.ts.net` wird angezeigt und in die Zwischenablage kopiert |
| Erweiterung mit lokaler KI | Dienst + Ollama + Qwen + Erweiterung | Qwen startet beim ersten Marktwert-Check |
| Erweiterung mit Anthropic-Key | Dienst + Erweiterung | Key wird beim ersten Check geprüft |
| Erweiterung mit anderem KI-Server | nur die Erweiterung | Adresse in der Zwischenablage, die Erweiterung fragt beim ersten Start danach |

## Was wohin kommt

- Programm: `C:\Program Files\LowBaller` (`LowBaller.Api.exe` eigenständig, .NET muss nicht installiert sein)
- Ollama: `C:\Program Files\LowBaller\ollama` (offizielles `ollama-windows-amd64.zip`, beim Setup geladen; NVIDIA-GPUs werden unterstützt, ohne GPU läuft es auf der CPU)
- Einstellungen, verschlüsselte Keys, Modelle: `C:\ProgramData\LowBaller` (nur Administratoren und der Dienst haben Zugriff)
- Erweiterung: `C:\Program Files\LowBaller\extension\chrome` bzw. `\edge`
- Dienst `LowBaller` (verzögerter Autostart, lauscht nur auf `127.0.0.1:5080`). Ollama läuft nicht als eigener Dienst: LowBaller startet es beim ersten Check und beendet es nach 30 Minuten ohne Anfrage.

## Erweiterung laden

Chrome und Edge lassen Programme keine Erweiterungen installieren, die nicht im Web Store stehen. Deshalb einmalig von Hand:
`chrome://extensions` (bzw. `edge://extensions`) öffnen, Entwicklermodus an, „Entpackte Erweiterung laden“, den Ordner oben wählen.
Weil der Ordner bei Updates gleich bleibt, bleiben ID und Einstellungen der Erweiterung erhalten.

## Neueres Setup von Hand installieren

Das Setup erkennt eine vorhandene Installation und ersetzt sie (gleicher Ordner, kein zweiter Eintrag unter „Apps“).
Wurde LowBaller schon mit einem Setup ab dieser Version eingerichtet, fragt es zuerst:

- **Aktualisieren und alles so lassen** (Standard): keine weiteren Fragen, Weg, Einstellungen, Keys, Modell und
  Tailscale-Freigabe bleiben, nur die Dateien werden ersetzt und der Dienst neu gestartet.
- **Neu einrichten**: der Assistent wie beim ersten Mal. Ein gespeicherter eBay-Zugang ist vorausgefüllt bzw. bleibt, wenn
  das Secret-Feld leer bleibt; ein gespeicherter Anthropic-Key bleibt ebenso, wenn das Key-Feld leer bleibt.

Bei älteren Installationen (ohne gespeicherten Weg) läuft immer der Assistent, die gespeicherten Keys werden aber genauso
wiederverwendet.

## Automatische Updates

Der Dienst `LowBaller` schaut alle 12 Stunden (erstmals 2 Minuten nach dem Start) im neuesten
[GitHub-Release](https://github.com/Gamepall27/Kleinanzeigen-LowBaller/releases/latest) nach einer neueren Version.

1. Er lädt `LowBaller-Setup-<version>.exe` nach `C:\ProgramData\LowBaller\updates` (nur Administratoren und der Dienst
   haben dort Zugriff) und prüft sie gegen `LowBaller-Setup-<version>.exe.sha256` aus demselben Release. Akzeptiert werden
   nur Dateien von `https://github.com/Gamepall27/Kleinanzeigen-LowBaller/releases/download/…`; Vorabversionen nicht.
2. Er startet das Setup still im Update-Modus (`/VERYSILENT /SUPPRESSMSGBOXES /UPDATE=1`). Das übernimmt den beim ersten
   Setup gewählten Weg, lässt Einstellungen, Keys, Modell und Tailscale-Freigabe unverändert, ersetzt die Dateien und
   startet den Dienst neu. Protokoll: `updates\setup-<version>.log`.
3. Die Erweiterung merkt an der neuen Versionsnummer im Ordner, dass sie neue Dateien hat, und lädt sich selbst neu
   (spätestens nach 10 Minuten, sofort beim Öffnen des Popups).

Im Popup stehen Version und Status. „Automatisch aktualisieren“ abschalten heißt: Der Dienst sucht weiter, zeigt
„Update verfügbar“ und installiert erst auf Klick. Schlägt ein Update fehl, versucht er dieselbe Version erst nach drei
Tagen wieder von selbst. Beim Weg „anderer KI-Server“ gibt es keinen Dienst auf dem PC: Das Popup verlinkt dann nur das
neue Setup.

Das Auto-Update gibt es ab der ersten Version, die es enthält: Wer eine ältere Version hat, führt das neue Setup einmal
von Hand aus (der gewählte Weg wird dabei für spätere Updates gespeichert).

**Release veröffentlichen:** Release mit neuem Tag `v<x.y.z>` anlegen, der Workflow hängt Setup und Prüfsumme an.
Die Versionsnummer von Dienst und Erweiterung kommt aus dem Tag.

## Hinweise

- Die exe ist nicht signiert. Windows SmartScreen zeigt „Unbekannter Herausgeber“: „Weitere Informationen“ → „Trotzdem ausführen“.
- Setup erneut ausführen = Weg ändern oder aktualisieren. Deinstallieren fragt, ob Einstellungen und Modelle (mehrere GB) gelöscht werden sollen.
- Geheimnisse gehen nicht über die Kommandozeile: das Setup übergibt sie als Datei an `LowBaller.Api.exe configure`, das sie mit DPAPI verschlüsselt und die Datei löscht.
