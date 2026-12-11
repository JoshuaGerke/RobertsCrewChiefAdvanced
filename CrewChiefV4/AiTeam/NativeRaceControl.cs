using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Rennleitung aus Crew Chiefs eigener Erkennung (Rob 20.11.2026, LMU: „Du musst viel mehr nativ abgreifen“). Bei „nur das
    /// KI-Team spricht“ wurden Crew Chiefs Meldungen bisher stumm verworfen: gelbe und grüne Sektoren, Strafart und Grund,
    /// Runden bis zum Absitzen, „jetzt an die Box“. Diese Fälle werden hier erkannt und von der Crew in eigenen Worten gesagt.
    /// </summary>
    internal static class NativeRaceControl
    {
        /// <summary>Art der Meldung aus Crew Chiefs Klangordnern, null = nicht von hier.</summary>
        internal static string Classify(IEnumerable<string> folders)
        {
            foreach (string raw in folders ?? new string[0])
            {
                string f = (raw ?? "").Replace('\\', '/').Trim('/');
                if (!f.StartsWith("flags/", StringComparison.Ordinal) && !f.StartsWith("penalties/", StringComparison.Ordinal)) continue;
                for (int s = 1; s <= 3; s++)
                {
                    if (f == "flags/yellow_flag_sector_" + s) return "yellow:" + s;
                    if (f == "flags/double_yellow_flag_sector_" + s) return "dyellow:" + s;
                    if (f == "flags/green_flag_sector_" + s) return "green:" + s;
                }
                if (f == "flags/yellow_flag") return "yellow:0";
                if (f == "flags/double_yellow_flag") return "dyellow:0";
                if (f == "penalties/penalty_three_laps_left") return "pen-laps:3";
                if (f == "penalties/penalty_two_laps_left") return "pen-laps:2";
                if (f.StartsWith("penalties/penalty_one_lap_left", StringComparison.Ordinal) || f.StartsWith("penalties/one_lap_to_serve", StringComparison.Ordinal)) return "pen-laps:1";
                if (f == "penalties/pit_now_drive_through" || f == "penalties/pit_now_stop_go" || f == "penalties/warning_enter_pits_to_serve_penalty") return "pen-pitnow";
                if (f.StartsWith("penalties/drive_through_", StringComparison.Ordinal) || f == "penalties/new_penalty_drivethrough") return "pen-type:dt:" + Cause(f);
                if (f.StartsWith("penalties/stop_go_", StringComparison.Ordinal) || f == "penalties/new_penalty_stopgo") return "pen-type:sg:" + Cause(f);
                if (f == "penalties/time_penalty") return "pen-type:time:";
                if (f == "penalties/blue_move_now_or_be_penalized") return "pen-blue";
                // Platz zurückgeben nach Überholen unter Gelb (RaceRoom meldet es; Crew Chiefs eigene Meldung ging im Filter verloren).
                if (f == "flags/give_one_position_back_first_warning" || f == "flags/give_one_position_back_next_warning") return "giveback:1";
                if (f == "flags/give_positions_back_first_warning_intro" || f == "flags/give_positions_back_next_warning_intro") return "giveback:n";
                if (f == "flags/give_positions_back_completed") return "giveback-done";
                // Rob 24.11.: „Warum werden Verwarnungen und Strafen der Rennleitung nicht kommentiert?“ Bei „nur das KI-Team spricht“
                // fielen diese Crew-Chief-Meldungen bisher ersatzlos weg (alle Sims: rF2/LMU/GTR2 über die Spielmeldungen, iRacing über
                // Black Flag und Meatball, alle über die Kollisions- und Ausrittzählung). Neue Strafen selbst meldet die Strafwache.
                if (f == "flags/black_flag" || f == "penalties/new_penalty_black_flag") return "pen-black";
                if (f == "penalties/meatball_flag") return "pen-meatball";
                if (f == "penalties/penalty_disqualified" || f.StartsWith("penalties/disqualified_", StringComparison.Ordinal)) return "pen-dq";
                if (f == "penalties/you_still_have_a_penalty" || f == "penalties/penalty_not_served" ||
                    f.StartsWith("penalties/still_have_to_serve_", StringComparison.Ordinal)) return "pen-still";
                if (f == "penalties/warning_unsportsmanlike_driving") return "pen-warn:conduct";
                if (f == "penalties/warning_driving_too_slow") return "pen-warn:slow";
                if (f == "penalties/warning_wrong_way") return "pen-warn:wrongway";
                if (f.StartsWith("penalties/warning_headlights_required", StringComparison.Ordinal)) return "pen-warn:lights";
                if (f == "penalties/warning_enter_pits_to_avoid_exceeding_laps") return "pen-warn:stint";
                if (f == "penalties/too_many_car_to_car_collisions") return "pen-warn:contact";
                if (f == "penalties/one_more_collision_before_kick") return "pen-warn:kick-contact";
                if (f == "penalties/one_more_off_track_before_kick") return "pen-warn:kick-offtrack";
            }
            return null;
        }

        /// <summary>Name für die Ansprache („Rob, …“), vom Dienst aus den Einstellungen gesetzt.</summary>
        internal static string DriverName = "Rob";

        /// <summary>Setzt den Namen ein; ohne Namen bleibt ein vollständiger Satz („Achtung, Verwarnung …“).</summary>
        internal static string Lead(string line, string name)
        {
            if (!string.IsNullOrWhiteSpace(name)) return line.Replace("{n}", name.Trim());
            string t = line.StartsWith("{n}, ", StringComparison.Ordinal) ? line.Substring(5) : line;
            t = t.Replace(" {n},", ",").Replace(", {n}", "").Replace("{n}", "");
            return t.Length > 0 ? char.ToUpper(t[0], RadioLanguage.Culture) + t.Substring(1) : t;
        }

        private static string Cause(string f)
        {
            if (f.Contains("speeding")) return "speeding";
            if (f.Contains("cut")) return "cut";
            if (f.Contains("blue")) return "blue";
            if (f.Contains("false_start")) return "start";
            if (f.Contains("on_red")) return "red";
            if (f.Contains("overtaking")) return "pass";
            if (f.Contains("stint")) return "stint";
            return "";
        }

        internal static TeamMember Member(string kind) => kind.StartsWith("pen", StringComparison.Ordinal) || kind == "investigation" || kind == "giveback-done" ? TeamMember.Ben : TeamMember.Sara;

        /// <summary>
        /// „giveback:n“ bekommt die gemeldete Zahl der Plätze aus dem Spielstand. Dazu der Grund und die Frist: Monza 21.11. –
        /// Rob hatte beim Abkürzen überholt, Sara sagte „Überholen unter Gelb“; er erkannte die Strafe nicht als seine.
        /// Grund nur, wenn belegt (Gelb aktiv bzw. laufende Runde gestrichen), sonst neutral.
        /// </summary>
        internal static string Resolve(string kind, GameStateData gs)
        {
            // RaceRoom Norisring 22.11.: kind ist null für jede gewöhnliche Crew-Chief-Meldung (Runden, Position, Sprit …).
            // kind.StartsWith warf dann im Stimmfilter, das ganze Crew-Chief-Ereignis brach ab und Ben blieb das Rennen über stumm.
            if (gs == null || kind == null || !kind.StartsWith("giveback:", StringComparison.Ordinal)) return kind;
            string count = kind.Substring("giveback:".Length);
            if (count == "n")
            {
                int n = gs.FlagData.numCarsPassedIllegally;
                count = n == 1 ? "1" : n >= 2 && n <= 9 ? n.ToString(CultureInfo.InvariantCulture) : "n";
            }
            bool yellow = gs.FlagData.isLocalYellow || gs.SessionData.Flag == FlagEnum.YELLOW || gs.SessionData.Flag == FlagEnum.DOUBLE_YELLOW;
            string cause = yellow ? "yellow" : !gs.SessionData.CurrentLapIsValid ? "cut" : "rc";
            var view = Field.FieldService.Fresh(1);
            float left = view?.Player == null ? -1 : view.PlayerSlowDown;
            return "giveback:" + count + ":" + cause + (left >= 2 && left <= 120 ? ":" + ((int)Math.Round(left)).ToString(CultureInfo.InvariantCulture) : "");
        }


        /// <summary>Zuletzt gemeldete abgesessene Strafe (gegen doppelte Meldung aus Zählung und Rennleitung).</summary>
        internal static DateTime LastServedUtc = DateTime.MinValue;
        /// <summary>Schwarze Flagge der Rennleitung zuletzt aufgenommen (gegen die doppelte allgemeine Strafansage).</summary>
        internal static DateTime LastBlackUtc = DateTime.MinValue;
        /// <summary>Letzte Warnung „noch ein Vorfall, dann disqualifiziert“ (gegen die doppelte Limit-Ansage der Vorfallpunkte).</summary>
        internal static DateTime LastKickWarnUtc = DateTime.MinValue;
        internal static bool KickWarnedRecently(DateTime now, double seconds = 30) =>
            now >= LastKickWarnUtc && now - LastKickWarnUtc < TimeSpan.FromSeconds(seconds);

        /// <summary>Letzte Warnung vor der Disqualifikation: kurz, ohne Vorrede, mehrere Formulierungen.</summary>
        internal static string[] KickWarning(bool contact, string name)
        {
            return RadioLanguage.Pick(contact ? "native_race_control.kick_warning_contact" : "native_race_control.kick_warning_off_track")
                .Select(t => Lead(t, name)).ToArray();
        }

        internal static int Priority(string kind) => kind.StartsWith("giveback:", StringComparison.Ordinal) ? 9 :
            kind == "pen-black" || kind == "pen-meatball" || kind == "pen-dq" || kind == "pen-warn:wrongway" ? 9 :
            kind.StartsWith("pen-warn:kick", StringComparison.Ordinal) ? 10 :
            kind.StartsWith("pen-warn", StringComparison.Ordinal) ? 7 : kind == "pen-still" ? 6 :
            kind.StartsWith("dyellow", StringComparison.Ordinal) || kind.StartsWith("yellow", StringComparison.Ordinal) ? 8 :
            kind == "pen-pitnow" || kind == "pen-laps:1" ? 8 : kind.StartsWith("pen-type", StringComparison.Ordinal) ? 7 : 5;

        internal static string Topic(string kind)
        {
            string[] part = kind.Split(':');
            return "warning-rc-" + (part[0] == "pen-type" || part.Length < 2 ? part[0] : part[0] + "-" + part[1]);
        }

        /// <summary>Gesprochener Satz (DE/EN/ES, mehrere Formulierungen, zuletzt gehörte werden gemieden).</summary>
        internal static string Text(string kind)
        {
            var options = Options(kind);
            return options == null ? null : RadioVariants.Pick("rc-" + kind, options);
        }

        private static string[] V(string key, params string[] options) => options;

        /// <summary>Alle Formulierungen der aktuellen Sprache (auch für vorbereitete Clips).</summary>
        internal static string[] Options(string kind)
        {
            string[] part = kind.Split(':');
            string n = part.Length > 1 ? part[1] : "";
            switch (part[0])
            {
                case "yellow":
                    if (n == "0") return V("rc-yellow-here",
                        RadioLanguage.Get("native_race_control.yellow_right_here_in_your_section"),
                        RadioLanguage.Get("native_race_control.careful_yellow_ahead_of_you"),
                        RadioLanguage.Get("native_race_control.yellow_flag_right_here_careful"),
                        RadioLanguage.Get("native_race_control.yellow_yellow_adjust_your_speed"),
                        RadioLanguage.Get("native_race_control.yellow_right_here_ease_through"),
                        RadioLanguage.Get("native_race_control.yellow_here_no_overtaking"));
                    return V("rc-yellow",
                        RadioLanguage.Format("native_race_control.yellow_in_sector", n),
                        RadioLanguage.Format("native_race_control.heads_up_yellow_flag_in_sector", n),
                        RadioLanguage.Format("native_race_control.sector_is_yellow_no_overtaking", n),
                        RadioLanguage.Format("native_race_control.yellow_in_sector_careful_there", n),
                        RadioLanguage.Format("native_race_control.yellow_flag_sector_adjust_your_speed", n),
                        RadioLanguage.Format("native_race_control.sector_under_yellow", n));
                case "dyellow":
                    string where = n == "0" ? RadioLanguage.Get("native_race_control.right_here") : RadioLanguage.Format("native_race_control.in_sector", n);
                    return V("rc-dyellow",
                        RadioLanguage.Format("native_race_control.double_yellow_big_lift", where),
                        RadioLanguage.Format("native_race_control.careful_double_yellow_be_ready_to", where),
                        RadioLanguage.Format("native_race_control.double_yellow_very_careful", where),
                        RadioLanguage.Format("native_race_control.double_yellow_flag_no_passing", where),
                        RadioLanguage.Format("native_race_control.double_yellow_scrub_a_lot_of", where),
                        RadioLanguage.Format("native_race_control.careful_double_yellow_someone_could_be", where));
                case "green":
                    return V("rc-green",
                        RadioLanguage.Format("native_race_control.sector_is_green_again", n),
                        RadioLanguage.Format("native_race_control.green_in_sector_track_clear", n),
                        RadioLanguage.Format("native_race_control.sector_is_clear_again", n),
                        RadioLanguage.Format("native_race_control.yellow_lifted_in_sector", n),
                        RadioLanguage.Format("native_race_control.green_in_sector", n),
                        RadioLanguage.Format("native_race_control.sector_clear_racing_again", n));
                case "pen-laps":
                    string laps = n == "1" ? RadioLanguage.Get("menu_briefing.one_lap") : n == "2" ? RadioLanguage.Get("native_race_control.two_laps") : RadioLanguage.Get("native_race_control.three_laps");
                    return V("rc-pen-laps",
                        RadioLanguage.Format("native_race_control.left_to_serve_the_penalty", laps),
                        RadioLanguage.Format("native_race_control.the_penalty_has_to_be_served", laps),
                        RadioLanguage.Format("native_race_control.remember_the_penalty_left_for_it", laps),
                        RadioLanguage.Format("native_race_control.penalty_still_open_to_serve_it", laps),
                        RadioLanguage.Format("native_race_control.you_have_to_serve_the_penalty", laps),
                        RadioLanguage.Format("native_race_control.don_t_forget_the_penalty_left", laps)).Select(t => t +
                        (n == "1" ? RadioLanguage.Get("native_race_control.box_this_lap") : "")).ToArray();
                case "pen-pitnow":
                    return V("rc-pen-pitnow",
                        RadioLanguage.Get("native_race_control.box_now_serve_the_penalty"),
                        RadioLanguage.Get("native_race_control.in_now_for_the_penalty_or"),
                        RadioLanguage.Get("native_race_control.pit_this_lap_the_penalty_has"),
                        RadioLanguage.Get("native_race_control.last_chance_pit_for_the_penalty"),
                        RadioLanguage.Get("native_race_control.take_the_penalty_now_box"),
                        RadioLanguage.Get("native_race_control.into_the_pits_the_penalty_has"));
                case "pen-type":
                    var type = n == "dt" ? PenatiesData.DetailedPenaltyType.DRIVE_THROUGH : n == "sg" ? PenatiesData.DetailedPenaltyType.STOP_AND_GO : PenatiesData.DetailedPenaltyType.NONE;
                    string cause = part.Length > 2 ? part[2] : "";
                    var why = cause == "speeding" ? PenatiesData.DetailedPenaltyCause.SPEEDING_IN_PITLANE : cause == "cut" ? PenatiesData.DetailedPenaltyCause.CUT_TRACK :
                        cause == "blue" ? PenatiesData.DetailedPenaltyCause.IGNORED_BLUE_FLAG : cause == "start" ? PenatiesData.DetailedPenaltyCause.FALSE_START :
                        cause == "red" ? PenatiesData.DetailedPenaltyCause.EXITING_PITS_UNDER_RED : cause == "pass" ? PenatiesData.DetailedPenaltyCause.ILLEGAL_PASS_ROLLING_BEFORE_GREEN :
                        PenatiesData.DetailedPenaltyCause.NONE;
                    string what = n == "time" ? RadioLanguage.Get("incident_watch.a_time_penalty") : IncidentWatch.DetailedPenalty(type, why);
                    return V("rc-pen-type",
                        RadioLanguage.Format("native_race_control.race_control_reports", what),
                        RadioLanguage.Format("native_race_control.confirmed", what),
                        RadioLanguage.Format("native_race_control.that_s", what),
                        RadioLanguage.Format("native_race_control.from_race_control", what),
                        RadioLanguage.Format("native_race_control.info_from_race_control", what),
                        RadioLanguage.Format("native_race_control.race_control", what));
                case "investigation":
                    return V("rc-investigation",
                        RadioLanguage.Get("native_race_control.race_control_is_investigating_an_incident"),
                        RadioLanguage.Get("native_race_control.heads_up_race_control_investigation_you"),
                        RadioLanguage.Get("native_race_control.the_stewards_are_looking_at_an"),
                        RadioLanguage.Get("native_race_control.investigation_announced_stay_calm_nothing_s"),
                        RadioLanguage.Get("native_race_control.race_control_is_looking_at_an"),
                        RadioLanguage.Get("native_race_control.incident_under_review_you_re_involved"));
                case "pen-served":
                    return V("rc-pen-served",
                        RadioLanguage.Get("incident_watch.penalty_served_that_s_done"),
                        RadioLanguage.Get("incident_watch.good_the_penalty_s_done_back"),
                        RadioLanguage.Get("incident_watch.race_control_shows_the_penalty_as"),
                        RadioLanguage.Get("incident_watch.penalty_cleared_focus_back_on_driving"),
                        RadioLanguage.Get("native_race_control.penalty_done_eyes_forward_now"),
                        RadioLanguage.Get("native_race_control.that_s_the_penalty_done_back"));
                case "giveback":
                    string places = n == "1" ? RadioLanguage.Get("native_race_control.the_place") :
                        n == "n" ? RadioLanguage.Get("native_race_control.the_places") :
                        RadioLanguage.Format("native_race_control.places", n);
                    string him = n == "1" ? RadioLanguage.Get("native_race_control.him") : RadioLanguage.Get("native_race_control.them");
                    string reason = part.Length > 2 ? part[2] : "yellow";
                    string deadline = part.Length > 3 ? RadioLanguage.Format("native_race_control.you_have_seconds_for_it", part[3]) : "";
                    string[] lines;
                    if (reason == "cut")
                        lines = V("rc-giveback-cut",
                            RadioLanguage.Format("native_race_control.you_cut_the_track_while_passing", places),
                            RadioLanguage.Format("native_race_control.that_was_over_the_track_limits", places),
                            RadioLanguage.Format("native_race_control.race_control_for_cutting_give_back", places),
                            RadioLanguage.Format("native_race_control.track_limits_on_that_pass_let", him, places),
                            RadioLanguage.Format("native_race_control.cutting_costs_you_give_back_and", places),
                            RadioLanguage.Format("native_race_control.passed_off_track_give_back", places));
                    else if (reason == "rc")
                        lines = V("rc-giveback-rc",
                            RadioLanguage.Format("native_race_control.race_control_says_give_back_or", places),
                            RadioLanguage.Format("native_race_control.penalty_threat_give_back_now", places),
                            RadioLanguage.Format("native_race_control.illegal_pass_according_to_race_control", places),
                            RadioLanguage.Format("native_race_control.race_control_give_back_to_him", places),
                            RadioLanguage.Format("native_race_control.let_back_past_give_back_or", him, places),
                            RadioLanguage.Format("native_race_control.race_control_give_back_before_it", places));
                    else
                        lines = V("rc-giveback",
                            RadioLanguage.Format("native_race_control.you_passed_under_yellow_give_back", places),
                            RadioLanguage.Format("native_race_control.that_was_under_yellow_give_back", places),
                            RadioLanguage.Format("native_race_control.careful_that_pass_was_under_yellow", him, places),
                            RadioLanguage.Format("native_race_control.yellow_ignored_give_back_or_it", places),
                            RadioLanguage.Format("native_race_control.yellow_flag_breach_give_back_and", places),
                            RadioLanguage.Format("native_race_control.pass_under_yellow_give_back_right", places));
                    return lines.Select(t => t + deadline).ToArray();
                case "giveback-done":
                    return V("rc-giveback-done",
                        RadioLanguage.Get("native_race_control.place_given_back_that_s_clean"),
                        RadioLanguage.Get("native_race_control.done_race_control_is_happy"),
                        RadioLanguage.Get("native_race_control.well_done_the_yellow_flag_issue"),
                        RadioLanguage.Get("native_race_control.cleanly_handed_back_now_attack_again"),
                        RadioLanguage.Get("native_race_control.given_back_all_good"),
                        RadioLanguage.Get("native_race_control.done_now_let_s_go_and"));
                case "pen-warn":
                {
                    string name = DriverName;
                    string reasonText = n == "conduct" ? RadioLanguage.Get("native_race_control.reason_unsportsmanlike_driving") :
                        n == "slow" ? RadioLanguage.Get("native_race_control.you_re_going_too_slowly_on") :
                        n == "wrongway" ? RadioLanguage.Get("native_race_control.you_re_going_the_wrong_way") :
                        n == "lights" ? RadioLanguage.Get("native_race_control.turn_your_headlights_on") :
                        n == "stint" ? RadioLanguage.Get("native_race_control.you_need_to_pit_or_you") :
                        n == "contact" ? RadioLanguage.Get("native_race_control.too_many_collisions_with_other_cars") :
                        "";
                    // Suzuka 06.12.: Die Kick-Warnung ist die letzte vor der Disqualifikation. Kein „Verwarnung, nächste kann eine
                    // Strafe sein“ davor (falsch und zu lang), sondern sofort und klar: noch einer, dann disqualifiziert.
                    if (n == "kick-contact" || n == "kick-offtrack") return KickWarning(n == "kick-contact", name);
                    return V("rc-pen-warn",
                        RadioLanguage.Get("native_race_control.n_you_ve_had_a_warning"),
                        RadioLanguage.Get("native_race_control.heads_up_n_warning_from_race"),
                        RadioLanguage.Get("native_race_control.n_race_control_has_warned_you"),
                        RadioLanguage.Get("native_race_control.warning_for_us_n_keep_it"),
                        RadioLanguage.Get("native_race_control.n_that_was_a_warning_the"),
                        RadioLanguage.Get("native_race_control.n_that_s_a_warning_spotless"))
                        .Select(t => Lead(t, name) + reasonText).ToArray();
                }
                case "pen-black":
                    return V("rc-pen-black",
                        RadioLanguage.Get("native_race_control.n_black_flag_for_us_box"),
                        RadioLanguage.Get("native_race_control.heads_up_n_black_flag_we"),
                        RadioLanguage.Get("native_race_control.n_race_control_is_showing_us"),
                        RadioLanguage.Get("native_race_control.black_flag_n_box_box"),
                        RadioLanguage.Get("native_race_control.n_we_ve_been_given_a"),
                        RadioLanguage.Get("native_race_control.n_black_flag_for_us_box_2"))
                        .Select(t => Lead(t, DriverName)).ToArray();
                case "pen-meatball":
                    return V("rc-pen-meatball",
                        RadioLanguage.Get("native_race_control.n_meatball_flag_the_car_has"),
                        RadioLanguage.Get("native_race_control.heads_up_n_black_flag_with"),
                        RadioLanguage.Get("native_race_control.n_race_control_is_calling_us"),
                        RadioLanguage.Get("native_race_control.meatball_for_us_n_into_the"),
                        RadioLanguage.Get("native_race_control.n_damage_flag_the_car_must"),
                        RadioLanguage.Get("native_race_control.n_repair_flag_in_this_lap"))
                        .Select(t => Lead(t, DriverName)).ToArray();
                case "pen-dq":
                    return V("rc-pen-dq",
                        RadioLanguage.Get("native_race_control.n_we_ve_been_disqualified_that"),
                        RadioLanguage.Get("native_race_control.bad_news_n_disqualification"),
                        RadioLanguage.Get("native_race_control.n_race_control_has_disqualified_us"),
                        RadioLanguage.Get("native_race_control.disqualified_n_the_race_is_over"),
                        RadioLanguage.Get("native_race_control.n_that_s_a_disqualification_i"),
                        RadioLanguage.Get("native_race_control.n_disqualified_bitter_but_we_ll"))
                        .Select(t => Lead(t, DriverName)).ToArray();
                case "pen-still":
                    return V("rc-pen-still",
                        RadioLanguage.Get("native_race_control.n_you_still_have_a_penalty"),
                        RadioLanguage.Get("native_race_control.remember_the_penalty_n_it_hasn"),
                        RadioLanguage.Get("native_race_control.n_the_penalty_is_still_outstanding"),
                        RadioLanguage.Get("native_race_control.the_penalty_is_still_open_n"),
                        RadioLanguage.Get("native_race_control.n_reminder_penalty_not_done_yet"),
                        RadioLanguage.Get("native_race_control.n_the_penalty_is_still_open"))
                        .Select(t => Lead(t, DriverName)).ToArray();
                case "pen-blue":
                    return V("rc-pen-blue",
                        RadioLanguage.Get("native_race_control.blue_flag_let_him_by_now"),
                        RadioLanguage.Get("native_race_control.make_room_race_control_is_threatening"),
                        RadioLanguage.Get("native_race_control.let_him_through_now_last_warning"),
                        RadioLanguage.Get("native_race_control.ignoring_blue_means_a_penalty_let"),
                        RadioLanguage.Get("native_race_control.blue_make_room_now_or_it"),
                        RadioLanguage.Get("native_race_control.last_warning_on_blue_let_him"));
            }
            return null;
        }

        /// <summary>Kurze Flaggensätze für Sara vorab rendern.</summary>
        internal static IEnumerable<string> PreparedPhrases =>
            new[] { "yellow:0", "dyellow:0", "yellow:1", "yellow:2", "yellow:3", "dyellow:1", "dyellow:2", "dyellow:3", "green:1", "green:2", "green:3" }.SelectMany(Options);

        /// <summary>Gilt die Meldung noch? Gelb/Grün nach dem aktuellen Sektorstand, Strafen solange eine offen ist.</summary>
        internal static bool StillCurrent(string kind, GameStateData gs)
        {
            if (gs == null) return false;
            string[] part = kind.Split(':');
            int sector = part.Length > 1 && int.TryParse(part[1], out int s) ? s : 0;
            var flags = gs.FlagData.sectorFlags;
            FlagEnum flag = sector >= 1 && flags != null && sector <= flags.Length ? flags[sector - 1] : FlagEnum.UNKNOWN;
            switch (part[0])
            {
                // Im eigenen Abschnitt sagt Sara das lokale Gelb schon über die Flaggenbeobachtung – nicht doppelt.
                case "yellow": return sector == 0 ? !gs.FlagData.isLocalYellow : flag == FlagEnum.UNKNOWN || flag == FlagEnum.YELLOW || flag == FlagEnum.DOUBLE_YELLOW;
                case "dyellow": return sector == 0 ? !gs.FlagData.isLocalYellow : flag == FlagEnum.UNKNOWN || flag == FlagEnum.DOUBLE_YELLOW || flag == FlagEnum.YELLOW;
                case "green": return flag == FlagEnum.UNKNOWN || flag == FlagEnum.GREEN;
                case "pen-laps": case "pen-pitnow": return !gs.PitData.InPitlane && gs.PenaltiesData.NumOutstandingPenalties != 0;
                // 0.48 (LMU Paul Ricard 05.12.): „Du hast noch eine offene Strafe“ kam an der Boxenausfahrt, 0,2 s bevor die
                // abgesessene Durchfahrt erkannt war. Eben abgesessen heißt: nicht mehr offen.
                case "pen-still":
                    { var now = DateTime.UtcNow; return !gs.PitData.InPitlane && !(now >= LastServedUtc && now - LastServedUtc < TimeSpan.FromSeconds(30)); }
                // Die Disqualifikation am Sessionende meldet die Rundenwache.
                case "pen-dq": return gs.SessionData.SessionPhase != SessionPhase.Finished;
                case "giveback": return gs.FlagData.numCarsPassedIllegally > 0;
                default: return true;
            }
        }
    }
}
