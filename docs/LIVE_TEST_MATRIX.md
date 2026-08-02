# Live-Testmatrix für 0.1.1.0

Build und Core-Tests beweisen die interne Logik, nicht die Bedeutung jedes nativen Felds nach einem FFXIV-Patch. Vor dem Wort „live bestätigt“ sind diese Tests nötig.

## Minimaler Funktionstest

1. Plugin als Dev Plugin laden; `/pclog status` muss `Erfassung=aktiv` und `Queue-Drops=0` zeigen.
2. An einer Trainingspuppe einen einzelnen direkten Treffer ausführen. Erwartung: eine Zeile „Schaden verursacht“ mit Aktions-Icon, Name, Ziel und passendem Wert.
3. Einen Treffer erleiden. Erwartung: „Schaden erhalten“ nur für den lokalen Spieler.
4. Ein anderes Ziel heilen sowie Heilung von einer anderen Person erhalten. Erwartung: getrennte Richtungen.
5. Selbstheilung ausführen. Erwartung: genau eine Zeile „Selbstheilung“, sichtbar bei beiden Heilungsfiltern.

## DoT-/HoT-Test

1. Einen normalen DoT auf eine Puppe setzen und mehrere Ticks abwarten. Erwartung bei `StatusId == 0`: kein ausgehender Wert wird dir zugerechnet; der Diagnosezähler kann steigen. Das ist beabsichtigtes Fail-closed-Verhalten.
2. Einen Bodeneffekt mit expliziter Status-/Source-ID auf ein und mehrere Ziele testen. Erwartung: DoT-/HoT-Name, Status-Icon, eindeutige Zielzahl, Gesamtsumme und Tickzahl stimmen mit den Rohwerten überein.
3. Zwei verschiedene explizit zuordenbare DoTs innerhalb eines Fensters von derselben Quelle. Erwartung: „Mehrere DoTs“ mit korrekter Aufschlüsselung.
4. Einen gegnerischen DoT erhalten. Erwartung: „Schaden erhalten“ auch dann, wenn die Quelle nicht mehr auflösbar ist.
5. HoT auf dich, auf ein anderes Ziel und HoT einer anderen Person auf dich testen. Erwartung: Self-Heal einmal; gewirkt/erhalten korrekt.
6. Einen normalen Ziel-Gesamttick mit einer gleichzeitig aktiven fremden DoT-/HoT-Quelle beobachten. Erwartung: weder der Gesamtbetrag noch ein geschätzter Teil wird als dein ausgehender Wert gezeigt.

## Kontext und Robustheit

1. Während eines Ereignisses einen sichtbaren Buff und Debuff tragen. Zeilendetail muss Icon, lokalisierten Namen, Restzeit, Quelle und Beschreibung zeigen.
2. Einen Status während eines Tick-Fensters auslaufen lassen. Erwartung: `N/M Ticks` und erste/letzte Restzeit.
3. Pet/Fairy-Schaden und -Heilung testen. Erwartung: nur bei `OwnerId` zum lokalen Spieler als „gewirkt“.
4. 5.000 Zeilen erzeugen. Erwartung: bounded Verlauf, wiederverwendete unveränderte Views, flüssiges Scrollen, Queue-Drops weiterhin 0.
5. In Wolves' Den, Crystalline Conflict oder Frontline wechseln. Erwartung: Header „PvP-Erfassung läuft“; direkter eigener/erhaltener Schaden und eigene/erhaltene Heilung erscheinen weiterhin nur für den lokalen Spieler beziehungsweise sicher zugeordnete Begleiter. Ereignisse ausschließlich zwischen anderen Spielern bleiben unsichtbar.
6. Im PvP Self-Heal, eingehenden DoT/HoT sowie – sofern der Client eine explizite Status-/Source-ID liefert – einen ausgehenden DoT/HoT prüfen. Erwartung: Self-Heal genau einmal; dieselben Bündelungs- und Fail-closed-Regeln wie im PvE; Buff-/Debuff-Kontext vorhanden.
7. PvP betreten, verlassen und erneut betreten. Erwartung: keine Queue-Drops, keine Duplikate und kein Aussetzen nach dem Zonenwechsel.
8. Plugin entladen und neu laden. Erwartung: keine doppelten Events und keine zurückgebliebenen Hooks.

## Abnahmekriterium

Erst wenn alle relevanten Zeilen gegen sichtbare In-Game-Werte oder einen kontrollierten Rohereignis-Dump verglichen wurden, darf die Adapterebene für den aktuellen Patch als live bestätigt gelten. Abweichungen zuerst mit `/pclog status`, Dalamud-Log und einem reproduzierbaren Einzelszenario festhalten.
