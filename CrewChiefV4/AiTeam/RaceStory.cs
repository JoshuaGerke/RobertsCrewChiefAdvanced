using System;
using System.Collections.Generic;
using System.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Rennverständnis (Masterplan Schritt 2, Rob 21.11.2026): Die Crew erinnert sich an die Geschichte mit einem Gegner.
    /// Grundlage ist ausschließlich die <see cref="RaceChronicle"/>: Hat Rob diesen Gegner schon einmal auf der Strecke überholt
    /// oder wurde er von ihm überholt, bekommt die aktuelle Meldung einen kurzen Rückbezug („Revanche für Runde 2“). Ohne belegte
    /// Vorgeschichte bleibt der Satz leer – nichts wird erfunden. Platzwechsel durch Boxenstopps zählen nicht als Duell.
    /// </summary>
    internal static class RaceStory
    {
        /// <summary>Einträge jünger als diese Zeit gehören zum gerade gemeldeten Ereignis selbst, nicht zur Vorgeschichte.</summary>
        internal static readonly TimeSpan Fresh = TimeSpan.FromSeconds(4);

        private static List<ChronicleEntry> Duels(RaceChronicle chronicle, string key, DateTime now) =>
            key == null ? new List<ChronicleEntry>() : chronicle.With(key).Where(e => now - e.Utc > Fresh &&
                (e.Kind == ChronicleKind.PositionGained || e.Kind == ChronicleKind.PositionLost) && e.Detail == ChronicleRecorder.OnTrack).ToList();

        private static string Pick(int variant, params string[] options) => RadioVariants.At(variant, options);

        /// <summary>Runde, wie Rob sie zählt (die laufende Runde, nicht die abgeschlossenen).</summary>
        private static int LapNumber(ChronicleEntry e) => e.Lap + 1;

        /// <summary>Kurzer Satz „an X vorbei“ für eine bestätigte Überholung auf der Strecke (Name nur, wenn erlaubt).</summary>
        internal static string Passed(string name, int variant)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            switch (((variant % 5) + 5) % 5)
            {
                case 0: return RadioLanguage.Format("race_story.past", name);
                case 1: return RadioLanguage.Format("race_story.is_behind_you_now", name);
                case 2: return RadioLanguage.Format("race_story.that_was", name);
                case 3: return RadioLanguage.Format("race_story.is_done", name);
                default: return RadioLanguage.Format("race_story.through_on", name);
            }
        }

        /// <summary>Kurzer Satz „X ist vorbei“, wenn Rob auf der Strecke einen Platz an einen bekannten Gegner verliert.</summary>
        internal static string PassedBy(string name, int variant)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            switch (((variant % 5) + 5) % 5)
            {
                case 0: return RadioLanguage.Format("race_story.that_was", name);
                case 1: return RadioLanguage.Format("race_story.is_through", name);
                case 2: return RadioLanguage.Format("race_story.got_you", name);
                case 3: return RadioLanguage.Format("race_story.goes_through", name);
                default: return RadioLanguage.Format("race_story.made_it_past", name);
            }
        }

        /// <summary>
        /// Rückbezug nach einem eigenen Überholmanöver auf der Strecke: Revanche, wenn dieser Gegner Rob zuletzt überholt hatte;
        /// „drittes Duell“, wenn die beiden schon mehrfach getauscht haben. Sonst leer.
        /// </summary>
        internal static string AfterGain(string key, DateTime now, int variant, RaceChronicle chronicle = null)
        {
            var duels = Duels(chronicle ?? RaceChronicle.Current, key, now);
            if (duels.Count == 0) return "";
            var last = duels[duels.Count - 1];
            int lap = LapNumber(last);
            if (last.Kind == ChronicleKind.PositionLost)
                switch (((variant % 5) + 5) % 5)
                {
                    case 0: return RadioLanguage.Format("race_story.payback_for_lap", lap);
                    case 1: return RadioLanguage.Format("race_story.he_got_you_on_lap_now", lap);
                    case 2: return RadioLanguage.Format("race_story.that_s_the_place_from_lap", lap);
                    case 3: return RadioLanguage.Format("race_story.that_squares_lap", lap);
                    default: return RadioLanguage.Format("race_story.the_answer_to_lap", lap);
                }
            if (duels.Count < 2) return "";
            int round = duels.Count + 1;
            switch (((variant % 5) + 5) % 5)
            {
                case 0: return RadioLanguage.Format("race_story.that_s_swap_number_between_you", round);
                case 1: return RadioLanguage.Format("race_story.you_two_are_giving_nothing_away", round);
                case 2: return RadioLanguage.Format("race_story.you_two_again_round", round);
                case 3: return RadioLanguage.Format("race_story.the_duel_goes_on_round_between", round);
                default: return RadioLanguage.Format("race_story.swap_number_with_him", round);
            }
        }

        /// <summary>Rückbezug nach einem Platzverlust auf der Strecke: Er holt sich zurück, was Rob ihm abgenommen hatte.</summary>
        internal static string AfterLoss(string key, DateTime now, int variant, RaceChronicle chronicle = null)
        {
            var duels = Duels(chronicle ?? RaceChronicle.Current, key, now);
            if (duels.Count == 0) return "";
            var last = duels[duels.Count - 1];
            int lap = LapNumber(last);
            if (last.Kind == ChronicleKind.PositionGained)
                switch (((variant % 5) + 5) % 5)
                {
                    case 0: return RadioLanguage.Format("race_story.he_takes_back_the_place_from", lap);
                    case 1: return RadioLanguage.Format("race_story.his_answer_to_lap_stay_with", lap);
                    case 2: return RadioLanguage.Format("race_story.you_had_him_on_lap_you", lap);
                    case 3: return RadioLanguage.Format("race_story.that_evens_out_lap_your_move", lap);
                    default: return RadioLanguage.Format("race_story.he_s_countered_lap_stay_calm", lap);
                }
            if (duels.Count < 2) return "";
            int round = duels.Count + 1;
            switch (((variant % 5) + 5) % 5)
            {
                case 0: return RadioLanguage.Format("race_story.swap_number_with_him", round);
                case 1: return RadioLanguage.Format("race_story.you_two_give_nothing_away_that", round);
                case 2: return RadioLanguage.Format("race_story.duel_goes_on_round", round);
                case 3: return RadioLanguage.Format("race_story.him_again_swap_number", round);
                default: return RadioLanguage.Format("race_story.swap_not_over_round", round);
            }
        }

        /// <summary>Rückbezug, wenn ein bekannter Gegner von hinten aufschließt („den hast du in Runde 2 überholt“).</summary>
        internal static string Approaching(string key, DateTime now, int variant, RaceChronicle chronicle = null)
        {
            var duels = Duels(chronicle ?? RaceChronicle.Current, key, now);
            if (duels.Count == 0) return "";
            var last = duels[duels.Count - 1];
            int lap = LapNumber(last);
            bool passedHim = last.Kind == ChronicleKind.PositionGained;
            switch (((variant % 5) + 5) % 5)
            {
                case 0: return passedHim ? RadioLanguage.Format("race_story.you_passed_him_on_lap", lap)
                    : RadioLanguage.Format("race_story.he_already_got_you_on_lap", lap);
                case 1: return passedHim ? RadioLanguage.Format("race_story.he_wants_the_place_from_lap", lap)
                    : RadioLanguage.Format("race_story.same_one_as_lap_close_the", lap);
                case 2: return passedHim ? RadioLanguage.Format("race_story.he_s_been_behind_you_since", lap)
                    : RadioLanguage.Format("race_story.you_know_him_from_lap_he", lap);
                case 3: return passedHim ? RadioLanguage.Format("race_story.that_s_your_rival_from_lap", lap)
                    : RadioLanguage.Format("race_story.that_s_the_one_from_lap", lap);
                default: return passedHim ? RadioLanguage.Format("race_story.he_hasn_t_forgotten_lap", lap)
                    : RadioLanguage.Format("race_story.like_lap_only_this_time_you", lap);
            }
        }

        /// <summary>
        /// Namen zum Startfazit: an wem Rob in der ersten Runde auf der Strecke vorbeigegangen ist (bzw. wer an ihm), nach dem
        /// letzten Stand je Gegner – wer den Platz in derselben Runde zurückgeholt hat, zählt nicht. Leer ohne belegte Namen.
        /// </summary>
        internal static string StartNames(RaceChronicle chronicle, int variant, int netGain = int.MinValue)
        {
            var lapOne = (chronicle ?? RaceChronicle.Current).All().Where(e => e.Lap == 0 && e.SubjectKey != null &&
                (e.Kind == ChronicleKind.PositionGained || e.Kind == ChronicleKind.PositionLost) && e.Detail == ChronicleRecorder.OnTrack).ToList();
            var net = lapOne.GroupBy(e => e.SubjectKey).Select(g => g.Last()).Where(e => e.Subject != null).ToList();
            var passed = net.Where(e => e.Kind == ChronicleKind.PositionGained).Select(e => e.Subject).Take(3).ToList();
            var lostTo = net.Where(e => e.Kind == ChronicleKind.PositionLost).Select(e => e.Subject).Take(3).ToList();
            // 0.50 (iRacing Suzuka 06.12.): „Starker Start … einen Platz besser, doch Plätze an Wheeler2 und Thijs verloren“. Namen nur in
            // Richtung der Netto-Bilanz: gewonnen → an wem vorbei, verloren → wer vorbei, gleich → keine Namen.
            if (netGain != int.MinValue)
            {
                if (netGain <= 0) passed.Clear();
                if (netGain >= 0) lostTo.Clear();
            }
            if (passed.Count > 0)
            {
                string who = Join(passed);
                return Pick(variant,
                    RadioLanguage.Format("race_story.past", who),
                    RadioLanguage.Format(passed.Count == 1 ? "race_story.behind_you_now_single" : "race_story.behind_you_now_plural", Cap(who)),
                    RadioLanguage.Format("race_story.picked_off", who),
                    RadioLanguage.Format("race_story.you_ve_picked_up", who),
                    RadioLanguage.Format("race_story.overtaken_nice", who),
                    RadioLanguage.Format("race_story.clean_move_past", who),
                    RadioLanguage.Format("race_story.nice_one_dealt_with", who),
                    RadioLanguage.Format("race_story.places_made_behind_us_now", who));
            }
            if (lostTo.Count > 0)
            {
                string who = Join(lostTo);
                return Pick(variant,
                    RadioLanguage.Format(lostTo.Count == 1 ? "race_story.got_through_single" : "race_story.got_through_plural", Cap(who)),
                    RadioLanguage.Format(lostTo.Count == 1 ? "race_story.made_it_past_list_single" : "race_story.made_it_past_list_plural", who),
                    RadioLanguage.Format("race_story.lost_out_to", who),
                    RadioLanguage.Format(lostTo.Count == 1 ? "race_story.caught_you_single" : "race_story.caught_you_plural", Cap(who)),
                    RadioLanguage.Format("race_story.lost_the_place_to_stay_with", who),
                    RadioLanguage.Format("race_story.we_ll_get_that_back_from", who),
                    RadioLanguage.Format("race_story.passed_by_keep_your_head_up", who),
                    RadioLanguage.Format("race_story.line_up_the_counterattack_place_lost", who));
            }
            return "";
        }

        private static string Join(List<string> names)
        {
            if (names.Count == 1) return names[0];
            string and = RadioLanguage.Get("top_speed_watch.and");
            return string.Join(", ", names.Take(names.Count - 1)) + and + names[names.Count - 1];
        }

        /// <summary>
        /// Bilanz der Überholmanöver auf der Strecke aus der Chronik: gewonnen, verloren und die meistgenannten Gegner. Für
        /// Zwischenstand und Abschluss (nur belegte Duelle, keine Boxenstopps).
        /// </summary>
        internal static void Tally(RaceChronicle chronicle, out int gained, out int lost, out string rival, out int rivalSwaps)
        {
            var duels = (chronicle ?? RaceChronicle.Current).All().Where(e => (e.Kind == ChronicleKind.PositionGained || e.Kind == ChronicleKind.PositionLost) &&
                e.Detail == ChronicleRecorder.OnTrack).ToList();
            gained = duels.Count(e => e.Kind == ChronicleKind.PositionGained);
            lost = duels.Count(e => e.Kind == ChronicleKind.PositionLost);
            var top = duels.Where(e => e.SubjectKey != null && e.Subject != null).GroupBy(e => e.SubjectKey)
                .Select(g => new { Name = g.Last().Subject, Count = g.Count() }).OrderByDescending(g => g.Count).FirstOrDefault();
            rival = top != null && top.Count >= 2 ? top.Name : null;
            rivalSwaps = top == null ? 0 : top.Count;
        }

        /// <summary>
        /// Satz für den Zwischenstand: Überholbilanz auf der Strecke und der Hauptrivale. Leer, wenn noch nichts passiert ist.
        /// </summary>
        internal static string TallyText(RaceChronicle chronicle, bool names, int variant)
        {
            Tally(chronicle, out int gained, out int lost, out string rival, out int swaps);
            if (gained == 0 && lost == 0) return "";
            string g = gained == 1 ? RadioLanguage.Get("race_story.one_pass") :
                gained + RadioLanguage.Get("race_story.passes");
            string l = lost == 1 ? RadioLanguage.Get("race_story.passed_once") :
                RadioLanguage.Format("race_story.passed_times", lost);
            string balance;
            if (lost == 0) balance = Pick(variant,
                RadioLanguage.Format("race_story.on_track_so_far_no_place", g),
                RadioLanguage.Format("race_story.so_far_on_track_and_nobody", g),
                RadioLanguage.Format("race_story.on_track_defended_cleanly", Cap(g)),
                RadioLanguage.Format("race_story.track_tally_nothing_lost", g),
                RadioLanguage.Format("race_story.only_forwards_so_far", g),
                RadioLanguage.Format("race_story.strong_tally_and_nobody_got_past", g));
            else if (gained == 0) balance = Pick(variant,
                RadioLanguage.Format("race_story.on_track_you_ve_been_so", l),
                RadioLanguage.Format("race_story.track_tally_we_ll_win_some", l),
                RadioLanguage.Format("race_story.so_far_no_move_of_your", l),
                RadioLanguage.Format("race_story.on_track_stay_calm_chances_will", l),
                RadioLanguage.Format("race_story.so_far_patience_the_chance_will", l),
                RadioLanguage.Format("race_story.track_tally_we_ll_hit_back", l));
            else balance = Pick(variant,
                RadioLanguage.Format("race_story.on_track", g, l),
                RadioLanguage.Format("race_story.track_tally_and", g, l),
                RadioLanguage.Format("race_story.so_far_and", g, l),
                RadioLanguage.Format("race_story.busy_race", g, l),
                RadioLanguage.Format("race_story.back_and_forth", g, l),
                RadioLanguage.Format("race_story.proper_racing_so_far", g, l));
            if (!names || rival == null) return balance;
            return balance + " " + Pick(variant,
                RadioLanguage.Format("race_story.your_main_rival_is_swaps", rival, swaps),
                RadioLanguage.Format("race_story.you_ve_swapped_times_with", rival, swaps),
                RadioLanguage.Format("race_story.is_your_running_duel_swaps", rival, swaps),
                RadioLanguage.Format("race_story.the_duel_with_stands_at_swaps", rival, swaps),
                RadioLanguage.Format("race_story.your_running_battle_today_swaps", rival, swaps),
                RadioLanguage.Format("race_story.and_you_swaps_already", rival, swaps));
        }

        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);
    }
}
