using System;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.54, Paket B: Fakten direkt vor dem Sprechen prüfen. Belege aus Robs Fahrten vom 21.12.2026 (AMS2 Istanbul Training und
    /// Mantorp Rennen, LiveDiagnostics 20261221T175511-a9b4e527c0).
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca054FreshFactsTests
    {
        [Test]
        public void One_bad_lap_never_turns_into_a_two_second_sector_advantage()
        {
            // RaceRoom Mantorp 23.12.2026: 49,7-s-Runden, Gimenez 0,5 s dahinter, gemeldet wurden 2,8 s. Nachgestellt: eine langsame Runde.
            var own = new System.Collections.Generic.List<float[]> { new[] { 23.6f, 16.2f, 18.4f }, new[] { 15.2f, 16.1f, 18.4f }, new[] { 15.1f, 16.2f, 18.5f } };
            var rival = new System.Collections.Generic.List<float[]> { new[] { 15.1f, 16.2f, 18.5f }, new[] { 15.2f, 16.1f, 18.4f }, new[] { 15.1f, 16.2f, 18.4f } };
            Assert.AreEqual(-1, BattleSectorWatch.DecisiveSector(own, rival, false, out _));
            var slow = new System.Collections.Generic.List<float[]> { new[] { 18f, 16.2f, 18.4f }, new[] { 18f, 16.2f, 18.4f }, new[] { 18f, 16.2f, 18.4f } };
            Assert.AreEqual(-1, BattleSectorWatch.DecisiveSector(slow, rival, false, out _), "2,9 s je Sektor sind kein Zweikampf");
            Assert.AreEqual(-1, BattleSectorWatch.DecisiveBestSector(new[] { 18f, 16.2f, 18.4f }, new[] { 15.1f, 16.2f, 18.4f }, false, out _));
        }

        [Test]
        public void A_struck_lap_is_never_the_own_best_lap()
        {
            // RaceRoom Mantorp 23.12.: „49,310, aber gestrichen“, in der Bilanz „Deine beste: 49,310, Rang 19“. Gültig war 49,415.
            var struck = new[] { 49.31f, 48.9f };
            Assert.AreEqual(49.415f, CrewChiefV4.AiTeam.Field.FieldPicture.OwnBest(49.3101f, 49.415f, struck));
            Assert.AreEqual(49.415f, CrewChiefV4.AiTeam.Field.FieldPicture.OwnBest(49.415f, 49.415f, struck), "die gültige Zeit bleibt");
            Assert.AreEqual(49.31f, CrewChiefV4.AiTeam.Field.FieldPicture.OwnBest(49.31f, 49.31f, struck), "dieselbe Zeit einmal gültig gefahren");
            Assert.IsNaN(CrewChiefV4.AiTeam.Field.FieldPicture.OwnBest(49.31f, float.NaN, struck), "keine gültige Runde");
        }

        private static readonly DateTime T = new DateTime(2026, 12, 21, 19, 45, 0, DateTimeKind.Utc);
        private bool wasDeterministic; private string wasLanguage;

        [SetUp] public void SetUp() { wasDeterministic = RadioVariants.Deterministic; wasLanguage = RadioLanguage.Current; RadioVariants.Deterministic = true; RadioLanguage.Current = RadioLanguage.German; }
        [TearDown] public void TearDown() { RadioVariants.Deterministic = wasDeterministic; RadioLanguage.Current = wasLanguage; }

        private static GameStateData State(SessionType type, int place)
        {
            var s = new GameStateData(T.Ticks) { carClass = new CarData.CarClass { carClassEnum = CarData.CarClassEnum.GT3 } };
            s.SessionData.SessionId = 54; s.SessionData.SessionType = type; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.TrackDefinition = new TrackDefinition("Mantorp", 0, 3106, new float[] { 0, 0 }, new float[] { 0, 0 });
            s.SessionData.ClassPosition = s.SessionData.OverallPosition = place; s.SessionData.CompletedLaps = 10; s.SessionData.CurrentLapIsValid = true;
            s.PositionAndMotionData.CarSpeed = 40; s.SessionData.LapsDeltaFront = s.SessionData.LapsDeltaBehind = 0;
            return s;
        }

        private static OpponentData Car(GameStateData s, string name, int place, float best = -1)
        {
            var car = new OpponentData { DriverRawName = name, ClassPosition = place, OverallPosition = place, CompletedLaps = 10, CarClass = s.carClass, CurrentBestLapTime = best, Speed = 40 };
            s.OpponentData[name] = car;
            return car;
        }

        private static RaceDataContext Context(GameStateData s, DateTime now) =>
            new RaceDataContext { GameState = s, NowUtc = now, LastTelemetryUtc = now, SendDriverNames = true, GameName = "Automobilista 2" };

        /// <summary>Rob (40 m/s) läuft auf einen Überrundeten (20 m/s) auf; liefert die erste Ansage und den Zeitpunkt.</summary>
        private static ObservedRaceCall Approach(GameStateData s, OpponentData lapped, TrackAwareness tracks, BackmarkerWatch watch, string rear, out double at)
        {
            lapped.CompletedLaps = 9; lapped.Speed = 20;
            for (at = 0; at < 14; at += .1)
            {
                Step(s, lapped, tracks, watch, rear, at);
                var call = watch.Take(s, T.AddSeconds(at), false, true);
                if (call != null) return call;
            }
            Assert.Fail("keine Ansage zum Überrundeten");
            return null;
        }

        private static void Step(GameStateData s, OpponentData lapped, TrackAwareness tracks, BackmarkerWatch watch, string rear, double at)
        {
            s.PositionAndMotionData.DistanceRoundTrack = 500 + (float)at * 40;
            lapped.DistanceRoundTrack = 900 + (float)at * 20;
            tracks.Observe(s, T.AddSeconds(at));
            watch.Observe(s, tracks.Snapshot, null, true, null, rear, T.AddSeconds(at));
        }

        [Test]
        public void Backmarker_call_reads_the_rival_behind_just_before_speaking()
        {
            // 20:45 Uhr: „Ah GUN lauert 0,2 Sekunden hinter dir“ – er war da schon 4,5 s voraus.
            var s = State(SessionType.Race, 5);
            var lapped = Car(s, "Bob", 14); var rival = Car(s, "Ah GUN", 6);
            s.SessionData.OpponentKeyBehind = "Ah GUN"; s.SessionData.TimeDeltaBehind = .2f;
            var tracks = new TrackAwareness(); var watch = new BackmarkerWatch();
            var call = Approach(s, lapped, tracks, watch, "Ah GUN", out double at);
            Assert.IsTrue(call.RefreshBeforeSpeak(Context(s, T.AddSeconds(at))));
            StringAssert.Contains("Ah GUN", call.Text, "dicht dahinter gehört er in die Ansage");
            StringAssert.Contains("0,2", call.Text);

            rival.ClassPosition = rival.OverallPosition = 5; s.SessionData.ClassPosition = s.SessionData.OverallPosition = 6;
            s.SessionData.OpponentKeyBehind = null; s.SessionData.OpponentKeyInFront = "Ah GUN"; s.SessionData.TimeDeltaFront = 4.5f;
            Step(s, lapped, tracks, watch, null, at + .1);
            Assert.IsFalse(call.IsValid(s, T.AddSeconds(at + .1)), "der genannte Hintermann ist vorbei");
            Assert.IsTrue(call.RefreshBeforeSpeak(Context(s, T.AddSeconds(at + .1))));
            StringAssert.DoesNotContain("Ah GUN", call.Text);
            StringAssert.Contains("Bob", call.Text);
        }

        [Test]
        public void Backmarker_seconds_are_measured_again_and_a_passed_car_is_no_news()
        {
            var s = State(SessionType.Race, 5);
            var lapped = Car(s, "Bob", 14);
            var tracks = new TrackAwareness(); var watch = new BackmarkerWatch();
            var call = Approach(s, lapped, tracks, watch, null, out double at);
            StringAssert.Contains("12 Sekunden", call.Text);
            for (int i = 0; i < 30; i++) { at += .1; Step(s, lapped, tracks, watch, null, at); }
            Assert.IsTrue(call.RefreshBeforeSpeak(Context(s, T.AddSeconds(at))));
            StringAssert.Contains("9 Sekunden", call.Text, "drei Sekunden später sind es neun, nicht zwölf");
            Assert.IsTrue(call.IsValid(s, T.AddSeconds(at)));

            // Rob ist vorbei: Der Wagen liegt hinter ihm.
            lapped.DistanceRoundTrack = s.PositionAndMotionData.DistanceRoundTrack - 30;
            tracks.Observe(s, T.AddSeconds(at + .1));
            watch.Observe(s, tracks.Snapshot, null, true, null, null, T.AddSeconds(at + .1));
            Assert.IsFalse(call.IsValid(s, T.AddSeconds(at + .1)));
            Assert.IsFalse(call.RefreshBeforeSpeak(Context(s, T.AddSeconds(at + .1))), "verworfen statt zu spät gesagt");
        }

        [Test]
        public void Slower_neighbour_on_the_timesheet_is_never_called_faster()
        {
            // 19:40 Uhr: „Scar steht bei 1:46,674, 16,6 Sekunden schneller als du“ bei eigener 1:30,041.
            var s = State(SessionType.Practice, 3); s.SessionData.PlayerLapTimeSessionBest = 90.041f;
            var scar = Car(s, "Scar", 2, 106.674f); s.SessionData.OpponentKeyInFront = "Scar";
            for (int v = 0; v < 8; v++) Assert.IsNull(AiRadioSchedule.Compose("ahead", Context(s, T), v));
            scar.CurrentBestLapTime = 89.373f;
            Assert.IsTrue(Enumerable.Range(0, 8).Select(v => AiRadioSchedule.Compose("ahead", Context(s, T), v)).Any(t => t != null && t.Contains("0,7 Sekunden schneller")));
        }

        [Test]
        public void Class_best_needs_place_and_timesheet()
        {
            // 19:44 Uhr: „Damit hast du die Klassenbestzeit!“ auf Platz 3; Scars echte Bestzeit kannte die App nicht.
            var s = State(SessionType.Practice, 3); s.SessionData.PlayerLapTimeSessionBest = 89.796f;
            Car(s, "Scar", 1, 106.674f); Car(s, "JJ", 2, 89.9f);
            Assert.IsFalse(TimesheetProof.BestTime(s, null, 89.796f, 90.041f));
            Assert.IsFalse(TimesheetProof.Reliable(s));
            s.SessionData.ClassPosition = 1; s.OpponentData["Scar"].ClassPosition = 3;
            Assert.IsTrue(TimesheetProof.BestTime(s, null, 89.796f, 90.041f), "Platz 1 und keiner schneller");
            s.OpponentData["JJ"].CurrentBestLapTime = 89.5f;
            Assert.IsFalse(TimesheetProof.BestTime(s, null, 89.796f, 90.041f), "einer war schneller");
        }

        [Test]
        public void Class_best_is_praised_although_the_place_follows_a_tick_later()
        {
            var s = State(SessionType.Qualify, 3); s.SessionData.PlayerLapTimeSessionBest = 90f;
            Car(s, "A", 1, 90.3f); Car(s, "B", 2, 90.6f);
            Assert.IsTrue(TimesheetProof.BestTime(s, null, 90f, 91f));
            s.OpponentData.Remove("B");
            Assert.IsFalse(TimesheetProof.BestTime(s, null, 90f, 91f), "einer vor Rob fehlt in den Daten");
        }

        [Test]
        public void Rival_best_counts_only_with_a_consistent_timesheet()
        {
            var s = State(SessionType.Practice, 4); s.SessionData.PlayerLapTimeSessionBest = 92f;
            var a = Car(s, "A", 1, 91f); var b = Car(s, "B", 3, 90.5f); Car(s, "C", 2, 91.5f);
            Assert.IsTrue(TimesheetProof.BestTime(s, b, 90.5f, -1), "B ist gerade erst schneller geworden");
            a.CurrentBestLapTime = 95f;
            Assert.IsFalse(TimesheetProof.BestTime(s, b, 90.5f, -1), "der Erste mit 95 vor dem Zweiten mit 91,5: Zeiten unvollständig");
        }

        [Test]
        public void Departed_driver_is_mentioned_once()
        {
            // „meps war mit 1:28,620 schneller, ist aber nicht mehr in der Session“ kam in 25 Minuten fünfmal.
            string key = "meps|" + Guid.NewGuid();
            Assert.IsTrue(AiRadioSchedule.DepartedNews(key, T));
            Assert.IsTrue(AiRadioSchedule.DepartedNews(key, T.AddSeconds(20)), "Auffrischen vor dem Sprechen");
            Assert.IsFalse(AiRadioSchedule.DepartedNews(key, T.AddMinutes(5)));
            Assert.IsTrue(AiRadioSchedule.DepartedNews(key, T.AddMinutes(13)));
        }
    }
}
