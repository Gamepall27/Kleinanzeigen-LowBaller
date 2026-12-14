# Sicherheit

## Sicherheitslücken melden

Bitte melde Sicherheitslücken **nicht** als öffentliches Issue, sondern über
[GitHub Security Advisories](../../security/advisories/new) („Report a vulnerability“).
Beschreibe kurz, was betroffen ist und wie es sich nachvollziehen lässt.

Das ist ein Hobbyprojekt ohne garantierte Reaktionszeit.

## Zugangsdaten

Das Repository enthält keine Zugangsdaten. Eigene Schlüssel (`EBAY_CLIENT_ID`,
`EBAY_CLIENT_SECRET`, `ANTHROPIC_API_KEY`) gehören nur in die `.env` oder in
Umgebungsvariablen des Backends, nie in die Erweiterung und nie in einen Commit.
Falls doch einmal ein Schlüssel committet wurde: sofort beim Anbieter sperren
und neu erzeugen, das Entfernen aus der Historie allein reicht nicht.
