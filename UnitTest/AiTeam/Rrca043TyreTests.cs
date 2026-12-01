using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Arbeitsmappe 0.43, A5 (iRacing Navarra 28.11.): 09:17:14 sagte Mik „letzter Messstand, eingefroren“, 09:19:02 kamen dieselben
    /// 66 bis 69 °C ohne Hinweis und mit Richtwertfenster 80 bis 100 °C. Jede Reifenzahl geht nur mit ihrem Stand hinaus.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca043TyreTests
    {
        private static readonly DateTime T = new DateTime(2026, 11, 28, 8, 17, 0, DateTimeKind.Utc);

        private static GameStateData Frame(DateTime at, float temp, float wear, bool sensors = true)
        {
            var gs = new GameStateData(at.Ticks) { SourceTelemetryUtc = at };
            gs.SessionData.SessionId = 28; gs.SessionData.SessionType = SessionType.Race; gs.SessionData.SessionPhase = SessionPhase.Green;
            gs.PositionAndMotionData.CarSpeed = 50; gs.carClass = new CarData.CarClass();
            var t = gs.TyreData; t.TyreWearActive = sensors;
            if (sensors)
            {
                t.FrontLeft_LeftTemp = t.FrontLeft_CenterTemp = t.FrontLeft_RightTemp = temp - 1;
                t.FrontRight_LeftTemp = t.FrontRight_CenterTemp = t.FrontRight_RightTemp = temp;
                t.RearLeft_LeftTemp = t.RearLeft_CenterTemp = t.RearLeft_RightTemp = temp + 1;
                t.RearRight_LeftTemp = t.RearRight_CenterTemp = t.RearRight_RightTemp = temp + 2;
                t.FrontLeftPercentWear = t.FrontRightPercentWear = t.RearLeftPercentWear = t.RearRightPercentWear = wear;
            }
            return gs;
        }

        /// <summary>Knapp drei Minuten Fahrt (Verschleiß gilt nach 150 s ohne Änderung als eingefroren); <paramref name="frozen"/>: die Reifenwerte bewegen sich nicht.</summary>
        private static GameStateData Drive(DataTruth truth, bool frozen, bool sensors = true)
        {
            GameStateData last = null;
            for (int i = 0; i <= 170; i++)
            {
                var at = T.AddSeconds(i);
                last = Frame(at, frozen ? 67 : 70 + i % 9, frozen ? 12 : 12 + i * .05f, sensors);
                truth.Observe(last, at);
            }
            return last;
        }

        private static JObject Tool(GameStateData gs) =>
            RaceDataTools.Execute("get_tyre_status", new RaceDataContext { GameState = gs, NowUtc = gs.SourceTelemetryUtc,
                LastTelemetryUtc = gs.SourceTelemetryUtc, Memory = new AiRaceMemory() });

        [SetUp]
        public void German() { RadioLanguage.Current = RadioLanguage.German; }

        [TearDown]
        public void Clean() { DataTruth.Use(new DataTruth()); }

        [Test]
        public void Tyres_Frozen_EveryPathSaysLastMeasurement()
        {
            var truth = new DataTruth(); DataTruth.Use(truth);
            var gs = Drive(truth, frozen: true);
            Assert.AreEqual(ChannelState.Stale, truth.State(SimChannel.TyreTemperature));

            string answer = OwnTyreAnswer.Answer(gs, gs.SourceTelemetryUtc);
            StringAssert.Contains("Letzter Messstand", answer, "einfache Frage ohne Werkzeug");
            StringAssert.Contains("66 bis 69 Grad", answer);
            StringAssert.DoesNotContain("Richtwert", answer, "kein Fenster zu einem alten Messstand");

            var tool = Tool(gs);
            Assert.AreEqual("letzter Messstand", (string)tool["temperatur_stand"], tool.ToString());
            Assert.AreEqual("letzter Messstand", (string)tool["verschleiss_stand"]);
            Assert.IsNull(tool["temperaturfenster_c"], "Werkzeug: kein Fenster");
            Assert.IsNull(tool["ueberhitzt"]);
            Assert.IsNull(OwnTyreAnswer.Brief(gs), "Zwischenresümee nennt keinen eingefrorenen Verschleiß");
        }

        [Test]
        public void Tyres_Live_SaysCurrentWithWindow()
        {
            var truth = new DataTruth(); DataTruth.Use(truth);
            var gs = Drive(truth, frozen: false);
            string answer = OwnTyreAnswer.Answer(gs, gs.SourceTelemetryUtc);
            StringAssert.DoesNotContain("Messstand", answer);
            StringAssert.Contains("Richtwert", answer, "aktuelle Werte: Fenster wie bisher");
            var tool = Tool(gs);
            Assert.AreEqual("aktuell", (string)tool["temperatur_stand"]);
            Assert.IsNotNull(tool["temperaturfenster_c"]);
        }

        [Test]
        public void Tyres_Unsupported_SaysUnknown()
        {
            var truth = new DataTruth(); DataTruth.Use(truth);
            var gs = Drive(truth, frozen: true, sensors: false);
            var tool = Tool(gs);
            Assert.AreEqual("unbekannt", (string)tool["temperatur_stand"], tool.ToString());
            Assert.IsNull(tool["temperaturfenster_c"]);
            StringAssert.Contains("fehlen", OwnTyreAnswer.Answer(gs, gs.SourceTelemetryUtc));
        }
    }
}
