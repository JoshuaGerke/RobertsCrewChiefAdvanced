using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.45 Paket 1/2 (Rob 02.12.): „Hintermann holt auf“ vom Abstandswert bis zur letzten Gültigkeitsprüfung vor dem Funk.
    /// Synthetische Sequenzen (gekennzeichnet): Rob P5, González P6 dahinter, Keller P7. Produktionspfad RaceMind.Observe →
    /// GapTrendWatch.Observe → Take → ObservedRaceCall.IsValid, kontrollierte Uhr.
    /// </summary>
    [TestFixture, Category("AiTeam")]
    public class Rrca045GapTrendTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 2, 19, 0, 0, DateTimeKind.Utc);
        private int savedClasses;

        [SetUp]
        public void Setup()
        {
            RadioLanguage.Current = RadioLanguage.German;
            savedClasses = GameStateData.NumberOfClasses;
            GameStateData.NumberOfClasses = 1;
        }

        [TearDown]
        public void Restore() { GameStateData.NumberOfClasses = savedClasses; }

        private static OpponentData Car(string name, string number, int classPosition) => new OpponentData
        {
            DriverRawName = name, CarNumber = number, ClassPosition = classPosition, OverallPosition = classPosition,
            IsActive = true, CompletedLaps = 4, DistanceRoundTrack = 800
        };

        /// <summary>Synthetisch: Rennrunde mit Rob P5 und González direkt dahinter (Keller P7).</summary>
        internal static GameStateData Lap(int completed, DateTime at, bool gonzalezBehind = true, float gapBehind = -1, bool derived = false)
        {
            var s = new GameStateData(at.Ticks);
            s.SessionData.SessionId = 45; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = 5; s.SessionData.OverallPosition = 5; s.SessionData.CompletedLaps = completed;
            s.SessionData.NumCarsOverall = 10; s.SessionData.NumCarsInPlayerClass = 10;
            s.SessionData.SessionNumberOfLaps = 30; s.SessionData.SessionLapsRemaining = 30 - completed;
            s.SessionData.TrackDefinition = new TrackDefinition("Spa", 7004f);
            s.SessionData.IsNewLap = true;
            s.PositionAndMotionData.CarSpeed = 50; s.PositionAndMotionData.DistanceRoundTrack = 5;
            var gonzalez = Car("Carlos González", "17", gonzalezBehind ? 6 : 7);
            var keller = Car("Jonas Keller", "31", gonzalezBehind ? 7 : 6);
            s.OpponentData["gonzalez"] = gonzalez; s.OpponentData["keller"] = keller;
            s.OpponentData["front"] = Car("Lena Vogt", "8", 4);
            s.SessionData.OpponentKeyBehind = gonzalezBehind ? "gonzalez" : "keller";
            s.SessionData.TimeDeltaBehind = gapBehind; s.SessionData.TimeDeltaBehindIsDerived = derived;
            s.SessionData.LapsDeltaBehind = 0;
            return s;
        }

        private static RaceGapMeasurement Gap(float seconds, RaceGapKind kind, DateTime at) => new RaceGapMeasurement(seconds, kind, at);

        /// <summary>Fährt die Runden mit den angegebenen Abständen (gleiche Messart) über den Produktionspfad.</summary>
        private static ObservedRaceCall Drive(RaceMind mind, GapTrendWatch watch, float[] gaps, RaceGapKind[] kinds, out GameStateData last, out DateTime at)
        {
            last = null; at = T;
            for (int i = 0; i < gaps.Length; i++)
            {
                at = T.AddSeconds(130 * (i + 1));
                var gs = Lap(2 + i, at, true, gaps[i]);
                var ctx = new RaceDataContext { GameState = gs, NowUtc = at, LastTelemetryUtc = at, SendDriverNames = true };
                mind.Observe(gs, at, false, null, Gap(gaps[i], kinds[i], at), null, () => ctx);
                watch.Observe(gs, mind, () => ctx, at);
                last = gs;
            }
            return watch.Take(last, at, false, true);
        }

        private static RaceGapKind[] Same(int n, RaceGapKind k) { var a = new RaceGapKind[n]; for (int i = 0; i < n; i++) a[i] = k; return a; }

        [Test]
        public void Closing_rear_rival_gets_the_existing_call_with_his_name_and_direction()
        {
            var mind = new RaceMind(); var watch = new GapTrendWatch();
            var call = Drive(mind, watch, new[] { 3.2f, 2.8f, 2.4f, 2.0f }, Same(4, RaceGapKind.SimulatorTiming), out var gs, out var at);
            Assert.IsNotNull(call, "González holt 0,4 s je Runde auf: vorhandene Trendmeldung");
            Assert.AreEqual("gap-trend", call.Topic);
            Assert.AreEqual(TeamMember.Ben, call.Member);
            StringAssert.Contains("González", call.Text);
            StringAssert.Contains("4 Zehntel", call.Text);
            Assert.IsTrue(call.IsValid(Lap(5, at.AddSeconds(2), true, 1.98f), at.AddSeconds(2)), "unveränderte Lage: Meldung bleibt gültig");
        }

        [Test]
        public void Rival_swap_before_audio_start_discards_the_old_prediction()
        {
            var mind = new RaceMind(); var watch = new GapTrendWatch();
            var call = Drive(mind, watch, new[] { 3.2f, 2.8f, 2.4f, 2.0f }, Same(4, RaceGapKind.SimulatorTiming), out var gs, out var at);
            Assert.IsNotNull(call);
            // González biegt in die Box bzw. fällt zurück, Keller übernimmt P6. Rob bleibt P5.
            var swapped = Lap(5, at.AddSeconds(3), false, 2.1f);
            Assert.IsFalse(call.IsValid(swapped, at.AddSeconds(3)), "veraltete González-Prognose darf nicht über Keller gesprochen werden");
        }

        [Test]
        public void New_rear_rival_gets_a_trend_only_from_his_own_measurements()
        {
            var mind = new RaceMind(); var watch = new GapTrendWatch();
            Drive(mind, watch, new[] { 3.2f, 2.8f, 2.4f }, Same(3, RaceGapKind.SimulatorTiming), out var gs, out var at);
            // Ab jetzt ist Keller dahinter: seine Werte zählen erst ab der ersten eigenen Messung.
            for (int i = 0; i < 3; i++)
            {
                var t = at.AddSeconds(130 * (i + 1));
                var live = Lap(5 + i, t, false, 2.0f - .4f * i + 1f);
                var ctx = new RaceDataContext { GameState = live, NowUtc = t, LastTelemetryUtc = t };
                mind.Observe(live, t, false, null, Gap(2.0f - .4f * i + 1f, RaceGapKind.SimulatorTiming, t), null, () => ctx);
                watch.Observe(live, mind, () => ctx, t);
                Assert.IsNull(watch.Take(live, t, false, true), "Keller hat noch keine vier eigenen Messungen (Runde " + (i + 1) + ")");
            }
        }

        [Test]
        public void A_change_of_measurement_kind_is_not_a_trend()
        {
            // Spieladapter-Abstand an der Linie, dann interpolierter Abstand am 5-m-Punkt: Wechsel des Messpunkts, kein Aufholen.
            var mind = new RaceMind(); var watch = new GapTrendWatch();
            var kinds = new[] { RaceGapKind.SimulatorTiming, RaceGapKind.SimulatorTiming, RaceGapKind.InterpolatedTiming, RaceGapKind.InterpolatedTiming };
            var call = Drive(mind, watch, new[] { 3.2f, 2.8f, 2.4f, 2.0f }, kinds, out var gs, out var at);
            Assert.IsNull(call, "Werte aus zwei Messarten ergeben keinen Trend");
            Assert.AreEqual(2, mind.Rear.Gaps.Count, "Verlauf beginnt mit der neuen Messart neu");
        }

        [Test]
        public void One_faster_lap_is_not_a_trend()
        {
            var mind = new RaceMind(); var watch = new GapTrendWatch();
            var call = Drive(mind, watch, new[] { 3.0f, 3.0f, 3.0f, 2.2f }, Same(4, RaceGapKind.SimulatorTiming), out var gs, out var at);
            Assert.IsNull(call, "eine einzelne schnellere Runde beweist keinen Trend");
        }

        [Test]
        public void Repeated_reads_of_the_same_lap_do_not_add_samples()
        {
            var mind = new RaceMind();
            var at = T.AddSeconds(130);
            var gs = Lap(2, at, true, 3.0f);
            var ctx = new RaceDataContext { GameState = gs, NowUtc = at, LastTelemetryUtc = at };
            for (int i = 0; i < 5; i++)
                mind.Observe(gs, at.AddMilliseconds(50 * i), false, null, Gap(3.0f - .1f * i, RaceGapKind.SimulatorTiming, at), null, () => ctx);
            Assert.AreEqual(1, mind.Rear.Gaps.Count, "dieselbe Runde, mehrfach gelesen: ein Messpunkt");
        }

        [Test]
        public void New_session_with_the_same_slot_does_not_inherit_the_history()
        {
            var mind = new RaceMind(); var watch = new GapTrendWatch();
            Drive(mind, watch, new[] { 3.2f, 2.8f, 2.4f }, Same(3, RaceGapKind.SimulatorTiming), out var gs, out var at);
            var t = at.AddSeconds(600);
            var next = Lap(2, t, true, 2.0f); next.SessionData.SessionId = 46;
            var ctx = new RaceDataContext { GameState = next, NowUtc = t, LastTelemetryUtc = t };
            mind.Observe(next, t, false, null, Gap(2.0f, RaceGapKind.SimulatorTiming, t), null, () => ctx);
            watch.Observe(next, mind, () => ctx, t);
            Assert.AreEqual(1, mind.Rear.Gaps.Count, "neue Session: Verlauf beginnt leer");
            Assert.IsNull(watch.Take(next, t, false, true));
        }

        [Test]
        public void Real_ams2_watkins_glen_catch_up_is_still_called()
        {
            // Anonymisierter Realwert (AMS2 Watkins Glen 01.12., Mitschnitt 15837b7ca4): Abstand nach vorn zum selben Gegner an der
            // Linie, Runden 3–6: 14,23 → 12,44 → 9,25 → 6,47 s. 0.44 meldete „2,6 s pro Runde, in etwa 3 Runden dran“, nach
            // Runde 9 war Rob dran. Die Meldung war richtig und muss mit 0.45 genauso kommen.
            var mind = new RaceMind(); var watch = new GapTrendWatch();
            float[] gaps = { 14.23285f, 12.44391f, 9.25348f, 6.47198f };
            GameStateData last = null; DateTime at = T;
            for (int i = 0; i < gaps.Length; i++)
            {
                at = T.AddSeconds(108 * (i + 1));
                var gs = Lap(3 + i, at, true, 4f);
                gs.SessionData.OpponentKeyInFront = "front"; gs.OpponentData["front"].DriverRawName = "Gegner A"; gs.OpponentData["front"].CarNumber = "A";
                gs.SessionData.TimeDeltaFront = gaps[i]; gs.SessionData.LapsDeltaFront = 0;
                var ctx = new RaceDataContext { GameState = gs, NowUtc = at, LastTelemetryUtc = at, SendDriverNames = true };
                mind.Observe(gs, at, false, Gap(gaps[i], RaceGapKind.SimulatorTiming, at), Gap(4f, RaceGapKind.SimulatorTiming, at), null, () => ctx);
                watch.Observe(gs, mind, () => ctx, at);
                last = gs;
            }
            var call = watch.Take(last, at, false, true);
            Assert.IsNotNull(call, "realer Aufholtrend nach vorn bleibt erkannt");
            StringAssert.Contains("Gegner A", call.Text);
            StringAssert.Contains("2,6", call.Text);
            StringAssert.Contains("3 Runden", call.Text);
        }
    }
}
