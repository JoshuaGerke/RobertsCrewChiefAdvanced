using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Testfahrt 0.45, AMS2 Buenos Aires mit GT1, 04.12.2026. Jeder Test nimmt die echten Werte aus den Logs dieser Fahrt.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca045BuenosAiresTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 4, 18, 16, 45, DateTimeKind.Utc);
        private string wasLanguage;
        private bool wasDeterministic;

        [SetUp]
        public void SetUp()
        {
            wasLanguage = RadioLanguage.Current; RadioLanguage.Current = RadioLanguage.German;
            wasDeterministic = RadioVariants.Deterministic; RadioVariants.Deterministic = true;
            RaceChronicle.Current.Reset(); RaceRhythm.PlentyLeftNow = true;
        }

        [TearDown]
        public void TearDown()
        {
            RadioLanguage.Current = wasLanguage; RadioVariants.Deterministic = wasDeterministic;
            RaceChronicle.Current.Reset(); RaceRhythm.PlentyLeftNow = true;
        }

        private static GameStateData Moving(float kmh)
        {
            var gs = new GameStateData(1);
            gs.SessionData.SessionPhase = SessionPhase.Green;
            gs.PositionAndMotionData.CarSpeed = kmh / 3.6f;
            gs.SessionData.CurrentLapIsValid = true;
            return gs;
        }

        // Fix 1: Quali 18:16:45Z, 11,56 s mit vier Rädern neben der Strecke, AMS2 meldet IsOffRacingSurface nicht. Keine Warnung.
        [Test]
        public void OffTrack_from_wheel_surfaces_warns_once_when_the_sim_reports_no_surface_flag()
        {
            bool off = false;
            var watch = new IncidentWatch { DynamicsOffTrack = _ => off };
            var car = Moving(120);
            Assert.IsFalse(car.PenaltiesData.IsOffRacingSurface, "AMS2: Crew Chief kennt den Untergrund nicht");
            Assert.IsEmpty(watch.Evaluate(car, car, T, false));
            off = true;
            Assert.IsEmpty(watch.Evaluate(car, car, T.AddSeconds(.1), false), "erst nach zwei Sekunden");
            var calls = new List<KeyValuePair<TeamMember, string>>();
            for (double t = .5; t <= 11.6; t += .5) calls.AddRange(watch.Evaluate(car, car, T.AddSeconds(t), false));
            Assert.AreEqual(1, calls.Count, "ein Ausritt von 11,6 s: genau eine Warnung");
            Assert.AreEqual(TeamMember.Mik, calls[0].Key);
            Assert.IsTrue(CrewSpeechPolicy.OffTrackPhrases.Contains(calls[0].Value), calls[0].Value);

            // Randstein-Berührung von 0,6 s: nichts.
            off = false; watch.Evaluate(car, car, T.AddSeconds(60), false);
            off = true; watch.Evaluate(car, car, T.AddSeconds(61), false);
            Assert.IsEmpty(watch.Evaluate(car, car, T.AddSeconds(61.6), false));
            off = false;
            Assert.IsEmpty(watch.Evaluate(car, car, T.AddSeconds(62), false));
        }

        [Test]
        public void Dynamics_off_track_needs_three_wheels_off_and_a_fresh_frame()
        {
            var a = new DrivingDynamicsAnalyzer();
            var f = new DynamicsFrame { Driving = true, Speed = 40, LapDistance = 900 };
            for (int i = 0; i < 4; i++) f.Surfaces[i] = WheelSurface.Off;
            f.TimeS = 1; a.Observe(f);
            Assert.IsTrue(a.OffTrackNow(DateTime.UtcNow), "vier Räder im Gras");
            Assert.IsFalse(a.OffTrackNow(DateTime.UtcNow.AddSeconds(2)), "altes Bild zählt nicht");
            for (int i = 0; i < 4; i++) f.Surfaces[i] = i < 2 ? WheelSurface.Kerb : WheelSurface.Road;
            f.TimeS = 1.1; a.Observe(f);
            Assert.IsFalse(a.OffTrackNow(DateTime.UtcNow), "Randstein ist kein Ausritt");
            for (int i = 0; i < 4; i++) f.Surfaces[i] = WheelSurface.Off;
            f.Speed = 2; f.TimeS = 1.2; a.Observe(f);
            Assert.IsFalse(a.OffTrackNow(DateTime.UtcNow), "im Stand kein Ausritt");
        }

        // Fix 2: Quali 19:19:54 Ortszeit, „letzte Runde“ bei 125 s Restzeit und 98 s Rundenzeit.
        [Test]
        public void Timed_session_is_not_on_its_last_lap_while_the_clock_allows_another()
        {
            Assert.IsTrue(SessionLapObserver.ClockAllowsAnotherLap(true, 125f, 98.4f, 99.1f, 97.2f), "125 s, Runde 98 s: noch eine");
            Assert.IsFalse(SessionLapObserver.ClockAllowsAnotherLap(true, 26f, 98.4f, 99.1f, 97.2f), "26 s: das ist die letzte");
            Assert.IsTrue(SessionLapObserver.ClockAllowsAnotherLap(true, 125f, -1f, 98.9f, -1f), "ohne Bestzeit zählt die letzte Rundenzeit");
            Assert.IsFalse(SessionLapObserver.ClockAllowsAnotherLap(false, 125f, 98.4f, 99.1f, 97.2f), "Rundenrennen: die Uhr zählt nicht");
            Assert.IsFalse(SessionLapObserver.ClockAllowsAnotherLap(true, 125f, -1f, -1f, -1f), "ohne jede Rundenzeit nichts behaupten");
        }

        // Fix 4: Rennen 19:27:47, Dreher 76 s nach Grün, von 5 auf 15. Die Meldung fiel als Startphasen-Meldung weg.
        [Test]
        public void Big_loss_in_the_start_phase_is_sent_small_loss_waits()
        {
            string reason;
            var big = new RadioSituation { StartPhase = true, Now = T,
                BigPositionLoss = RadioDirectorPolicy.BigLoss("position-loss", "confirmed_grouped_class_position_loss;places=10") };
            Assert.AreEqual(RadioVerdict.Send, RadioDirectorPolicy.Decide("position-loss", big, out reason), reason);
            var small = new RadioSituation { StartPhase = true, Now = T,
                BigPositionLoss = RadioDirectorPolicy.BigLoss("position-loss", "confirmed_grouped_class_position_loss;places=1") };
            Assert.AreEqual(RadioVerdict.Drop, RadioDirectorPolicy.Decide("position-loss", small, out reason));
            Assert.IsFalse(RadioDirectorPolicy.BigLoss("status", "x;places=10"), "nur der Platzverlust");
            Assert.IsFalse(RadioDirectorPolicy.BigLoss("position-loss", "confirmed_grouped_class_position_loss"), "ohne Zahl kein Absturz");
        }

        // Fix 5a: „Im Ziel, Platz 11“, danach in der Bilanz „Du bist Platz 10“.
        [Test]
        public void Finish_place_is_latched_at_the_own_line_and_used_by_the_debrief()
        {
            var rec = new ChronicleRecorder(RaceChronicle.Current);
            var gs = new GameStateData(T.Ticks);
            gs.SessionData.SessionId = 4; gs.SessionData.SessionType = SessionType.Race; gs.SessionData.SessionPhase = SessionPhase.Green;
            gs.SessionData.ClassPosition = 5; gs.SessionData.CompletedLaps = 0; gs.carClass = new CarData.CarClass();
            rec.Observe(gs, T);
            gs.SessionData.CompletedLaps = 4; gs.SessionData.ClassPosition = 12; gs.SessionData.SessionPhase = SessionPhase.Checkered;
            rec.Observe(gs, T.AddSeconds(500));
            gs.SessionData.CompletedLaps = 5; gs.SessionData.ClassPosition = 11; gs.SessionData.SessionPhase = SessionPhase.Finished;
            rec.Observe(gs, T.AddSeconds(530));
            gs.SessionData.ClassPosition = 10; rec.Observe(gs, T.AddSeconds(560));
            var finish = RaceChronicle.Current.Of(ChronicleKind.Finish).Single();
            Assert.AreEqual(11, finish.Position, "Platz an Robs eigener Ziellinie");
            Assert.AreEqual(ChronicleRecorder.AtOwnLine, finish.Detail);

            var cars = new List<FieldCarView>
            {
                new FieldCarView { Name = "Kaito Mori", PlaceClass = 1, Place = 1, CompletedLaps = 5, GapS = 40f, BestLap = 96.8f },
                new FieldCarView { Name = "Lars Brede", PlaceClass = 2, Place = 2, CompletedLaps = 5, GapS = 31.3f, BestLap = 97.0f },
                new FieldCarView { Name = "Tomas Halle", PlaceClass = 3, Place = 3, CompletedLaps = 5, GapS = 33.4f, BestLap = 97.1f },
                new FieldCarView { Name = "Rob", IsPlayer = true, PlaceClass = 10, Place = 10, CompletedLaps = 5, GapS = 0, BestLap = 98.4f },
            };
            var view = new FieldView { Utc = T, Session = FieldSession.Race, Cars = cars, Player = cars[3] };
            string text = SessionDebrief.ComposeRace(view, "Rob", RaceChronicle.Current.All(), 0);
            StringAssert.Contains("Platz 11", text);
            StringAssert.DoesNotContain("Platz 10", text);
            // Fix 5b: „Lars Brede mit 8,7, dann Tomas Halle mit 6,6 Sekunden“ – der Dritte näher am Sieger als der Zweite.
            StringAssert.Contains("Dahinter Lars Brede, dann Tomas Halle.", text, "unstimmige Abstände: nur die Namen");
            StringAssert.DoesNotContain("6,6", text);
        }

        [Test]
        public void Podium_gaps_stay_when_they_grow_with_the_place()
        {
            var cars = new List<FieldCarView>
            {
                new FieldCarView { Name = "Kaito Mori", PlaceClass = 1, Place = 1, CompletedLaps = 5, GapS = 40f },
                new FieldCarView { Name = "Lars Brede", PlaceClass = 2, Place = 2, CompletedLaps = 5, GapS = 37.5f },
                new FieldCarView { Name = "Tomas Halle", PlaceClass = 3, Place = 3, CompletedLaps = 5, GapS = 33.4f },
                new FieldCarView { Name = "Rob", IsPlayer = true, PlaceClass = 4, Place = 4, CompletedLaps = 5, GapS = 0 },
            };
            string text = SessionDebrief.ComposeRace(new FieldView { Utc = T, Session = FieldSession.Race, Cars = cars, Player = cars[3] }, "Rob", null, 0);
            StringAssert.Contains("Lars Brede mit 2,5 Sekunden, dann Tomas Halle mit 6,6 Sekunden", text);
        }

        // Fix 5c: Ben sagte „3,1 Sekunden“, später „2,1 Sekunden … bleibt ähnlich“.
        [Test]
        public void Steady_trend_is_contradicted_when_the_spoken_gap_moved_more_than_half_a_second()
        {
            var now = new RaceGapMeasurement(2.1f, RaceGapKind.SimulatorTiming, T);
            Assert.IsTrue(NativeTimingEvents.SteadyContradicted(NativeTimingTrend.Steady, now, 3.1f));
            Assert.IsFalse(NativeTimingEvents.SteadyContradicted(NativeTimingTrend.Steady, now, 2.4f), "0,3 s: ähnlich stimmt");
            Assert.IsFalse(NativeTimingEvents.SteadyContradicted(NativeTimingTrend.Steady, now, float.NaN), "noch nichts gesagt");
            Assert.IsFalse(NativeTimingEvents.SteadyContradicted(NativeTimingTrend.Decreasing, now, 3.1f), "„wird kleiner“ passt");
        }

        // Fix 3: 5-Runden-Rennen, Crew Chief kennt die Rundenzahl in AMS2 nicht; „Ruhig bleiben am Start, das Rennen ist lang.“
        [Test]
        public void Short_race_has_no_long_race_lines()
        {
            Assert.AreEqual(RaceLength.Short, RaceRhythm.Classify(false, 0, 5, 98.4f));
            Assert.IsFalse(RaceRhythm.PlentyLeft(RaceLength.Short, 5, false, float.NaN));
            Assert.IsFalse(RaceRhythm.PlentyLeft(RaceLength.Long, 3, false, float.NaN), "Schluss eines langen Rennens");
            Assert.IsFalse(RaceRhythm.PlentyLeft(RaceLength.Medium, -1, true, 420f), "7 Minuten übrig");
            Assert.IsTrue(RaceRhythm.PlentyLeft(RaceLength.Long, 30, false, float.NaN));
            Assert.IsTrue(RaceRhythm.PlentyLeft(RaceLength.Unknown, -1, false, float.NaN), "unbekannt: wie bisher");

            var s = new SessionData { SessionType = SessionType.Race, SessionNumberOfLaps = 0, SessionHasFixedTime = true };
            Assert.AreEqual(0, RaceRhythm.SessionLaps(s), "Zeitrennen ohne Rundenzahl");
            s.SessionNumberOfLaps = 5; Assert.AreEqual(5, RaceRhythm.SessionLaps(s));

            RaceRhythm.PlentyLeftNow = false;
            var lines = Enumerable.Range(0, 8).Select(v => SessionGreetingDirector.Motivation(SessionType.Race, v)).ToList();
            Assert.IsFalse(lines.Any(l => l.Contains("lang")), string.Join(" | ", lines));
            Assert.AreEqual(8, lines.Distinct().Count());
            s.ClassPosition = 15;
            foreach (int v in Enumerable.Range(0, 5))
                StringAssert.DoesNotContain("lang", ActiveRaceObserver.StartVerdict(s, 5, "Rob", v));
            StringAssert.DoesNotContain("lang", ActiveRaceObserver.PositionLost(s, 15, 4));
            StringAssert.Contains("Jede Runde zählt", RaceRhythm.StayCalmTail());

            RaceRhythm.PlentyLeftNow = true;
            StringAssert.Contains("Ruhig bleiben am Start, das Rennen ist lang.", SessionGreetingDirector.Motivation(SessionType.Race, 4), "langes Rennen: wie bisher");
        }

        // Rennen: „Reifen zu heiß“ lag 14-mal bereit und kam nie, Rob war 5 Runden lang im Zweikampf (Anspannung um 0,8 bis 1).
        [Test]
        public void Important_tyre_warning_waits_at_most_ten_seconds_but_never_side_by_side()
        {
            var load = new RadioLoad { DensityOverride = 1 };
            var t0 = T;
            load.Update(.9, t0);
            string reason;
            Assert.IsFalse(load.Allows("tyre-hot", 5, t0.AddSeconds(5), out reason, t0), "erst warten");
            Assert.AreEqual("load_tension_data_waits", reason);
            load.Update(.9, t0.AddSeconds(11));
            Assert.IsTrue(load.Allows("tyre-hot", 5, t0.AddSeconds(11), out reason, t0), "nach 10 s auch im Zweikampf");
            Assert.IsTrue(load.Allows("insight-dirty-tyres", 4, t0.AddSeconds(11), out reason, t0));
            Assert.IsFalse(load.Allows("weather-track", 3, t0.AddSeconds(11), out reason, t0), "Wetter bleibt Statistik und wartet");
            load.NoteOverlap(true, t0.AddSeconds(11));
            load.Update(1, t0.AddSeconds(11.5));
            Assert.IsFalse(load.Allows("tyre-hot", 5, t0.AddSeconds(11.5), out reason, t0), "Seite an Seite nie");
            Assert.AreEqual("load_important_waits_side_by_side", reason);
            Assert.IsTrue(load.Allows("tyre-hot", 5, t0.AddSeconds(14), out reason, t0), "zwei Sekunden frei: jetzt");
        }

        // Fix 6: „Nick, was machst du eigentlich hier?“ – Ben: „Die Liste enthält keinen Fahrer namens Nick.“
        [Test]
        public void Nick_as_address_goes_to_Mik_but_a_rival_called_Nick_does_not()
        {
            var r = TeamRouter.Route("Nick, was machst du eigentlich hier?", TeamMember.Ben);
            Assert.AreEqual(TeamMember.Mik, r.Member);
            Assert.IsTrue(r.AddressedByName);
            StringAssert.DoesNotContain("Nick", r.Question);
            Assert.AreNotEqual(TeamMember.Mik, TeamRouter.Route("Wie weit ist Nick weg?", TeamMember.Ben).Member);
            Assert.AreNotEqual(TeamMember.Mik, TeamRouter.Route("Nick ist schneller als ich?", TeamMember.Ben).Member);
        }

        [Test]
        public void Crew_does_not_promise_better_watching_during_the_race()
        {
            string prompt = AiPersonas.SystemPrompt(TeamMember.Ben, "Rob", false);
            StringAssert.Contains("Versprich keine Besserung im laufenden Rennen", prompt);
        }
    }
}
