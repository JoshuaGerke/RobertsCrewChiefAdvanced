using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.53.3: Befunde aus Robs iRacing-Rennen Summit Point (FIA F4, 12.12.2026, LiveDiagnostics 20261212T135717-0b156b84de),
    /// das erste Rennen, in dem der 0.53-Code wirklich lief.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0533SummitTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 12, 14, 15, 34, DateTimeKind.Utc);

        private static GameStateData Race(DateTime now)
        {
            var s = new GameStateData(now.Ticks);
            s.SessionData.SessionId = 11; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = 18; s.SessionData.CompletedLaps = 1;
            return s;
        }

        [Test]
        public void Rival_pit_visit_is_seen_when_the_sim_reuses_the_same_opponent_objects()
        {
            // iRacing übernimmt die Gegnerliste des vorigen Takts als dieselben Objekte: „vorher“ und „jetzt“ sind dasselbe Auto.
            var rival = new OpponentData { DriverRawName = "Liaoyuan Lyu", ClassPosition = 9, CompletedLaps = 1, IsActive = true, InPits = false };
            var before = Race(T); var now = Race(T.AddMilliseconds(16));
            before.OpponentData["26"] = rival; now.OpponentData = before.OpponentData;
            var events = new NativeFieldEvents();
            events.CaptureMappedPits(before, now);           // erster Takt: Zustand merken
            rival.InPits = true;                             // Einfahrt, im selben Objekt
            var later = Race(T.AddMilliseconds(32)); later.OpponentData = before.OpponentData;
            events.CaptureMappedPits(now, later);
            events.Observe(later, T.AddMilliseconds(32), null, true);
            var call = events.Take(later, T.AddMilliseconds(32), false, true, false);
            Assert.IsNotNull(call, "Boxeneinfahrt erkannt");
            StringAssert.Contains("Liaoyuan Lyu", call.Text);

            rival.InPits = false;                            // Ausfahrt, im selben Objekt
            var exit = Race(T.AddSeconds(20)); exit.OpponentData = before.OpponentData;
            var events2 = new NativeFieldEvents();
            rival.InPits = true; events2.CaptureMappedPits(later, later);
            rival.InPits = false; events2.CaptureMappedPits(later, exit);
            events2.Observe(exit, T.AddSeconds(20), null, true);
            var out_ = events2.Take(exit, T.AddSeconds(20), false, true, false);
            Assert.IsNotNull(out_, "Boxenausfahrt erkannt");
            StringAssert.Contains("Liaoyuan Lyu", out_.Text);
        }

        [Test]
        public void Repair_stop_in_lap_one_is_no_pit_lane_start()
        {
            // Start als 8. auf der Strecke, Unfall, in Runde 1 zur Reparatur: „Platz 18, 1 abgegeben seit der Startampel“.
            RaceStartLatch.Reset();
            try
            {
                var s = new SessionData { SessionId = 11, SessionType = SessionType.Race, SessionPhase = SessionPhase.Gridwalk, ClassPosition = 8 };
                RaceStartLatch.Observe(s, false);
                s.SessionPhase = SessionPhase.Green; RaceStartLatch.Observe(s, false);
                s.ClassPosition = 15; RaceStartLatch.Observe(s, true);
                s.ClassPosition = 17; RaceStartLatch.Observe(s, false);
                Assert.IsFalse(RaceStartLatch.FromPitlane(s));
                Assert.AreEqual(8, RaceStartLatch.Position(s));
            }
            finally { RaceStartLatch.Reset(); }
        }

        [Test]
        public void Passing_a_stopped_car_is_no_overtake()
        {
            Assert.IsTrue(DriverJudgementWatch.PassedSlowCar(0f, 30f), "steht");
            Assert.IsTrue(DriverJudgementWatch.PassedSlowCar(13f, 40f), "rollt mit einem Drittel");
            Assert.IsFalse(DriverJudgementWatch.PassedSlowCar(36f, 40f), "echter Zweikampf");
        }

        [Test]
        public void With_the_repair_flag_mik_says_box_not_stay_out()
        {
            var d = new CarDamageData { DamageEnabled = true, RepairRequired = true, RepairOptional = true, ImpactPeakG = 30, ImpactKind = "car" };
            string before = RepairPicture.Report(d, false, true, out _);
            StringAssert.Contains("Kommt die Reparaturflagge, sofort rein", before);
            d.RepairFlag = true;
            string flag = RepairPicture.Report(d, false, true, out _);
            StringAssert.Contains("diese Runde rein", flag);
            StringAssert.DoesNotContain("bleib draußen", flag);
        }

        [Test]
        public void Limiter_on_the_way_to_a_repair_is_no_warning()
        {
            var gs = Race(T);
            gs.PitData.limiterStatus = PitData.LimiterStatus.ACTIVE; gs.PositionAndMotionData.CarSpeed = 20;
            Assert.IsTrue(LimiterWatch.OnTrack(gs));
            gs.PenaltiesData.HasMeatballFlag = true;
            Assert.IsFalse(LimiterWatch.OnTrack(gs));
        }

        [Test]
        public void Race_ends_for_a_car_parked_in_the_pits_at_the_flag()
        {
            var v = new FieldView { Utc = T, Sim = "iRacing", Track = "Summit", Session = FieldSession.Race, Phase = FieldPhase.Checkered,
                Player = new FieldCarView { IsPlayer = true, Motion = CarMotion.InPit, InPit = true, MotionSinceUtc = T.AddSeconds(-30) } };
            string latch = null;
            Assert.IsFalse(AiTeamService.RaceFinishLatched(v, "k", ref latch), "gerade erst reingekommen");
            v.Player = new FieldCarView { IsPlayer = true, Motion = CarMotion.InPit, InPit = true, MotionSinceUtc = T.AddMinutes(-7) };
            Assert.IsTrue(AiTeamService.RaceFinishLatched(v, "k", ref latch), "seit sieben Minuten in der Box");
        }
    }
}
