# Kleinanzeigen LowBaller

Browser-Erweiterung für Google Chrome und Microsoft Edge für [kleinanzeigen.de](https://www.kleinanzeigen.de), die Produkte in Anzeigen erkennt, ihren Gebrauchtmarktwert statistisch schätzt und das Ergebnis direkt neben dem Angebotspreis anzeigt – inklusive Preisspanne, Konfidenz, Vergleichsdaten und Verhandlungsempfehlung.

> **Status: Phase 1 (MVP) + dynamische Analyse.** Vergleichspreise kommen aus echten Quellen: der offiziellen **eBay Browse API** und einer **KI-Websuche (Claude)**, deren Quellen-Links gegen die Suchergebnisse geprüft werden. Produkte außerhalb des Katalogs erkennt Claude oder sie werden über einen Suchbegriff aus dem Titel verglichen; ähnliche Produkte und andere Konfigurationen fließen mit geringerem Gewicht ein. Ohne Zugangsdaten gibt es keine Schätzung (der Simulator ist nur noch für Entwicklung und Tests da). Siehe [Echte Marktdaten einrichten](#echte-marktdaten-einrichten), [PROGRESS.md](PROGRESS.md) und [ROADMAP.md](ROADMAP.md).

![Bewertungen in der Ergebnisliste](docs/images/badges.png)

![Erweitertes Analysefenster](docs/images/analysis-panel.png)

*(Screenshots aus dem End-to-End-Test mit einer synthetischen Ergebnisseite.)*

> **Inoffizielles Hobbyprojekt.** LowBaller steht in keiner Verbindung zu Kleinanzeigen (kleinanzeigen.de), eBay oder Anthropic und wird von diesen weder unterstützt noch geprüft. Marken gehören ihren jeweiligen Inhabern. Die angezeigten Marktwerte sind Schätzungen ohne Gewähr. Es gibt keinen öffentlich betriebenen Server: Wer die Erweiterung nutzt, betreibt das Backend selbst mit **eigenen** Zugangsdaten und ist selbst für die Einhaltung der Nutzungsbedingungen von Kleinanzeigen, der [eBay API License Agreement](https://developer.ebay.com/join/api-license-agreement) und ggf. der Anthropic-Bedingungen verantwortlich (siehe [Rechtliches](#rechtliches-und-datenschutz)).

## Funktionen in Phase 1

- **Integration in Kleinanzeigen:** Suchergebnisse, Kategorieseiten, einzelne Anzeigen und nachgeladene Angebote (MutationObserver). Merkliste nach bestem Wissen über dieselben Selektoren (nicht verifiziert, da Login nötig).
- **Kompakte Bewertung neben dem Preis:** Marktwert, Abweichung, Farbklasse (dunkelgrün bis rot, neutral bei unzureichenden Daten), Spanne, Konfidenz, Anzahl Vergleiche.
- **Erweitertes Analysefenster:** Marktwert, Spanne mit Preisbalken, Abweichung, Konfidenz, Vergleichsangebote, aggressives Einstiegsangebot, empfohlenes Angebot, Wiederverkaufswert, Begründung, wertmindernde Faktoren, Hinweise, Quellen und Methode.
- **Produkterkennung** (regelbasiert, hybrid): Normalisierung, Katalogabgleich mit 117 Produkten aus allen 10 Startkategorien, Tippfehlertoleranz, Modellnummern, strukturierte Anzeigendetails, Speicher/VRAM, Farbe, Akkuzustand, Zustand, Zubehör, OVP, Garantie, Defekte (mit Verneinungserkennung), Zubehör-, Gesuch- und Mehrfachangebot-Erkennung. Eine KI-Schnittstelle ist vorbereitet, aber nicht aktiv.
- **Statistische Bewertungs-Engine:** gewichteter Median, Perzentile, IQR, MAD, robuste Ausreißererkennung, Zeit-, Quellen- und Ähnlichkeitsgewichtung, Zustandsnormalisierung, nachvollziehbarer Konfidenz-Score. Bei zu wenig Daten wird bewusst **kein** Wert angezeigt.
- **Performance & Kosten:** standardmäßig Analyse erst per Klick, optional automatisch nur für sichtbare Anzeigen (IntersectionObserver). Batching, Deduplizierung, lokaler Browser-Cache, Redis-Cache pro Produktvariante, Timeouts, Retries mit Exponential Backoff, Circuit Breaker.
- Light- und Dark-Mode, konfigurierbare Schwellenwerte.

## Architektur in Kürze

```
extension/   Browser-Erweiterung für Chrome und Edge (TypeScript strict, Manifest V3, React, Vite, Tailwind)
  src/content/      Content Script: Selektoren, Extraktion, Scanner, Badge + Analysefenster (Shadow DOM)
  src/background/   Service Worker: API-Client, Batching, Cache
  src/popup, options  Einstellungen
backend/     ASP.NET Core Web API (.NET 10 LTS), Clean Architecture
  src/LowBaller.Domain          Domänenmodelle
  src/LowBaller.Application     Produkterkennung, Bewertung, Preisbewertung, Use Cases
  src/LowBaller.Infrastructure  Produktkatalog, MockMarketDataProvider, Cache (Redis/In-Memory)
  src/LowBaller.Api             Minimal API, OpenAPI, Rate Limiting, CORS, Logging
  tests/                         Unit- und Integrationstests
docs/        Architekturentscheidungen, rechtliche und Datenschutz-Fragen
```

Details und Begründungen: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Schnellstart

### Voraussetzungen

- [.NET SDK 10](https://dotnet.microsoft.com/download) **oder** Docker Desktop
- Node.js 22 (für den Build der Erweiterung)
- Google Chrome oder Microsoft Edge (oder ein anderer Chromium-Browser) ab Version 120

### 1. Backend starten

Mit Docker (API + Redis):

```bash
cp .env.example .env      # dann eigene Schlüssel eintragen (siehe „Echte Marktdaten einrichten“)
docker compose up --build
```

Oder direkt mit .NET (In-Memory-Cache statt Redis):

```bash
cd backend
dotnet run --project src/LowBaller.Api
```

Ohne mindestens eine Marktdatenquelle (eBay-Schlüssel oder `ANTHROPIC_API_KEY`) startet die API, liefert aber keine Schätzungen. Zum Ausprobieren ohne Schlüssel gibt es den Simulator (`MARKETDATA_MOCK_ENABLED=true` in der `.env` bzw. `MarketData__Mock__Enabled=true` bei `dotnet run`; Ergebnisse als „Simulierte Daten“ gekennzeichnet).

Die API läuft dann unter `http://localhost:5080`. Prüfen: `http://localhost:5080/health` liefert `Healthy`, die OpenAPI-Beschreibung liegt unter `http://localhost:5080/openapi/v1.json`.

### 2. Erweiterung bauen und installieren

```bash
cd extension
npm install
npm run build
```

**Chrome:** Dann `chrome://extensions` öffnen, oben rechts den **Entwicklermodus** aktivieren, **„Entpackte Erweiterung laden“** wählen und den Ordner `extension/dist` auswählen.

**Microsoft Edge:**

```bash
cd extension
npm install
npm run build:edge
```

Das erzeugt den Ordner `extension/dist-edge` und das Paket `extension/release/lowballer-edge-<version>.zip`. Dann in Edge `edge://extensions` öffnen, links (bzw. unten links) **„Entwicklermodus“** einschalten, **„Entpackte Erweiterung laden“** wählen und den Ordner `extension/dist-edge` auswählen. Edge zeigt beim Start gelegentlich einen Hinweis zu Erweiterungen im Entwicklermodus; der lässt sich schließen. Das Symbol erscheint unter dem Puzzle-Symbol in der Symbolleiste und kann dort angeheftet werden.

Edge basiert auf Chromium und führt Manifest V3 sowie die `chrome.*`-APIs unverändert aus. Der Code ist deshalb für beide Browser identisch; nur das Manifest wird pro Ziel angepasst (siehe [`extension/scripts/package.mjs`](extension/scripts/package.mjs)). Backend-URL, Berechtigungen und Einstellungen funktionieren in Edge genauso wie in Chrome.

### 3. Benutzen

1. Eine Suche auf kleinanzeigen.de öffnen, z. B. nach „iPhone 15 Pro“.
2. Neben jedem Preis erscheint **„📊 Marktwert prüfen“**. Ein Klick startet die Analyse und öffnet das Analysefenster.
3. Das farbige Badge bleibt neben dem Preis stehen; ein Klick darauf öffnet das Fenster erneut.

Im Popup der Erweiterung lässt sich die automatische Analyse sichtbarer Anzeigen einschalten. Sie ist bewusst standardmäßig aus (siehe [rechtliche Fragen](docs/LEGAL_AND_PRIVACY.md)).

## Echte Marktdaten einrichten

Mindestens eine der beiden Quellen braucht einen Schlüssel. Beide zusammen liefern die besten Ergebnisse. Die Schlüssel stehen nur in der Server-Konfiguration (`.env` neben `docker-compose.yml` oder Umgebungsvariablen), nie in der Erweiterung.

| Quelle | Was sie liefert | Schlüssel |
|---|---|---|
| **Claude (Anthropic API)** | Produkterkennung auch für Produkte außerhalb des Katalogs (z. B. Laptops nur mit Specs) und KI-Websuche nach Verkaufs-, Angebots- und Händlerpreisen. Jeder Preis hat einen Link; Preise ohne nachweisbaren Link in den Suchergebnissen werden verworfen. Ergebnisse sind als **KI** gekennzeichnet. | `ANTHROPIC_API_KEY` – unter [platform.claude.com](https://platform.claude.com) → API Keys anlegen (kostenpflichtig, Abrechnung pro Token plus Websuchen) |
| **eBay Browse API** | Aktuelle Gebraucht-Angebote auf ebay.de mit Link (Angebotspreise, keine Verkaufspreise) | `EBAY_CLIENT_ID` und `EBAY_CLIENT_SECRET` – kostenloser Account auf [developer.ebay.com](https://developer.ebay.com), dort ein **Production**-Keyset anlegen (App ID = Client ID, Cert ID = Client Secret) |

Ablauf: Erkennt der regelbasierte Katalogabgleich das Produkt nicht sicher, fragt das Backend die KI-Produkterkennung: die lokale KI (Ollama, siehe unten), wenn `OLLAMA_URL` gesetzt ist, sonst Claude. Ohne Claude wird aus dem Titel ein Suchbegriff gebildet („Verkaufe Dyson V11 Absolute top Zustand“ → „Dyson V11 Absolute“). eBay und die KI-Websuche liefern Vergleichsangebote; jeder Titel wird gegen das gesuchte Produkt geprüft. Gleiche Produkte zählen voll, ähnliche Produkte oder andere Konfigurationen mit geringerem Gewicht (Ähnlichkeit wird im Analysefenster angezeigt), Zubehör und Ersatzteile werden ausgeschlossen. Ergebnisse werden pro Produktvariante 6 Stunden gecacht, KI-Erkennungen pro Anzeigentext 3 Tage, damit Kosten und Wartezeit klein bleiben. Die erste Analyse eines neuen Produkts dauert mit KI-Websuche typischerweise 20–60 Sekunden.

## Lokale KI (Ollama + Qwen) und Nutzung im Tailnet

Die Produkterkennung kann kostenlos mit einem lokalen Modell laufen. Qwen liest nur Hersteller, Modell, Zustand und Suchbegriff als JSON aus der Anzeige; Preise kommen ausschließlich aus echten Quellen (eBay). Ein Rechner im Tailnet übernimmt KI und Backend, die Erweiterung läuft auf beliebigen Rechnern im Tailnet:

```
Chrome (beliebiger Rechner im Tailnet)
   │  https://<rechner>.<tailnet>.ts.net        tailscale serve (HTTPS, nur Tailnet)
   ▼
LowBaller-Backend  127.0.0.1:5080  ── eBay Browse API
   │  http://localhost:11434
   ▼
Ollama + qwen3.5:4b  127.0.0.1:11434  (zusätzlich per tailscale serve TCP :11434 im Tailnet)
```

Backend und Ollama lauschen nur auf `127.0.0.1`. Erreichbar sind sie von außen nur über `tailscale serve`, also nur für Geräte im eigenen Tailnet und ohne Freigabe in der Windows-Firewall. Einrichtung auf dem KI-Rechner:

```powershell
winget install Ollama.Ollama
ollama pull qwen3.5:4b
tailscale serve --bg --https=443 http://127.0.0.1:5080       # Backend für die Erweiterung
tailscale serve --bg --tcp=11434 tcp://127.0.0.1:11434       # optional: Ollama für andere Backends im Tailnet
cd backend; dotnet run --project src/LowBaller.Api           # setzt OLLAMA_URL=http://localhost:11434 (launchSettings.json)
```

In der Erweiterung auf jedem Rechner unter **Einstellungen → Backend-URL** `https://<rechner>.<tailnet>.ts.net` eintragen (Chrome fragt einmal nach der Berechtigung). `GET /api/v1/meta` zeigt unter `productRecognition`, welches Modell aktiv ist.

Modellwahl: Auf einer Laptop-GPU mit 4 GB VRAM braucht `qwen3.5:4b` etwa 10–20 Sekunden pro Erkennung, `qwen3.5:9b` 20–50 Sekunden ohne bessere Ergebnisse. Mit mehr VRAM lohnt `OLLAMA_MODEL=qwen3.5:9b`. Erkennungen werden 3 Tage pro Anzeigentext gecacht.

## Windows-Setup

Für Windows gibt es `LowBaller-Setup.exe` (unter Releases bzw. als Artefakt des Workflows „Windows-Setup“). Es fragt zuerst, wie LowBaller genutzt werden soll: als KI-Server für andere Geräte (über Tailscale), mit lokaler KI (Qwen), mit eigenem Anthropic-Key oder nur als Erweiterung mit einem anderen LowBaller-Server. Details in [installer/README.md](installer/README.md).

In der Erweiterung lässt sich die KI jederzeit im Popup umschalten: **Lokale KI** (startet beim ersten Marktwert-Check, die Badges zeigen solange „KI fährt hoch, Modell lädt …“), **Anthropic** (Key wird nur im Dienst auf diesem PC verschlüsselt gespeichert) oder **KI-Server** (Adresse eines LowBaller-Servers im Netzwerk).

## KI-Modus umschalten

Das Backend kennt drei KI-Modi (`Ai__Mode`), die sich zur Laufzeit umschalten lassen, ohne Neustart:

| Modus | Produkterkennung | KI-Websuche | Hinweis |
|---|---|---|---|
| `Auto` (Standard) | Ollama, wenn eine Adresse gesetzt ist, sonst Claude | nur mit Claude | bisheriges Verhalten, z. B. für Docker |
| `Local` | Qwen über Ollama auf diesem Rechner | aus | Ollama wird beim ersten Check gestartet (falls `Ai__Ollama__ExecutablePath` gesetzt ist) und das Modell geladen; fehlt das Modell, wird es einmalig heruntergeladen. Nach der Ruhezeit (`Ai__Ollama__IdleShutdown`, Standard = `KeepAlive`, 30 min) wird ein selbst gestartetes Ollama wieder beendet |
| `Anthropic` | Claude mit eigenem Key | an | Der Key wird beim ersten Check einmal geprüft (kostenlose Modellliste) |

Umschalten und den Anthropic-Key hinterlegen geht über `PUT /api/v1/ai/settings` (nur vom selben Rechner, siehe unten) oder über die Kommandozeile, die auch das Windows-Setup benutzt:

```powershell
LowBaller.Api.exe configure --mode anthropic --anthropic-key-file key.txt   # Datei wird nach dem Lesen gelöscht
LowBaller.Api.exe configure --mode local --ollama-exe "C:\Program Files\LowBaller\ollama\ollama.exe"
LowBaller.Api.exe configure --show                                         # ohne Geheimnisse
```

Gespeichert wird in `settings.json` im Datenordner (`LOWBALLER_DATA_DIR`, sonst `%ProgramData%\LowBaller` unter Windows bzw. `~/.config/lowballer`). Die Datei hat Vorrang vor `appsettings.json` und Umgebungsvariablen. Geheimnisse (Anthropic-Key, eBay-Secret) werden unter Windows per DPAPI an den Rechner gebunden verschlüsselt; auf Linux steht die Datei nur für den Besitzer lesbar (`600`).

## Konfiguration

### Backend (Umgebungsvariablen, `__` trennt Ebenen)

| Variable | Standard | Bedeutung |
|---|---|---|
| `ConnectionStrings__Redis` | leer | Redis-Verbindung. Leer = In-Memory-Cache |
| `OLLAMA_URL` (`Ai__Ollama__BaseUrl`) | leer (`dotnet run`: `http://localhost:11434`) | Aktiviert die lokale KI-Produkterkennung über Ollama, hat Vorrang vor Claude |
| `OLLAMA_MODEL` (`Ai__Ollama__Model`) | `qwen3.5:4b` | Ollama-Modell |
| `Ai__Ollama__Think` / `__RequestTimeout` / `__ContextLength` | `false` / `00:01:30` / `8192` | Denkmodus, Timeout, Kontextlänge |
| `Ai__Mode` | `Auto` | KI-Modus `Auto`, `Local` oder `Anthropic` (siehe oben) |
| `Ai__Ollama__ExecutablePath` / `__ModelsDirectory` | leer | `ollama`, das LowBaller bei Bedarf selbst startet, und dessen Modellordner (setzt das Windows-Setup) |
| `Ai__Ollama__AutoPullModel` / `__IdleShutdown` | `true` / wie `KeepAlive` | Fehlendes Modell auf diesem Rechner nachladen; Ruhezeit bis zum Beenden eines selbst gestarteten Ollama |
| `LOWBALLER_DATA_DIR` | siehe oben | Ordner der `settings.json` |
| `ANTHROPIC_API_KEY` | leer | Aktiviert KI-Produkterkennung und KI-Websuche |
| `Ai__Anthropic__Model` | `claude-opus-5-5` | Claude-Modell |
| `Ai__Anthropic__EnableProductRecognition` / `__EnableWebResearch` | `true` / `true` | Einzelne KI-Funktionen abschalten |
| `Ai__Anthropic__MaxWebSearches` | `5` | Websuchen pro Produktvariante (Kosten) |
| `Ai__Anthropic__BlockedDomains__0` | `kleinanzeigen.de` | Von der Websuche ausgeschlossene Domains |
| `EBAY_CLIENT_ID` / `EBAY_CLIENT_SECRET` | leer | Aktiviert die eBay Browse API |
| `MarketData__Ebay__MarketplaceId` | `EBAY_DE` | eBay-Marktplatz |
| `EBAY_FAKE_API` (`MarketData__Ebay__UseFakeApi`) | `false` | Testmodus ohne eBay-Schlüssel: ein Ersatz im Backend antwortet wie die eBay Browse API (Token + Suche, gleiches JSON) mit simulierten Angeboten zu jedem Suchbegriff. Ergebnisse sind als **SIM** markiert, der Katalog-Simulator ist dann aus |
| `BlenderOpenData__RefreshOnline` | `true` | Leistungswerte von CPUs und GPUs (für Laptops und PCs) stammen aus [Blender Open Data](https://opendata.blender.org) (CC0). Das Backend bringt einen Stand mit und lädt beim Start und dann wöchentlich die aktuellen Medianwerte nach. Fehlt ein Chip dort, schätzt Qwen ihn relativ zu bekannten Referenzchips (als „KI-Schätzung“ markiert, 180 Tage gecacht) |
| `MarketData__Mock__Enabled` | `false` | Simulator (nur Entwicklung/Tests; wird bei echten Schlüsseln automatisch abgeschaltet) |
| `MarketData__CacheDuration` | `06:00:00` | Cache-Dauer pro Produktvariante |
| `MarketData__ProviderTimeout` | `00:01:30` | Timeout je Datenquelle (KI-Websuche braucht bis zu einer Minute) |
| `RateLimiting__PermitLimit` / `__Window` | `120` / `00:01:00` | Anfragen pro Client und Zeitfenster |
| `Cors__AllowedOrigins__0` | leer | Erlaubte Browser-Origins (für die Erweiterung nicht nötig) |
| `Logging__Format` | `simple` (`json` im Container) | Strukturierte JSON-Logs |
| `PriceRating__*` | siehe `appsettings.json` | Standard-Schwellenwerte der Farbbewertung |
| `Valuation__*` | siehe `ValuationOptions.cs` | Gewichte, Halbwertszeit, Mindeststichprobe, Ausreißerparameter |

### Erweiterung (Einstellungsseite)

Backend-URL (Standard `http://localhost:5080`; für andere Rechner ist `https://` Pflicht, z. B. die Tailnet-Adresse von `tailscale serve`, und die Berechtigung wird zur Laufzeit angefragt), Analysemodus, Darstellung (System/Hell/Dunkel), Cache-Lebensdauer und alle Schwellenwerte der Farbklassen.

## Entwicklung

```bash
# Backend
cd backend
dotnet build
dotnet test                 # Unit- und Integrationstests

# Erweiterung
cd extension
npm run typecheck
npm test                    # Vitest + jsdom
npm run dev                 # Watch-Build für Seiten und Service Worker
npm run build               # Typecheck + Produktionsbuild nach dist/
npm run build:edge          # Build + Edge-Paket: dist-edge/ und release/lowballer-edge-<version>.zip
npm run build:chrome        # Build + Chrome-Paket: dist-chrome/ und release/lowballer-chrome-<version>.zip

# End-to-End-Smoke-Test (Backend muss laufen; nutzt eine synthetische Kleinanzeigen-Seite)
npx playwright install chromium   # einmalig, oder CHROME_PATH auf eine Chrome-Installation setzen
npm run e2e
EXTENSION_DIR=dist-edge npm run e2e   # dasselbe mit dem Edge-Build
```

**Kleinanzeigen-Selektoren** liegen ausschließlich in [`extension/src/content/selectors.ts`](extension/src/content/selectors.ts). Ändert Kleinanzeigen das Markup, wird dort und in den HTML-Fixtures unter `extension/src/test/fixtures/` angepasst.

**Neue Produkte oder Kategorien** werden im Katalog [`backend/src/LowBaller.Infrastructure/Catalog/product-catalog.json`](backend/src/LowBaller.Infrastructure/Catalog/product-catalog.json) ergänzt. Ein Test prüft automatisch, dass jeder Katalogeintrag über seinen eigenen Modellnamen erkannt wird.

**Neue Marktdatenquellen** implementieren `IMarketDataProvider` und werden in `Infrastructure/DependencyInjection.cs` registriert. Jede Quelle ist einzeln deaktivierbar.

### API

| Methode | Pfad | Zweck |
|---|---|---|
| `POST` | `/api/v1/listings/analyze` | Bis zu 30 Anzeigen erkennen, bewerten und einstufen |
| `POST` | `/api/v1/products/identify` | Nur Produkterkennung für einen Anzeigentext |
| `GET` | `/api/v1/meta` | Version, aktive Datenquellen, Katalogumfang |
| `GET` | `/api/v1/ai/status` | KI-Modus und Zustand (`Idle`, `Starting`, `DownloadingModel`, `LoadingModel`, `Connecting`, `Ready`, `NotConfigured`, `Error`) mit Hinweistext |
| `POST` | `/api/v1/ai/warmup` | KI des aktuellen Modus im Hintergrund hochfahren (Erweiterung ruft das vor dem ersten Check auf und fragt dann den Status ab) |
| `PUT` | `/api/v1/ai/settings` | Modus wechseln, Anthropic-Key setzen oder löschen. Nur vom selben Rechner: Anfragen über `tailscale serve` oder andere Proxys (Weiterleitungs-Header) und von Webseiten (fremder `Origin`) werden mit 403 abgelehnt. Der Key wird nie zurückgegeben, nur die letzten 4 Zeichen |
| `GET` | `/health` | Health Check |
| `GET` | `/openapi/v1.json` | OpenAPI-Dokument |

## Externe Abhängigkeiten und fehlende Zugangsdaten

| Abhängigkeit | Status | Benötigt |
|---|---|---|
| eBay Browse API (aktive Angebote) | angebunden | `EBAY_CLIENT_ID`, `EBAY_CLIENT_SECRET` (Production-Keyset) |
| Claude: Produkterkennung und KI-Websuche | angebunden | `ANTHROPIC_API_KEY` |
| Lokale KI (Ollama, z. B. Qwen): Produkterkennung | angebunden | `OLLAMA_URL`, `OLLAMA_MODEL` |
| Daten zu abgeschlossenen eBay-Verkäufen | nicht angebunden | Lizenzierter Zugang (z. B. Marketplace Insights API, nur mit Freigabe durch eBay) |
| Idealo, Geizhals, Back Market | nicht angebunden | Offizielle Partner-/Affiliate-Schnittstellen und Nutzungsvereinbarung |
| PostgreSQL (Preishistorie) | Phase 2 | – |

Zugangsdaten gehören ausschließlich in die Server-Konfiguration (Umgebungsvariablen/Secret-Store), niemals in die Erweiterung.

## Rechtliches und Datenschutz

Offene Fragen zu Nutzungsbedingungen, DSGVO, Chrome Web Store und Edge-Add-ons-Store sind in [docs/LEGAL_AND_PRIVACY.md](docs/LEGAL_AND_PRIVACY.md) dokumentiert. Es wird keine Konformität behauptet, die nicht geprüft wurde.

Kurz für Nutzer und Forks:

- **Eigene Schlüssel:** Das Repository enthält keine Zugangsdaten. Jeder braucht einen eigenen eBay-Developer-Account bzw. Anthropic-Key und hält sich an deren Bedingungen (u. a. Caching-Grenzen, Quellenangabe/Verlinkung, keine Weitergabe der Schlüssel).
- **Datenfluss:** Bei einer Analyse schickt die Erweiterung Titel, Beschreibung, Preis und Anzeigendetails an das eingestellte Backend. Ist Claude konfiguriert, gehen diese Texte an die Anthropic API; mit Ollama bleiben sie auf dem eigenen Rechner. Die eigenen Felder für Verkäufername, Standort, Telefonnummer und Bilder werden nicht ausgelesen. Steht so etwas aber im Freitext der Beschreibung, geht es mit ans Backend und ggf. an Anthropic; eine Filterung findet derzeit nicht statt.
- **Kleinanzeigen:** Die Erweiterung liest nur die gerade angezeigte Seite, standardmäßig erst nach Klick, und stellt keine zusätzlichen Anfragen an Kleinanzeigen. Ob die Nutzung mit den Kleinanzeigen-Nutzungsbedingungen vereinbar ist, ist nicht geprüft.

## Mitwirken

Beiträge sind willkommen, siehe [CONTRIBUTING.md](CONTRIBUTING.md) und den [Verhaltenskodex](CODE_OF_CONDUCT.md).

## Sicherheit

Sicherheitslücken bitte nicht als öffentliches Issue melden, sondern wie in [SECURITY.md](SECURITY.md) beschrieben.

## Lizenz

[Apache License 2.0](LICENSE). Verwendete Bibliotheken (u. a. React, ASP.NET Core, Anthropic SDK) stehen unter eigenen, freizügigen Lizenzen (MIT, Apache 2.0, BSD); sie werden über npm bzw. NuGet bezogen und sind nicht im Repository enthalten.
