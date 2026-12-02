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
    /// 0.45 Paket 2 (Rob 02.12.), Entscheidung „Gefahr und Verkehr“. Synthetische Sequenzen (gekennzeichnet) über den
    /// Produktionspfad TrackAwareness.Observe → RaceTrafficWatch.Observe/Take mit kontrollierter Uhr (10 Hz, Rob 50 m/s).
    /// Weitere Wächter derselben Entscheidung liegen in LiveRaceReliabilityTests (stehend/kriechend, normales Bremsen,
    /// zu früh, Box, Neuprüfung vor der Ausgabe, Identitätswechsel) und PitTrafficBehaviorTests.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca045HazardDecisionTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 2, 19, 30, 0, DateTimeKind.Utc);
        private const double L = 5000;

        [SetUp] public void Setup() { RadioLanguage.Current = RadioLanguage.German; NativeTrafficBridge.Enabled = false; NativeTrafficBridge.Clear(); RaceTrafficWatch.ClearHazard(); }
        [TearDown] public void Cleanup() { NativeTrafficBridge.Enabled = false; NativeTrafficBridge.Clear(); RaceTrafficWatch.ClearHazard(); }

        private sealed class Rival { public OpponentData Car; public double Gap, Speed; public float[] World; }

        private static GameStateData State()
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 4502; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = 5; s.SessionData.NumCarsOverall = s.SessionData.NumCarsInPlayerClass = 10;
            s.SessionData.LapsDeltaFront = s.SessionData.LapsDeltaBehind = 0;
            s.SessionData.TrackDefinition = new TrackDefinition("Test", 0, (float)L, new float[] { 0, 0 }, new float[] { 0, 0 });
            s.carClass = new CarData.CarClass { carClassEnum = CarData.CarClassEnum.AUDI_TT_CUP };
            s.FuelData.FuelUseActive = true; s.FuelData.FuelLeft = 50; s.EngineData.EngineWaterTemp = 90;
            return s;
        }

        private static Rival Add(GameStateData s, string key, string name, string number, double gap, double speed, bool otherClass = false, int classPosition = 4)
        {
            var c = new OpponentData { DriverRawName = name, CarNumber = number, ClassPosition = classPosition, OverallPosition = classPosition,
                CarClass = otherClass ? new CarData.CarClass { carClassEnum = CarData.CarClassEnum.GT3 } : s.carClass };
            s.OpponentData[key] = c;
            return new Rival { Car = c, Gap = gap, Speed = speed };
        }

        private static float[] World(double distance)
        { double a = distance / L * 2 * Math.PI; return new[] { (float)(Math.Cos(a) * 795.77), 0f, (float)(Math.Sin(a) * 795.77) }; }

        private static void Move(GameStateData s, IEnumerable<Rival> rivals, double time)
        {
            s.Now = T.AddSeconds(time); s.SessionData.SessionRunningTime = 100 + (float)time;
            double own = 1000 + 50 * time;
            s.SessionData.CompletedLaps = 3 + (int)Math.Floor(own / L);
            s.PositionAndMotionData.DistanceRoundTrack = (float)(own % L); s.PositionAndMotionData.CarSpeed = 50;
            s.PositionAndMotionData.WorldPosition = World(own);
            foreach (var r in rivals)
            {
                double other = 1000 + r.Gap + r.Speed * time;
                r.Car.CompletedLaps = 3 + (int)Math.Floor(other / L); r.Car.DistanceRoundTrack = (float)(((other % L) + L) % L);
                r.Car.Speed = (float)r.Speed; r.Car.WorldPosition = r.World ?? World(other);
            }
        }

        /// <summary>Fährt die Sequenz; jede genommene Meldung gilt als gesendet (Audiostart sofort).</summary>
        private static List<ObservedRaceCall> Drive(GameStateData s, Rival[] rivals, double seconds)
        {
            var tracks = new TrackAwareness(); var watch = new RaceTrafficWatch(); var calls = new List<ObservedRaceCall>();
            for (int i = 0; i <= (int)(seconds * 10); i++)
            {
                var at = T.AddSeconds(i * .1);
                Move(s, rivals, i * .1); tracks.Observe(s, at); watch.Observe(tracks, s, at);
                var call = watch.Take(s, at, false, true);
                if (call != null) { calls.Add(call); call.MarkPlaybackStarted(at); }
            }
            return calls;
        }

        [Test]
        public void Stopped_car_ahead_without_a_name_is_warned_without_inventing_one()
        {
            var s = State();
            var anon = Add(s, "anon", "", null, 300, 0);
            var calls = Drive(s, new[] { anon }, 4);
            var hazard = calls.FirstOrDefault(c => c.Topic == "race-hazard-ahead");
            Assert.IsNotNull(hazard, "stehendes Auto voraus, auch ohne Namen");
            Assert.IsNull(hazard.OpponentNameClip, "kein erfundener Name");
            CollectionAssert.Contains(RaceTrafficWatch.StoppedPhrases, hazard.Text, "bestehende Vorlage für „steht“");
        }

        [Test]
        public void Stopped_car_already_passed_is_no_hazard_ahead()
        {
            var s = State();
            var passed = Add(s, "passed", "Carlos González", "17", -60, 0, classPosition: 6);
            var calls = Drive(s, new[] { passed }, 4);
            Assert.IsFalse(calls.Any(c => c.Topic == "race-hazard-ahead"), "schon vorbei: keine Warnung nach vorn");
        }

        [Test]
        public void Stopped_car_on_a_parallel_section_is_no_hazard()
        {
            // Der Wagen steht räumlich 20 m neben Robs Linie, laut Streckenverlauf aber 2,4 km voraus (Parallelabschnitt).
            var s = State();
            var parallel = Add(s, "parallel", "Jonas Keller", "31", 2400, 0);
            var tracks = new TrackAwareness(); var watch = new RaceTrafficWatch(); var calls = new List<ObservedRaceCall>();
            for (int i = 0; i <= 40; i++)
            {
                var at = T.AddSeconds(i * .1);
                Move(s, new[] { parallel }, i * .1);
                var own = s.PositionAndMotionData.WorldPosition;
                parallel.Car.WorldPosition = new[] { own[0] + 20f, 0f, own[2] };
                tracks.Observe(s, at); watch.Observe(tracks, s, at);
                var call = watch.Take(s, at, false, true);
                if (call != null) { calls.Add(call); call.MarkPlaybackStarted(at); }
            }
            Assert.IsFalse(calls.Any(c => c.Topic == "race-hazard-ahead"), "anderer Streckenabschnitt: kein Alarm");
        }

        [Test]
        public void Two_independent_hazards_do_not_suppress_each_other()
        {
            // González steht 300 m voraus, Keller 700 m voraus (zwei getrennte Stellen). Beide kommen, nacheinander, je einmal.
            var s = State();
            var a = Add(s, "gonzalez", "Carlos González", "17", 300, 0);
            var b = Add(s, "keller", "Jonas Keller", "31", 700, 0, classPosition: 3);
            var calls = Drive(s, new[] { a, b }, 13).Where(c => c.Topic == "race-hazard-ahead").ToList();
            Assert.AreEqual(2, calls.Count, string.Join(" | ", calls.Select(c => c.Evidence)));
            StringAssert.Contains("opponent=gonzalez", calls[0].Evidence);
            StringAssert.Contains("opponent=keller", calls[1].Evidence);
            Assert.AreNotEqual(AiTeamService.RepeatKey(calls[0], out _), AiTeamService.RepeatKey(calls[1], out _),
                "zweite Gefahr wird nicht als Wiederholung der ersten verworfen");
        }

        [Test]
        public void Same_stopped_car_is_not_called_twice_in_a_row()
        {
            // Gegenprobe zur vorigen Prüfung: ein Auto, eine Meldung.
            var s = State();
            var a = Add(s, "gonzalez", "Carlos González", "17", 300, 0);
            var calls = Drive(s, new[] { a }, 6).Where(c => c.Topic == "race-hazard-ahead").ToList();
            Assert.AreEqual(1, calls.Count);
        }

        [Test]
        public void Other_class_traffic_ahead_is_traffic_not_a_position_fight()
        {
            // Langsamerer GT3 einer anderen Klasse voraus: Verkehrsmeldung, keine Gefahr, kein Zweikampf-Rang.
            var s = State();
            var gt3 = Add(s, "gt3", "Lena Vogt", "8", 250, 42, otherClass: true, classPosition: 2);
            var calls = Drive(s, new[] { gt3 }, 6);
            Assert.IsFalse(calls.Any(c => c.Topic == "race-hazard-ahead"), "fährt normal: keine Gefahr");
            foreach (var c in calls)
                Assert.AreNotEqual(RadioTier.Fight, RadioArbiter.Tier(c.Topic, c.Priority), c.Topic + " ist kein Positionskampf");
        }
    }
}
