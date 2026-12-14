# Mitwirken

Danke, dass du LowBaller verbessern willst! Beiträge sind willkommen: Fehlerberichte, Ideen, neue Katalogprodukte, angepasste Kleinanzeigen-Selektoren und Code.

Mit deiner Teilnahme akzeptierst du den [Verhaltenskodex](CODE_OF_CONDUCT.md).

## Bevor du loslegst

- **Fehler und Ideen:** Lege ein [Issue](../../issues/new/choose) an und nutze die Vorlagen. Suche vorher kurz, ob es das Thema schon gibt.
- **Sicherheitslücken** bitte **nicht** als öffentliches Issue melden, sondern wie in [SECURITY.md](SECURITY.md) beschrieben.
- **Größere Änderungen** (neue Marktdatenquelle, Architektur, neue Abhängigkeiten) bitte erst in einem Issue besprechen, damit niemand umsonst arbeitet.

## Entwicklungsumgebung

Voraussetzungen: .NET 10 SDK, Node.js (LTS) und npm. Docker ist optional (API + Redis über `docker-compose.yml`).

```bash
# Backend
cd backend
dotnet build
dotnet test

# Erweiterung
cd extension
npm install
npm run typecheck
npm test
npm run build
```

Weitere Befehle (Edge-/Chrome-Pakete, End-to-End-Test) stehen im Abschnitt [Entwicklung](README.md#entwicklung) der README. Für echte Vergleichspreise brauchst du eigene Zugangsdaten; zum Ausprobieren reicht der Simulator (`MARKETDATA_MOCK_ENABLED=true`).

## Wo was hingehört

- **Kleinanzeigen-Selektoren:** nur in `extension/src/content/selectors.ts`, dazu die HTML-Fixtures unter `extension/src/test/fixtures/` anpassen.
- **Neue Produkte/Kategorien:** `backend/src/LowBaller.Infrastructure/Catalog/product-catalog.json`. Ein Test prüft, dass jeder Eintrag über seinen Modellnamen erkannt wird.
- **Neue Marktdatenquellen:** `IMarketDataProvider` implementieren und in `Infrastructure/DependencyInjection.cs` registrieren. Jede Quelle muss einzeln abschaltbar sein.
- Architekturentscheidungen stehen in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), rechtliche Fragen in [docs/LEGAL_AND_PRIVACY.md](docs/LEGAL_AND_PRIVACY.md).

## Pull Requests

1. Forke das Repository und lege einen Branch von `main` an.
2. Halte Änderungen klein und thematisch zusammenhängend.
3. Ergänze oder passe Tests an. `dotnet test`, `npm run typecheck` und `npm test` müssen grün sein; die CI prüft das bei jedem Pull Request.
4. TypeScript bleibt `strict`, C# ohne neue Compiler-Warnungen.
5. Beschreibe im Pull Request, was sich ändert und wie du es getestet hast (die Vorlage hilft dabei).

## Grundregeln des Projekts

- **Keine Zugangsdaten committen.** Schlüssel gehören in die `.env` bzw. Umgebungsvariablen des Backends, nie in die Erweiterung.
- **Echte Daten statt erfundener Preise:** Vergleichspreise kommen aus echten Quellen; simulierte Daten müssen als solche gekennzeichnet sein.
- **Rücksicht auf Kleinanzeigen:** Die Erweiterung liest nur die gerade angezeigte Seite und stellt keine zusätzlichen Anfragen an Kleinanzeigen. Beiträge, die scrapen oder automatisiert Anfragen stellen, werden nicht angenommen.
- **Datensparsamkeit:** Keine zusätzlichen personenbezogenen Daten (Verkäufername, Standort, Telefonnummer, Bilder) auslesen oder übertragen.

## Lizenz

Mit deinem Beitrag erklärst du dich einverstanden, dass er unter der [Apache License 2.0](LICENSE) des Projekts veröffentlicht wird.
