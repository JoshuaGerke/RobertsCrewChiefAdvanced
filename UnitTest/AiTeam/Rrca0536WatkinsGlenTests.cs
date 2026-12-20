using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.53.6: Befunde aus Robs RaceRoom-Abend Watkins Glen (15.12.2026, Training + 15-Minuten-Rennen,
    /// LiveDiagnostics 20261215T201911-ce88c5d46a, Build 0.53.5).
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0536WatkinsGlenTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 15, 20, 32, 9, DateTimeKind.Utc);

        private static RaceDataContext Context(SessionType type, SessionPhase phase, int position, DateTime now)
        {
            var gs = new GameStateData(now.Ticks);
            gs.SessionData.SessionId = -1; gs.SessionData.SessionType = type; gs.SessionData.SessionPhase = phase;
            gs.SessionData.ClassPosition = position; gs.PositionAndMotionData.CarSpeed = 0; gs.PitData.InPitlane = type != SessionType.Race;
            gs.carClass = new CarData.CarClass();
            gs.SessionData.TrackDefinition = new TrackDefinition("Watkins Glen International", 0, 5552, new float[] { 0, 0 }, new float[] { 0, 0 });
            return new RaceDataContext { GameState = gs, NowUtc = now, LastTelemetryUtc = now };
        }

        [Test]
        public void Race_greeting_waits_until_the_grid_slot_from_the_new_session_holds()
        {
            // 21:32:09 Startaufstellung: erster Tick noch Platz 20 aus dem Training, eine Sekunde später 23. Ben sagte „Startplatz 20 von 26“.
            var director = new SessionGreetingDirector();
            Assert.IsNotNull(director.CreateCall(Context(SessionType.Practice, SessionPhase.Garage, 20, T.AddMinutes(-5)), T.AddMinutes(-4), "Rob", TeamMember.Ben));
            Assert.IsNull(director.CreateCall(Context(SessionType.Race, SessionPhase.Gridwalk, 20, T), T.AddSeconds(45), "Rob", TeamMember.Ben),
                "erster Tick nach dem Sessionwechsel");
            Assert.IsNull(director.CreateCall(Context(SessionType.Race, SessionPhase.Gridwalk, 23, T.AddSeconds(.8)), T.AddSeconds(45), "Rob", TeamMember.Ben),
                "der Platz hat eben gewechselt");
            var call = director.CreateCall(Context(SessionType.Race, SessionPhase.Gridwalk, 23, T.AddSeconds(2)), T.AddSeconds(45), "Rob", TeamMember.Ben);
            Assert.IsNotNull(call);
            StringAssert.Contains("Startplatz 23", call.Text);
        }

        [Test]
        public void First_greeting_after_app_start_does_not_wait()
        {
            var call = new SessionGreetingDirector().CreateCall(Context(SessionType.Race, SessionPhase.Gridwalk, 23, T), T.AddSeconds(45), "Rob", TeamMember.Ben);
            Assert.IsNotNull(call);
            StringAssert.Contains("Startplatz 23", call.Text);
        }

        [Test]
        public void A_new_class_best_holder_needs_a_tenth()
        {
            // Rennen: Zetina 1:12,211, Xirell 1:12,179, Fassina 1:12,161, Xirell 1:11,944 – alle vier angesagt, binnen 3½ Minuten.
            var gate = new NativeFieldEvents.RivalBestGate();
            string why;
            Assert.IsTrue(gate.Worth(5, "race-class-best", "AZ Zetina", 72.211, out why));
            Assert.IsFalse(gate.Worth(5, "race-class-best", "Juan Xirell", 72.179, out why));
            Assert.AreEqual("new_holder_gain_below_0.1s", why);
            Assert.IsFalse(gate.Worth(5, "race-class-best", "Alessandro Fassina", 72.161, out why));
            Assert.IsTrue(gate.Worth(5, "race-class-best", "Juan Xirell", 71.944, out why), "0,27 s auf die letzte Ansage");
        }

        [Test]
        public void A_deleted_lap_already_called_out_is_only_mentioned_when_it_would_have_been_the_best()
        {
            // Mik unterwegs: „Die Runde ist erneut ungültig“, an der Linie dann noch „Gestrichen. 1:14,936 wäre es gewesen.“ (Beste 1:14,732).
            for (int v = 0; v < 5; v++)
            {
                Assert.IsNull(SessionLapObserver.RaceLapComment(false, 74.936f, -1, 74.732f, v, true));
                Assert.IsNull(SessionLapObserver.RaceLapComment(false, -1, 75.1f, 74.732f, v, true), "nur eigene Uhr: nichts Neues");
                string faster = SessionLapObserver.RaceLapComment(false, 74.025f, -1, 74.732f, v, true);
                Assert.IsNotNull(faster, "1:14,025 wäre Rennbestzeit gewesen");
                StringAssert.Contains(LocalAnswers.LapTime(74.025f), faster);
                StringAssert.DoesNotContain("{", faster);
            }
            Assert.IsNotNull(SessionLapObserver.RaceLapComment(false, 74.936f, -1, 74.732f, 0, false), "ohne Ansage unterwegs bleibt der Satz an der Linie");
        }

        [Test]
        public void The_invalid_lap_memo_matches_only_the_same_session_and_lap()
        {
            InvalidLapAnnounced.Reset();
            InvalidLapAnnounced.Note(-1, SessionType.Race, 3, T);
            Assert.IsTrue(InvalidLapAnnounced.For(-1, SessionType.Race, 3, T.AddSeconds(40)));
            Assert.IsFalse(InvalidLapAnnounced.For(-1, SessionType.Race, 4, T.AddSeconds(40)));
            Assert.IsFalse(InvalidLapAnnounced.For(-1, SessionType.Practice, 3, T.AddSeconds(40)));
            Assert.IsFalse(InvalidLapAnnounced.For(-1, SessionType.Race, 3, T.AddMinutes(11)));
            InvalidLapAnnounced.Reset();
        }

        [TestCase("Saubere Runde. Weiter so.", "Rob, saubere Runde. Weiter so.")]
        [TestCase("Gut zu Ende gebracht.", "Rob, gut zu Ende gebracht.")]
        [TestCase("Glückwunsch zum Podium.", "Rob, Glückwunsch zum Podium.")]
        public void Name_prefix_lowercases_adjectives_but_not_nouns(string line, string expected)
        {
            Assert.AreEqual(expected, RadioPhraseCatalog.Address(line, "Rob"));
        }
    }
}
