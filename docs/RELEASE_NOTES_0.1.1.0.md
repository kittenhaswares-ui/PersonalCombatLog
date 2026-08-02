# Personal Combat Log 0.1.1.0

## Geändert

- aktiviert das persönliche Combat-Log auch in PvP-Gebieten und PvP-Inhalten
- zeigt im Fenster und in `/pclog status`, ob gerade PvP aktiv ist
- verwendet für Downloads ein versionsgebundenes Raw-GitHub-ZIP, damit Updates nicht durch ein altes `latest.zip` im CDN verwechselt werden

## Unveränderte Grenzen

- weiterhin nur eigener/erhaltener Schaden und eigene/erhaltene Heilung
- Ereignisse ausschließlich zwischen anderen Spielern werden verworfen
- keine Gegnerstatistiken, DPS-Auswertung, Rankings, Exporte oder Netzwerkübertragung
- dieselben DoT-/HoT-Bündelungs- und Fail-closed-Regeln wie im PvE
- Floating Combat Text ist noch nicht enthalten

## Verifikation

- Dalamud API 15 / .NET 10
- Release-Build mit aktivierter Warnungs-als-Fehler-Prüfung
- 18 Core-Selbsttests plus statischer PvP-Capture-Vertrag
- verifiziertes Release-ZIP mit Manifest-, API-, Versions-, Hash- und Pfadprüfung

Die native PvP-Adapterebene muss noch mit der aktualisierten Live-Testmatrix gegen den aktuellen FFXIV-Patch bestätigt werden.
