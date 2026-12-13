using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Rennfortschritt ohne KI und deshalb sofort: noch zwei Runden, letzte Runde, Zielflagge.
    /// Ersetzt im Modus "Nur noch das KI-Team spricht" die Rundenzähler-Ansagen von Crew Chief.
    /// </summary>
    public class LapWatch
    {
        private int lastCalledLap = -1;
        /// <summary>Runde, in der „letzte Runde“ schon angesagt wurde (über Rundenzahl oder Uhr).</summary>
        private int lastLapAnnounced = -1;
        private int pendingLap = -1;
        private float pendingSince;
        private bool finishCalled, timedClockCalled;
        private ObservedRaceCall disqualification;
        private const string DisqualificationGroup = "race-disqualified";
        private readonly RadioVariantCursor disqualificationVariants = new RadioVariantCursor();

        internal static string DriverAddress(string driverName)
        {
            string name = AiPersonas.CleanForRadio(driverName ?? "", 30, false);
            return string.IsNullOrWhiteSpace(name) ? "" : ", " + name;
        }

        internal static IEnumerable<string> DisqualificationPhrases(string driverName)
        {
            var catalog = RadioPhraseCatalog.Current;
            string address = DriverAddress(driverName);
            for (int variant = 0; variant < catalog.Count(DisqualificationGroup); variant++)
                yield return catalog.Format(DisqualificationGroup, variant, address);
        }
        private int lastLapVariant;
        private static string[] LastLapMotivation => RadioLanguage.Pick("lap_watch.clean_to_the_flag");
        private readonly RaceRadioLanguage language = new RaceRadioLanguage();

        public void Reset(bool sameDisqualification = false)
        {
            lastCalledLap = pendingLap = lastLapAnnounced = -1;
            finishCalled = timedClockCalled = false; ForgetTimedFinish();
            if (!sameDisqualification) disqualification = null;
        }

        internal static bool ConfirmedDisqualification(GameStateData state) =>
            state != null && state.SessionData.SessionType == SessionType.Race &&
            state.SessionData.SessionPhase == SessionPhase.Finished && state.SessionData.IsDisqualified;

        internal static bool SameDisqualification(GameStateData previous, GameStateData current) =>
            ConfirmedDisqualification(previous) && ConfirmedDisqualification(current) &&
            previous.SessionData.SessionId == current.SessionData.SessionId &&
            previous.SessionData.CompletedLaps == current.SessionData.CompletedLaps &&
            previous.SessionData.TrackDefinition?.name == current.SessionData.TrackDefinition?.name;

        internal ObservedRaceCall TakeDisqualification(GameStateData current, DateTime now, bool busy, string driverName = null)
        {
            if (!ConfirmedDisqualification(current)) return null;
            if (disqualification == null)
            {
                var catalog = RadioPhraseCatalog.Current;
                int variant = disqualificationVariants.Select(DisqualificationGroup, catalog.Count(DisqualificationGroup));
                disqualification = new ObservedRaceCall {
                    Topic = DisqualificationGroup, Text = catalog.Format(DisqualificationGroup, variant, DriverAddress(driverName)),
                    Member = TeamMember.Mik,
                    Evidence = "confirmed_player_disqualification", Priority = 7, AllowPitlane = true, Position = -1,
                    SessionId = current.SessionData.SessionId, SessionType = SessionType.Race,
                    DetectedUtc = now, ExpiresUtc = now.AddSeconds(30), AdditionalValidity = ConfirmedDisqualification
                };
                disqualification.BindVariant(disqualificationVariants, DisqualificationGroup, variant);
                LiveDiagnostics.Decision(disqualification.Topic, "detected", disqualification.Evidence,
                    disqualification.Text, disqualification.EventId);
            }
            return !busy && disqualification.IsValid(current, now) && disqualification.TryReserve(now) ? disqualification : null;
        }

        /// <summary>
        /// Restrunden inklusive der aktuellen, -1 = unbekannt. Rundenrennen: vom Spiel. Zeitrennen: nur eine
        /// positive Schätzung zur aktuellen Runde bei gültiger Restzeit oder ein explizites letztes-Runden-Signal.
        /// Das Ablaufen der Uhr allein beweist bei möglichen Zusatzrunden keine letzte Runde.
        /// </summary>
        public static int LapsLeft(SessionData s)
        {
            if (s == null) return -1;
            if (s.IsLastLap || (s.SessionType == SessionType.Race && s.SessionPhase == SessionPhase.Checkered)) return 1;
            // Monza 21.11.: „Voraussichtlich noch zwei Runden“, als die Uhr schon bei null stand. Das Lagebild rechnet die
            // Restrunden aus Uhr, Führendem und eigenem Tempo direkt aus der Sim.
            int field = FieldLapsLeft(s);
            if (field >= 1) return field;
            int planned = Volatile.Read(ref timedFinalLap);
            if (s.SessionHasFixedTime && s.SessionType == SessionType.Race && planned >= 0 && s.SessionId == Volatile.Read(ref timedFinalSession))
            {
                int left = planned - s.CompletedLaps + 1;
                if (left >= 1 && left <= 4) return left;
            }
            if (!s.SessionHasFixedTime)
                return s.SessionLapsRemaining > 0 && s.SessionLapsRemaining < 10000 ? s.SessionLapsRemaining : -1;
            return LapsAreEstimated(s) ? CrewChiefV4.Events.Fuel.EstimatedLapsRemaining : -1;
        }

        /// <summary>Restrunden aus dem Lagebild (direkt aus der Sim), -1 = keines oder nicht dieselbe Session.</summary>
        internal static int FieldLapsLeft(SessionData s)
        {
            var v = Field.FieldService.Fresh(1);
            if (v == null || s == null || v.Player == null || v.PlayerLapsLeft < 0) return -1;
            bool same = v.Session == Field.FieldSession.Race ? s.SessionType == SessionType.Race :
                v.Session == Field.FieldSession.Qualify ? s.SessionType == SessionType.Qualify || s.SessionType == SessionType.PrivateQualify :
                v.Session == Field.FieldSession.Practice ? s.SessionType == SessionType.Practice || s.SessionType == SessionType.LonePractice : false;
            if (!same || v.Player.CompletedLaps != s.CompletedLaps) return -1;
            // 0.48 (LMU Paul Ricard 05.12.): „Das ist die letzte Runde!“ – es kam noch eine. Ob der Führende vor oder nach Ablauf der
            // Uhr an die Linie kommt, entschieden 1,5 s. Knapp heißt unbekannt; nach Ablauf der Uhr entscheidet PlanTimedFinish.
            return v.PlayerLapsLeftUncertain && v.PlayerLapsLeft <= 2 ? -1 : v.PlayerLapsLeft;
        }

        public static bool LapsAreEstimated(SessionData s)
        {
            if (FieldLapsLeft(s) >= 1) return false;
            int estimate = CrewChiefV4.Events.Fuel.EstimatedLapsRemaining;
            return s != null && s.SessionHasFixedTime && !s.IsLastLap && s.SessionPhase != SessionPhase.Checkered &&
                Finite(s.SessionTimeRemaining) && s.SessionTimeRemaining > 0 &&
                CrewChiefV4.Events.Fuel.EstimatedLapsRemainingAtLap == s.CompletedLaps && estimate > 0 && estimate < 10000;
        }

        public static bool OnLastLap(SessionData s)
        {
            return s != null && s.SessionType == SessionType.Race && (s.SessionPhase == SessionPhase.Checkered || (!LapsAreEstimated(s) && LapsLeft(s) == 1));
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }

        private static int timedFinalSession = int.MinValue, timedFinalLap = -1;

        /// <summary>
        /// Zeitrennen bei Ablauf der Uhr: Wer zuerst über die Linie kommt – der Führende oder wir –, entscheidet, ob unsere laufende
        /// Runde die letzte ist. Gleiches Tempo angenommen, zählt der Anteil der Runde. Zusatzrunden des Formats kommen dazu.
        /// Gibt die Rundenzahl (CompletedLaps während der letzten Runde) zurück oder -1, wenn es nicht belegt ist.
        /// </summary>
        internal static int PlanTimedFinish(GameStateData current)
        {
            var s = current.SessionData;
            float length = s.TrackDefinition == null ? 0 : s.TrackDefinition.trackLength;
            int extra = Math.Max(0, Math.Min(5, s.ExtraLapsAfterTimedSessionComplete));
            bool currentIsLast;
            if (s.OverallPosition == 1) currentIsLast = true;
            else
            {
                OpponentData leader = null;
                foreach (var o in current.OpponentData.Values)
                    if (o != null && o.IsActive && o.OverallPosition == 1) { if (leader != null) return -1; leader = o; }
                float own = current.PositionAndMotionData.DistanceRoundTrack;
                if (leader == null || !(length > 100) || !Finite(leader.DistanceRoundTrack) || !Finite(own) ||
                    leader.DistanceRoundTrack < 0 || own < 0 || own > length * 1.01f) return -1;
                double leaderShare = (leader.DistanceRoundTrack % length) / length, ownShare = own / length;
                currentIsLast = leaderShare >= ownShare; // Der Führende ist näher an der Linie und nimmt die Flagge vor uns
            }
            int lap = s.CompletedLaps + (currentIsLast ? 0 : 1) + extra;
            Volatile.Write(ref timedFinalLap, lap);
            Volatile.Write(ref timedFinalSession, s.SessionId);
            return lap;
        }

        internal static void ForgetTimedFinish() { Volatile.Write(ref timedFinalLap, -1); Volatile.Write(ref timedFinalSession, int.MinValue); }

        private static bool TimedClockElapsed(SessionData s)
        {
            // LMU 20.11.: Die Restzeit läuft dort nach Ablauf ins Negative (−3,7 s an der Linie); „== 0“ traf nie, die letzte Runde
            // wurde nicht angesagt. Abgelaufen ist abgelaufen, egal ob 0 oder darunter.
            return s.SessionHasFixedTime && Finite(s.SessionTimeRemaining) && s.SessionTimeRemaining <= 0 && Finite(s.SessionTotalRunTime) &&
                s.SessionTotalRunTime > 0 && Finite(s.SessionRunningTime) && s.SessionRunningTime >= s.SessionTotalRunTime;
        }

        /// <summary>Ein Telemetrie-Tick. gapAhead/gapBehind in Sekunden, &lt;= 0 = unbekannt. Liefert den Funkspruch oder null.</summary>
        internal string ReferenceTemplate { get; private set; }
        /// <summary>Gegnernamen erlaubt (Einstellung „Fahrernamen an KI übermitteln“); steuert die Podiumsnamen beim Rennende.</summary>
        internal bool SendDriverNames = true;

        /// <summary>
        /// Rob 16.11.2026: Zum Rennende Sieger und Podium mit Namen, dazu der eigene Platz. Nur aus der gemeldeten Endwertung der eigenen
        /// Klasse und nur mit eindeutigen Plätzen 1 bis 3; sonst nichts.
        /// </summary>
        internal static string Podium(GameStateData gs, bool names)
        {
            if (!names || gs == null) return "";
            var s = gs.SessionData;
            int own = s.ClassPosition;
            var byPos = new System.Collections.Generic.Dictionary<int, string>();
            foreach (var o in gs.OpponentData.Values)
            {
                if (o == null || o.ClassPosition < 1 || o.ClassPosition > 3 || !o.CanUseName) continue;
                if (gs.carClass != null && o.CarClass != null && !CarData.IsCarClassEqual(gs.carClass, o.CarClass, false)) continue;
                if (byPos.ContainsKey(o.ClassPosition)) return ""; // nicht eindeutig: lieber nichts sagen
                byPos[o.ClassPosition] = RadioPhraseCatalog.SafeRivalName(o.DriverRawName);
            }
            string Name(int p) => p == own ? null : byPos.TryGetValue(p, out var n) && !string.IsNullOrWhiteSpace(n) ? n : null;
            if (own == 1)
            {
                string second = Name(2), third = Name(3);
                if (second == null) return "";
                return third != null
                    ? RadioLanguage.Format("lap_watch.behind_you_two", second, third)
                    : RadioLanguage.Format("lap_watch.behind_you_one", second);
            }
            string winner = Name(1);
            if (winner == null) return "";
            if (RadioLanguage.IsGerman)
            {
                var placed = new[] { 2, 3 }.Where(p => p != own && Name(p) != null).Select((p, i) => (p == 2 ? "Zweiter" : "Dritter") + (i == 0 ? " wurde " : " ") + Name(p)).ToArray();
                return " Gewonnen hat " + winner + (placed.Length > 0 ? ", " + string.Join(", ", placed) : "") + ".";
            }
            var others = new[] { 2, 3 }.Where(p => p != own).Select(Name).Where(n => n != null).ToArray();
            if (others.Length == 0) return RadioLanguage.Format("lap_watch.winner_only", winner);
            if (others.Length == 1) return RadioLanguage.Format("lap_watch.winner_and_podium_one", winner, others[0]);
            return RadioLanguage.Format("lap_watch.winner_and_podium_two", winner, others[0], others[1]);
        }
        internal bool IncludesFrontGap { get; private set; }
        internal string CoreCall { get; private set; }

        public string Evaluate(GameStateData previous, GameStateData current, float gapAhead, float gapBehind, bool minimalMode,
            bool preciseFront = true, string rivalName = null, string finalTactic = null, string driverName = null)
        {
            ReferenceTemplate = null;
            IncludesFrontGap = false;
            CoreCall = null;
            if (previous == null || current == null || current.SessionData.SessionType != SessionType.Race ||
                previous.SessionData.SessionType != SessionType.Race || previous.SessionData.SessionId != current.SessionData.SessionId)
            {
                return null;
            }
            var s = current.SessionData;
            var ps = previous.SessionData;
            bool separate = RaceRadioLanguage.SeparateClass(s);
            string rank = s.ClassPosition > 0 ? RaceRadioLanguage.Rank(s, s.ClassPosition) + "." : "";
            string duel = separate ? "" : Duel(gapAhead, gapBehind);
            if (s.SessionPhase == SessionPhase.Finished && ps.SessionPhase != SessionPhase.Finished && !finishCalled)
            {
                finishCalled = true;
                string finish = language.Finish(s);
                return finish == null ? null : finish + (s.IsDNF || s.IsDisqualified ? "" : Podium(current, SendDriverNames));
            }
            // 0.53.3 (iRacing Summit Point 12.12.): „Zielflagge! Jetzt nur noch sauber über die Linie. Platz 15.“ – Rob stand seit sieben
            // Minuten mit dem kaputten Auto in der Box.
            if (s.SessionPhase == SessionPhase.Checkered && ps.SessionPhase == SessionPhase.Green && current.PitData.InPitlane &&
                current.PositionAndMotionData.CarSpeed < 1f)
                lastCalledLap = s.CompletedLaps;
            if (s.SessionPhase == SessionPhase.Checkered && ps.SessionPhase == SessionPhase.Green && lastCalledLap != s.CompletedLaps)
            {
                lastCalledLap = s.CompletedLaps;
                return RadioVariants.Pick("lap-chequered",
                        RadioLanguage.Get("lap_watch.chequered_flag_is_out_bring_the"),
                        RadioLanguage.Get("lap_watch.the_flag_is_out_bring_this"),
                        RadioLanguage.Get("lap_watch.chequered_flag_one_calm_lap_to"),
                        RadioLanguage.Get("lap_watch.chequered_flag_no_more_risk_just"),
                        RadioLanguage.Get("lap_watch.chequered_flag_just_get_it_over"),
                        RadioLanguage.Get("lap_watch.flag_s_out_one_more_lap"),
                        RadioLanguage.Get("lap_watch.there_s_the_chequered_flag_this"),
                        RadioLanguage.Get("lap_watch.the_flag_is_waiting_focused_all")) +
                    (s.ClassPosition == 1 ? (separate ? RadioLanguage.Get("lap_watch.you_re_leading_your_class") :
                        RadioLanguage.Get("lap_watch.you_re_leading_bring_it_home")) :
                    rank.Length > 0 ? " " + rank : "") + (finalTactic == null ? duel : " " + finalTactic);
            }
            if (!timedClockCalled && s.SessionPhase == SessionPhase.Green && !current.PitData.InPitlane && TimedClockElapsed(s))
            {
                timedClockCalled = true;
                // Rob 16.11.: Nach Ablauf der Uhr muss klar sein, ob dies die letzte Runde ist.
                int finalLap = PlanTimedFinish(current);
                // LMU Bahrain 22.11.: „Letzte Runde“ kam um 12:04:26 und zwei Sekunden später noch einmal über die Uhr. Ist die
                // letzte Runde schon angesagt, bleibt die Uhr still.
                if (finalLap == s.CompletedLaps && lastLapAnnounced == s.CompletedLaps)
                {
                    LiveDiagnostics.Decision("lap-clock-last", "suppressed", "last_lap_already_called");
                    return null;
                }
                if (finalLap == s.CompletedLaps)
                {
                    lastCalledLap = lastLapAnnounced = s.CompletedLaps;
                    string name = AiPersonas.CleanForRadio(driverName ?? "", 30, false);
                    string nm = name.Length > 0 ? ", " + name : "";
                    CoreCall = RadioVariants.Pick("lap-clock-last",
                        RadioLanguage.Format("lap_watch.the_clock_has_run_out_this", nm),
                        RadioLanguage.Format("lap_watch.time_s_up_this_is_the", nm),
                        RadioLanguage.Format("lap_watch.clock_s_at_zero_last_lap", nm),
                        RadioLanguage.Format("lap_watch.time_has_expired_this_is_the", nm),
                        RadioLanguage.Format("lap_watch.zero_on_the_clock_last_lap", nm),
                        RadioLanguage.Format("lap_watch.time_s_run_out_one_more", nm),
                        RadioLanguage.Format("lap_watch.last_lap_the_clock_s_done", nm),
                        RadioLanguage.Format("lap_watch.clock_s_expired_final_lap_focus", nm)) + (rank.Length > 0 ? " " + rank : "");
                    if (s.ClassPosition != 1 && finalTactic == null) CoreCall += " " + RadioVariants.Cycle("lap-last-motivation", ref lastLapVariant, LastLapMotivation);
                    string front = FrontChase(current, preciseFront, gapAhead, rivalName);
                    IncludesFrontGap = front != null;
                    return CoreCall + (finalTactic == null ? front ?? duel : " " + finalTactic);
                }
                if (finalLap == s.CompletedLaps + 1)
                    return RadioVariants.Pick("lap-clock-two",
                        RadioLanguage.Get("lap_watch.the_clock_has_run_out_finish"),
                        RadioLanguage.Get("lap_watch.time_s_up_this_lap_and"),
                        RadioLanguage.Get("lap_watch.clock_s_at_zero_two_laps"),
                        RadioLanguage.Get("lap_watch.race_time_is_over_but_there"),
                        RadioLanguage.Get("lap_watch.time_s_up_this_lap_then"),
                        RadioLanguage.Get("lap_watch.the_clock_s_stopped_two_laps"));
                return RadioVariants.Pick("lap-clock-flag",
                    RadioLanguage.Get("lap_watch.race_time_is_up_watch_for"),
                    RadioLanguage.Get("lap_watch.time_s_up_look_out_for"),
                    RadioLanguage.Get("lap_watch.clock_s_run_out_the_flag"),
                    RadioLanguage.Get("lap_watch.race_time_is_over_stay_clean"),
                    RadioLanguage.Get("lap_watch.time_s_up_the_flag_is"),
                    RadioLanguage.Get("lap_watch.clock_at_zero_calm_to_the"));
            }
            if (s.IsNewLap && s.SessionPhase == SessionPhase.Green)
            {
                pendingLap = s.CompletedLaps;
                pendingSince = s.SessionRunningTime;
            }
            if (s.IsLastLap && s.SessionPhase == SessionPhase.Green && !current.PitData.InPitlane &&
                !ps.IsLastLap && lastCalledLap != s.CompletedLaps)
            {
                pendingLap = s.CompletedLaps;
                pendingSince = s.SessionRunningTime;
            }
            if (pendingLap != s.CompletedLaps || lastCalledLap == s.CompletedLaps || s.SessionPhase != SessionPhase.Green)
            {
                return null;
            }
            // die Schätzung für Zeitrennen rechnet Crew Chief im selben Moment, deshalb bis zu 3 s darauf warten
            int left = LapsLeft(s);
            if (left < 0 && s.SessionRunningTime - pendingSince < 3)
            {
                return null;
            }
            pendingLap = -1;
            if (left == 1 && !LapsAreEstimated(s))
            {
                lastCalledLap = lastLapAnnounced = s.CompletedLaps;
                string front = FrontChase(current, preciseFront, gapAhead, rivalName);
                IncludesFrontGap = front != null;
                CoreCall = (LapsAreEstimated(s) ? RadioLanguage.Get("lap_watch.probably_the_last_lap") :
                        RadioVariants.Pick("lap-last",
                            RadioLanguage.Get("lap_watch.last_lap"),
                            RadioLanguage.Get("lap_watch.this_is_the_last_lap"),
                            RadioLanguage.Get("lap_watch.last_lap_this_is_it"),
                            RadioLanguage.Get("lap_watch.final_lap"),
                            RadioLanguage.Get("lap_watch.last_lap_go"),
                            RadioLanguage.Get("lap_watch.the_last_lap_is_on"),
                            RadioLanguage.Get("lap_watch.final_lap_here_we_go"),
                            RadioLanguage.Get("lap_watch.last_lap_give_it_everything"))) +
                    (s.ClassPosition == 1 ? (separate ? RadioLanguage.Get("lap_watch.you_re_leading_your_class_bring") :
                        RadioLanguage.Get("lap_watch.you_re_leading_stay_calm_bring")) :
                        rank.Length > 0 ? rank : "");
                string name = AiPersonas.CleanForRadio(driverName ?? "", 30, false);
                if (name.Length != 0) CoreCall = name + ", " + char.ToLower(CoreCall[0], RadioLanguage.Culture) + CoreCall.Substring(1);
                if (s.ClassPosition != 1 && finalTactic == null)
                    CoreCall += name.Length == 0 ? " " + RadioVariants.Pick("lap-last-focus",
                        RadioLanguage.Get("lap_watch.stay_focused"),
                        RadioLanguage.Get("lap_watch.one_more_lap_of_full_focus"),
                        RadioLanguage.Get("lap_watch.no_mistakes_now"),
                        RadioLanguage.Get("lap_watch.clean_and_focused_to_the_line"),
                        RadioLanguage.Get("lap_watch.breathe_drive_clean"),
                        RadioLanguage.Get("lap_watch.no_experiments_now")) :
                        " " + RadioVariants.Cycle("lap-last-motivation", ref lastLapVariant, LastLapMotivation);
                return CoreCall + (finalTactic == null ? front ?? duel : " " + finalTactic);
            }
            if (!minimalMode && left == 2)
            {
                lastCalledLap = s.CompletedLaps;
                string front = FrontChase(current, preciseFront, gapAhead, rivalName);
                IncludesFrontGap = front != null;
                CoreCall = (LapsAreEstimated(s) ? RadioLanguage.Get("lap_watch.probably_two_laps_to_go") :
                        RadioVariants.Pick("lap-two",
                            RadioLanguage.Get("lap_watch.two_laps_to_go"),
                            RadioLanguage.Get("lap_watch.two_more_laps"),
                            RadioLanguage.Get("lap_watch.penultimate_lap"),
                            RadioLanguage.Get("lap_watch.two_laps_to_the_flag"),
                            RadioLanguage.Get("lap_watch.two_laps_left_to_run"),
                            RadioLanguage.Get("lap_watch.two_laps_between_you_and_the"))) +
                    (rank.Length > 0 ? ", " + rank : ".");
                return CoreCall + front;
            }
            return null;
        }

        private static string FrontChase(GameStateData current, bool precise, float gap, string rivalName)
        {
            if (!precise || current.SessionData.ClassPosition <= 1 || !(gap > .05f && gap <= 3f) || current.FlagData.isLocalYellow)
                return null;
            return string.IsNullOrWhiteSpace(rivalName)
                ? RadioLanguage.Get("lap_watch.gap_ahead") + GermanRadioText.Interval(gap) + RadioLanguage.Get("lap_watch.stay_with_it")
                : " " + RadioLanguage.Format("lap_watch.is_ahead_stay_with_it", rivalName, GermanRadioText.Interval(gap));
        }

        private static string Duel(float gapAhead, float gapBehind)
        {
            if (gapBehind > 0 && gapBehind < 1.5f)
            {
                return RadioLanguage.Get("lap_watch.behind_you") + SaraLocal.Seconds(gapBehind) + RadioLanguage.Get("lap_watch.stay_alert");
            }
            if (gapAhead > 0 && gapAhead < 1.5f)
            {
                return RadioLanguage.Get("lap_watch.gap_ahead") + SaraLocal.Seconds(gapAhead) + ".";
            }
            return "";
        }

        private static string Gained(SessionData s)
        {
            int start = s.SessionStartClassPosition;
            if (start <= 0 || start == s.ClassPosition)
            {
                return "";
            }
            int diff = start - s.ClassPosition;
            return diff > 0
                ? RadioLanguage.Format(diff == 1 ? "lap_watch.places_gained_single" : "lap_watch.places_gained_plural", diff)
                : "";
        }
    }
}
