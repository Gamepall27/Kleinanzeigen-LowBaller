# Roadmap

## Phase 2 – Reale Marktdaten

- [ ] eBay Browse API als `IMarketDataProvider` (aktive Angebote, OAuth Client Credentials, Kategorie- und Zustandsfilter); Zugangsdaten nur serverseitig
- [ ] Zugang zu abgeschlossenen Verkäufen prüfen (z. B. Marketplace Insights API, Freigabe durch eBay nötig)
- [ ] Resilienz für HTTP-Provider mit `Microsoft.Extensions.Http.Resilience` (Retry, Circuit Breaker, Timeout pro Provider)
- [ ] PostgreSQL + EF Core: Tabellen für Produkte, Vergleichspreise, Marktwertschätzungen und Angebotspreise (strikt getrennt), Migrationen, Docker-Compose-Service
- [ ] Eigene historische Preisdatenbank als zusätzlicher Provider
- [ ] Produkterkennung verbessern: mehr Katalogeinträge und Aliasse, Varianten (Farbe/Edition), Laptops mit RAM/CPU-Konfiguration, Monitore nach Größe/Panel
- [ ] Konfidenz kalibrieren (Backtesting gegen echte Verkaufspreise)
- [ ] Vergleichsangebote mit echten Quellen verlinken
- [ ] Deal Scoring Engine (0–100) mit konfigurierbaren Gewichten; unsichere Daten verhindern Spitzenwerte
- [ ] Versandkosten, Mehrwertsteuer (Händler) und Region in der Bewertung berücksichtigen
- [ ] Telefonnummern/E-Mails vor der Verarbeitung aus Beschreibungen entfernen (Datenminimierung)

## Phase 3 – Erweiterte Funktionen

- [ ] Reparatur- und Reselling-Modus: Defektursachen (als Möglichkeit, nicht Diagnose), Ersatzteilkosten (geschätzt), Szenarien, maximal wirtschaftlicher Einkaufspreis, Gewinn- und ROI-Rechnung mit Nutzerparametern
- [ ] Verhandlungsassistent mit Nachrichtengenerator (freundlich, direkt, sachlich, Lowball, Abholung/Barzahlung), nie automatischer Versand
- [ ] Preishistorie 7/30/90 Tage, Tiefstpreise, Preisreduzierungen, interaktives Diagramm im Analysefenster
- [ ] Erweiterte Filter und lokale Sortierung bereits ausgewerteter Angebote
- [ ] Optionale LLM-Integration über `IProductExtractionAiProvider` (gehostet oder lokal), strikt gegen den Katalog validiert, Prompt-Injection-Tests

## Phase 4 – Produktreife

- [ ] Performance-Messungen auf echten Ergebnisseiten, Bundle-Größe des Content Scripts reduzieren (z. B. Preact oder Code-Splitting des Analysefensters)
- [ ] Sicherheitsüberprüfung (Dependency-Scanning, Pen-Test der API, CSP-Review)
- [ ] Fehlerüberwachung und Metriken (OpenTelemetry)
- [ ] Optionale Benutzerverwaltung und Kontingente (Freemium), API-Schlüssel pro Installation
- [ ] Monetarisierung (Pro-Funktionen), ohne den kostenlosen Kern zu verkomplizieren
- [ ] Chrome-Web-Store-Veröffentlichung: Datenschutzerklärung, Berechtigungsbegründungen, Store-Assets, rechtliche Klärung (siehe docs/LEGAL_AND_PRIVACY.md)

## Technische Schulden / Ideen

- [ ] Merkliste mit eingeloggtem Account verifizieren und ggf. eigene Selektoren ergänzen
- [ ] Selektor-Monitoring: täglicher E2E-Lauf gegen eine gespeicherte, anonymisierte Seitenstruktur
- [ ] Katalog aus der Assembly in eine Datenbank oder Konfigurationsdatei mit Hot Reload verlagern
