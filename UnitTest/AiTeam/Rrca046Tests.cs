using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>0.46: Befunde aus der Testfahrt AMS2 Buenos Aires (04.12.) und Robs Entscheidungen vom selben Abend.</summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca046Tests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 4, 18, 30, 30, DateTimeKind.Utc);
        private static readonly string[] Names = { "Visión", "iananderson24", "Mossticles" };

        [Test]
        public void Routine_gap_report_drops_the_sentence_that_repeats_a_gap_said_seven_seconds_ago()
        {
            var echo = new GapEcho();
            echo.Note("Rob, Visión kommt näher – 0,5 Sekunden Polster bleiben. Jetzt wachsam bleiben!", Names, T);
            string report = "Visión liegt 0,5 Sekunden hinter dir. iananderson24 liegt 0,3 Sekunden vor dir.";
            Assert.AreEqual("iananderson24 liegt 0,3 Sekunden vor dir.", echo.WithoutEcho(report, Names, T.AddSeconds(7)));
            Assert.AreEqual("", echo.WithoutEcho("Visión liegt 0,5 Sekunden hinter dir.", Names, T.AddSeconds(7)), "nichts Neues: Bericht entfällt");
            Assert.AreEqual(report, echo.WithoutEcho(report, Names, T.AddSeconds(25)), "nach 20 s ist es wieder ein Bericht");
            Assert.AreEqual("Visión liegt 0,8 Sekunden hinter dir.", echo.WithoutEcho("Visión liegt 0,8 Sekunden hinter dir.", Names, T.AddSeconds(7)),
                "neuer Abstand ist neu");
        }

        private static GameStateData Quali()
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 46; s.SessionData.SessionType = SessionType.Qualify; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.TrackDefinition = new TrackDefinition("Synthetic", 0, 5000, new float[] { 0, 0 }, new float[] { 0, 0 });
            s.SessionData.SessionRunningTime = 100; s.PositionAndMotionData.CarSpeed = 50; s.PositionAndMotionData.DistanceRoundTrack = 1000;
            s.carClass = new CarData.CarClass { carClassEnum = CarData.CarClassEnum.AUDI_TT_CUP }; return s;
        }

        [Test]
        public void Stopped_car_ahead_in_qualifying_gets_hazard_priority_instead_of_waiting_behind_data()
        {
            var s = Quali();
            var car = new OpponentData { DriverRawName = "jugfery", CarClass = s.carClass, CompletedLaps = 2 };
            car.OpponentLapData.Add(new LapData()); s.OpponentData["rival"] = car;
            var tracks = new TrackAwareness(); var watch = new TrackSituationWatch(); ObservedRaceCall call = null;
            for (int i = 0; i <= 60 && call == null; i++)
            {
                double t = i / 10d; s.Now = T.AddSeconds(t); s.SessionData.SessionRunningTime = 100 + (float)t;
                s.PositionAndMotionData.DistanceRoundTrack = 1000 + (float)t * 50; s.PositionAndMotionData.WorldPosition = new[] { s.PositionAndMotionData.DistanceRoundTrack, 0f, 0f };
                car.DistanceRoundTrack = 1300; car.Speed = 0; car.WorldPosition = new[] { 1300f, 0f, 0f };
                tracks.Observe(s, s.Now); call = watch.Evaluate(tracks, s, s.Now);
            }
            Assert.IsNotNull(call);
            Assert.AreEqual("traffic-catching", call.Topic);
            Assert.GreaterOrEqual(call.Priority, 7, "Gefahr vor Mik/Bens Daten (vorher 4)");
        }

        [Test]
        public void Fastest_lap_calls_only_for_a_new_holder_or_three_tenths_since_the_last_call()
        {
            // Buenos Aires 04.12., Rennen: SuPNiBa 1:39,640, 1:33,850, 1:33,717, 1:33,615 – alle vier angesagt.
            var gate = new NativeFieldEvents.RivalBestGate();
            string why;
            Assert.IsTrue(gate.Worth(2, "race-class-best", "SuPNiBa", 99.640, out why));
            Assert.IsTrue(gate.Worth(2, "race-class-best", "SuPNiBa", 93.850, out why));
            Assert.IsFalse(gate.Worth(2, "race-class-best", "SuPNiBa", 93.717, out why));
            Assert.AreEqual("same_holder_gain_below_0.3s", why);
            Assert.IsFalse(gate.Worth(2, "race-class-best", "SuPNiBa", 93.615, out why));
            Assert.IsTrue(gate.Worth(2, "race-class-best", "SuPNiBa", 93.500, out why), "0,35 s seit der letzten Ansage");
            // Quali: monstrinho 1:35,671, 1:35,017, 1:34,979, dann SuPNiBa 1:34,501.
            Assert.IsTrue(gate.Worth(1, "rival-best", "monstrinho", 95.671, out why));
            Assert.IsTrue(gate.Worth(1, "rival-best", "monstrinho", 95.017, out why));
            Assert.IsFalse(gate.Worth(1, "rival-best", "monstrinho", 94.979, out why));
            Assert.IsTrue(gate.Worth(1, "rival-best", "SuPNiBa", 94.501, out why), "neuer Halter immer");
        }

        [Test]
        public void Gap_echo_works_in_english_and_spanish_and_ignores_sentences_with_two_gaps()
        {
            var echo = new GapEcho();
            echo.Note("Mossticles is closing, 1.2 seconds.", Names, T);
            Assert.AreEqual("", echo.WithoutEcho("Mossticles is 1.2 seconds behind.", Names, T.AddSeconds(5)));
            echo.Note("Visión a 0,4 segundos.", Names, T);
            Assert.AreEqual("", echo.WithoutEcho("Visión está a 0,4 segundos detrás.", Names, T.AddSeconds(5)));
            string two = "Visión 0,4 Sekunden hinter dir, Mossticles 1,2 Sekunden dahinter.";
            Assert.AreEqual(two, echo.WithoutEcho(two, Names, T.AddSeconds(5)), "zwei Abstände in einem Satz bleiben stehen");
        }
    }
}
