using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.AiTeam.Hazards;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.47, Rob 04.12.: „Ben redet beim Rennstart zu viel.“ Belegt mit RaceRoom Silverstone (Rennen 23:02:53 Ortszeit) und der
    /// iRacing-Practice Zandvoort vom selben Abend. Alles Wichtige kommt vor dem Start, bei Grün nur ein kurzer Startruf, danach Ruhe
    /// bis auf Spotter, Gefahren voraus und wichtige Warnungen.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca047StartTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 4, 22, 2, 53, DateTimeKind.Utc);
        private string wasLanguage;
        private bool wasDeterministic;
        private GameEnum wasGame;

        [SetUp]
        public void SetUp()
        {
            wasLanguage = RadioLanguage.Current; RadioLanguage.Current = RadioLanguage.German;
            wasGame = Game.game; Game.game = GameEnum.RACE_ROOM; // sonst gilt das zuletzt gefahrene Spiel aus den Einstellungen
            wasDeterministic = RadioVariants.Deterministic; RadioVariants.Deterministic = true;
            FuelCarry.Reset(); RaceRhythm.PlentyLeftNow = true;
        }

        [TearDown]
        public void TearDown()
        {
            RadioLanguage.Current = wasLanguage; RadioVariants.Deterministic = wasDeterministic; Game.game = wasGame;
            FuelCarry.Reset(); RaceRhythm.PlentyLeftNow = true;
        }

        private static GameStateData Race(SessionPhase phase)
        {
            var gs = new GameStateData(T.Ticks);
            gs.SessionData.SessionId = 3; gs.SessionData.SessionType = SessionType.Race; gs.SessionData.SessionPhase = phase;
            gs.SessionData.ClassPosition = 14; gs.SessionData.TrackDefinition = new TrackDefinition("Silverstone Circuit - Modern", 5891);
            gs.carClass = new CarData.CarClass(); gs.carName = "DTM 2026";
            gs.PositionAndMotionData.CarSpeed = 0;
            return gs;
        }

        // ---------- Startruf ----------

        [Test]
        public void Start_call_is_one_short_shout_with_six_variants_per_language()
        {
            foreach (var lang in new[] { RadioLanguage.German, RadioLanguage.English, RadioLanguage.Spanish })
            {
                RadioLanguage.Current = lang;
                var calls = RaceSituationWatch.StartCalls;
                Assert.AreEqual(6, calls.Count, lang);
                Assert.AreEqual(6, calls.Distinct().Count(), lang);
                foreach (var c in calls)
                {
                    Assert.LessOrEqual(c.Split(' ').Length, 4, lang + ": kurz – " + c);
                    StringAssert.DoesNotContain("Rob", c, "ohne Namen, ohne Ratschlag");
                    Assert.IsTrue(RaceSituationWatch.IsPreparedPhrase(c), "vorbereitet, damit er sofort kommt: " + c);
                    CollectionAssert.Contains(RaceSituationWatch.PreparedPhrases("Rob").ToList(), c);
                }
            }
        }

        [Test]
        public void Green_gives_one_short_call_that_dies_after_four_seconds()
        {
            var watch = new RaceSituationWatch();
            var call = watch.Evaluate(Race(SessionPhase.Countdown), Race(SessionPhase.Green), T, "Rob").Single();
            Assert.AreEqual("race-start", call.Topic);
            CollectionAssert.Contains(RaceSituationWatch.StartCalls.ToList(), call.Text);
            var green = Race(SessionPhase.Green);
            Assert.IsTrue(call.IsValid(green, T.AddSeconds(3.5)));
            Assert.IsFalse(call.IsValid(green, T.AddSeconds(4.5)), "Silverstone: „Grün, los geht's!“ 4 s nach dem Start hilft nicht mehr");
        }

        [Test]
        public void Crew_Chief_green_triggers_the_call_once_and_never_twice()
        {
            // Projektregel: Grün erkennt Crew Chief. Manueller Formationsstart: kein Phasenwechsel, nur Crew Chiefs „green green green“.
            var watch = new RaceSituationWatch();
            var green = Race(SessionPhase.Green); green.PositionAndMotionData.CarSpeed = 40;
            Assert.IsEmpty(watch.Evaluate(green, green, T, "Rob"));
            watch.NoteCrewChiefGreen(T.AddMilliseconds(50));
            var call = watch.Evaluate(green, green, T.AddMilliseconds(100), "Rob").Single();
            Assert.AreEqual("race-start", call.Topic); Assert.AreEqual("crew_chief_green", call.Evidence);
            watch.NoteCrewChiefGreen(T.AddMilliseconds(150));
            Assert.IsEmpty(watch.Evaluate(green, green, T.AddMilliseconds(200), "Rob"), "ein Startruf je Start");

            // Phasenwechsel und Crew Chiefs Grün im selben Moment (RaceRoom Silverstone 22:02:53.214/.229): ein Ruf.
            var both = new RaceSituationWatch();
            Assert.AreEqual(1, both.Evaluate(Race(SessionPhase.Countdown), green, T, "Rob").Count(c => c.Topic == "race-start"));
            both.NoteCrewChiefGreen(T.AddMilliseconds(20));
            Assert.IsFalse(both.Evaluate(green, green, T.AddMilliseconds(100), "Rob").Any(c => c.Topic == "race-start"));

            // Zu alt: kein später Startruf.
            var late = new RaceSituationWatch();
            late.NoteCrewChiefGreen(T);
            Assert.IsEmpty(late.Evaluate(green, green, T.AddSeconds(4), "Rob"));
        }

        [Test]
        public void Crew_Chief_green_does_not_override_a_waiting_RaceRoom_start_group()
        {
            var before = Race(SessionPhase.Formation); var waiting = Race(SessionPhase.Green);
            RaceRoomStart(before, T, 1, 0); RaceRoomStart(waiting, T.AddMilliseconds(100), 1, 0);
            var watch = new RaceSituationWatch();
            watch.Evaluate(before, before, T, "Rob");
            watch.NoteCrewChiefGreen(T.AddMilliseconds(100));
            Assert.IsFalse(watch.Evaluate(before, waiting, T.AddMilliseconds(100), "Rob").Any(c => c.Topic == "race-start"),
                "Crew Chiefs Grün gilt der ersten Gruppe, unsere wartet");
        }

        [Test]
        public void Crew_Chief_green_message_is_recognised_and_its_own_voice_prevents_a_second_call()
        {
            Assert.IsTrue(AiTeamService.CrewChiefGreen("lap_counter/green_green_green", null));
            Assert.IsTrue(AiTeamService.CrewChiefGreen("x", new[] { "lap_counter/green_green_green" }));
            Assert.IsFalse(AiTeamService.CrewChiefGreen("lap_counter/get_ready", new[] { "lap_counter/get_ready" }));
            Assert.IsTrue(AiTeamService.CrewChiefSpeaksGreen(false, true), "Originalstimme an: Crew Chief sagt Grün, die Crew schweigt");
            Assert.IsFalse(AiTeamService.CrewChiefSpeaksGreen(true, true), "Crew ersetzt Crew Chief: die Crew sagt Grün");
            Assert.IsFalse(AiTeamService.CrewChiefSpeaksGreen(false, false));
        }

        [Test]
        public void Only_one_formation_call_before_the_start()
        {
            var watch = new RaceSituationWatch(); var gs = Race(SessionPhase.Formation); gs.PositionAndMotionData.CarSpeed = 20;
            int count = 0;
            for (int s = 0; s <= 300; s++) count += watch.Evaluate(gs, gs, T.AddSeconds(s), "Rob").Count(c => c.Topic == "formation");
            Assert.AreEqual(1, count);
        }

        [Test]
        public void A_cut_start_call_returns_only_within_the_start_window()
        {
            var cut = new PlaybackOutcome { State = AudioState.Interrupted, PlayedSeconds = .28, LengthSeconds = 2.0 };
            // Silverstone: Saras „links“ schnitt den Startruf nach 0,28 s ab.
            var live = Rrca055MustSayTests.Race(5, session: 0);
            ObservedRaceCall Start() => new ObservedRaceCall { Topic = "race-start", Text = "Rob, Grün, los geht's, viel Erfolg!", DetectedUtc = T, ExpiresUtc = T + RaceSituationWatch.StartCallLife, Priority = 6, Position = -1 };
            Assert.IsNotNull(Rrca055MustSayTests.Again(live, Start(), cut, T.AddSeconds(2)));
            Assert.IsNull(Rrca055MustSayTests.Again(live, Start(), cut, T.AddSeconds(4.5)), "4 s nach Grün nie mehr");
            var repeat = Rrca055MustSayTests.Again(live, Start(), cut, T.AddSeconds(1));
            Assert.AreEqual("Grün, los!", repeat.Text);
            Assert.AreEqual(T + RaceSituationWatch.StartCallLife, repeat.ExpiresUtc);
        }

        [Test]
        public void Start_call_cuts_the_greeting_but_never_the_spotter_or_an_answer()
        {
            // Silverstone: Bens Begrüßung (Stufe 3) lief bis 1,7 s nach Grün.
            Assert.IsTrue(CrewSpeechPolicy.StartCutsPreStartTalk("race-start"));
            Assert.IsFalse(CrewSpeechPolicy.StartCutsPreStartTalk("greeting"));
            Assert.IsTrue(CrewSpeechPolicy.CanInterruptForResult(true, false, false, 3, "greeting", "race-start"));
            Assert.IsTrue(CrewSpeechPolicy.CanInterruptForResult(true, false, false, 3, "formation", "race-start"));
            Assert.IsFalse(CrewSpeechPolicy.CanInterruptForResult(true, true, false, 20, null, "race-start"), "Spotter bleibt");
            Assert.IsFalse(CrewSpeechPolicy.CanInterruptForResult(true, false, false, 7, "warning-flag-8", "race-start"), "Warnung bleibt");
        }

        // ---------- Vor dem Start: alles Wichtige ----------

        [Test]
        public void Race_greeting_is_a_brief_with_distance_grid_slot_weather_and_fuel_plan()
        {
            var practice = Race(SessionPhase.Green); practice.SessionData.SessionType = SessionType.Practice; practice.SessionData.SessionId = 2;
            FuelCarry.Remember(practice, 2.0f, 4);
            var gs = Race(SessionPhase.Gridwalk);
            gs.SessionData.SessionNumberOfLaps = 10; gs.SessionData.SessionLapsRemaining = 10;
            gs.FuelData.FuelUseActive = true; gs.FuelData.FuelLeft = 30f;
            var ctx = new RaceDataContext { GameState = gs, NowUtc = T, LastTelemetryUtc = T, Memory = new AiRaceMemory() };
            var call = new SessionGreetingDirector().CreateCall(ctx, T.AddSeconds(45), "Rob", TeamMember.Ben);
            Assert.IsNotNull(call);
            StringAssert.Contains("Rennen über 10 Runden.", call.Text);
            StringAssert.Contains("Startplatz 14", call.Text);
            StringAssert.Contains("Sprit laut Training: reicht bis ins Ziel.", call.Text);
            Assert.Less(call.Text.IndexOf("Startplatz", StringComparison.Ordinal), call.Text.IndexOf("Sprit", StringComparison.Ordinal),
                "Startplatz vor der Strategie: das Wichtigste zuerst, falls die Ampel früh angeht");
            Assert.AreEqual(1, System.Text.RegularExpressions.Regex.Matches(call.Text, "Ben").Count, "Ben meldet sich einmal");
            foreach (var tail in new[] { "Daten laufen", "Funk steht", "Wir sind startklar", "Auf unserer Seite" })
                StringAssert.DoesNotContain(tail, call.Text, "vor dem Rennen nur ein kurzer Gruß");

            gs.FuelData.FuelLeft = 19f;
            StringAssert.Contains("reicht nicht", SessionGreetingDirector.FuelPlan(ctx));
            FuelCarry.Reset();
            Assert.AreEqual("", SessionGreetingDirector.FuelPlan(ctx), "ohne Training keine geratene Strategie");
        }

        [Test]
        public void Race_distance_is_spoken_in_minutes_hours_or_laps_in_all_languages()
        {
            var s = new SessionData { SessionHasFixedTime = true, SessionTotalRunTime = 900 };
            Assert.AreEqual(" über 15 Minuten", SessionGreetingDirector.RaceDistance(s));
            s.SessionTotalRunTime = 6 * 3600; Assert.AreEqual(" über 6 Stunden", SessionGreetingDirector.RaceDistance(s));
            s = new SessionData { SessionNumberOfLaps = 12 };
            Assert.AreEqual(" über 12 Runden", SessionGreetingDirector.RaceDistance(s));
            RadioLanguage.Current = RadioLanguage.English; Assert.AreEqual(", 12 laps", SessionGreetingDirector.RaceDistance(s));
            RadioLanguage.Current = RadioLanguage.Spanish; Assert.AreEqual(" a 12 vueltas", SessionGreetingDirector.RaceDistance(s));
            Assert.AreEqual("", SessionGreetingDirector.RaceDistance(new SessionData()));
        }

        [Test]
        public void Greeting_never_talks_into_the_start()
        {
            Assert.AreEqual("Okay Rob, Ben hier.", SessionGreetingDirector.ShortOpening("Okay Rob, Ben hier. Daten laufen, die Box ist besetzt."));
            Assert.AreEqual("Hallo Rob, Ben am Funk.", SessionGreetingDirector.ShortOpening("Hallo Rob, Ben am Funk."));
            Assert.AreEqual("Willkommen zurück im Auto, Rob. Ben hier.", SessionGreetingDirector.ShortOpening("Willkommen zurück im Auto, Rob. Ben hier."));
            Assert.AreEqual("Funkcheck, Rob. Ben hier, die Crew steht.", SessionGreetingDirector.ShortOpening("Funkcheck, Rob. Ben hier, die Crew steht."));
            Assert.IsTrue(SessionGreetingDirector.BeforeStart(Race(SessionPhase.Gridwalk)));
            Assert.IsTrue(SessionGreetingDirector.BeforeStart(Race(SessionPhase.Formation)));
            Assert.IsFalse(SessionGreetingDirector.BeforeStart(Race(SessionPhase.Countdown)), "Ampel läuft");
            Assert.IsFalse(SessionGreetingDirector.BeforeStart(Race(SessionPhase.Green)), "nach Grün keine Begrüßung");
            var pit = Race(SessionPhase.Green); pit.PitData.InPitlane = true;
            Assert.IsTrue(SessionGreetingDirector.BeforeStart(pit), "Start aus der Boxengasse");

            var ctx = new RaceDataContext { GameState = Race(SessionPhase.Gridwalk), NowUtc = T, LastTelemetryUtc = T, Memory = new AiRaceMemory() };
            var call = new SessionGreetingDirector().CreateCall(ctx, T.AddSeconds(45), "Rob", TeamMember.Ben);
            Assert.IsTrue(call.IsValid(Race(SessionPhase.Gridwalk), T.AddSeconds(1)));
            Assert.IsFalse(call.IsValid(Race(SessionPhase.Green), T.AddSeconds(2)), "wartende Begrüßung entfällt bei Grün");
        }

        // ---------- Nach dem Start: Ruhe ----------

        [Test]
        public void Start_phase_keeps_spotter_hazards_ahead_and_warnings_but_drops_rear_incidents()
        {
            var start = new RadioSituation { StartPhase = true, Now = T.AddSeconds(21) };
            // Silverstone 22:03:13: „Unfall hinter dir, Bernard Claassens steht.“ 21 s nach Grün.
            Assert.AreEqual(RadioVerdict.Drop, RadioDirectorPolicy.Decide("warning-incident-behind", start, out string why));
            Assert.AreEqual("race_start_phase_essentials_only", why);
            foreach (var keep in new[] { "race-hazard-ahead", "warning-flag-8", "spotter", "damage", "warning-engine-oil", "race-start" })
                Assert.AreEqual(RadioVerdict.Send, RadioDirectorPolicy.Decide(keep, start, out _), keep);
            Assert.AreEqual(RadioVerdict.Send, RadioDirectorPolicy.Decide("warning-incident-behind", new RadioSituation { Now = T }, out _),
                "nach der Startphase wieder");
        }

        // ---------- Funkbilanz ----------

        [Test]
        public void Radio_balance_ignores_a_finished_flag_left_over_from_the_previous_session()
        {
            string folder = Path.Combine(Path.GetTempPath(), "funkbilanz-" + Guid.NewGuid().ToString("N"));
            try
            {
                var b = new RadioBalance { WriteReports = true, Folder = folder };
                b.FeedLine(Line(0, "session.start", "{\"game\":\"RaceRoom\",\"track\":\"Silverstone\",\"session_type\":\"Race\"}"));
                // Silverstone 22:01:49: Rennen geladen, Phase noch „Finished“ aus dem Training; Grün erst 22:02:53.
                for (int s = 1; s <= 60; s++) b.FeedLine(Line(s, "telemetry", "{\"session_type\":\"Race\",\"phase\":\"Finished\"}"));
                for (int s = 61; s <= 250; s++) b.FeedLine(Line(s, "telemetry", "{\"session_type\":\"Race\",\"phase\":\"Green\"}"));
                Assert.IsFalse(Directory.Exists(folder) && Directory.GetFiles(folder).Length > 0, "0.46 schrieb hier schon nach 3 min");
                for (int s = 251; s <= 1000; s++) b.FeedLine(Line(s, "telemetry", "{\"session_type\":\"Race\",\"phase\":\"Green\"}"));
                b.FeedLine(Line(1001, "telemetry", "{\"session_type\":\"Race\",\"phase\":\"Finished\"}"));
                Assert.IsFalse(Directory.Exists(folder) && Directory.GetFiles(folder).Length > 0);
                b.FeedLine(Line(1190, "telemetry", "{\"session_type\":\"Race\",\"phase\":\"Finished\"}"));
                Assert.AreEqual(1, Directory.GetFiles(folder).Length, "nach dem echten Ziel");
                Assert.Greater(b.GreenMinutes, 15, "die Bilanz deckt das ganze Rennen ab");
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        // ---------- Training ----------

        [Test]
        public void Practice_debrief_needs_driving_in_that_session()
        {
            // iRacing Zandvoort 22:39: Einstieg mit Restzeit 0, „das Training ist durch“ dreimal, bevor Rob gefahren war.
            Assert.IsFalse(SessionDebrief.PlayerDrove(null));
            Assert.IsFalse(SessionDebrief.PlayerDrove(new FieldCarView { IsPlayer = true }));
            Assert.IsTrue(SessionDebrief.PlayerDrove(new FieldCarView { IsPlayer = true, TopSpeed = 40 }));
            Assert.IsTrue(SessionDebrief.PlayerDrove(new FieldCarView { IsPlayer = true, CompletedLaps = 1 }));
            Assert.IsTrue(SessionDebrief.PlayerDrove(new FieldCarView { IsPlayer = true, FastestAnyLap = 95.2f }));
        }

        [Test]
        public void Long_halt_in_practice_is_no_pit_stop_announcement()
        {
            // iRacing Zandvoort 22:52: „Boxenstopp gemessen: … Stand 400,9 … Gesamt 419,3.“
            var m = new PitStopTimer.Measurement { Stopped = true, StationarySeconds = 400.9f, TotalSeconds = 419.3f };
            Assert.IsTrue(PitStopTimer.LongNonRaceHalt(SessionType.Practice, m));
            Assert.IsFalse(PitStopTimer.LongNonRaceHalt(SessionType.Race, m), "im Rennen ist auch ein langer Reparaturstopp ein Stopp");
            Assert.IsFalse(PitStopTimer.LongNonRaceHalt(SessionType.Practice, new PitStopTimer.Measurement { Stopped = true, StationarySeconds = 25 }));
        }

        private static void RaceRoomStart(GameStateData gs, DateTime at, int mode, int phase)
        {
            var driver = new CrewChiefV4.RaceRoom.RaceRoomData.DriverData {
                DriverInfo = new CrewChiefV4.RaceRoom.RaceRoomData.DriverInfo { SlotId = 7 }, StartPhase = phase };
            var raw = new CrewChiefV4.RaceRoom.RaceRoomData.RaceRoomShared {
                VersionMajor = 3, VersionMinor = 6, StartMode = mode,
                AllDriversOffset = System.Runtime.InteropServices.Marshal.OffsetOf(typeof(CrewChiefV4.RaceRoom.RaceRoomData.RaceRoomShared), "NumCars").ToInt32(),
                DriverDataSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(CrewChiefV4.RaceRoom.RaceRoomData.DriverData)),
                VehicleInfo = new CrewChiefV4.RaceRoom.RaceRoomData.DriverInfo { SlotId = 7 },
                DriverData = new[] { driver }, NumCars = 1 };
            gs.rawGameData = new CrewChiefV4.RaceRoom.R3ESharedMemoryReader.R3EStructWrapper { ticksWhenRead = at.Ticks, data = raw };
        }

        private static string Line(double seconds, string kind, string data) =>
            "{\"utc\":\"" + T.AddSeconds(seconds).ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\",\"kind\":\"" + kind + "\",\"data\":" + data + "}";
    }
}
