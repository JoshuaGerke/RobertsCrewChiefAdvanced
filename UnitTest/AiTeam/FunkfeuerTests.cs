using System;
using System.Linq;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// „Funkfeuer“ (Alpha 0.42, Rob 30.11.2026): mehr Abwechslung in allen drei Sprachen, 6 bis 8 Formulierungen je Ansage,
    /// Zufall mit Gedächtnis statt fester Reihenfolge und eine Steigerung der Freude von Platz 3 über Platz 2 bis zum Sieg.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class FunkfeuerTests
    {
        private static readonly DateTime T = new DateTime(2026, 11, 30, 20, 0, 0, DateTimeKind.Utc);
        private static readonly string[] Languages = { RadioLanguage.German, RadioLanguage.English, RadioLanguage.Spanish };
        private bool wasDeterministic; private string wasLanguage;

        [SetUp] public void SetUp() { wasDeterministic = RadioVariants.Deterministic; wasLanguage = RadioLanguage.Current; RadioVariants.Deterministic = true; }
        [TearDown] public void TearDown() { RadioVariants.Deterministic = wasDeterministic; RadioLanguage.Current = wasLanguage; }

        private static GameStateData Finished(int place, int start = 0)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 42; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Finished;
            s.SessionData.ClassPosition = place; s.SessionData.SessionStartClassPosition = start;
            return s;
        }

        [Test]
        public void Every_flag_has_eight_distinct_wordings_in_every_language_and_the_first_is_the_classic_one()
        {
            foreach (var lang in Languages)
            {
                RadioLanguage.Current = lang;
                for (int i = 0; i < FlagWatch.Phrases.Length; i++)
                {
                    var v = FlagWatch.Variants(i);
                    Assert.AreEqual(RadioVariants.Frequent, v.Distinct().Count(), lang + " Flagge " + i);
                    Assert.AreEqual(FlagWatch.Phrases[i], v[0], lang + " Flagge " + i);
                    Assert.IsTrue(v.All(t => FlagWatch.IndexOf(t) == i), lang + " Flagge " + i + ": jede Fassung wird erkannt");
                }
            }
        }

        [Test]
        public void Third_second_and_first_place_each_have_their_own_rising_joy()
        {
            foreach (var lang in Languages)
            {
                RadioLanguage.Current = lang;
                Assert.AreEqual(RadioVariants.Frequent, RaceRadioLanguage.ThirdPlacePhrases.Distinct().Count(), lang);
                Assert.AreEqual(RadioVariants.Frequent, RaceRadioLanguage.SecondPlacePhrases.Distinct().Count(), lang);
                Assert.GreaterOrEqual(CrewSpeechPolicy.FinishPhrases.Distinct().Count(), 12, lang + ": der Sieg bekommt die meisten Fassungen");
                Assert.IsEmpty(RaceRadioLanguage.ThirdPlacePhrases.Intersect(RaceRadioLanguage.SecondPlacePhrases), lang);
                Assert.IsEmpty(RaceRadioLanguage.SecondPlacePhrases.Intersect(CrewSpeechPolicy.FinishPhrases), lang);
            }
            RadioLanguage.Current = RadioLanguage.German;
            foreach (var line in RaceRadioLanguage.SecondPlacePhrases.Concat(RaceRadioLanguage.ThirdPlacePhrases))
            {
                StringAssert.DoesNotContain("Sieg", line, "Platz 2 und 3 sind kein Sieg");
                StringAssert.DoesNotContain("gewonnen", line);
            }
        }

        [TestCase(3)]
        [TestCase(2)]
        public void Podium_finish_names_the_place_then_celebrates_once(int place)
        {
            RadioLanguage.Current = RadioLanguage.German;
            string text = new RaceRadioLanguage(5).Finish(Finished(place).SessionData);
            StringAssert.StartsWith("Im Ziel! ", text);
            var own = place == 2 ? RaceRadioLanguage.SecondPlacePhrases : RaceRadioLanguage.ThirdPlacePhrases;
            Assert.AreEqual(1, own.Count(text.Contains), text);
            var other = place == 2 ? RaceRadioLanguage.ThirdPlacePhrases : RaceRadioLanguage.SecondPlacePhrases;
            Assert.IsFalse(other.Any(text.Contains), text);
            Assert.IsFalse(CrewSpeechPolicy.FinishPhrases.Any(text.Contains), "kein Siegessatz für Platz " + place);
        }

        [Test]
        public void Counter_choice_is_random_but_holds_for_the_same_counter_so_a_refresh_keeps_the_wording()
        {
            RadioVariants.Deterministic = false;
            var clock = PhraseMemory.Clock;
            try
            {
                var now = T;
                PhraseMemory.Clock = () => now;
                RadioVariants.Seed(11);
                string[] options = { "Eins.", "Zwei.", "Drei.", "Vier.", "Fünf.", "Sechs.", "Sieben.", "Acht." };
                string first = RadioVariants.At(4, options);
                Assert.AreEqual(first, RadioVariants.At(4, options), "gleicher Zähler, gleiche Fassung (Auffrischung vor dem Sprechen)");
                var seen = Enumerable.Range(0, 40).Select(i => { now = now.AddMinutes(3); return RadioVariants.At(i, options); }).ToList();
                Assert.GreaterOrEqual(seen.Distinct().Count(), 6, "über ein Rennen kommen fast alle Fassungen vor");
                for (int i = 1; i < seen.Count; i++) Assert.AreNotEqual(seen[i - 1], seen[i], "keine direkte Wiederholung");
            }
            finally { PhraseMemory.Clock = clock; RadioVariants.Deterministic = true; RadioVariants.Seed(Environment.TickCount); }
        }

        [Test]
        public void Start_formation_and_summary_closings_have_the_new_range()
        {
            foreach (var lang in Languages)
            {
                RadioLanguage.Current = lang;
                var start = RaceSituationWatch.PreparedPhrases("Rob").ToList();
                Assert.GreaterOrEqual(start.Distinct().Count(), 14, lang + ": Formation 8 + Start 6 (0.47: kurzer Startruf)");
                foreach (RaceSummaryWatch.Mood mood in Enum.GetValues(typeof(RaceSummaryWatch.Mood)))
                    Assert.AreEqual(RadioVariants.Frequent, Enumerable.Range(0, 8).Select(i => RaceSummaryWatch.Closing(mood, i, "Rob")).Distinct().Count(), lang + " " + mood);
                foreach (var type in new[] { SessionType.Practice, SessionType.Qualify, SessionType.Race })
                    Assert.AreEqual(RadioVariants.Frequent, Enumerable.Range(0, 8).Select(i => SessionGreetingDirector.Motivation(type, i)).Distinct().Count(), lang + " " + type);
            }
        }
    }
}
