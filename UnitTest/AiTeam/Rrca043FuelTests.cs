using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Hazards;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Arbeitsmappe 0.43, A2: Zu Rennbeginn gibt es noch keine Rennrunde. Der feste Rechner nimmt dann Robs Bestzeit von heute
    /// (gleiche Strecke, gleiches Auto) als gekennzeichnete Schätzung und prüft, ob die Menge in den Tank passt.
    /// LMU Algarve 25.11. (15 min, Quali 1:46,861, 2,84 l) und iRacing Watkins Glen 28.11. (25 min, 2:08,518, 1,17 l).
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca043FuelTests
    {
        private static readonly DateTime T = new DateTime(2026, 11, 25, 22, 0, 0, DateTimeKind.Utc);

        private static GameStateData State(SessionType type, string track, string car, int session)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = session; s.SessionData.SessionType = type; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.TrackDefinition = new TrackDefinition(track, 4600);
            s.carName = car;
            s.FuelData.FuelUseActive = true; s.FuelData.FuelLeft = 85f;
            return s;
        }

        private static GameStateData QualiThenRace(string track, string car, float qualiLap, float perLap)
        {
            var quali = State(SessionType.Qualify, track, car, 1);
            SessionLapObserver.RememberTodayBest(quali, new LapRecord { LapNumber = 3, LapTime = qualiLap, Valid = true });
            FuelCarry.Remember(quali, perLap, 4);
            return State(SessionType.Race, track, car, 2);
        }

        [SetUp]
        public void Clean() { SessionLapObserver.ResetTodayBest(); FuelCarry.Reset(); }

        [TearDown]
        public void Done() { SessionLapObserver.ResetTodayBest(); FuelCarry.Reset(); }

        [Test]
        public void Lmu_RaceStart_UsesQualiLap()
        {
            var race = QualiThenRace("Algarve", "Porsche 963", 106.861f, 2.84f);
            string q = "Wie viel Liter brauche ich für 15 Minuten Rennen?";
            Assert.IsTrue(RaceFuelPlan.AsksFuelForDistance(q));
            string answer = RaceFuelPlan.Answer(q, race, new AiRaceMemory());
            Assert.IsNotNull(answer, "zu Rennbeginn antwortet der feste Rechner, nicht das Sprachmodell");
            StringAssert.Contains("10 Runden", answer, "900 / 106,861 = 8,4 → 9 plus eine nach Ablauf");
            StringAssert.Contains("1:46,861", answer);
            StringAssert.Contains("Bestzeit von heute", answer, "Herkunft der Zeit wird genannt");
            StringAssert.Contains("28 Liter", answer);
            StringAssert.Contains("32 Liter", answer, "mit einer Runde Reserve");
        }

        [Test]
        public void IRacing_RaceStart_UsesQualiLap()
        {
            var race = QualiThenRace("Watkins Glen", "Mazda MX-5", 128.51849f, 1.17f);
            string answer = RaceFuelPlan.Answer("Wie viel Sprit soll ich mitnehmen? Das Rennen geht 25 Minuten.", race, new AiRaceMemory());
            Assert.IsNotNull(answer);
            StringAssert.Contains("2:08,518", answer, "nie 1:28,518");
            StringAssert.Contains("13 Runden", answer);
            StringAssert.Contains("17 Liter", answer);
        }

        [Test]
        public void CurrentRaceLap_Wins_StartLap_Ignored()
        {
            var race = QualiThenRace("Algarve", "Porsche 963", 106.86f, 2.84f);
            race.SessionData.PlayerLapTimeSessionBest = 115f; race.SessionData.CompletedLaps = 1;
            Assert.AreEqual(106.86f, RaceFuelPlan.LapTimeBasis(null, race, out var basis), .001f, "die Startrunde zählt nicht");
            Assert.AreEqual(TimeBasis.PreviousSessionSameCombination, basis);
            race.SessionData.PlayerLapTimeSessionBest = 107.06f; race.SessionData.CompletedLaps = 3;
            Assert.AreEqual(107.06f, RaceFuelPlan.LapTimeBasis(null, race, out basis), .001f);
            Assert.AreEqual(TimeBasis.CurrentRace, basis);
        }

        [Test]
        public void OtherCarOrTrack_NotUsed()
        {
            QualiThenRace("Algarve", "Porsche 963", 106.86f, 2.84f);
            var otherCar = State(SessionType.Race, "Algarve", "Ferrari 499P", 2);
            Assert.AreEqual(-1f, RaceFuelPlan.LapTimeBasis(null, otherCar, out var basis));
            Assert.AreEqual(TimeBasis.Unknown, basis);
            var otherTrack = State(SessionType.Race, "Sebring", "Porsche 963", 2);
            Assert.AreEqual(-1f, RaceFuelPlan.LapTimeBasis(null, otherTrack, out basis));
        }

        [Test]
        public void Tank_Unknown_TooSmall_Fits()
        {
            var gs = State(SessionType.Race, "Laguna Seca", "BMW M4 GT3", 3);
            gs.FuelData.FuelCapacity = 0;
            StringAssert.Contains("Tankgröße", RaceFuelPlan.TankText(90, gs), "RaceRoom meldet die Tankgröße nicht");
            gs.FuelData.FuelCapacity = 75;
            StringAssert.Contains("passt nicht", RaceFuelPlan.TankText(90, gs));
            StringAssert.Contains("Stopp", RaceFuelPlan.TankText(90, gs));
            gs.FuelData.FuelCapacity = 100;
            Assert.AreEqual("", RaceFuelPlan.TankText(90, gs));
        }
    }
}
