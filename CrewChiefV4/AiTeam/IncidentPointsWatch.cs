using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Vorfallpunkte (RaceRoom, iRacing) und Tracklimit-Verstöße (alle Sims), P7 nach Robs Entscheidung vom 28.11.2026:
    /// <list type="bullet">
    /// <item><b>Mit Limit:</b> je eine Warnung bei einem Drittel, zwei Dritteln, kurz vor dem Limit, beim letzten Punkt und beim
    /// Erreichen – jede Stufe nur einmal und nur beim Anstieg, die Formulierungen wechseln. Kurz vor dem Limit deutlich:
    /// „Rob, jetzt kannst du dir nicht mehr viel erlauben …“.</item>
    /// <item><b>Ohne Limit:</b> trotzdem bis zu drei Hinweise im Rennen, nach Dritteln der Renndistanz (Zeit oder Runden) – nur wenn
    /// im Abschnitt Punkte oder Tracklimit-Verstöße dazugekommen sind, und ohne ein Limit zu behaupten.</item>
    /// </list>
    /// iRacing Navarra 28.11.: Die ersten Punkte (2, 4) kamen in der Startphase, die erste Warnung erst bei 11 von 17, zwei Minuten
    /// später Disqualifikation. Mit Dritteln kommt die erste Warnung bei 6. „Erster Vorfallpunkt, Stand 2 von 17“ (T11) gibt es nicht mehr.
    /// </summary>
    internal sealed class IncidentPointsWatch
    {
        private int session = int.MinValue, last = -1, reportedLevel, variant;
        private ObservedRaceCall call;
        // Ohne Limit: Stand zu Beginn des laufenden Renndrittels und wie viele Hinweise schon kamen.
        private int thirdStartPoints = -1, thirdStartCuts = -1, thirdsChecked;
        private static long lastDetectedTicks;

        internal static bool Known(SessionData s) =>
            s != null && s.HasLimitedIncidents && s.MaxIncidentCount > 0 && s.MaxIncidentCount < 10000 &&
            s.CurrentIncidentCount >= 0 && s.CurrentIncidentCount <= s.MaxIncidentCount + 50;

        /// <summary>Hat Mik Vorfallpunkte innerhalb von <paramref name="span"/> erkannt oder gemeldet (für Bens Fokus-Satz, N10)?</summary>
        internal static bool SpokeRecently(DateTime now, TimeSpan span)
        {
            long t = System.Threading.Interlocked.Read(ref lastDetectedTicks);
            return t > 0 && now.Ticks >= t && now.Ticks - t <= span.Ticks;
        }

        internal void Reset() { session = int.MinValue; last = -1; reportedLevel = 0; call = null; thirdStartPoints = thirdStartCuts = -1; thirdsChecked = 0; }

        /// <summary>Punkte, ab denen „kurz vor dem Limit“ gilt: höchstens ein Sechstel des Limits übrig, mindestens 2.</summary>
        internal static int CloseMargin(int max) => Math.Max(2, max / 6);

        /// <summary>Stufe 0 = nichts, 1 = ein Drittel, 2 = zwei Drittel, 3 = kurz vor dem Limit, 4 = noch ein Punkt, 5 = Limit erreicht.</summary>
        internal static int Level(int count, int max)
        {
            if (max <= 0 || count <= 0) return 0;
            int left = max - count;
            if (left <= 0) return 5;
            if (left <= 1) return 4;
            if (left <= CloseMargin(max)) return 3;
            if (count * 3 >= max * 2) return 2;
            if (count * 3 >= max) return 1;
            return 0;
        }

        /// <summary>Anteil der Renndistanz (0..1) aus Zeit oder Runden; NaN, wenn unbekannt.</summary>
        internal static double RaceProgress(SessionData s)
        {
            if (s == null) return double.NaN;
            if (s.SessionHasFixedTime && s.SessionTotalRunTime > 60) return Math.Max(0, Math.Min(1, s.SessionRunningTime / s.SessionTotalRunTime));
            if (s.SessionNumberOfLaps > 0) return Math.Max(0, Math.Min(1, s.CompletedLaps / (double)s.SessionNumberOfLaps));
            if (s.SessionTotalRunTime > 60) return Math.Max(0, Math.Min(1, s.SessionRunningTime / s.SessionTotalRunTime));
            return double.NaN;
        }

        /// <summary>Prüfpunkte ohne Limit: nach einem Drittel, nach zwei Dritteln und kurz vor Schluss (90 %).</summary>
        internal static readonly double[] ThirdMarks = { 1 / 3.0, 2 / 3.0, .9 };

        internal void Observe(GameStateData gs, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (Known(s)) ObserveLimited(gs, s, now);
            else ObserveThirds(gs, s, now);
        }

        private void ObserveLimited(GameStateData gs, SessionData s, DateTime now)
        {
            int count = s.CurrentIncidentCount, max = s.MaxIncidentCount;
            if (last < 0) { last = count; reportedLevel = Level(count, max); return; } // Beim Verbinden mitten im Rennen: Ausgangsstand, keine Meldung
            if (count <= last) { last = Math.Min(last, count); return; }
            last = count;
            int level = Level(count, max);
            if (level <= reportedLevel) return;  // jede Stufe einmal, nur beim Anstieg
            reportedLevel = level;
            // Suzuka 06.12.: Bei 16/17 kamen Kick-Warnung der Rennleitung und „ganz knapp vor dem Limit“ 8 s nacheinander. Die
            // Rennleitung sagt es genauer; ab Stufe 4 entfällt unsere Ansage, wenn sie gerade kam. Stufe 4/5 sonst mit Vorrang.
            Offer(gs, now, Text(level, count, max, variant++), "game_incident_counter_and_session_limit;level=" + level,
                level >= 4 ? 9 : level == 3 ? 7 : level == 2 ? 5 : 4, level >= 3 ? 20 : 30,
                live => live.SessionData.CurrentIncidentCount == count && (level < 4 || !NativeRaceControl.KickWarnedRecently(DateTime.UtcNow)));
        }

        /// <summary>
        /// Ohne Limit (z. B. iRacing ohne Vorfalllimit, Sims nur mit Tracklimit-Zähler): im Rennen nach jedem Renndrittel ein kurzer
        /// Hinweis, wenn im Abschnitt Vorfallpunkte oder Tracklimit-Verstöße dazugekommen sind. Höchstens drei je Rennen.
        /// </summary>
        private void ObserveThirds(GameStateData gs, SessionData s, DateTime now)
        {
            if (s.SessionType != SessionType.Race) return;
            int points = s.CurrentIncidentCount >= 0 && s.CurrentIncidentCount < 10000 ? s.CurrentIncidentCount : -1;
            int cuts = gs.PenaltiesData.CutTrackWarnings >= 0 && gs.PenaltiesData.CutTrackWarnings < 1000 ? gs.PenaltiesData.CutTrackWarnings : -1;
            if (s.SessionPhase != SessionPhase.Green && s.SessionPhase != SessionPhase.Checkered && s.SessionPhase != SessionPhase.FullCourseYellow) return;
            double progress = RaceProgress(s);
            if (double.IsNaN(progress)) return;
            if (thirdStartPoints < 0 && thirdStartCuts < 0)
            {
                // Erst ab dem Start zählen; wer mitten im Rennen verbindet, bekommt erst den nächsten vollen Abschnitt.
                thirdStartPoints = points; thirdStartCuts = cuts;
                while (thirdsChecked < ThirdMarks.Length && progress >= ThirdMarks[thirdsChecked]) thirdsChecked++;
                return;
            }
            if (thirdsChecked >= ThirdMarks.Length || progress < ThirdMarks[thirdsChecked]) return;
            int mark = thirdsChecked++;
            int newPoints = points >= 0 && thirdStartPoints >= 0 ? points - thirdStartPoints : 0;
            int newCuts = cuts >= 0 && thirdStartCuts >= 0 ? cuts - thirdStartCuts : 0;
            thirdStartPoints = points; thirdStartCuts = cuts;
            if (newPoints <= 0 && newCuts <= 0) { LiveDiagnostics.Decision("incident-points", "skipped", "race_third_" + (mark + 1) + "_clean"); return; }
            Offer(gs, now, ThirdText(mark, Math.Max(0, newPoints), points, Math.Max(0, newCuts), variant++),
                "race_third_" + (mark + 1) + "_without_limit;points+" + newPoints + ";cuts+" + newCuts, 3, 40, null);
        }

        private void Offer(GameStateData gs, DateTime now, string text, string evidence, int priority, int seconds, Func<GameStateData, bool> valid)
        {
            var s = gs.SessionData;
            call = new ObservedRaceCall
            {
                Topic = "incident-points", Text = text, Evidence = evidence, Member = TeamMember.Mik,
                Priority = priority, Position = -1, SessionId = s.SessionId, SessionType = s.SessionType,
                DetectedUtc = now, ExpiresUtc = now.AddSeconds(seconds), AdditionalValidity = valid
            };
            System.Threading.Interlocked.Exchange(ref lastDetectedTicks, now.Ticks);
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        /// <summary>Hinweis nach einem Renndrittel ohne Limit. Kein Limit behaupten, nur was dazukam.</summary>
        internal static string ThirdText(int mark, int newPoints, int totalPoints, int newCuts, int variant)
        {
            string part = mark == 0 ? RadioLanguage.Get("incident_points_watch.in_the_first_third_of_the") :
                mark == 1 ? RadioLanguage.Get("incident_points_watch.in_the_second_third") :
                RadioLanguage.Get("incident_points_watch.since_the_second_third");
            string what;
            string pts = newPoints == 1 ? RadioLanguage.Get("incident_points_watch.one_incident_point") :
                newPoints.ToString(RadioLanguage.Culture) + RadioLanguage.Get("incident_points_watch.incident_points");
            string cut = newCuts == 1 ? RadioLanguage.Get("incident_points_watch.one_track_limit_warning") :
                newCuts.ToString(RadioLanguage.Culture) + RadioLanguage.Get("incident_points_watch.track_limit_warnings");
            if (newPoints > 0 && newCuts > 0) what = pts + RadioLanguage.Get("top_speed_watch.and") + cut;
            else what = newPoints > 0 ? pts : cut;
            string total = newPoints > 0 && totalPoints > newPoints
                ? RadioLanguage.Format("incident_points_watch.in_total", totalPoints) : "";
            return RadioVariants.At(variant,
                RadioLanguage.Format("incident_points_watch.info_keep_it_clean_rob", part, what, total),
                RadioLanguage.Format("incident_points_watch.quick_tally_a_bit_calmer_on", part, what, total),
                RadioLanguage.Format("incident_points_watch.rob_better_leave_a_tenth", part, what, total),
                RadioLanguage.Format("incident_points_watch.noted_stay_calm", part, what, total),
                RadioLanguage.Format("incident_points_watch.for_info_a_bit_more_margin", part, what, total),
                RadioLanguage.Format("incident_points_watch.incident_tally_clean_is_fast", part, what, total));
        }

        internal static string Text(int level, int count, int max, int variant)
        {
            string c = count.ToString(RadioLanguage.Culture), m = max.ToString(RadioLanguage.Culture), left = (max - count).ToString(RadioLanguage.Culture);
            switch (level)
            {
                case 5:
                    return RadioVariants.At(variant,
                        RadioLanguage.Format("incident_points_watch.rob_the_incident_limit_is_reached", c, m),
                        RadioLanguage.Format("incident_points_watch.limit_reached_rob_of_incident_points", c, m),
                        RadioLanguage.Format("incident_points_watch.rob_of_the_incident_points_are", c, m),
                        RadioLanguage.Format("incident_points_watch.the_incident_limit_is_full_of", c, m),
                        RadioLanguage.Format("incident_points_watch.no_incident_points_left_of", c, m),
                        RadioLanguage.Format("incident_points_watch.limit_reached_at_of_incident_points", c, m));
                case 4:
                    return RadioVariants.At(variant,
                        RadioLanguage.Get("incident_points_watch.careful_rob_one_more_incident_point"),
                        RadioLanguage.Format("incident_points_watch.of_incident_points_one_more_and", c, m),
                        RadioLanguage.Get("incident_points_watch.rob_final_warning_one_point_left"),
                            RadioLanguage.Get("incident_points_watch.one_point_left_to_the_limit"),
                            RadioLanguage.Format("incident_points_watch.of_a_single_point_left_no", c, m),
                            RadioLanguage.Get("incident_points_watch.right_at_the_limit_one_point"));
                case 3:
                    return RadioVariants.At(variant,
                        RadioLanguage.Format("incident_points_watch.rob_you_can_t_afford_much", c, m, left),
                        RadioLanguage.Format("incident_points_watch.it_s_getting_tight_rob_of", c, m, left),
                        RadioLanguage.Format("incident_points_watch.of_incident_points_close_to_the", c, m),
                            RadioLanguage.Format("incident_points_watch.incident_points_of_only_to_spare", c, m, left),
                            RadioLanguage.Format("incident_points_watch.careful_of_more_points_and_it", c, m, left),
                            RadioLanguage.Format("incident_points_watch.we_re_at_of_drive_calmly", c, m, left));
                case 2:
                    return RadioVariants.At(variant,
                        RadioLanguage.Format("incident_points_watch.two_thirds_of_the_incident_points", c, m),
                        RadioLanguage.Format("incident_points_watch.of_incident_points_left_so_no", c, m, left),
                        RadioLanguage.Format("incident_points_watch.incident_points_at_of_two_thirds", c, m),
                            RadioLanguage.Format("incident_points_watch.incident_points_of_go_easy_on", c, m),
                            RadioLanguage.Format("incident_points_watch.two_thirds_used_of_clean_driving", c, m),
                            RadioLanguage.Format("incident_points_watch.incident_points_of_left_leave_a", c, m, left));
                default:
                    return RadioVariants.At(variant,
                        RadioLanguage.Format("incident_points_watch.info_a_third_of_the_incident", c, m),
                        RadioLanguage.Format("incident_points_watch.incident_points_now_of_a_third", c, m),
                        RadioLanguage.Format("incident_points_watch.for_info_of_incident_points_left", c, m, left),
                            RadioLanguage.Format("incident_points_watch.a_third_of_the_incident_points", c, m),
                            RadioLanguage.Format("incident_points_watch.incident_points_of_no_need_to", c, m));
            }
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool mikEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || !mikEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
