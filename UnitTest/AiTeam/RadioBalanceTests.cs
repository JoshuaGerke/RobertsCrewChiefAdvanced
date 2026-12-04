using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CrewChiefV4.AiTeam;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Funkbilanz aus echten Aufnahmen (Rob 04.12.: „wir basteln seit Wochen daran herum“): die Rennen mit 0.38 vom 25.11. (AMS2 Oulton
    /// Park, RaceRoom Hockenheim) gegen 0.45 in Buenos Aires. Die Aufnahmen liegen gekürzt unter Data/funkbilanz (ohne Funktexte, ohne
    /// Gegnerkennungen). Fällt eine Kategorie gegenüber 0.38 auf weniger als die Hälfte, steht das in der Bilanz.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class RadioBalanceTests
    {
        internal static IEnumerable<string> Recording(string name)
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            string rel = Path.Combine("UnitTest", "AiTeam", "Data", "funkbilanz", name + ".jsonl.gz");
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, rel))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Aufnahme fehlt: " + rel);
            using (var file = File.OpenRead(Path.Combine(dir.FullName, rel)))
            using (var gz = new GZipStream(file, CompressionMode.Decompress))
            using (var reader = new StreamReader(gz, Encoding.UTF8))
            {
                var lines = new List<string>();
                string line;
                while ((line = reader.ReadLine()) != null) lines.Add(line);
                return lines;
            }
        }

        private static RadioBalance Load(string name) => RadioBalance.FromLines(Recording(name));

        private static string Table(RadioBalance b) =>
            string.Join("; ", b.SpokenAll.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + (p.Value / b.GreenMinutes).ToString("0.000",
                System.Globalization.CultureInfo.InvariantCulture)));

        [Test]
        public void Baseline_matches_the_recorded_0_38_races()
        {
            var races = new[] { ("038-ams2-oulton-race", "AMS2"), ("038-r3e-hockenheim-race", "R3E") };
            foreach (var (name, _) in races) { var b = Load(name); TestContext.Out.WriteLine(name + ": " + b.GreenMinutes.ToString("0.00") + " min; " + Table(b)); }
            foreach (var (name, sim) in races)
            {
                var b = Load(name);
                Assert.AreEqual("Race", b.SessionType, name);
                Assert.AreEqual(sim, RadioBalance.Sim(b.Game), name);
                var baseline = RadioBalance.BaselineFor(b.Game);
                foreach (var pair in b.SpokenAll)
                {
                    Assert.IsTrue(baseline.ContainsKey(pair.Key), name + ": " + pair.Key + " fehlt in der Vergleichstabelle");
                    Assert.AreEqual(baseline[pair.Key], pair.Value / b.GreenMinutes, .01, name + ": " + pair.Key);
                }
                CollectionAssert.IsEmpty(b.DropsAgainst(baseline), name + " gegen sich selbst");
            }
        }

        [Test]
        public void Buenos_Aires_with_0_45_shows_where_the_crew_fell_below_0_38()
        {
            var b = Load("045-ams2-buenosaires-race");
            TestContext.Out.WriteLine(b.Report());
            Assert.AreEqual("AMS2", RadioBalance.Sim(b.Game));
            Assert.Greater(b.GreenMinutes, 7);
            var drops = b.DropsAgainst(RadioBalance.BaselineFor(b.Game));
            CollectionAssert.Contains(drops, RadioBalance.SafetyCategory, "Sara sagte 0.45 deutlich weniger zu Gefahren als 0.38");
            StringAssert.Contains("Deutlich unter 0.38", b.Report());
            StringAssert.Contains("Startphase: nur das Nötigste", b.Report(), "der verschluckte Absturz 5 → 15 steht in der Bilanz");
        }

        [Test]
        public void Signals_show_that_AMS2_gives_no_surface_and_no_lap_count_to_Crew_Chief()
        {
            var b = Load("045-ams2-buenosaires-race");
            string signals = string.Join("\n", b.SignalLines());
            TestContext.Out.WriteLine(signals);
            StringAssert.Contains("Crew Chief kennt die Distanz nicht, RRCA nimmt die der Sim", signals);
            StringAssert.Contains("Untergrund (neben der Strecke) von Crew Chief: nein; eigene Messung hat Ausritte gesehen: ja", signals);
            StringAssert.Contains("Signal fehlt in der Sim", signals);
            StringAssert.Contains("Verbrauch: nein → Tank bleibt bei 10,0 l, Spritverbrauch im Spiel aus", signals,
                "Buenos Aires: 10,0 l vom Start bis ins Ziel, deshalb keine Spritmeldung");
            StringAssert.Contains("Verbrauch: ja", string.Join(" | ", Load("038-ams2-oulton-race").SignalLines()), "Oulton Park 0.38 mit Verbrauch");
        }

        [Test]
        public void Filter_notes_from_the_200m_rule_and_the_0_43_slow_rule_are_counted_by_name()
        {
            var lines = new List<string>
            {
                Line(0, "session.start", "{\"game\":\"Automobilista 2\",\"track\":\"Test\",\"session_type\":\"Race\"}"),
                Line(1, "decision", "{\"topic\":\"race-hazard-ahead\",\"status\":\"suppressed\",\"reason\":\"" + FilterNote.BeyondReach + ";opponent=a;gap_m=420\"}"),
                Line(2, "decision", "{\"topic\":\"race-hazard-ahead\",\"status\":\"suppressed\",\"reason\":\"" + FilterNote.SlowNotHazard + ";opponent=b;gap_m=80\"}"),
                Line(3, "decision", "{\"topic\":\"race-hazard-far\",\"status\":\"suppressed\",\"reason\":\"" + FilterNote.BeyondReach + ";opponent=c\"}"),
                Line(4, "decision", "{\"topic\":\"race-hazard-ahead\",\"status\":\"detected\",\"reason\":\"x\",\"event_id\":\"e1\"}"),
                Line(5, "audio.selected", "{\"sound_key\":\"ai\",\"event_id\":\"e1\",\"text\":\"Sara:\"}"),
                Line(6, "audio.selected", "{\"sound_key\":\"spotter_Sara/car_left/1.wav\"}"),
                Line(7, "audio.selected", "{\"sound_key\":\"ai\",\"text\":\"Ben:\"}"),
            };
            var b = RadioBalance.FromLines(lines);
            Assert.AreEqual(2, b.Filtered("200-m-Regel (0.41, Robs Entscheidung)"));
            Assert.AreEqual(1, b.Filtered("Langsames Auto ist keine Gefahr (0.43)"));
            Assert.AreEqual(1, b.Spoken(RadioBalance.SafetyCategory));
            Assert.AreEqual(1, b.Spoken("Sara: Spotter (links/rechts)"));
            Assert.AreEqual(1, b.Spoken("Ohne Thema (meist Antworten)"));
            StringAssert.Contains("200-m-Regel (0.41, Robs Entscheidung): 2", b.Report());
        }

        [Test]
        public void FilterNote_writes_each_car_and_rule_at_most_every_30_seconds()
        {
            FilterNote.Reset();
            var t = new DateTime(2026, 12, 4, 18, 30, 0, DateTimeKind.Utc);
            Assert.IsTrue(FilterNote.Note("race-hazard-ahead", FilterNote.SlowNotHazard, "k1", t));
            Assert.IsFalse(FilterNote.Note("race-hazard-ahead", FilterNote.SlowNotHazard, "k1", t.AddSeconds(10)));
            Assert.IsTrue(FilterNote.Note("race-hazard-ahead", FilterNote.SlowNotHazard, "k2", t.AddSeconds(10)), "anderes Auto");
            Assert.IsTrue(FilterNote.Note("race-hazard-ahead", FilterNote.BeyondReach, "k1", t.AddSeconds(10)), "andere Regel");
            Assert.IsTrue(FilterNote.Note("race-hazard-ahead", FilterNote.SlowNotHazard, "k1", t.AddSeconds(31)));
            FilterNote.Reset();
        }

        [Test]
        public void Report_is_written_three_minutes_after_the_finish()
        {
            string folder = Path.Combine(Path.GetTempPath(), "funkbilanz-" + Guid.NewGuid().ToString("N"));
            try
            {
                var b = new RadioBalance { WriteReports = true, Folder = folder };
                b.FeedLine(Line(0, "session.start", "{\"game\":\"Automobilista 2\",\"track\":\"Test\",\"session_type\":\"Race\"}"));
                for (int s = 1; s <= 300; s++) b.FeedLine(Line(s, "telemetry", "{\"session_type\":\"Race\",\"phase\":\"Green\"}"));
                b.FeedLine(Line(301, "telemetry", "{\"session_type\":\"Race\",\"phase\":\"Finished\"}"));
                b.FeedLine(Line(400, "telemetry", "{\"session_type\":\"Race\",\"phase\":\"Finished\"}"));
                Assert.IsFalse(Directory.Exists(folder) && Directory.GetFiles(folder).Length > 0, "noch nicht");
                b.FeedLine(Line(490, "telemetry", "{\"session_type\":\"Race\",\"phase\":\"Finished\"}"));
                var files = Directory.GetFiles(folder);
                Assert.AreEqual(1, files.Length);
                StringAssert.Contains("# Funkbilanz AMS2", File.ReadAllText(files[0]));
                StringAssert.EndsWith("-AMS2-Race.md", files[0]);
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        private static readonly DateTime T = new DateTime(2026, 12, 4, 18, 30, 0, DateTimeKind.Utc);
        private static string Line(double seconds, string kind, string data) =>
            "{\"utc\":\"" + T.AddSeconds(seconds).ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\",\"kind\":\"" + kind + "\",\"data\":" + data + "}";
    }
}
