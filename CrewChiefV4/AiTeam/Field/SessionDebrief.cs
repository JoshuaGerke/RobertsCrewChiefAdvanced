using System;
using System.Collections.Generic;
using System.Linq;

namespace CrewChiefV4.AiTeam.Field
{
    /// <summary>
    /// Zusammenfassung in der Box nach Training und Quali (Rob 21.11.2026: „Wo bleibt die Zusammenfassung nach dem Practice …
    /// Setz um, was wir trainiert haben“; nach der Quali: „wie viel ich verloren habe auf die vorderen drei, wie weit weg von den
    /// Top 5 oder Top 1“). Nur Gemessenes aus dem Lagebild und dem Spritgedächtnis; gestrichene Zeiten werden als solche genannt.
    /// </summary>
    internal static class SessionDebrief
    {
        internal const int Variants = 8;

        /// <summary>Ist Rob in dieser Session gefahren (Runde, Rundenzeit oder mehr als Schritttempo)? Ohne das gibt es keine Bilanz.</summary>
        internal static bool PlayerDrove(FieldCarView p) =>
            p != null && (p.CompletedLaps > 0 || p.LapsTimed > 0 || !float.IsNaN(p.FastestAnyLap) || p.TopSpeed > 15f);

        private static string Gap(float s) => RadioLanguage.Num(s, "0.0") + RadioLanguage.Get("active_race_observer.seconds");

        /// <summary>
        /// RaceRoom Hockenheim 23.11. (Rob nach dem Ziel): „Die ersten drei mit Namen, die Zeitabstände … die Höchstgeschwindigkeit auf
        /// den Geraden kein einziges Mal erwähnt.“ Rennbilanz nach der Zielflagge: Podium mit Namen und Abständen (nur wenn gleiche
        /// Runde und gemessen), eigener Platz gegen den Startplatz, Überholmanöver auf der Strecke, schnellste Rennrunde mit Namen,
        /// die eigene Bestzeit mit Rang und das Höchsttempo gegen das schnellste Auto im Feld.
        /// </summary>
        /// <param name="speedometerKmh">Arbeitsmappe 0.51, A1: Robs Sitzungshöchstwert nach Tacho (NaN = unbekannt).</param>
        internal static string ComposeRace(FieldView v, string driverName, IReadOnlyList<ChronicleEntry> chronicle, int variant,
            float speedometerKmh = float.NaN, SessionBestMemory remembered = null)
        {
            chronicle = chronicle ?? new List<ChronicleEntry>();
            int startPlace = chronicle.Where(e => e.Kind == ChronicleKind.Grid && e.Position > 0).Select(e => e.Position).FirstOrDefault();
            int passesMade = chronicle.Count(e => e.Kind == ChronicleKind.PositionGained && e.Detail == ChronicleRecorder.OnTrack);
            int passesLost = chronicle.Count(e => e.Kind == ChronicleKind.PositionLost && e.Detail == ChronicleRecorder.OnTrack);
            if (v?.Player == null || v.Session != FieldSession.Race || v.Cars == null) return null;
            var p = v.Player;
            int vv = Math.Abs(variant) % Variants;
            string name = string.IsNullOrWhiteSpace(driverName) ? "Rob" : driverName.Trim();
            var cls = v.Cars.Where(c => c.ClassId == p.ClassId).ToList();
            int Own(FieldCarView c) => c.PlaceClass > 0 ? c.PlaceClass : c.Place;
            // 0.48 (LMU 05.12.): „Gewonnen hat Daniel Dias#3584“ – Online-Kennungen spricht kein Ingenieur mit.
            string N(FieldCarView c) => RadioPhraseCatalog.SafeRivalName(c?.Name);
            // Platz an Robs eigener Ziellinie (Chronik) vor dem Live-Feld, das nach dem Ziel noch umsortiert (AMS2 Buenos Aires 04.12.).
            int linePlace = chronicle.Where(e => e.Kind == ChronicleKind.Finish && e.Detail == ChronicleRecorder.AtOwnLine && e.Position > 0)
                .Select(e => e.Position).LastOrDefault();
            int place = linePlace > 0 ? linePlace : Own(p);
            var parts = new List<string>();
            parts.Add(string.Format(RadioLanguage.Culture, RadioVariants.At(vv, RadioLanguage.Pick("session_debrief.race_intro")), name));

            var podium = cls.Where(c => Own(c) >= 1 && Own(c) <= 3).OrderBy(Own).ToList();
            var winner = podium.FirstOrDefault(c => Own(c) == 1);
            if (winner != null && !string.IsNullOrWhiteSpace(N(winner)))
            {
                float GapToWinner(FieldCarView c)
                {
                    bool measured = c.CompletedLaps == winner.CompletedLaps && !float.IsNaN(c.GapS) && !float.IsNaN(winner.GapS) && winner.GapS - c.GapS > 0 &&
                        winner.GapS - c.GapS < 120;
                    return measured ? winner.GapS - c.GapS : float.NaN;
                }
                // AMS2 Buenos Aires 04.12.: „dahinter X mit 8,7, dann Y mit 6,6 Sekunden“ – der Dritte näher am Sieger als der Zweite.
                // Nach dem Ziel sind Live-Abstände nicht verlässlich; Abstände nur, wenn alle gemessen sind und mit dem Platz wachsen.
                var podiumGaps = podium.Where(c => Own(c) > 1).Select(GapToWinner).ToList();
                bool gapsTrusted = podiumGaps.Count > 0 && podiumGaps.All(g => !float.IsNaN(g));
                for (int i = 1; gapsTrusted && i < podiumGaps.Count; i++) if (!(podiumGaps[i] > podiumGaps[i - 1])) gapsTrusted = false;
                string Behind(FieldCarView c)
                {
                    if (string.IsNullOrWhiteSpace(N(c))) return null;
                    float g = gapsTrusted ? GapToWinner(c) : float.NaN;
                    return !float.IsNaN(g) ? N(c) + RadioLanguage.Get("session_debrief.at") + Gap(g) : N(c);
                }
                if (winner.IsPlayer)
                    parts.Add(RadioLanguage.Get("session_debrief.you_won_it"));
                else
                    parts.Add(RadioLanguage.Format("session_debrief.the_win_went_to", N(winner)));
                var rest = podium.Where(c => Own(c) > 1).Select(c => c.IsPlayer ? RadioLanguage.Get("session_debrief.you") + (Behind(c) is string b && b.Contains(" ") ? b.Substring(b.IndexOf(' ')) : "") : Behind(c))
                    .Where(x => x != null).ToList();
                if (rest.Count > 0)
                    parts.Add(RadioLanguage.Format("session_debrief.behind_podium", string.Join(RadioLanguage.Get("session_debrief.then_sep"), rest)));
            }

            bool endedInPit = linePlace <= 0 && p.Motion != CarMotion.Finished && AiTeamService.RetiredInPit(v);
            if (endedInPit)
            {
                // 0.53.3 (iRacing Summit Point 12.12.): Rob stand bei Zielflagge mit dem kaputten Auto in der Box; der Platz, den iRacing
                // danach zeigt, ist keine Zielankunft.
                string own = RadioLanguage.T("Das Rennen war für dich in der Box zu Ende", "Your race ended in the pits", "Tu carrera terminó en boxes");
                if (startPlace > 0) own += RadioLanguage.T(", gestartet warst du von " + startPlace, ", you started P" + startPlace, ", saliste " + startPlace + "º");
                parts.Add(own + ".");
            }
            else if (place > 0)
            {
                string own = RadioLanguage.Format("session_debrief.you_finished_p", place);
                // 0.53.2 (Donington 11.12.): „von 5 gestartet“ nach einem Start aus der Boxengasse.
                if (RaceStartLatch.LastRaceFromPitlane)
                    own += RadioLanguage.T(", aus der Boxengasse gestartet", ", from a pit lane start", ", saliendo desde boxes");
                else if (startPlace > 0 && startPlace != place)
                {
                    int d = startPlace - place;
                    own += d > 0
                        ? (d == 1
                            ? RadioLanguage.Format("session_debrief.from_p_gained_single", startPlace, d)
                            : RadioLanguage.Format("session_debrief.from_p_gained_plural", startPlace, d))
                        : RadioLanguage.Format("session_debrief.from_p", startPlace);
                }
                else if (startPlace == place) own += RadioLanguage.Get("session_debrief.where_you_started");
                if (passesMade > 0 || passesLost > 0)
                    own += RadioLanguage.Format("session_debrief.on_track_passes_made_passed_times", passesMade, passesLost);
                parts.Add(own + ".");
            }
            // LMU Sebring 23.11. (Rob): „Deine Bilanz war ziemlich schwach“ – der Boxenstopp fehlte.
            // 0.48 (LMU Paul Ricard 05.12.): „2 Boxenstopps“, einer war die Durchfahrtsstrafe. Durchfahrten zählen getrennt.
            int stops = chronicle.Count(e => e.Kind == ChronicleKind.OwnPit && e.Detail != ChronicleRecorder.DriveThrough);
            int driveThroughs = chronicle.Count(e => e.Kind == ChronicleKind.OwnPit && e.Detail == ChronicleRecorder.DriveThrough);
            string stopText = stops == 0 ? null : stops == 1 ? RadioLanguage.Get("session_debrief.one_pit_stop")
                : RadioLanguage.Format("session_debrief.pit_stops", stops);
            string driveText = driveThroughs == 0 ? null : driveThroughs == 1 ? RadioLanguage.Get("session_debrief.one_drive_through")
                : RadioLanguage.Format("session_debrief.drive_throughs", driveThroughs);
            if (stopText != null && driveText != null) parts.Add(stopText + RadioLanguage.Get("session_debrief.plus") + driveText + ".");
            else if (stopText != null) parts.Add(stopText + ".");
            else if (driveText != null) parts.Add(char.ToUpper(driveText[0]) + driveText.Substring(1) + ".");

            // Arbeitsmappe 0.51, A4 (iRacing Suzuka 07.12.): Live „Dariel Rodriguez 2:01,779“, in der Bilanz „Schnellste Rennrunde: Andres
            // Llopis, 2:02,279“ und „Deine beste: 2:02,665, Rang 2“ – gezählt wurde nur das zuletzt sichtbare Feld. Jetzt zählen alle
            // Bestzeiten, die die Crew in diesem Rennen gesehen hat; ein verschwundener Wagen nimmt seine Zeit nicht mit.
            var laps = (remembered != null ? remembered.Timesheet(v, true) : cls.Where(c => !float.IsNaN(c.BestLap) && c.BestLap > 0).OrderBy(c => c.BestLap).ToList())
                .Where(c => !float.IsNaN(c.BestLap) && c.BestLap > 0).ToList();
            if (laps.Count > 0)
            {
                var top = laps[0];
                if (top.IsPlayer)
                    parts.Add(RadioLanguage.Format("session_debrief.fastest_race_lap_is_yours", LocalAnswers.LapTime(top.BestLap)));
                else
                {
                    if (!string.IsNullOrWhiteSpace(N(top)))
                        parts.Add(RadioLanguage.Format("session_debrief.fastest_race_lap", N(top), LocalAnswers.LapTime(top.BestLap)));
                    if (!float.IsNaN(p.BestLap) && p.BestLap > 0)
                    {
                        int rank = laps.Count(c => !c.IsPlayer && c.BestLap < p.BestLap) + 1;
                        parts.Add(RadioLanguage.Format("session_debrief.your_best_p", LocalAnswers.LapTime(p.BestLap), rank));
                    }
                }
            }

            // Arbeitsmappe 0.51, A1 (Suzuka 07.12.: „Höchsttempo: du 277 km/h, Rang 5“, Tacho 235,8): Robs Wert vom Tacho, Gegner nur
            // aus einem Lagebild, das bei Rob selbst stimmt. Sonst nennt die Bilanz nur Robs Höchsttempo ohne Rang.
            var board = TopSpeedBoard.Build(v, speedometerKmh, c => c.ClassId == p.ClassId && c.TopSpeed > 10);
            var speeds = board.Ranked;
            int speedRank = board.Rank;
            if (!board.FieldTrusted && board.MineFromSpeedometer && board.Mine > 36)
            {
                string kmh = RadioLanguage.Num(board.Mine, "0");
                parts.Add(RadioLanguage.Format("session_debrief.your_top_speed_km_h", kmh));
            }
            else if (speedRank > 0 && speeds.Count >= 3)
            {
                string kmh = RadioLanguage.Num(board.Mine, "0");
                var fast = speeds[0].Car;
                if (speedRank == 1)
                    parts.Add(RadioLanguage.Format("session_debrief.top_speed_km_h_fastest_car", kmh));
                else if (!string.IsNullOrWhiteSpace(N(fast)))
                {
                    string theirs = RadioLanguage.Num(speeds[0].Kmh, "0");
                    parts.Add(RadioLanguage.Format("session_debrief.top_speed_you_km_h_p", kmh, speedRank, N(fast), theirs));
                }
            }
            string story = Story(chronicle, vv);
            if (story != null) parts.Insert(Math.Min(parts.Count, 3), story);
            bool good = place > 0 && (place <= 3 || startPlace > 0 && place < startPlace);
            parts.Add(RadioVariants.At(vv + 2, good ? CloseGood() : CloseTough()));
            return string.Join(" ", parts);
        }

        /// <summary>Kleiner Rennbericht aus der Chronik: der Zweikampf des Rennens oder das letzte gelungene Manöver, dazu Kontakte und Strafen.</summary>
        internal static string Story(IReadOnlyList<ChronicleEntry> chronicle, int variant)
        {
            if (chronicle == null || chronicle.Count == 0) return null;
            int vv = Math.Abs(variant) % Variants;
            var swaps = chronicle.Where(e => (e.Kind == ChronicleKind.PositionGained || e.Kind == ChronicleKind.PositionLost) && e.Detail == ChronicleRecorder.OnTrack &&
                e.Subject != null).ToList();
            var duel = swaps.GroupBy(e => e.SubjectKey ?? e.Subject).Select(g => new { Name = g.Last().Subject, Count = g.Count() })
                .Where(g => g.Count >= 2).OrderByDescending(g => g.Count).FirstOrDefault();
            var parts = new List<string>();
            if (duel != null)
            {
                string n = duel.Name, c = duel.Count.ToString();
                parts.Add(string.Format(RadioLanguage.Culture, RadioVariants.At(vv, RadioLanguage.Pick("session_debrief.duel_of_the_race")), n, c));
            }
            else
            {
                var pass = chronicle.LastOrDefault(e => e.Kind == ChronicleKind.PositionGained && e.Detail == ChronicleRecorder.OnTrack && e.Subject != null);
                if (pass != null)
                {
                    string n = pass.Subject, l = (pass.Lap + 1).ToString();
                    parts.Add(string.Format(RadioLanguage.Culture, RadioVariants.At(vv, RadioLanguage.Pick("session_debrief.pass_of_the_race")), n, l));
                }
            }
            int contacts = chronicle.Count(e => e.Kind == ChronicleKind.Contact);
            int penalties = chronicle.Count(e => e.Kind == ChronicleKind.Penalty);
            if (contacts > 0 || penalties > 0)
            {
                var bits = new List<string>();
                if (contacts > 0) bits.Add(RadioLanguage.Format(contacts == 1 ? "session_debrief.contact_single" : "session_debrief.contact_plural", contacts));
                if (penalties > 0) bits.Add(RadioLanguage.Format(penalties == 1 ? "session_debrief.penalty_single" : "session_debrief.penalty_plural", penalties));
                parts.Add(RadioLanguage.Get("session_debrief.also") + string.Join(RadioLanguage.Get("top_speed_watch.and"), bits) + ".");
            }
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }

        /// <summary>Motivation fürs nächste Rennen nach einem guten Ergebnis (Podium oder Plätze gewonnen), acht Formulierungen.</summary>
        internal static string[] CloseGood() => RadioLanguage.Pick("session_debrief.strong_drive_that_s_how_we");

        /// <summary>Motivation fürs nächste Rennen nach einem schwierigen Rennen, acht Formulierungen.</summary>
        internal static string[] CloseTough() => RadioLanguage.Pick("session_debrief.chin_up_we_ll_get_it");

        internal static string Compose(FieldView v, string driverName, float fuelPerLap, int fuelLaps, int variant, float ownValidBest = float.NaN,
            SessionBestMemory remembered = null, float speedometerKmh = float.NaN, float ownAnyBest = float.NaN)
        {
            if (v?.Player == null || v.Session != FieldSession.Practice && v.Session != FieldSession.Qualify && v.Session != FieldSession.Warmup) return null;
            var p = v.Player;
            int vv = Math.Abs(variant) % Variants;
            bool quali = v.Session == FieldSession.Qualify;
            string name = string.IsNullOrWhiteSpace(driverName) ? "Rob" : driverName.Trim();
            var parts = new List<string>();
            string[] intro = RadioLanguage.Pick(quali ? "session_debrief.quali_intro" : "session_debrief.practice_intro");
            parts.Add(string.Format(RadioLanguage.Culture, RadioVariants.At(vv, intro), name));

            bool valid = !float.IsNaN(p.BestLap);
            float mine = valid ? p.BestLap : p.FastestAnyLap;
            // iRacing MX-5 28.11.: „Deine schnellste Runde war 2:09,619, leider gestrichen“ – gültig war eine 2:08,518. Das Lagebild hatte
            // die Bestzeit noch nicht; die gemessene gültige Bestzeit der Session gilt vor dem Lagebild.
            if (ownValidBest > 10 && (!valid || ownValidBest < p.BestLap - FieldFacts.SameTimeS)) { valid = true; mine = ownValidBest; }
            // 0.52 (iRacing Le Mans Bugatti 09.12., Lone Qualify): „Eine gezeitete Runde hatten wir nicht“ – die Crew hatte Robs 1:31,666
            // selbst gemessen, das Lagebild aber keine Bestzeit des Spielers. Eine selbst gemessene Runde ist nie „keine Runde“.
            // Ob iRacing sie gewertet hat, wissen wir dann nicht: Zeit ja, „gestrichen“ oder ein Rang nein.
            bool measuredOnly = false;
            if (float.IsNaN(mine) && ownAnyBest > 10) { mine = ownAnyBest; measuredOnly = true; }
            // RaceRoom Laguna 27.11.: im Mehrklassenfeld Rang und Rückstand in der eigenen Klasse, gleiche Zeit (5 ms) ist kein Rückstand.
            bool multi = FieldFacts.Multiclass(v) && p.ClassId >= 0;
            // 0.50 (iRacing Suzuka 06.12.): „Deine Bestzeit 2:04,582, das ist Rang 1“ – Rob war P9, Ben hatte selbst vorher Carter Kerr2 mit
            // 2:02,988 gemeldet. Beim Bilanzzeitpunkt hatte iRacing die Bestzeiten schon gelöscht. Die Zeitenliste ergänzt jetzt, was die
            // Crew in dieser Session gesehen hat; ein Rang 1 ist nur möglich, wenn keine gesehene Zeit schneller war.
            var timed = remembered != null ? remembered.Timesheet(v, true) : FieldFacts.Timesheet(v, true);
            string inClass = multi ? RadioLanguage.Get("active_race_observer.in_your_class") : "";
            // Mantorp 22.11.: eine gestrichene „Runde“ von 28 s war ein Rundenstück und hieß dann „gültig Rang 1“. Eine gestrichene Zeit
            // zählt nur, wenn sie eine ganze Runde sein kann: nicht unter der Streckenlänge bei Höchstschnitt und nicht 10 % unter der Feldbestzeit.
            if (!valid && !float.IsNaN(mine) && (!FieldPicture.PlausibleLap(mine, v.TrackLength) || timed.Count > 0 && mine < timed[0].BestLap * .9f))
                mine = float.NaN;
            if (!float.IsNaN(mine))
            {
                string t = LocalAnswers.LapTime(mine);
                int rank = FieldFacts.RankOf(timed, mine);
                // 0.49 (iRacing Road America 06.12.): „Deine Bestzeit 1:28,699, das ist Rang 1“ – Rob stand auf Platz 8. Beim Sessionwechsel
                // hatte iRacing die Bestzeiten aller Wagen schon gelöscht, die Zeitenliste war leer. Ohne Zeiten der anderen kein Rang aus
                // der Liste: dann der Platz der Sim, sonst nur die Zeit.
                bool othersTimed = timed.Any(c => !c.IsPlayer) || v.Cars.Count(c => c != null && !c.IsPlayer) == 0;
                if (!othersTimed) rank = valid && FieldFacts.RealPlace(p.Place) && p.Place > 1 ? p.Place : 0;
                // Fehlen Zeiten in der Liste, zählt der Platz der Sim, wenn er schlechter ist (nie ein zu guter Rang).
                else if (valid && FieldFacts.RealPlace(p.Place) && p.Place > rank && timed.Count < p.Place) rank = p.Place;
                if (measuredOnly)
                {
                    rank = 0;
                    parts.Add(RadioLanguage.Format("session_debrief.your_fastest_measured_lap", t));
                }
                else if (rank <= 0)
                    parts.Add(valid ? RadioLanguage.Format("session_debrief.your_best", t)
                        : RadioLanguage.Format("session_debrief.your_fastest_lap_was_deleted_unfortunately", t));
                else parts.Add(valid
                    ? RadioLanguage.Format("session_debrief.your_best_that_s_p", t, rank, inClass)
                    : RadioLanguage.Format("session_debrief.your_fastest_lap_was_deleted_unfortunately_2", t, rank, inClass));
                if (othersTimed && timed.Count > 0 && rank > 1)
                {
                    var gaps = new List<string>();
                    gaps.Add(RadioLanguage.Format("session_debrief.to_the_top", Gap(mine - timed[0].BestLap)));
                    // 0.53 (iRacing Donington 11.12., Training): „Rang 14 … 0,2 Sekunden auf Platz 3, 0,0 Sekunden auf die Top 5“ – der
                    // Rang kam von iRacing, die Zeitenliste kannte nur einen Teil des Feldes, und Platz 5 der Liste war Rob selbst.
                    // Abstände auf Platz 3 und die Top 5 nur, wenn die Liste Robs Rang trägt, und immer gegen die anderen Fahrer.
                    var others = timed.Where(c => !c.IsPlayer).ToList();
                    bool listHasRank = FieldFacts.RankOf(timed, mine) == rank;
                    if (listHasRank && rank > 3 && others.Count >= 3 && mine - others[2].BestLap >= .05f) gaps.Add(RadioLanguage.Format("session_debrief.to_p3", Gap(mine - others[2].BestLap)));
                    if (listHasRank && rank > 5 && others.Count >= 5 && mine - others[4].BestLap >= .05f) gaps.Add(RadioLanguage.Format("session_debrief.to_the_top_five", Gap(mine - others[4].BestLap)));
                    parts.Add(RadioLanguage.Get("session_debrief.gap") + string.Join(", ", gaps) + ".");
                }
            }
            else parts.Add(RadioLanguage.Get("session_debrief.we_didn_t_get_a_timed"));

            // Topspeed im Mehrklassenfeld nur gegen die eigene Klasse (Laguna 27.11.: „nur Rang 10“ gegen schnellere Klassen).
            // Arbeitsmappe 0.51, A1: Robs Wert vom Tacho; ein Rang nur, wenn das Lagebild bei Rob selbst stimmt.
            var board = TopSpeedBoard.Build(v, speedometerKmh, c => !multi || c.ClassId == p.ClassId);
            var fastest = board.Ranked;
            int speedRank = board.FieldTrusted ? board.Rank : 0;
            // iRacing MX-5 28.11.: ohne gezeitete Runde („nur Rang 6, früher ans Gas“) stammt der Topspeed aus Out-Laps – kein Urteil.
            if (speedRank > 0 && fastest.Count >= 5 && !float.IsNaN(mine))
            {
                string kmh = RadioLanguage.Num(board.Mine, "0");
                if (speedRank <= 3)
                    parts.Add(RadioLanguage.Format("session_debrief.you_re_strong_on_the_straights", kmh, speedRank));
                else if (speedRank > fastest.Count * 2 / 3)
                    parts.Add(RadioLanguage.Format("session_debrief.short_on_top_speed_km_h", kmh, speedRank));
            }
            if (fuelPerLap > 0 && fuelLaps > 0)
            {
                string l = RadioLanguage.Num(fuelPerLap, "0.0");
                parts.Add(fuelLaps >= 3
                    ? RadioLanguage.Format("session_debrief.fuel_litres_a_lap_measured_over", l, fuelLaps)
                    : RadioLanguage.Format("session_debrief.fuel_roughly_litres_a_lap_only", l));
            }
            string[] close = quali
                ? RadioLanguage.Pick("session_debrief.now_the_race_clean_start_then")
                : RadioLanguage.Pick("session_debrief.put_what_we_practised_into_the");
            parts.Add(RadioVariants.At(vv + 1, close));
            return string.Join(" ", parts);
        }
    }

    /// <summary>
    /// 0.50 (iRacing Suzuka 06.12.): Bestzeiten, die die Crew in der laufenden Session gesehen hat, je Fahrer. iRacing löscht die
    /// Zeiten beim Sessionwechsel, bevor die Bilanz kommt; ohne dieses Gedächtnis hieß P9 „Rang 1“.
    /// </summary>
    internal sealed class SessionBestMemory
    {
        private readonly object gate = new object();
        private string key;
        private readonly Dictionary<string, FieldCarView> best = new Dictionary<string, FieldCarView>(StringComparer.OrdinalIgnoreCase);

        internal static string KeyOf(FieldView v) => v == null ? null : v.Sim + "|" + v.Track + "|" + v.Session + "|" + v.TimeDuration + "|" + v.SessionLaps;

        /// <summary>Merkt die gemessenen Bestzeiten aus einem Lagebild; ein neuer Sessionschlüssel beginnt von vorn.</summary>
        internal void Observe(FieldView v)
        {
            if (v?.Cars == null || v.Session == FieldSession.Unknown) return;
            string k = KeyOf(v);
            lock (gate)
            {
                if (k != key) { key = k; best.Clear(); }
                foreach (var c in v.Cars)
                {
                    if (c == null || string.IsNullOrWhiteSpace(c.Name) || float.IsNaN(c.BestLap) || c.BestLap <= 0) continue;
                    if (!FieldPicture.PlausibleLap(c.BestLap, v.TrackLength)) continue;
                    if (best.TryGetValue(c.Name, out var had) && had.BestLap <= c.BestLap) continue;
                    best[c.Name] = new FieldCarView { Name = c.Name, ClassId = c.ClassId, IsPlayer = c.IsPlayer, BestLap = c.BestLap, Slot = c.Slot };
                }
            }
        }

        internal int Count { get { lock (gate) return best.Count; } }

        /// <summary>Zeitenliste aus dem Lagebild, ergänzt um die gesehenen Bestzeiten derselben Session (schnellere gewinnen).</summary>
        internal List<FieldCarView> Timesheet(FieldView v, bool ownClassOnly)
        {
            var live = FieldFacts.Timesheet(v, ownClassOnly);
            var p = v?.Player;
            if (p == null) return live;
            lock (gate)
            {
                if (KeyOf(v) != key || best.Count == 0) return live;
                bool cls = ownClassOnly && p.ClassId >= 0 && (FieldFacts.Multiclass(v) || best.Values.Select(c => c.ClassId).Where(c => c >= 0).Distinct().Count() > 1);
                var merged = new Dictionary<string, FieldCarView>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in live) if (!string.IsNullOrWhiteSpace(c.Name)) merged[c.Name] = c;
                foreach (var c in best.Values)
                {
                    if (cls && c.ClassId != p.ClassId) continue;
                    if (!merged.TryGetValue(c.Name, out var had) || had.BestLap > c.BestLap + FieldFacts.SameTimeS)
                        merged[c.Name] = had == null ? c : new FieldCarView { Name = had.Name, ClassId = had.ClassId, IsPlayer = had.IsPlayer, BestLap = c.BestLap, Slot = had.Slot };
                }
                foreach (var c in live) if (string.IsNullOrWhiteSpace(c.Name)) merged["#" + c.Slot] = c;
                return merged.Values.OrderBy(c => c.BestLap).ToList();
            }
        }
    }
}
