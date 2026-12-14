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

## Hinweise

- Die exe ist nicht signiert. Windows SmartScreen zeigt „Unbekannter Herausgeber“: „Weitere Informationen“ → „Trotzdem ausführen“.
- Setup erneut ausführen = Weg ändern oder aktualisieren. Deinstallieren fragt, ob Einstellungen und Modelle (mehrere GB) gelöscht werden sollen.
- Geheimnisse gehen nicht über die Kommandozeile: das Setup übergibt sie als Datei an `LowBaller.Api.exe configure`, das sie mit DPAPI verschlüsselt und die Datei löscht.
