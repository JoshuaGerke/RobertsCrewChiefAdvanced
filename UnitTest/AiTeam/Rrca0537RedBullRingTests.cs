using System;
using CrewChiefV4.AiTeam;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.53.7: Befunde aus Robs RaceRoom-Rennen Red Bull Ring (20.12.2026, Startplatz 5 → Platz 3, Build 0.53.6,
    /// LiveDiagnostics 20261220T171802-5602c4ae67).
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0537RedBullRingTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 20, 18, 1, 25, DateTimeKind.Utc);

        [Test]
        public void Last_lap_waits_for_the_sim_lap_count_while_the_field_picture_lags()
        {
            // An der Linie: Lagebild noch auf der alten Runde, nur Crew Chiefs Schätzung „1“. Eine Sekunde später zählte das Lagebild 1.
            Assert.IsTrue(LapWatch.WaitForLapCount(1, true, true, .1f));
            Assert.IsTrue(LapWatch.WaitForLapCount(-1, false, false, 1f));
            Assert.IsFalse(LapWatch.WaitForLapCount(1, false, false, 1.1f), "Lagebild zählt: sofort ansagen");
            Assert.IsFalse(LapWatch.WaitForLapCount(1, true, true, 3.1f), "nach 3 s nicht länger warten");
            Assert.IsFalse(LapWatch.WaitForLapCount(1, true, false, .1f), "ohne Lagebild bleibt es beim alten Ablauf");
        }

        [Test]
        public void Rear_pressure_only_when_the_gap_is_near_its_recent_low()
        {
            // Emilio Castellano: 0,6 s, dann zurückgefallen auf 2,0 s – „Du bekommst Gesellschaft“ war falsch.
            Assert.IsFalse(ActiveRaceObserver.RearGapNearRecentLow(2.0f, .6f));
            Assert.IsTrue(ActiveRaceObserver.RearGapNearRecentLow(1.1f, 1.0f), "kleines Rauschen");
            Assert.IsTrue(ActiveRaceObserver.RearGapNearRecentLow(.8f, .8f), "schließt wirklich auf");
        }

        [Test]
        public void Time_left_mark_drops_right_after_the_crew_said_the_time()
        {
            TimeLeftWatch.ResetMentions();
            Assert.IsFalse(TimeLeftWatch.SaidMomentsAgo("session_time_remaining_crossed_10_minutes", T));
            TimeLeftWatch.NoteSpoken("Sergio Menarguez Mora liegt 3,4 Sekunden vor dir. 10 Minuten bleiben dir noch.", T);
            Assert.IsTrue(TimeLeftWatch.SaidMomentsAgo("session_time_remaining_crossed_10_minutes", T.AddSeconds(24)));
            Assert.IsFalse(TimeLeftWatch.SaidMomentsAgo("session_time_remaining_crossed_2_minutes", T.AddSeconds(24)), "zwei Minuten kommen immer");
            Assert.IsFalse(TimeLeftWatch.SaidMomentsAgo("session_time_remaining_crossed_10_minutes", T.AddSeconds(70)));
            TimeLeftWatch.ResetMentions();
        }
    }
}
