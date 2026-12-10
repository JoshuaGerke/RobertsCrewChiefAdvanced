using System;
using System.Collections.Generic;
using System.IO;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.52, iRacing 08./09.12.2026: Knockhill, Montreal (Training/Quali) und Le Mans Bugatti (Super Formula Lights, Quali + Rennen).
    /// Belegt mit den Konsolen-Logs, Gesprächslogs und den IBT-Dateien derselben Sessions.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca052LeMansTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 9, 22, 0, 0, DateTimeKind.Utc);
        private string wasLanguage;
        private bool wasDeterministic;

        [SetUp]
        public void SetUp()
        {
            wasLanguage = RadioLanguage.Current; RadioLanguage.Current = RadioLanguage.German;
            wasDeterministic = RadioVariants.Deterministic; RadioVariants.Deterministic = true;
            IncidentWatch.LastGenericPenaltyUtc = DateTime.MinValue; NativeRaceControl.LastServedUtc = DateTime.MinValue;
            TimeLeftWatch.ResetMentions();
        }

        [TearDown]
        public void TearDown()
        {
            RadioLanguage.Current = wasLanguage; RadioVariants.Deterministic = wasDeterministic;
            IncidentWatch.LastGenericPenaltyUtc = DateTime.MinValue; NativeRaceControl.LastServedUtc = DateTime.MinValue;
            TimeLeftWatch.ResetMentions();
        }

        private static GameStateData Driving(SessionType type, SessionPhase phase = SessionPhase.Green, int id = 5)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = id; s.SessionData.SessionType = type; s.SessionData.SessionPhase = phase;
            s.SessionData.TrackDefinition = new TrackDefinition("Circuit des 24 Heures du Mans - Bugatti", 4185f);
            s.PositionAndMotionData.CarSpeed = 150 / 3.6f;
            s.CarDamageData = new CarDamageData { DamageEnabled = true };
            return s;
        }

        // ---------- Strafen ----------

        [TestCase(RadioLanguage.German, "Slow-down-Strafe")]
        [TestCase(RadioLanguage.English, "slow-down penalty")]
        [TestCase(RadioLanguage.Spanish, "slow-down")]
        public void Slow_down_penalty_is_one_clean_sentence_with_a_separate_instruction(string language, string noun)
        {
            // Montreal 08.12.: „Wir haben eine Slow-down-Strafe; reduziere das Tempo entsprechend der Spielanzeige bekommen.“
            RadioLanguage.Current = language;
            var watch = new IncidentWatch();
            var quiet = Driving(SessionType.Race);
            var flagged = Driving(SessionType.Race); flagged.PenaltiesData.HasSlowDown = true; flagged.PenaltiesData.NumOutstandingPenalties = 1;
            watch.Evaluate(quiet, flagged, T, false);
            var said = watch.Evaluate(flagged, flagged, T.AddSeconds(2.5), false);
            Assert.AreEqual(1, said.Count, "steht 2 s an: Slow-down gilt");
            string text = said[0].Value;
            StringAssert.Contains(noun, text);
            StringAssert.DoesNotContain(";", text, "keine Anweisung im Strafnamen");
            StringAssert.DoesNotContain("Spielanzeige bekommen", text);
        }

        [Test]
        public void Slow_down_cleared_in_practice_is_not_announced_as_served()
        {
            // Montreal 08.12. (Training): sechsmal Slow-down und jedes Mal gleich „Strafe erledigt“.
            var watch = new IncidentWatch();
            var quiet = Driving(SessionType.Practice);
            var flagged = Driving(SessionType.Practice); flagged.PenaltiesData.HasSlowDown = true; flagged.PenaltiesData.NumOutstandingPenalties = 1;
            watch.Evaluate(quiet, flagged, T, false);
            Assert.AreEqual(1, watch.Evaluate(flagged, flagged, T.AddSeconds(2.5), false).Count);
            var after = watch.Evaluate(flagged, quiet, T.AddSeconds(9), false);
            Assert.AreEqual(0, after.Count, "kein „Strafe erledigt“ im Training");
        }

        [Test]
        public void Penalty_vanishing_with_the_session_switch_is_not_served()
        {
            // Le Mans 09.12.: Training endet (Beendet), Quali beginnt grün – die Strafe war weg, Ben: „Strafe abgesessen“.
            var before = new PenatiesData { NumOutstandingPenalties = 1 };
            var now = new PenatiesData { NumOutstandingPenalties = 0 };
            var ended = Driving(SessionType.Qualify, SessionPhase.Finished);
            var green = Driving(SessionType.Qualify, SessionPhase.Green);
            Assert.IsFalse(IncidentWatch.PenaltyServed(before, now, green, ended), "Sessionwechsel");
            Assert.IsTrue(IncidentWatch.PenaltyServed(before, now, green, Driving(SessionType.Qualify)), "auf der Strecke abgesessen");
        }

        // ---------- Namen, Begrüßung, Restzeit ----------

        [TestCase("Francisco Matos3", "Francisco Matos")]
        [TestCase("Carter Kerr2", "Carter Kerr")]
        [TestCase("Antonino Sammito4797", "Antonino Sammito")]
        [TestCase("R2", "R2")]
        public void Rival_names_lose_the_iracing_duplicate_digit(string raw, string spoken)
        {
            Assert.AreEqual(spoken, RadioPhraseCatalog.SafeRivalName(raw));
        }

        [Test]
        public void Second_greeting_path_waits_for_the_first()
        {
            // Le Mans 09.12. (Quali): Menü-Begrüßung und Sitzungsbriefing kurz nacheinander – zweimal „Willkommen zur Quali“.
            Assert.IsTrue(AiTeamService.GreetingWindowBlocks(T, "qualify", "race", T.AddSeconds(10)), "20 s gar keine zweite Begrüßung");
            Assert.IsTrue(AiTeamService.GreetingWindowBlocks(T, "qualify", "qualify", T.AddMinutes(2)), "dieselbe Sitzung 3 min nicht");
            Assert.IsFalse(AiTeamService.GreetingWindowBlocks(T, "qualify", "race", T.AddSeconds(30)), "neue Sitzungsart darf");
            Assert.IsFalse(AiTeamService.GreetingWindowBlocks(T, "qualify", "qualify", T.AddMinutes(4)));
            Assert.IsFalse(AiTeamService.GreetingWindowBlocks(DateTime.MinValue, null, "qualify", T));
        }

        [Test]
        public void Time_left_is_mentioned_at_most_every_three_minutes_across_all_paths()
        {
            // Le Mans 09.12.: „noch 15“, „noch 14“, „noch 13“, „noch 13“, „noch 12 Minuten“ binnen drei Minuten.
            var gs = Driving(SessionType.Race);
            gs.SessionData.SessionHasFixedTime = true; gs.SessionData.SessionTimeRemaining = 15 * 60 + 30; gs.SessionData.SessionTotalRunTime = 30 * 60;
            gs.SessionData.ClassPosition = 11;
            var ctx = new RaceDataContext { GameState = gs, NowUtc = T, LastTelemetryUtc = T };
            string first = AiRadioSchedule.Compose("progress", ctx);
            StringAssert.Contains("15", first);
            StringAssert.Contains("15", AiRadioSchedule.Compose("progress", ctx), "nur Zusammenstellen sperrt nichts");
            TimeLeftWatch.NoteSpoken(first, T);
            ctx.NowUtc = T.AddSeconds(60); gs.SessionData.SessionTimeRemaining = 14 * 60 + 30;
            Assert.IsNull(AiRadioSchedule.Compose("progress", ctx), "eine Minute nach der gesprochenen Restzeit keine Uhr");
            string status = AiRadioSchedule.Compose("status", ctx);
            Assert.IsNotNull(status, "der Status bleibt, nur ohne Uhr");
            StringAssert.DoesNotContain("Minute", status);
            ctx.NowUtc = T.AddSeconds(175); gs.SessionData.SessionTimeRemaining = 12 * 60 + 30;
            StringAssert.Contains("12", AiRadioSchedule.Compose("progress", ctx));
        }

        [TestCase("Noch 10 Minuten. Du liegst auf Platz 4.", true)]
        [TestCase("Zwei Minuten auf der Uhr. Volle Konzentration, Platz 4.", true)]
        [TestCase("Two minutes left. P4, bring it home clean.", true)]
        [TestCase("Quedan unos 12 minutos en el reloj.", true)]
        [TestCase("Abstand nach vorn 1,2 Sekunden.", false)]
        public void Spoken_time_marks_block_the_routine_clock(string spoken, bool blocks)
        {
            TimeLeftWatch.NoteSpoken(spoken, T);
            Assert.AreEqual(!blocks, TimeLeftWatch.MentionAllowed(T.AddSeconds(30)));
            Assert.IsTrue(TimeLeftWatch.MentionAllowed(T.AddSeconds(TimeLeftWatch.MentionSpacingSeconds)));
        }

        // ---------- Nachreichen ----------

        [Test]
        public void Interrupted_holding_line_is_dropped_once_the_same_member_moved_on()
        {
            // Knockhill 08.12.: „Das hat gerumst. Ich prüf das Auto.“ (vom Spotter abgebrochen) → Befund → „Noch mal von eben: Das hat gerumst.“
            var radio = new InterruptedRadio();
            radio.Note(TeamMember.Mik, "Das hat gerumst, ich prüfe jetzt das Auto für dich.", "damage", T);
            radio.Spoke(TeamMember.Mik, "Nur optionale Reparatur gemeldet: Das Auto fährt, kann aber Zeit verlieren.", T.AddSeconds(4));
            Assert.IsNull(radio.TryTake(T.AddSeconds(14), true, out _, out _), "überholt");

            radio.Note(TeamMember.Mik, "Das hat gerumst, ich prüfe jetzt das Auto für dich.", "damage", T.AddSeconds(20));
            radio.Spoke(TeamMember.Ben, "Ärgerlich, ich weiß. Jetzt einfach sauber weiterfahren.", T.AddSeconds(22));
            StringAssert.Contains("gerumst", radio.TryTake(T.AddSeconds(24), true, out var who, out _), "ein anderer Funker ersetzt Miks Meldung nicht");
            Assert.AreEqual(TeamMember.Mik, who);
        }

        [TestCase("Wer hat denn aktuell die schnellste Zeit gefahren?")]
        [TestCase("Who has the fastest lap right now?")]
        [TestCase("¿Quién tiene el mejor tiempo?")]
        public void Field_best_questions_get_the_field_picture(string question)
        {
            // Montreal 08.12.: ohne Werkzeug nannte Ben eine Boxenrunde (2:51,308) statt der Feldbestzeit 1:45,860.
            Assert.IsTrue(AiTeamService.NeedsTools(question, null));
        }

        // ---------- Bilanz ----------

        [Test]
        public void Quali_debrief_uses_the_measured_lap_when_the_field_has_none()
        {
            // Le Mans 09.12. (Lone Qualify): 1:31,666 sauber gefahren, Bilanz: „Eine gezeitete Runde hatten wir nicht.“
            var rob = new FieldCarView { Name = "Rob", Place = 1, PlaceClass = 1, BestLap = float.NaN, FastestAnyLap = float.NaN, IsPlayer = true, Motion = CarMotion.Normal, InPit = true };
            var v = new FieldView { Utc = T, Sim = "iRacing", Track = "Le Mans Bugatti", Session = FieldSession.Qualify, Phase = FieldPhase.Checkered, TimedSession = true,
                TimeRemaining = 0, Cars = new List<FieldCarView> { rob }, Player = rob, RaceMinutes = new[] { -1, -1, -1 }, RaceLaps = new[] { -1, -1, -1 }, TrackLength = 4185f };
            string text = SessionDebrief.Compose(v, "Rob", 1.2f, 3, 0, float.NaN, null, float.NaN, 91.666f);
            StringAssert.Contains("1:31,666", text);
            StringAssert.DoesNotContain("hatten wir nicht", text);
            StringAssert.DoesNotContain("gestrichen", text, "ob iRacing sie gewertet hat, wissen wir nicht");
        }

        // ---------- Verbrauch und Satz-Speicher ----------

        [TestCase("Grün, Grün, Grün!", true)]
        [TestCase("Box, Box.", true)]
        [TestCase("Frei.", true)]
        [TestCase("Abstand nach vorn 1,2 Sekunden.", false)]
        [TestCase("Noch zwei Minuten. Platz 4, jetzt alles sauber nach Hause.", false)]
        [TestCase("", false)]
        public void Only_short_fixed_phrases_go_to_the_phrase_cache(string text, bool cacheable)
        {
            Assert.AreEqual(cacheable, TtsPhraseCache.Cacheable(text));
        }

        [Test]
        public void Phrase_cache_returns_the_same_audio_per_voice_and_language()
        {
            string folder = Path.Combine(Path.GetTempPath(), "rrca052-tts-" + Guid.NewGuid().ToString("N"));
            TtsPhraseCache.FolderOverride = folder;
            try
            {
                string de = TtsPhraseCache.Key("ben", "eleven_flash_v2_5", "de", "Box, Box."), en = TtsPhraseCache.Key("ben", "eleven_flash_v2_5", "en", "Box, Box.");
                Assert.AreNotEqual(de, en, "andere Funksprache, anderer Eintrag");
                Assert.IsNull(TtsPhraseCache.TryGet(de));
                TtsPhraseCache.Put(de, new byte[] { 1, 2, 3, 4 });
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, TtsPhraseCache.TryGet(de));
                Assert.IsNull(TtsPhraseCache.TryGet(en));
            }
            finally { TtsPhraseCache.FolderOverride = null; try { Directory.Delete(folder, true); } catch (Exception) { } }
        }

        [Test]
        public void Usage_is_counted_per_session_written_to_csv_and_summed()
        {
            string folder = Path.Combine(Path.GetTempPath(), "rrca052-usage-" + Guid.NewGuid().ToString("N"));
            CrewUsage.FolderOverride = folder; CrewUsage.ResetForTests();
            try
            {
                Assert.AreEqual(.5, CrewUsage.CreditFactor("eleven_flash_v2_5"));
                Assert.AreEqual(1.0, CrewUsage.CreditFactor("eleven_multilingual_v2"));
                var start = DateTime.UtcNow;
                CrewUsage.Observe("iRacing", "Le Mans", "Qualify", 3, start);
                CrewUsage.AddTts("eleven_flash_v2_5", new string('a', 100), false);
                CrewUsage.AddTts("eleven_flash_v2_5", "Box, Box.", true);
                CrewUsage.AddChat(new Newtonsoft.Json.Linq.JObject { ["prompt_tokens"] = 1000, ["completion_tokens"] = 50, ["cost"] = 0.0012 });
                var lines = CrewUsage.ReportLines(CrewUsage.For("Qualify"));
                StringAssert.Contains("100 Zeichen", lines[0]);
                StringAssert.Contains("50 Credits", lines[0]);
                StringAssert.Contains("9 Zeichen gespart", lines[0]);
                StringAssert.Contains("1000 Prompt", lines[1]);
                CrewUsage.Observe("iRacing", "Le Mans", "Race", 3, start.AddMinutes(20)); // Quali und Rennen teilen in iRacing die SessionId
                Assert.IsTrue(File.Exists(CrewUsage.CsvPath));
                StringAssert.Contains("Qualify;100;9;50.0;1;1;1;1000;50;0.0012", File.ReadAllText(CrewUsage.CsvPath));
                CrewUsage.AddTts("eleven_multilingual_v2", new string('b', 40), false);
                CrewUsage.Totals(DateTime.Now, out var today, out var month);
                Assert.AreEqual(140, today.ElChars); Assert.AreEqual(90, month.ElCredits, 1e-9);
                StringAssert.Contains("50 Credits", CrewUsage.ReportLines(CrewUsage.For("Qualify"))[0], "Funkbilanz der Quali nach dem Wechsel");
            }
            finally { CrewUsage.FolderOverride = null; CrewUsage.ResetForTests(); try { Directory.Delete(folder, true); } catch (Exception) { } }
        }

        [Test]
        public void Elevenlabs_plan_warns_below_ten_percent()
        {
            var s = CrewUsage.ParseSubscription("{\"character_count\":95500,\"character_limit\":100000,\"next_character_count_reset_unix\":1797897600}", T);
            Assert.AreEqual(4500, s.Left);
            Assert.IsTrue(s.Low);
            Assert.AreEqual(new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc), s.ResetUtc.Date);
            Assert.IsFalse(CrewUsage.ParseSubscription("{\"character_count\":10000,\"character_limit\":100000}", T).Low);
        }

        // ---------- Live-Diagnose ----------

        [Test]
        public void Live_diagnostics_is_on_by_default_and_remembers_the_choice()
        {
            if (DataFiles.IsolatedRoot == null) Assert.Ignore("nur mit isoliertem Datenordner (RCCA_DATA_ROOT)");
            string flag = Path.Combine(LiveDiagnostics.DefaultFolder, LiveDiagnostics.OffFlagName);
            try
            {
                if (File.Exists(flag)) File.Delete(flag);
                Assert.IsTrue(LiveDiagnostics.AutoStartWanted, "Standard: an");
                LiveDiagnostics.Remember(false);
                Assert.IsFalse(LiveDiagnostics.AutoStartWanted, "Rob hat sie ausgeschaltet");
                Assert.IsNull(LiveDiagnostics.AutoStart());
                LiveDiagnostics.Remember(true);
                Assert.IsTrue(LiveDiagnostics.AutoStartWanted);
            }
            finally { if (File.Exists(flag)) File.Delete(flag); }
        }
    }
}
