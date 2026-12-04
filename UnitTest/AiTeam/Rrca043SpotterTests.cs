using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Arbeitsmappe 0.43, A4 (Imola 30.11., 19:38:59 „Spotter aus“): Danach kamen noch elf Verkehrswarnungen. „Spotter aus“ schaltet nur
    /// gewöhnlichen Verkehr ab (schneller Wagen von hinten, Auflaufen, andere Klasse); ein stehender Wagen voraus wird weiter gemeldet.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca043SpotterTests
    {
        private static readonly DateTime T = new DateTime(2026, 11, 30, 18, 40, 0, DateTimeKind.Utc);

        private static GameStateData State(SessionType type = SessionType.Practice)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 43; s.SessionData.SessionType = type; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.TrackDefinition = new TrackDefinition("Synthetic", 0, 5000, new float[] { 0, 0 }, new float[] { 0, 0 });
            s.SessionData.SessionRunningTime = 100; s.PositionAndMotionData.CarSpeed = 50; s.PositionAndMotionData.DistanceRoundTrack = 1000;
            s.carClass = new CarData.CarClass { carClassEnum = CarData.CarClassEnum.AUDI_TT_CUP }; return s;
        }

        private static OpponentData Car(GameStateData s)
        {
            var car = new OpponentData { DriverRawName = "Test Driver", CarClass = s.carClass, CompletedLaps = 2 };
            car.OpponentLapData.Add(new LapData()); s.OpponentData["rival"] = car; return car;
        }

        private static void Move(GameStateData s, OpponentData car, double seconds, float gap, float rivalSpeed)
        {
            s.Now = T.AddSeconds(seconds); s.SessionData.SessionRunningTime = 100 + (float)seconds;
            s.PositionAndMotionData.CarSpeed = 50;
            s.PositionAndMotionData.DistanceRoundTrack = (1000 + (float)seconds * 50) % 5000;
            s.PositionAndMotionData.WorldPosition = new[] { s.PositionAndMotionData.DistanceRoundTrack, 0f, 0f };
            car.DistanceRoundTrack = (1000 + gap + (float)seconds * rivalSpeed) % 5000; car.Speed = rivalSpeed;
            car.WorldPosition = new[] { car.DistanceRoundTrack, 0f, 0f };
        }

        private static ObservedRaceCall Drive(GameStateData s, OpponentData car, float gap, float speed, Func<bool> spotter,
            out TrackAwareness tracks, out TrackSituationWatch watch)
        {
            tracks = new TrackAwareness(); watch = new TrackSituationWatch { OrdinaryTrafficOn = spotter }; ObservedRaceCall found = null;
            for (int i = 0; i <= 20; i++)
            {
                double t = i / 10d; Move(s, car, t, gap, speed); tracks.Observe(s, T.AddSeconds(t));
                found = watch.Evaluate(tracks, s, T.AddSeconds(t)) ?? found;
            }
            return found;
        }

        [Test]
        public void SpotterOff_OrdinaryTraffic_Suppressed()
        {
            var s = State(); TrackAwareness tracks; TrackSituationWatch watch;
            // 0.46 (Rob 04.12.): nichts mehr von hinten; gewöhnlicher Verkehr ist das Auflaufen im Training (bis 200 m voraus).
            Assert.IsNotNull(Drive(s, Car(s), 120, 35, () => true, out tracks, out watch), "Spotter an: Auflaufen im Training");
            s = State();
            Assert.IsNull(Drive(s, Car(s), 120, 35, () => false, out tracks, out watch), "Spotter aus: kein gewöhnlicher Verkehr");
        }

        [Test]
        public void SpotterOff_ConfirmedStop_StillSpoken()
        {
            var s = State(); TrackAwareness tracks; TrackSituationWatch watch;
            var call = Drive(s, Car(s), 280, 0, () => false, out tracks, out watch);
            Assert.IsNotNull(call, "ein stehender Wagen voraus ist eine Gefahr und kommt auch bei „Spotter aus“");
            Assert.AreEqual("traffic-catching", call.Topic);
        }

        [Test]
        public void SpotterOff_QueuedTraffic_Dropped()
        {
            bool on = true;
            var s = State(); TrackAwareness tracks; TrackSituationWatch watch;
            var call = Drive(s, Car(s), 120, 35, () => on, out tracks, out watch);
            Assert.IsNotNull(call);
            var at = s.Now;
            Assert.IsTrue(call.IsValid(s, at), "vor dem Umschalten gültig");
            on = false;
            Assert.IsFalse(call.IsValid(s, at), "nach „Spotter aus“ verfällt die eingeplante Verkehrsmeldung");
        }

        // A1 Schritt 8 (Imola 30.11., 19:44:26 „Gelb, Gelb! … Das ist Purity“): Gelb nennt nur einen Wagen, der selbst eine Gefahr ist.
        private static GameStateData Race()
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 77; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.TrackDefinition = new TrackDefinition("Imola", 4900);
            s.PositionAndMotionData.DistanceRoundTrack = 1000;
            return s;
        }

        [Test]
        public void Yellow_NoCulprit_NoName()
        {
            var gs = Race();
            var purity = new OpponentData { DriverRawName = "Purity", ClassPosition = 2, CompletedLaps = 2, IsActive = true, DistanceRoundTrack = 1082, Speed = 44 };
            gs.OpponentData["purity"] = purity;
            Assert.IsNull(FlagWatch.IncidentDriver(gs), "normal bremsend, 44 m/s: kein Schuldiger");
            purity.Speed = 18;
            Assert.IsNull(FlagWatch.IncidentDriver(gs), "18 m/s in der Kurve ist noch kein Unfall");
            purity.Speed = 3;
            Assert.AreEqual("Purity", FlagWatch.IncidentDriver(gs), "kriecht: das ist der Betroffene");
            purity.Speed = 30; purity.stoppedInLandmark = "Tosa";
            Assert.AreEqual("Purity", FlagWatch.IncidentDriver(gs), "Crew Chiefs Stillstand im Abschnitt");
        }

        [Test]
        public void OwnOffTrack_Yellow_NotBlamedOnOthers()
        {
            var gs = Race();
            try
            {
                FlagWatch.ResetOwnSurface();
                RaceTrafficWatch.NoteHazard("minmos", 77, T);
                Assert.AreEqual("minmos", FlagWatch.IncidentName(gs, T.AddSeconds(2)));
                gs.PenaltiesData.IsOffRacingSurface = true;
                FlagWatch.NoteOwnSurface(gs, T.AddSeconds(3));
                Assert.IsNull(FlagWatch.IncidentName(gs, T.AddSeconds(5)), "Rob war selbst neben der Strecke: Gelb ist vermutlich seins");
                Assert.IsTrue(FlagWatch.OwnExcursionRecent(T.AddSeconds(12)));
                Assert.IsFalse(FlagWatch.OwnExcursionRecent(T.AddSeconds(14)), "nach 10 s gilt das nicht mehr");
            }
            finally { FlagWatch.ResetOwnSurface(); }
        }
    }
}
