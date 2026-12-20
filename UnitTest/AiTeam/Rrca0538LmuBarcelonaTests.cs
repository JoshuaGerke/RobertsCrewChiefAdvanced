using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.Audio;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.53.8: Befunde aus Robs LMU-Rennen Barcelona (20.12.2026, GT3, Start 12 → Ziel 17, Build 0.53.7,
    /// LiveDiagnostics 20261220T183128-37d817b058 und 20261220T193232-08c11e92b3).
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0538LmuBarcelonaTests
    {
        [Test]
        public void Session_end_purge_keeps_crew_clips()
        {
            string id = "ai_team_info_" + Guid.NewGuid().ToString("N");
            Assert.IsTrue(AudioPlayer.KeepOnPurge(id, true), "Zielansage und Bilanz bleiben beim Session-Ende");
            Assert.IsTrue(AudioPlayer.KeepOnPurge("COMPOUND_" + id, true));
            Assert.IsFalse(AudioPlayer.KeepOnPurge(id, false), "andere Purges (Start, Schaden) verwerfen weiterhin");
            Assert.IsFalse(AudioPlayer.KeepOnPurge("position/p3", true));
            Assert.IsTrue(AudioPlayer.KeepOnPurge(AudioPlayer.RETAIN_ON_SESSION_END + "_x", false));
        }

        [Test]
        public void Lmu_lap_with_a_time_counts()
        {
            // Runde 6: 1:44,872 mit Tracklimit-Warnung, von LMU gewertet – Mik sagte „ohne Wertung“.
            Assert.IsTrue(AiRaceMemory.LapValid(true, 104.87164f, false, true));
            Assert.IsFalse(AiRaceMemory.LapValid(true, -1f, true, false), "„--.----“ in LMU = gestrichen");
            Assert.IsFalse(AiRaceMemory.LapValid(false, 104.8f, true, true), "andere Sims unverändert");
            Assert.IsTrue(AiRaceMemory.LapValid(false, 104.8f, true, false));
        }

        [Test]
        public void No_position_loss_call_in_the_start_scrum()
        {
            Assert.IsTrue(ActiveRaceObserver.StartScrum(true, 0, TimeSpan.FromSeconds(4)));
            Assert.IsFalse(ActiveRaceObserver.StartScrum(true, 0, TimeSpan.FromSeconds(21)));
            Assert.IsFalse(ActiveRaceObserver.StartScrum(true, 1, TimeSpan.FromSeconds(4)));
            Assert.IsFalse(ActiveRaceObserver.StartScrum(false, 0, TimeSpan.FromSeconds(4)));
            Assert.IsFalse(ActiveRaceObserver.StartScrum(true, 0, DateTime.UtcNow - DateTime.MinValue), "ohne Grün-Zeitpunkt nichts sperren");
        }

        [Test]
        public void Class_note_sits_with_the_position()
        {
            if (!RadioLanguage.IsGerman) Assert.Ignore("deutscher Text");
            Assert.AreEqual("Rob, wir sind von Klassenplatz 10 auf 14 zurückgefallen.",
                ActiveRaceObserver.InClass("Rob, wir sind von Platz 10 auf 14 zurückgefallen.", true));
            Assert.AreEqual("Wir sind auf Klassenplatz 14 gerutscht, vorher 11. Ruhig bleiben und neu sortieren.",
                ActiveRaceObserver.InClass("Wir sind auf 14 gerutscht, vorher 11. Ruhig bleiben und neu sortieren.", true));
            Assert.AreEqual("Wir sind auf 14 gerutscht.", ActiveRaceObserver.InClass("Wir sind auf 14 gerutscht.", false));
        }

        [Test]
        public void Qualifying_result_waits_for_a_settled_position()
        {
            Assert.IsFalse(QualifyingResultWatch.PositionSettled(TimeSpan.FromSeconds(2), true), "LMU: 11 stand nur 17 s");
            Assert.IsTrue(QualifyingResultWatch.PositionSettled(TimeSpan.FromSeconds(20), true));
            Assert.IsTrue(QualifyingResultWatch.PositionSettled(TimeSpan.Zero, false), "andere Sims unverändert");
        }

        [Test]
        public void Gap_longer_than_a_lap_is_not_free_air()
        {
            Assert.IsFalse(RaceInsightWatch.PlausibleGap(155.4f, 104.9f));
            Assert.IsTrue(RaceInsightWatch.PlausibleGap(26.1f, 104.9f));
            Assert.IsTrue(RaceInsightWatch.PlausibleGap(-1f, 104.9f), "kein Vordermann");
        }

        [Test]
        public void Damage_loss_needs_matching_laps()
        {
            Assert.IsFalse(PitDamageWatch.ConsistentAfterLaps(new[] { 123.93f, 105.50f }), "8,6 s aus einer Ausreißerrunde");
            Assert.IsTrue(PitDamageWatch.ConsistentAfterLaps(new[] { 107.2f, 106.4f }));
        }

        [Test]
        public void Lmu_track_limits_speak_only_full_points_and_the_last_step()
        {
            Assert.AreEqual(0, LMUTrackLimitPoints.Level(.2));
            Assert.AreEqual(1, LMUTrackLimitPoints.Level(.97));
            Assert.IsFalse(LMUTrackLimitPoints.SpeakStep(0, 0, false), "0,2 von 3 bleibt im Log");
            Assert.IsTrue(LMUTrackLimitPoints.SpeakStep(1, 0, false));
            Assert.IsFalse(LMUTrackLimitPoints.SpeakStep(1, 1, false), "1,5 nach 1 nicht noch einmal");
            Assert.IsTrue(LMUTrackLimitPoints.SpeakStep(2, 2, true), "vor der Strafe immer");
        }
    }
}
