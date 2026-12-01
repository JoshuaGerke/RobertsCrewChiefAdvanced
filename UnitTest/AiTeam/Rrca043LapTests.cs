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
    /// Arbeitsmappe 0.43, A6 (AMS2 Jerez 30.11.): Die Box liegt kurz vor der Ziellinie. Um 19:12:44 meldete AMS2 im selben Takt
    /// „aus der Boxengasse“, „neue Runde“ und „Outlap vorbei“ (Runde blieb 0, Strecke 4421 m → 0 m). Mik sagte „Die erste gezeitete
    /// Runde beginnt“, Rob: „das ist meine Outlap“. Danach galt die Outlap mit 2:05,413 als erste gültige Zeit.
    /// </summary>
    [TestFixture, Category("AiTeam")]
    public class Rrca043LapTests
    {
        private static readonly DateTime T = new DateTime(2026, 11, 30, 18, 12, 0, DateTimeKind.Utc);
        private const float Length = 4428f;

        private static GameStateData Frame(double t, float distance, bool inPit, bool outLap, bool newLap, int completed = 0, SessionType type = SessionType.Practice)
        {
            var gs = new GameStateData(T.AddSeconds(t).Ticks) { SourceTelemetryUtc = T.AddSeconds(t) };
            var s = gs.SessionData;
            s.SessionId = 30; s.SessionType = type; s.SessionPhase = SessionPhase.Green;
            s.TrackDefinition = new TrackDefinition("Jerez", Length);
            s.SessionRunningTime = 100 + (float)t; s.CompletedLaps = completed; s.IsNewLap = newLap; s.CurrentLapIsValid = true;
            s.ClassPosition = 4; s.OverallPosition = 4;
            gs.carClass = new CarData.CarClass();
            gs.PitData.InPitlane = inPit; gs.PitData.OnOutLap = outLap;
            gs.PositionAndMotionData.DistanceRoundTrack = distance; gs.PositionAndMotionData.CarSpeed = inPit ? 20 : 40;
            return gs;
        }

        /// <summary>Box bei 4421 m, Ausfahrt und Linie im selben Takt, dann eine ganze Outlap mit 40 m/s bis zur nächsten Linie.</summary>
        private static IEnumerable<KeyValuePair<double, GameStateData>> PitExitAndOutlap()
        {
            yield return new KeyValuePair<double, GameStateData>(0, Frame(0, 4421, true, true, false));
            yield return new KeyValuePair<double, GameStateData>(.13, Frame(.13, 0, false, false, true));
            for (double t = .5; ; t += .5)
            {
                float d = (float)((t - .13) * 40);
                if (d >= Length)
                {
                    var line = Frame(t, d - Length, false, false, true, 1);
                    line.SessionData.LapTimePrevious = 125.413f; line.SessionData.PreviousLapWasValid = true;
                    yield return new KeyValuePair<double, GameStateData>(t, line);
                    yield break;
                }
                yield return new KeyValuePair<double, GameStateData>(t, Frame(t, d, false, false, false));
            }
        }

        [Test]
        public void Ams2_PitExitCrossing_NotTimedLap()
        {
            var observer = new SessionLapObserver();
            GameStateData previous = null;
            var calls = new List<KeyValuePair<double, string>>();
            foreach (var step in PitExitAndOutlap())
            {
                var now = T.AddSeconds(step.Key);
                observer.Observe(step.Value, null, now, false, previous);
                var call = observer.Take(step.Value, now, false);
                if (call != null) { calls.Add(new KeyValuePair<double, string>(step.Key, call.Topic)); call.MarkPlaybackStarted(now); call.MarkPlaybackFinished(now.AddSeconds(2), false); }
                previous = step.Value;
            }
            string seen = string.Join(", ", calls.Select(c => c.Key.ToString("0.0") + " " + c.Value));
            Assert.IsFalse(calls.Any(c => c.Key < 10 && c.Value.StartsWith("timed-lap", StringComparison.Ordinal)), "nicht an der Boxenausfahrt: " + seen);
            Assert.IsTrue(calls.Any(c => c.Key > 100 && c.Value.StartsWith("timed-lap", StringComparison.Ordinal)), "erst nach der ganzen Outlap: " + seen);
        }

        [Test]
        public void Ams2_LapFromPitExit_IsOutlap()
        {
            var memory = new AiRaceMemory();
            GameStateData previous = null;
            foreach (var step in PitExitAndOutlap())
            {
                memory.Update(previous, step.Value, T.AddSeconds(step.Key));
                previous = step.Value;
            }
            var lap = memory.GetLaps().LastOrDefault();
            Assert.IsNotNull(lap);
            Assert.AreEqual(1, lap.LapNumber);
            Assert.IsTrue(lap.InPitLap, "2:05,413 ist die Outlap, keine gültige Zeit");
        }

        [Test]
        public void NormalOutlap_StillAnnouncesFirstTimedLap()
        {
            // Gegenprobe: Box weit vor der Linie, Outlap bis zur Linie – wie bisher.
            var observer = new SessionLapObserver();
            var before = Frame(200, 4400, false, true, false);
            var after = Frame(200.6, 10, false, false, true, 1);
            observer.Observe(Frame(199, 4360, false, true, false), null, T.AddSeconds(199), false);
            observer.Observe(before, null, T.AddSeconds(200), false, Frame(199, 4360, false, true, false));
            observer.Observe(after, null, T.AddSeconds(200.6), false, before);
            var call = observer.Take(after, T.AddSeconds(200.6), false);
            Assert.IsNotNull(call);
            Assert.AreEqual("timed-lap-start", call.Topic);
        }
    }
}
