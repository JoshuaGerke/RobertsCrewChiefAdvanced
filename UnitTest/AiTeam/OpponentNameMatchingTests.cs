using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    [TestFixture, Category("AiTeam")]
    public class OpponentNameMatchingTests
    {
        private static OpponentData Car(string name, string number) => new OpponentData {
            DriverRawName = name, CarNumber = number, OverallPosition = 25, IsActive = true };

        [TestCase("Konrad Testanov")]
        [TestCase("Testanov")]
        [TestCase("K. Testanov")]
        [TestCase("KTESTANOV")]
        public void Exact_initial_and_surname_aliases_use_actual_field_identity(string query)
        {
            var car = Car("Konrad Testanov", "12");
            CollectionAssert.AreEqual(new[] { car }, OpponentNameMatching.Find(query, new[] { car }));
            CollectionAssert.AreEqual(new[] { car }, OpponentNameMatching.InQuestion("Welche Rundenzeit fährt " + query + "?", new[] { car }));
        }

        [Test]
        public void Same_initial_and_surname_remain_ambiguous()
        {
            var cars = new[] { Car("Konrad Testanov", "12"), Car("Kai Testanov", "14") };
            Assert.AreEqual(2, OpponentNameMatching.Find("K. Testanov", cars).Count);
            Assert.AreEqual(2, OpponentNameMatching.InQuestion("Was fährt K. Testanov?", cars).Count);
            Assert.AreEqual(0, OpponentNameMatching.Find("K. A.", cars).Count);
        }

        [TestCase("K. Testarnoff")]
        [TestCase("Testarnolf")]
        public void Speech_recognition_similarity_only_offers_a_candidate(string query)
        {
            var car = Car("Konrad Testanov", "12");
            Assert.IsEmpty(OpponentNameMatching.Find(query, new[] { car }));
            CollectionAssert.Contains(OpponentNameMatching.Suggest(query, new[] { car }), car);
        }

        [Test]
        public void Opponent_tool_never_confirms_similar_name_or_leaks_names_without_permission()
        {
            DateTime now = DateTime.UtcNow;
            var gs = new GameStateData(now.Ticks);
            gs.OpponentData["driver"] = Car("Konrad Testanov", "12");
            var ctx = new RaceDataContext { GameState = gs, NowUtc = now, LastTelemetryUtc = now, SendDriverNames = true };
            var found = RaceFieldTools.Read("get_opponent", ctx, "{\"name\":\"K. Testarnoff\"}");
            Assert.IsFalse((bool)found["eindeutig"]);
            Assert.AreEqual(0, (int)found["trefferzahl"]);
            Assert.AreEqual(1, ((JArray)found["moegliche_zuordnungen"]).Count);
            Assert.IsFalse((bool)found["zuordnung_bestaetigt"]);
            ctx.SendDriverNames = false;
            var blocked = RaceFieldTools.Read("get_opponent", ctx, "{\"name\":\"K. Testanov\"}");
            StringAssert.DoesNotContain("Konrad Testanov", blocked.ToString());
        }

        [Test]
        public void First_name_that_is_a_common_word_or_crew_name_is_not_an_opponent_in_a_question()
        {
            var cars = new[] { Car("Will Power", "12"), Car("Sara Bianchi", "3"), Car("Max Testanov", "7") };
            Assert.AreEqual(0, OpponentNameMatching.InQuestion("Will it rain soon?", cars).Count);
            Assert.AreEqual(0, OpponentNameMatching.InQuestion("Sara, how much fuel?", cars).Count);
            Assert.AreEqual(0, OpponentNameMatching.InQuestion("What is my max speed?", cars).Count);
            Assert.AreEqual(1, OpponentNameMatching.InQuestion("Where is Power?", cars).Count);
        }

        [Test]
        public void First_name_matches_when_unique_and_remains_ambiguous_when_shared()
        {
            var kimi = Car("Kimi Raikkonen", "7");
            var kai = Car("Kai Testanov", "14");
            var konrad = Car("Konrad Testanov", "12");
            var cars = new[] { kimi, kai, konrad };
            CollectionAssert.AreEqual(new[] { kimi }, OpponentNameMatching.Find("Kimi", cars));
            CollectionAssert.AreEqual(new[] { kimi }, OpponentNameMatching.InQuestion("Where am I slower than Kimi?", cars));

            var shared = new[] { Car("Kimi Raikkonen", "7"), Car("Kimi Antonelli", "12") };
            Assert.AreEqual(2, OpponentNameMatching.Find("Kimi", shared).Count);
            Assert.AreEqual(2, OpponentNameMatching.InQuestion("Where is Kimi?", shared).Count);

            var gs = new GameStateData(DateTime.UtcNow.Ticks);
            gs.OpponentData["kimi"] = kimi;
            Assert.IsTrue(AiTeamService.NeedsTools("Where am I slower than Kimi?", gs));
        }

        [TestCase("How is my tire wear?")]
        [TestCase("What are the tire pressures?")]
        [TestCase("Check brake temps")]
        [TestCase("What was my top speed?")]
        [TestCase("How many track limit warnings do I have?")]
        [TestCase("What happened behind me?")]
        [TestCase("Wie ist der Reifenverschleiß?")]
        [TestCase("Was ist passiert?")]
        public void NeedsTools_catches_tyre_detail_top_speed_track_limit_and_event_questions(string question)
        {
            Assert.IsTrue(AiTeamService.NeedsTools(question, null), question);
        }
    }
}
