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
    /// 0.45 Paket 2 (Rob 02.12.), Entscheidung „Rennverlauf und Zwischenbilanz“. Synthetische Sequenzen (gekennzeichnet),
    /// Produktionspfad SessionLapObserver.Observe → Take mit kontrollierter Uhr.
    /// </summary>
    [TestFixture, Category("AiTeam")]
    public class Rrca045StoryTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 2, 20, 0, 0, DateTimeKind.Utc);

        [SetUp] public void Setup() { RadioLanguage.Current = RadioLanguage.German; }

        private static GameStateData Quali()
        {
            var s = new GameStateData(T.Ticks);
            s.carClass = new CarData.CarClass { carClassEnum = CarData.CarClassEnum.AUDI_TT_CUP };
            s.SessionData.SessionId = 4503; s.SessionData.SessionType = SessionType.Qualify; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.TrackDefinition = new TrackDefinition("Test", 0, 5000, new float[] { 0, 0 }, new float[] { 0, 0 });
            s.SessionData.ClassPosition = 1; s.SessionData.OverallPosition = 1; s.SessionData.CompletedLaps = 2;
            s.SessionData.CurrentLapIsValid = true; s.PositionAndMotionData.DistanceRoundTrack = 1000; s.PositionAndMotionData.CarSpeed = 40;
            return s;
        }

        /// <summary>Rob beginnt die zweite schnelle Runde; seine Bestzeit 1:48,1 steht, die anderen nach Vorgabe.</summary>
        private static ObservedRaceCall Target(float? otherTime)
        {
            var before = Quali(); before.PitData.OnOutLap = true; before.PositionAndMotionData.DistanceRoundTrack = 4990; before.SessionData.SessionRunningTime = 100;
            var after = Quali(); after.SessionData.IsNewLap = true; after.SessionData.CompletedLaps = 3; after.PositionAndMotionData.DistanceRoundTrack = 10; after.SessionData.SessionRunningTime = 100.1f;
            after.SessionData.PlayerLapTimeSessionBest = 108.1f; after.SessionData.PlayerClassSessionBestLapTime = 108.1f;
            // Synthetisch: Timo und Ana sind auf der Strecke; mit oder ohne gesetzte Zeit.
            after.OpponentData["a"] = new OpponentData { DriverRawName = "Timo", ClassPosition = 2, OverallPosition = 2, CarClass = after.carClass,
                CurrentBestLapTime = otherTime ?? -1, IsActive = true };
            after.OpponentData["b"] = new OpponentData { DriverRawName = "Ana", ClassPosition = 3, OverallPosition = 3, CarClass = after.carClass,
                CurrentBestLapTime = -1, IsActive = true };
            var observer = new SessionLapObserver();
            observer.Observe(before, null, T, false);
            observer.Observe(after, null, T.AddSeconds(.1), false, before);
            var calls = new List<ObservedRaceCall>();
            for (int i = 1; i <= 80; i++)
            {
                var at = T.AddSeconds(.1 * i);
                var c = observer.Take(after, at, false);
                if (c == null) continue;
                calls.Add(c); c.MarkPlaybackStarted(at); c.MarkPlaybackFinished(at.AddSeconds(1), false);
            }
            return calls.FirstOrDefault(c => c.Topic == "quali-target");
        }

        private static readonly string[] PoleWords = { "Pole", "P1", "ganz vorn", "Ganz vorn" };

        [Test]
        public void Only_robs_time_on_the_board_is_no_pole()
        {
            var target = Target(null);
            if (target != null)
                foreach (var w in PoleWords) StringAssert.DoesNotContain(w, target.Text, "Teilfeld: nur Robs Zeit steht, das ist keine Pole");
        }

        [Test]
        public void Pole_with_a_slower_rival_time_on_the_board_is_still_called()
        {
            // Gegenprobe: Timo hat 1:49,0 gesetzt, Rob 1:48,1 – Platz 1 ist belegt.
            var target = Target(109.0f);
            Assert.IsNotNull(target);
            StringAssert.Contains("1:48", target.Text);
        }

        // ---------- Überholen vs. Boxenfahrt ----------

        private static GameStateData Race()
        {
            var gs = new GameStateData(T.Ticks);
            gs.SessionData.SessionId = 4504; gs.SessionData.SessionType = SessionType.Race; gs.SessionData.SessionPhase = SessionPhase.Green;
            gs.SessionData.ClassPosition = 5; gs.SessionData.OverallPosition = 5; gs.SessionData.CompletedLaps = 4;
            gs.SessionData.TrackDefinition = new TrackDefinition("Algarve", 4635);
            gs.SessionData.PlayerLapTimeSessionBest = 110.5f;
            gs.carClass = new CarData.CarClass(); gs.PositionAndMotionData.CarSpeed = 45; gs.PositionAndMotionData.DistanceRoundTrack = 1000;
            return gs;
        }
        private static List<LapRecord> Laps() =>
            Enumerable.Range(1, 4).Select(i => new LapRecord { LapNumber = i, LapTime = 110, Valid = true, Position = 5, RecordedUtc = T }).ToList();

        /// <summary>Synthetisch: Rob P5, González P4 direkt vor ihm; danach tauschen beide den Platz, González 50 m hinter Rob.</summary>
        private static ObservedRaceCall PlaceChange(Action<GameStateData, OpponentData> atChange)
        {
            var gs = Race();
            var gonzalez = new OpponentData { DriverRawName = "Carlos González", CarNumber = "17", ClassPosition = 4, OverallPosition = 4, CarClass = gs.carClass,
                CurrentBestLapTime = 111, CompletedLaps = 4, Speed = 40, DistanceRoundTrack = 1050, IsActive = true };
            gs.OpponentData["gonzalez"] = gonzalez;
            var watch = new DriverJudgementWatch(1);
            watch.Observe(gs, Laps(), false, "Rob", true, T);
            gs.SessionData.ClassPosition = 4; gonzalez.ClassPosition = 5; gonzalez.DistanceRoundTrack = 950;
            atChange(gs, gonzalez);
            watch.Observe(gs, Laps(), false, "Rob", true, T.AddSeconds(.5));
            watch.Observe(gs, Laps(), false, "Rob", true, T.AddSeconds(16));
            return watch.Take(gs, T.AddSeconds(16), false, true);
        }

        private static bool IsOvertakePraise(ObservedRaceCall c) => c != null && c.Topic.StartsWith("judge-overtake", StringComparison.Ordinal) || c?.Topic == "judge-retake";

        [Test]
        public void Clean_pass_on_track_is_an_overtake()
        {
            var call = PlaceChange((gs, rival) => { });
            Assert.IsNotNull(call); Assert.AreEqual("judge-overtake", call.Topic);
        }

        [Test]
        public void Place_from_the_rivals_pit_stop_is_no_overtake()
        {
            var call = PlaceChange((gs, rival) => { rival.InPits = true; });
            Assert.IsFalse(IsOvertakePraise(call), "González in der Box: kein Überholmanöver");
        }

        [Test]
        public void Place_gained_while_rob_is_in_the_pit_lane_is_no_overtake()
        {
            // Rob kommt aus der Box vor González auf die Strecke: Platzgewinn durch den Stopp, kein Überholmanöver.
            var call = PlaceChange((gs, rival) => { gs.PitData.InPitlane = true; gs.PitData.OnOutLap = true; });
            Assert.IsFalse(IsOvertakePraise(call), "Platz durch eigene Boxenfahrt ist kein Überholmanöver: " + call?.Text);
        }

        [Test]
        public void In_lap_after_the_flag_gives_no_gap_call()
        {
            // Trendmeldung aus der letzten grünen Runde; Rob fährt nach der Zielflagge die Auslaufrunde.
            var mind = new RaceMind(); var watch = new GapTrendWatch();
            GameStateData last = null; DateTime at = T; float[] gaps = { 3.2f, 2.8f, 2.4f, 2.0f };
            for (int i = 0; i < gaps.Length; i++)
            {
                at = T.AddSeconds(130 * (i + 1));
                var gs = Rrca045GapTrendTests.Lap(2 + i, at, true, gaps[i]);
                var ctx = new RaceDataContext { GameState = gs, NowUtc = at, LastTelemetryUtc = at, SendDriverNames = true };
                mind.Observe(gs, at, false, null, new RaceGapMeasurement(gaps[i], RaceGapKind.SimulatorTiming, at), null, () => ctx);
                watch.Observe(gs, mind, () => ctx, at);
                last = gs;
            }
            var call = watch.Take(last, at, false, true);
            Assert.IsNotNull(call, "Gegenprobe: im Rennen kommt die Meldung");
            var inLap = Rrca045GapTrendTests.Lap(5, at.AddSeconds(2), true, 1.98f);
            inLap.SessionData.SessionPhase = SessionPhase.Checkered;
            Assert.IsFalse(call.IsValid(inLap, at.AddSeconds(2)), "Auslaufrunde: kein Abstand im Ziel aus der Rennmessung");
        }
    }
}
