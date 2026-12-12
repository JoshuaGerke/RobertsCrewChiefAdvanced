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
        /// eine Weile auf die ruhige Minute wartet, braucht nur noch eine Sekunde Luft (kein Zweikampf); die Gelegenheit verfällt
        /// erst später.
        /// </summary>
        internal const float LateCalmSeconds = 1f;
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

        internal string Compose(RaceDataContext ctx, float ahead, float behind)
        {
            var gs = ctx.GameState; var s = gs.SessionData;
            bool half = halfWindow >= 0 && delivered == halfWindow;
            if (s.ClassPosition <= 0) return null;
            var parts = new List<string>();
            string name = AiPersonas.CleanForRadio(ctx.DriverName ?? "", 30, false);
            string rank = RaceRadioLanguage.Rank(s, s.ClassPosition);
            int start = startPosition > 0 ? startPosition : RaceStartLatch.Position(s);
            int gained = start > 0 ? start - s.ClassPosition : 0;
            string intro = name.Length > 0 ? name + ", " : "";
            string head = RadioVariants.Pick("summary-head",
                RadioLanguage.Get("race_summary_watch.quick_update"),
                RadioLanguage.Get("race_summary_watch.quick_status"),
                RadioLanguage.Get("race_summary_watch.where_we_are"),
                RadioLanguage.Get("race_summary_watch.short_update"),
                RadioLanguage.Get("race_summary_watch.progress_report"),
                RadioLanguage.Get("race_summary_watch.quick_look_at_the_race"),
                RadioLanguage.Get("race_summary_watch.situation_report"),
                RadioLanguage.Get("race_summary_watch.quick_briefing"));
            if (half)
                head = RadioVariants.Pick("summary-head-half",
                    RadioLanguage.Get("race_summary_watch.halfway_through_the_race"),
                    RadioLanguage.Get("race_summary_watch.half_the_race_is_done"),
                    RadioLanguage.Get("race_summary_watch.halfway_quick_status"),
                    RadioLanguage.Get("race_summary_watch.half_distance_where_we_are"),
                    RadioLanguage.Get("race_summary_watch.halftime_report"),
                    RadioLanguage.Get("race_summary_watch.over_the_hump_half_done"),
                    RadioLanguage.Get("race_summary_watch.half_done_quick_overview"),
                    RadioLanguage.Get("race_summary_watch.halfway_here_s_how_it_stands"));
            if (intro.Length == 0) head = Capitalize(head);
            if (gained > 0)
                parts.Add(RadioLanguage.Format(gained == 1 ? "race_summary_watch.summary_gained_single" : "race_summary_watch.summary_gained_plural", intro, head, rank, gained));
            else if (gained < 0)
                parts.Add(RadioLanguage.Format(gained == -1 ? "race_summary_watch.summary_lost_single" : "race_summary_watch.summary_lost_plural", intro, head, rank, -gained));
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
                parts.Add(RadioVariants.Pick("summary-pace-noref",
                    RadioLanguage.Format("race_summary_watch.no_clean_race_lap_yet_your", ref0),
                    RadioLanguage.Format("race_summary_watch.race_lap_times_aren_t_telling", ref0),
                    RadioLanguage.Format("race_summary_watch.no_clean_race_lap_yet_reference", ref0),
                    RadioLanguage.Format("race_summary_watch.race_laps_don_t_say_much", ref0),
                    RadioLanguage.Format("race_summary_watch.pace_comparison_once_there_s_a", ref0),
                    RadioLanguage.Format("race_summary_watch.today_s_benchmark_still_waiting_for", ref0)));
                pb = -1;
            }
            if (pb > 10 && cb > 10 && pb < 3600 && cb < 3600)
            {
                string own = LocalAnswers.LapTime(pb);
                if (pb - cb < .05f && ClassFieldHasTimes(gs))
                    parts.Add(RadioVariants.Pick("summary-pace-best",
                        RadioLanguage.Format("race_summary_watch.your_is_the_fastest_lap_in", own),
                        RadioLanguage.Format("race_summary_watch.with_you_hold_the_class_best", own),
                        RadioLanguage.Format("race_summary_watch.nobody_in_your_class_has_gone", own),
                        RadioLanguage.Format("race_summary_watch.the_class_best_is_yours", own),
                        RadioLanguage.Format("race_summary_watch.fastest_lap_in_class_your_strong", own),
                        RadioLanguage.Format("race_summary_watch.you_hold_your_class_benchmark_with", own)));
                else if (pb - cb >= .05f)
                {
                    string gap = GermanRadioText.Interval(pb - cb);
                    parts.Add(RadioVariants.Pick("summary-pace",
                        RadioLanguage.Format("race_summary_watch.your_personal_best_is_the_class", own, gap),
                        RadioLanguage.Format("race_summary_watch.on_pace_you_re_off_the", gap),
                        RadioLanguage.Format("race_summary_watch.personal_best_behind_the_class_best", own, gap),
                        RadioLanguage.Format("race_summary_watch.you_re_off_the_class_best", gap, own),
                        RadioLanguage.Format("race_summary_watch.the_class_best_is_quicker_your", gap, own),
                        RadioLanguage.Format("race_summary_watch.pace_check_is_your_best_off", own, gap)));
                }
            }
            // Rennverständnis (Rob 21.11.): Was ist auf der Strecke passiert? Überholbilanz und Hauptrivale aus der Rennchronik.
            var chronicle = RaceChronicle.Current;
            string tally = chronicle.Session == s.SessionId && chronicle.Type == SessionType.Race ?
                RaceStory.TallyText(chronicle, ctx.SendDriverNames, tallyVariant++) : "";
            if (tally.Length > 0) parts.Add(tally);
            if (gs.PenaltiesData.NumOutstandingPenalties > 0)
                parts.Add(gs.PenaltiesData.NumOutstandingPenalties == 1 ? RadioLanguage.Get("race_summary_watch.one_penalty_is_still_open")
                    : RadioLanguage.Format("race_summary_watch.penalties_still_open", gs.PenaltiesData.NumOutstandingPenalties));

            var front = RaceDataTools.Neighbour(gs, true);
            var rear = RaceDataTools.Neighbour(gs, false);
            var frontGaps = Gaps(gs, true); var rearGaps = Gaps(gs, false);
            float frontTrend = Trend(frontGaps), rearTrend = Trend(rearGaps);
            string frontName = front != null && ctx.SendDriverNames && front.CanUseName ? RadioPhraseCatalog.SafeRivalName(front.DriverRawName) : "";
            string rearName = rear != null && ctx.SendDriverNames && rear.CanUseName ? RadioPhraseCatalog.SafeRivalName(rear.DriverRawName) : "";
            if (ahead > 0 && s.ClassPosition > 1)
            {
                string who = frontName.Length > 0 ? frontName : RadioLanguage.Get("backmarker_watch.the_car_ahead");
                string trend = frontGaps.Count >= 2 && frontTrend < -.3f ? RadioLanguage.Get("race_summary_watch.and_you_re_closing")
                    : frontGaps.Count >= 2 && frontTrend > .3f ? RadioLanguage.Get("race_summary_watch.they_re_pulling_away_a_bit") : "";
                string gap = GermanRadioText.Interval(ahead);
                string whoN = frontName.Length > 0 ? frontName : RadioLanguage.Get("endgame_brief_watch.the_car_ahead");
                parts.Add(RadioVariants.Pick("summary-front",
                    RadioLanguage.Format("race_summary_watch.to", who, gap, trend),
                    RadioLanguage.Format("race_summary_watch.is_up_the_road", Capitalize(whoN), gap, trend),
                    RadioLanguage.Format("race_summary_watch.gap_ahead", gap, trend),
                    RadioLanguage.Format("race_summary_watch.to_find_up_front", gap, trend),
                    RadioLanguage.Format("race_summary_watch.up_front", whoN, gap, trend),
                    RadioLanguage.Format("race_summary_watch.gap_to_the_car_in_front", gap, trend),
                    RadioLanguage.Format("race_summary_watch.ahead_is_up", whoN, gap, trend),
                    RadioLanguage.Format("race_summary_watch.it_s_to_the_car_ahead", gap, trend)));
            }
            if (behind > 0)
            {
                string who = rearName.Length > 0 ? rearName : RadioLanguage.Get("backmarker_watch.the_car_behind");
                string trend = rearGaps.Count >= 2 && rearTrend < -.3f ? RadioLanguage.Get("race_summary_watch.and_closing")
                    : rearGaps.Count >= 2 && rearTrend > .3f ? RadioLanguage.Get("race_summary_watch.you_re_extending_the_gap") : "";
                string gap = GermanRadioText.Interval(behind);
                parts.Add(RadioVariants.Pick("summary-rear",
                    RadioLanguage.Format("race_summary_watch.is_back", Capitalize(who), gap, trend),
                    RadioLanguage.Format("race_summary_watch.follows_at", Capitalize(who), gap, trend),
                    RadioLanguage.Format("race_summary_watch.sits_behind", Capitalize(who), gap, trend),
                    RadioLanguage.Format("race_summary_watch.in_the_mirrors_back", who, gap, trend),
                    RadioLanguage.Format("race_summary_watch.is_behind_you", Capitalize(who), gap, trend),
                    RadioLanguage.Format("race_summary_watch.runs_behind", Capitalize(who), gap, trend),
                    RadioLanguage.Format("race_summary_watch.behind_at", who, gap, trend),
                    RadioLanguage.Format("race_summary_watch.trails_by", Capitalize(who), gap, trend)));
            }
            var fuel = FuelEstimate.From(ctx, 1);
            string verdict = fuel?.Verdict();
            if (verdict != null) parts.Add(verdict);
            string tyres = OwnTyreAnswer.Brief(gs);
            if (tyres != null) parts.Add(tyres);
            bool incidentsTight = IncidentPointsWatch.Known(s) && IncidentPointsWatch.Level(s.CurrentIncidentCount, s.MaxIncidentCount) >= 3;
            if (incidentsTight)
            {
                string c = s.CurrentIncidentCount.ToString(), m = s.MaxIncidentCount.ToString();
                parts.Add(RadioVariants.Pick("summary-incidents",
                    RadioLanguage.Format("ai_team_service.incident_points_of", c, m),
                    RadioLanguage.Format("race_summary_watch.watch_the_incident_points_of", c, m),
                    RadioLanguage.Format("race_summary_watch.you_re_on_of_incident_points", c, m),
                    RadioLanguage.Format("race_summary_watch.of_incident_points_keep_it_clean", c, m),
                    RadioLanguage.Format("race_summary_watch.mind_the_incident_points_of_stay", c, m),
                    RadioLanguage.Format("race_summary_watch.already_of_incident_points_no_needless", c, m)));
            }

            // Der Rennkopf kennt Trends, Gefahren und Chancen; seine Einschätzung bestimmt den Schlusssatz. Ohne frische Lage die eigene Regel.
            var x = RaceMind.Latest;
            Mood mood = x != null && x.SessionId == s.SessionId && x.Fresh(ctx.NowUtc) && x.Focus != RaceFocus.None
                ? MoodOf(x.Focus, s.ClassPosition)
                : ChooseMood(s, ahead, behind, frontTrend, rearTrend, frontGaps.Count, rearGaps.Count, incidentsTight);
            parts.Add(Closing(mood, closingVariant[(int)mood]++, name));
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
            string key;
            switch (mood)
            {
                case Mood.Attack: key = "race_summary_watch.closing_attack"; break;
                case Mood.Defend: key = "race_summary_watch.closing_defend"; break;
                case Mood.Safe: key = "race_summary_watch.closing_safe"; break;
                case Mood.Leading: key = "race_summary_watch.closing_leading"; break;
                default: key = "race_summary_watch.closing_steady"; break;
            }
            string line = RadioVariants.At(variant, RadioLanguage.Pick(key)).Replace("{0}", n);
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
