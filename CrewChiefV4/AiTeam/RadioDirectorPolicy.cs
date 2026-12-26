using System;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Rangfolge der Funkregie (Masterprompt Kap. 10): Sicherheit vor Pflicht vor Ereignis vor Daten.</summary>
    internal enum RadioRank { Safety = 0, Mandatory = 1, Event = 2, Data = 3 }

    /// <summary>Entscheidung der Funkregie über eine Meldung.</summary>
    internal enum RadioVerdict { Send, Hold, Drop }

    /// <summary>Lage, in der die Funkregie entscheidet.</summary>
    internal struct RadioSituation
    {
        public bool PlayerOut, StartPhase, SameHazardNamed;
        /// <summary>Gebündelter Platzverlust um mindestens <see cref="RadioDirectorPolicy.BigLossPlaces"/> Plätze.</summary>
        public bool BigPositionLoss;
        /// <summary>Rob hat gerade die Führung übernommen und noch nichts davon gehört.</summary>
        public bool TakesLead;
        /// <summary>Das Startfazit ist durch und Grün seit mindestens 45 s: Robs eigene Plätze zählen wieder.</summary>
        public bool FieldSorted;
        /// <summary>Zuletzt gesendete Sicherheitsmeldung; MinValue = keine.</summary>
        public DateTime LastSafetyUtc;
        /// <summary>Zuletzt gesendete Erinnerung ans Boxenlimit; MinValue = keine.</summary>
        public DateTime LastPitLimitUtc;
        public DateTime Now;
    }

    /// <summary>
    /// Die Funkregie als eine Stelle, die über jede beobachtete Rennmeldung entscheidet, bevor sie zum Lautsprecher geht.
    /// Regeln (jede aus einer Aufnahme vom 21.11.):
    /// - Rob aus dem Rennen (schwarze Flagge, DSQ, Aufgabe): nur noch die Meldung dazu, Strafen und Auswertung (AC Monza).
    /// - Startphase: nur Sicherheit und Pflicht; derselbe Fahrer binnen 10 s nur einmal als Gefahr (RaceRoom Mantorp).
    /// - Datenmeldungen (Status, Zwischenstand, Pace, Coaching) warten 6 s nach einer Sicherheitsmeldung, damit Rob nach
    ///   „Gelb!“ oder „Unfall voraus!“ nicht sofort die Platzstatistik hört.
    /// - Der Hinweis zur Boxenausfahrt wartet 8 s nach der Erinnerung ans Boxenlimit (RaceRoom Mantorp).
    /// </summary>
    internal static class RadioDirectorPolicy
    {
        internal static readonly TimeSpan DataAfterSafety = TimeSpan.FromSeconds(6);
        internal const int BigLossPlaces = 3;

        /// <summary>Platzverlust laut Beleg („…;places=N“) um mindestens <see cref="BigLossPlaces"/> Plätze?</summary>
        internal static bool BigLoss(string topic, string evidence)
        {
            if (topic != "position-loss" || evidence == null) return false;
            int i = evidence.IndexOf(";places=", StringComparison.Ordinal);
            if (i < 0) return false;
            string rest = evidence.Substring(i + 8);
            int end = rest.IndexOf(';');
            return int.TryParse(end < 0 ? rest : rest.Substring(0, end), out int n) && n >= BigLossPlaces;
        }
        /// <summary>RaceRoom Mantorp 21.11.: Hinweis zur Ausfahrt 3 s nach dem Boxenlimit. Er wartet, bis Rob das Limit verdaut hat.</summary>
        internal static readonly TimeSpan PitExitAfterLimit = TimeSpan.FromSeconds(8);

        /// <summary>Flaggen und Rennleitung: Gelb, Grün, Blau, Schwarz, Full Course Yellow, Safety Car.</summary>
        internal static bool IsFlag(string topic) =>
            !string.IsNullOrEmpty(topic) && (topic.StartsWith("warning-flag", StringComparison.Ordinal) ||
            topic.StartsWith("warning-rc-", StringComparison.Ordinal) && !topic.StartsWith("warning-rc-pen", StringComparison.Ordinal) &&
            !topic.StartsWith("warning-rc-giveback", StringComparison.Ordinal));

        internal static RadioRank Classify(string topic)
        {
            if (string.IsNullOrEmpty(topic)) return RadioRank.Event;
            if (topic == "warning-penalty" || topic.StartsWith("warning-rc-pen", StringComparison.Ordinal) ||
                topic.StartsWith("warning-rc-giveback", StringComparison.Ordinal) || topic == "warning-flag-5" ||
                topic == "race-disqualified" || topic == "warning-tracklimit" || topic.StartsWith("pit-", StringComparison.Ordinal) ||
                topic.StartsWith("damage", StringComparison.Ordinal) || topic.StartsWith("warning-engine", StringComparison.Ordinal) ||
                topic == "corner-watch")
                return RadioRank.Mandatory;
            if (topic.StartsWith("warning-", StringComparison.Ordinal) || topic.StartsWith("race-hazard", StringComparison.Ordinal) ||
                topic.StartsWith("race-traffic", StringComparison.Ordinal) || topic.StartsWith("race-class", StringComparison.Ordinal) ||
                topic.StartsWith("spotter", StringComparison.Ordinal))
                return RadioRank.Safety;
            if (topic == "status" || topic == "ahead" || topic == "behind" || topic == "progress" || topic == "pace" ||
                topic == "fuel" || topic == "tyres" || topic == "stint" || topic == "vehicle" || topic == "weather" ||
                topic == "race-summary" || topic == "focus-brief" || topic.StartsWith("coach", StringComparison.Ordinal) ||
                topic.StartsWith("insight", StringComparison.Ordinal) || topic == "incident-points" || topic == "resume")
                return RadioRank.Data;
            return RadioRank.Event;
        }

        /// <summary>Was mit der Meldung geschieht, und warum (null bei „senden“).</summary>
        internal static RadioVerdict Decide(string topic, RadioSituation s, out string reason)
        {
            reason = null;
            if (s.PlayerOut && !RaceExclusion.Allowed(topic)) { reason = "player_out_of_race"; return RadioVerdict.Drop; }
            if (s.StartPhase)
            {
                // AMS2 Buenos Aires 04.12.: Rob drehte sich 76 s nach Grün und fiel von 5 auf 15. „Von Platz 5 auf 15 zurückgefallen“
                // entfiel als Startphasen-Meldung und kam nie. Ein Absturz um drei und mehr Plätze gehört zum Nötigsten.
                // AMS2 Granja Viana 25.12.: Rob ging 33 s nach Grün in Führung, die Meldung fiel weg; „Platz 1“ kam erst nach 3,5 Minuten.
                if (!RaceRhythm.StartEssential(topic) && !(topic == "position-loss" && s.BigPositionLoss) && !(topic == "position" && s.TakesLead) &&
                    // RaceRoom Zandvoort 25.12.: Platz 13 nach 72 s wurde fünfmal verworfen und kam erst nach 41 s, am Ende von Runde 1.
                    !(s.FieldSorted && ActiveRaceObserver.PlaceNews(topic)))
                { reason = "race_start_phase_essentials_only"; return RadioVerdict.Drop; }
                // LMU 21.11.: „Sektor 1 ist gelb“ fiel weg, weil Sara 1 s vorher denselben Fahrer genannt hatte. Flaggen nie.
                if (s.SameHazardNamed && !IsFlag(topic)) { reason = "race_start_same_hazard_named"; return RadioVerdict.Drop; }
            }
            if (Classify(topic) == RadioRank.Data && s.LastSafetyUtc != DateTime.MinValue && s.Now >= s.LastSafetyUtc &&
                s.Now - s.LastSafetyUtc < DataAfterSafety)
            { reason = "data_waits_after_safety_call"; return RadioVerdict.Hold; }
            if (topic == "pit-exit" && s.LastPitLimitUtc != DateTime.MinValue && s.Now >= s.LastPitLimitUtc &&
                s.Now - s.LastPitLimitUtc < PitExitAfterLimit)
            { reason = "pit_exit_waits_after_pit_limit"; return RadioVerdict.Hold; }
            return RadioVerdict.Send;
        }
    }
}
