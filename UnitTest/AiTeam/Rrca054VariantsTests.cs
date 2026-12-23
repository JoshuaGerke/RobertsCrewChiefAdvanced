using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.54, Paket C: mehr Abwechslung. Gezählt in Robs Fahrten vom 21.12.2026: „Motor-Schadenswert …“ 13-mal, „In deiner Klasse:“ 13-mal,
    /// „Das ist (Name).“ 12-mal, „Bremsen noch kalt.“ 7-mal, Sektorbestzeiten endeten immer mit „… schneller.“.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca054VariantsTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 21, 18, 20, 0, DateTimeKind.Utc);
        private static readonly string[] Folders =
        {
            "cold_tyres_all_round", "cold_front_tyres", "cold_rear_tyres", "cold_left_tyres", "cold_right_tyres", "hot_tyres_all_round", "hot_front_tyres",
            "hot_rear_tyres", "hot_left_tyres", "hot_right_tyres", "hot_left_front_tyre", "hot_right_front_tyre", "hot_left_rear_tyre", "hot_right_rear_tyre",
            "good_tyre_temps", "cold_brakes_all_round", "cold_front_brakes", "cold_rear_brakes", "hot_brakes_all_round", "hot_front_brakes", "hot_rear_brakes",
            "cooking_brakes_all_round", "good_brake_temps"
        };
        private bool wasDeterministic, wasBrief; private string wasLanguage;

        [SetUp]
        public void SetUp()
        {
            wasDeterministic = RadioVariants.Deterministic; wasBrief = RadioVariants.Brief; wasLanguage = RadioLanguage.Current;
            RadioVariants.Deterministic = false; RadioVariants.Brief = false; RadioLanguage.Current = RadioLanguage.German;
            RadioVariants.Seed(54); PhraseMemory.Clear(); RaceRadioLanguage.ResetClassTag();
        }

        [TearDown]
        public void TearDown()
        {
            RadioVariants.Deterministic = wasDeterministic; RadioVariants.Brief = wasBrief; RadioLanguage.Current = wasLanguage;
            PhraseMemory.Clear(); RaceRadioLanguage.ResetClassTag();
        }

        [TestCase("de")] [TestCase("en")] [TestCase("es")]
        public void Every_temperature_state_has_eight_clean_wordings(string language)
        {
            RadioLanguage.Current = language;
            foreach (string folder in Folders)
            {
                var options = TemperaturePhrases.Options(folder);
                Assert.IsNotNull(options, folder);
                Assert.GreaterOrEqual(options.Distinct().Count(), RadioVariants.Frequent, folder);
                foreach (string line in options)
                {
                    StringAssert.EndsWith(".", line, folder);
                    Assert.IsTrue(char.IsUpper(line[0]) || line[0] == '¡', folder + ": " + line);
                    Assert.LessOrEqual(line.Length, 100, folder + ": " + line);
                    StringAssert.DoesNotContain("  ", line);
                }
            }
            Assert.IsNull(TemperaturePhrases.Options("something_else"));
        }

        [Test]
        public void Eight_cold_brake_messages_do_not_repeat_a_sentence()
        {
            var heard = Enumerable.Range(0, 8).Select(i =>
            {
                string line = LiveWarningDispatcher.TemperatureLine(new[] { "tyre_monitor/cold_brakes_all_round" });
                PhraseMemory.NoteSpoken(TeamMember.Mik, line, DateTime.UtcNow);
                return line;
            }).ToList();
            Assert.GreaterOrEqual(heard.Distinct().Count(), 7, string.Join(" | ", heard));
        }

        [Test]
        public void The_same_temperature_state_is_not_reported_again_within_minutes()
        {
            Assert.AreEqual(TimeSpan.FromMinutes(5), TemperaturePhrases.RepeatAfter("cold_brakes_all_round"));
            Assert.AreEqual(TimeSpan.FromMinutes(2), TemperaturePhrases.RepeatAfter("cooking_brakes_all_round"), "Hitze ist eine Warnung");
            TemperaturePhrases.Line(new[] { "tyre_monitor/cold_front_tyres", "tyre_monitor/hot_rear_brakes" }, out string key);
            Assert.AreEqual("cold_front_tyres+hot_rear_brakes", key);
        }

        private static GameStateData Damaged(float engine)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 54; s.SessionData.SessionType = SessionType.Practice; s.SessionData.SessionPhase = SessionPhase.Green;
            s.CarDamageData.DamageEnabled = true; s.CarDamageData.EngineDamagePercent = engine;
            return s;
        }

        private static ObservedRaceCall Tick(NumericDamageWatch w, LiveWarningDispatcher o, GameStateData s, double seconds)
        {
            DateTime now = T.AddSeconds(seconds); s.Now = now; s.SourceTelemetryUtc = now;
            w.Observe(s, now, o); o.Observe(s, now);
            var call = o.Take(s, now, false, m => true);
            call?.MarkPlaybackStarted(now);
            return call;
        }

        [Test]
        public void Creeping_engine_wear_is_not_thirteen_damage_warnings()
        {
            // AMS2 21.12.: ein Punkt alle drei Minuten über 38 Minuten, Schadensstufe „keine“.
            var s = Damaged(0); var w = new NumericDamageWatch(); var o = new LiveWarningDispatcher(); var heard = new List<string>();
            for (int second = 0; second <= 38 * 60; second += 5)
            {
                s.CarDamageData.EngineDamagePercent = second / 180f;
                var call = Tick(w, o, s, second);
                if (call != null) heard.Add(call.Text);
            }
            Assert.AreEqual(1, heard.Count, string.Join(" | ", heard));
            StringAssert.Contains("10,", heard[0], "erst an der Zehn-Prozent-Marke");
        }

        [Test]
        public void An_engine_hit_or_a_fast_rise_is_still_reported()
        {
            var s = Damaged(3); var w = new NumericDamageWatch(); var o = new LiveWarningDispatcher();
            Assert.IsNull(Tick(w, o, s, 0));
            s.CarDamageData.EngineDamagePercent = 5; var hit = Tick(w, o, s, 1);
            Assert.IsNotNull(hit, "Sprung"); StringAssert.Contains("5,0", hit.Text);
            string found = null;
            for (int second = 60; second <= 120 && found == null; second += 2)
            {
                s.CarDamageData.EngineDamagePercent = 5 + (second - 58) / 20f;
                found = Tick(w, o, s, second)?.Text;
            }
            Assert.IsNotNull(found, "ein Punkt in 20 Sekunden ist kein Verschleiß");
        }

        [Test]
        public void Hazard_names_vary_between_drivers_but_stay_fixed_for_one_driver()
        {
            var names = new[] { "PolleteBMX", "Nick Heidfeld", "Zoran Musalov", "Keller", "Stefan Vimozahr", "Patrick Stoop", "Kamil Koniszewski", "Leon de Montepinar" };
            foreach (string n in names)
            {
                Assert.AreEqual(RaceTrafficWatch.NameClipText(n), RaceTrafficWatch.NameClipText(n), "vorbereiteter Clip muss passen");
                StringAssert.Contains(n, RaceTrafficWatch.NameClipText(n));
            }
            Assert.GreaterOrEqual(names.Select(n => RaceTrafficWatch.NameClipText(n).Replace(n, "#")).Distinct().Count(), 3);
        }

        [Test]
        public void Sector_gain_is_not_always_the_same_ending()
        {
            var seen = Enumerable.Range(0, 60).Select(_ => SessionBestPhrases.Gain(.226f)).Distinct().ToList();
            Assert.GreaterOrEqual(seen.Count, RadioVariants.Minimum, string.Join(" | ", seen));
            Assert.IsTrue(seen.All(s => s.Contains("0,226") || s.ToLowerInvariant().Contains("gut zwei zehntel")), string.Join(" | ", seen));
        }

        [TestCase(.226f, "gut zwei Zehntel")] [TestCase(.2f, "zwei Zehntel")] [TestCase(.28f, "knapp drei Zehntel")] [TestCase(.5f, "eine halbe Sekunde")]
        [TestCase(.04f, null)] [TestCase(1.2f, null)]
        public void Tenths_are_rounded_the_way_people_say_them(float gain, string expected) => Assert.AreEqual(expected, SessionBestPhrases.Tenths(gain));

        [Test]
        public void Class_prefix_is_heard_once_per_call_and_not_every_minute()
        {
            // Daytona 21.12., 21:09:51Z.
            const string text = "In deiner Klasse: Nach hinten auf Zoran Musalov: ungefähr 0,9 Sekunden. In deiner Klasse: Nach vorne sind es ungefähr 0,3 Sekunden auf Jean Paul.";
            string first = RaceRadioLanguage.ThinClassTag(text, T);
            StringAssert.StartsWith("In deiner Klasse: Nach hinten", first);
            Assert.AreEqual(0, first.LastIndexOf("In deiner Klasse: ", StringComparison.Ordinal));
            StringAssert.Contains("Sekunden. Nach vorne sind es ungefähr 0,3", first);
            Assert.AreEqual(first, RaceRadioLanguage.ThinClassTag(first, T), "ein zweiter Versuch ändert nichts");
            RaceRadioLanguage.NoteClassTag(first, T);
            StringAssert.StartsWith("Nach hinten auf", RaceRadioLanguage.ThinClassTag(text, T.AddMinutes(1)));
            StringAssert.StartsWith("In deiner Klasse: ", RaceRadioLanguage.ThinClassTag(text, T.AddMinutes(5)));
            Assert.IsNull(RaceRadioLanguage.ThinClassTag(null, T));
        }

        [Test]
        public void Class_place_keeps_its_number_in_both_wordings()
        {
            var seen = new[] { "Jetzt auf Position 5 in deiner Klasse.", "Du liegst jetzt auf Position 5 in deiner Klasse." }.Select(t => RaceRadioLanguage.ThinClassTag(t, T)).ToList();
            foreach (string s in seen) Assert.IsTrue(s.Contains("Position 5 in deiner Klasse") || s.Contains("Klassenplatz 5"), s);
        }

        [Test]
        public void In_a_close_fight_only_the_shorter_half_is_used()
        {
            var options = new[] { "Kurz.", "Auch kurz.", "Ein mittlerer Satz.", "Ein deutlich längerer Satz mit Zusatz.", "Noch ein sehr viel längerer Satz mit noch mehr Zusatz.", "Der mit Abstand allerlängste Satz mit wirklich sehr viel Zusatz darin." };
            RadioVariants.Brief = true;
            var brief = Enumerable.Range(0, 40).Select(_ => RadioVariants.Pick("brief-test", options)).Distinct().ToList();
            Assert.LessOrEqual(brief.Count, 5); CollectionAssert.DoesNotContain(brief, options[5]);
            Assert.Greater(brief.Count, 1, "auch im Zweikampf Abwechslung");
            RadioVariants.Brief = false; RadioVariants.Seed(1);
            Assert.AreEqual(6, Enumerable.Range(0, 80).Select(_ => RadioVariants.Pick("brief-test", options)).Distinct().Count());
        }
    }
}
