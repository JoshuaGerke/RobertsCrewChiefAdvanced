using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Wiedergabe echter Rennen: Platz, Phase und Runde kommen aus Robs Aufzeichnungen, dazu die Zeiten, in denen der Funk wirklich belegt war.
    /// Der echte Code (Platzbeobachter, Startphase, Funkregie, Gedächtnis) läuft mit der aufgezeichneten Uhr. Gemessen wird nur, was Rob hört:
    /// jeder Platz, der mindestens 8 s hielt und den er noch nicht kannte. Die Rennen liegen nur auf Robs PC (ohne Fahrernamen).
    /// </summary>
    [TestFixture, Category("AiTeam"), Category("Wiedergabe"), NonParallelizable]
    public class RaceRecordingReplayTests
    {
        internal static string Folder => Environment.GetEnvironmentVariable("RRCA_RENNEN") ?? @"C:\Users\gerke\Documents\RRCA\Rennpruefung\rennen";
        private const double RenderSeconds = .8, CharsPerSecond = 15, KnownAfter = 8, QueueWaitSeconds = 3;

        private struct Frame { public double T, Speed, Distance, Remaining, GapFront, GapBehind; public string Phase; public int Lap, Place; public bool Pit, LapValid, Out; }
        private struct Clip { public double From, To; public string Kind; }
        internal sealed class Score { public int Fast, Within15, Late, Never, Calls; public double Minutes; public readonly List<string> Missed = new List<string>(); public int Total => Fast + Within15 + Late + Never; }

        private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

        private static void Load(string file, out List<Frame> frames, out List<Clip> clips, out float length)
        {
            frames = new List<Frame>(); clips = new List<Clip>(); bool radio = false; length = 0;
            foreach (var line in File.ReadLines(file))
            {
                if (line.StartsWith("[", StringComparison.Ordinal)) { radio = line == "[funk]"; continue; }
                var p = line.Split(';');
                if (radio) { clips.Add(new Clip { From = D(p[0]), To = D(p[1]), Kind = p[2] }); continue; }
                var f = new Frame { T = D(p[0]), Phase = p[1], Lap = int.Parse(p[2]), Place = int.Parse(p[3]), Pit = p[4] == "1", Speed = D(p[5]), Distance = D(p[6]),
                    LapValid = p[7] == "1", Out = p[8] == "1", Remaining = D(p[9]), GapFront = D(p[10]), GapBehind = D(p[11]) };
                frames.Add(f); length = Math.Max(length, (float)f.Distance);
            }
        }

        private static GameStateData State(Frame f, float length, DateTime now)
        {
            var gs = new GameStateData(now.Ticks); var s = gs.SessionData;
            s.SessionId = 1; s.SessionType = SessionType.Race; Enum.TryParse(f.Phase, out SessionPhase phase); s.SessionPhase = phase;
            s.CompletedLaps = f.Lap; s.ClassPosition = s.OverallPosition = f.Place; s.CurrentLapIsValid = f.LapValid; s.IsDNF = f.Out;
            s.TimeDeltaFront = (float)f.GapFront; s.TimeDeltaBehind = (float)f.GapBehind; s.SessionTimeRemaining = (float)f.Remaining; s.SessionHasFixedTime = f.Remaining >= 0;
            s.TrackDefinition = new TrackDefinition("Wiedergabe", length);
            gs.carClass = new CarData.CarClass(); gs.PitData.InPitlane = f.Pit; gs.PositionAndMotionData.CarSpeed = (float)f.Speed;
            gs.PositionAndMotionData.DistanceRoundTrack = (float)f.Distance;
            return gs;
        }

        internal static Score Replay(string file)
        {
            Load(file, out var frames, out var clips, out var length);
            var zero = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc); double t0 = frames[0].T;
            var observer = new ActiveRaceObserver(); var rhythm = new RaceRhythm(); var memory = new CrewMemory(); var why = new List<KeyValuePair<double, string>>();
            var spotter = clips.Where(c => c.Kind == "spotter" || c.Kind == "sicher").ToArray(); var crew = clips.Where(c => c.Kind == "crew").ToArray();
            ObservedRaceCall waiting = null, playing = null; double startAt = 0, startedAt = 0, endAt = 0; var remembered = zero;
            var heard = new List<Tuple<double, double, int>>();
            foreach (var f in frames)
            {
                var now = zero.AddSeconds(f.T - t0); var gs = State(f, length, now);
                rhythm.Observe(gs, now); observer.Observe(gs, now, "Rob", 0);
                bool danger = spotter.Any(c => c.From <= f.T && c.To >= f.T);
                if (playing != null)
                {
                    bool cut = danger && f.T < endAt;
                    if (cut || f.T >= endAt)
                    {
                        bool enough = !cut || f.T - startedAt >= .7 * (endAt - startedAt);
                        playing.MarkPlaybackFinished(now, cut);
                        if (cut) memory.Forget(playing, remembered);
                        if (playing.StatedPosition > 0)
                        {
                            if (enough) heard.Add(Tuple.Create(startedAt, f.T, playing.StatedPosition));
                            else { if (ActiveRaceObserver.TellsPlace(playing)) observer.NotePositionCut(playing.DeliveryStartedUtc); why.Add(new KeyValuePair<double, string>(f.T, "geschnitten")); }
                        }
                        playing = null;
                    }
                    continue;
                }
                bool busy = danger || crew.Any(c => c.From <= f.T && c.To >= f.T);
                if (waiting != null)
                {
                    if (f.T < startAt) continue;
                    bool valid = waiting.IsValid(gs, now);
                    if (valid && busy && f.T < startAt + QueueWaitSeconds) continue; // fertig gesprochen, wartet auf den freien Funk
                    if (busy || !valid) { memory.Forget(waiting, remembered); waiting.ReleaseForRetry(now, busy ? "belegt" : "ungültig"); why.Add(new KeyValuePair<double, string>(f.T, busy ? "Funk belegt" : "ungültig")); waiting = null; continue; }
                    waiting.MarkPlaybackStarted(now); playing = waiting; waiting = null; startedAt = f.T; endAt = f.T + Math.Max(1.2, playing.Text.Length / CharsPerSecond);
                    if (ActiveRaceObserver.TellsPlace(playing)) observer.NotePositionHeard(playing.StatedPosition, playing.SessionId, playing.DeliveryStartedUtc);
                    continue;
                }
                var call = observer.Take(gs, now, danger, busy, false, 0, null, "Rob");
                if (call == null) continue;
                bool start = rhythm.InStart(gs);
                var situation = new RadioSituation { StartPhase = start, BigPositionLoss = RadioDirectorPolicy.BigLoss(call.Topic, call.Evidence), Now = now,
                    TakesLead = call.StatedPosition == 1 && observer.KnownPosition != 1, FieldSorted = start && rhythm.Sorted(observer.StartVerdictDone, now) };
                if (RadioDirectorPolicy.Decide(call.Topic, situation, out var reason) != RadioVerdict.Send || memory.NothingNew(call, now, out reason, observer.KnownPosition))
                { call.MarkConsumed(now); why.Add(new KeyValuePair<double, string>(f.T, reason)); continue; }
                memory.Remember(call, now); remembered = now; waiting = call; startAt = f.T + RenderSeconds;
            }
            return Rate(frames, heard, why, t0);
        }

        private static Score Rate(List<Frame> frames, List<Tuple<double, double, int>> heard, List<KeyValuePair<double, string>> why, double t0)
        {
            var runs = new List<double[]>();
            foreach (var f in frames.Where(f => !f.Pit && !f.Out && f.Place > 0 && (f.Phase == "Green" || f.Phase == "FullCourseYellow")))
                if (runs.Count > 0 && (int)runs[runs.Count - 1][0] == f.Place && f.T - runs[runs.Count - 1][2] < 3) runs[runs.Count - 1][2] = f.T; else runs.Add(new[] { f.Place, f.T, f.T });
            var score = new Score { Calls = heard.Count, Minutes = (frames[frames.Count - 1].T - t0) / 60 };
            foreach (var r in runs.Where(r => r[2] - r[1] >= KnownAfter && r[1] > t0 + 30))
            {
                var before = heard.LastOrDefault(h => h.Item2 <= r[1]);
                if ((before == null ? (int)runs[0][0] : before.Item3) == (int)r[0]) continue;
                var hit = heard.FirstOrDefault(h => h.Item2 > r[1] && h.Item1 <= r[2] + 3 && h.Item3 == (int)r[0]);
                if (hit == null)
                {
                    score.Never++;
                    score.Missed.Add((int)(r[1] - t0) + " s: Platz " + (int)r[0] + ", " + (int)(r[2] - r[1]) + " s gehalten; " +
                        string.Join(", ", why.Where(w => w.Key >= r[1] && w.Key <= r[2] + 3).Select(w => w.Value).Distinct()));
                }
                else if (hit.Item1 - r[1] <= 6) score.Fast++; else if (hit.Item1 - r[1] <= 15) score.Within15++; else score.Late++;
            }
            return score;
        }

        [Test]
        public void Recorded_races_replay_with_the_current_code()
        {
            if (!Directory.Exists(Folder)) Assert.Ignore("Keine Aufzeichnungen auf diesem Rechner.");
            RadioLanguage.Current = RadioLanguage.German;
            var sum = new Score();
            foreach (var file in Directory.GetFiles(Folder, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
            {
                var s = Replay(file); sum.Fast += s.Fast; sum.Within15 += s.Within15; sum.Late += s.Late; sum.Never += s.Never; sum.Calls += s.Calls; sum.Minutes += s.Minutes;
                TestContext.Progress.WriteLine(Path.GetFileNameWithoutExtension(file) + ": " + s.Fast + "/" + s.Within15 + "/" + s.Late + "/" + s.Never);
                TestContext.WriteLine(Path.GetFileNameWithoutExtension(file) + ": schnell " + s.Fast + ", bis 15 s " + s.Within15 + ", spät " + s.Late + ", nie " + s.Never + "; " + s.Calls + " Platzansagen in " + (int)s.Minutes + " min");
                foreach (var m in s.Missed) TestContext.WriteLine("   " + m);
            }
            TestContext.WriteLine("SUMME " + sum.Total + ": schnell " + sum.Fast + ", bis 15 s " + sum.Within15 + ", spät " + sum.Late + ", nie " + sum.Never + "; " + sum.Calls + " Platzansagen in " + (int)sum.Minutes + " min");
            Assert.Greater(sum.Total, 0);
            // Stand 25.12. mit 47 Rennen: 0.54.3 13 % nie, 0.54.4 9 %. Wird es schlechter, fällt es hier auf und nicht erst im Rennen.
            Assert.Less(sum.Never / (double)sum.Total, .12, "Platzwechsel gehen wieder verloren");
        }
    }
}
