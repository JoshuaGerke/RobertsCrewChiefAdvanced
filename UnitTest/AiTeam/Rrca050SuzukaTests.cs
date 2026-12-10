using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.50: Befunde aus dem iRacing-Rennen Suzuka (FIA F4, 06.12.2026, Rob von P9 auf P7, 16 von 17 Vorfallpunkten). Vorrang hatte
    /// Robs Meldung nach dem Rennen: „Ben hat mir alte Quali-Ergebnisse zusammengefasst.“ Quali und Rennen teilen bei iRacing dieselbe
    /// Session-Kennung; die gespeicherte Quali-Bilanz galt deshalb auch im Rennen, und die Rennbilanz kam nie, weil iRacing keinen
    /// Zielstatus je Wagen meldet.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca050SuzukaTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 6, 19, 25, 0, DateTimeKind.Utc);

        [SetUp]
        public void German() { RadioLanguage.Current = RadioLanguage.German; }

        [TearDown]
        public void Clean()
        {
            RadioLanguage.Current = RadioLanguage.German;
            CarAids.Reset(); AiRadioSchedule.ResetDamageTold(); NativeRaceControl.LastKickWarnUtc = DateTime.MinValue;
        }

        private static GameStateData Race(int session = 330431554)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = session; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = 7;
            s.SessionData.TrackDefinition = new TrackDefinition("suzuka grandprix", 0, 5807f, new float[] { 0, 0 }, new float[] { 0, 0 });
            return s;
        }

        // ---------- F2: Rennbilanz statt alter Quali-Bilanz (Robs Hauptpunkt) ----------

        [Test]
        public void Stored_quali_debrief_is_not_repeated_in_the_race_with_the_same_session_id()
        {
            var gs = Race();
            string quali = "Deine Bestzeit: 2:04,582, das ist Rang 9.";
            Assert.IsFalse(AiTeamService.DebriefMatches(quali, 330431554, FieldSession.Qualify, gs), "19:33: dreimal die Quali-Bilanz im Rennen");
            Assert.IsTrue(AiTeamService.DebriefMatches("Rennbilanz", 330431554, FieldSession.Race, gs));
            gs.SessionData.SessionType = SessionType.Qualify;
            Assert.IsTrue(AiTeamService.DebriefMatches(quali, 330431554, FieldSession.Qualify, gs), "in der Quali selbst gilt sie");
            Assert.IsFalse(AiTeamService.DebriefMatches(quali, 1, FieldSession.Qualify, gs), "andere Session");
            Assert.IsFalse(AiTeamService.DebriefMatches(null, 330431554, FieldSession.Qualify, gs));
        }

        // ---------- F1: Quali-Rang ----------

        [Test]
        public void Quali_rank_uses_times_seen_earlier_when_the_live_timesheet_thins_out()
        {
            // 19:12:17 „das ist Rang 1“ – Rob war P9, Carter Kerr2 fuhr 2:02,988.
            var memory = new SessionBestMemory();
            var rob = new FieldCarView { Name = "Rob", Place = 9, PlaceClass = 9, BestLap = 124.582f, FastestAnyLap = 124.582f, IsPlayer = true, Motion = CarMotion.InPit, InPit = true };
            var kerr = new FieldCarView { Name = "Carter Kerr2", Place = 1, PlaceClass = 1, BestLap = 122.988f, FastestAnyLap = 122.988f, Motion = CarMotion.Normal, Slot = 2 };
            var early = new FieldView { Utc = T, Sim = "iRacing", Track = "Suzuka", TrackLength = 5807f, Session = FieldSession.Qualify, Phase = FieldPhase.Green,
                TimedSession = true, TimeDuration = 600, Cars = new List<FieldCarView> { rob, kerr }, Player = rob, RaceMinutes = new[] { -1, -1, -1 }, RaceLaps = new[] { -1, -1, -1 } };
            memory.Observe(early);
            Assert.AreEqual(2, memory.Count);
            // Später fehlt Kerrs Zeit im Lagebild (Fahrer ausgestiegen).
            var gone = new FieldCarView { Name = "Carter Kerr2", Place = 1, PlaceClass = 1, BestLap = float.NaN, FastestAnyLap = float.NaN, Motion = CarMotion.Normal, Slot = 2 };
            var late = new FieldView { Utc = T.AddMinutes(8), Sim = "iRacing", Track = "Suzuka", TrackLength = 5807f, Session = FieldSession.Qualify, Phase = FieldPhase.Checkered,
                TimedSession = true, TimeDuration = 600, TimeRemaining = 0, Cars = new List<FieldCarView> { rob, gone }, Player = rob, RaceMinutes = new[] { -1, -1, -1 }, RaceLaps = new[] { -1, -1, -1 } };
            string text = SessionDebrief.Compose(late, "Rob", 1.4f, 10, 0, 124.582f, memory);
            StringAssert.DoesNotContain("Rang 1", text);
            StringAssert.Contains("2:04,582", text);
        }

        // ---------- F4: Schadensbefund ----------

        [Test]
        public void Six_g_with_mandatory_repair_is_a_solid_hit_and_does_not_send_the_car_in()
        {
            var d = new CarDamageData { RepairRequired = true, RepairOptional = true, ImpactPeakG = 6f, ImpactKind = "car", FastRepairsLeft = 1 };
            string report = RepairPicture.Report(d, true, true, out bool serious);
            Assert.IsTrue(serious);
            StringAssert.Contains("Deutlicher Treffer mit einem anderen Auto, rund 6 g", report);
            StringAssert.DoesNotContain("Leicht", report);
            StringAssert.DoesNotContain("nicht rennfähig", report);
            StringAssert.DoesNotContain("Komm an die Box", report);
            StringAssert.Contains("bleib draußen", report);
            d.ImpactPeakG = 4.4f;
            StringAssert.StartsWith("Leichter Kontakt", RepairPicture.Impact(d));
        }

        // ---------- F5: Schaden nicht in Dauerschleife, nicht im Wetter ----------

        [Test]
        public void Damage_brief_is_told_once_and_never_bundled_with_weather()
        {
            Assert.IsFalse(AiRadioSchedule.BundleCompatible("weather", "vehicle"), "19:22:33 „Wetter-Update: … Leichter Einschlag“");
            Assert.IsFalse(AiRadioSchedule.BundleCompatible("vehicle", "weather"));
            Assert.IsTrue(AiRadioSchedule.BundleCompatible("ahead", "behind"));
            Assert.IsFalse(AiRadioSchedule.DamageRecentlyTold("Pflichtreparatur offen.", T));
            AiRadioSchedule.NoteDamageTold("Pflichtreparatur offen.", T);
            Assert.IsTrue(AiRadioSchedule.DamageRecentlyTold("Pflichtreparatur offen.", T.AddSeconds(5)), "12× in vier Minuten");
            Assert.IsFalse(AiRadioSchedule.DamageRecentlyTold("Pflichtreparatur offen, dazu optionale Reparaturen.", T.AddSeconds(5)), "neuer Befund darf");
            Assert.IsFalse(AiRadioSchedule.DamageRecentlyTold("Pflichtreparatur offen.", T.AddMinutes(11)));
        }

        // ---------- F6: kein „ohne Berührung“ nach einem Kontakt ----------

        [Test]
        public void Pass_right_after_a_4x_contact_is_not_clean()
        {
            // 4x um 19:25:00, Lob „ohne Berührung vorbei“ um 19:25:18.
            var history = new List<KeyValuePair<DateTime, int>>
            {
                new KeyValuePair<DateTime, int>(T.AddSeconds(-60), 12),
                new KeyValuePair<DateTime, int>(T, 16)
            };
            Assert.IsTrue(DriverJudgementWatch.IncidentsRoseBefore(history, 16, T.AddSeconds(13), DriverJudgementWatch.ContactLookback));
            Assert.IsFalse(DriverJudgementWatch.IncidentsRoseBefore(history, 16, T.AddSeconds(40), DriverJudgementWatch.ContactLookback), "lange danach zählt es nicht mehr");
        }

        // ---------- F11: heimbringen ----------

        [Test]
        public void Last_lap_at_16_of_17_brings_it_home_instead_of_naming_a_target()
        {
            var gs = Race();
            var s = gs.SessionData;
            s.CurrentIncidentCount = 16; s.MaxIncidentCount = 17;
            Assert.IsTrue(RaceGoal.IncidentsCritical(s));
            Assert.IsTrue(RaceGoal.BringHome(s, 2.2f));
            string text = RaceGoal.AheadHome(s, "Luis Lopez Teran", "ungefähr 2,2 Sekunden", 0);
            StringAssert.DoesNotContain("Ziel,", text);
            StringAssert.Contains("16 von 17", text);
            StringAssert.Contains("Platz 7", text);
            Assert.AreEqual(5, Enumerable.Range(0, 5).Select(v => RaceGoal.AheadHome(s, "Luis", "2,2 Sekunden", v)).Distinct().Count());
            Assert.IsFalse(RaceGoal.IncidentsCritical(13, 17), "unter 80 %");
            Assert.IsTrue(RaceGoal.IncidentsCritical(14, 17));
            Assert.IsFalse(RaceGoal.IncidentsCritical(5, -1), "ohne Limit");
        }

        [Test]
        public void Attack_only_when_the_gap_can_be_closed_by_the_flag()
        {
            Assert.IsFalse(RaceGoal.Reachable(2.2f, 1), "Schlussrunde, 2,2 s");
            Assert.IsTrue(RaceGoal.Reachable(0.3f, 1));
            Assert.IsTrue(RaceGoal.Reachable(1.0f, 3));
            Assert.IsTrue(RaceGoal.Reachable(2.2f, 3, measuredRate: 0.8f), "gemessener Gewinn reicht");
            Assert.IsTrue(RaceGoal.Reachable(5f, -1), "unbekannte Restrunden: kein Urteil");
            var gs = Race();
            gs.SessionData.IsLastLap = true;
            Assert.IsTrue(RaceGoal.BringHome(gs.SessionData, 2.2f));
            Assert.IsFalse(RaceGoal.BringHome(gs.SessionData, 0.3f));
            gs.SessionData.SessionType = SessionType.Qualify;
            Assert.IsFalse(RaceGoal.BringHome(gs.SessionData, 2.2f), "nur im Rennen");
        }

        [Test]
        public void Endgame_brief_at_the_incident_limit_names_the_gap_but_no_attack()
        {
            var x = new RaceSituation { GapAhead = 2.1f, GapBehind = 0.3f, FrontRate = 0.5f, FrontLapsToCatch = 2 };
            var gs = Race(); gs.SessionData.CurrentIncidentCount = 16; gs.SessionData.MaxIncidentCount = 17;
            string text = EndgameBriefWatch.Compose(x, 3, 7, "Luis Lopez Teran", "Jean Pierre Lemire", "", 0, RaceGoal.IncidentHomeLine(gs.SessionData, 0));
            StringAssert.Contains("Luis Lopez Teran", text);
            StringAssert.Contains("16 von 17", text);
            StringAssert.DoesNotContain("Angriff", text);
            StringAssert.DoesNotContain("bist du dran", text);
        }

        // ---------- F12: letzte Warnung vor der Disqualifikation ----------

        [Test]
        public void Kick_warning_says_disqualified_comes_first_and_replaces_the_incident_level_call()
        {
            string text = NativeRaceControl.Text("pen-warn:kick-offtrack");
            StringAssert.Contains("disqualifiziert", text.Replace("Disqualifikation", "disqualifiziert"));
            StringAssert.DoesNotContain("Server", text);
            StringAssert.DoesNotContain("Die nächste kann eine Strafe sein", text);
            Assert.AreEqual(10, NativeRaceControl.Priority("pen-warn:kick-offtrack"));
            Assert.AreEqual(10, NativeRaceControl.Priority("pen-warn:kick-contact"));
            Assert.AreEqual(7, NativeRaceControl.Priority("pen-warn:conduct"));
            foreach (var lang in new[] { RadioLanguage.English, RadioLanguage.Spanish })
            {
                RadioLanguage.Current = lang;
                string t = NativeRaceControl.Text("pen-warn:kick-contact");
                StringAssert.DoesNotContain("server", t.ToLowerInvariant(), lang);
                StringAssert.DoesNotContain("servidor", t.ToLowerInvariant(), lang);
            }
            Assert.IsFalse(NativeRaceControl.KickWarnedRecently(T));
            NativeRaceControl.LastKickWarnUtc = T;
            Assert.IsTrue(NativeRaceControl.KickWarnedRecently(T.AddSeconds(14)), "19:25:14 „Ganz knapp vor dem Limit“ entfällt");
            Assert.IsFalse(NativeRaceControl.KickWarnedRecently(T.AddSeconds(40)));
        }

        // ---------- F13: nach der Zielflagge keine Rennlogik ----------

        [Test]
        public void No_one_to_green_after_the_checkered_flag()
        {
            var d = new IRacingRaceControlDetector();
            var into = new List<RaceControlEvent>();
            var s = new IRacingRaceControlDetector.Input { Valid = true, Race = true, Over = true, Incidents = 16, Limit = 17 };
            d.Step(s, T, into);
            s.Flags |= IRacingRaceControlDetector.OneLapToGreen;
            d.Step(s, T.AddSeconds(60), into);
            Assert.IsEmpty(into, "19:32:05 „one-to-green“ nach dem Rennen");
            var gs = Race(); gs.SessionData.SessionPhase = SessionPhase.Checkered;
            Assert.IsTrue(PitStopTimer.RaceOver(gs.SessionData), "Auslaufrunde ist kein Boxenstopp");
            gs.SessionData.SessionPhase = SessionPhase.Green;
            Assert.IsFalse(PitStopTimer.RaceOver(gs.SessionData));
        }

        // ---------- F3: keine TC-Tipps ohne TC ----------

        [Test]
        public void Car_without_traction_control_gets_no_tc_advice()
        {
            CarAids.Note(new[] { "Speed", "dcBrakeBias", "dcABS" });
            Assert.AreEqual(0, CarAids.TractionControl);
            Assert.AreEqual(1, CarAids.BrakeBias);
            CarAids.Note(new[] { "Speed", "dcTractionControl", "dcTractionControl2" });
            Assert.AreEqual(1, CarAids.TractionControl);
            CarAids.Reset();
            Assert.AreEqual(-1, CarAids.TractionControl);
        }

        // ---------- F10: Topspeed je Runde mit Windschatten ----------

        [Test]
        public void Lap_top_speed_separates_draft_from_free_air()
        {
            var log = new LapTopSpeedLog();
            // Runde 2: 230,8 km/h mit 22 m zum Vordermann, Runde 3: 225,6 km/h frei (46 m), Runde 5: 225,4 frei.
            void Lap(int completed, float kmh, float gap)
            {
                log.Observe(1, SessionType.Race, completed, 50f, 100f, 5807f, false, () => float.NaN);
                log.Observe(1, SessionType.Race, completed, kmh / 3.6f, 4300f, 5807f, false, () => gap);
            }
            log.Observe(1, SessionType.Race, 0, 0f, 0f, 5807f, false, null);
            Lap(1, 230.8f, 22f); Lap(2, 225.6f, 46f); Lap(3, 225.4f, 139f);
            log.Observe(1, SessionType.Race, 4, 30f, 10f, 5807f, false, null);
            var laps = log.Laps(1);
            Assert.AreEqual(3, laps.Count);
            Assert.IsTrue(laps[0].Draft); Assert.IsFalse(laps[1].Draft); Assert.IsFalse(laps[2].Draft);
            string own = LapTopSpeedLog.OwnSummary(laps, 0);
            StringAssert.Contains("225", own);
            StringAssert.Contains("Windschatten bis 231", own);
            Assert.AreEqual(3, log.Facts(1).Count);
            Assert.AreEqual(0, log.Laps(2).Count, "andere Session");
            Assert.AreEqual(.62, TopSpeedWatch.LastWindowStart, 1e-9, "zweiter Termin nach zwei Dritteln");
        }

        // ---------- F14: Temperatursprung beim Sessionwechsel ----------

        [Test]
        public void Temperature_change_must_hold_before_it_is_reported()
        {
            var since = new Dictionary<string, DateTime>();
            Assert.IsFalse(WeatherWatch.TemperatureSettled(since, "track", T));
            Assert.IsFalse(WeatherWatch.TemperatureSettled(since, "track", T.AddSeconds(6)), "24,6 → 18,9 binnen 6 s");
            Assert.IsTrue(WeatherWatch.TemperatureSettled(since, "track", T.AddSeconds(21)));
            Assert.AreEqual(TimeSpan.FromSeconds(30), WeatherWatch.SettleAfterSessionChange);
        }

        // ---------- Neu: Begrenzer auf der Strecke ----------

        [Test]
        public void Limiter_on_track_warns_and_a_short_blip_is_reported_afterwards()
        {
            var w = new LimiterWatch();
            Assert.AreEqual(LimiterWatch.Result.None, w.Step(true, T, 50f, 6));
            Assert.AreEqual(LimiterWatch.Result.Warn, w.Step(true, T.AddSeconds(.45), 60f, 6), "nach 0,4 s sofort");
            Assert.AreEqual(LimiterWatch.Result.None, w.Step(true, T.AddSeconds(.5), 65f, 6), "nur einmal");
            // Wie in Suzuka: nach 0,6 s wieder aus, bevor die Warnung lief → kurze Info mit Ort.
            Assert.AreEqual(LimiterWatch.Result.Blip, w.Step(false, T.AddSeconds(.6), 70f, 6));
            Assert.AreEqual(.6f, w.LastBlipSeconds, .01f);
            Assert.AreEqual(50f, w.LastBlipDistance);
            StringAssert.Contains("0,6 Sekunden", w.BlipText("Zielgerade"));
            // Gehörte Warnung: danach keine zweite Info.
            w.Step(true, T.AddSeconds(10), 50f, 7); w.Step(true, T.AddSeconds(10.5), 60f, 7); w.Delivered = true;
            Assert.AreEqual(LimiterWatch.Result.None, w.Step(false, T.AddSeconds(12), 90f, 7));
            // Ganz kurzes Antippen unter 0,25 s: nichts.
            w.Step(true, T.AddSeconds(20), 50f, 8);
            Assert.AreEqual(LimiterWatch.Result.None, w.Step(false, T.AddSeconds(20.1), 52f, 8));
            Assert.AreEqual(5, Enumerable.Range(0, 5).Select(_ => w.WarnText()).Distinct().Count());
        }

        [Test]
        public void Limiter_is_fine_in_the_pit_lane_and_on_the_way_in()
        {
            var gs = Race();
            gs.PitData.limiterStatus = PitData.LimiterStatus.ACTIVE; gs.PositionAndMotionData.CarSpeed = 60;
            Assert.IsTrue(LimiterWatch.OnTrack(gs));
            gs.PitData.InPitlane = true; Assert.IsFalse(LimiterWatch.OnTrack(gs));
            gs.PitData.InPitlane = false; gs.PitData.IsApproachingPitlane = true; Assert.IsFalse(LimiterWatch.OnTrack(gs));
            gs.PitData.IsApproachingPitlane = false; gs.PitData.OnOutLap = true; Assert.IsFalse(LimiterWatch.OnTrack(gs), "Out-Lap bleibt bei Crew Chief");
            gs.PitData.OnOutLap = false; gs.PitData.limiterStatus = PitData.LimiterStatus.INACTIVE; Assert.IsFalse(LimiterWatch.OnTrack(gs));
        }

        // ---------- Neu: zu dicht vor Bremszonen ----------

        [Test]
        public void Close_follow_warning_needs_a_learned_braking_zone_and_sustained_gap()
        {
            var w = new CloseFollowWatch();
            // Ohne gelernte Kurven/Bremspunkte kein Hinweis (nichts raten).
            Assert.IsNull(w.Decide(true, 6f, 40f, 2600f, new CornerCoach(), T));
            Assert.IsNull(w.Decide(true, 6f, 40f, 2600f, new CornerCoach(), T.AddSeconds(2)));
            Assert.IsNull(w.Decide(true, 3f, 40f, 2600f, null, T.AddSeconds(3)), "nebeneinander ist Spotter-Sache");
            Assert.IsNull(w.Decide(true, 25f, 40f, 2600f, null, T.AddSeconds(4)), "genug Luft");
            Assert.IsNull(w.Decide(false, 6f, 40f, 2600f, null, T.AddSeconds(5)));
            Assert.AreEqual(6, Enumerable.Range(0, 6).Select(v => CloseFollowWatch.Text("Haarnadel", v)).Distinct().Count());
            StringAssert.Contains("Haarnadel", CloseFollowWatch.Text("Haarnadel", 0));
            RadioLanguage.Current = RadioLanguage.English;
            StringAssert.Contains("Too close", CloseFollowWatch.Text(null, 0));
        }

        // ---------- Neu: .ibt-Auswertung ----------

        [Test]
        public void Ibt_report_lists_laps_top_speed_with_draft_incidents_and_limiter()
        {
            byte[] file = SyntheticIbt();
            var a = IbtReport.Analyse(file);
            Assert.IsNotNull(a);
            Assert.AreEqual("Suzuka International Racing Course", a.Track);
            Assert.AreEqual(5810f, a.TrackLengthM, 1f);
            var race = a.Sessions.Single();
            Assert.AreEqual("Race", race.Type);
            var laps = race.Laps.Where(l => l.Complete).ToList();
            Assert.AreEqual(2, laps.Count);
            Assert.AreEqual(120f, laps[0].LapTime, .1f);
            Assert.IsTrue(laps[0].TopDraft, "Runde 1 mit Auto 20 m vorn");
            Assert.IsFalse(laps[1].TopDraft);
            Assert.Greater(laps[1].LimiterS, .4f);
            Assert.AreEqual(1, race.Incidents.Count);
            Assert.AreEqual(4, race.Incidents[0].Points);
            Assert.Less(race.Incidents[0].GapAheadM, 12f);
            string md = IbtReport.Compose(a, "fiaf4_suzuka 2026-12-06.ibt");
            StringAssert.Contains("Höchsttempo mit Windschatten", md);
            StringAssert.Contains("Boxenbegrenzer auf der Strecke", md);
            StringAssert.Contains("Vorfälle", md);
            StringAssert.Contains("Idealrunde", md);

            string dir = Path.Combine(Path.GetTempPath(), "rrca-ibt-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "fiaf4_suzuka.ibt"), file);
                var written = IbtReport.Scan(dir, Path.Combine(dir, "out"), DateTime.UtcNow);
                Assert.AreEqual(1, written.Count);
                Assert.AreEqual(0, IbtReport.Scan(dir, Path.Combine(dir, "out"), DateTime.UtcNow).Count, "nur einmal je Datei");
                File.WriteAllBytes(Path.Combine(dir, "locked.ibt"), file);
                using (new FileStream(Path.Combine(dir, "locked.ibt"), FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                    Assert.AreEqual(0, IbtReport.Scan(dir, Path.Combine(dir, "out"), DateTime.UtcNow).Count, "offene Datei (iRacing schreibt noch) wird übersprungen");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        [Test]
        public void Ibt_report_without_other_cars_says_unknown_instead_of_no_draft()
        {
            // 0.52 (A7, iRacing Le Mans 09.12.): IBT ohne CarIdx-Felder, Bericht: „Windschatten: nein“, „Höchsttempo in freier Fahrt“.
            byte[] file = SyntheticIbt();
            byte[] name = Encoding.ASCII.GetBytes("CarIdxLapDistPct");
            for (int i = 0; i + name.Length <= file.Length; i++)
                if (file.Skip(i).Take(name.Length).SequenceEqual(name)) { file[i] = (byte)'X'; break; } // Variable fehlt in der Datei
            var a = IbtReport.Analyse(file);
            Assert.IsFalse(a.HasField);
            string md = IbtReport.Compose(a, "superformulalights324_lemans bugatti.ibt");
            StringAssert.Contains("Windschatten und Abstand zum Vordermann sind unbekannt", md);
            StringAssert.Contains("Höchsttempo (Windschatten unbekannt)", md);
            StringAssert.DoesNotContain("freier Fahrt", md);
            StringAssert.DoesNotContain("| nein |", md);
            StringAssert.Contains("| unbekannt |", md);
            Assert.IsTrue(IbtReport.Analyse(SyntheticIbt()).HasField);
        }

        /// <summary>Kleine .ibt-Datei: zwei Runden à 120 s bei 10 Hz, Runde 1 im Windschatten mit 4x-Kontakt, Runde 2 mit Begrenzer.</summary>
        private static byte[] SyntheticIbt()
        {
            var vars = new List<Tuple<string, int, int>>
            {
                Tuple.Create("SessionTime", 5, 1), Tuple.Create("SessionNum", 2, 1), Tuple.Create("Lap", 2, 1), Tuple.Create("LapDistPct", 4, 1),
                Tuple.Create("LapDist", 4, 1), Tuple.Create("Speed", 4, 1), Tuple.Create("OnPitRoad", 1, 1), Tuple.Create("IsOnTrack", 1, 1),
                Tuple.Create("EngineWarnings", 3, 1), Tuple.Create("PlayerCarMyIncidentCount", 2, 1), Tuple.Create("PlayerCarIdx", 2, 1),
                Tuple.Create("CarIdxLapDistPct", 4, 64), Tuple.Create("CarIdxTrackSurface", 2, 64)
            };
            var offsets = new Dictionary<string, int>();
            int bufLen = 0;
            foreach (var v in vars) { offsets[v.Item1] = bufLen; bufLen += v.Item3 * (v.Item2 == 5 ? 8 : v.Item2 <= 1 ? 1 : 4); }
            string yaml = "---\nWeekendInfo:\n TrackDisplayName: Suzuka International Racing Course\n TrackLength: 5.81 km\nSessionInfo:\n Sessions:\n - SessionNum: 0\n   SessionLaps: unlimited\n   SessionType: Race\nSplitTimeInfo:\n Sectors:\n - SectorNum: 0\n   SectorStartPct: 0.000000\n - SectorNum: 1\n   SectorStartPct: 0.500000\nDriverInfo:\n DriverCarIdx: 1\n Drivers:\n - CarIdx: 1\n   CarScreenName: FIA F4\n...\n";
            byte[] info = Encoding.UTF8.GetBytes(yaml);
            int numVars = vars.Count, varHeaderOffset = 144, infoOffset = varHeaderOffset + numVars * 144, bufOffset = infoOffset + info.Length;
            const double hz = 10, lapS = 120;
            int records = (int)(lapS * hz * 2 + hz * 6);
            var ms = new MemoryStream();
            var head = new byte[144];
            void I(byte[] b, int o, int v) => BitConverter.GetBytes(v).CopyTo(b, o);
            I(head, 0, 2); I(head, 8, 60); I(head, 16, info.Length); I(head, 20, infoOffset); I(head, 24, numVars); I(head, 28, varHeaderOffset);
            I(head, 32, 1); I(head, 36, bufLen); I(head, 52, bufOffset); I(head, 112 + 28, records);
            ms.Write(head, 0, head.Length);
            foreach (var v in vars)
            {
                var h = new byte[144];
                I(h, 0, v.Item2); I(h, 4, offsets[v.Item1]); I(h, 8, v.Item3);
                Encoding.ASCII.GetBytes(v.Item1).CopyTo(h, 16);
                ms.Write(h, 0, h.Length);
            }
            ms.Write(info, 0, info.Length);
            for (int r = 0; r < records; r++)
            {
                var b = new byte[bufLen];
                double t = r / hz - 3; // 3 s vor der Linie los (fliegend)
                double lapPos = t / lapS; int lap = (int)Math.Floor(lapPos) + 1; double pct = lapPos - Math.Floor(lapPos);
                BitConverter.GetBytes(t + 1000).CopyTo(b, offsets["SessionTime"]);
                I(b, offsets["Lap"], lap);
                BitConverter.GetBytes((float)pct).CopyTo(b, offsets["LapDistPct"]);
                BitConverter.GetBytes((float)(pct * 5807)).CopyTo(b, offsets["LapDist"]);
                float speed = (float)(40 + 20 * Math.Sin(pct * Math.PI)); // Spitze in der Rundenmitte
                BitConverter.GetBytes(speed).CopyTo(b, offsets["Speed"]);
                b[offsets["IsOnTrack"]] = 1;
                bool limiter = lap == 2 && pct > .70 && pct < .70 + 0.6 / lapS;
                I(b, offsets["EngineWarnings"], limiter ? 0x10 : 0);
                I(b, offsets["PlayerCarMyIncidentCount"], lap == 1 && pct > .30 ? 4 : lap >= 2 ? 4 : 0);
                I(b, offsets["PlayerCarIdx"], 1);
                for (int i = 0; i < 64; i++) { BitConverter.GetBytes(-1f).CopyTo(b, offsets["CarIdxLapDistPct"] + 4 * i); I(b, offsets["CarIdxTrackSurface"] + 4 * i, -1); }
                BitConverter.GetBytes((float)pct).CopyTo(b, offsets["CarIdxLapDistPct"] + 4);
                I(b, offsets["CarIdxTrackSurface"] + 4, 3);
                // Auto 2: in Runde 1 20 m vor Rob, danach weit weg.
                double other = lap == 1 ? pct + (pct > .27 && pct < .31 ? 8.0 : 20.0) / 5807 : pct + .4;
                BitConverter.GetBytes((float)(other - Math.Floor(other))).CopyTo(b, offsets["CarIdxLapDistPct"] + 8);
                I(b, offsets["CarIdxTrackSurface"] + 8, 3);
                ms.Write(b, 0, b.Length);
            }
            return ms.ToArray();
        }
    }
}
