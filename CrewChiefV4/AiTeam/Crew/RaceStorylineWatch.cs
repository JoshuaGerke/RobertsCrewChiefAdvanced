using System;
using System.Collections.Generic;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Rennverlauf als Geschichte (Rob 23.11.: „die Crew soll das Rennen verstehen, nicht nur Zahlen ansagen“).
    ///
    /// Aus den Rundenabständen zum selben Vorder- und Hintermann, die der Rennkopf ohnehin misst, erkennt Ben Zusammenhänge
    /// über mehrere Runden:
    ///  - Zweikampf: seit drei oder mehr Runden unter einer Sekunde am selben Gegner (nach vorn oder nach hinten);
    ///  - wie angekündigt: die Hochrechnung „in X Runden bist du dran“ ist eingetroffen.
    /// Hochrechnungen selbst macht weiter der Abstandstrend; hier wird nur festgestellt, was eingetreten ist.
    ///
    /// Freigefahren und abgesetzt erkennt Crew Chief selbst („Abstand nach hinten bzw. vorn wächst“). Rob 23.11.: gute
    /// Erkennungen von Crew Chief behalten, die Crew bewertet nur. Deshalb hängt Ben an genau diese Meldung einen kurzen
    /// Satz an, wenn der Gegner eben noch im Zweikampf war (<see cref="CommentOnGrowingGap"/>); eine eigene Meldung dazu gibt es nicht.
    ///
    /// Wie am echten Kommandostand bekommt eine solche Meldung manchmal eine ganz kurze Reaktion eines Kollegen (Mik): erst nach
    /// dem tatsächlichen Ende der Meldung, mit kurzer Pause, nur solange die Lage noch dieselbe ist, und ohne neue Zahlen.
    /// Ohne sprechbaren Gegnernamen bleibt die Geschichte stumm, damit kein holpriger Satz entsteht.
    /// </summary>
    internal sealed class RaceStorylineWatch
    {
        internal const float DuelGap = 1.0f, FreeGap = 2.0f; // FreeGap: ab hier endet ein Zweikampf
        internal const int DuelLaps = 3, RepeatLaps = 4, ReleaseLaps = 3;
        internal static readonly TimeSpan FollowUpDelay = TimeSpan.FromSeconds(.8), FollowUpLife = TimeSpan.FromSeconds(8);
        internal const double FollowUpChance = .5;

        /// <summary>Zufall für die Reaktion des Kollegen (0..1); in Tests ersetzbar.</summary>
        internal static Func<double> FollowUpRoll = () => { lock (random) return random.NextDouble(); };
        private static readonly Random random = new Random();

        internal enum Story { DuelFront, DuelRear, Free, Escaped, KeptAhead, KeptBehind }

        /// <summary>Bens Bewertung zu einer Crew-Chief-Abstandsmeldung und was nach ihrem Ende passiert (Reaktion des Kollegen).</summary>
        internal sealed class StoryComment
        {
            public Story Kind;
            public string Text;
            public Action<DateTime> PlaybackCompleted;
        }

        private sealed class Side
        {
            public string Id;
            public int DuelSince = -1, LastCloseLap = -100, CloseLaps, ToldLap = -100;
            public string ToldId;
            internal void Follow(string id)
            {
                if (id == Id) return;
                Id = id; DuelSince = -1; LastCloseLap = -100; CloseLaps = 0;
            }
        }

        private sealed class Expectation { public int Session; public string Id; public bool Ahead; public int Lap; }

        private static readonly object expectGate = new object();
        private static readonly List<Expectation> expectations = new List<Expectation>();

        /// <summary>
        /// Der Abstandstrend hat angekündigt, dass sich zwei Autos etwa in Runde <paramref name="lap"/> treffen. Wird es wahr,
        /// meldet Ben „wie angekündigt“.
        /// </summary>
        internal static void Expect(int session, string rivalId, bool ahead, int lap)
        {
            if (rivalId == null || lap <= 0) return;
            lock (expectGate)
            {
                expectations.RemoveAll(e => e.Ahead == ahead || e.Session != session);
                expectations.Add(new Expectation { Session = session, Id = rivalId, Ahead = ahead, Lap = lap });
            }
        }

        internal static void ForgetExpectations() { lock (expectGate) expectations.Clear(); }

        private readonly Side front = new Side(), rear = new Side();
        private int session = int.MinValue, lastLap = -1;
        private ObservedRaceCall call;
        private volatile ObservedRaceCall followUp;

        internal void Reset()
        {
            session = int.MinValue; lastLap = -1; call = null; followUp = null;
            foreach (var s in new[] { front, rear }) { s.Id = null; s.DuelSince = -1; s.LastCloseLap = -100; s.CloseLaps = 0; s.ToldLap = -100; s.ToldId = null; }
        }

        /// <summary>Wertet die Rundenabstände des Rennkopfs aus, einmal je gemessener Runde.</summary>
        internal void Observe(GameStateData gs, RaceMind mind, Func<RaceDataContext> context, DateTime now)
        {
            if (gs == null || mind == null) return;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) { Reset(); ForgetExpectations(); } return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (s.SessionPhase != SessionPhase.Green || mind.SampledLap == lastLap || mind.SampledLap < 1) return;
            lastLap = mind.SampledLap;
            var ctx = context?.Invoke();
            Evaluate(gs, mind.SampledLap, mind.Front, mind.Rear, ctx == null || ctx.SendDriverNames, now);
        }

        /// <summary>Eine gemessene Runde auswerten (Rundenabstände zum selben Vorder- und Hintermann).</summary>
        internal void Evaluate(GameStateData gs, int lap, GapHistory frontHistory, GapHistory rearHistory, bool names, DateTime now)
        {
            var s = gs.SessionData;

            var frontCar = RaceDataTools.Neighbour(gs, true);
            var rearCar = RaceDataTools.Neighbour(gs, false);
            Story? story = null; float gap = -1; OpponentData rival = null; int laps = 0;
            foreach (bool ahead in new[] { true, false })
            {
                var side = ahead ? front : rear;
                var h = ahead ? frontHistory : rearHistory;
                var car = ahead ? frontCar : rearCar;
                string id = car == null ? null : OpponentStopLog.Key(car);
                if (id == null || h.Id != id || h.Gaps.Count == 0) { side.Follow(null); continue; }
                side.Follow(id);
                float last = h.Gaps[h.Gaps.Count - 1];
                bool close = last < DuelGap;
                if (close)
                {
                    if (side.DuelSince < 0) side.DuelSince = lap;
                    side.LastCloseLap = lap; side.CloseLaps = lap - side.DuelSince + 1;
                }
                else if (last > FreeGap) side.DuelSince = -1;
                if (story != null) continue;

                if (close && ExpectationMet(s.SessionId, id, ahead, lap))
                { story = ahead ? Story.KeptAhead : Story.KeptBehind; rival = car; gap = last; continue; }
                if (close && side.CloseLaps >= DuelLaps && (side.ToldId != id || lap - side.ToldLap >= RepeatLaps))
                { story = ahead ? Story.DuelFront : Story.DuelRear; rival = car; gap = last; laps = side.CloseLaps; }
            }
            ExpireExpectations(s.SessionId, lap);
            if (story == null || call != null) return;
            if (IsAhead(story.Value) && s.ClassPosition <= 1) return;
            if (LapWatch.LapsLeft(s) == 1) return;
            string name = names && rival.CanUseName ? RadioPhraseCatalog.SafeRivalName(rival.DriverRawName) : "";
            if (name.Length == 0) { LiveDiagnostics.Decision("story", "suppressed", "no_speakable_rival_name", story.Value.ToString()); return; }
            var told = IsAhead(story.Value) ? front : rear;
            told.ToldId = OpponentStopLog.Key(rival); told.ToldLap = lap;
            string text = Text(story.Value, name, laps, gap);
            int position = s.ClassPosition;
            string rivalId = OpponentStopLog.Key(rival);
            bool aheadSide = IsAhead(story.Value);
            Func<GameStateData, bool> still = live => live.SessionData.ClassPosition == position && !live.PitData.InPitlane &&
                RaceDataTools.Neighbour(live, aheadSide) is OpponentData n && OpponentStopLog.Key(n) == rivalId;
            var kind = story.Value;
            call = new ObservedRaceCall
            {
                Topic = Topic(kind), Text = text, Evidence = "measured_class_gap_per_lap_same_rival", Member = TeamMember.Ben,
                Priority = kind == Story.KeptAhead || kind == Story.KeptBehind ? 4 : 3,
                Position = position, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now,
                ExpiresUtc = now.AddSeconds(15), AdditionalValidity = still
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        /// <summary>
        /// Crew Chief meldet, dass der Abstand zum direkten Gegner wächst. War genau dieser Gegner in den letzten Runden noch im
        /// Zweikampf (mindestens zwei Runden unter einer Sekunde), bewertet Ben das mit einem Satz ohne Zahlen: Den Abstand selbst
        /// sagt schon die Crew-Chief-Meldung. Sonst null. Jeder Zweikampf wird nur einmal so bewertet.
        /// </summary>
        internal StoryComment CommentOnGrowingGap(GameStateData gs, OpponentData op, bool ahead, bool names)
        {
            if (gs == null || op == null || gs.SessionData.SessionType != SessionType.Race) return null;
            var s = gs.SessionData;
            var side = ahead ? front : rear;
            string id = OpponentStopLog.Key(op);
            if (side.Id != id || side.CloseLaps < 2 || side.LastCloseLap < 0 || s.CompletedLaps - side.LastCloseLap > ReleaseLaps) return null;
            if (ahead && s.ClassPosition <= 1 || LapWatch.LapsLeft(s) == 1) return null;
            string name = names && op.CanUseName ? RadioPhraseCatalog.SafeRivalName(op.DriverRawName) : "";
            if (name.Length == 0) return null;
            side.CloseLaps = 0; side.LastCloseLap = -100; side.ToldId = id; side.ToldLap = s.CompletedLaps;
            var kind = ahead ? Story.Escaped : Story.Free;
            int position = s.ClassPosition, sessionId = s.SessionId;
            var type = s.SessionType;
            Func<GameStateData, bool> still = live => live.SessionData.ClassPosition == position && !live.PitData.InPitlane &&
                RaceDataTools.Neighbour(live, ahead) is OpponentData n && OpponentStopLog.Key(n) == id;
            string text = Text(kind, name, 0, 0);
            LiveDiagnostics.Decision(Topic(kind), "attached", "crew_chief_gap_growing_after_fight", text);
            return new StoryComment { Kind = kind, Text = text, PlaybackCompleted = ended => PlanFollowUp(kind, ended, still, position, sessionId, type) };
        }

        private static bool IsAhead(Story s) => s == Story.DuelFront || s == Story.Escaped || s == Story.KeptAhead;

        internal static string Topic(Story s)
        {
            switch (s)
            {
                case Story.DuelFront: return "story-duel-front";
                case Story.DuelRear: return "story-duel-rear";
                case Story.Free: return "story-free";
                case Story.Escaped: return "story-escaped";
                case Story.KeptAhead: return "story-kept-ahead";
                default: return "story-kept-behind";
            }
        }

        private static bool ExpectationMet(int session, string id, bool ahead, int lap)
        {
            lock (expectGate)
            {
                var hit = expectations.Find(e => e.Session == session && e.Id == id && e.Ahead == ahead && lap >= e.Lap - 1 && lap <= e.Lap + 2);
                if (hit == null) return false;
                expectations.Remove(hit);
                return true;
            }
        }

        private static void ExpireExpectations(int session, int lap)
        {
            lock (expectGate) expectations.RemoveAll(e => e.Session != session || lap > e.Lap + 2);
        }

        /// <summary>Kurze Reaktion eines Kollegen, nur auf freie Fahrt oder einen weggefahrenen Vordermann.</summary>
        private void PlanFollowUp(Story kind, DateTime ended, Func<GameStateData, bool> still, int position, int sessionId, SessionType type)
        {
            if (kind != Story.Free && kind != Story.Escaped) return;
            if (FollowUpRoll() >= FollowUpChance) { LiveDiagnostics.Decision("story-followup", "skipped", "not_every_call_gets_a_reply"); return; }
            DateTime at = ended + FollowUpDelay;
            followUp = new ObservedRaceCall
            {
                Topic = "story-followup", Text = FollowUpText(kind), Evidence = "colleague_reacts_to_" + Topic(kind), Member = TeamMember.Mik,
                Priority = 2, Position = position, SessionId = sessionId, SessionType = type, DetectedUtc = at, ExpiresUtc = at + FollowUpLife,
                AdditionalValidity = still
            };
            LiveDiagnostics.Decision("story-followup", "detected", followUp.Evidence, followUp.Text, followUp.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, Func<TeamMember, bool> enabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (followUp != null && (now > followUp.ExpiresUtc || followUp.DeliveryStartedUtc != DateTime.MinValue ||
                now >= followUp.DetectedUtc && !followUp.IsValid(gs, now))) followUp = null;
            if (busy) return null;
            if (followUp != null && now >= followUp.DetectedUtc && (enabled == null || enabled(followUp.Member)) && followUp.TryReserve(now)) return followUp;
            if (call == null || enabled != null && !enabled(call.Member)) return null;
            return call.TryReserve(now) ? call : null;
        }

        // ---------- Formulierungen (je Lage sechs, Reaktionen fünf; DE/EN/ES) ----------

        private static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        internal static string Text(Story story, string name, int laps, float gap)
        {
            string who = name, Who = Cap(name), n = laps.ToString(RadioLanguage.Culture);
            switch (story)
            {
                case Story.DuelFront:
                    return RadioVariants.Pick("story-duel-front",
                        RadioLanguage.Format("race_storyline_watch.laps_glued_to_patience_the_gap", n, who),
                        RadioLanguage.Format("race_storyline_watch.laps_behind_now_stay_calm_nail", n, who),
                        RadioLanguage.Format("race_storyline_watch.you_ve_been_on_for_laps", n, who),
                        RadioLanguage.Format("race_storyline_watch.has_had_you_in_the_mirrors", Who, n),
                        RadioLanguage.Format("race_storyline_watch.same_picture_with_for_laps_find", n, who),
                        RadioLanguage.Format("race_storyline_watch.fight_with_laps_of_it_now", who, n));
                case Story.DuelRear:
                    return RadioVariants.Pick("story-duel-rear",
                        RadioLanguage.Format("race_storyline_watch.has_been_behind_you_for_laps", Who, n),
                        RadioLanguage.Format("race_storyline_watch.laps_of_pressure_from_and_you", n, who),
                        RadioLanguage.Format("race_storyline_watch.laps_defending_against_no_mistakes_and", n, who),
                        RadioLanguage.Format("race_storyline_watch.has_been_trying_for_laps_focus", Who, n),
                        RadioLanguage.Format("race_storyline_watch.laps_with_in_the_mirrors_breathe", n, who),
                        RadioLanguage.Format("race_storyline_watch.the_fight_with_has_run_laps", who, n));
                case Story.Free:
                    return RadioVariants.Pick("story-free",
                        RadioLanguage.Format("race_storyline_watch.the_fight_with_is_behind_you", who),
                        RadioLanguage.Format("race_storyline_watch.is_shaken_off_well_done_breathe", Who),
                        RadioLanguage.Format("race_storyline_watch.the_duel_with_is_settled_keep", who),
                        RadioLanguage.Format("race_storyline_watch.you_ve_broken_away_from_clean", who),
                        RadioLanguage.Format("race_storyline_watch.the_pressure_from_is_gone_now", who),
                        RadioLanguage.Format("race_storyline_watch.can_t_follow_any_more_strong", Who));
                case Story.Escaped:
                    return RadioVariants.Pick("story-escaped",
                        RadioLanguage.Format("race_storyline_watch.after_the_fight_with_reset_first", who),
                        RadioLanguage.Format("race_storyline_watch.is_gone_for_now_no_forcing", Who),
                        RadioLanguage.Format("race_storyline_watch.don_t_chase_drive_your_pace", who),
                        RadioLanguage.Format("race_storyline_watch.the_fight_with_is_over_look", who),
                        RadioLanguage.Format("race_storyline_watch.has_broken_away_stay_calm_no", Who),
                        RadioLanguage.Format("race_storyline_watch.breathe_after_the_duel_with_reset", who));
                case Story.KeptAhead:
                    return RadioVariants.Pick("story-kept-ahead",
                        RadioLanguage.Format("race_storyline_watch.as_called_you_re_on_now", who),
                        RadioLanguage.Format("race_storyline_watch.there_s_right_on_schedule_attack", who),
                        RadioLanguage.Format("race_storyline_watch.the_maths_worked_is_in_range", who),
                        RadioLanguage.Format("race_storyline_watch.is_there_as_predicted_get_the", Who),
                        RadioLanguage.Format("race_storyline_watch.caught_as_planned_is_right_in", Who),
                        RadioLanguage.Format("race_storyline_watch.good_work_is_caught_now_pressure", who));
                default:
                    return RadioVariants.Pick("story-kept-behind",
                        RadioLanguage.Format("race_storyline_watch.as_called_is_with_you_now", who),
                        RadioLanguage.Format("race_storyline_watch.is_there_as_expected_defend_calmly", Who),
                        RadioLanguage.Format("race_storyline_watch.has_arrived_behind_you", who, Who),
                        RadioLanguage.Format("race_storyline_watch.as_calculated_is_right_on_your", who),
                        RadioLanguage.Format("race_storyline_watch.has_closed_up_you_own_the", Who),
                        RadioLanguage.Format("race_storyline_watch.there_s_every_clean_corner_counts", who));
            }
        }

        /// <summary>Mik reagiert kurz auf Bens Meldung: ohne Zahlen, ohne Namen, nur Ton.</summary>
        internal static string FollowUpText(Story story)
        {
            if (story == Story.Escaped)
                return RadioVariants.Pick("story-followup-reset",
                    RadioLanguage.Get("race_storyline_watch.reset_and_go_again"),
                    RadioLanguage.Get("race_storyline_watch.easy_lap_by_lap"),
                    RadioLanguage.Get("race_storyline_watch.no_stress_your_pace"),
                    RadioLanguage.Get("race_storyline_watch.breathe_on_we_go"),
                    RadioLanguage.Get("race_storyline_watch.stay_clean_it_pays_off"));
            return RadioVariants.Pick("story-followup-relief",
                RadioLanguage.Get("race_storyline_watch.nicely_done"),
                RadioLanguage.Get("race_storyline_watch.clean"),
                RadioLanguage.Get("race_storyline_watch.breathe_good"),
                RadioLanguage.Get("race_storyline_watch.lovely_keep_it_going"),
                RadioLanguage.Get("race_storyline_watch.that_was_strong"));
        }
    }
}
