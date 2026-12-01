using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Arbeitsmappe 0.43, A7 (AMS2 Jerez 30.11.): „Endspurt“ kam nach Runde 2 von 6, und auf „Das war Purity. Klassenplatz 5.
    /// Kopf hoch …“ sagte Ben „Sauber, Rob: Purity war's.“ (Ton trocken-anerkennend, als hätte Rob gewonnen).
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca043A7Tests
    {
        private static readonly DateTime T = new DateTime(2026, 11, 30, 18, 40, 0, DateTimeKind.Utc);
        private static readonly string[] Field = { "Purity", "Al Bundy", "SaucySamuel" };
        private string wasLanguage;

        [SetUp]
        public void SetUp() { wasLanguage = RadioLanguage.Current; RadioLanguage.Current = RadioLanguage.German; BattleVoice.Reset(); }

        [TearDown]
        public void TearDown() { RadioLanguage.Current = wasLanguage; BattleVoice.Reset(); }

        private static GameStateData Race(int laps, int completed)
        {
            var gs = new GameStateData(T.Ticks);
            var s = gs.SessionData;
            s.SessionId = 9; s.SessionType = SessionType.Race; s.SessionPhase = SessionPhase.Green; s.ClassPosition = 5;
            s.SessionNumberOfLaps = laps; s.CompletedLaps = completed; s.SessionLapsRemaining = laps - completed;
            gs.carClass = new CarData.CarClass();
            return gs;
        }

        private static RaceSituation Situation() => new RaceSituation
        {
            Utc = T, SessionId = 9, GapAhead = 2f, GapBehind = 3f, FrontRate = .5f, RearRate = 0,
            FrontLapsToCatch = GapTrendWatch.LapsToCatch(2f, .5f), RearLapsToCatch = -1
        };

        private static ObservedRaceCall Brief(int laps, int completed)
        {
            var watch = new EndgameBriefWatch();
            ObservedRaceCall call = null;
            for (int c = 2; c <= completed; c++)
            {
                var gs = Race(laps, c);
                watch.Observe(gs, Situation(), "Purity", "Al Bundy", T);
                call = watch.Take(gs, T, false, true) ?? call;
            }
            return call;
        }

        [Test]
        public void Endspurt_OnlyInFinalThird()
        {
            Assert.IsNull(Brief(6, 2), "Runde 2 von 6: noch vier Runden, zwei Drittel offen");
            Assert.IsNull(Brief(6, 3), "auch bei drei von sechs kein Endspurt");
            Assert.IsNotNull(Brief(7, 4), "7 Runden: die letzten drei sind das aufgerundete Drittel");
        }

        [Test]
        public void Endspurt_StillInLongRaces()
        {
            var ten = Brief(10, 6);
            Assert.IsNotNull(ten, "10 Runden: ab vier verbleibenden (aufgerundetes Drittel)");
            StringAssert.Contains("4 Runden", ten.Text);
            Assert.IsNotNull(Brief(9, 6), "9 Runden: ab drei verbleibenden");
            Assert.IsTrue(EndgameBriefWatch.InFinalThird(8, 4));
            Assert.IsFalse(EndgameBriefWatch.InFinalThird(2, 4));
            Assert.IsFalse(EndgameBriefWatch.InFinalThird(3, 3));
            Assert.IsTrue(EndgameBriefWatch.InFinalThird(6, 3));
        }

        [Test]
        public void PositionLoss_FromEvidence_NoPraise()
        {
            const string template = "Das war Purity. Klassenplatz 5. Kopf hoch, den holen wir uns zurück.";
            Assert.IsTrue(BattleVoice.LossEvidence("position", "stable_position_loss_same_class_rival_crossed"));
            Assert.IsTrue(BattleVoice.LossEvidence("position", "stable_position_loss_cause_unknown"));
            Assert.IsTrue(BattleVoice.LossEvidence("position-loss", "confirmed_grouped_class_position_loss"));
            Assert.IsFalse(BattleVoice.LossEvidence("position", "stable_rank_and_same_active_rival_crossing"));

            for (int i = 0; i < 8; i++)
            {
                string tone = BattleVoice.Tone("position", template, DriverMoodState.Neutral, true);
                StringAssert.DoesNotContain("anerkennend", tone);
                StringAssert.DoesNotContain("jubel", tone);
            }
            var facts = BattleVoice.Facts("position", template, "aufmunternd, ruhig", null, null, new List<ChronicleEntry>(),
                new List<string> { "Purity" }, new List<string>(), true);
            Assert.AreEqual("Der Fahrer hat gerade einen Platz verloren.", (string)facts["anlass"]);

            Assert.IsNull(BattleVoice.Validate("Sauber, Rob: Purity war's. Klassenplatz 5 – Kopf hoch, den holen wir uns zurück.", template,
                new List<string> { "Purity" }, Field, new List<string>(), out string why, true));
            StringAssert.StartsWith("praise_on_loss", why);
            Assert.IsNull(BattleVoice.Validate("Stark, Purity ist durch. Klassenplatz 5, wir holen den zurück.", template,
                new List<string> { "Purity" }, Field, new List<string>(), out why, true));
            Assert.IsNotNull(BattleVoice.Validate("Purity hat sich vorbeigeschoben, Klassenplatz 5. Durchatmen, der kommt wieder in Reichweite.", template,
                new List<string> { "Purity" }, Field, new List<string>(), out why, true), why);
        }

        [Test]
        public void PositionGain_PraiseStillAllowed()
        {
            const string template = "Rob, jawohl, wieder vorbei. Platz 4 in deiner Klasse. Vorbei an Al Bundy.";
            Assert.IsNotNull(BattleVoice.Validate("Sauber, Rob! Al Bundy ist geschluckt, Platz 4 in deiner Klasse.", template,
                new List<string> { "Al Bundy" }, Field, new List<string>(), out string why, false), why);
        }

        private static FieldFrame Practice(DateTime utc, int rawSession, params Tuple<int, string, float, bool>[] cars)
        {
            var f = new FieldFrame { Utc = utc, Sim = "AMS2", Track = "Jerez", Layout = "Standard", TrackLength = 4428, Session = FieldSession.Practice,
                Phase = FieldPhase.Green, RawSession = rawSession, TimedSession = true, NumCars = cars.Length, LayoutVerified = true };
            f.Cars = cars.Select((c, i) => new FieldCarFrame { Slot = c.Item1, Name = c.Item2, BestLap = c.Item3, IsPlayer = c.Item4, Place = i + 1,
                LapDistance = 100 * (i + 1), Speed = 40, CompletedLaps = 3, CurrentLapValid = true }).ToArray();
            f.PlayerIndex = cars.ToList().FindIndex(c => c.Item4);
            return f;
        }

        [Test]
        public void Practice_FasterDriverLeft_IsMentioned()
        {
            var rob = Tuple.Create(0, "Rob", 108.02f, true);
            var adolfo = Tuple.Create(1, "SrAdolfo", 107.595f, false);
            var foxi = Tuple.Create(2, "Foxi", 110.4f, false);
            var picture = new FieldPicture();
            picture.Observe(Practice(T, 1, rob, adolfo, foxi));
            var v = picture.Observe(Practice(T.AddSeconds(1), 1, rob, foxi));
            Assert.AreEqual(0, v.Departed.Count, "eine Sekunde ohne Slot ist noch kein Verlassen");
            v = picture.Observe(Practice(T.AddSeconds(12), 1, rob, foxi));
            Assert.AreEqual(1, v.Departed.Count);
            var gone = FieldFacts.FasterDeparted(v, v.Player.BestLap);
            Assert.IsNotNull(gone);
            Assert.AreEqual("SrAdolfo", gone.Name);
            Assert.AreEqual(1, FieldFacts.RankOf(FieldFacts.Timesheet(v, true), v.Player.BestLap), "die Sim-Liste ohne ihn: Platz 1");
            string text = AiRadioSchedule.WithDeparted(gone, true, "Bestzeit bisher 1:48,020, damit Platz 1.");
            StringAssert.Contains("SrAdolfo war mit 1:47", text);
            StringAssert.Contains("nicht mehr in der Session", text);
            StringAssert.DoesNotContain("SrAdolfo", AiRadioSchedule.WithDeparted(gone, false, "Platz 1."), "ohne Namensfreigabe kein Name");
            Assert.IsNull(FieldFacts.FasterDeparted(v, 107.0f), "Rob schneller: nichts zu sagen");
            Assert.AreEqual("Platz 1.", AiRadioSchedule.WithDeparted(null, true, "Platz 1."));

            v = picture.Observe(Practice(T.AddSeconds(20), 1, rob, adolfo, foxi));
            Assert.AreEqual(0, v.Departed.Count, "wieder da");
            picture.Observe(Practice(T.AddSeconds(21), 2, rob, foxi));
            v = picture.Observe(Practice(T.AddSeconds(40), 2, rob, foxi));
            Assert.AreEqual(0, v.Departed.Count, "neue Session beginnt ohne alte Zeiten");
        }
        [Test]
        public void StartPosition_OneSourceForAnswerAndStatus()
        {
            RaceStartLatch.Reset();
            try
            {
                var s = Race(10, 0).SessionData;
                s.SessionPhase = SessionPhase.Formation; s.ClassPosition = 9; s.SessionStartClassPosition = 7;
                RaceStartLatch.Observe(s);
                s.SessionPhase = SessionPhase.Green; s.ClassPosition = 8;
                Assert.AreEqual(9, RaceStartLatch.Position(s));
                StringAssert.StartsWith("Gestartet von Platz 9", LocalAnswers.StartPositionAnswer(s), "nicht die 7 der Sim");
            }
            finally { RaceStartLatch.Reset(); }
        }
    }
}
