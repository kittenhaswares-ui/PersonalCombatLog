# Architektur

## Datenfluss

1. Zwei aktuelle FFXIVClientStructs-Hooks sehen direkte Action Effects sowie Actor-Control-Kategorien `0x604` (HoT) und `0x605` (DoT).
2. Die Detours kopieren ausschließlich primitive Rohwerte und rufen das Original exakt einmal auf. Sie lesen keine Lumina-Daten, Statuslisten oder UI-Objekte.
3. Eine auf 8.192 Einträge begrenzte Queue entkoppelt die Hooks. Pro Framework-Update werden höchstens 4.096 Rohpakete und höchstens ungefähr 3 ms Verarbeitungszeit zugelassen, damit ein Rückstau keinen ganzen Frame monopolisiert.
4. Auf dem Dalamud-Framework-Thread werden Akteure, Eigentümer, lokalisierte Namen, Spiel-Icons und der lokale Status-Snapshot aufgelöst.
5. Die unabhängigen direkten Effekt-Flags `FromTarget` und `AtSource` werden vor dem persönlichen Filter auf ihre logische Quelle und ihr logisches Ziel abgebildet. `PersonalScopeClassifier` verwirft danach alles außerhalb der vier persönlichen Kanäle. Begleiter gelten nur bei nachweisbarer `OwnerId`-Kette als eigen.
6. `PersonalEventStore` speichert direkte Ereignisse einzeln und bündelt explizit als periodisch gekennzeichnete Ereignisse nach `(Schaden/Heilung, Richtung, Quelle)` in einem monotonen, halboffenen Fenster `[Start, Start + Dauer)`.
7. Das ImGui-Fenster liest unveränderliche, pro geänderter Zeile neu berechnete und sonst wiederverwendete Views. Ein späterer Floating-Text-Renderer kann denselben Store konsumieren, ohne einen zweiten Parser zu bauen.

## Tick-Zuordnung

Der Actor-Control-Tick liefert Ziel, Status-ID, Betrag und ein Source-Feld, aber nicht immer eine eindeutig zuordenbare Einzelquelle. Viele normale DoT-/HoT-Ticks kommen mit `StatusId == 0` als Ziel-Gesamtsumme über mehrere Quellen. In diesem Fall verwirft das Plugin die ausgehende Richtung selbst dann, wenn das Source-Feld auf den lokalen Spieler zeigt: Der Betrag könnte fremde Anteile enthalten.

Als „gewirkt“ zählt ein periodischer Tick nur, wenn dasselbe Paket eine nichtleere Status-ID und eine explizite Source-ID trägt und diese Source der lokale Spieler oder ein sicher zugeordneter Begleiter ist. Es gibt keine spätere Rekonstruktion aus einer veränderlichen Statusliste.

Bei einem Tick auf dem lokalen Spieler ist die Richtung „erhalten“ schon durch das Ziel sicher. Eine fehlende Einzelquelle bleibt dann als „Quelle nicht einzeln ausgewiesen“ sichtbar; normale aggregierte HoTs werden damit nicht fälschlich als natürliche Regeneration verworfen.

## Status-Kontext

Status-Snapshots enthalten nur Status-Sheet-Zeilen mit sichtbarem Icon und nichtleerem Namen. Der Sheet-Wert `StatusCategory` trennt Buff, Debuff und „Weitere“. Für ein Tick-Aggregat zählt der Store, bei wie vielen enthaltenen Ticks jeder `(StatusId, SourceId)`-Status sichtbar war und zeigt `N/M` sowie erste/letzte Restzeit.

Die Erfassung ist bewusst als Best-effort-Kontext bezeichnet: Statusauflösung passiert beim nächsten Framework-Update nach dem nativen Effekt. Der Snapshot darf nicht als Kausalitätsbeweis interpretiert werden.

## Sicherheit und Lebenszyklus

- Originalfunktionen werden in jedem Detour exakt einmal über die entladesichere Original-Delegate aufgerufen.
- Queue-Überlauf verwirft neue Rohereignisse und erhöht einen sichtbaren Diagnosezähler; er blockiert nie das Spiel.
- Alle Hooks und Framework-Callbacks werden beim Entladen entfernt.
- Fehler im Parser werden begrenzt protokolliert, damit ein wiederholter Fehler das Log nicht flutet.
- PvE und PvP durchlaufen denselben persönlichen Filter und dieselbe begrenzte Queue. Der PvP-Zustand ändert nur die sichtbare Modus-Anzeige; er sperrt, leert oder erweitert die Erfassung nicht.
- Der Hook-Guard blockiert weiterhin ausschließlich vor vollständig erfolgreichem Start sowie während Entladen/Dispose. Dadurch gelangen weder halbinitialisierte noch verspätete Ereignisse nach dem Entladen in den Store.
- Keine Kampfverlaufsdatei und keine Netzwerk-, Aktions-, Ziel-, Cooldown- oder Animations-Lock-Schreibzugriffe. Nur die normalen Dalamud-Plugin-Einstellungen werden gespeichert.
