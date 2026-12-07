using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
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
    /// Arbeitsmappe 0.51: Befunde aus dem iRacing-Rennen Suzuka (FIA F4, 07.12.2026, Rob P4 in Quali und Ziel). Grundlage sind die
    /// Renn- und Quali-IBT und das Funkprotokoll (693 Einträge). Jeder Test prüft beides: die falsche Ansage entfällt, die richtige kommt.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca051SuzukaTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 7, 20, 25, 0, DateTimeKind.Utc);
        private bool wasDeterministic;

        [SetUp]
        public void SetUp()
        {
            RadioLanguage.Current = RadioLanguage.German;
            wasDeterministic = RadioVariants.Deterministic;
            PhraseMemory.Clock = () => T;
            PhraseMemory.Clear();
            LapTopSpeedLog.Shared.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            RadioVariants.Deterministic = wasDeterministic;
            RadioLanguage.Current = RadioLanguage.German;
            PhraseMemory.Clock = () => DateTime.UtcNow;
            PhraseMemory.Clear();
            LapTopSpeedLog.Shared.Reset();
        }

        internal static IEnumerable<string> Fixture(string name)
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            string rel = Path.Combine("UnitTest", "AiTeam", "Data", "suzuka-051", name);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, rel))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Aufnahme fehlt: " + rel);
            using (var file = File.OpenRead(Path.Combine(dir.FullName, rel)))
            using (var gz = new GZipStream(file, CompressionMode.Decompress))
            using (var reader = new StreamReader(gz, Encoding.UTF8))
            {
                var lines = new List<string>();
                string line;
                while ((line = reader.ReadLine()) != null) if (!line.StartsWith("#")) lines.Add(line);
                return lines;
            }
        }

        // ---------- A1: Höchsttempo ----------

        private const string SuzukaYaml = @"WeekendInfo:
 TrackDisplayName: Suzuka International Racing Course
 TrackConfigName: Grand Prix
 TrackLength: 5.7536 km
SessionInfo:
 Sessions:
 - SessionNum: 2
   SessionLaps: unlimited
   SessionTime: 900.0000 sec
   SessionType: Race
DriverInfo:
 DriverCarIdx: 2
 Drivers:
 - CarIdx: 2
   UserName: Robert Gerke
";

        private static void I(byte[] b, int o, int v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void F(byte[] b, int o, float v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void D(byte[] b, int o, double v) => BitConverter.GetBytes(v).CopyTo(b, o);

        /// <summary>Spielt Robs Wagen aus der Renn-IBT (20 Hz) durch das iRacing-Lagebild; liefert das höchste abgeleitete Tempo (km/h).</summary>
        private static float ReplayDerivedTop(bool withTick, out float speedometerTop)
        {
            var info = IRacingFieldSource.ParseInfo(SuzukaYaml);
            var map = new Dictionary<string, IRacingDynamicsSource.Slot>();
            int at = 0;
            var vars = new List<Tuple<string, int, int>> { Tuple.Create("SessionNum", 2, 1), Tuple.Create("SessionState", 2, 1), Tuple.Create("SessionTime", 5, 1),
                Tuple.Create("SessionTimeRemain", 5, 1), Tuple.Create("PlayerCarIdx", 2, 1), Tuple.Create("IsOnTrack", 1, 1),
                Tuple.Create("CarIdxLapDistPct", 4, 64), Tuple.Create("CarIdxLapCompleted", 2, 64), Tuple.Create("CarIdxTrackSurface", 2, 64) };
            if (withTick) vars.Add(Tuple.Create("SessionTick", 2, 1));
            foreach (var v in vars)
            {
                map[v.Item1] = new IRacingDynamicsSource.Slot { Type = v.Item2, Offset = at, Count = v.Item3 };
                at += v.Item3 * (v.Item2 == 5 ? 8 : v.Item2 <= 1 ? 1 : 4);
            }
            var b = new byte[at];
            I(b, map["SessionNum"].Offset, 2); I(b, map["PlayerCarIdx"].Offset, 2); b[map["IsOnTrack"].Offset] = 1; D(b, map["SessionTimeRemain"].Offset, 300);
            for (int i = 0; i < 64; i++) { F(b, map["CarIdxLapDistPct"].Offset + 4 * i, -1); I(b, map["CarIdxTrackSurface"].Offset + 4 * i, -1); }
            I(b, map["CarIdxTrackSurface"].Offset + 4 * 2, 3);
            var lastPct = Enumerable.Repeat(float.NaN, 64).ToArray(); var lastAt = new DateTime[64]; var speed = Enumerable.Repeat(float.NaN, 64).ToArray();
            var f = new FieldFrame();
            float top = 0; speedometerTop = 0;
            DateTime utc = T;
            foreach (var line in Fixture("race-player-20hz.csv.gz"))
            {
                var p = line.Split(';');
                int tick = int.Parse(p[0], CultureInfo.InvariantCulture);
                double time = double.Parse(p[1], CultureInfo.InvariantCulture);
                float pct = float.Parse(p[2], CultureInfo.InvariantCulture), ms = float.Parse(p[3], CultureInfo.InvariantCulture);
                if (withTick) I(b, map["SessionTick"].Offset, tick);
                D(b, map["SessionTime"].Offset, time); I(b, map["SessionState"].Offset, int.Parse(p[5], CultureInfo.InvariantCulture));
                F(b, map["CarIdxLapDistPct"].Offset + 4 * 2, pct); I(b, map["CarIdxLapCompleted"].Offset + 4 * 2, int.Parse(p[4], CultureInfo.InvariantCulture));
                utc = utc.AddMilliseconds(50);
                Assert.IsTrue(IRacingFieldSource.Fill(map, b, info, f, utc, lastPct, lastAt, speed));
                if (!float.IsNaN(f.Player.Speed)) top = Math.Max(top, f.Player.Speed * 3.6f);
                speedometerTop = Math.Max(speedometerTop, ms * 3.6f);
            }
            return top;
        }

        [Test]
        public void Suzuka_race_ibt_derived_top_speed_matches_the_speedometer_with_the_tick_clock()
        {
            // 21:18:43 „Bei dir stehen 245“, 21:25:39 „Für dich 254“, Bilanz „du 277“ – Tacho im ganzen Rennen 235,8 km/h.
            float derived = ReplayDerivedTop(true, out float tacho);
            Assert.That(tacho, Is.EqualTo(235.8f).Within(.05f), "IBT-Kanal Speed");
            Assert.That(derived, Is.EqualTo(tacho).Within(tacho * .02f), "Lagebild mit SessionTick als Uhr: " + derived);
        }

        [Test]
        public void Suzuka_race_ibt_sessiontime_alone_overshoots_which_was_the_cause()
        {
            // Gegenprobe zur Ursache: mit SessionTime als Uhr (ohne SessionTick) entstehen die überhöhten Spitzen von 0.50.
            float derived = ReplayDerivedTop(false, out float tacho);
            Assert.Greater(derived, tacho * 1.1f, "SessionTime springt um ein Bild: " + derived);
        }

        private static FieldView SpeedView(float fieldMine, params float[] others)
        {
            var me = new FieldCarView { Name = "Rob", IsPlayer = true, ClassId = 1, PlaceClass = 4, Place = 4, TopSpeed = fieldMine / 3.6f, BestLap = 122.665f, CompletedLaps = 8 };
            var cars = new List<FieldCarView> { me };
            string[] names = { "Aiden Orta", "Dariel Rodriguez", "Peter Hembrow", "Evan Quetsch", "Nicolas Sordini" };
            for (int i = 0; i < others.Length; i++)
                cars.Add(new FieldCarView { Name = names[i], ClassId = 1, PlaceClass = i < 3 ? i + 1 : i + 2, Place = i < 3 ? i + 1 : i + 2, TopSpeed = others[i] / 3.6f, BestLap = 122f + i * .2f, CompletedLaps = 8, Slot = i + 3 });
            return new FieldView { Utc = T, Sim = "iRacing", Track = "Suzuka", TrackLength = 5753.6f, Session = FieldSession.Race, Phase = FieldPhase.Checkered,
                Cars = cars, Player = me, RaceMinutes = new[] { 15, -1, -1 }, RaceLaps = new[] { -1, -1, -1 } };
        }

        [Test]
        public void Board_uses_the_speedometer_for_rob_and_drops_implausible_field_values()
        {
            var board = TopSpeedBoard.Build(SpeedView(277f, 279f, 279f, 277f), 235.8f);
            Assert.AreEqual(235.8f, board.Mine, .01f);
            Assert.IsTrue(board.MineFromSpeedometer);
            Assert.IsFalse(board.FieldTrusted, "Lagebild 277 gegen Tacho 236: Feldwerte unglaubwürdig");
            Assert.AreEqual(1, board.Ranked.Count, "nur Rob");
        }

        [Test]
        public void Board_keeps_plausible_field_values_and_ranks_rob_by_his_speedometer()
        {
            // Gegentest: Lagebild bei Rob 235,5, Tacho 235,8 – die Gegner (238, 236, 231) werden weiter genannt.
            var board = TopSpeedBoard.Build(SpeedView(235.5f, 238f, 236f, 231f), 235.8f);
            Assert.IsTrue(board.FieldTrusted);
            Assert.AreEqual(4, board.Ranked.Count);
            Assert.AreEqual(3, board.Rank, "238 und 236 vor Robs 235,8");
        }

        [Test]
        public void Board_without_speedometer_keeps_the_old_field_behaviour()
        {
            var board = TopSpeedBoard.Build(SpeedView(240f, 249f, 247f), float.NaN);
            Assert.IsTrue(board.FieldTrusted);
            Assert.AreEqual(240f, board.Mine, .01f);
            Assert.AreEqual(3, board.Rank);
        }

        [Test]
        public void Race_debrief_names_236_from_the_speedometer_and_no_field_ranking_when_the_field_is_off()
        {
            // 21:31:18 „Höchsttempo: du 277 km/h, Rang 5. Am schnellsten war Aiden Orta mit 279.“
            string text = SessionDebrief.ComposeRace(SpeedView(277f, 279f, 279f, 277f, 277f), "Rob", new List<ChronicleEntry>(), 0, 235.8f);
            StringAssert.Contains("Dein Höchsttempo: 236 km/h.", text);
            StringAssert.DoesNotContain("277", text);
            StringAssert.DoesNotContain("279", text);
        }

        [Test]
        public void Race_debrief_still_compares_plausible_top_speeds()
        {
            string text = SessionDebrief.ComposeRace(SpeedView(235.5f, 238f, 236f, 231f), "Rob", new List<ChronicleEntry>(), 0, 235.8f);
            StringAssert.Contains("Höchsttempo: du 236 km/h, Rang 3. Am schnellsten war Aiden Orta mit 238.", text);
        }

        private static GameStateData RaceState(int completed)
        {
            var gs = new GameStateData(T.Ticks);
            var s = gs.SessionData;
            s.SessionId = 51; s.SessionType = SessionType.Race; s.SessionPhase = SessionPhase.Green;
            s.ClassPosition = 4; s.OverallPosition = 4; s.CompletedLaps = completed; s.SessionNumberOfLaps = 8;
            s.TrackDefinition = new TrackDefinition("suzuka grandprix", 5753.6f);
            gs.carClass = new CarData.CarClass { carClassEnum = CarData.CarClassEnum.GT3 };
            foreach (var n in new[] { "Aiden Orta", "Dariel Rodriguez", "Peter Hembrow" })
                gs.OpponentData[n] = new OpponentData { DriverRawName = n, IsActive = true, CarClass = gs.carClass };
            gs.Now = T; gs.SourceTelemetryUtc = T;
            return gs;
        }

        [Test]
        public void Live_top_speed_check_does_not_name_the_inflated_field_values()
        {
            // 21:25:39 „Speedtrap: 279, 279 und 277 km/h. Für dich 254 km/h, Platz 20.“
            var gs = RaceState(2);
            var watch = new TopSpeedWatch();
            watch.Evaluate(gs, SpeedView(254f, 279f, 279f, 277f), true, T, 233f);
            var call = watch.Take(gs, T, false, true);
            Assert.IsTrue(call == null || !call.Text.Contains("279") && !call.Text.Contains("254"), call?.Text);
        }

        [Test]
        public void Live_top_speed_check_names_plausible_field_values_with_robs_speedometer()
        {
            var gs = RaceState(2);
            var watch = new TopSpeedWatch();
            watch.Evaluate(gs, SpeedView(232f, 238f, 236f, 230f), true, T, 233f);
            var call = watch.Take(gs, T, false, true);
            Assert.IsNotNull(call, "plausible Topspeed-Ansage muss weiter kommen");
            Assert.AreEqual("field-topspeed", call.Topic);
            StringAssert.Contains("238", call.Text);
            StringAssert.Contains("233", call.Text, "Robs Wert vom Tacho");
        }

        // ---------- A2: Quali-Runden und Gültigkeit ----------

        [Test]
        public void Lap_change_is_seen_from_telemetry_even_when_the_results_skip_a_lap()
        {
            // Quali-IBT: CarIdxLapCompleted 0 → 1 (282,95 s) und 1 → 2 (405,47 s); die Session-Ergebnisse sprangen von 0 auf 2.
            Assert.IsTrue(CrewChiefV4.iRacing.iRacingGameStateMapper.TelemetryLineCrossed(0, 1));
            Assert.IsTrue(CrewChiefV4.iRacing.iRacingGameStateMapper.TelemetryLineCrossed(1, 2));
            Assert.IsFalse(CrewChiefV4.iRacing.iRacingGameStateMapper.TelemetryLineCrossed(2, 2), "keine Linie");
            Assert.IsFalse(CrewChiefV4.iRacing.iRacingGameStateMapper.TelemetryLineCrossed(-1, 0), "Boxenausfahrt: -1 → 0 ist keine gezeitete Runde");
            Assert.IsFalse(CrewChiefV4.iRacing.iRacingGameStateMapper.TelemetryLineCrossed(5, 0), "neue Session");
            Assert.IsFalse(CrewChiefV4.iRacing.iRacingGameStateMapper.TelemetryLineCrossed(int.MinValue, 1), "erster Wert");
        }

        [Test]
        public void No_further_lap_is_announced_once_the_session_lap_limit_is_driven()
        {
            // 21:10:48 „Rob, eine Runde noch“ – Lone Qualify, SessionLaps 2, beide gefahren.
            Assert.IsTrue(SessionLapObserver.LapLimitReached(false, 2, 2));
            Assert.IsFalse(SessionLapObserver.LapLimitReached(false, 2, 1), "nach der ersten Runde ist noch eine erlaubt");
            // Gegenprobe: Zeitqualifying ohne Rundenvorgabe – die letzte Runde bei abgelaufener Uhr bleibt erkennbar.
            Assert.IsFalse(SessionLapObserver.LapLimitReached(true, 2, 5));
            Assert.IsFalse(SessionLapObserver.LapLimitReached(false, 0, 5));
            Assert.IsFalse(SessionLapObserver.LapLimitReached(false, -1, 5));
        }

        // ---------- A4: Bestzeiten über das ganze Rennen ----------

        private static FieldView LapView(params FieldCarView[] others)
        {
            var me = new FieldCarView { Name = "Rob", IsPlayer = true, ClassId = 1, PlaceClass = 4, Place = 4, BestLap = 122.665f, CompletedLaps = 8 };
            var cars = new List<FieldCarView> { me };
            cars.AddRange(others);
            return new FieldView { Utc = T, Sim = "iRacing", Track = "Suzuka", TrackLength = 5753.6f, Session = FieldSession.Race, Phase = FieldPhase.Checkered,
                TimeDuration = 900, Cars = cars, Player = me, RaceMinutes = new[] { 15, -1, -1 }, RaceLaps = new[] { -1, -1, -1 } };
        }

        [Test]
        public void Race_debrief_keeps_the_fastest_lap_of_a_car_that_left_the_live_field()
        {
            // Live 21:24:36 „Dariel Rodriguez 2:01,779“, Bilanz „Andres Llopis, 2:02,279“ und „Deine beste: 2:02,665, Rang 2“.
            var memory = new SessionBestMemory();
            memory.Observe(LapView(new FieldCarView { Name = "Dariel Rodriguez", ClassId = 1, Place = 1, PlaceClass = 1, BestLap = 121.779f, Slot = 5 },
                new FieldCarView { Name = "Peter Hembrow", ClassId = 1, Place = 3, PlaceClass = 3, BestLap = 121.983f, Slot = 6 },
                new FieldCarView { Name = "Andres Llopis", ClassId = 1, Place = 6, PlaceClass = 6, BestLap = 122.279f, Slot = 7 }));
            var end = LapView(new FieldCarView { Name = "Andres Llopis", ClassId = 1, Place = 6, PlaceClass = 6, BestLap = 122.279f, Slot = 7 });
            string text = SessionDebrief.ComposeRace(end, "Rob", new List<ChronicleEntry>(), 0, float.NaN, memory);
            StringAssert.Contains("Schnellste Rennrunde: Dariel Rodriguez, 2:01,779.", text);
            StringAssert.Contains("Deine beste: 2:02,665, Rang 4.", text);
            StringAssert.DoesNotContain("Rang 2", text);
            // Gegenprobe: ohne Gedächtnis bleibt die alte Liste (nur sichtbare Autos).
            string plain = SessionDebrief.ComposeRace(end, "Rob", new List<ChronicleEntry>(), 0);
            StringAssert.Contains("Andres Llopis, 2:02,279", plain);
        }

        // ---------- A5: Schlussphase und Fahrerfrage ----------

        [Test]
        public void Bring_home_plan_is_said_once_and_again_only_when_it_changes()
        {
            RaceGoal.ResetPlan();
            var s = new SessionData { SessionId = 51, SessionType = SessionType.Race, ClassPosition = 4 };
            Assert.IsFalse(RaceGoal.PlanAlreadyTold(s, "Peter Hembrow", 6.7f), "21:28:49 erstmals");
            Assert.IsTrue(RaceGoal.PlanAlreadyTold(s, "Peter Hembrow", 6.7f), "21:29:46 gleich");
            Assert.IsTrue(RaceGoal.PlanAlreadyTold(s, "Peter Hembrow", 6.9f), "21:30:30 gleich");
            Assert.IsFalse(RaceGoal.PlanAlreadyTold(s, "Peter Hembrow", 8.0f), "Abstand deutlich anders");
            Assert.IsFalse(RaceGoal.PlanAlreadyTold(s, "Evan Quetsch", 8.0f), "anderer Vordermann");
            s.ClassPosition = 3;
            Assert.IsFalse(RaceGoal.PlanAlreadyTold(s, "Evan Quetsch", 8.0f), "anderer Platz");
            RaceGoal.ResetPlan();
        }

        [Test]
        public void Routine_waits_while_a_driver_question_is_open_and_the_answer_goes_first()
        {
            DriverRadioGate.Reset();
            var t0 = T;
            Assert.IsFalse(DriverRadioGate.QuestionPending(t0));
            DriverRadioGate.QuestionOpened(t0);
            Assert.IsTrue(DriverRadioGate.QuestionPending(t0.AddSeconds(1.2)), "21:30:30,8: keine Routine 1,2 s nach der Frage");
            DriverRadioGate.QuestionHandled(t0.AddSeconds(3.3));
            Assert.IsTrue(DriverRadioGate.QuestionPending(t0.AddSeconds(4)), "Antwort fertig, aber noch nicht auf Sendung");
            DriverRadioGate.AnswerOnAir();
            Assert.IsFalse(DriverRadioGate.QuestionPending(t0.AddSeconds(4)), "Antwort läuft: danach darf die Crew wieder");
            // Gegenproben: ohne Antwort gibt die Sperre nach der Nachfrist bzw. nach höchstens 20 s frei.
            DriverRadioGate.QuestionOpened(t0);
            DriverRadioGate.QuestionHandled(t0.AddSeconds(2));
            Assert.IsFalse(DriverRadioGate.QuestionPending(t0.AddSeconds(8.5)));
            DriverRadioGate.QuestionOpened(t0);
            Assert.IsFalse(DriverRadioGate.QuestionPending(t0.AddSeconds(21)));
            DriverRadioGate.Reset();
        }

        // ---------- A3: Fahrernamen ----------

        [Test]
        public void Session_info_is_decoded_as_utf8_with_a_1252_fallback()
        {
            string yaml = "DriverInfo:\n Drivers:\n - CarIdx: 7\n   UserName: \"Teodor Hudačin\"\n - CarIdx: 14\n   UserName: \"Linus Kjellström\"\n - CarIdx: 3\n   UserName: \"Michał Gładysz\"\n";
            var bytes = Encoding.UTF8.GetBytes(yaml).Concat(new byte[] { 0, 0xC3, 0x28, 0xFF }).ToArray(); // Rest hinter der Null ist kein UTF-8
            string text = iRSDKSharp.SessionText.Decode(bytes);
            var info = IRacingFieldSource.ParseInfo(text);
            Assert.AreEqual("Teodor Hudačin", info.Names[7]);
            Assert.AreEqual("Linus Kjellström", info.Names[14]);
            Assert.AreEqual("Michał Gładysz", info.Names[3]);
            Assert.AreEqual("Teodor Hudačin", RadioPhraseCatalog.SafeRivalName(info.Names[7]), "kommt so im Funk an");
            Assert.AreEqual("Michał Gładysz", RadioPhraseCatalog.SafeRivalName(info.Names[3]));

            // Ältere Dateien in Windows-1252 bleiben lesbar.
            var legacy = Encoding.GetEncoding(1252).GetBytes("UserName: Linus Kjellström\n");
            StringAssert.Contains("Kjellström", iRSDKSharp.SessionText.Decode(legacy));
        }
    }
}
