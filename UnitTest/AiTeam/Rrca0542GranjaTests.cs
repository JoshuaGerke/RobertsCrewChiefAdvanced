using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.54.2: Robs AMS2-Fahrten vom 25.12.2026 (Granja Viana Kart, Donington), LiveDiagnostics 20261225T080341-a629ab4bb2 und
    /// 20261225T090945-5f5709ffd7.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0542GranjaTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 25, 8, 46, 19, DateTimeKind.Utc);
        private const int Session = 542;

        [SetUp]
        public void German() { RadioLanguage.Current = RadioLanguage.German; }

        private static GameStateData Race(int position = 6, int laps = 3, SessionPhase phase = SessionPhase.Green)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = Session; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = phase;
            s.SessionData.ClassPosition = position; s.SessionData.OverallPosition = position; s.SessionData.CompletedLaps = laps;
            s.SessionData.CurrentLapIsValid = true;
            s.SessionData.TrackDefinition = new TrackDefinition("Granja_Viana:GranjaVianaKart121", 1210f);
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = 20;
            return s;
        }

        private static List<ObservedRaceCall> Run(ActiveRaceObserver observer, GameStateData gs, double from, double to, Action<ObservedRaceCall, DateTime> deliver = null)
        {
            var calls = new List<ObservedRaceCall>();
            for (int i = 0; from + i * .1 <= to + .001; i++)
            {
                var now = T.AddSeconds(from + i * .1);
                observer.Observe(gs, now, "Rob", 0);
                var c = observer.Take(gs, now, false, false, false, 0, null, "Rob");
                if (c == null) continue;
                calls.Add(c); deliver?.Invoke(c, now);
            }
            return calls;
        }

        // ---------- 1. Führung in der Startphase, Platz nach Full Course Yellow ----------

        [Test]
        public void Taking_the_lead_is_said_in_the_start_phase_other_places_wait()
        {
            var s = new RadioSituation { StartPhase = true, Now = T };
            Assert.AreEqual(RadioVerdict.Drop, RadioDirectorPolicy.Decide("position", s, out _));
            s.TakesLead = true;
            Assert.AreEqual(RadioVerdict.Send, RadioDirectorPolicy.Decide("position", s, out _));
            Assert.AreEqual(RadioVerdict.Drop, RadioDirectorPolicy.Decide("position-loss", s, out _));
        }

        [Test]
        public void Unheard_lead_is_still_said_after_a_full_course_yellow()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race(position: 2, laps: 1);
            Run(observer, gs, 0, 1);
            gs.SessionData.ClassPosition = 1;
            Run(observer, gs, 1.1, 4, (c, now) => c.MarkConsumed(now)); // Startphase: verworfen, nie gehört
            Assert.AreEqual(2, observer.KnownPosition);
            gs.SessionData.SessionPhase = SessionPhase.FullCourseYellow;
            Run(observer, gs, 4.1, 60);
            Assert.AreEqual(2, observer.KnownPosition, "unter Gelb gilt weiter der gehörte Platz");
            gs.SessionData.SessionPhase = SessionPhase.Green;
            var calls = Run(observer, gs, 60.1, 70);
            Assert.IsTrue(calls.Any(c => c.Topic == "position" && c.StatedPosition == 1), "Platz 1 kommt nach dem Gelb");
        }

        [Test]
        public void Own_stop_under_yellow_still_resets_the_known_place()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race(position: 4);
            Run(observer, gs, 0, 1);
            gs.SessionData.SessionPhase = SessionPhase.FullCourseYellow; gs.PitData.InPitlane = true; gs.SessionData.ClassPosition = 9;
            Run(observer, gs, 1.1, 5);
            Assert.AreEqual(9, observer.KnownPosition);
        }

        // ---------- 2. Schnelle Platzwechsel knapp ----------

        [Test]
        public void Next_place_shortly_after_the_last_heard_one_is_brief()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race(position: 6);
            Run(observer, gs, 0, 1);
            Action<ObservedRaceCall, DateTime> heard = (c, now) => { c.MarkPlaybackStarted(now); c.MarkPlaybackFinished(now.AddSeconds(3), false); };
            gs.SessionData.ClassPosition = 5;
            var first = Run(observer, gs, 1.1, 6, heard).First(c => c.Topic == "position");
            Assert.IsFalse(first.Brief);
            Run(observer, gs, 6.1, 13.9, heard);
            gs.SessionData.ClassPosition = 4;
            var second = Run(observer, gs, 14, 18, heard).First(c => c.Topic == "position");
            Assert.IsTrue(second.Brief, "13 s danach");
            Run(observer, gs, 18.1, 59.9, heard);
            gs.SessionData.ClassPosition = 3;
            var third = Run(observer, gs, 60, 65, heard).First(c => c.Topic == "position");
            Assert.IsFalse(third.Brief, "nach einer ruhigen Minute wieder ausführlich");
        }

        // ---------- 3. Letzte Runde beginnt unter Gelb ----------

        [Test]
        public void Last_lap_started_under_yellow_is_called_with_the_green_flag()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race(laps: 11);
            gs.SessionData.SessionNumberOfLaps = 13; gs.SessionData.SessionLapsRemaining = 2; gs.SessionData.SessionPhase = SessionPhase.FullCourseYellow;
            Run(observer, gs, 0, 2);
            gs.SessionData.CompletedLaps = 12; gs.SessionData.SessionLapsRemaining = 1;
            Assert.IsFalse(Run(observer, gs, 2.1, 30).Any(c => c.Topic == "race-end"), "unter Gelb noch nicht");
            gs.SessionData.SessionPhase = SessionPhase.Green;
            Assert.IsTrue(Run(observer, gs, 30.1, 33).Any(c => c.Topic == "race-end"));

            var watch = new LapWatch();
            var before = Race(laps: 11, phase: SessionPhase.FullCourseYellow); before.SessionData.SessionLapsRemaining = 2;
            var line = Race(laps: 12, phase: SessionPhase.FullCourseYellow); line.SessionData.SessionLapsRemaining = 1; line.SessionData.IsNewLap = true;
            Assert.IsNull(watch.Evaluate(before, line, -1, -1, false));
            var green = Race(laps: 12); green.SessionData.SessionLapsRemaining = 1; green.SessionData.SessionRunningTime = 30;
            StringAssert.Contains("Runde", watch.Evaluate(line, green, -1, -1, false));
        }

        // ---------- 4. Runden unter Full Course Yellow ----------

        private static LapRecord Lap(int number, float time, bool neutral = false, float fuel = .3f) =>
            new LapRecord { LapNumber = number, LapTime = time, Valid = true, Neutralised = neutral, FuelUsed = fuel, Position = 5 };

        [Test]
        public void Yellow_laps_are_no_own_best_and_get_no_verdict()
        {
            var observer = new SessionLapObserver();
            var gs = Race(laps: 1);
            observer.Observe(gs, null, T, true);
            gs.SessionData.CompletedLaps = 2;
            observer.Observe(gs, Lap(2, 87.300f, true, -1), T.AddSeconds(1), true);
            Assert.IsNull(observer.Take(gs, T.AddSeconds(1.1), false), "„1:27,300“ ist kein Maßstab");
            // Die schnellste Runde endet unter Gelb: keine Ansage, aber der Vergleich bleibt.
            gs.SessionData.CompletedLaps = 3; gs.SessionData.SessionPhase = SessionPhase.FullCourseYellow;
            observer.Observe(gs, Lap(3, 45.020f, false, -1), T.AddSeconds(50), true);
            gs.SessionData.CompletedLaps = 4; gs.SessionData.SessionPhase = SessionPhase.Green;
            observer.Observe(gs, Lap(4, 45.500f, false, -1), T.AddSeconds(100), true);
            var call = observer.Take(gs, T.AddSeconds(100.1), false);
            Assert.IsNotNull(call); Assert.AreEqual("race-lap", call.Topic, "langsamer als 45,020, keine neue Bestzeit");
        }

        [Test]
        public void Yellow_laps_do_not_bend_pace_trend_or_fuel()
        {
            var laps = new List<LapRecord> { Lap(2, 45.1f), Lap(3, 45.2f), Lap(4, 87f, true, .12f), Lap(5, 45.2f), Lap(6, 45.1f) };
            CollectionAssert.AreEqual(new[] { 2, 3, 5, 6 }, CrewChiefV4.AiTeam.Strategy.StrategyWatch.StintLaps(laps).Select(l => l.Key).ToArray());
            var six = new List<LapRecord> { Lap(2, 45f), Lap(3, 45f), Lap(4, 45f), Lap(5, 87f, true), Lap(6, 88f, true), Lap(7, 86f, true) };
            Assert.IsNull(new RaceRadioDirector().ConsistentPaceLoss(six), "langsam war das Feld, nicht Rob");
        }

        [Test]
        public void Memory_marks_the_lap_that_saw_a_full_course_yellow()
        {
            var memory = new AiRaceMemory();
            GameStateData previous = null;
            var now = T; float fuel = 5;
            for (int lap = 1; lap <= 5; lap++)
                for (int i = 0; i < 20; i++)
                {
                    var gs = Race(laps: lap, phase: lap == 3 && i > 5 && i < 12 ? SessionPhase.FullCourseYellow : SessionPhase.Green);
                    now = now.AddSeconds(1); gs.Now = now;
                    gs.SessionData.IsNewLap = i == 0 && lap > 1; gs.SessionData.LapTimePrevious = 45; gs.SessionData.PreviousLapWasValid = true;
                    gs.FuelData.FuelUseActive = true; fuel -= lap == 3 ? .005f : .015f; gs.FuelData.FuelLeft = fuel;
                    memory.Update(previous, gs, now);
                    previous = gs;
                }
            var laps = memory.GetLaps();
            CollectionAssert.AreEqual(new[] { 4 }, laps.Where(l => l.Neutralised).Select(l => l.LapNumber).ToArray());
            Assert.AreEqual(.3f, memory.AverageFuelPerLap(out int samples), .02f, "Verbrauch nur aus Rennrunden");
            Assert.Greater(samples, 0);
        }

        // ---------- 5. Ausfälle unter Gelb, Safety Car ----------

        private static OpponentData Car(string name, int position) => new OpponentData { DriverRawName = name, CanUseName = true, IsActive = true,
            ClassPosition = position, OverallPosition = position, CompletedLaps = 3, Speed = 20, CarClass = new CarData.CarClass() };

        [Test]
        public void Departure_under_yellow_is_called_and_the_safety_car_is_none()
        {
            GameStateData At(double s, bool gone)
            {
                var g = Race(phase: SessionPhase.FullCourseYellow); g.Now = T.AddSeconds(s);
                if (!gone) { g.OpponentData["a"] = Car("Matheus Costa", 9); g.OpponentData["sc"] = Car("Safety Car", 24); }
                g.OpponentData["b"] = Car("Lars Vogt", 5);
                return g;
            }
            var events = new NativeFieldEvents();
            var before = At(0, false); var after = At(0, true); var later = At(3.5, true);
            events.CaptureDepartures(before, after, T);
            events.CaptureDepartures(after, later, T.AddSeconds(3.5));
            events.Observe(later, T.AddSeconds(3.5), null, true);
            var call = events.Take(later, T.AddSeconds(3.5), false, true, false);
            Assert.IsNotNull(call);
            StringAssert.Contains("Matheus Costa", call.Text); StringAssert.DoesNotContain("Safety", call.Text);
            Assert.IsTrue(call.IsValid(later, T.AddSeconds(4)), "auch unter Gelb gültig");
        }

        [Test]
        public void Safety_car_is_not_counted_in_the_greeting()
        {
            var gs = Race(position: 1);
            for (int i = 2; i <= 23; i++) gs.OpponentData["c" + i] = Car("Fahrer " + i, i);
            gs.OpponentData["sc"] = Car("Safety Car", 24);
            Assert.AreEqual(23, SessionGreetingDirector.FieldSize(gs));
        }

        // ---------- 6. Kleinere ----------

        [TestCase("Alexa, spotte aus.", false)] [TestCase("Sara, Spotter aus", false)] [TestCase("Spotte an", true)] [TestCase("Spotter wieder ein", true)]
        [TestCase("Wie weit ist der Spotter weg", null)] [TestCase("Lass den Spotter bitte nicht aus", null)]
        public void Spotter_command_survives_a_misheard_address(string text, bool? expected) => Assert.AreEqual(expected, SpotterCommand.Parse(text));

        [Test]
        public void Contact_phrase_without_topic_is_not_resumed_but_answers_are()
        {
            string filler = CrewSpeechPolicy.IncidentPhrases.First(p => p.Split(' ').Length >= InterruptedRadio.MinWords);
            Assert.IsFalse(InterruptedRadio.Resumable(null, TeamMember.Mik, filler));
            Assert.IsTrue(InterruptedRadio.Resumable(null, TeamMember.Ben, "Du brauchst noch drei Liter bis ins Ziel, Rob."));
        }

        [Test]
        public void Sector_time_is_not_turned_into_a_gap()
        {
            string template = BattleSectorWatch.AttackText("Lucia Vega", 2, .9f, 4);
            StringAssert.Contains("Lucia Vega", template); StringAssert.Contains("ab", template);
            Assert.IsNull(BattleVoice.Validate("Lucia Vega liegt in Sektor 2 neun Zehntel hinter dir – bleib dran und schlag dort zu!", "In Sektor 2 nimmst du Lucia Vega 0,9 Sekunden ab.",
                new List<string> { "Lucia Vega" }, null, new List<string>(), out string why));
            Assert.IsNotNull(why);
            Assert.AreEqual("sector_time_as_gap", BattleVoice.MeaningChange("lucia vega liegt in sektor 2 hinter dir", "in sektor 2 nimmst du lucia vega 0,9 ab"));
            Assert.AreEqual("denies_loss", BattleVoice.MeaningChange("caio teixeira zieht vorbei – platz 8 ist nicht verloren", "caio teixeira ist vorbei. platz verloren, jetzt platz 8.", true));
        }

        [Test]
        public void Own_class_best_is_not_compared_with_the_fastest_rival()
        {
            var gs = Race();
            var rival = Car("Gabriel Oliveira", 2); rival.CarClass = gs.carClass;
            rival.OpponentLapData.Add(new LapData { LapNumber = 3, IsValid = true, LapTime = 45.3f, SectorTimes = new[] { 15f, 15.1f, 15.2f } });
            gs.OpponentData["g"] = rival;
            gs.SessionData.PlayerLapTimeSessionBest = 45.6f;
            Assert.IsNotNull(SessionLapObserver.ClassBestSectorText(gs, 0, 15.1f, true));
            gs.SessionData.PlayerLapTimeSessionBest = 45.0f;
            Assert.IsNull(SessionLapObserver.ClassBestSectorText(gs, 0, 15.1f, true), "Rob hält die Bestzeit selbst");
        }
    }
}
