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

        private static string Gap(float s) => RadioLanguage.Num(s, "0.0") + RadioLanguage.T(" Sekunden", " seconds", " segundos");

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
            parts.Add(RadioVariants.At(vv, RadioLanguage.Pick(
                new[] { name + ", das Rennen in Zahlen.", "So, " + name + ", die Rennbilanz.", name + ", kurz zum Rennen.", name + ", hier die Auswertung vom Rennen.", "Rennen vorbei, " + name + ". Die Bilanz.", name + ", die Zusammenfassung vom Rennen.", "Flagge ist gefallen, " + name + ". Hier der Rückblick.", name + ", lass uns kurz aufs Rennen schauen." },
                new[] { name + ", the race in numbers.", "Right, " + name + ", race review.", name + ", quick word on the race.", name + ", here's the race debrief.", "Race over, " + name + ". The summary.", name + ", the race summary.", "Flag's dropped, " + name + ". Here's the look back.", name + ", let's take a quick look at the race." },
                new[] { name + ", la carrera en cifras.", "Bien, " + name + ", balance de la carrera.", name + ", un momento sobre la carrera.", name + ", aquí el resumen de la carrera.", "Carrera terminada, " + name + ". El balance.", name + ", el resumen de la carrera.", "Bandera bajada, " + name + ". Aquí el repaso.", name + ", echemos un vistazo a la carrera." })));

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
                string GapPart(FieldCarView c)
                {
                    float g = gapsTrusted ? GapToWinner(c) : float.NaN;
                    return !float.IsNaN(g) ? RadioLanguage.T(" mit " , " at ", " a ") + Gap(g) : "";
                }
                string Behind(FieldCarView c) => string.IsNullOrWhiteSpace(N(c)) ? null : N(c) + GapPart(c);
                if (winner.IsPlayer)
                    parts.Add(RadioLanguage.T("Du hast gewonnen!", "You won it!", "¡Has ganado!"));
                else
                    parts.Add(RadioLanguage.T("Gewonnen hat " + N(winner) + ".", "The win went to " + N(winner) + ".", "Ganó " + N(winner) + "."));
                // 0.53.7 (RaceRoom Red Bull Ring 20.12.): „dann du Gerke“ – der Abstand wurde ab dem ersten Leerzeichen aus Robs Namen geschnitten.
                var rest = podium.Where(c => Own(c) > 1).Select(c => c.IsPlayer ? RadioLanguage.T("du", "you", "tú") + GapPart(c) : Behind(c))
                    .Where(x => x != null).ToList();
                if (rest.Count > 0)
                    parts.Add(RadioLanguage.T("Dahinter " + string.Join(", dann ", rest) + ".", "Behind: " + string.Join(", then ", rest) + ".", "Detrás: " + string.Join(", luego ", rest) + "."));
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
                string own = RadioLanguage.T("Du bist Platz " + place, "You finished P" + place, "Terminaste " + place + "º");
                // 0.53.2 (Donington 11.12.): „von 5 gestartet“ nach einem Start aus der Boxengasse.
                if (RaceStartLatch.LastRaceFromPitlane)
                    own += RadioLanguage.T(", aus der Boxengasse gestartet", ", from a pit lane start", ", saliendo desde boxes");
                else if (startPlace > 0 && startPlace != place)
                {
                    int d = startPlace - place;
                    own += d > 0
                        ? RadioLanguage.T(", von " + startPlace + " gestartet, " + d + (d == 1 ? " Platz" : " Plätze") + " gewonnen", ", from P" + startPlace + ", " + d + (d == 1 ? " place" : " places") + " gained", ", saliendo " + startPlace + "º, " + d + (d == 1 ? " puesto" : " puestos") + " ganados")
                        : RadioLanguage.T(", von " + startPlace + " gestartet", ", from P" + startPlace, ", saliendo " + startPlace + "º");
                }
                else if (startPlace == place) own += RadioLanguage.T(", wie gestartet", ", where you started", ", donde saliste");
                if (passesMade > 0 || passesLost > 0)
                    own += RadioLanguage.T(". Auf der Strecke " + passesMade + " Überholmanöver, " + passesLost + " Mal überholt worden",
                        ". On track " + passesMade + " passes made, passed " + passesLost + " times",
                        ". En pista " + passesMade + " adelantamientos, te adelantaron " + passesLost + " veces");
                parts.Add(own + ".");
            }
            string lead = endedInPit ? null : Lead(chronicle, place, vv);
            if (lead != null) parts.Add(lead);
            // LMU Sebring 23.11. (Rob): „Deine Bilanz war ziemlich schwach“ – der Boxenstopp fehlte.
            // 0.48 (LMU Paul Ricard 05.12.): „2 Boxenstopps“, einer war die Durchfahrtsstrafe. Durchfahrten zählen getrennt.
            int stops = chronicle.Count(e => e.Kind == ChronicleKind.OwnPit && e.Detail != ChronicleRecorder.DriveThrough);
            int driveThroughs = chronicle.Count(e => e.Kind == ChronicleKind.OwnPit && e.Detail == ChronicleRecorder.DriveThrough);
            string stopText = stops == 0 ? null : stops == 1 ? RadioLanguage.T("Ein Boxenstopp", "One pit stop", "Una parada en boxes")
                : RadioLanguage.T(stops + " Boxenstopps", stops + " pit stops", stops + " paradas en boxes");
            string driveText = driveThroughs == 0 ? null : driveThroughs == 1 ? RadioLanguage.T("eine Durchfahrtsstrafe", "one drive-through", "un drive-through")
                : RadioLanguage.T(driveThroughs + " Durchfahrtsstrafen", driveThroughs + " drive-throughs", driveThroughs + " drive-through");
            if (stopText != null && driveText != null) parts.Add(stopText + RadioLanguage.T(", dazu ", ", plus ", ", más ") + driveText + ".");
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
                    parts.Add(RadioLanguage.T("Die schnellste Rennrunde gehört dir: " + LocalAnswers.LapTime(top.BestLap) + ".", "Fastest race lap is yours: " + LocalAnswers.LapTime(top.BestLap) + ".", "La vuelta rápida es tuya: " + LocalAnswers.LapTime(top.BestLap) + "."));
                else
                {
                    if (!string.IsNullOrWhiteSpace(N(top)))
                        parts.Add(RadioLanguage.T("Schnellste Rennrunde: " + N(top) + ", " + LocalAnswers.LapTime(top.BestLap) + ".", "Fastest race lap: " + N(top) + ", " + LocalAnswers.LapTime(top.BestLap) + ".", "Vuelta rápida: " + N(top) + ", " + LocalAnswers.LapTime(top.BestLap) + "."));
                    if (!float.IsNaN(p.BestLap) && p.BestLap > 0)
                    {
                        int rank = laps.Count(c => !c.IsPlayer && c.BestLap < p.BestLap) + 1;
                        parts.Add(RadioLanguage.T("Deine beste: " + LocalAnswers.LapTime(p.BestLap) + ", Rang " + rank + ".", "Your best: " + LocalAnswers.LapTime(p.BestLap) + ", P" + rank + ".", "Tu mejor: " + LocalAnswers.LapTime(p.BestLap) + ", puesto " + rank + "."));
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
                parts.Add(RadioLanguage.T("Dein Höchsttempo: " + kmh + " km/h.", "Your top speed: " + kmh + " km/h.", "Tu velocidad punta: " + kmh + " km/h."));
            }
            else if (speedRank > 0 && speeds.Count >= 3)
            {
                string kmh = RadioLanguage.Num(board.Mine, "0");
                var fast = speeds[0].Car;
                if (speedRank == 1)
                    parts.Add(RadioLanguage.T("Höchsttempo: " + kmh + " km/h, das schnellste Auto im Feld.", "Top speed: " + kmh + " km/h, fastest car in the field.", "Velocidad punta: " + kmh + " km/h, el más rápido del grupo."));
                else if (!string.IsNullOrWhiteSpace(N(fast)))
                {
                    string theirs = RadioLanguage.Num(speeds[0].Kmh, "0");
                    parts.Add(RadioLanguage.T("Höchsttempo: du " + kmh + " km/h, Rang " + speedRank + ". Am schnellsten war " + N(fast) + " mit " + theirs + ".",
                        "Top speed: you " + kmh + " km/h, P" + speedRank + ". Quickest was " + N(fast) + " at " + theirs + ".",
                        "Velocidad punta: tú " + kmh + " km/h, puesto " + speedRank + ". El más rápido fue " + N(fast) + " con " + theirs + "."));
                }
            }
            string story = Story(chronicle, vv);
            if (story != null) parts.Insert(Math.Min(parts.Count, 3), story);
            bool good = place > 0 && (place <= 3 || startPlace > 0 && place < startPlace);
            parts.Add(RadioVariants.At(vv + 2, good ? CloseGood() : CloseTough()));
            return string.Join(" ", parts);
        }

        /// <summary>
        /// Daytona 26.12.: Rob führte fünfeinhalb Minuten und verlor das Podest in der letzten Runde; die Bilanz sagte dazu nichts. Zeit an der Spitze ab
        /// einer Minute und ein Platz, der erst in der letzten Runde ging oder kam.
        /// </summary>
        internal static string Lead(IReadOnlyList<ChronicleEntry> chronicle, int place, int variant)
        {
            if (chronicle == null) return null;
            var moves = chronicle.Where(e => e.Position > 0 && (e.Kind == ChronicleKind.Grid || e.Kind == ChronicleKind.PositionGained || e.Kind == ChronicleKind.PositionLost))
                .OrderBy(e => e.Utc).ToList();
            var finish = chronicle.LastOrDefault(e => e.Kind == ChronicleKind.Finish);
            if (moves.Count == 0 || finish == null) return null;
            double led = 0;
            for (int i = 0; i < moves.Count; i++)
                if (moves[i].Position == 1) led += Math.Max(0, ((i + 1 < moves.Count ? moves[i + 1].Utc : finish.Utc) - moves[i].Utc).TotalSeconds);
            var parts = new List<string>();
            if (led >= 60 && !(place == 1 && moves.Count == 1))
            {
                int m = (int)Math.Round(led / 60);
                string t = m == 1 ? RadioLanguage.T("eine Minute", "a minute", "un minuto") : m + RadioLanguage.T(" Minuten", " minutes", " minutos");
                parts.Add(RadioVariants.At(variant, RadioLanguage.Pick(
                    new[] { "Rund " + t + " lang hast du das Rennen angeführt.", "Du warst etwa " + t + " lang ganz vorn, das kann dir keiner nehmen.", "Etwa " + t + " in Führung, richtig stark.", "Ungefähr " + t + " hast du von der Spitze aus das Tempo bestimmt." },
                    new[] { "You led the race for about " + t + ".", "About " + t + " out in front, nobody takes that away from you.", "Roughly " + t + " in the lead, really strong.", "For about " + t + " you set the pace from the front." },
                    new[] { "Lideraste la carrera unos " + t + ".", "Unos " + t + " en cabeza, eso no te lo quita nadie.", "Cerca de " + t + " líder, muy fuerte.", "Durante unos " + t + " marcaste el ritmo desde delante." })));
            }
            var lastLap = chronicle.LastOrDefault(e => e.Kind == ChronicleKind.LastLap);
            if (lastLap != null && place > 0)
            {
                int then = moves.LastOrDefault(e => e.Utc <= lastLap.Utc)?.Position ?? 0;
                if (then > 0 && then < place)
                    parts.Add(RadioLanguage.T("Platz " + then + " ging erst in der letzten Runde verloren, das tut weh.", "P" + then + " only went on the last lap, that hurts.", "La P" + then + " se fue en la última vuelta, eso duele."));
                else if (then > place)
                    parts.Add(RadioLanguage.T("Und in der letzten Runde noch von " + then + " auf " + place + ", bis zum Schluss gekämpft.", "And from P" + then + " to P" + place + " on the last lap, fighting to the end.", "Y en la última vuelta de P" + then + " a P" + place + ", luchando hasta el final."));
            }
            return parts.Count == 0 ? null : string.Join(" ", parts);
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
                parts.Add(RadioVariants.At(vv, RadioLanguage.Pick(
                    new[] { "Dein Zweikampf des Rennens: " + n + ", " + c + " Platzwechsel.", "Das Duell mit " + n + " war das Highlight, " + c + " Mal ging es hin und her.", n + " und du, " + c + " Platzwechsel, richtig Racing.", "Mit " + n + " hast du " + c + " Mal die Plätze getauscht, starker Kampf.", "Das Rennen hieß " + n + " gegen dich: " + c + " Platzwechsel.", "Mit " + n + " war richtig was los: " + c + " Platzwechsel.", "Hin und her mit " + n + ", " + c + " Mal. Das war Racing!", "Der große Kampf des Tages: du gegen " + n + ", " + c + " Platzwechsel." },
                    new[] { "Your duel of the race: " + n + ", " + c + " position swaps.", "The fight with " + n + " was the highlight, " + c + " swaps back and forth.", n + " and you, " + c + " swaps, proper racing.", "You traded places with " + n + " " + c + " times, great battle.", "The race was " + n + " against you: " + c + " position swaps.", "Plenty going on with " + n + ": " + c + " position swaps.", "Back and forth with " + n + ", " + c + " times. That was racing!", "The big fight of the day: you against " + n + ", " + c + " swaps." },
                    new[] { "Tu duelo de la carrera: " + n + ", " + c + " cambios de posición.", "La pelea con " + n + " fue lo mejor, " + c + " cambios de posición.", n + " y tú, " + c + " cambios, carreras de verdad.", "Con " + n + " te cambiaste el puesto " + c + " veces, gran pelea.", "La carrera fue " + n + " contra ti: " + c + " cambios de posición.", "Con " + n + " hubo de todo: " + c + " cambios de posición.", "Ida y vuelta con " + n + ", " + c + " veces. ¡Eso es competir!", "La gran pelea del día: tú contra " + n + ", " + c + " cambios de posición." })));
            }
            else
            {
                var pass = chronicle.LastOrDefault(e => e.Kind == ChronicleKind.PositionGained && e.Detail == ChronicleRecorder.OnTrack && e.Subject != null);
                if (pass != null)
                {
                    string n = pass.Subject, l = (pass.Lap + 1).ToString();
                    parts.Add(RadioVariants.At(vv, RadioLanguage.Pick(
                        new[] { "Starker Moment: das Manöver gegen " + n + " in Runde " + l + ".", "Gut gemacht war der Angriff auf " + n + " in Runde " + l + ".", "Hängen bleibt dein Überholmanöver an " + n + ", Runde " + l + ".", "In Runde " + l + " hast du " + n + " sauber geschnappt.", "Bester Moment: Runde " + l + ", vorbei an " + n + ".", "Schönes Manöver in Runde " + l + " gegen " + n + ".", "Runde " + l + ": " + n + " überholt, das saß.", "Erinnerung des Tages: Runde " + l + ", sauber an " + n + " vorbei." },
                        new[] { "Strong moment: the move on " + n + " on lap " + l + ".", "Well done on the attack on " + n + " on lap " + l + ".", "What sticks is your pass on " + n + ", lap " + l + ".", "On lap " + l + " you picked off " + n + " cleanly.", "Best moment: lap " + l + ", past " + n + ".", "Nice move on lap " + l + " against " + n + ".", "Lap " + l + ": past " + n + ", that one stuck.", "Memory of the day: lap " + l + ", clean past " + n + "." },
                        new[] { "Gran momento: la maniobra sobre " + n + " en la vuelta " + l + ".", "Bien hecho el ataque a " + n + " en la vuelta " + l + ".", "Queda tu adelantamiento a " + n + ", vuelta " + l + ".", "En la vuelta " + l + " superaste limpio a " + n + ".", "Mejor momento: vuelta " + l + ", por delante de " + n + ".", "Bonita maniobra en la vuelta " + l + " sobre " + n + ".", "Vuelta " + l + ": adelantaste a " + n + ", y bien hecho.", "Recuerdo del día: vuelta " + l + ", limpio por delante de " + n + "." })));
                }
            }
            int contacts = chronicle.Count(e => e.Kind == ChronicleKind.Contact);
            int penalties = chronicle.Count(e => e.Kind == ChronicleKind.Penalty);
            if (contacts > 0 || penalties > 0)
            {
                var bits = new List<string>();
                if (contacts > 0) bits.Add(contacts + RadioLanguage.T(contacts == 1 ? " Kontakt" : " Kontakte", contacts == 1 ? " contact" : " contacts", contacts == 1 ? " contacto" : " contactos"));
                if (penalties > 0) bits.Add(penalties + RadioLanguage.T(penalties == 1 ? " Strafe" : " Strafen", penalties == 1 ? " penalty" : " penalties", penalties == 1 ? " sanción" : " sanciones"));
                parts.Add(RadioLanguage.T("Dazu ", "Also ", "Además, ") + string.Join(RadioLanguage.T(" und ", " and ", " y "), bits) + ".");
            }
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }

        /// <summary>Motivation fürs nächste Rennen nach einem guten Ergebnis (Podium oder Plätze gewonnen), acht Formulierungen.</summary>
        internal static string[] CloseGood() => RadioLanguage.Pick(
            new[] { "Stark gefahren. Genau so gehen wir ins nächste Rennen.", "Das war ein gutes Rennen, darauf bauen wir nächstes Mal auf.", "Mehr davon! Im nächsten Rennen holen wir uns den nächsten Schritt.", "Gute Arbeit heute. Nimm das Gefühl mit ins nächste Rennen.", "Starke Leistung. Nächstes Mal greifen wir wieder so an.", "Richtig gut heute. Das ganze Team ist stolz auf dich.", "So macht Racing Spaß! Weiter so im nächsten Rennen.", "Starkes Ergebnis. Genieß den Moment, du hast ihn dir verdient." },
            new[] { "Strong drive. That's how we go into the next race.", "That was a good race, we build on it next time.", "More of that! Next race we take the next step.", "Good work today. Take that feeling into the next race.", "Strong performance. Next time we attack just like that.", "Really good today. The whole team is proud of you.", "That's what makes racing fun! Keep it going next race.", "Strong result. Enjoy the moment, you've earned it." },
            new[] { "Gran carrera. Así vamos a la próxima.", "Fue una buena carrera, la próxima construimos sobre esto.", "¡Más de esto! En la próxima damos el siguiente paso.", "Buen trabajo hoy. Llévate esa sensación a la próxima carrera.", "Gran actuación. La próxima vez atacamos igual.", "Muy bien hoy. Todo el equipo está orgulloso de ti.", "¡Así da gusto competir! Sigue así en la próxima.", "Gran resultado. Disfruta el momento, te lo has ganado." });

        /// <summary>Motivation fürs nächste Rennen nach einem schwierigen Rennen, acht Formulierungen.</summary>
        internal static string[] CloseTough() => RadioLanguage.Pick(
            new[] { "Kopf hoch, im nächsten Rennen holen wir das zurück.", "Heute war es zäh, aber wir haben die Daten. Nächstes Mal sitzt es.", "Abhaken, daraus lernen, und im nächsten Rennen wieder angreifen.", "Durchgezogen bis ins Ziel, das zählt. Nächstes Mal geht mehr.", "Nicht unser Tag, aber du bist dran geblieben. Das nächste Rennen gehört uns.", "Nicht alles lief rund, aber wir wissen jetzt, woran wir arbeiten.", "Durchatmen, kurz ärgern, dann nach vorn schauen. Wir kommen wieder.", "Das Ergebnis zeigt nicht alles. Nächstes Mal passt es besser." },
            new[] { "Chin up, we'll get it back next race.", "Tough one today, but we've got the data. Next time it clicks.", "Tick it off, learn from it, and attack again next race.", "You pushed through to the flag, that counts. More next time.", "Not our day, but you kept at it. The next race is ours.", "Not everything went right, but now we know what to work on.", "Breathe, be annoyed for a minute, then look ahead. We'll be back.", "The result doesn't tell the whole story. Next time it'll fit better." },
            new[] { "Ánimo, en la próxima carrera lo recuperamos.", "Hoy costó, pero tenemos los datos. La próxima saldrá.", "Olvídalo, aprende de ello y a atacar en la próxima carrera.", "Llegaste hasta la bandera, eso cuenta. La próxima habrá más.", "No fue nuestro día, pero no aflojaste. La próxima carrera es nuestra.", "No todo salió bien, pero ya sabemos en qué trabajar.", "Respira, enfádate un minuto y mira adelante. Volveremos.", "El resultado no lo cuenta todo. La próxima encajará mejor." });

        internal static string Compose(FieldView v, string driverName, float fuelPerLap, int fuelLaps, int variant, float ownValidBest = float.NaN,
            SessionBestMemory remembered = null, float speedometerKmh = float.NaN, float ownAnyBest = float.NaN)
        {
            if (v?.Player == null || v.Session != FieldSession.Practice && v.Session != FieldSession.Qualify && v.Session != FieldSession.Warmup) return null;
            var p = v.Player;
            int vv = Math.Abs(variant) % Variants;
            bool quali = v.Session == FieldSession.Qualify;
            string name = string.IsNullOrWhiteSpace(driverName) ? "Rob" : driverName.Trim();
            var parts = new List<string>();
            string[] intro = quali
                ? RadioLanguage.Pick(
                    new[] { name + ", kurz zur Quali.", name + ", die Quali in Zahlen.", "So, " + name + ", Quali-Bilanz.", name + ", hier die Auswertung der Quali.", name + ", schauen wir auf die Quali.", name + ", Quali ist vorbei, hier die Zahlen.", "So, " + name + ", der Blick auf die Zeitenjagd.", name + ", kurzer Rückblick auf die Quali." },
                    new[] { name + ", quick word on qualifying.", name + ", qualifying in numbers.", "Right, " + name + ", qualifying review.", name + ", here's the qualifying debrief.", name + ", let's look at qualifying.", name + ", qualifying's done, here are the numbers.", "Right, " + name + ", a look at the time attack.", name + ", short look back at qualifying." },
                    new[] { name + ", un momento sobre la clasificación.", name + ", la clasificación en cifras.", "Bien, " + name + ", balance de la clasificación.", name + ", aquí el resumen de la clasificación.", name + ", veamos la clasificación.", name + ", se acabó la clasificación, aquí los números.", "Bien, " + name + ", un vistazo a la caza de tiempos.", name + ", breve repaso de la clasificación." })
                : RadioLanguage.Pick(
                    new[] { "Sehr gut, " + name + ", das Training ist durch.", name + ", kurze Bilanz vom Training.", name + ", das Training in Zahlen.", "So, " + name + ", was wir aus dem Training mitnehmen.", name + ", Training beendet, hier die Auswertung.", name + ", Trainingsende. Kurz die Zahlen.", "Gut gearbeitet, " + name + ". Hier die Trainingsbilanz.", name + ", kurzer Rückblick aufs Training." },
                    new[] { "Good job, " + name + ", practice is done.", name + ", quick practice review.", name + ", practice in numbers.", "Right, " + name + ", what we take from practice.", name + ", practice over, here's the debrief.", name + ", end of practice. Here's what we take away.", "Good work, " + name + ". Here's the practice summary.", name + ", short look back at practice." },
                    new[] { "Muy bien, " + name + ", se acabó el entrenamiento.", name + ", balance rápido del entrenamiento.", name + ", el entrenamiento en cifras.", "Bien, " + name + ", lo que nos llevamos del entrenamiento.", name + ", entrenamiento terminado, aquí el resumen.", name + ", fin del entrenamiento. Esto es lo que nos llevamos.", "Buen trabajo, " + name + ". Aquí el balance del entrenamiento.", name + ", breve repaso del entrenamiento." });
            parts.Add(RadioVariants.At(vv, intro));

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
            string inClass = multi ? RadioLanguage.T(" in deiner Klasse", " in your class", " en tu clase") : "";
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
                // Interlagos 24.12.: „Rang 5 in deiner Klasse“, Startplatz und Anzeige sagten 4. Die gemerkte Liste kennt auch Fahrer, die nicht mehr
                // da sind. Ergibt die Liste der Anwesenden genau den Platz der Sim, gilt sie.
                int simRank = SimRank(v, multi);
                if (valid && simRank > 0 && rank > simRank)
                {
                    var present = timed.Where(c => c.IsPlayer || v.Cars.Any(x => x != null && string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase))).ToList();
                    if (FieldFacts.RankOf(present, mine) == simRank) { timed = present; rank = simRank; }
                }
                bool othersTimed = timed.Any(c => !c.IsPlayer) || v.Cars.Count(c => c != null && !c.IsPlayer) == 0;
                if (!othersTimed) rank = valid && FieldFacts.RealPlace(p.Place) && p.Place > 1 ? p.Place : 0;
                // Fehlen Zeiten in der Liste, zählt der Platz der Sim, wenn er schlechter ist (nie ein zu guter Rang).
                else if (valid && FieldFacts.RealPlace(p.Place) && p.Place > rank && timed.Count < p.Place) rank = p.Place;
                if (measuredOnly)
                {
                    rank = 0;
                    parts.Add(RadioLanguage.T("Deine schnellste gemessene Runde: " + t + ".", "Your fastest measured lap: " + t + ".", "Tu vuelta más rápida medida: " + t + "."));
                }
                else if (rank <= 0)
                    parts.Add(valid ? RadioLanguage.T("Deine Bestzeit: " + t + ".", "Your best: " + t + ".", "Tu mejor vuelta: " + t + ".")
                        : RadioLanguage.T("Deine schnellste Runde war " + t + ", leider gestrichen.", "Your fastest lap was " + t + ", deleted unfortunately.",
                            "Tu vuelta más rápida fue " + t + ", anulada por desgracia."));
                else parts.Add(valid
                    ? RadioLanguage.T("Deine Bestzeit: " + t + ", das ist Rang " + rank + inClass + ".", "Your best: " + t + ", that's P" + rank + inClass + ".", "Tu mejor vuelta: " + t + ", puesto " + rank + inClass + ".")
                    : RadioLanguage.T("Deine schnellste Runde war " + t + ", leider gestrichen. Gültig wäre das Rang " + rank + inClass + " gewesen.",
                        "Your fastest lap was " + t + ", deleted unfortunately. Valid, that would have been P" + rank + inClass + ".",
                        "Tu vuelta más rápida fue " + t + ", anulada por desgracia. Válida habría sido el puesto " + rank + inClass + "."));
                if (othersTimed && timed.Count > 0 && rank > 1)
                {
                    var gaps = new List<string>();
                    gaps.Add(RadioLanguage.T(Gap(mine - timed[0].BestLap) + " auf die Spitze", Gap(mine - timed[0].BestLap) + " to the top", Gap(mine - timed[0].BestLap) + " a la cabeza"));
                    // 0.53 (iRacing Donington 11.12., Training): „Rang 14 … 0,2 Sekunden auf Platz 3, 0,0 Sekunden auf die Top 5“ – der
                    // Rang kam von iRacing, die Zeitenliste kannte nur einen Teil des Feldes, und Platz 5 der Liste war Rob selbst.
                    // Abstände auf Platz 3 und die Top 5 nur, wenn die Liste Robs Rang trägt, und immer gegen die anderen Fahrer.
                    var others = timed.Where(c => !c.IsPlayer).ToList();
                    bool listHasRank = FieldFacts.RankOf(timed, mine) == rank;
                    if (listHasRank && rank > 3 && others.Count >= 3 && mine - others[2].BestLap >= .05f) gaps.Add(RadioLanguage.T(Gap(mine - others[2].BestLap) + " auf Platz 3", Gap(mine - others[2].BestLap) + " to P3", Gap(mine - others[2].BestLap) + " al tercero"));
                    if (listHasRank && rank > 5 && others.Count >= 5 && mine - others[4].BestLap >= .05f) gaps.Add(RadioLanguage.T(Gap(mine - others[4].BestLap) + " auf die Top 5", Gap(mine - others[4].BestLap) + " to the top five", Gap(mine - others[4].BestLap) + " al top cinco"));
                    parts.Add(RadioLanguage.T("Rückstand: ", "Gap: ", "Diferencia: ") + string.Join(", ", gaps) + ".");
                }
            }
            else parts.Add(RadioLanguage.T("Eine gezeitete Runde hatten wir nicht.", "We didn't get a timed lap.", "No tuvimos vuelta cronometrada."));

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
                    parts.Add(RadioLanguage.T("Auf der Geraden bist du stark: " + kmh + " km/h, Rang " + speedRank + " im Feld. Die Zeit liegt also in den Kurven und beim Anbremsen.",
                        "You're strong on the straights: " + kmh + " km/h, P" + speedRank + " in the field. So the time is in the corners and the braking.",
                        "En recta vas fuerte: " + kmh + " km/h, el " + speedRank + " del grupo. El tiempo está en las curvas y las frenadas."));
                else if (speedRank > fastest.Count * 2 / 3)
                    parts.Add(RadioLanguage.T("Auf der Geraden fehlt Tempo: " + kmh + " km/h, nur Rang " + speedRank + ". Am Kurvenausgang früher ans Gas.",
                        "Short on top speed: " + kmh + " km/h, only P" + speedRank + ". Get on the throttle earlier on corner exit.",
                        "Falta velocidad punta: " + kmh + " km/h, solo el " + speedRank + ". Acelera antes a la salida de las curvas."));
            }
            if (fuelPerLap > 0 && fuelLaps > 0)
            {
                string l = RadioLanguage.Num(fuelPerLap, fuelPerLap < 1 ? "0.00" : "0.0");
                parts.Add(fuelLaps >= 3
                    ? RadioLanguage.T("Verbrauch " + l + " Liter pro Runde, über " + fuelLaps + " Runden gemessen.", "Fuel " + l + " litres a lap, measured over " + fuelLaps + " laps.", "Consumo " + l + " litros por vuelta, medido en " + fuelLaps + " vueltas.")
                    : RadioLanguage.T("Verbrauch ca. " + l + " Liter pro Runde, nur grob, dafür waren es zu wenige Runden.", "Fuel roughly " + l + " litres a lap, only a rough figure from few laps.", "Consumo aprox. " + l + " litros por vuelta, solo orientativo con pocas vueltas."));
            }
            // Zandvoort 25.12.: „Eine gezeitete Runde hatten wir nicht. Gute Basis. Jetzt daraus Zeit machen.“
            string[] close = !quali && float.IsNaN(mine)
                ? RadioLanguage.Pick(
                    new[] { "Die erste Zeit holen wir uns in der nächsten Session.", "Macht nichts, die Strecke kennst du jetzt. Als Nächstes zählt es.", "Dann eben ohne Vergleichszeit. Taste dich in den ersten Runden heran.", "Beim nächsten Mal zuerst eine sichere Runde, dann angreifen." },
                    new[] { "We'll get that first time next session.", "No problem, you know the track now. Next one counts.", "No reference time then. Build up over the first laps.", "Next time a safe lap first, then attack." },
                    new[] { "El primer tiempo lo hacemos en la próxima sesión.", "No pasa nada, ya conoces la pista. La próxima cuenta.", "Sin tiempo de referencia, entonces. Ve cogiendo ritmo en las primeras vueltas.", "La próxima vez, primero una vuelta segura y luego a atacar." })
                : quali
                ? RadioLanguage.Pick(
                    new[] { "Jetzt das Rennen: sauber starten, dann angreifen.", "Fürs Rennen gilt: erste Runde überleben, dann Plätze holen.", "Im Rennen zählt die Konstanz. Wir gehen das ruhig an.", "Startplatz ist gesetzt, jetzt machen wir im Rennen das Beste draus.", "Kopf frei, fürs Rennen sind wir bereit.", "Jetzt zählt der Sonntag: ruhig starten, clever fahren.", "Gute Ausgangslage. Im Rennen spielen wir unsere Karten aus.", "Startplatz steht. Im Rennen geht es um Geduld und saubere Runden." },
                    new[] { "Now the race: clean start, then attack.", "For the race: survive lap one, then pick up places.", "In the race consistency counts. We'll take it calmly.", "The grid slot is set, now we make the most of the race.", "Clear your head, we're ready for the race.", "Now it's race time: calm start, smart driving.", "Good starting point. In the race we play our cards.", "Grid slot's done. The race is about patience and clean laps." },
                    new[] { "Ahora la carrera: salida limpia y luego a atacar.", "En carrera: sobrevive a la primera vuelta y luego gana puestos.", "En carrera cuenta la constancia. Lo haremos con calma.", "La posición está hecha, ahora a sacar lo mejor en carrera.", "Cabeza despejada, estamos listos para la carrera.", "Ahora toca la carrera: salida tranquila, conducción inteligente.", "Buen punto de partida. En carrera jugamos nuestras cartas.", "La posición está hecha. La carrera va de paciencia y vueltas limpias." })
                : RadioLanguage.Pick(
                    new[] { "Setz in der nächsten Session um, was wir trainiert haben.", "Das nehmen wir mit in die nächste Session.", "Gute Basis. Jetzt daraus Zeit machen.", "Weiter so, in der nächsten Session legen wir nach.", "Wir haben unsere Daten, jetzt geht's ans Umsetzen.", "Gute Arbeit, in der nächsten Session feilen wir weiter.", "Wir sind auf einem guten Weg. Jetzt die guten Runden aneinanderreihen.", "Nützliche Session. Nächstes Mal holen wir die letzten Zehntel." },
                    new[] { "Put what we practised into the next session.", "We take that into the next session.", "Good base. Now turn it into lap time.", "Keep it up, next session we push on.", "We've got our data, now let's put it to work.", "Good work, we keep polishing it next session.", "We're on the right track. Now string the good laps together.", "Useful session. Next time we hunt the last tenths." },
                    new[] { "Aplica en la próxima sesión lo que hemos entrenado.", "Esto nos lo llevamos a la próxima sesión.", "Buena base. Ahora a convertirlo en tiempo.", "Así se hace, en la próxima sesión apretamos más.", "Tenemos los datos, ahora toca aplicarlos.", "Buen trabajo, lo seguimos puliendo en la próxima sesión.", "Vamos por buen camino. Ahora a encadenar vueltas buenas.", "Sesión útil. En la próxima buscamos las últimas décimas." });
            parts.Add(RadioVariants.At(vv + 1, close));
            return string.Join(" ", parts);
        }

        /// <summary>Platz, den die Sim unter den Anwesenden zeigt (im Mehrklassenfeld in der eigenen Klasse); 0 ohne belegten Platz.</summary>
        internal static int SimRank(FieldView v, bool ownClassOnly)
        {
            var p = v?.Player;
            if (p == null || v.Cars == null || !FieldFacts.RealPlace(p.Place)) return 0;
            return 1 + v.Cars.Count(c => c != null && !c.IsPlayer && (!ownClassOnly || c.ClassId == p.ClassId) && FieldFacts.RealPlace(c.Place) && c.Place < p.Place);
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
                    // Robs Zeit kann sich noch ändern, wenn sie als gestrichen erkannt wird; dann zählt der aktuelle Stand.
                    if (c != null && c.IsPlayer && !string.IsNullOrWhiteSpace(c.Name) && best.TryGetValue(c.Name, out var mine) && !(mine.BestLap >= c.BestLap)) best.Remove(c.Name);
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
