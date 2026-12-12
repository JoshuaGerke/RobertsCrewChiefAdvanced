using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Ein Startplatz für alle (RaceRoom Monza 17.11.2026): „2 Plätze hinter der Startposition“ und 20 s später „seit dem Start
    /// 14 Plätze verloren“ – manche Sims ändern den gemeldeten Startplatz während des Rennens. Der erste gemeldete Wert einer
    /// Rennsitzung gilt, für Status, Zwischenstand, Sprachfragen und Start-Urteil gleichermaßen.
    /// AC und RaceRoom melden jede Session mit der Kennung -1 (21.11.): Der Startplatz 7 aus dem AC-Rennen in Monza galt
    /// danach im RaceRoom-Rennen in Mantorp (Start 18) weiter – „Platz 21, seit dem Start 14 Plätze verloren“. Die Strecke
    /// gehört deshalb zur Kennung, und jede neue Session setzt den Startplatz zurück.
    /// </summary>
    internal static class RaceStartLatch
    {
        private static readonly object gate = new object();
        private static string session;
        private static int position;
        private static int gridPosition;
        private static bool frozen;
        private static bool pitlaneAtGreen, fromPitlane, greenDecided;

        internal static string Key(SessionData s) => s == null ? null :
            s.SessionId + "|" + (s.TrackDefinition == null ? "" : s.TrackDefinition.name);

        /// <summary>Vor dem Start (Startaufstellung, Einführungsrunde, Countdown) zeigt die Sim den Startplatz als aktuellen Platz.</summary>
        internal static bool BeforeStart(SessionPhase p) =>
            p == SessionPhase.Countdown || p == SessionPhase.Formation || p == SessionPhase.Gridwalk || p == SessionPhase.Garage;

        /// <summary>
        /// Startplatz in der Klasse für diese Rennsitzung; 0 wenn unbekannt.
        /// RaceRoom Hockenheim 25.11.2026: Bei der neuen Rennsitzung setzte Crew Chief den Startplatz auf 4, weil RaceRoom das Feld
        /// zu dem Zeitpunkt noch nicht sortiert hatte. Ben begrüßte mit „Startplatz 6“, später hieß es bei Platz 6 „seit dem Start
        /// 2 Plätze verloren“. Vor dem Start gilt deshalb der aktuelle Platz in der Startaufstellung; mit Grün wird er festgehalten.
        /// Ohne Beobachtung vor dem Start bleibt es beim ersten gemeldeten Startplatz der Sim.
        /// </summary>
        internal static int Position(SessionData s)
        {
            if (s == null || s.SessionType != SessionType.Race) return 0;
            lock (gate)
            {
                string key = Key(s);
                if (key != session) { session = key; position = 0; gridPosition = 0; frozen = false; pitlaneAtGreen = false; fromPitlane = false; greenDecided = false; }
                if (!frozen)
                {
                    if (BeforeStart(s.SessionPhase)) { if (s.ClassPosition > 0) gridPosition = s.ClassPosition; }
                    else if (s.SessionPhase == SessionPhase.Green || s.SessionPhase == SessionPhase.FullCourseYellow ||
                             s.SessionPhase == SessionPhase.Checkered || s.SessionPhase == SessionPhase.Finished)
                    {
                        if (gridPosition > 0) position = gridPosition;
                        frozen = true;
                    }
                }
                if (!frozen && gridPosition > 0) return gridPosition;
                if (position <= 0 && s.SessionStartClassPosition > 0) position = s.SessionStartClassPosition;
                return position;
            }
        }

        /// <summary>Jeden Takt aufrufen, damit der Platz in der Startaufstellung auch ohne Ansage mitläuft.</summary>
        internal static void Observe(SessionData s) => Position(s);

        /// <summary>
        /// 0.53.2 (iRacing Donington 11.12.): Rob musste aus der Boxengasse starten (Grün kam, er stand noch in der Box). Die Crew
        /// sagte „der Start war nicht ideal, Platz 15“, „gestartet bist du 9 Plätze weiter vorn“ und im Ziel „von 5 gestartet“.
        /// Steht Rob bei Grün in der Boxengasse, gilt als Startplatz der Platz, mit dem er auf die Strecke kommt.
        /// </summary>
        internal static void Observe(SessionData s, bool inPitlane)
        {
            Position(s);
            if (s == null || s.SessionType != SessionType.Race) return;
            lock (gate)
            {
                if (Key(s) != session || !frozen) return;
                // 0.53.3 (iRacing Summit Point 12.12.): Nach dem Unfall in Runde 1 fuhr Rob zur Reparatur in die Box; das galt als
                // Boxengassenstart mit Startplatz 17 („Platz 18, 1 abgegeben seit der Startampel“, gestartet war er als 8.). Ein
                // Boxengassenstart ist es nur, wenn Rob im ersten Takt nach Grün in der Boxengasse steht.
                if (!greenDecided && (s.SessionPhase == SessionPhase.Green || s.SessionPhase == SessionPhase.FullCourseYellow))
                {
                    greenDecided = true;
                    pitlaneAtGreen = inPitlane && s.CompletedLaps == 0;
                }
                if (pitlaneAtGreen && !fromPitlane && !inPitlane && s.ClassPosition > 0 && s.ClassPosition < 200)
                {
                    position = s.ClassPosition;
                    fromPitlane = true;
                }
            }
        }

        /// <summary>Rob ist in dieser Rennsitzung aus der Boxengasse gestartet.</summary>
        internal static bool FromPitlane(SessionData s)
        {
            if (s == null || s.SessionType != SessionType.Race) return false;
            lock (gate) return fromPitlane && Key(s) == session;
        }

        /// <summary>Für die Bilanz nach dem Rennen: die zuletzt beobachtete Rennsitzung war ein Boxengassenstart.</summary>
        internal static bool LastRaceFromPitlane { get { lock (gate) return fromPitlane; } }

        internal static void Reset() { lock (gate) { session = null; position = 0; gridPosition = 0; frozen = false; pitlaneAtGreen = false; fromPitlane = false; greenDecided = false; } }
    }
}
