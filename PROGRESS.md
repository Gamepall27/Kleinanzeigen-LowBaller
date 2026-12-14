# Fortschritt

## Phase 1 – Funktionsfähiger MVP (Stand: 11.12.2026)

| Aufgabe | Status | Anmerkung |
|---|---|---|
| Chrome-Erweiterung erstellen | ✅ | MV3, TypeScript strict, React 19, Vite 8, Tailwind 4 |
| Kleinanzeigen-DOM analysieren | ✅ | Ergebnisliste und Anzeigenseite im Dezember 2026 live geprüft; Merkliste nicht geprüft (Login nötig) |
| Angebotspreise extrahieren | ✅ | Inkl. VB, „Zu verschenken“, reduzierte Preise, Gesuche, gewerbliche Anbieter |
| Produkte identifizieren | ✅ | Regelbasiert, 117 Katalogprodukte in 10 Kategorien; KI-Schnittstelle vorbereitet |
| ASP.NET-Core-Backend erstellen | ✅ | .NET 10, Clean Architecture, OpenAPI, Rate Limiting, CORS, JSON-Logging |
| MockMarketDataProvider integrieren | ✅ | Reproduzierbar, überall als simuliert gekennzeichnet |
| Marktwert statistisch berechnen | ✅ | Gewichteter Median, Perzentile, IQR, MAD, Ausreißer, Gewichtungen, Konfidenz |
| Marktwert neben Angebotspreisen darstellen | ✅ | Shadow-DOM-Badge, Farbklassen, Light/Dark |
| Erweitertes Analysefenster | ✅ | Alle Felder aus der Spezifikation außer Preisdiagramm (Phase 3, braucht Historie) |
| Grundlegende Tests | ✅ | Backend: 226 Unit- und 15 Integrationstests; Erweiterung: 45 Tests; E2E-Smoke-Test in Chrome |
| Lokale Ausführung über Docker Compose | ✅ | API + Redis, im Container verifiziert |
| CI (GitHub Actions) | ✅ | Backend-Tests, Typecheck, Tests und Build der Erweiterung, Docker-Build |

### Bewusste Abweichungen und Grenzen

- **Analyse per Klick als Standard:** Automatische Analyse sichtbarer Anzeigen ist optional (siehe ADR-06).
- **Merkliste:** Nutzt dieselben Selektoren wie Ergebnislisten; wegen Login nicht live verifiziert.
- **Verhandlungsempfehlungen** sind in Phase 1 einfache, transparente Heuristiken. Nachrichtengenerator und Reparaturmodus folgen in Phase 3.
- **Defekte Geräte:** Wert = Vergleichswert funktionsfähiger Geräte mit pauschalem Abschlag, Konfidenz auf 40 begrenzt und deutlich gewarnt.
- **PostgreSQL/EF Core** sind noch nicht eingebunden (Phase 2), da Phase 1 nichts dauerhaft speichert.
- **Deal Score (0–100)** ist noch nicht umgesetzt (Phase 2); die Farbklassifizierung ist vorhanden.

### Verifikation

- `dotnet test` (Backend) und `npm run typecheck && npm test && npm run build` (Erweiterung) laufen grün.
- `npm run e2e` lädt die gebaute Erweiterung in Chrome, öffnet eine synthetische Ergebnisseite, analysiert fünf Anzeigen (normal, Bundle, überteuert, Zubehör, unbekanntes Produkt) und erzeugt Screenshots (siehe `docs/images`).
- `docker compose up --build` startet API und Redis; Marktdaten werden in Redis pro Variante gecacht.

## Dynamische Analyse mit echten Daten (Dezember 2026)

| Punkt | Status | Anmerkung |
|---|---|---|
| eBay Browse API | ✅ | Aktuelle Gebraucht-Angebote auf ebay.de mit Link; braucht `EBAY_CLIENT_ID`/`EBAY_CLIENT_SECRET` |
| KI-Produkterkennung (Claude) | ✅ | Auch für Produkte außerhalb des Katalogs, inkl. Spec-Beschreibung bei Laptops; braucht `ANTHROPIC_API_KEY` |
| KI-Websuche nach Vergleichspreisen | ✅ | Nur Preise mit in den Suchergebnissen belegter URL; Kennzeichnung `KI` |
| Suchbegriff aus dem Titel (ohne KI) | ✅ | Für unbekannte Produkte, wenn eBay aktiv ist |
| Ähnliche Produkte/Konfigurationen gewichtet | ✅ | Siehe ADR-16 |
| Simulator standardmäßig aus | ✅ | Wird bei echten Schlüsseln automatisch abgeschaltet |
| Live-Test gegen eBay | ✅ | 12.12.2026 mit Production-Keyset: Anmeldung, Suche und Bewertung mit echten Angeboten (Katalogprodukte und ein per Qwen erkanntes Produkt) |
| Live-Test gegen Anthropic | ⏳ | Ohne Schlüssel nicht möglich; Parser und Logik sind per Unit-Test abgedeckt |

## Microsoft-Edge-Version (Dezember 2026)

| Punkt | Status | Anmerkung |
|---|---|---|
| Edge-Build (`npm run build:edge`) | ✅ | `dist-edge/` zum Laden und `release/lowballer-edge-<version>.zip` für das Partner Center |
| Chrome-Paket (`npm run build:chrome`) | ✅ | Gleiches Verfahren für den Chrome Web Store |
| Code-Anpassungen | ✅ | Keine nötig: Edge unterstützt Manifest V3 und `chrome.*`-APIs; Manifest wird pro Ziel angepasst |
| CI | ✅ | Lädt Chrome- und Edge-Build als getrennte Artefakte hoch |
| Ladetest | ✅ | `dist-edge` in Chromium geladen: Service Worker startet, Badge erscheint, Einstellungsseite öffnet |
| Test in echtem Edge | ⏳ | Im Cloud-Container kein Edge verfügbar; manuell laden (siehe README) |
| Veröffentlichung im Edge-Add-ons-Store | ⏳ | Braucht Partner-Center-Konto, Datenschutzerklärung und öffentliches Backend |
