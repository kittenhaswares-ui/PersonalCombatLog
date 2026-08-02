# Personal Combat Log 0.1.1.0

[Dalamud-Repository hinzufügen](https://raw.githubusercontent.com/kittenhaswares-ui/PersonalCombatLog/refs/heads/main/repo.json) · [Aktuelles Release herunterladen](https://github.com/kittenhaswares-ui/PersonalCombatLog/releases/latest)

Ein fokussiertes Dalamud-Plugin für genau vier persönliche Kanäle:

- von dir oder sicher zugeordneten Begleitern verursachter Schaden
- von dir erlittener Schaden
- von dir oder sicher zugeordneten Begleitern gewirkte Heilung
- von dir erhaltene Heilung

Sicher persönlich zuordenbare DoT- und HoT-Ticks werden standardmäßig in einem 750-ms-Fenster gebündelt. Eine Zeile zeigt Summe, Tick-Anzahl, Zahl eindeutiger Ziele und – bei mehreren Effekten – eine Aufschlüsselung. Zu jeder Zeile speichert das Plugin einen Best-effort-Snapshot der auf dem lokalen Spieler sichtbaren Buffs und Debuffs mit Spiel-Icon, Name, Restzeit, Quelle und lokalisierter Beschreibung.

## Bewusste Grenzen

- Floating Combat Text ist noch nicht enthalten. Es wird später denselben normalisierten Ereignisstrom verwenden.
- Kein DPS-Meter, kein Encounter-Ranking, kein Export und keine dauerhafte Speicherung.
- Keine Netzwerkverbindungen; der Verlauf bleibt nur im Arbeitsspeicher und verschwindet beim Entladen.
- PvE und PvP verwenden exakt dieselben vier persönlichen Filter. Ereignisse zwischen anderen Spielern werden weiterhin verworfen.
- FFXIV übermittelt viele periodische Ticks nur als Ziel-Gesamtsumme über mehrere Quellen (`StatusId == 0`). Diese Summe lässt sich nicht seriös in „deinen“ Anteil zerlegen. Solche ausgehenden Ticks werden verworfen, nie geschätzt oder aufgeteilt.
- Ein ausgehender DoT/HoT erscheint deshalb nur, wenn das Tick-Paket selbst eine explizite Status- und Source-ID enthält und die Source nachweislich du oder ein sicher zugeordneter Begleiter ist. Die spätere Statusliste wird niemals benutzt, um eine fehlende Quelle zu erraten.
- Eingehende Ticks auf dir bleiben als erhaltene Gesamtsumme sichtbar. Bei `StatusId == 0` heißen sie ausdrücklich „Zusammengefasster DoT/HoT-Tick“ und zeigen keine erfundene Einzelquelle.
- Der Status-Snapshot wird beim nächsten Dalamud-Framework-Update aufgenommen. Er ist Ereigniskontext, kein Beweis, dass ein Buff den Wert verursacht hat.

## Bedienung

- `/pclog` – Fenster öffnen/schließen
- `/pclog clear` – Verlauf leeren
- `/pclog status` – Erfassungsdiagnose im Chat ausgeben
- `/pclog help` – Hilfe

Im Fenster lassen sich die vier Kanäle einzeln filtern, Begleiter-Zuordnung und Status-Erklärungen umschalten sowie das Tick-Fenster von 250 bis 2.000 ms einstellen. „Ansicht anhalten“ friert nur die Anzeige ein; die Erfassung läuft weiter.

## Installation über das Dalamud-Repository

1. In FFXIV `/xlsettings` öffnen.
2. Unter **Experimental > Custom Plugin Repositories** diese URL hinzufügen:

   ```text
   https://raw.githubusercontent.com/kittenhaswares-ui/PersonalCombatLog/refs/heads/main/repo.json
   ```

3. **Testing Plugins** aktivieren, da die aktuelle Version bewusst als Testversion markiert ist.
4. Im Plugin Installer nach **Personal Combat Log** suchen und installieren.

## Manuelle lokale Installation

1. Das ZIP aus dem [aktuellen GitHub-Release](https://github.com/kittenhaswares-ui/PersonalCombatLog/releases/latest) herunterladen und in einen festen Ordner entpacken.
2. In FFXIV `/xlsettings` öffnen.
3. Unter **Experimental > Dev Plugin Locations** den entpackten Ordner oder `PersonalCombatLog.Plugin.dll` hinzufügen.
4. Dev Plugins neu laden und **Personal Combat Log** aktivieren.
5. `/pclog` eingeben.

Das alte `%AppData%\XIVLauncher\devPlugins`-Verzeichnis wird von modernen Dalamud-Versionen nicht mehr als automatischer Ladeort unterstützt.

## Entwicklung und Prüfung

Voraussetzungen: Dalamud API 15, .NET 10 SDK.

```powershell
dotnet build PersonalCombatLog.slnx -c Release
dotnet run --project tests\PersonalCombatLog.Core.SelfTest -c Release
```

Der Dalamud.NET.Sdk-Packager erzeugt `src\PersonalCombatLog.Plugin\bin\Release\PersonalCombatLog.Plugin\latest.zip`.

Automatisierte Tests prüfen unter anderem Filter- und Source-Entry-Logik, halboffene Tick-Fenster, Summen, eindeutige Ziele, getrennte Quellen/Richtungen, Self-Heal-Deduplizierung, Overflow, Status-Präsenz, View-Caching und Retention. Sie ersetzen nicht den Live-Test gegen die aktuelle FFXIV-Version; siehe `docs/LIVE_TEST_MATRIX.md`.

## Drittanbieter-Hinweis

Dalamud/XIVLauncher und dieses Plugin sind Drittanbieter-Software und nicht von Square Enix unterstützt. Verwendung auf eigenes Risiko. Das Projekt ist für lokale Tests/Sideloading vorgesehen; eine Aufnahme in das offizielle Dalamud-Repository wurde nicht beantragt.
