# Architektur und Entscheidungen

## Überblick

```
┌──────────────────────── Chrome ────────────────────────┐        ┌──────────── Backend (ASP.NET Core) ────────────┐
│ Content Script (kleinanzeigen.de)                      │        │ Api            Minimal API, Validierung,       │
│  selectors → extractor → scanner → store → Badge/Panel │        │                Rate Limiting, CORS, OpenAPI    │
│        │ runtime message                               │        │ Application    ListingAnalysisService          │
│        ▼                                               │  HTTP  │   ProductIdentificationService (Regeln, Fuzzy) │
│ Service Worker                                         │ ─────► │   MarketDataAggregationService (Cache, Dedupe) │
│  AnalysisService → Cache (chrome.storage.local)        │  JSON  │   MarketValuationService (Statistik)           │
│                  → RequestBatcher → ApiClient          │        │   PriceRatingClassifier, NegotiationService    │
│                    (Timeout, Retry, Circuit Breaker)   │        │ Infrastructure JsonProductCatalog,             │
└────────────────────────────────────────────────────────┘        │   MockMarketDataProvider, Redis/Memory-Cache   │
                                                                  └────────────────────────────────────────────────┘
```

Ablauf einer Analyse: Der Scanner findet eine Anzeige und setzt einen Badge-Host direkt hinter das Preis-Element. Nach Klick (oder bei Sichtbarkeit im Auto-Modus) schickt das Content Script die extrahierten Daten an den Service Worker. Dieser beantwortet die Anfrage aus dem lokalen Cache oder bündelt fehlende Anzeigen zu einem Batch-Request. Das Backend erkennt das Produkt, lädt Vergleichsdaten **pro Produktvariante** (gecacht), bewertet statistisch und liefert Ergebnis samt Begründung zurück.

## Entscheidungen (ADR-Kurzform)

### ADR-01: .NET 10 LTS und Minimal APIs
.NET 10 ist die aktuelle LTS-Version (Support bis November 2028). Minimal APIs mit typisierten Ergebnissen genügen für die wenigen Endpunkte und halten das Projekt schlank; OpenAPI wird mit `Microsoft.AspNetCore.OpenApi` erzeugt.

### ADR-02: Pragmatische Clean Architecture mit vier Projekten
Domain (Modelle ohne Abhängigkeiten), Application (Use Cases und Fachlogik, nur Abstraktionen), Infrastructure (Katalog, Datenquellen, Cache), Api (HTTP). Keine Microservices, kein Mediator, keine Repository-Schicht ohne Bedarf.

### ADR-03: Erweiterung ruft das Backend nur aus dem Service Worker auf
Content Scripts senden Nachrichten an den Service Worker; nur dieser spricht HTTP. Vorteile: zentrale Batching-/Cache-Logik, keine CORS-Öffnung nötig (Host-Berechtigung reicht), API-Schlüssel externer Anbieter bleiben ohnehin auf dem Server.

### ADR-04: Shadow DOM für die gesamte UI
Badges und Analysefenster werden in Shadow Roots gerendert. Kleinanzeigen-CSS kann die UI nicht zerstören und die Erweiterung verändert das Layout der Seite nur durch einen kleinen Inline-Host neben dem Preis. Tailwind v4 wird als String in ein gemeinsames `CSSStyleSheet` geladen (`adoptedStyleSheets`). Da `@property` in Shadow Roots nicht greift, setzt `styles.css` die Startwerte der internen Tailwind-Variablen auf `:host`.

### ADR-05: Selektoren gekapselt und textbasiert robust
Alle Kleinanzeigen-spezifischen Selektoren stehen in `selectors.ts`. Bevorzugt werden stabile Merkmale (`article[data-adid]`, `data-href`, `#viewad-*`, `.addetailslist--*`). Der Preis in Ergebnislisten wird über ein Textmuster („650 € VB“) statt über wechselnde Utility-Klassen gefunden; durchgestrichene Altpreise werden ausgeschlossen. Legacy-Selektoren (`.aditem…`) bleiben als Fallback.

### ADR-06: Standardmäßig nutzerinitiierte Analyse
Die Spezifikation erlaubt automatisierte Auswertungen nur, soweit Plattformbedingungen dies decken. Daher ist „Per Klick“ der Standard. Der Auto-Modus wertet nur Anzeigen aus, die der Nutzer ohnehin geladen hat und die sichtbar sind; es gibt keinen Hintergrund-Crawler und keine zusätzlichen Seitenabrufe bei Kleinanzeigen.

### ADR-07: Hybride, regelbasierte Produkterkennung, KI nur als Fallback
Reihenfolge: Normalisierung (Umlaute, Buchstabe/Zahl-Trennung, `+`), Katalog-Aliasse (längster Treffer gewinnt), Tippfehlertoleranz (Optimal String Alignment, nie für Zahlen), Modellnummern, strukturierte Anzeigendetails, Beschreibung. Die KI-Schnittstelle `IProductExtractionAiProvider` (Claude, `AnthropicProductExtractionProvider`) wird nur unterhalb einer Konfidenzschwelle gefragt. Eine genannte Katalog-ID wird gegen den Katalog validiert; ohne Katalogtreffer beschreibt die KI das Produkt frei („dynamisches Produkt“, ID `dyn:<slug>`, Konfidenz auf 0,75 begrenzt). Ohne KI wird aus dem Titel ein Suchbegriff gebildet (`SearchQueryBuilder`, Methode `FreeText`, Konfidenz 0,5), sofern eine textbasierte Datenquelle aktiv ist. KI-Antworten werden pro Anzeigentext gecacht (Hash). Anzeigentexte gelten als `UntrustedListingText` und werden nie als Anweisung interpretiert.

### ADR-08: Marktdaten pro Produktvariante, Anpassungen pro Anzeige
`MarketDataQuery` enthält nur Produkt und Variante, keine anzeigenbezogenen Daten. Ergebnisse werden pro `VariantKey` gecacht und parallele Anfragen dedupliziert. Zustand, Akku, OVP und Garantie werden erst in der Bewertung angewendet. So verursachen 50 Anzeigen desselben Modells einen einzigen Provider-Aufruf.

### ADR-09: Statistische Bewertung, keine KI-Schätzung
Pipeline: Filtern (Modell, Speicher, Zubehör, Defekt, Währung, Alter, Neupreis, Duplikate) → Normalisieren (Preistyp-Faktor, Zustandsfaktor) → Gewichten (Quelle × Aktualität mit 30 Tagen Halbwertszeit × Ähnlichkeit) → Ausreißer (Tukey-Zäune und MAD-z-Score, nur ab 20 % Abstand vom Median) → gewichteter Median und gewichtete P25/P75 → Zielanpassung. Bei kleinen Stichproben wird die Spanne verbreitert. Unter 4 Vergleichen, effektiver Stichprobe unter 3 oder unsicherer Erkennung wird kein Wert geliefert. Die KI schätzt keinen Wert selbst; sie sammelt höchstens belegte Vergleichspreise (ADR-15), die durch dieselbe Statistik laufen.

### ADR-10: Konfidenz ist ein transparenter Heuristik-Score
Sechs Komponenten (Stichprobengröße nach Kish, Anteil echter Verkäufe, Ähnlichkeit, Streuung IQR/Median, Aktualität, Erkennungssicherheit) mit konfigurierbaren Gewichten. Der Wert wird in UI und Code ausdrücklich **nicht** als Wahrscheinlichkeit bezeichnet; die Komponenten werden mitgeliefert. Defekte Geräte sind auf 40 begrenzt.

### ADR-11: Simulator statt erfundener Daten
Der Simulator ist standardmäßig aus und wird bei konfigurierten echten Quellen zwangsweise abgeschaltet, damit simulierte und echte Daten nie gemischt werden. Ist er für Entwicklung oder Tests aktiv, liefert `MockMarketDataProvider` deterministische Testdaten (Seed aus der Produktvariante, Stand pro Tag). Sie enthalten absichtlich Ausreißer, Zubehör, Defekte, Duplikate, andere Speichergrößen und einen Neupreis. Jeder Datenpunkt ist `IsSimulated`, hat keine URL und den Titelpräfix `[SIMULIERT]`; die UI zeigt `SIM` und einen Warnhinweis. Die Ankerpreise im Katalog heißen `simulationAnchorPriceEur` und dienen nur dem Simulator.

### ADR-15: Echte Datenquellen und KI-Websuche mit Quellennachweis
`EbayBrowseMarketDataProvider` nutzt die offizielle Browse API (OAuth Client Credentials, EBAY_DE, Festpreis-Angebote, keine Neuware/Ersatzteile) und liefert Angebotspreise mit Link. `AnthropicWebResearchMarketDataProvider` lässt Claude mit dem Web-Search-Tool suchen und die gefundenen Preise über ein Tool mit festem Schema melden. Ein Preis wird nur übernommen, wenn seine URL in den Web-Search-Ergebnissen derselben Anfrage vorkam; so kann die KI keine Quellen erfinden. Solche Datenpunkte tragen `IsAiCollected`, die Analyse `IsAiAssisted`, die UI zeigt ein `KI`-Label. Kleinanzeigen selbst ist von der Websuche ausgeschlossen (ADR-06). Beide Quellen können Produkte außerhalb des Katalogs suchen (`SupportsDynamicProducts`); der katalogbasierte Simulator wird für solche Produkte nicht gefragt.

### ADR-16: Ähnliche Produkte gewichtet statt nur exakte Treffer
Textsuchen liefern auch verwandte Artikel. `ComparableTitleClassifier` prüft jeden Titel gegen den Suchbegriff: alle Zahlen-Token und 75 % der Wörter müssen vorkommen, eine zusätzliche Variante („Pro Max“ statt „Pro“) verhindert den Treffer, „Akku für …“ gilt als Zubehör. Nicht-Treffer behalten eine Ähnlichkeit nach Wortanteil; die KI-Websuche liefert zusätzlich eine eigene Einschätzung (z. B. Laptops mit ähnlicher Ausstattung), die ohne Titelbestätigung auf 0,85 begrenzt ist. Die Ähnlichkeit fließt als Gewicht in die Bewertung, unter 0,35 wird der Datenpunkt verworfen. Bei dynamischen Produkten zählen andere Speichergrößen mit halbem Gewicht statt ausgeschlossen zu werden; Katalogprodukte bleiben streng.

### ADR-12: Farbbewertung im Backend und in der Erweiterung
Das Backend liefert eine Einstufung mit Standardschwellen. Die Erweiterung berechnet sie mit denselben Regeln und den Nutzerschwellen neu, damit Änderungen in den Einstellungen ohne neue Anfrage wirken. Ein extrem günstiges Angebot gilt nur bei Konfidenz ≥ 60 als „außergewöhnlich günstig“.

### ADR-13: Redis optional
Ist `ConnectionStrings__Redis` gesetzt, wird Redis verwendet, sonst ein In-Memory-`IDistributedCache`. Cache-Fehler werden geloggt und als Cache-Miss behandelt. Vollständige Ergebnisse werden gecacht, Teilausfälle nicht.

### ADR-14: PostgreSQL und EF Core erst in Phase 2
Phase 1 speichert keine Daten dauerhaft. Die Preishistorie (Phase 2/3) erhält ein eigenes Schema mit getrennten Tabellen für Marktwertschätzungen und Angebotspreise.

## Sicherheit

- Eingabevalidierung aller Felder (Länge, Format, URL nur `https://*.kleinanzeigen.de`), maximal 30 Anzeigen und 512 KB pro Anfrage.
- Rate Limiting pro Client-IP, restriktives CORS (standardmäßig keine Origins), `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`.
- Erweiterung: nur `storage` plus Host-Berechtigung für `localhost`; eigene Server-URLs als optionale Berechtigung zur Laufzeit. Keine Remote-Skripte, strikte CSP, Rendering ausschließlich über React (kein `innerHTML`), Links mit `rel="noopener noreferrer nofollow"`.
- Logging ohne Anzeigentexte und ohne Verkäuferdaten.
