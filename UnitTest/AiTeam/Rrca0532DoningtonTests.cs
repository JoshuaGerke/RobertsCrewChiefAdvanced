using System;
using System.IO;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.53.2: Befunde aus Robs iRacing-Rennen Donington (FIA F4, 11.12.2026, LiveDiagnostics 20261211T204008-9411c1df01).
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0532DoningtonTests
    {
        private static SessionData Race(SessionPhase phase, int position, int laps = 0)
        {
            var s = new SessionData();
            s.SessionId = 77; s.SessionType = SessionType.Race; s.SessionPhase = phase; s.ClassPosition = position; s.CompletedLaps = laps;
            return s;
        }

        [Test]
        public void Pit_lane_start_counts_from_the_place_on_track_not_the_grid_slot()
        {
            // Grün kam, Rob stand noch in der Box (Startplatz 5). Raus kam er als 15. – „der Start war nicht ideal“, „von 5 gestartet“.
            RaceStartLatch.Reset();
            try
            {
                RaceStartLatch.Observe(Race(SessionPhase.Gridwalk, 5), true);
                RaceStartLatch.Observe(Race(SessionPhase.Green, 5), true);
                Assert.IsFalse(RaceStartLatch.FromPitlane(Race(SessionPhase.Green, 5)), "noch in der Boxengasse");
                RaceStartLatch.Observe(Race(SessionPhase.Green, 1000), true);
                RaceStartLatch.Observe(Race(SessionPhase.Green, 15), false);
                var onTrack = Race(SessionPhase.Green, 15);
                Assert.IsTrue(RaceStartLatch.FromPitlane(onTrack));
                Assert.AreEqual(15, RaceStartLatch.Position(onTrack));
                Assert.IsTrue(RaceStartLatch.LastRaceFromPitlane);
                string verdict = ActiveRaceObserver.StartVerdict(onTrack, 15, "Rob", 0);
                StringAssert.Contains("Boxengasse", verdict);
                StringAssert.DoesNotContain("nicht ideal", verdict);
                // Später ein Boxenstopp im Rennen ändert den Startplatz nicht mehr.
                RaceStartLatch.Observe(Race(SessionPhase.Green, 13, 5), true);
                RaceStartLatch.Observe(Race(SessionPhase.Green, 13, 6), false);
                Assert.AreEqual(15, RaceStartLatch.Position(Race(SessionPhase.Green, 13, 6)));
            }
            finally { RaceStartLatch.Reset(); }
        }

        [Test]
        public void Normal_grid_start_is_no_pit_lane_start()
        {
            RaceStartLatch.Reset();
            try
            {
                RaceStartLatch.Observe(Race(SessionPhase.Gridwalk, 5), false);
                RaceStartLatch.Observe(Race(SessionPhase.Green, 5), false);
                RaceStartLatch.Observe(Race(SessionPhase.Green, 7, 3), true);  // Boxenstopp im Rennen
                RaceStartLatch.Observe(Race(SessionPhase.Green, 9, 4), false);
                Assert.IsFalse(RaceStartLatch.FromPitlane(Race(SessionPhase.Green, 9, 4)));
                Assert.AreEqual(5, RaceStartLatch.Position(Race(SessionPhase.Green, 9, 4)));
            }
            finally { RaceStartLatch.Reset(); }
        }

        [Test]
        public void Without_a_chosen_microphone_windows_default_is_used()
        {
            // Mit angestecktem PS5-Controller war Gerät 0 dessen stummes Mikrofon: jeder Funkspruch „zu kurz“.
            Assert.AreEqual(-1, AiMicRecorder.WindowsDefaultDevice);
            Assert.AreEqual(AiMicRecorder.WindowsDefaultDevice, AiMicRecorder.FindDevice(null));
            Assert.AreEqual(AiMicRecorder.WindowsDefaultDevice, AiMicRecorder.FindDevice("  "));
            Assert.AreEqual("Windows-Standardmikrofon", AiMicRecorder.DeviceName(AiMicRecorder.WindowsDefaultDevice));
        }

        [Test]
        public void New_install_folder_takes_over_the_last_used_settings()
        {
            string root = Path.Combine(Path.GetTempPath(), "rrca0532-" + Guid.NewGuid().ToString("N"));
            try
            {
                string company = Path.Combine(root, "Britton_IT_Ltd");
                string old1 = Path.Combine(company, "CrewChiefV4.exe_Url_aaa", "4.19.5.8", "user.config");
                string old2 = Path.Combine(company, "CrewChiefV4.exe_Url_bbb", "4.19.5.8", "user.config");
                string otherVersion = Path.Combine(company, "CrewChiefV4.exe_Url_ccc", "4.19.6.0", "user.config");
                foreach (var f in new[] { old1, old2, otherVersion }) Directory.CreateDirectory(Path.GetDirectoryName(f));
                File.WriteAllText(old1, "<old/>"); File.SetLastWriteTimeUtc(old1, DateTime.UtcNow.AddHours(-2));
                File.WriteAllText(old2, "<newest/>"); File.SetLastWriteTimeUtc(old2, DateTime.UtcNow.AddHours(-1));
                File.WriteAllText(otherVersion, "<other-version/>"); File.SetLastWriteTimeUtc(otherVersion, DateTime.UtcNow);
                string own = Path.Combine(company, "CrewChiefV4.exe_Url_new", "4.19.5.8", "user.config");

                Assert.AreEqual(old2, UserSettings.ImportPreviousInstallSettings(own), "gleiche Version, zuletzt benutzt");
                Assert.AreEqual("<newest/>", File.ReadAllText(own));
                File.WriteAllText(own, "<mine/>");
                Assert.IsNull(UserSettings.ImportPreviousInstallSettings(own), "vorhandene Einstellungen bleiben unangetastet");
                Assert.AreEqual("<mine/>", File.ReadAllText(own));
                Assert.IsNull(UserSettings.ImportPreviousInstallSettings(null));
            }
            finally { try { Directory.Delete(root, true); } catch (Exception) { } }
        }

        [Test]
        public void Zur_info_is_lower_case_after_the_name()
        {
            Assert.AreEqual("Rob, zur Info: Schnellste Runde der Klasse jetzt Nick Redfern, 1:29,861.",
                RadioPhraseCatalog.Address("Zur Info: Schnellste Runde der Klasse jetzt Nick Redfern, 1:29,861.", "Rob"));
        }

        [Test]
        public void Waiting_tyre_and_car_report_is_rebuilt_before_speaking()
        {
            // „Auto ist in Ordnung: kein nennenswerter Schaden“ 61 s nach der Messung, nach Einschlag und Meatball.
            var now = new DateTime(2026, 12, 11, 20, 52, 8, DateTimeKind.Utc);
            var tyres = new ObservedRaceCall
            {
                Topic = "tyres", Text = "x", Evidence = "configured_interval_current_measurements", Member = TeamMember.Mik, Priority = 1,
                SessionId = 1, SessionType = SessionType.Race, DetectedUtc = now.AddSeconds(-61), ExpiresUtc = now.AddSeconds(30), Position = -1
            };
            Assert.IsTrue(FreshFacts.NeedsRefresh(tyres, now));
            Assert.AreEqual("routine_older_than_15s", FreshFacts.RefreshReason(tyres));
        }
        [Test]
        public void No_all_clear_while_a_meatball_or_repair_is_open()
        {
            var gs = new GameStateData(new DateTime(2026, 12, 11, 20, 52, 0, DateTimeKind.Utc).Ticks);
            gs.carClass = new CarData.CarClass();
            gs.CarDamageData.DamageEnabled = true; gs.CarDamageData.AeroDamagePercent = 0; gs.EngineData.EngineWaterTemp = 91; gs.EngineData.EngineOilTemp = 110;
            StringAssert.Contains("grünen Bereich", AiRadioSchedule.VehicleCheck(gs, 0), "ohne Meatball ist das Auto in Ordnung");
            gs.PenaltiesData.HasMeatballFlag = true;
            Assert.IsNull(AiRadioSchedule.VehicleCheck(gs, 0));
            gs.PenaltiesData.HasMeatballFlag = false; gs.CarDamageData.RepairSecondsRequired = 42;
            Assert.IsNull(AiRadioSchedule.VehicleCheck(gs, 0));
        }
    }
}
