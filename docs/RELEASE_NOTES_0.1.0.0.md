# Personal Combat Log 0.1.0.0

Erste öffentliche Dev-Preview des persönlichen FFXIV-Combat-Logs.

## Enthalten

- vier getrennte Kanäle für eigenen/erhaltenen Schaden und eigene/erhaltene Heilung
- Spiel-Icons und Ereignisdetails mit Buff-/Debuff-Kontext
- konfigurierbare DoT-/HoT-Bündelung mit Summe, Tickzahl und eindeutiger Zielzahl
- optionale Zuordnung sicher erkannter Pets und Begleiter
- strikte, nicht schätzende Behandlung uneindeutiger periodischer Gesamtticks
- vollständige Deaktivierung der Combat-Erfassung im PvP
- ausschließlich lokaler Verlauf im Arbeitsspeicher

## Verifikation

- Dalamud API 15 / .NET 10
- Release-Build mit 0 Warnungen und 0 Fehlern
- 18/18 Core-Selbsttests
- verifiziertes Release-ZIP mit Manifest-, API-, Versions- und Pfadprüfung

Die native Adapterebene ist noch nicht durch die vollständige In-Game-Testmatrix bestätigt. Normale ausgehende `StatusId == 0`-DoT-/HoT-Gesamtticks werden absichtlich ausgelassen und niemals geschätzt.
