using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.45 Paket 2.9 (Rob 02.12.): Crew Chief (Timings, Abstand nach hinten „holt auf“) und RRCA (Abstandstrend über Runden)
    /// melden dieselbe Beobachtung – derselbe Gegner kommt näher. Es darf genau eine Meldung durch. Die eigene Taktung jeder
    /// Quelle bleibt unverändert. Synthetische Sequenzen (gekennzeichnet): Rob P5, González P6, Keller P7.
    /// Produktionspfad: GapTrendWatch.Take bzw. NativeTimingEvents.Take → CrewMemory.NothingNew/Remember (Ausgabeprüfung).
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca045DuplicateTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 2, 19, 0, 0, DateTimeKind.Utc);
        private int savedClasses; private bool savedPitting, savedFormation;

        [SetUp]
        public void Setup()
        {
            RadioLanguage.Current = RadioLanguage.German;
            savedClasses = GameStateData.NumberOfClasses; GameStateData.NumberOfClasses = 1;
            savedPitting = CrewChiefV4.Events.PitStops.isPittingThisLap; savedFormation = GameStateData.onManualFormationLap;
            CrewChiefV4.Events.PitStops.isPittingThisLap = false; GameStateData.onManualFormationLap = false;
        }

        [TearDown]
        public void Restore()
        {
            GameStateData.NumberOfClasses = savedClasses;
            CrewChiefV4.Events.PitStops.isPittingThisLap = savedPitting; GameStateData.onManualFormationLap = savedFormation;
        }

        /// <summary>Synthetisch: Lage mit gesetzter Klasse und Quellzeit, wie Crew Chiefs Timings sie sieht.</summary>
        private static GameStateData State(int completed, DateTime at, float gapBehind, bool gonzalezBehind = true)
        {
            var s = Rrca045GapTrendTests.Lap(completed, at, gonzalezBehind, gapBehind);
            s.SourceTelemetryUtc = at;
            s.carClass = new CarData.CarClass { carClassEnum = CarData.CarClassEnum.GT3 };
            s.SessionData.SessionStartTime = T.AddMinutes(-5);
            foreach (var op in s.OpponentData.Values) { op.CarClass = s.carClass; op.CompletedLaps = completed; }
            return s;
        }

        /// <summary>RRCA: González holt vier Runden lang 0,4 s je Runde auf (3,2 → 2,0 s).</summary>
        private static ObservedRaceCall RrcaTrend(out GameStateData last, out DateTime at)
        {
            var mind = new RaceMind(); var watch = new GapTrendWatch();
            last = null; at = T;
            float[] gaps = { 3.2f, 2.8f, 2.4f, 2.0f };
            for (int i = 0; i < gaps.Length; i++)
            {
                at = T.AddSeconds(130 * (i + 1));
                var gs = State(2 + i, at, gaps[i]);
                var ctx = new RaceDataContext { GameState = gs, NowUtc = at, LastTelemetryUtc = at, SendDriverNames = true };
                mind.Observe(gs, at, false, null, new RaceGapMeasurement(gaps[i], RaceGapKind.SimulatorTiming, at), null, () => ctx);
                watch.Observe(gs, mind, () => ctx, at);
                last = gs;
            }
            return watch.Take(last, at, false, true);
        }

        /// <summary>Crew Chief Timings: Entscheidung „Abstand nach hinten“ mit Trend, über die bestehende Übergabe.</summary>
        private static ObservedRaceCall Native(GameStateData s, NativeTimingTrend trend, string key = "gonzalez")
        {
            var fact = NativeTimingFact.Capture(s, key, NativeTimingRelation.ClassBehind, trend, s.SessionData.TimeDeltaBehind, 0);
            Assert.IsNotNull(fact, "Crew-Chief-Entscheidung muss gültig erfasst sein");
            var q = new NativeTimingEvents(); q.Capture(fact); q.Observe(s, s.Now, null, true);
            var call = q.Take(new RaceDataContext { GameState = s, NowUtc = s.Now, LastTelemetryUtc = s.Now, SendDriverNames = true }, false, true, false);
            Assert.IsNotNull(call, "Crew-Chief-Meldung kommt über den bestehenden Ausgabepfad");
            return call;
        }

        [Test]
        public void Rrca_trend_first_then_crew_chief_closing_on_the_same_rival_is_one_message()
        {
            var memory = new CrewMemory();
            var trend = RrcaTrend(out var gs, out var at);
            Assert.IsNotNull(trend); Assert.IsFalse(memory.NothingNew(trend, at, out _));
            memory.Remember(trend, at);
            var cc = State(5, at.AddSeconds(40), 1.9f);
            var native = Native(cc, NativeTimingTrend.Decreasing);
            Assert.IsTrue(memory.NothingNew(native, at.AddSeconds(40), out string why), "derselbe Gegner holt auf: schon gemeldet");
            StringAssert.Contains("same_observation", why);
        }

        [Test]
        public void Crew_chief_closing_first_then_rrca_trend_on_the_same_rival_is_one_message()
        {
            var memory = new CrewMemory();
            var trendState = RrcaTrend(out var gs, out var at);
            var cc = State(5, at.AddSeconds(-30), 2.0f);
            var native = Native(cc, NativeTimingTrend.Decreasing);
            Assert.IsFalse(memory.NothingNew(native, at.AddSeconds(-30), out _));
            memory.Remember(native, at.AddSeconds(-30));
            Assert.IsTrue(memory.NothingNew(trendState, at, out _), "RRCA wiederholt die Crew-Chief-Beobachtung nicht");
        }

        [Test]
        public void Crew_chief_own_cadence_is_unchanged()
        {
            // Gegenprobe: zwei Crew-Chief-Meldungen zum selben Gegner folgen weiter Crew Chiefs eigener Taktung.
            var memory = new CrewMemory();
            var first = Native(State(3, T.AddSeconds(390), 2.4f), NativeTimingTrend.Decreasing);
            memory.Remember(first, T.AddSeconds(390));
            var second = Native(State(4, T.AddSeconds(520), 2.0f), NativeTimingTrend.Decreasing);
            Assert.IsFalse(memory.NothingNew(second, T.AddSeconds(520), out _));
        }

        [Test]
        public void Other_rival_or_other_direction_is_still_reported()
        {
            var memory = new CrewMemory();
            var trend = RrcaTrend(out var gs, out var at);
            memory.Remember(trend, at);
            // Keller ist jetzt dahinter: anderer Gegner, eigene Meldung.
            var keller = Native(State(5, at.AddSeconds(40), 1.9f, false), NativeTimingTrend.Decreasing, "keller");
            Assert.IsFalse(memory.NothingNew(keller, at.AddSeconds(40), out _), "anderer Gegner");
            // González fällt zurück: andere Beobachtung als „holt auf“.
            var away = Native(State(5, at.AddSeconds(40), 2.6f), NativeTimingTrend.Increasing);
            Assert.IsFalse(memory.NothingNew(away, at.AddSeconds(40), out _), "Lücke wächst: neue Beobachtung");
        }

        [Test]
        public void Same_observation_window_ends_after_the_crew_memory_window()
        {
            var memory = new CrewMemory();
            var trend = RrcaTrend(out var gs, out var at);
            memory.Remember(trend, at);
            var later = at.Add(CrewMemory.Window).AddSeconds(5);
            var native = Native(State(7, later, 1.5f), NativeTimingTrend.Decreasing);
            Assert.IsFalse(memory.NothingNew(native, later, out _), "nach dem Fenster wieder meldbar");
        }
    }
}
