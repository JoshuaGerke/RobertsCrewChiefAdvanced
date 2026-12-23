using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Rennkopf, Teil 1 (Rob 16.11.2026): Ein Renningenieur fasst zwischendurch zusammen, wie das Rennen läuft – aber nur in einer
    /// ruhigen Minute. 1–3 Zwischenresümees je Rennen, über die Renndistanz verteilt (mit Zufall), nie in den letzten zwei Runden,
    /// nie mit einem Auto innerhalb von 5 s vor oder hinter uns, nie unter Gelb oder in der Box. Inhalt nur aus gemessenen Werten:
    /// Platz und Bilanz seit dem Start, Abstände mit Trend, Sprit, Vorfallpunkte wenn knapp. Der Schlusssatz passt zur Lage:
    /// angreifen, verteidigen, sicher fahren oder gleichmäßig weiter – jeweils in wechselnden Formulierungen.
    /// </summary>
    internal sealed class RaceSummaryWatch
    {
        // LMU 20.11.: In 20 Minuten Multiclass kam kein einziger Zwischenstand – mit 5 s freier Bahn auch zu Überrundeten und
        // anderen Klassen gab es nie einen „ruhigen“ Moment. Jetzt 3 s, und nur Autos derselben Klasse in derselben Runde zählen.
        internal const float CalmSeconds = 3f;
        /// <summary>
        /// LMU 21.11.: 41 Autos, Rob immer im Pulk – in 15 Minuten kein einziges Zwischenfazit, jede Gelegenheit verfiel. Wer schon
        /// eine Weile auf die ruhige Minute wartet, braucht nur noch 1,5 Sekunden Luft (kein Zweikampf); die Gelegenheit verfällt
        /// erst später.
        /// </summary>
        internal const float LateCalmSeconds = 1.5f;
        internal const double LateAfter = .06, GiveUpAfter = .2;
        /// <summary>Lebensdauer eines Zwischenstands; Platz und Abstände werden beim Sprechen ohnehin neu gelesen.</summary>
        internal const int SummarySeconds = 30;
        private float calmNeeded = CalmSeconds;
        private readonly Random random;
        private int session = int.MinValue, startPosition, delivered, tallyVariant;
        private readonly List<double> windows = new List<double>();
        private ObservedRaceCall call;
        private readonly int[] closingVariant = new int[5];
        private RaceMind mind;
        private static readonly List<float> NoGaps = new List<float>();

        internal RaceSummaryWatch(int seed = 0) { random = seed == 0 ? new Random() : new Random(seed); }

        internal void Reset()
        {
            session = int.MinValue; startPosition = 0; delivered = 0; windows.Clear(); call = null; halfWindow = -1;
        }

        /// <summary>Anteil des Rennens (0..1) aus Runden oder Zeit; -1 wenn unbekannt.</summary>
        internal static double Progress(SessionData s)
        {
            if (s.SessionHasFixedTime)
                return s.SessionTotalRunTime > 0 && s.SessionRunningTime >= 0 ? Math.Min(1, s.SessionRunningTime / s.SessionTotalRunTime) : -1;
            return s.SessionNumberOfLaps > 0 ? Math.Min(1, (double)s.CompletedLaps / s.SessionNumberOfLaps) : -1;
        }

        /// <summary>
        /// Rob 24.11. (LMU Algarve): „Die großen Zusammenfassungen von Ben sind gut, brauchen wir bei kurzen Rennen aber nur einmal und
        /// bei längeren 2–3-mal.“ Bis 30 Minuten (bzw. unter 20 Runden) eine, bis 60 Minuten (unter 40 Runden) zwei, darüber drei.
        /// </summary>
        internal static int TotalCount(SessionData s) => PlannedCount(s);

        /// <summary>Grenzen kurz/mittel/lang in Minuten bzw. Runden.</summary>
        internal const int ShortRaceMinutes = 30, LongRaceMinutes = 60, ShortRaceLaps = 20, LongRaceLaps = 40;

        /// <summary>Wie viele Zusammenfassungen passen zu dieser Renndauer (1–3).</summary>
        internal static int PlannedCount(SessionData s)
        {
            double minutes = s.SessionHasFixedTime ? s.SessionTotalRunTime / 60.0 : -1;
            int laps = s.SessionHasFixedTime ? -1 : s.SessionNumberOfLaps;
            if (minutes > 0) return minutes <= ShortRaceMinutes ? 1 : minutes <= LongRaceMinutes ? 2 : 3;
            if (laps > 0) return laps < ShortRaceLaps ? 1 : laps < LongRaceLaps ? 2 : 3;
            return 1;
        }

        /// <summary>Rennanteil des festen Zwischenfazits zur Rennhälfte.</summary>
        internal const double HalfRace = .5;
        private int halfWindow = -1;

        /// <summary>Index des Fensters zur Rennhälfte; -1, wenn das Rennen dafür zu kurz ist.</summary>
        internal int HalfWindow => halfWindow;

        private void Plan(SessionData s)
        {
            windows.Clear();
            int n = TotalCount(s);
            // LMU Bahrain 22.11.: „Kein Zwischenfazit zur Rennhälfte.“ Das Fazit zur Rennhälfte ist immer dabei; im langen Rennen
            // kommt eines nach dem ersten Viertel dazu, im mittleren und langen eines im letzten Viertel (mit etwas Zufall).
            if (n >= 3) windows.Add(.25 + (random.NextDouble() - .5) * .06);
            halfWindow = windows.Count;
            windows.Add(HalfRace);
            if (n >= 2) windows.Add(.75 + (random.NextDouble() - .5) * .06);
        }

        internal IReadOnlyList<double> Windows => windows;

        /// <summary>Ruhige Minute: kein Auto innerhalb von 5 s (gemessen oder über Streckenmeter geschätzt), keine Gelbphase, nicht in der Box.</summary>
        internal static bool Calm(GameStateData gs, float gapAhead, float gapBehind) => Calm(gs, gapAhead, gapBehind, CalmSeconds);

        internal static bool Calm(GameStateData gs, float gapAhead, float gapBehind, float calmSeconds)
        {
            var s = gs.SessionData;
            if (s.SessionPhase != SessionPhase.Green || gs.PitData.InPitlane || gs.FlagData.isLocalYellow) return false;
            if (gapAhead >= 0 && gapAhead < calmSeconds || gapBehind >= 0 && gapBehind < calmSeconds) return false;
            float speed = gs.PositionAndMotionData.CarSpeed, length = s.TrackDefinition == null ? 0 : s.TrackDefinition.trackLength;
            if (!(speed > 10) || !(length > 100)) return false;
            float own = gs.PositionAndMotionData.DistanceRoundTrack, reach = speed * calmSeconds;
            double ownTotal = s.CompletedLaps + own / length;
            foreach (var o in gs.OpponentData.Values)
            {
                if (o == null || !o.IsActive || o.InPits) continue;
                // Andere Klasse oder überrundet/überrundend: Verkehr, aber kein Zweikampf, der einen Zwischenstand verbietet.
                if (gs.carClass != null && o.CarClass != null && !CarData.IsCarClassEqual(gs.carClass, o.CarClass, false)) continue;
                if (Math.Abs(o.CompletedLaps + o.DistanceRoundTrack / length - ownTotal) > .5) continue;
                float d = Math.Abs(o.DistanceRoundTrack - own);
                d = Math.Min(d, length - d);
                if (d < reach) return false; // auch Überrundete oder andere Klassen zählen als Verkehr
            }
            return true;
        }

        internal void Observe(GameStateData gs, RaceMind raceMind, Func<RaceDataContext> context, DateTime now)
        {
            if (gs == null) return;
            mind = raceMind;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            int latchedStart = RaceStartLatch.Position(s);
            if (latchedStart > 0) startPosition = latchedStart;
            if (windows.Count == 0 && (s.SessionNumberOfLaps > 0 || s.SessionTotalRunTime > 0)) Plan(s);
            // Früher Zwischenstand nach der ersten vollen Runde, die weiteren frühestens nach drei Runden.
            if (s.SessionPhase != SessionPhase.Green || s.CompletedLaps < (delivered == 0 ? 1 : 3)) return;

            if (call != null || delivered >= windows.Count) return;
            double progress = Progress(s);
            if (progress < 0 || progress < windows[delivered]) return;
            int left = LapWatch.LapsLeft(s);
            if (left > 0 && left <= 2) { delivered = windows.Count; return; } // Schlussphase gehört dem Rennen
            if (progress > windows[delivered] + GiveUpAfter) { delivered++; return; } // Kein ruhiger Moment gefunden: diese Gelegenheit verfällt
            // Das Fazit zur Rennhälfte ist ein fester Moment: es wartet nicht erst, bis es „spät“ ist.
            bool late = progress > windows[delivered] + LateAfter || delivered == halfWindow;
            float need = late ? LateCalmSeconds : CalmSeconds;
            var c = context();
            float ahead = Gap(c, true), behind = Gap(c, false);
            if (!Calm(gs, ahead, behind, need)) return;
            calmNeeded = need;
            string text = Compose(c, ahead, behind);
            if (text == null) return;
            call = new ObservedRaceCall
            {
                Topic = "race-summary", Text = text, Evidence = "calm_window_measured_position_gaps_fuel", Member = TeamMember.Ben, Priority = 2,
                Position = s.ClassPosition, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(SummarySeconds),
                AdditionalValidity = live => Calm(live, -1, -1, need), Guaranteed = late,
                // C3: Platz und Abstände erst beim Sprechen festlegen – wartet die Ansage, sagt Ben trotzdem den aktuellen Stand.
                RefreshText = Refresh
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        /// <summary>Zwischenstand mit den Werten von jetzt; null, wenn es gerade nicht ruhig ist.</summary>
        internal string Refresh(RaceDataContext ctx)
        {
            if (ctx?.GameState == null) return null;
            float ahead = Gap(ctx, true), behind = Gap(ctx, false);
            return Calm(ctx.GameState, ahead, behind, calmNeeded) ? Compose(ctx, ahead, behind) : null;
        }

        /// <summary>Die rundenweise Abstandsmessung des Rennkopfs, nur wenn sie zum aktuellen Nachbarn gehört (letzte bis zu vier Runden).</summary>
        private List<float> Gaps(GameStateData gs, bool ahead)
        {
            var h = mind == null ? null : ahead ? mind.Front : mind.Rear;
            var op = RaceDataTools.Neighbour(gs, ahead);
            if (h == null || op == null || h.Id != OpponentStopLog.Key(op)) return NoGaps;
            return h.Gaps.Count <= 4 ? h.Gaps : h.Gaps.GetRange(h.Gaps.Count - 4, 4);
        }

        private static float Gap(RaceDataContext ctx, bool ahead)
        {
            var op = RaceDataTools.Neighbour(ctx.GameState, ahead);
            if (op == null) return -1;
            var m = RaceDataTools.ReadGap(ctx, op, ahead);
            return m.IsRaceGap ? m.Seconds : -1;
        }

        /// <summary>Veränderung über die letzten bis zu drei Runden (negativ = Abstand schrumpft).</summary>
        private static float Trend(List<float> gaps) => gaps.Count >= 2 ? gaps[gaps.Count - 1] - gaps[0] : 0;

        /// <summary>
        /// Klassenbestzeit mit Gegenprobe am Feld. LMU Bahrain 22.11.: „Deine 1:22,361 ist die schnellste Runde deiner Klasse“ –
        /// Krobber war schneller, die Sim-Klassenbestzeit zeigte Robs Zeit. Der schnellere Wert aus Sim und Bestzeiten der Gegner
        /// derselben Klasse zählt; -1, wenn keiner bekannt ist.
        /// </summary>
        internal static float FieldCheckedClassBest(GameStateData gs)
        {
            float best = gs.SessionData.PlayerClassSessionBestLapTime > 10 ? gs.SessionData.PlayerClassSessionBestLapTime : float.MaxValue;
            foreach (var o in ClassRivalBests(gs)) if (o < best) best = o;
            return best == float.MaxValue ? -1 : best;
        }

        /// <summary>„Schnellste Runde deiner Klasse“ ist nur belegt, wenn mindestens ein Gegner derselben Klasse eine Zeit hat.</summary>
        internal static bool ClassFieldHasTimes(GameStateData gs) => ClassRivalBests(gs).Any();

        private static IEnumerable<float> ClassRivalBests(GameStateData gs)
        {
            foreach (var o in gs.OpponentData.Values)
            {
                if (o == null || !(o.CurrentBestLapTime > 10) || o.CurrentBestLapTime >= 3600) continue;
                if (gs.carClass != null && o.CarClass != null && !CarData.IsCarClassEqual(gs.carClass, o.CarClass, false)) continue;
                yield return o.CurrentBestLapTime;
            }
        }

        internal enum Mood { Attack, Defend, Safe, Steady, Leading }

        /// <summary>So viele Aussagen hat ein Zwischenstand höchstens (0.54).</summary>
        internal const int MaxSentences = 3;

        internal string Compose(RaceDataContext ctx, float ahead, float behind)
        {
            var gs = ctx.GameState; var s = gs.SessionData;
            bool half = halfWindow >= 0 && delivered == halfWindow;
            if (s.ClassPosition <= 0) return null;
            var parts = new List<string>();
            string pace = null, urgent = null, frontLine = null, rearLine = null;
            string name = AiPersonas.CleanForRadio(ctx.DriverName ?? "", 30, false);
            string rank = RaceRadioLanguage.Rank(s, s.ClassPosition);
            int start = startPosition > 0 ? startPosition : RaceStartLatch.Position(s);
            int gained = start > 0 ? start - s.ClassPosition : 0;
            string intro = name.Length > 0 ? name + ", " : "";
            string head = RadioVariants.Pick("summary-head",
                RadioLanguage.T("kurzer Zwischenstand", "quick update", "resumen rápido"),
                RadioLanguage.T("kurz zur Lage", "quick status", "situación rápida"),
                RadioLanguage.T("Stand der Dinge", "where we are", "cómo vamos"),
                RadioLanguage.T("kleines Update", "short update", "pequeña actualización"),
                RadioLanguage.T("Zwischenbilanz", "progress report", "balance provisional"),
                RadioLanguage.T("kurzer Blick aufs Rennen", "quick look at the race", "vistazo a la carrera"),
                RadioLanguage.T("Lagebericht", "situation report", "parte de situación"),
                RadioLanguage.T("kurzes Briefing", "quick briefing", "breve informe"));
            if (half)
                head = RadioVariants.Pick("summary-head-half",
                    RadioLanguage.T("Halbzeit im Rennen", "halfway through the race", "mitad de carrera"),
                    RadioLanguage.T("die Hälfte ist geschafft", "half the race is done", "ya llevamos la mitad"),
                    RadioLanguage.T("Rennhälfte, kurz zur Lage", "halfway, quick status", "mitad de carrera, situación rápida"),
                    RadioLanguage.T("halbe Distanz, Stand der Dinge", "half distance, where we are", "media distancia, cómo vamos"),
                    RadioLanguage.T("Halbzeitbilanz", "halftime report", "balance de mitad de carrera"),
                    RadioLanguage.T("Bergfest, die Hälfte liegt hinter uns", "over the hump, half done", "pasado el ecuador"),
                    RadioLanguage.T("Hälfte rum, kurzer Überblick", "half done, quick overview", "media carrera hecha, resumen rápido"),
                    RadioLanguage.T("Halbzeit, so steht es", "halfway, here's how it stands", "mitad de carrera, así estamos"));
            if (intro.Length == 0) head = Capitalize(head);
            if (gained > 0)
                parts.Add(RadioLanguage.T(intro + head + ": " + rank + ", seit dem Start " + gained + (gained == 1 ? " Platz" : " Plätze") + " gutgemacht.",
                    intro + head + ": " + rank + ", " + gained + (gained == 1 ? " place" : " places") + " gained since the start.",
                    intro + head + ": " + rank + ", " + gained + (gained == 1 ? " puesto" : " puestos") + " ganados desde la salida."));
            else if (gained < 0)
                parts.Add(RadioLanguage.T(intro + head + ": " + rank + ", " + (-gained) + (gained == -1 ? " Platz" : " Plätze") + " hinter der Startposition.",
                    intro + head + ": " + rank + ", " + (-gained) + (gained == -1 ? " place" : " places") + " down from the start.",
                    intro + head + ": " + rank + ", " + (-gained) + (gained == -1 ? " puesto" : " puestos") + " por detrás de la salida."));
            else
                parts.Add(intro + head + ": " + rank + ".");

            // Rob 20.11.: „wie ich mich die ersten Runden geschlagen habe“ – eigene Pace gegen die Klassenbestzeit.
            float pb = s.PlayerLapTimeSessionBest, cb = FieldCheckedClassBest(gs);
            // iRacing Navarra 28.11. (N6): „Zur Klassenbestzeit fehlen 20,9 Sekunden, deine beste ist 2:01,865“ – das war die
            // Startrunde mit Zwischenfall, heute ging 1:46,404. Dann gibt es keinen Pace-Vergleich, nur den Bezug von heute.
            float today = SessionLapObserver.TodayBest(gs);
            if (pb > 10 && pb < 3600 && !SessionLapObserver.RaceLapRepresentative(pb, today))
            {
                string ref0 = LocalAnswers.LapTime(today);
                pace = (RadioVariants.Pick("summary-pace-noref",
                    RadioLanguage.T("Eine saubere Rennrunde fehlt noch, dein Maßstab bleibt die " + ref0 + " von heute.", "No clean race lap yet, your benchmark stays the " + ref0 + " from today.", "Aún no hay una vuelta limpia en carrera, tu referencia sigue siendo el " + ref0 + " de hoy."),
                    RadioLanguage.T("Rundenzeiten im Rennen noch nicht aussagekräftig, heute ging schon " + ref0 + ".", "Race lap times aren't telling yet, you already did " + ref0 + " today.", "Los tiempos de carrera aún no dicen mucho, hoy ya hiciste " + ref0 + "."),
                    RadioLanguage.T("Noch keine saubere Rennrunde, Referenz bleibt " + ref0 + ".", "No clean race lap yet, reference stays " + ref0 + ".", "Aún sin vuelta limpia en carrera, la referencia sigue en " + ref0 + "."),
                    RadioLanguage.T("Die Rennrunden sagen noch wenig, deine " + ref0 + " von heute zählt.", "Race laps don't say much yet, your " + ref0 + " from today counts.", "Las vueltas de carrera aún dicen poco, cuenta tu " + ref0 + " de hoy."),
                    RadioLanguage.T("Pace-Vergleich kommt, sobald eine saubere Runde steht, heute schon " + ref0 + ".", "Pace comparison once there's a clean lap, already " + ref0 + " today.", "Comparamos ritmo cuando haya una vuelta limpia, hoy ya " + ref0 + "."),
                    RadioLanguage.T("Maßstab von heute: " + ref0 + ", im Rennen fehlt noch eine saubere Runde.", "Today's benchmark: " + ref0 + ", still waiting for a clean race lap.", "Referencia de hoy: " + ref0 + ", falta una vuelta limpia en carrera.")));
                pb = -1;
            }
            if (pb > 10 && cb > 10 && pb < 3600 && cb < 3600)
            {
                string own = LocalAnswers.LapTime(pb);
                if (pb - cb < .05f && ClassFieldHasTimes(gs))
                    pace = (RadioVariants.Pick("summary-pace-best",
                        RadioLanguage.T("Deine " + own + " ist die schnellste Runde deiner Klasse.", "Your " + own + " is the fastest lap in your class.", "Tu " + own + " es la vuelta más rápida de tu clase."),
                        RadioLanguage.T("Mit " + own + " hast du die Klassenbestzeit.", "With " + own + " you hold the class best.", "Con " + own + " tienes el mejor tiempo de la clase."),
                        RadioLanguage.T("Niemand in deiner Klasse war schneller als deine " + own + ".", "Nobody in your class has gone quicker than your " + own + ".", "Nadie de tu clase ha ido más rápido que tu " + own + "."),
                        RadioLanguage.T("Klassenbestzeit gehört dir, " + own + ".", "The class best is yours, " + own + ".", "El mejor tiempo de la clase es tuyo, " + own + "."),
                        RadioLanguage.T("Schnellste Runde der Klasse: deine " + own + ", stark!", "Fastest lap in class: your " + own + ", strong!", "Vuelta más rápida de la clase: tu " + own + ", ¡muy bien!"),
                        RadioLanguage.T("Du hältst mit " + own + " die Bestmarke deiner Klasse.", "You hold your class benchmark with " + own + ".", "Con " + own + " marcas la referencia de tu clase.")));
                else if (pb - cb >= .05f)
                {
                    string gap = GermanRadioText.Interval(pb - cb);
                    pace = (RadioVariants.Pick("summary-pace",
                        RadioLanguage.T("Deine persönliche Bestzeit " + own + ", die Klassenbestzeit ist " + gap + " schneller.", "Your personal best is " + own + ", the class best is " + gap + " quicker.", "Tu mejor vuelta personal es " + own + ", la mejor de la clase es " + gap + " más rápida."),
                        RadioLanguage.T("Bei der Pace fehlen dir " + gap + " auf die Schnellsten deiner Klasse.", "On pace you're " + gap + " off the quickest in your class.", "De ritmo te faltan " + gap + " respecto a los más rápidos de tu clase."),
                        RadioLanguage.T("Persönliche Bestzeit " + own + ", " + gap + " hinter der Klassenbestzeit.", "Personal best " + own + ", " + gap + " behind the class best.", "Mejor personal " + own + ", " + gap + " detrás del mejor de la clase."),
                        RadioLanguage.T("Zur Klassenbestzeit fehlen " + gap + ", deine beste ist " + own + ".", "You're " + gap + " off the class best, your best is " + own + ".", "Te faltan " + gap + " para el mejor de la clase, tu mejor es " + own + "."),
                        RadioLanguage.T("Auf die Klassenbestzeit fehlen " + gap + ", deine Beste: " + own + ".", "The class best is " + gap + " quicker, your best: " + own + ".", "El mejor de la clase va " + gap + " más rápido, tu mejor: " + own + "."),
                        RadioLanguage.T("Pace-Check: " + own + " ist deine Beste, " + gap + " fehlen zur Spitze der Klasse.", "Pace check: " + own + " is your best, " + gap + " off the class top.", "Control de ritmo: " + own + " es tu mejor, a " + gap + " de lo mejor de la clase.")));
                }
            }
            // Rennverständnis (Rob 21.11.): Was ist auf der Strecke passiert? Überholbilanz und Hauptrivale aus der Rennchronik.
            var chronicle = RaceChronicle.Current;
            string tally = chronicle.Session == s.SessionId && chronicle.Type == SessionType.Race ?
                RaceStory.TallyText(chronicle, ctx.SendDriverNames, tallyVariant++) : "";
            if (gs.PenaltiesData.NumOutstandingPenalties > 0)
                urgent = (gs.PenaltiesData.NumOutstandingPenalties == 1 ? RadioLanguage.T("Eine Strafe ist noch offen.", "One penalty is still open.", "Queda una penalización pendiente.")
                    : RadioLanguage.T(gs.PenaltiesData.NumOutstandingPenalties + " Strafen sind noch offen.", gs.PenaltiesData.NumOutstandingPenalties + " penalties still open.", "Quedan " + gs.PenaltiesData.NumOutstandingPenalties + " penalizaciones pendientes."));

            var front = RaceDataTools.Neighbour(gs, true);
            var rear = RaceDataTools.Neighbour(gs, false);
            var frontGaps = Gaps(gs, true); var rearGaps = Gaps(gs, false);
            float frontTrend = Trend(frontGaps), rearTrend = Trend(rearGaps);
            string frontName = front != null && ctx.SendDriverNames && front.CanUseName ? RadioPhraseCatalog.SafeRivalName(front.DriverRawName) : "";
            string rearName = rear != null && ctx.SendDriverNames && rear.CanUseName ? RadioPhraseCatalog.SafeRivalName(rear.DriverRawName) : "";
            if (ahead > 0 && s.ClassPosition > 1)
            {
                string who = frontName.Length > 0 ? frontName : RadioLanguage.T("dem Vordermann", "the car ahead", "el de delante");
                string trend = frontGaps.Count >= 2 && frontTrend < -.3f ? RadioLanguage.T(", du holst auf", ", and you're closing", ", y te acercas")
                    : frontGaps.Count >= 2 && frontTrend > .3f ? RadioLanguage.T(", er zieht leicht weg", ", they're pulling away a bit", ", se escapa un poco") : "";
                string gap = GermanRadioText.Interval(ahead);
                string whoN = frontName.Length > 0 ? frontName : RadioLanguage.T("der Vordermann", "the car ahead", "el de delante");
                frontLine = (RadioVariants.Pick("summary-front",
                    RadioLanguage.T("Auf " + who + " fehlen " + gap + trend + ".", gap + " to " + who + trend + ".", gap + " hasta " + who + trend + "."),
                    RadioLanguage.T(Capitalize(whoN) + " ist " + gap + " vor dir" + trend + ".", Capitalize(whoN) + " is " + gap + " up the road" + trend + ".", Capitalize(whoN) + " va " + gap + " por delante" + trend + "."),
                    RadioLanguage.T("Abstand nach vorn " + gap + trend + ".", "Gap ahead " + gap + trend + ".", "Diferencia hacia delante " + gap + trend + "."),
                    RadioLanguage.T("Nach vorn fehlen " + gap + trend + ".", gap + " to find up front" + trend + ".", "Faltan " + gap + " hacia delante" + trend + "."),
                    RadioLanguage.T("Nach vorn: " + whoN + ", " + gap + trend + ".", "Up front: " + whoN + ", " + gap + trend + ".", "Por delante: " + whoN + ", a " + gap + trend + "."),
                    RadioLanguage.T("Lücke nach vorn: " + gap + trend + ".", "Gap to the car in front: " + gap + trend + ".", "Hueco con el de delante: " + gap + trend + "."),
                    RadioLanguage.T("Vorne liegt " + whoN + " mit " + gap + trend + ".", "Ahead is " + whoN + ", " + gap + " up" + trend + ".", "Delante va " + whoN + ", a " + gap + trend + "."),
                    RadioLanguage.T("Zum Vordermann sind es " + gap + trend + ".", "It's " + gap + " to the car ahead" + trend + ".", "Hasta el de delante hay " + gap + trend + ".")));
            }
            if (behind > 0)
            {
                string who = rearName.Length > 0 ? rearName : RadioLanguage.T("der Hintermann", "the car behind", "el de detrás");
                string trend = rearGaps.Count >= 2 && rearTrend < -.3f ? RadioLanguage.T(" und kommt näher", " and closing", " y se acerca")
                    : rearGaps.Count >= 2 && rearTrend > .3f ? RadioLanguage.T(", du baust den Vorsprung aus", ", you're extending the gap", ", amplías la ventaja") : "";
                string gap = GermanRadioText.Interval(behind);
                rearLine = (RadioVariants.Pick("summary-rear",
                    RadioLanguage.T(Capitalize(who) + " liegt " + gap + " hinter dir" + trend + ".", Capitalize(who) + " is " + gap + " back" + trend + ".", Capitalize(who) + " está a " + gap + trend + "."),
                    RadioLanguage.T(Capitalize(who) + " folgt mit " + gap + trend + ".", Capitalize(who) + " follows at " + gap + trend + ".", Capitalize(who) + " te sigue a " + gap + trend + "."),
                    RadioLanguage.T(Capitalize(who) + " hängt " + gap + " hinter dir" + trend + ".", Capitalize(who) + " sits " + gap + " behind" + trend + ".", Capitalize(who) + " va " + gap + " detrás" + trend + "."),
                    RadioLanguage.T("Im Rückspiegel " + who + ", " + gap + " zurück" + trend + ".", "In the mirrors, " + who + ", " + gap + " back" + trend + ".", "En el retrovisor, " + who + ", a " + gap + trend + "."),
                    RadioLanguage.T(Capitalize(who) + " ist " + gap + " hinter dir" + trend + ".", Capitalize(who) + " is " + gap + " behind you" + trend + ".", Capitalize(who) + " va a " + gap + trend + "."),
                    RadioLanguage.T(Capitalize(who) + " fährt " + gap + " hinter dir" + trend + ".", Capitalize(who) + " runs " + gap + " behind" + trend + ".", Capitalize(who) + " rueda a " + gap + trend + "."),
                    RadioLanguage.T("Nach hinten: " + who + " mit " + gap + trend + ".", "Behind: " + who + " at " + gap + trend + ".", "Por detrás: " + who + " a " + gap + trend + "."),
                    RadioLanguage.T(Capitalize(who) + " liegt mit " + gap + " hinter dir" + trend + ".", Capitalize(who) + " trails by " + gap + trend + ".", Capitalize(who) + " viene a " + gap + trend + ".")));
            }
            var fuel = FuelEstimate.From(ctx, 1);
            string verdict = fuel?.Verdict();
            bool incidentsTight = IncidentPointsWatch.Known(s) && IncidentPointsWatch.Level(s.CurrentIncidentCount, s.MaxIncidentCount) >= 3;
            if (incidentsTight)
            {
                string c = s.CurrentIncidentCount.ToString(), m = s.MaxIncidentCount.ToString();
                if (urgent == null) urgent = (RadioVariants.Pick("summary-incidents",
                    RadioLanguage.T("Vorfallpunkte " + c + " von " + m + ".", "Incident points " + c + " of " + m + ".", "Puntos de incidente " + c + " de " + m + "."),
                    RadioLanguage.T("Achtung Vorfallpunkte: " + c + " von " + m + ".", "Watch the incident points: " + c + " of " + m + ".", "Ojo a los puntos de incidente: " + c + " de " + m + "."),
                    RadioLanguage.T("Du stehst bei " + c + " von " + m + " Vorfallpunkten.", "You're on " + c + " of " + m + " incident points.", "Llevas " + c + " de " + m + " puntos de incidente."),
                    RadioLanguage.T(c + " von " + m + " Vorfallpunkten, sauber bleiben.", c + " of " + m + " incident points, keep it clean.", c + " de " + m + " puntos de incidente, mantenlo limpio."),
                    RadioLanguage.T("Vorfallpunkte im Blick: " + c + " von " + m + ". Vorsichtig bleiben.", "Mind the incident points: " + c + " of " + m + ". Stay careful.", "Vigila los puntos de incidente: " + c + " de " + m + ". Con cuidado."),
                    RadioLanguage.T("Schon " + c + " von " + m + " Vorfallpunkten, kein unnötiges Risiko.", "Already " + c + " of " + m + " incident points, no needless risks.", "Ya " + c + " de " + m + " puntos de incidente, sin riesgos innecesarios.")));
            }

            // Der Rennkopf kennt Trends, Gefahren und Chancen; seine Einschätzung bestimmt den Schlusssatz. Ohne frische Lage die eigene Regel.
            var x = RaceMind.Latest;
            Mood mood = x != null && x.SessionId == s.SessionId && x.Fresh(ctx.NowUtc) && x.Focus != RaceFocus.None
                ? MoodOf(x.Focus, s.ClassPosition)
                : ChooseMood(s, ahead, behind, frontTrend, rearTrend, frontGaps.Count, rearGaps.Count, incidentsTight);
            // 0.54 (Mantorp 21.12.): Der Zwischenstand dauerte 37,8 s. Höchstens drei Sätze: Platz, der eigene Kampf (der nähere Gegner; wer
            // aufholt, hört den Vordermann), dann genau ein weiterer Punkt – Strafe oder Vorfallpunkte, knapper Sprit, ein Fakt zum Rennen, sonst Zuspruch.
            // Reifen, Sprit und Abstände haben eigene Berichte.
            bool closing = frontGaps.Count >= 2 && frontTrend < -.3f;
            bool rearCounts = rearLine != null && (frontLine == null || mood == Mood.Defend || behind < ahead && !closing);
            string fight = rearCounts ? rearLine : frontLine;
            if (fight != null) parts.Add(fight);
            if (rearCounts && mood == Mood.Attack) mood = behind < 3 ? Mood.Defend : Mood.Steady; // Zuspruch passt zum genannten Gegner
            string fuelLine = x != null && x.SessionId == s.SessionId && x.FuelShort ? verdict : null;
            string fact = delivered % 2 == 0 ? pace ?? (tally.Length > 0 ? tally : null) : tally.Length > 0 ? tally : null;
            foreach (string third in new[] { urgent, fuelLine, fact })
                if (third != null && parts.Count < MaxSentences) parts.Add(third);
            if (parts.Count < MaxSentences) parts.Add(Closing(mood, closingVariant[(int)mood]++, name));
            return string.Join(" ", parts);
        }

        internal static Mood MoodOf(RaceFocus focus, int classPosition)
        {
            switch (focus)
            {
                case RaceFocus.Safe: return Mood.Safe;
                case RaceFocus.Defend: return Mood.Defend;
                case RaceFocus.Attack: return Mood.Attack;
                default: return classPosition == 1 ? Mood.Leading : Mood.Steady;
            }
        }

        internal static Mood ChooseMood(SessionData s, float ahead, float behind, float frontTrend, float rearTrend, int frontSamples, int rearSamples, bool incidentsTight)
        {
            if (incidentsTight) return Mood.Safe;
            if (s.ClassPosition == 1) return behind > 0 && rearSamples >= 2 && rearTrend < -.3f ? Mood.Defend : Mood.Leading;
            if (behind > 0 && behind < 10 && rearSamples >= 2 && rearTrend < -.3f && !(ahead > 0 && frontSamples >= 2 && frontTrend < -.3f)) return Mood.Defend;
            if (ahead > 0 && (ahead < 15 || frontSamples >= 2 && frontTrend < -.3f)) return Mood.Attack;
            return Mood.Steady;
        }

        internal static string Closing(Mood mood, int variant, string name)
        {
            string n = string.IsNullOrEmpty(name) ? "" : name;
            string[] de, en, es;
            switch (mood)
            {
                case Mood.Attack:
                    de = new[] { "Push, " + n + ", den schnappst du dir!", "Jetzt Druck machen, da ist was drin.", "Weiter so, der Abstand schmilzt. Hol ihn dir!", "Gib Gas nach vorne, wir sind dran.", "Da vorne geht was, bleib dran!", "Der Abstand wird kleiner, jetzt nicht nachlassen.", "In Reichweite. Saubere Runden, dann kommt die Chance.", "Angriff! Aber mit Köpfchen." };
                    en = new[] { "Push, " + n + ", go and get him!", "Put the pressure on, there's something in it.", "Keep going, the gap is melting. Go get him!", "Push forward, we're on it.", "There's something up front, stay on it!", "The gap is coming down, don't let up now.", "Within reach. Clean laps and the chance will come.", "Attack! But keep it smart." };
                    es = new[] { "¡Aprieta, " + n + ", a por él!", "Mete presión, hay algo ahí.", "Sigue así, la distancia se reduce. ¡A por él!", "Acelera, vamos a por ello.", "Ahí delante hay algo, ¡no lo sueltes!", "La distancia baja, no aflojes ahora.", "Está a tiro. Vueltas limpias y llegará la ocasión.", "¡Al ataque! Pero con cabeza." };
                    break;
                case Mood.Defend:
                    de = new[] { "Konzentriert und sauber, " + n + ", halt ihn hinter dir.", "Saubere Linien, keine Fehler – dann kommt er nicht vorbei.", "Ruhig bleiben und die Bremspunkte treffen, wir halten die Position.", "Verteidige clever, nicht hektisch.", "Bremszonen absichern, ohne Zickzack.", "Die Position gehört uns, ruhig verteidigen.", "Keine Tür aufmachen, saubere Ausfahrten.", "Er versucht es, du bleibst cool." };
                    en = new[] { "Focused and clean, " + n + ", keep him behind.", "Clean lines, no mistakes – then he won't get by.", "Stay calm, hit your braking points, we hold the place.", "Defend smart, not frantic.", "Protect the braking zones, no weaving.", "This position is ours, defend calmly.", "Don't open the door, clean exits.", "They're trying, you stay cool." };
                    es = new[] { "Concentrado y limpio, " + n + ", mantenlo detrás.", "Trazadas limpias, sin errores, y no pasará.", "Tranquilo, clava las frenadas, mantenemos la posición.", "Defiende con cabeza, sin nervios.", "Protege las frenadas, sin zigzaguear.", "La posición es nuestra, defiende con calma.", "No abras la puerta, salidas limpias.", "Lo intenta, tú tranquilo." };
                    break;
                case Mood.Safe:
                    de = new[] { "Ab jetzt ruhig und sicher, " + n + ", kein Risiko mehr.", "Sauber ins Ziel bringen ist jetzt das Wichtigste.", "Lieber eine Zehntel liegen lassen als einen Vorfall riskieren.", "Konzentriert und sicher weiter.", "Kein Risiko mehr, wir nehmen das Ergebnis mit.", "Ruhig fahren, das Ergebnis ist wichtiger.", "Mit Gefühl ins Ziel, keine Hektik.", "Konstant und sauber, das reicht völlig." };
                    en = new[] { "Calm and safe from here, " + n + ", no more risks.", "Bringing it home clean is what matters now.", "Better to leave a tenth than risk an incident.", "Focused and safe, keep going.", "No more risk, we'll take this result.", "Drive calmly, the result matters more.", "Ease it home, no rush.", "Steady and clean, that's plenty." };
                    es = new[] { "Tranquilo y seguro desde aquí, " + n + ", sin riesgos.", "Lo importante ahora es llegar limpio.", "Mejor dejar una décima que arriesgar un incidente.", "Concentrado y seguro, sigue.", "Sin más riesgos, nos llevamos este resultado.", "Conduce tranquilo, el resultado importa más.", "Llévalo a casa con mimo, sin prisas.", "Constante y limpio, con eso basta." };
                    break;
                case Mood.Leading:
                    de = new[] { "Stark, " + n + ", du führst. Schön gleichmäßig weiter.", "Das Rennen gehört dir, bleib konzentriert.", "Kopf runter, saubere Runden, so bleibt es.", "Ruhig und schnell, genau so.", "Vorne weg, so soll es sein. Konzentriert bleiben.", "Du kontrollierst das Rennen. Weiter so.", "Führung im Griff, keine unnötigen Risiken.", "Ganz vorne. Jetzt Runde für Runde sauber abspulen." };
                    en = new[] { "Strong, " + n + ", you're leading. Nice and steady.", "The race is yours, stay focused.", "Head down, clean laps, that's how we keep it.", "Calm and quick, just like that.", "Out in front, that's how it should be. Stay focused.", "You're controlling the race. Keep it up.", "Lead under control, no needless risks.", "Right at the front. Now reel off clean laps one by one." };
                    es = new[] { "Muy bien, " + n + ", vas líder. Sigue constante.", "La carrera es tuya, concentración.", "Cabeza abajo, vueltas limpias, así se mantiene.", "Tranquilo y rápido, así.", "Por delante, así debe ser. Concentración.", "Controlas la carrera. Sigue así.", "Liderato bajo control, sin riesgos innecesarios.", "En cabeza. Ahora vuelta a vuelta, limpio." };
                    break;
                default:
                    de = new[] { "Weiter so, " + n + ", schön gleichmäßig.", "Gute Arbeit bisher, konzentriert bleiben.", "Saubere Runden fahren, der Rest kommt.", "Rhythmus halten, das passt.", "Gutes Tempo, einfach so weiterfahren.", "Alles im Plan, Kopf frei behalten.", "Solide Arbeit, wir sind zufrieden.", "Schön im Rhythmus, die Chancen kommen noch." };
                    en = new[] { "Keep it up, " + n + ", nice and steady.", "Good work so far, stay focused.", "Clean laps, the rest will come.", "Keep the rhythm, it's working.", "Good pace, just keep doing that.", "All to plan, keep a clear head.", "Solid work, we're happy.", "Nice rhythm, the chances will come." };
                    es = new[] { "Sigue así, " + n + ", constante.", "Buen trabajo hasta ahora, concentración.", "Vueltas limpias, lo demás llegará.", "Mantén el ritmo, va bien.", "Buen ritmo, sigue igual.", "Todo según el plan, cabeza despejada.", "Trabajo sólido, estamos contentos.", "Bien de ritmo, ya llegarán las ocasiones." };
                    break;
            }
            var pick = RadioLanguage.Pick(de, en, es);
            string line = RadioVariants.At(variant, pick);
            return n.Length == 0 ? line.Replace(", ,", ",").Replace(" , ", " ").Replace(",  ", ", ").Replace(", !", "!").Replace(", den", ", den") : line;
        }

        private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && call.DeliveryStartedUtc != DateTime.MinValue) { call = null; delivered++; }
            else if (call != null && !call.IsValid(gs, now)) call = null; // Lage nicht mehr ruhig: später erneut versuchen
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
