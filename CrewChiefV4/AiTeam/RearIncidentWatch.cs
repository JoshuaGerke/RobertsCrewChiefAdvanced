using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Dreher oder Unfall direkt hinter Rob, für alle Sims mit Lagebild.
    /// RaceRoom Hockenheim 23.11. (Rob, 21:38:47): „Hinter mir hat sich jemand gedreht.“ Die Gefahrmeldungen schauen nur nach
    /// vorn; der Wagen hinter Rob (Iban Garcia, eben noch 0,9 s dahinter) drehte sich, und niemand sagte etwas. Für Rob ist das
    /// Renngeschehen: Der Druck von hinten ist weg oder der Verfolger fällt zurück. Sara sagt es kurz mit Namen, wenn ein Wagen
    /// bis etwa 4 s (höchstens 400 m) hinter Rob sich dreht oder stehen bleibt – bestätigt nach 300 ms, je Wagen höchstens alle
    /// 90 s und insgesamt höchstens alle 12 s.
    /// </summary>
    /// <remarks>
    /// Rob 28.11. (iRacing Navarra): „Max 200 Meter vor und hinter mir, dann aber Echtzeit: Dreher, langsame Fahrzeuge, Unfälle.“
    /// Lucas Raine brach 70 m hinter Rob von 37 auf 13 m/s ein, Ali Yüksel drehte sich 90 m dahinter – beides blieb ungesagt,
    /// weil hinten nur Dreher (rückwärts) und Stillstand zählten. Jetzt: bis 200 m hinter Rob (ohne Zeitgrenze).
    /// 0.43: „Langsam“ allein zählt nicht mehr (Mastercode: ein Tempoverdacht ohne räumlichen Beleg ist keine Gefahr).
    /// Ali Yüksels Dreher bleibt; Lucas Raine wäre heute nur noch gemeldet worden, wenn er stehen bleibt oder kriecht.
    /// </remarks>
    internal sealed class RearIncidentWatch
    {
        internal const float MaxBehindM = (float)RaceTrafficWatch.HazardReachM, MinBehindM = 5f;
        internal static readonly TimeSpan Confirm = TimeSpan.FromMilliseconds(300);
        internal static readonly TimeSpan SameCarAgain = TimeSpan.FromSeconds(90);
        internal static readonly TimeSpan AnyAgain = TimeSpan.FromSeconds(12);

        internal sealed class Incident
        {
            public string Name;
            public float GapS, GapM;
            public bool Stopped, Slow;
            /// <summary>Weitere Wagen, die im selben Moment hinter Rob stehen oder sich gedreht haben (Massenunfall).</summary>
            public List<string> Others = new List<string>();
        }

        private readonly Dictionary<string, DateTime> called = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private DateTime lastCall = DateTime.MinValue;
        private int session = int.MinValue, variant;

        internal void Reset() { called.Clear(); lastCall = DateTime.MinValue; session = int.MinValue; }

        internal static bool Relevant(FieldCarView c, DateTime now) =>
            c != null && !c.IsPlayer && !c.InPit && !string.IsNullOrWhiteSpace(c.Name) && c.LapDelta == 0 &&
            // 0.43 (A1, Mastercode Classify): „langsam“ aus dem eigenen Tempovergleich ist hinten keine Gefahr mehr (Imola 30.11.:
            // sechs Meldungen „hinter dir“, alle mit field=slow, alle normal gefahren). Dreher und bestätigter Stillstand bleiben.
            (c.Motion == CarMotion.Spun || c.Motion == CarMotion.Stopped) &&
            c.MotionSinceUtc != default(DateTime) && now >= c.MotionSinceUtc && now - c.MotionSinceUtc >= Confirm &&
            !float.IsNaN(c.GapM) && c.GapM <= -MinBehindM && c.GapM >= -MaxBehindM;

        /// <summary>Nächster gedrehter oder stehender Wagen direkt hinter Rob, sonst null.</summary>
        internal static Incident Nearest(FieldView view, DateTime now)
        {
            if (view == null || view.Cars == null || view.Player == null || !view.Fresh(now, 2) || view.InMenus || view.Paused || view.InReplay) return null;
            var cars = view.Cars.Where(c => Relevant(c, now)).OrderByDescending(c => c.GapM).ToList();
            var car = cars.FirstOrDefault();
            // Massenunfall nur mit Wagen, die stehen oder sich gedreht haben; ein langsamer Wagen daneben ist kein Beteiligter.
            return car == null ? null : new Incident { Name = car.Name, GapS = car.GapS, GapM = car.GapM, Stopped = car.Motion == CarMotion.Stopped,
                Slow = car.Motion == CarMotion.Slow,
                Others = car.Motion == CarMotion.Slow ? new List<string>() :
                    cars.Skip(1).Where(c => c.Motion != CarMotion.Slow).Select(c => c.Name).Take(3).ToList() };
        }

        internal Incident Take(FieldView view, GameStateData gs, DateTime now)
        {
            if (gs == null) return null;
            if (gs.SessionData.SessionId != session) { called.Clear(); lastCall = DateTime.MinValue; session = gs.SessionData.SessionId; }
            if (gs.SessionData.SessionType != SessionType.Race || gs.PitData.InPitlane || gs.SessionData.SessionPhase != SessionPhase.Green) return null;
            if (lastCall != DateTime.MinValue && now >= lastCall && now - lastCall < AnyAgain) return null;
            var incident = Nearest(view, now);
            if (incident == null) return null;
            if (called.TryGetValue(incident.Name, out var at) && now >= at && now - at < SameCarAgain) return null;
            called[incident.Name] = now; lastCall = now;
            foreach (var other in incident.Others) called[other] = now;
            return incident;
        }

        /// <summary>
        /// LMU Sebring 23.11. (Rob, 22:29:57): „Gar keine Ansagen, dass es hinter mir einen Massencrash gab.“ Stehen mehrere Wagen
        /// zugleich hinter Rob, sagt Sara es als einen Satz mit allen Namen.
        /// </summary>
        internal string CrashText(IList<string> names)
        {
            var list = (names ?? new List<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            int v = variant++;
            if (list.Count < 2)
                return RadioVariants.At(v,
                    RadioLanguage.Get("rear_incident_watch.big_crash_behind_you_several_cars"),
                    RadioLanguage.Get("rear_incident_watch.there_s_been_a_crash_behind"),
                    RadioLanguage.Get("rear_incident_watch.multi_car_crash_behind_you_you"));
            string joined = string.Join(", ", list.Take(list.Count - 1)) + RadioLanguage.Get("top_speed_watch.and") + list[list.Count - 1];
            return RadioVariants.At(v,
                RadioLanguage.Format("rear_incident_watch.big_crash_behind_you", joined),
                RadioLanguage.Format("rear_incident_watch.crash_behind_you_are_stopped", joined),
                RadioLanguage.Format("rear_incident_watch.crash_behind_you_involving_you_re", joined),
                RadioLanguage.Format("rear_incident_watch.have_crashed_behind_you", joined));
        }

        /// <summary>Kurz wie eine Spotterin, mit Namen; ohne Namen „hinter dir“.</summary>
        internal string Text(string name, bool stopped, bool slow = false)
        {
            bool named = !string.IsNullOrWhiteSpace(name);
            string who = named ? name : RadioLanguage.Get("rear_incident_watch.someone");
            int v = variant++;
            if (slow && !stopped)
                return RadioVariants.At(v,
                    RadioLanguage.Format("rear_incident_watch.behind_you_is_suddenly_slow", who),
                    RadioLanguage.Format("rear_incident_watch.behind_you_has_a_problem_much", who),
                    RadioLanguage.Format("rear_incident_watch.behind_you_is_dropping_away_you", who),
                    RadioLanguage.Format("rear_incident_watch.slow_car_behind_you", who));
            if (stopped)
                return RadioVariants.At(v,
                    RadioLanguage.Format("rear_incident_watch.has_stopped_behind_you", who),
                    RadioLanguage.Format("rear_incident_watch.behind_you_has_come_to_a", who),
                    RadioLanguage.Format("rear_incident_watch.behind_you_is_stopped_the_pressure", who),
                    RadioLanguage.Format("rear_incident_watch.incident_behind_you_is_stopped", who));
            return RadioVariants.At(v,
                RadioLanguage.Format("rear_incident_watch.has_spun_behind_you", who),
                RadioLanguage.Format("rear_incident_watch.spin_behind_you", who),
                RadioLanguage.Format("rear_incident_watch.is_spinning_behind_you_you_ve", who),
                RadioLanguage.Format("rear_incident_watch.behind_you_has_spun", who),
                RadioLanguage.Format("rear_incident_watch.has_gone_off_behind_you", who));
        }
    }
}
