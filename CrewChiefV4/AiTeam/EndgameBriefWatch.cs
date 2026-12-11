using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Endspurt-Briefing (Masterplan Schritt 2, Rob 21.11.2026: „Holst du ihn bis zur Flagge ein?“). Einmal je Rennen, wenn
    /// noch drei bis vier Runden zu fahren sind, ordnet Ben vorn und hinten zusammen ein: Reicht das gemessene Tempo, um den
    /// Vordermann bis zur Flagge zu erreichen? Kommt der Hintermann vorher heran? Grundlage sind nur die vom Rennkopf gemessenen
    /// Abstände und Tempounterschiede je Runde (<see cref="RaceSituation"/>); fehlt eine Messung, sagt Ben dazu nichts. Kennt die
    /// Rennchronik den Hintermann aus einem Duell, kommt der Rückbezug dazu.
    /// </summary>
    internal sealed class EndgameBriefWatch
    {
        private int session = int.MinValue, variant;
        private bool done, earlyLogged;
        private ObservedRaceCall call;

        internal void Reset() { session = int.MinValue; done = false; earlyLogged = false; call = null; }

        /// <summary>frontName/rearName nur übergeben, wenn Namen erlaubt sind.</summary>
        internal void Observe(GameStateData gs, RaceSituation x, string frontName, string rearName, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (done || s.SessionPhase != SessionPhase.Green || gs.PitData.InPitlane || s.CompletedLaps < 2) return;
            int left = LapWatch.LapsLeft(s);
            if (left < 3 || left > 4) return;
            // 0.43 A7 (AMS2 Jerez 30.11.): „Endspurt“ kam nach Runde 2 von 6. Das Briefing gehört ins letzte Drittel des Rennens
            // (aufgerundet: bei 10 Runden ab vier verbleibenden, bei 6 Runden gar nicht, denn dort sagt Ben die Restrunden ohnehin an).
            if (!InFinalThird(s.CompletedLaps, left))
            {
                if (!earlyLogged) LiveDiagnostics.Decision("endgame-brief", "suppressed", "not_final_third;laps_left=" + left + ";completed=" + s.CompletedLaps);
                earlyLogged = true;
                return;
            }
            if (x == null || x.SessionId != s.SessionId || !x.Fresh(now)) return;
            done = true;
            string rearStory = rearName != null ? RaceStory.Approaching(s.OpponentKeyBehind, now, variant) : "";
            // 0.50 (Suzuka 06.12.): Ab 80 % des Vorfalllimits kein Angriff mehr – vorn nur der Abstand, dazu „heimbringen“.
            string homeLine = RaceGoal.IncidentsCritical(s) ? RaceGoal.IncidentHomeLine(s, variant) : null;
            string text = Compose(x, left, s.ClassPosition, frontName, rearName, rearStory, variant++, homeLine);
            if (text == null) { LiveDiagnostics.Decision("endgame-brief", "suppressed", "no_measured_gap_or_trend"); return; }
            int position = s.ClassPosition;
            call = new ObservedRaceCall
            {
                Topic = "endgame-brief", Text = text, Evidence = "race_mind_gaps_and_rates_with_laps_left_" + left, Member = TeamMember.Ben, Priority = 5,
                Position = position, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(25),
                AdditionalValidity = live => !live.PitData.InPitlane && live.SessionData.ClassPosition == position
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        /// <summary>Liegen die verbleibenden Runden im letzten Drittel (aufgerundet) des ganzen Rennens?</summary>
        internal static bool InFinalThird(int completedLaps, int lapsLeft)
        {
            int total = Math.Max(0, completedLaps) + lapsLeft;
            return lapsLeft > 0 && lapsLeft * 3 < total + 3;
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }

        private static string Pick(int variant, params string[] options) => RadioVariants.At(variant, options);
        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        /// <summary>
        /// Satz aus gemessenen Werten: Einleitung, Lage vorn, Lage hinten. Null, wenn weder vorn noch hinten ein Abstand gemessen ist.
        /// Zum Aufholen bleiben <paramref name="lapsLeft"/> − 1 volle Runden (die laufende zählt nicht ganz).
        /// </summary>
        internal static string Compose(RaceSituation x, int lapsLeft, int position, string frontName, string rearName, string rearStory, int variant, string homeLine = null)
        {
            int avail = Math.Max(1, lapsLeft - 1);
            string front = position > 1 && x.GapAhead > 0 ? (homeLine != null ? FrontNeutral(x, frontName, variant) : Front(x, avail, frontName, variant)) : null;
            string rear = x.GapBehind > 0 ? Rear(x, avail, rearName, variant) : null;
            if (front == null && rear == null) return null;
            string intro = Pick(variant,
                RadioLanguage.Format("endgame_brief_watch.final_push_laps_to_go", lapsLeft),
                RadioLanguage.Format("endgame_brief_watch.still_laps_to_go_here_s", lapsLeft),
                RadioLanguage.Format("endgame_brief_watch.closing_stages_laps", lapsLeft),
                RadioLanguage.Format("endgame_brief_watch.flag_in_laps", lapsLeft),
                RadioLanguage.Format("endgame_brief_watch.the_last_laps", lapsLeft),
                RadioLanguage.Format("endgame_brief_watch.laps_left_every_corner_counts_now", lapsLeft),
                RadioLanguage.Format("endgame_brief_watch.last_laps_full_focus", lapsLeft),
                RadioLanguage.Format("endgame_brief_watch.laps_to_the_chequered_flag_let", lapsLeft));
            if (position == 1) intro += " " + RadioLanguage.Get("endgame_brief_watch.you_re_leading");
            string text = intro + (front == null ? "" : " " + front) + (rear == null ? "" : " " + rear);
            if (rear != null && !string.IsNullOrEmpty(rearStory)) text += " " + rearStory;
            if (homeLine != null) text += " " + homeLine;
            return text;
        }

        /// <summary>Nur der Abstand nach vorn, ohne Angriffsaufruf (Heimbring-Modus).</summary>
        private static string FrontNeutral(RaceSituation x, string name, int variant)
        {
            string who = string.IsNullOrWhiteSpace(name) ? RadioLanguage.Get("endgame_brief_watch.the_car_ahead") : name;
            string gap = GermanRadioText.Interval(x.GapAhead);
            return Pick(variant,
                RadioLanguage.Format("endgame_brief_watch.ahead", who, gap),
                RadioLanguage.Format("endgame_brief_watch.is_ahead", Cap(who), gap),
                RadioLanguage.Format("endgame_brief_watch.to", gap, who));
        }

        private static string Front(RaceSituation x, int avail, string name, int variant)
        {
            string who = string.IsNullOrWhiteSpace(name) ? RadioLanguage.Get("endgame_brief_watch.the_car_ahead") : name;
            string gap = GermanRadioText.Interval(x.GapAhead);
            if (x.FrontRate >= GapTrendWatch.MinRate && x.FrontLapsToCatch > 0)
            {
                string rate = GapTrendWatch.Rate(x.FrontRate);
                if (x.FrontLapsToCatch <= avail)
                {
                    string laps = x.FrontLapsToCatch == 1 ? RadioLanguage.Get("endgame_brief_watch.one_lap") :
                        RadioLanguage.Format("endgame_brief_watch.about_laps", x.FrontLapsToCatch);
                    return Pick(variant,
                        RadioLanguage.Format("endgame_brief_watch.ahead_you_re_gaining_a_lap", who, gap, rate, laps),
                        RadioLanguage.Format("endgame_brief_watch.is_ahead_you_re_a_lap", Cap(who), gap, rate),
                        RadioLanguage.Format("endgame_brief_watch.to_at_a_lap_that_s", who, gap, rate),
                        RadioLanguage.Format("endgame_brief_watch.is_there_for_the_taking_a", Cap(who), gap, rate, laps),
                        RadioLanguage.Format("endgame_brief_watch.there_s_something_ahead_at_you", who, gap, rate),
                            RadioLanguage.Format("endgame_brief_watch.this_works_out_to_you_re", gap, who, rate, laps),
                            RadioLanguage.Format("endgame_brief_watch.the_hunt_is_on_ahead_a", Cap(who), gap, rate),
                            RadioLanguage.Format("endgame_brief_watch.is_coming_into_range_you_re", Cap(who), gap, rate));
                }
                float needed = (x.GapAhead - GapTrendWatch.CatchMargin) / avail;
                string need = GapTrendWatch.Rate(needed);
                return Pick(variant,
                    RadioLanguage.Format("endgame_brief_watch.ahead_at_a_lap_it_s", who, gap, rate, need),
                    RadioLanguage.Format("endgame_brief_watch.is_ahead_you_re_gaining_a", Cap(who), gap, rate, need),
                    RadioLanguage.Format("endgame_brief_watch.to_it_s_tight_it_would", who, gap, need),
                    RadioLanguage.Format("endgame_brief_watch.at_you_re_closing_but_a", Cap(who), gap, rate),
                    RadioLanguage.Format("endgame_brief_watch.ahead_you_re_quicker_just_not", who, gap, need),
                        RadioLanguage.Format("endgame_brief_watch.close_to_with_a_lap_it", gap, who, need, rate),
                        RadioLanguage.Format("endgame_brief_watch.is_away_a_bit_more_a", Cap(who), gap, need),
                        RadioLanguage.Format("endgame_brief_watch.tight_on_you_need_a_lap", who, gap, need));
            }
            if (x.FrontRate <= -GapTrendWatch.MinRate)
                return Pick(variant,
                    RadioLanguage.Format("endgame_brief_watch.is_pulling_away_ahead", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.ahead_at_he_s_quicker_right", who, gap),
                    RadioLanguage.Format("endgame_brief_watch.to_the_gap_is_growing", gap, who),
                    RadioLanguage.Format("endgame_brief_watch.is_ahead_and_stretching_it", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.tough_at_the_front_and_quicker", who, gap),
                    RadioLanguage.Format("endgame_brief_watch.up_the_road_and_gone_we", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.forward_to_that_s_growing_right", gap, who),
                    RadioLanguage.Format("endgame_brief_watch.has_more_pace_right_now_keep", Cap(who), gap));
            if (x.GapAhead <= 1.2f)
                return Pick(variant,
                    RadioLanguage.Format("endgame_brief_watch.is_in_range_your_chance_is", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.ahead_just_keep_the_pressure_on", who, gap),
                    RadioLanguage.Format("endgame_brief_watch.to_one_mistake_from_him_is", gap, who),
                    RadioLanguage.Format("endgame_brief_watch.right_in_front_stay_with_him", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.only_to_stay_in_the_tow", gap, who),
                    RadioLanguage.Format("endgame_brief_watch.ahead_show_your_nose_in_every", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.to_patience_the_gap_will_come", gap, who),
                    RadioLanguage.Format("endgame_brief_watch.on_pressure_him_mistakes_come_under", who, gap));
            return Pick(variant,
                RadioLanguage.Format("endgame_brief_watch.ahead_at_that_s_about_stable", who, gap),
                RadioLanguage.Format("endgame_brief_watch.to_same_pace", who, gap),
                RadioLanguage.Format("endgame_brief_watch.is_ahead_steady", Cap(who), gap),
                RadioLanguage.Format("endgame_brief_watch.to_no_movement", gap, who),
                RadioLanguage.Format("endgame_brief_watch.gap_to_stable", who, gap),
                RadioLanguage.Format("endgame_brief_watch.ahead_you_re_on_the_same", Cap(who), gap));
        }

        private static string Rear(RaceSituation x, int avail, string name, int variant)
        {
            string who = string.IsNullOrWhiteSpace(name) ? RadioLanguage.Get("backmarker_watch.the_car_behind") : name;
            string gap = GermanRadioText.Interval(x.GapBehind);
            if (x.RearRate >= GapTrendWatch.MinRate && x.RearLapsToCatch > 0)
            {
                string rate = GapTrendWatch.Rate(x.RearRate);
                if (x.RearLapsToCatch <= avail)
                    return Pick(variant,
                        RadioLanguage.Format("endgame_brief_watch.behind_closing_a_lap_he_ll", who, gap, rate),
                        RadioLanguage.Format("endgame_brief_watch.is_taking_a_lap_behind_clean", Cap(who), rate, gap),
                        RadioLanguage.Format("endgame_brief_watch.is_coming_from_behind_a_lap", who, gap, rate),
                        RadioLanguage.Format("endgame_brief_watch.is_closing_this_will_be_a", Cap(who), gap),
                        RadioLanguage.Format("endgame_brief_watch.it_s_getting_tight_behind_at", who, gap, rate),
                            RadioLanguage.Format("endgame_brief_watch.watch_behind_a_lap_quicker_close", who, gap, rate),
                            RadioLanguage.Format("endgame_brief_watch.is_coming_stay_calm_the_inside", Cap(who), gap),
                            RadioLanguage.Format("endgame_brief_watch.he_s_coming_at_no_gifts", who, gap));
                return Pick(variant,
                    RadioLanguage.Format("endgame_brief_watch.behind_is_closing_a_lap_it", who, rate, gap),
                    RadioLanguage.Format("endgame_brief_watch.is_back_and_a_little_quicker", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.from_behind_he_s_gaining_but", who, gap),
                    RadioLanguage.Format("endgame_brief_watch.at_a_lap_stay_clean_and", Cap(who), gap, rate),
                    RadioLanguage.Format("endgame_brief_watch.back_to_he_won_t_get", gap, who),
                        RadioLanguage.Format("endgame_brief_watch.gains_a_lap_but_of_cushion", Cap(who), rate, gap),
                        RadioLanguage.Format("endgame_brief_watch.behind_stay_calm_that_s_enough", who, gap),
                        RadioLanguage.Format("endgame_brief_watch.cushion_behind_to_bring_it_home", gap, who));
            }
            if (x.GapBehind <= 1.2f)
                return Pick(variant,
                    RadioLanguage.Format("endgame_brief_watch.is_right_on_your_tail_at", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.behind_no_mistakes_now", who, gap),
                    RadioLanguage.Format("endgame_brief_watch.behind_eyes_in_the_mirrors", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.just_to_clean_braking", gap, who),
                    RadioLanguage.Format("endgame_brief_watch.is_glued_to_you_focus", Cap(who), gap),
                    RadioLanguage.Format("endgame_brief_watch.only_to_clean_line_no_gap", gap, who),
                    RadioLanguage.Format("endgame_brief_watch.pressure_from_behind_at_you_ve", who, gap),
                    RadioLanguage.Format("endgame_brief_watch.behind_cover_the_inside_clean_exit", Cap(who), gap));
            return Pick(variant,
                RadioLanguage.Format("endgame_brief_watch.you_ve_got_behind", gap),
                RadioLanguage.Format("endgame_brief_watch.back_that_s_enough", gap),
                RadioLanguage.Format("endgame_brief_watch.is_back_bring_it_home_calmly", Cap(who), gap),
                RadioLanguage.Format("endgame_brief_watch.a_cushion_behind", gap),
                RadioLanguage.Format("endgame_brief_watch.behind_all_under_control", gap),
                RadioLanguage.Format("endgame_brief_watch.quiet_behind_of_a_lead", gap),
                RadioLanguage.Format("endgame_brief_watch.behind_bring_it_home_clean", gap),
                RadioLanguage.Format("endgame_brief_watch.is_back_no_stress", Cap(who), gap));
        }
    }
}
