using System;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Testfahrt 0.43, AMS2 Watkins Glen 01.12.2026 (Rennen, 28 Autos): Bestzeit der ersten fliegenden Runde nicht angesagt,
    /// falscher Tempovergleich aus der Dreherrunde (zweimal), Rennbilanz nach dem Ziel verworfen, Saras Antworten zu Gefahren falsch,
    /// und Robs Entscheidung: „Einzig und allein die Spotter-Funktion sollte ausgehen.“
    /// </summary>
    [TestFixture, Category("AiTeam")]
    public class Rrca043WatkinsTests
    {
        private string wasLanguage;

        [SetUp]
        public void SetUp() { wasLanguage = RadioLanguage.Current; RadioLanguage.Current = RadioLanguage.German; }

        [TearDown]
        public void TearDown() { RadioLanguage.Current = wasLanguage; }

        [Test]
        public void RaceFirstFlyingLap_FasterThanField_IsAnnounced()
        {
            // 1:48,262 gegen Ilya Malyuevs 1:49,123, die Sim meldet noch ihre alte Klassenbestzeit.
            bool record = SessionLapObserver.ClassRecord(true, 108.262f, 109.123f, 109.123f);
            Assert.IsTrue(record, "schneller als alles im Feld ist die Klassenbestzeit");
            Assert.IsTrue(SessionLapObserver.AnnounceOwnLap(true, true, false, record, 3), "erste gezählte Rennrunde mit Klassenbestzeit wird angesagt");
        }

        [Test]
        public void RaceFirstLap_WithoutRecord_StaysQuiet()
        {
            bool record = SessionLapObserver.ClassRecord(true, 110.5f, 109.123f, 109.123f);
            Assert.IsFalse(record);
            Assert.IsFalse(SessionLapObserver.AnnounceOwnLap(true, true, false, record, 3), "erste Rennrunde ohne Rekord: wie bisher kein Bestzeit-Ereignis");
            Assert.IsFalse(SessionLapObserver.AnnounceOwnLap(true, true, false, true, 1), "die Startrunde zählt nie");
            Assert.IsTrue(SessionLapObserver.AnnounceOwnLap(true, false, true, false, 6), "jede spätere Steigerung kommt");
            Assert.IsTrue(SessionLapObserver.AnnounceOwnLap(false, true, false, false, 1), "im Training die erste gültige Zeit");
        }

        [Test]
        public void PracticeRecord_StillNeedsSimConfirmation()
        {
            Assert.IsFalse(SessionLapObserver.ClassRecord(false, 108.2f, 108.5f, 108.5f), "außerhalb des Rennens zählt nur die Sim-Klassenbestzeit");
            Assert.IsTrue(SessionLapObserver.ClassRecord(false, 108.2f, 108.2f, 108.5f));
        }

        [Test]
        public void SpinLap_IsNoPaceComparison()
        {
            // Robs Runden 1:48,3 / 2:19,4 (Dreher) / 1:49,2: kein Dreierschnitt, sonst „5,4 Sekunden langsamer“.
            Assert.IsFalse(RaceReader.SteadyLaps(new[] { 108.3, 139.413, 109.18 }));
            Assert.IsTrue(RaceReader.SteadyLaps(new[] { 108.3, 107.96, 108.8 }));
            Assert.IsFalse(RaceReader.SteadyLaps(new double[0]));
        }

        [Test]
        public void SpotterOff_OnlySideCallsGoOff()
        {
            Assert.IsTrue(SpotterCommand.OrdinaryTrafficOn(), "Verkehrsmeldungen hängen nicht am Spotter");
            Assert.IsTrue(CrewChiefV4.AiTeam.Hazards.RrcaRules.OrdinaryTrafficAllowed(SpotterCommand.OrdinaryTrafficOn(), true, true, false));
            for (int i = 0; i < 5; i++)
            {
                string reply = SpotterCommand.Reply(false, i);
                Assert.IsTrue(reply.Contains("Gelb") || reply.Contains("Gefahr") || reply.Contains("Safety Car"),
                    "jede Bestätigung sagt, dass Gefahren weiterkommen: " + reply);
            }
        }

        [TestCase("Du sollst auch Vorfälle melden, langsame Fahrzeuge, Unfälle.", false)]
        [TestCase("Sarah, bist du noch da? Von dir höre ich ja gar nichts.", true)]
        [TestCase("Meldest du auch Dreher vor mir?", false)]
        public void SafetyQuestions_AnsweredWithTheRule(string question, bool toSara)
        {
            string answer = LocalAnswers.SafetyReportingAnswer(question, toSara, false);
            Assert.IsNotNull(answer, question);
            StringAssert.Contains("200 Meter", answer);
            StringAssert.Contains("Spotter ausgeschaltet", answer);
            StringAssert.DoesNotContain("eingebaut", answer);
            StringAssert.DoesNotContain("Spotter ausgeschaltet", LocalAnswers.SafetyReportingAnswer(question, toSara, true));
        }

        [TestCase("Warum hast du den Unfall nicht gemeldet?", true)]
        [TestCase("Wie schnell bin ich gefahren?", true)]
        [TestCase("Sag mal, was war das für ein Unfall?", true)]
        [TestCase("Bist du noch da?", false)]
        [TestCase("Wie viel Sprit habe ich noch?", true)]
        public void OtherQuestions_NotCaught(string question, bool toSara)
        {
            Assert.IsNull(LocalAnswers.SafetyReportingAnswer(question, toSara, false), question);
        }

        [TestCase("Wo bleibt denn die ausführliche komplette Zusammenfassung?", true)]
        [TestCase("Was ist mit der Rennbilanz?", true)]
        [TestCase("Wie viel Sprit habe ich noch?", false)]
        [TestCase("Wie war die Runde?", false)]
        public void DebriefQuestion_IsRecognised(string question, bool expected)
        {
            Assert.AreEqual(expected, AiTeamService.AsksForDebrief(question), question);
        }
    }
}
