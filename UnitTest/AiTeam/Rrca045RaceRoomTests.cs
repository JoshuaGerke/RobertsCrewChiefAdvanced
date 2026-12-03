using System;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.45 Paket 4: Befunde aus RaceRoom Road America 02.12.2026 (Hotlap und Rennen, Build 0.44).
    /// Bericht: analysen/bericht-0.44-raceroom-2026-12-02.md
    /// </summary>
    [TestFixture, Category("AiTeam")]
    public class Rrca045RaceRoomTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 2, 20, 11, 17, DateTimeKind.Utc);

        private static GameStateData Hotlap(int completedLaps, float runningTime, bool newLap = false, float lapTimePrevious = -1, bool previousValid = false)
        {
            var s = new GameStateData(1);
            s.SessionData.SessionId = -1; s.SessionData.SessionType = SessionType.HotLap; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.CompletedLaps = completedLaps; s.SessionData.SessionRunningTime = runningTime;
            s.SessionData.IsNewLap = newLap; s.SessionData.LapTimePrevious = lapTimePrevious; s.SessionData.PreviousLapWasValid = previousValid;
            s.SessionData.CurrentLapIsValid = true;
            s.SessionData.ClassPosition = s.SessionData.OverallPosition = 1;
            s.SessionData.TrackDefinition = new TrackDefinition("Road America", 6515f);
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = 57;
            return s;
        }

        // ---------- Fix 2: Neustart der Hotlap ----------

        [Test]
        public void Road_america_hotlap_restart_records_the_first_valid_lap_after_the_counter_falls_back()
        {
            // 02.12. 21:21 Ortszeit: Neustart setzte den Rundenzähler 2 → 0 (Uhr 395,8 → 396,5 s, gleiche Session).
            // 21:23:45 die einzige gültige Runde, 2:14,490 – kein lap.analysis, keine Ansage.
            var memory = new AiRaceMemory();
            var observer = new SessionLapObserver();
            GameStateData prev = Hotlap(0, 160);
            memory.Update(null, prev, T); observer.Observe(prev, null, T, true);
            DateTime now = T;
            Func<GameStateData, LapRecord> tick = gs =>
            {
                now = now.AddSeconds(1);
                bool done = memory.Update(prev, gs, now);
                var lap = done ? memory.GetLaps(1).LastOrDefault() : null;
                observer.Observe(gs, lap, now, true, prev);
                prev = gs;
                return lap;
            };
            Assert.IsNotNull(tick(Hotlap(1, 163, true, -1, false)), "Runde 1 gestrichen, aber erfasst");
            tick(Hotlap(1, 164));
            Assert.IsNotNull(tick(Hotlap(2, 300, true, -1, false)), "Runde 2 gestrichen, aber erfasst");
            tick(Hotlap(2, 301));
            tick(Hotlap(0, 396.5f));            // Neustart
            tick(Hotlap(0, 397.5f));
            var valid = tick(Hotlap(1, 530.6f, true, 134.490f, true));
            Assert.IsNotNull(valid, "die Runde nach dem Neustart wird erfasst");
            Assert.AreEqual(134.490f, valid.LapTime, .001f);
            Assert.IsTrue(valid.Valid);
            var call = observer.Take(prev, now, false);
            Assert.IsNotNull(call, "die erste gültige Runde wird angesagt");
            Assert.AreEqual("own-lap", call.Topic);
            Assert.AreEqual("first_valid_lap", call.Evidence);
            StringAssert.Contains(LocalAnswers.LapTime(134.490f), call.Text);
        }

        [Test]
        public void A_falling_lap_counter_in_the_race_is_not_a_restart()
        {
            var a = Hotlap(1, 100); var b = Hotlap(0, 101);
            Assert.IsTrue(AiRaceMemory.LapCounterRestarted(a, b));
            a.SessionData.SessionType = b.SessionData.SessionType = SessionType.Race;
            Assert.IsFalse(AiRaceMemory.LapCounterRestarted(a, b), "Gridwalk 1 → 0 im Rennen bleibt wie bisher");
            b.SessionData.SessionType = SessionType.HotLap; a.SessionData.SessionType = SessionType.HotLap; b.SessionData.SessionId = 5;
            Assert.IsFalse(AiRaceMemory.LapCounterRestarted(a, b), "andere Session ist kein Neustart");
        }
    }
}
