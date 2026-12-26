using System;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Hazards;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.54, Paket D: weniger Funk. Belege vom 21.12.2026: Mantorp Topspeed 26,0 s, Zwischenstand 37,8 s, Abstandsbericht 18,8 s;
    /// Daytona: Sara schnitt Ben fünfmal mit Boxenmeldungen ab, ein 31-s-Funkspruch kam nach dem Abbruch komplett noch einmal.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca054RadioLoadTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 21, 19, 43, 0, DateTimeKind.Utc);
        private bool wasDeterministic, wasBrief; private string wasLanguage;

        [SetUp]
        public void SetUp()
        {
            wasDeterministic = RadioVariants.Deterministic; wasBrief = RadioVariants.Brief; wasLanguage = RadioLanguage.Current;
            RadioVariants.Deterministic = false; RadioVariants.Brief = false; RadioLanguage.Current = RadioLanguage.German;
            RadioVariants.Seed(54); PhraseMemory.Clear(); RaceStartLatch.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            RadioVariants.Deterministic = wasDeterministic; RadioVariants.Brief = wasBrief; RadioLanguage.Current = wasLanguage;
            PhraseMemory.Clear(); RaceStartLatch.Reset();
        }

        private static int Sentences(string text) => System.Text.RegularExpressions.Regex.Matches(text, @"[.!?](\s|$)").Count;

        [TestCase("de")] [TestCase("en")] [TestCase("es")]
        public void Top_speed_is_one_sentence_with_the_three_fastest_and_rob(string language)
        {
            RadioLanguage.Current = language;
            var top = new[]
            {
                new TopSpeedWatch.TopSpeedEntry { Name = "Tony Stitt", Kmh = "198" }, new TopSpeedWatch.TopSpeedEntry { Name = "Jah Tesi", Kmh = "198" },
                new TopSpeedWatch.TopSpeedEntry { Name = "Nando Ramos", Kmh = "197" }
            };
            for (int i = 0; i < 40; i++)
            {
                string text = TopSpeedWatch.TopThreeText(top, "195", 17, 20, "3");
                Assert.AreEqual(1, Sentences(text), text);
                foreach (string part in new[] { "Tony Stitt 198", "Jah Tesi 198", "Nando Ramos 197", "195" }) StringAssert.Contains(part, text);
                Assert.Less(RadioLoad.EstimateSeconds(text), 14.5, text); // seit 0.56 mit der echten Sprechzeit der Zahlen (Daytona: 13 bis 15 s)
            }
            Assert.AreEqual("Dein Tempo: 195 km/h, konstant.", TopSpeedWatch.FirstSentence("Dein Tempo: 195 km/h, konstant. Im Windschatten bis 201."));
        }

        private static GameStateData Race(int place)
        {
            var s = new GameStateData(T.Ticks) { carClass = new CarData.CarClass { carClassEnum = CarData.CarClassEnum.GT3 } };
            s.SessionData.SessionId = 54; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = s.SessionData.OverallPosition = place; s.SessionData.SessionStartClassPosition = 10; s.SessionData.CompletedLaps = 10;
            s.SessionData.PlayerLapTimeSessionBest = 48.9f; s.SessionData.PlayerClassSessionBestLapTime = 48.1f;
            s.PositionAndMotionData.CarSpeed = 40; s.Now = s.SourceTelemetryUtc = T;
            return s;
        }

        private static void Rival(GameStateData gs, string key, string name, int place) => gs.OpponentData[key] = new OpponentData
        { DriverRawName = name, IsActive = true, ClassPosition = place, OverallPosition = place, CarClass = gs.carClass, CompletedLaps = 10, Speed = 40 };

        [Test]
        public void Half_time_summary_has_at_most_three_statements_and_puts_the_own_fight_first()
        {
            var gs = Race(5); Rival(gs, "front", "Ah Gun", 4); Rival(gs, "rear", "Phnx", 6);
            var ctx = new RaceDataContext { GameState = gs, NowUtc = T, LastTelemetryUtc = T, Memory = new AiRaceMemory(), DriverName = "Rob" };
            for (int seed = 0; seed < 12; seed++)
            {
                RadioVariants.Seed(seed);
                string text = new RaceSummaryWatch(seed).Compose(ctx, 6.4f, 2.1f);
                Assert.LessOrEqual(Sentences(text), RaceSummaryWatch.MaxSentences, text);
                StringAssert.Contains("Platz 5", text);
                int fight = text.IndexOf("2,1", StringComparison.Ordinal);
                Assert.Greater(fight, 0, "der nähere Gegner: " + text);
                StringAssert.DoesNotContain("6,4", text, "nur ein Gegner");
                Assert.Less(RadioLoad.EstimateSeconds(text), 16, text);
            }
            gs.PenaltiesData.NumOutstandingPenalties = 1;
            StringAssert.Contains("Strafe", new RaceSummaryWatch(1).Compose(ctx, 6.4f, 2.1f), "eine offene Strafe geht vor");
        }

        [Test]
        public void Nothing_long_while_a_rival_is_within_one_and_a_half_seconds()
        {
            const string longText = "Speedtrap Tony Stitt 198 und Jah Tesi 198 und Nando Ramos 197 km/h, für dich sind es 195 km/h und Platz 17, die Zeit holst du in den Kurven wieder.";
            var load = new RadioLoad { DensityOverride = 1 };
            load.NoteFight(1.1f, 8f, false, T);
            Assert.IsFalse(load.Allows("reader-pace-front", 4, T, out string why, T, longText)); Assert.AreEqual("load_long_call_waits_in_fight", why);
            Assert.IsTrue(load.Allows("reader-pace-front", 4, T, out why, T, "Keller verliert in Sektor 2, da kommst du ran."), why);
            Assert.IsTrue(load.Allows("field-fastest", 4, T, out why, T, longText), "Rob: Bestzeit eines Gegners sofort mit Name und Zeit");
            Assert.IsTrue(load.Allows("position", 5, T, out why, T, longText), "eigener Platz immer");
            Assert.IsTrue(load.Allows("race-hazard-ahead", 7, T, out why, T, longText), "Sicherheit immer");
            Assert.IsTrue(load.Allows("own-lap", 4, T, out why, T, longText), "eigene Runde immer");
            Assert.IsTrue(load.Allows("reader-pace-front", 4, T.AddSeconds(5), out why, T, longText), "Luft nach vorn und hinten");
        }

        [Test]
        public void After_a_lot_of_talk_only_the_race_itself_comes_through()
        {
            var load = new RadioLoad { DensityOverride = 1 };
            for (int i = 0; i < 5; i++)
            {
                load.NoteSpoken("status", "Du liegst auf Platz fünf.", T.AddSeconds(i * 15));
                load.NotePlayed(T.AddSeconds(i * 15), 12); // wirkliche Länge laut Audio
            }
            var now = T.AddSeconds(75);
            Assert.AreEqual(.5, load.TalkShare(now), .001);
            foreach (string t in new[] { "field-topspeed", "story-free", "insight-battle-ahead", "focus-brief", "race-summary" })
            {
                Assert.IsFalse(load.Allows(t, 3, now, out string why), t);
                Assert.AreEqual("load_talk_share_used", why, t);
            }
            foreach (string t in new[] { "position", "position-loss", "ahead", "behind", "rear-pressure", "own-lap", "field-pit", "field-pit-exit", "field-retired", "race-hazard-ahead" })
                Assert.IsTrue(load.Allows(t, t == "race-hazard-ahead" ? 7 : 4, now, out string why), t + ": " + why);
            Assert.IsFalse(load.Allows("field-topspeed", 4, now, out _, now.AddSeconds(-30)));
            Assert.IsTrue(load.Allows("field-topspeed", 4, now, out _, now.AddSeconds(-61)), "Rob 24.11.: Topspeed kommt in jedem Rennen zweimal");
            Assert.IsTrue(load.Allows("field-topspeed", 4, now.AddSeconds(80), out _), "nach einer ruhigen Weile wieder");
        }

        [Test]
        public void Finish_call_leaves_the_podium_and_the_own_best_lap_to_the_debrief()
        {
            // RaceRoom Mantorp 23.12.: Sieger, Zweiter, Dritter und Robs beste Runde kamen in 63 s zweimal.
            GameStateData State(SessionPhase phase)
            {
                var gs = new GameStateData(T.Ticks) { carClass = new CarData.CarClass() };
                var s = gs.SessionData; s.SessionId = 54; s.SessionType = SessionType.Race; s.SessionPhase = phase;
                s.ClassPosition = s.OverallPosition = 15; s.SessionStartClassPosition = 14; s.PlayerLapTimeSessionBest = 49.415f;
                gs.OpponentData["a"] = new OpponentData { DriverRawName = "Szymon Grad", CanUseName = true, ClassPosition = 1, IsActive = true };
                return gs;
            }
            foreach (bool debrief in new[] { true, false })
            {
                string text = new LapWatch { DebriefFollows = debrief }.Evaluate(State(SessionPhase.Green), State(SessionPhase.Finished), -1, -1, false);
                StringAssert.StartsWith("Im Ziel! Platz 15.", text);
                Assert.AreEqual(!debrief, text.Contains("49,415"), text);
                Assert.AreEqual(!debrief, text.Contains("Szymon Grad"), text);
            }
            Assert.IsTrue(RadioPlayback.Protected("race-finish"), "nur eine bestätigte Gefahr schneidet die Zielansage ab");
            Assert.AreEqual("Im Ziel! Platz 15.", RaceRadioLanguage.FinishShort(State(SessionPhase.Finished).SessionData));
            Assert.IsFalse(InterruptedRadio.Resumable("race-finish", TeamMember.Mik, "Im Ziel! Platz 15. Das Rennen ist vorbei, gut gemacht."));
            Assert.IsFalse(InterruptedRadio.Resumable("race-end", TeamMember.Mik, "Zeit abgelaufen. Diese Runde noch, dann die Schlussrunde."));
        }

        [Test]
        public void Lap_countdown_only_depends_on_the_place_when_it_names_one()
        {
            Assert.IsFalse(LapWatch.NamesPlace("Zeit abgelaufen. Diese Runde noch, dann die Schlussrunde."));
            Assert.IsFalse(LapWatch.NamesPlace("Time's up. This lap, then the final lap."));
            Assert.IsFalse(LapWatch.NamesPlace("Tiempo cumplido. Esta vuelta y luego la final."));
            foreach (string t in new[] { "Vorletzte Runde, Platz 17.", "Letzte Runde! Klassenplatz 3.", "Last lap! P5.", "¡Última vuelta! P5 en tu clase.", "Du führst, jetzt konzentriert." })
                Assert.IsTrue(LapWatch.NamesPlace(t), t);
            Assert.IsTrue(RadioPlayback.MentionsLastLap("Rob, letzte Runde, los!")); Assert.IsTrue(RadioPlayback.MentionsLastLap("¡Última vuelta!"));
            Assert.IsTrue(RadioPlayback.MentionsLastLap("Last lap, everything now!"));
            Assert.IsFalse(RadioPlayback.MentionsLastLap("Vorletzte Runde, Platz 17.")); Assert.IsFalse(RadioPlayback.MentionsLastLap("Penúltima vuelta."));
        }

        [Test]
        public void In_a_close_fight_no_routine_report_blocks_the_fight()
        {
            // RaceRoom Mantorp 23.12.2026: Der Sektorvergleich wartete viermal auf einen Wetterbericht, der gar keine Daten hatte.
            var a = new RadioArbiter();
            a.Note("weather", RadioTier.Routine, T.AddSeconds(-90), T);
            Assert.IsTrue(a.ShouldYield("battle-sector", RadioTier.Fight, T, T, out _), "mit Luft darf die lange fällige Routine zuerst");
            RadioVariants.Brief = true;
            Assert.IsFalse(a.ShouldYield("battle-sector", RadioTier.Fight, T, T, out _));
            a.Note("position", RadioTier.OwnRace, T, T);
            Assert.IsTrue(a.ShouldYield("battle-sector", RadioTier.Fight, T, T, out string to)); Assert.AreEqual("position", to);
        }

        [Test]
        public void Pit_and_retirement_news_wait_until_ben_has_finished()
        {
            foreach (string t in new[] { "field-pit", "field-pit-exit", "field-retired", "field-left", "field-dq" })
            {
                Assert.IsFalse(CrewSpeechPolicy.CutsRunningCrew(TeamMember.Sara, true, 5, t), t);
                Assert.GreaterOrEqual(CrewSpeechPolicy.LifetimeSeconds(true, 5, t), 20, t + " darf dabei nicht verfallen");
            }
            Assert.IsTrue(CrewSpeechPolicy.CutsRunningCrew(TeamMember.Sara, true, 7, "race-hazard-ahead"), "Gefahr sofort");
            Assert.IsFalse(CrewSpeechPolicy.CutsRunningCrew(TeamMember.Ben, true, 7, "position"), "Rob 17.11.: Ben und Mik fallen niemandem ins Wort");
            Assert.AreEqual(CrewSpeechPolicy.LifetimeSeconds(true, 5), CrewSpeechPolicy.LifetimeSeconds(true, 5, "position"));
        }

        [Test]
        public void An_interrupted_call_continues_with_the_missing_part_only()
        {
            const string text = "Der Sprit reicht bis ins Ziel. Die Reifen vorn links bauen langsam ab. Bleib in den schnellen Kurven etwas sanfter am Lenkrad.";
            Assert.AreEqual(text, InterruptedRadio.Remaining(text, .5, 10), "gerade erst begonnen: ganz");
            Assert.AreEqual("Die Reifen vorn links bauen langsam ab. Bleib in den schnellen Kurven etwas sanfter am Lenkrad.", InterruptedRadio.Remaining(text, 4, 10));
            Assert.AreEqual("Bleib in den schnellen Kurven etwas sanfter am Lenkrad.", InterruptedRadio.Remaining(text, 7, 10));
            Assert.AreEqual(text, InterruptedRadio.Remaining(text, 0, 0), "Länge unbekannt: ganz");
            Assert.AreEqual("Noch 3,5 Liter.", InterruptedRadio.Remaining("Alles gut. Noch 3,5 Liter.", 6, 10), "Dezimalzahlen sind kein Satzende");

            var r = new InterruptedRadio();
            r.Note(TeamMember.Ben, text, "strategy", T); r.Shorten(text, 7, 10);
            string resumed = r.TryTake(T.AddSeconds(3), true, out _, out _);
            StringAssert.EndsWith("Bleib in den schnellen Kurven etwas sanfter am Lenkrad.", resumed);
            StringAssert.DoesNotContain("Sprit", resumed);

            r = new InterruptedRadio();
            r.Note(TeamMember.Ben, "Der Sprit reicht locker bis ins Ziel, alles gut. Weiter so.", "strategy", T);
            r.Shorten("Der Sprit reicht locker bis ins Ziel, alles gut. Weiter so.", 9.5, 10);
            Assert.IsNull(r.TryTake(T.AddSeconds(3), true, out _, out _), "zwei Wörter Rest lohnen keinen zweiten Funkspruch");
        }
    }
}
