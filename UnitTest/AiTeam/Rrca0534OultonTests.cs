using System;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.53.4: Befunde aus Robs iRacing-Abend Oulton Park (FIA F4, 13.12.2026, LiveDiagnostics 20261213T132418-e2eae70044).
    /// Rob: „Werden meine besten Runden noch gespeichert und am Start von Training oder Quali verglichen?“
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0534OultonTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 13, 13, 37, 0, DateTimeKind.Utc);

        private static GameStateData Quali(int laps, bool newLap, bool inPit, float lapTime = -1, int tick = 1)
        {
            var gs = new GameStateData(tick);
            gs.SessionData.SessionId = 3; gs.SessionData.SessionType = SessionType.Qualify; gs.SessionData.SessionPhase = SessionPhase.Green;
            gs.SessionData.CompletedLaps = laps; gs.SessionData.IsNewLap = newLap;
            gs.SessionData.LapTimePrevious = lapTime; gs.SessionData.PreviousLapWasValid = lapTime > 0; gs.SessionData.CurrentLapIsValid = true;
            gs.PitData.InPitlane = inPit;
            return gs;
        }

        [Test]
        public void Fast_lap_after_an_outlap_without_lap_event_is_no_pit_lap()
        {
            // Quali: Box (Strafe absitzen), Outlap, Live-Zähler 0→1 ohne Rundenereignis, schnelle Runde 1→2, die Zeit kommt 3 s später.
            var m = new AiRaceMemory();
            var pit = Quali(0, false, true);
            m.Update(null, pit, T);
            var outlap = Quali(0, false, false, tick: 2);
            m.Update(pit, outlap, T.AddSeconds(10));
            var line1 = Quali(1, false, false, tick: 3);
            m.Update(outlap, line1, T.AddSeconds(96));
            var line2 = Quali(2, false, false, tick: 4);
            m.Update(line1, line2, T.AddSeconds(192));
            var timed = Quali(2, true, false, 96.398f, 5);
            Assert.IsTrue(m.Update(line2, timed, T.AddSeconds(195)));
            var lap = m.GetLaps().Last();
            Assert.AreEqual(2, lap.LapNumber);
            Assert.IsFalse(lap.InPitLap, "die 1:36,398 war eine fliegende Runde");
            Assert.IsTrue(lap.Valid);
        }

        [Test]
        public void A_pit_visit_in_the_lap_still_marks_it_when_the_lap_event_lags()
        {
            var m = new AiRaceMemory();
            var a = Quali(1, false, false);
            m.Update(null, a, T);
            var pit = Quali(1, false, true, tick: 2);
            m.Update(a, pit, T.AddSeconds(40));
            var outOfPit = Quali(1, false, false, tick: 3);
            m.Update(pit, outOfPit, T.AddSeconds(70));
            var line = Quali(2, false, false, tick: 4);
            m.Update(outOfPit, line, T.AddSeconds(120));
            var timed = Quali(2, true, false, 118f, 5);
            m.Update(line, timed, T.AddSeconds(123));
            Assert.IsTrue(m.GetLaps().Last().InPitLap, "Durchfahrt in der Runde bleibt an der Runde");
        }

        [Test]
        public void The_reference_comes_while_rob_is_still_standing_in_the_pits()
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rrca-pb-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new PersonalBestStore(folder, "iRacing");
                var gs = Quali(0, false, true);
                gs.carName = "FIA F4";
                gs.SessionData.TrackDefinition = new TrackDefinition("oulton international", 4286.5f);
                var ctx = RaceFactContext.FromGameState("iRacing", gs, T);
                Assume.That(ctx.IdentityKnown, "Testzustand braucht Auto und Strecke");
                Assert.IsTrue(store.Offer(new PersonalBest { Game = ctx.Game, Car = ctx.Car, Track = ctx.Track, Layout = ctx.Layout, LapSeconds = 96.266f,
                    DateUtc = T.AddDays(-1), FuelAtStart = -1, TrackC = float.NaN, AirC = float.NaN, Rain = -1 }, out _));
                var watch = new PersonalBestWatch();
                watch.Observe(gs, store, "iRacing", "Rob", T);
                watch.Observe(gs, store, "iRacing", "Rob", T.AddSeconds(4));
                var call = watch.Take(gs, T.AddSeconds(4), false, true, true);
                Assert.IsNotNull(call, "in der Box ist Zeit für die Referenz");
                Assert.AreEqual("personal-best-brief", call.Topic);
                StringAssert.Contains("1:36,266", call.Text);
                Assert.IsTrue(call.AllowPitlane);
            }
            finally { try { System.IO.Directory.Delete(folder, true); } catch (Exception) { } }
        }

        [Test]
        public void Rival_pit_exit_is_called_once_and_not_after_a_flicker()
        {
            var rival = new OpponentData { DriverRawName = "Monton Jirasophol", ClassPosition = 9, CompletedLaps = 2, IsActive = true, InPits = false, CanUseName = true };
            GameStateData At(double s)
            {
                var g = new GameStateData(T.AddSeconds(s).Ticks);
                g.SessionData.SessionId = 4; g.SessionData.SessionType = SessionType.Race; g.SessionData.SessionPhase = SessionPhase.Green;
                g.SessionData.ClassPosition = 4; g.OpponentData["7"] = rival; g.Now = T.AddSeconds(s);
                return g;
            }
            var events = new NativeFieldEvents();
            var g0 = At(0); events.CaptureMappedPits(g0, g0);
            rival.InPits = true; var g1 = At(1); events.CaptureMappedPits(g0, g1);
            rival.InPits = false; var g2 = At(5); events.CaptureMappedPits(g1, g2);
            Assert.AreEqual(0, CountExits(events, g2), "6 s Box ist kein Stopp");

            rival.InPits = true; var g3 = At(30); events.CaptureMappedPits(g2, g3);
            rival.InPits = false; var g4 = At(60); events.CaptureMappedPits(g3, g4);
            Assert.AreEqual(1, CountExits(events, g4));
            rival.InPits = true; var g5 = At(70); events.CaptureMappedPits(g4, g5);
            rival.InPits = false; var g6 = At(88); events.CaptureMappedPits(g5, g6);
            Assert.AreEqual(1, CountExits(events, g6), "dieselbe Ausfahrt nicht zweimal");
        }

        private static int CountExits(NativeFieldEvents e, GameStateData gs) => e.PitExitsCaptured;

        [Test]
        public void Rival_names_in_gap_calls_drop_the_iracing_number()
        {
            Assert.AreEqual("Nozomu Totsugawa", RadioPhraseCatalog.SafeRivalName("Nozomu Totsugawa2"));
        }

        [Test]
        public void Podium_with_one_other_name_is_grammatical()
        {
            var gs = new GameStateData(1);
            gs.SessionData.SessionType = SessionType.Race; gs.SessionData.ClassPosition = 3;
            gs.OpponentData["a"] = new OpponentData { DriverRawName = "Nozomu Totsugawa2", ClassPosition = 1, IsActive = true, CanUseName = true };
            gs.OpponentData["b"] = new OpponentData { DriverRawName = "Christian Fahnenbruck", ClassPosition = 2, IsActive = true, CanUseName = true };
            Assert.AreEqual(" Gewonnen hat Nozomu Totsugawa, Zweiter wurde Christian Fahnenbruck.", LapWatch.Podium(gs, true));
        }

        // ---------- Regression (Rob 13.12.): Bestzeit-Referenz in der Box mit der Begrüßung, für alle Sims ----------

        private static GameStateData PitPractice(SessionType type = SessionType.Practice)
        {
            var gs = new GameStateData(T.Ticks);
            gs.SessionData.SessionId = 21; gs.SessionData.SessionType = type; gs.SessionData.SessionPhase = SessionPhase.Green;
            gs.SessionData.TrackDefinition = new TrackDefinition("Donington Park", 0, 3945, new float[] { 0, 0 }, new float[] { 0, 0 });
            gs.carName = "FIA F4";
            gs.PitData.InPitlane = true; gs.PositionAndMotionData.CarSpeed = 0;
            gs.FuelData.FuelUseActive = true; gs.FuelData.FuelLeft = 12;
            return gs;
        }

        private static PersonalBestStore StoreWithBest(string folder, string game, GameStateData gs)
        {
            var store = new PersonalBestStore(folder, game);
            var ctx = RaceFactContext.FromGameState(game, gs, T);
            Assert.IsTrue(ctx.IdentityKnown, game);
            Assert.IsTrue(store.Offer(new PersonalBest { Game = ctx.Game, Car = ctx.Car, Track = ctx.Track, Layout = ctx.Layout, LapSeconds = 90.638f,
                DateUtc = T.AddDays(-2), FuelAtStart = 10.1f, TrackC = 29.4f, AirC = 20f, Rain = 0 }, out _));
            return store;
        }

        [TestCase("iRacing", SessionType.Practice)]
        [TestCase("RaceRoom", SessionType.Qualify)]
        [TestCase("Le Mans Ultimate", SessionType.Practice)]
        [TestCase("Automobilista 2", SessionType.Qualify)]
        [TestCase("Assetto Corsa (64 bit)", SessionType.Practice)]
        public void The_greeting_in_the_pits_carries_time_fuel_and_weather_of_the_stored_best(string game, SessionType type)
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rrca-pb-" + Guid.NewGuid().ToString("N"));
            try
            {
                var gs = PitPractice(type);
                var store = StoreWithBest(folder, game, gs);
                var watch = new PersonalBestWatch();
                string brief = watch.GreetingBrief(gs, store, game, T);
                Assert.IsNotNull(brief, game);
                StringAssert.Contains("1:30,638", brief);
                StringAssert.Contains("10 Litern Sprit", brief);
                StringAssert.Contains("29 Grad Strecke", brief);
                var greeting = new SessionGreetingDirector().CreateCall(new RaceDataContext { GameState = gs, NowUtc = T, LastTelemetryUtc = T },
                    T.AddSeconds(40), "Rob", TeamMember.Ben, brief);
                Assert.IsNotNull(greeting);
                StringAssert.Contains("1:30,638", greeting.Text, "eine Rutsche mit der Begrüßung");
                Assert.IsTrue(greeting.IsValid(gs, T.AddSeconds(1)), "in der Box gültig");

                // Solange die Begrüßung die Referenz trägt, keine zweite Ansage; nach dem Abspielen erledigt.
                watch.Observe(gs, store, game, "Rob", T.AddSeconds(5));
                Assert.IsNull(watch.Take(gs, T.AddSeconds(5), false, true, true));
                watch.GreetingBriefSpoken();
                gs.PitData.InPitlane = false; gs.PositionAndMotionData.CarSpeed = 40;
                watch.Observe(gs, store, game, "Rob", T.AddSeconds(70));
                watch.Observe(gs, store, game, "Rob", T.AddSeconds(80));
                Assert.IsNull(watch.Take(gs, T.AddSeconds(80), false, true, true), "einmal je Sitzung");
                Assert.IsNull(watch.GreetingBrief(gs, store, game, T.AddSeconds(81)));
            }
            finally { try { System.IO.Directory.Delete(folder, true); } catch (Exception) { } }
        }

        [Test]
        public void When_the_greeting_is_lost_the_reference_still_comes_on_its_own()
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rrca-pb-" + Guid.NewGuid().ToString("N"));
            try
            {
                var gs = PitPractice();
                var store = StoreWithBest(folder, "iRacing", gs);
                var watch = new PersonalBestWatch();
                Assert.IsNotNull(watch.GreetingBrief(gs, store, "iRacing", T));
                // Begrüßung nie gespielt: nach einer Minute im Stand kommt die Referenz allein – nie verschluckt.
                watch.Observe(gs, store, "iRacing", "Rob", T.AddSeconds(61));
                watch.Observe(gs, store, "iRacing", "Rob", T.AddSeconds(65));
                var call = watch.Take(gs, T.AddSeconds(65), false, true, true);
                Assert.IsNotNull(call);
                Assert.AreEqual("personal-best-brief", call.Topic);
                Assert.IsTrue(AiTeamService.IsShortTactical(call.Topic), "keine Ruheregel hält sie zurück");
                Assert.IsTrue(call.IsValid(gs, T.AddSeconds(66)));
            }
            finally { try { System.IO.Directory.Delete(folder, true); } catch (Exception) { } }
        }

        [Test]
        public void The_reference_is_short()
        {
            var pb = new PersonalBest { LapSeconds = 90.638f, FuelAtStart = 10.1f, TrackC = 29.4f, AirC = 20f, Rain = 0, DateUtc = T.AddDays(-2), Compound = "Primary" };
            for (int v = 0; v < 12; v++)
                Assert.LessOrEqual(PersonalBestWatch.Briefing(pb, 12, 31, "Rob", v).Length, 230, "Variante " + v);
        }

        [Test]
        public void Saving_keeps_working_after_a_failed_write()
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rrca-pb-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new PersonalBestStore(folder, "iRacing");
                PersonalBest Lap(float s) => new PersonalBest { Game = "iRacing", Car = "FIA F4", Track = "oulton", Layout = "int", LapSeconds = s,
                    DateUtc = T, FuelAtStart = -1, TrackC = float.NaN, AirC = float.NaN, Rain = -1 };
                string file = System.IO.Path.Combine(folder, PersonalBestStore.FileFor("iRacing"));
                Assert.IsTrue(store.Offer(Lap(96.457f), out _));
                Assert.IsTrue(WaitFor(file, "96.457"), "erste Bestzeit steht in der Datei");
                using (new System.IO.FileStream(file, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
                {
                    Assert.IsTrue(store.Offer(Lap(96.3f), out _));
                    System.Threading.Thread.Sleep(2600); // alle Wiederholungen scheitern, solange die Datei gesperrt ist
                }
                Assert.IsTrue(store.Offer(Lap(96.266f), out _));
                Assert.IsTrue(WaitFor(file, "96.266"), "nach einem Schreibfehler wird weiter gespeichert");
                Assert.AreEqual(96.266f, new PersonalBestStore(folder, "iRacing").Find("iRacing", "FIA F4", "oulton", "int").LapSeconds, .0005f);
            }
            finally { try { System.IO.Directory.Delete(folder, true); } catch (Exception) { } }
        }

        private static bool WaitFor(string file, string text)
        {
            for (int i = 0; i < 100; i++)
            {
                try { if (System.IO.File.Exists(file) && System.IO.File.ReadAllText(file).Contains(text)) return true; }
                catch (System.IO.IOException) { }
                System.Threading.Thread.Sleep(50);
            }
            return false;
        }

        // ---------- Regression (Rob 13.12., Rennen Oulton): ElevenLabs leer -> englischer Original-Crew-Chief ----------

        [Test]
        public void Without_elevenlabs_the_crew_keeps_talking_german_with_the_windows_voice()
        {
            if (!WindowsTts.HasVoiceFor("de")) Assert.Ignore("keine deutsche Windows-Stimme installiert");
            byte[] pcm = WindowsTts.Render("Platz 3, eins Komma zwei Sekunden auf Fantauzzi.", "", TeamMember.Ben, "de");
            Assert.Greater(pcm.Length, 24000, "hörbares Audio");
            StringAssert.Contains("Windows-Stimme", CrewVoiceOutage.StatusText("quota_exhausted", true));
            StringAssert.DoesNotContain("Originalstimme", CrewVoiceOutage.StatusText("quota_exhausted", true));
            Assert.IsFalse(WindowsTts.HasVoiceFor("xx"));
        }
    }
}
