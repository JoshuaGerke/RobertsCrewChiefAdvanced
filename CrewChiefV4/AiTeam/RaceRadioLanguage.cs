using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Short local wording for already confirmed facts. Selection never adds a cause,
    /// strategy, penalty or performance claim. The small per-topic memory survives a
    /// session reset so the same crew does not start every session with the same line.
    /// </summary>
    public sealed class RaceRadioLanguage
    {
        private readonly Random random;
        private readonly Dictionary<string, int> previous = new Dictionary<string, int>();

        public RaceRadioLanguage(int? seed = null)
        { random = seed.HasValue ? new Random(seed.Value) : new Random(); }

        private string Select(string topic, string[] phrases)
        {
            // Callers below use a fixed set of topics and immutable catalogues.
            // Keep a bound as a safeguard if another local topic is added later.
            int last;
            bool known = previous.TryGetValue(topic, out last);
            int next = random.Next(known && phrases.Length > 1 ? phrases.Length - 1 : phrases.Length);
            if (known && phrases.Length > 1 && next >= last) next++;
            if (!known && previous.Count >= 16) previous.Clear();
            previous[topic] = next;
            return phrases[next];
        }

        public string InvalidLap(bool repeated)
        {
            return Select(repeated ? "invalid-repeat" : "invalid-first", repeated
                ? CrewSpeechPolicy.RepeatedInvalidLapPhrases : CrewSpeechPolicy.FirstInvalidLapPhrases);
        }

        public string TrackLimit(bool repeated, bool lapInvalid)
        {
            string text = Select(repeated ? "limits-repeat" : "limits-first", repeated
                ? CrewSpeechPolicy.RepeatedTrackLimitPhrases : CrewSpeechPolicy.FirstTrackLimitPhrases);
            return lapInvalid ? text + CrewSpeechPolicy.LapInvalidSuffix : text;
        }

        public string Contact(bool heavy)
        { return heavy ? Select("contact-heavy", CrewSpeechPolicy.HeavyContactPhrases) : Select("contact", CrewSpeechPolicy.ContactPhrases); }

        public string WeatherRain(bool raining)
        { return Select(raining?"rain-start":"rain-stop",raining?CrewSpeechPolicy.RainStartPhrases:CrewSpeechPolicy.RainStopPhrases); }
        public string WeatherWetness(bool wetter)
        { return Select(wetter?"wetter":"drier",wetter?CrewSpeechPolicy.WetterPhrases:CrewSpeechPolicy.DrierPhrases); }

        public string DamageChanged() { return Select("damage-detected", CrewSpeechPolicy.DamageDetectedPhrases); }

        public string Stopped() { return Select("stopped", CrewSpeechPolicy.StoppedPhrases); }

        public string OffTrack(bool wet)
        { return Select("off-track", CrewSpeechPolicy.OffTrackPhrases) + (wet ? CrewSpeechPolicy.WetTrackHint : ""); }

        // Gleiche Klassen- und Gesamtposition: einfach "Platz", auch wenn die Fahrzeugzahlen abweichen (R3E zählt dort uneinheitlich)
        internal static bool SeparateClass(SessionData s) => s.ClassPosition > 0 &&
            (s.OverallPosition > 0 ? s.OverallPosition != s.ClassPosition :
             s.NumCarsInPlayerClass > 0 && s.NumCarsOverall > s.NumCarsInPlayerClass);

        // EN/ES nennen Positionen als "P7".
        internal static string Rank(SessionData s, int position) => RadioLanguage.IsGerman ?
            (SeparateClass(s) ? "Klassenplatz " : "Platz ") + position :
            "P" + position + (SeparateClass(s) ? RadioLanguage.Get("ai_radio_schedule.in_class") : "");

        internal static string RaceRanks(SessionData s) => s.ClassPosition <= 0 ?
            (s.OverallPosition > 0 ? RadioLanguage.Format("race_radio_language.p_overall", s.OverallPosition) : null) :
            Rank(s, s.ClassPosition) + (SeparateClass(s) && s.OverallPosition > 0 ? RadioLanguage.Format("ai_radio_schedule.p_overall", s.OverallPosition) : "");

        internal static string MeasuredGap(bool ahead, string name, string interval, bool separateClass, int variant = 0)
        {
            bool named = !string.IsNullOrWhiteSpace(name);
            if (named)
                return (separateClass ? RadioLanguage.Get("race_radio_language.in_your_class") : "") + RadioPhraseCatalog.Current.Format(
                    ahead ? "gap-front-measured" : "gap-rear-measured", variant, interval, name);
            if (separateClass)
            {
                string key = (variant & 1) == 0
                    ? (ahead ? "race_radio_language.class_gap_between_ahead" : "race_radio_language.class_gap_on_behind")
                    : (ahead ? "race_radio_language.class_gap_ahead" : "race_radio_language.class_gap_behind");
                return RadioLanguage.Format(key, interval);
            }
            string gapKey = (variant & 1) == 1
                ? (ahead ? "race_radio_language.gap_ahead" : "race_radio_language.gap_behind")
                : (ahead ? "race_radio_language.car_ahead_gap" : "race_radio_language.car_behind_gap");
            return RadioLanguage.Format(gapKey, interval);
        }

        internal static string DisqualificationCall => RadioLanguage.Get("race_radio_language.race_control_has_disqualified_us");

        public string Finish(SessionData s)
        {
            if (s == null || s.SessionPhase != SessionPhase.Finished) return null;
            // These flags take precedence over a numeric rank left over in the game state.
            if (s.IsDNF) return RadioLanguage.Get("race_radio_language.the_session_is_over_you_re");
            if (s.IsDisqualified) return DisqualificationCall;
            if (s.ClassPosition == 1 && !SeparateClass(s)) return (Select("victory", CrewSpeechPolicy.FinishPhrases) + " " + Debrief(s)).TrimEnd();
            string ranks = RaceRanks(s);
            if (ranks == null) return RadioLanguage.Get("race_radio_language.chequered_flag_final_position_isn_t");
            string text = RadioLanguage.Get("race_radio_language.chequered_flag") + ranks + ".";
            if (s.ClassPosition == 1) return (text + RadioVariants.Pick("finish-class-win", RadioLanguage.Get("race_radio_language.class_win_strong_drive"), RadioLanguage.Get("race_radio_language.class_win_that_was_really_good"), RadioLanguage.Get("race_radio_language.winning_the_class_brilliant_drive"), RadioLanguage.Get("race_radio_language.class_win_congratulations_from_the_whole"),
                RadioLanguage.Get("race_radio_language.class_win_top_of_your_class"),
                RadioLanguage.Get("race_radio_language.yesss_class_win_what_a_drive"),
                RadioLanguage.Get("race_radio_language.class_win_first_in_your_class"),
                RadioLanguage.Get("race_radio_language.class_win_goosebumps_on_the_radio")) + " " + Debrief(s)).TrimEnd();
            if (s.ClassPosition > 0 && s.SessionStartClassPosition > s.ClassPosition)
            {
                int gain = s.SessionStartClassPosition - s.ClassPosition;
                bool separate = SeparateClass(s);
                string gainKey = separate
                    ? (gain == 1 ? "race_radio_language.finish_gained_class_single" : "race_radio_language.finish_gained_class_plural")
                    : (gain == 1 ? "race_radio_language.finish_gained_single" : "race_radio_language.finish_gained_plural");
                text += " " + string.Format(RadioLanguage.Culture,
                    RadioVariants.Pick("finish-gained", RadioLanguage.Pick(gainKey)),
                    gain, s.SessionStartClassPosition);
            }
            // Funkfeuer 30.11. (Rob): Steigerung der Freude – Platz 3 Podium, Platz 2 noch mehr, der Sieg (oben) ganz groß.
            // Die Freude kommt vor dem Fazit, danach folgt keine zweite Podiumszeile aus dem Katalog.
            bool podium = s.ClassPosition == 2 || s.ClassPosition == 3;
            if (podium) text += " " + (s.ClassPosition == 2 ? Select("finish-p2", SecondPlacePhrases) : Select("finish-p3", ThirdPlacePhrases));
            string debrief = Debrief(s);
            if (debrief.Length > 0) text += " " + debrief;
            if (podium) return text;
            string group = s.ClassPosition > 0 && s.ClassPosition <= 3 ? "finish-podium" : "finish-other";
            var catalog = RadioPhraseCatalog.Current;
            var variants = Enumerable.Range(0, catalog.Count(group)).Select(i => catalog.Format(group, i))
                .Where(line => !line.StartsWith("Im Ziel", StringComparison.OrdinalIgnoreCase)).ToArray();
            return variants.Length == 0 ? text : text + " " + Select(group, variants);
        }

        /// <summary>Platz 3 im Ziel: Freude über das Podium (Funkfeuer 30.11.).</summary>
        internal static string[] ThirdPlacePhrases => RadioLanguage.Pick("race_radio_language.third_place");
        // Platz 2: eine Stufe mehr Emotion als Platz 3, aber nie „Sieg“ oder „gewonnen“.
        /// <summary>Platz 2 im Ziel: mehr Emotion als Platz 3 (Funkfeuer 30.11.).</summary>
        internal static string[] SecondPlacePhrases => RadioLanguage.Pick("race_radio_language.second_place");

        /// <summary>Kurzes Rennfazit (Rob 16.11.2026): schnellste eigene Runde und Vorfallpunkte, nur aus bestätigten Werten.</summary>
        internal static string Debrief(SessionData s)
        {
            var parts = new List<string>();
            float best = s.PlayerLapTimeSessionBest;
            if (best > 10 && best < 3600)
                parts.Add(RadioLanguage.Get("race_radio_language.fastest_lap") + LocalAnswers.LapTime(best) + ".");
            if (IncidentPointsWatch.Known(s))
                parts.Add(s.CurrentIncidentCount == 0
                    ? RadioVariants.Pick("debrief-clean", RadioLanguage.Get("race_radio_language.not_a_single_incident_point_clean"), RadioLanguage.Get("race_radio_language.zero_incident_points_spotless"), RadioLanguage.Get("race_radio_language.not_one_incident_point_that_s"), RadioLanguage.Get("race_radio_language.clean_all_the_way_no_incident"))
                    : RadioLanguage.Format("ai_team_service.incident_points_of", s.CurrentIncidentCount, s.MaxIncidentCount));
            return string.Join(" ", parts);
        }

        /// <summary>Use only after a same-rival on-track pass has been confirmed.</summary>
        public static string Overtake(int confirmedPassCount, int position, string driverName, bool classRank = false, int firstVariant = 0)
        {
            if (confirmedPassCount <= 0 || position <= 0) return null;
            string name = new string((driverName ?? "Rob").Where(c => char.IsLetter(c) || c == ' ' || c == '-').Take(30).ToArray()).Trim();
            if (name.Length == 0) name = "Rob";
            var catalog = RadioPhraseCatalog.Current;
            string rank = position + (classRank ? RadioLanguage.Get("active_race_observer.in_your_class") : "");
            if (confirmedPassCount == 1) return catalog.Format("pass-first", firstVariant, rank, name);
            string repeat = catalog.Format("pass-repeat", confirmedPassCount - 2, rank);
            // Rob 16.11.: auch beim zweiten, dritten Überholen persönlich – im Wechsel mit und ohne Namen.
            return confirmedPassCount % 2 == 0 ? RadioPhraseCatalog.Address(repeat, name) : repeat;
        }

    }
}
