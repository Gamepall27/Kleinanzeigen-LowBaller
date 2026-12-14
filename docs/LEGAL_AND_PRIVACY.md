# Rechtliche und datenschutzbezogene Fragen

Dieses Dokument sammelt offene Punkte. Es ist **keine Rechtsberatung** und behauptet keine geprüfte Konformität. Vor einer Veröffentlichung sollten die Punkte mit fachkundiger Unterstützung geklärt werden.

## Kleinanzeigen.de

- **Nutzungsbedingungen:** Zu prüfen ist, ob und in welchem Umfang die automatisierte Auswertung von Seiteninhalten durch eine Browser-Erweiterung zulässig ist. Bis zur Klärung ist die Analyse standardmäßig nutzerinitiiert (Klick). Der Auto-Modus wertet nur bereits geladene, sichtbare Anzeigen aus und ruft keine weiteren Seiten ab.
- **Keine Umgehung von Schutzmaßnahmen:** Kein Crawler, keine CAPTCHA-Umgehung, keine zusätzlichen Anfragen an Kleinanzeigen.
- **Marken:** Name und Logo „Kleinanzeigen“ werden nicht verwendet, um eine Zugehörigkeit nahezulegen. Der Name der Erweiterung im Chrome Web Store sollte vor Veröffentlichung markenrechtlich geprüft werden („Kleinanzeigen“ im Produktnamen).

## Datenschutz (DSGVO)

- **Verarbeitete Daten:** Titel, Beschreibung, Preis, Kategorie, Zustand, Datum und strukturierte Details der Anzeige; ob es ein Gesuch oder ein gewerblicher Anbieter ist. **Nicht** verarbeitet werden Verkäufername, Profil, Standort, Telefonnummer oder Bilder.
- **Offene Frage:** Anzeigenbeschreibungen können personenbezogene Daten enthalten (z. B. Namen, Telefonnummern im Freitext). Zu klären sind Rechtsgrundlage, Minimierung (z. B. serverseitiges Entfernen von Telefonnummern/E-Mails vor jeder Weiterverarbeitung) und Speicherdauer.
- **Speicherung:** Backend speichert in Phase 1 nur Marktdaten pro Produktvariante im Cache (Redis/Arbeitsspeicher, Standard 6 Stunden). Die Erweiterung speichert Analyseergebnisse lokal im Browser (Standard 6 Stunden) und Einstellungen in `chrome.storage.sync`.
- **Logging:** Keine Anzeigentexte in Logs. IP-Adressen werden nur flüchtig für das Rate Limiting genutzt.
- **Zu erstellen vor Veröffentlichung:** Datenschutzerklärung, Verzeichnis von Verarbeitungstätigkeiten, ggf. Auftragsverarbeitungsverträge (Hosting, KI-Anbieter), Löschkonzept.
- **KI-Anbieter (Phase 3):** Übermittlung von Anzeigentexten an Dritte erfordert eine Prüfung von Rechtsgrundlage, Drittlandtransfer und AVV. Lokale Modelle sind eine Alternative.

## Chrome Web Store

- Single-Purpose-Beschreibung, Begründung jeder Berechtigung (`storage`, Host-Berechtigungen), Datenschutzerklärung und Angaben im Abschnitt „Datennutzung“ sind erforderlich.
- Kein Remote-Code: erfüllt (alles gebündelt, strikte CSP).
- Für eine produktive Backend-URL muss die Host-Berechtigung fest im Manifest stehen oder optional angefragt werden (derzeit optional).

## Microsoft Edge Add-ons

- Veröffentlichung über das Microsoft Partner Center (kostenloses Entwicklerkonto). Hochgeladen wird `extension/release/lowballer-edge-<version>.zip` aus `npm run build:edge`; `manifest.json` liegt im Wurzelverzeichnis des Archivs.
- Gefordert sind wie im Chrome Web Store eine Datenschutzerklärung (Pflicht, da Anzeigendaten an ein Backend gehen), Begründungen der Berechtigungen, Store-Beschreibung, Screenshots und ein Logo (mindestens 300 × 300 px). Die Prüfung durch Microsoft dauert in der Regel einige Werktage.
- Markenrechtliche Prüfung des Namens („Kleinanzeigen“) gilt genauso für den Edge-Store.
- Eine Backend-URL auf `localhost` ist für den Store-Einsatz ungeeignet; vor Veröffentlichung braucht es ein öffentlich erreichbares Backend.

## Marktdatenquellen

- Nur dokumentierte, autorisierte Schnittstellen. Vor Anbindung jeweils Lizenz- und Nutzungsbedingungen prüfen (Anzeigepflichten, Caching-Dauer, kommerzielle Nutzung, Verlinkung).
- Angezeigte Vergleichsangebote müssen auf die Quelle verlinken, sofern die Bedingungen das verlangen.

## Haftung und Darstellung

- Marktwerte, Spannen, Verhandlungs- und Reparaturempfehlungen sind Schätzungen. Die UI kennzeichnet simulierte Daten und den heuristischen Charakter der Konfidenz. Ein Haftungsausschluss sollte vor Veröffentlichung juristisch formuliert werden.

## Veröffentlichung als Open Source

- Lizenz: Apache 2.0 (`LICENSE`). Abhängigkeiten stehen unter MIT, Apache 2.0, BSD, ISC u. ä.; nur Build-Werkzeuge nutzen MPL-2.0 (nicht im Repository, nicht in der gebauten Erweiterung).
- Es wird kein Backend öffentlich betrieben. Wer das Projekt nutzt oder forkt, betreibt es selbst mit eigenen Schlüsseln und ist für die Einhaltung der Bedingungen von Kleinanzeigen, eBay (API License Agreement) und Anthropic selbst verantwortlich.
- Hinweis auf fehlende Verbindung zu Kleinanzeigen, eBay und Anthropic steht im README. Der Name „Kleinanzeigen LowBaller“ enthält eine fremde Marke; für ein reines Quellcode-Repository ist das Risiko gering, für einen Store-Eintrag sollte der Name geändert werden (z. B. „LowBaller für Kleinanzeigen“).
