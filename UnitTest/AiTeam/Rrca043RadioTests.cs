using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Hazards;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Arbeitsmappe 0.43, A3 (Imola 30.11.): „Rob, letzte Runde! Alles geben, aber sauber.“ wurde 19:47:30 erkannt, wartete 24,6 s
    /// hinter Bestrunde und Speedtrap, lief um 19:47:54 an und wurde nach 0,08 s von Saras Fehlalarm abgeschnitten. Danach galt sie
    /// als gesagt; zwei Berichte mit „letzte Runde“ fielen weg, und Ben sagte später, er habe sie nicht angesagt.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca043RadioTests
    {
        private static readonly DateTime T = new DateTime(2026, 11, 30, 18, 47, 30, DateTimeKind.Utc);

        private static ObservedRaceCall LastLap() => new ObservedRaceCall
        {
            Topic = "race-end", Text = "Rob, letzte Runde! Alles geben, aber sauber.", Member = TeamMember.Ben,
            Priority = RadioPlayback.LastLapPriority, LapsRemaining = 1, Position = -1, SessionId = 3, SessionType = SessionType.Race,
            DetectedUtc = T, ExpiresUtc = T.AddSeconds(12), Evidence = "fixed_lap_race_remaining_from_adapter"
        };

        private static PlaybackOutcome Cut(double played, double length = 3.2) =>
            new PlaybackOutcome { State = AudioState.Interrupted, PlayedSeconds = played, LengthSeconds = length };

        [Test]
        public void LastLap_InterruptedBySlowWithoutHazard_NotAllowed()
        {
            // 19:47:54,763: „Vorsicht, langsamer Verkehr direkt voraus“, Stufe 7, keine bestätigte Gefahr.
            Assert.IsFalse(CrewSpeechPolicy.CanSaraCut(true, false, false, 4, "race-end", 7), "so wie in Imola (Stufe 4)");
            Assert.IsFalse(CrewSpeechPolicy.CanSaraCut(true, false, false, RadioPlayback.LastLapPriority, "race-end", 7, Hazard.None));
            Assert.IsFalse(CrewSpeechPolicy.CanSaraCut(true, false, false, 4, "race-end", 8, Hazard.SectionCaution), "Gelb ohne Schuldigen");
            Assert.IsFalse(CrewSpeechPolicy.CanSaraCut(true, false, false, 6, "race-start", 7), "Rennstart ebenso");
            Assert.IsFalse(CrewSpeechPolicy.CanSaraCut(true, false, false, 5, null, 8), "Antwort an Rob nur bei bestätigter Gefahr");
            Assert.IsFalse(CrewSpeechPolicy.CanInterruptForHazard(true, false, false, 4, 7, "race-end", Hazard.None));
            Assert.IsTrue(CrewSpeechPolicy.CanSaraCut(true, false, false, 2, "race-summary", 7), "Routine weicht weiter (LMU Algarve 24.11.)");
        }

        [Test]
        public void LastLap_InterruptedByConfirmedCrash_IsRepeated()
        {
            Assert.IsTrue(CrewSpeechPolicy.CanSaraCut(true, false, false, 6, "race-end", 8, Hazard.CrossingPath), "Dreher direkt voraus");
            Assert.IsTrue(CrewSpeechPolicy.CanSaraCut(true, false, false, 6, "race-end", 7, Hazard.Stopped), "stehender Wagen");
            Assert.IsTrue(CrewSpeechPolicy.CanInterruptForHazard(true, false, false, 4, 7, "race-end", Hazard.Obstruction));
            Assert.IsTrue(CrewSpeechPolicy.CanSaraCut(true, false, false, 5, null, 8, Hazard.CrossingPath), "Antwort weicht einer bestätigten Gefahr ab Stufe 8");
            Assert.IsFalse(CrewSpeechPolicy.CanSaraCut(true, false, false, 5, null, 7, Hazard.Stopped), "unter Stufe 8 läuft die Antwort weiter");

            var call = LastLap();
            var live = Rrca055MustSayTests.Race(5, session: 3); live.SessionData.SessionLapsRemaining = 1;
            var again = Rrca055MustSayTests.Again(live, call, Cut(0.08), T.AddSeconds(5));
            Assert.IsNotNull(again, "nach 0,08 s abgeschnitten: einmal kurz wiederholen");
            Assert.AreEqual("race-end", again.Topic);
            Assert.IsTrue(RadioPlayback.MentionsLastLap(again.Text), again.Text);
            Assert.Less(again.Text.Length, call.Text.Length, "Kurzform");
            Assert.AreEqual(1, again.LapsRemaining);
            Assert.GreaterOrEqual(again.Priority, RadioPlayback.LastLapPriority);
            Assert.AreEqual(T, again.DetectedUtc, "erkannt wurde sie beim ersten Mal");
            // 0.55: Auch die Wiederholung kann abgeschnitten werden; sie kommt, bis Rob sie gehört hat oder die Runde vorbei ist.
            Assert.IsNotNull(Rrca055MustSayTests.Again(live, again, Cut(0.1, 1), T.AddSeconds(8)));
            Assert.IsNull(Rrca055MustSayTests.Again(live, call, Cut(2.4), T.AddSeconds(5)), "75 % gespielt: gehört");
            live.SessionData.SessionLapsRemaining = 0;
            Assert.IsNull(Rrca055MustSayTests.Again(live, call, Cut(0.08), T.AddSeconds(5)), "die letzte Runde ist vorbei");
            live.SessionData.SessionLapsRemaining = 1;
            Assert.IsNull(Rrca055MustSayTests.Again(live, call, new PlaybackOutcome { State = AudioState.Ended, PlayedSeconds = 3.2, LengthSeconds = 3.2 }, T.AddSeconds(5)));
            var status = LastLap(); status.Topic = "status";
            Assert.IsNull(Rrca055MustSayTests.Again(live, status, Cut(0.08), T.AddSeconds(5)), "Routine wird nicht wiederholt");
        }

        [Test]
        public void RadioHistory_InterruptedEntry_ShowsState()
        {
            var memory = new AiRaceMemory();
            var entry = memory.AddRadio(TeamMember.Ben, "Rob, letzte Runde! Alles geben, aber sauber.", T);
            Assert.AreEqual(AudioState.Started, entry.Playback);
            memory.MarkRadio(entry, AudioState.Interrupted, 0.08);
            var line = RadioPlayback.HistoryLine(memory.GetRadio(TimeSpan.FromMinutes(5), T.AddSeconds(65))[0], T.AddSeconds(65));
            StringAssert.StartsWith("vor 65 s (Ausgabe unterbrochen nach 0,1 s): ", line);
            StringAssert.EndsWith("Rob, letzte Runde! Alles geben, aber sauber.", line);

            var done = memory.AddRadio(TeamMember.Mik, "Beste Rennrunde bisher: 1:42,704.", T);
            memory.MarkRadio(done, AudioState.Ended, 5.5);
            StringAssert.StartsWith("vor 10 s: ", RadioPlayback.HistoryLine(done, T.AddSeconds(10)), "beendet: wie bisher ohne Zusatz");
        }

        [Test]
        public void RaceMind_LastLapNotSpokenUntilEnded()
        {
            Assert.IsFalse(RadioPlayback.Heard(AudioState.Interrupted, 0.08, 3.2));
            Assert.IsTrue(RadioPlayback.Heard(AudioState.Interrupted, 2.3, 3.2), "ab 70 %");
            Assert.IsTrue(RadioPlayback.Heard(AudioState.Ended, 0, 0));
            Assert.IsFalse(RadioPlayback.Heard(AudioState.Started, 3, 3));

            var mind = new RaceMind();
            try
            {
                RaceMind.Publish(new RaceSituation { Utc = T, SessionId = 3, Phase = RacePhase.LastLap, Attention = RaceAttention.Open });
                var progress = new ObservedRaceCall { Topic = "progress", Text = "Das ist die letzte Runde. Zwischenstand Klassenplatz 5.",
                    Priority = 3, SessionId = 3, SessionType = SessionType.Race, DetectedUtc = T, ExpiresUtc = T.AddSeconds(10), Guaranteed = true };
                var vehicle = new ObservedRaceCall { Topic = "vehicle", Text = "Technik-Check: alles im grünen Bereich.",
                    Priority = 3, SessionId = 3, SessionType = SessionType.Race, DetectedUtc = T, ExpiresUtc = T.AddSeconds(10), Guaranteed = true };
                Assert.AreEqual(MindVerdict.Admit, mind.Judge(progress, T, out _), "letzte Runde noch nicht gehört (19:48:12)");
                Assert.AreEqual(MindVerdict.Drop, mind.Judge(vehicle, T, out var reason));
                Assert.AreEqual("last_lap_only_essentials", reason);
                mind.NoteLastLapHeard(3);
                Assert.AreEqual(MindVerdict.Drop, mind.Judge(progress, T, out _), "einmal gehört genügt");
                mind.NoteLastLapHeard(2);
                Assert.AreEqual(MindVerdict.Admit, mind.Judge(progress, T, out _), "gilt nur für dieselbe Session");
            }
            finally { RaceMind.Publish(null); }
        }

        [Test]
        public void LastLap_DoesNotWaitBehindRoutine()
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 7; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = 5; s.SessionData.SessionNumberOfLaps = 10; s.SessionData.SessionLapsRemaining = 2; s.SessionData.CompletedLaps = 8;
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = 60;
            var observer = new ActiveRaceObserver();
            for (double t = 0; t <= 2; t += 0.5) observer.Observe(s, T.AddSeconds(t), "Rob", 0);
            s.SessionData.CompletedLaps = 9; s.SessionData.SessionLapsRemaining = 1;
            observer.Observe(s, T.AddSeconds(2.5), "Rob", 0);
            Assert.IsNull(observer.Desk.Take(s, T.AddSeconds(2.5), true), "dringender Funk geht vor");
            var call = observer.Desk.Take(s, T.AddSeconds(2.6), false);
            Assert.IsNotNull(call, "wartende Routine hält die letzte Runde nicht auf");
            Assert.AreEqual("race-end", call.Topic);
            Assert.AreEqual(RadioPlayback.LastLapPriority, call.Priority);
            Assert.AreEqual(1, call.LapsRemaining);
            Assert.IsNull(observer.Desk.Take(s, T.AddSeconds(2.7), false), "schon reserviert");
        }

        [Test]
        public void WavLength_FromHeader()
        {
            var wav = AiAudio.PcmToWav(new byte[AiAudio.OpenAiPcmSampleRate * 2], AiAudio.OpenAiPcmSampleRate);
            Assert.AreEqual(1.0, RadioPlayback.WavSeconds(wav), 0.001);
            Assert.AreEqual(0.0, RadioPlayback.WavSeconds(new byte[10]), 0.0);
        }
    }
}
