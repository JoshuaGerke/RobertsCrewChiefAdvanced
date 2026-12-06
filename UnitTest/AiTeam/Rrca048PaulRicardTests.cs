using System;
using System.Collections.Generic;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.48, LMU Paul Ricard 05.12.2026 (Zeitrennen, Rob vom Führenden überrundet, Durchfahrtsstrafe, Schaden repariert).
    /// Belegt mit LiveDiagnostics und dem LMU-Ergebnis derselben Session.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca048PaulRicardTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 5, 16, 40, 0, DateTimeKind.Utc);
        private string wasLanguage;
        private bool wasDeterministic;

        [SetUp]
        public void SetUp()
        {
            wasLanguage = RadioLanguage.Current; RadioLanguage.Current = RadioLanguage.German;
            wasDeterministic = RadioVariants.Deterministic; RadioVariants.Deterministic = true;
            IncidentWatch.LastGenericPenaltyUtc = DateTime.MinValue; NativeRaceControl.LastServedUtc = DateTime.MinValue;
        }

        [TearDown]
        public void TearDown()
        {
            RadioLanguage.Current = wasLanguage; RadioVariants.Deterministic = wasDeterministic;
            IncidentWatch.LastGenericPenaltyUtc = DateTime.MinValue; NativeRaceControl.LastServedUtc = DateTime.MinValue;
        }

        private static GameStateData Race()
        {
            var gs = new GameStateData(T.Ticks);
            gs.SessionData.SessionId = 7; gs.SessionData.SessionType = SessionType.Race; gs.SessionData.SessionPhase = SessionPhase.Green;
            gs.SessionData.CompletedLaps = 12; gs.SessionData.ClassPosition = 9;
            gs.SessionData.TrackDefinition = new TrackDefinition("Circuit Paul Ricard", 5770);
            return gs;
        }

        private static FieldView View(float leaderGapS, int lapDelta = 1, int classId = 1, int place = 1)
        {
            var player = new FieldCarView { Slot = 0, IsPlayer = true, ClassId = 1, Place = 9, PlaceClass = 9, Name = "Rob" };
            var leader = new FieldCarView { Slot = 4, ClassId = classId, Place = place, PlaceClass = place, Name = "Lukas Berger", GapS = leaderGapS, LapDelta = lapDelta };
            return new FieldView { Utc = T, Session = FieldSession.Race, Player = player, Cars = new List<FieldCarView> { player, leader } };
        }

        // ---------- Überrundung durch den Führenden ----------

        [Test]
        public void Leader_coming_up_to_lap_is_announced_early_by_sara_with_name_and_gap()
        {
            var watch = new LappingWatch(); var gs = Race();
            for (int i = 0; i <= 8; i++) watch.Observe(gs, View(-3.4f + i * .1f), true, T.AddMilliseconds(500 * i));
            var now = T.AddSeconds(4);
            var call = watch.Take(gs, now, false, true, true);
            Assert.IsNotNull(call, "nach 3 s stetig hinter Rob kommt die Vorwarnung");
            Assert.AreEqual("traffic-lapping", call.Topic);
            Assert.AreEqual(TeamMember.Sara, call.Member);
            StringAssert.Contains("Führende", call.Text);
            StringAssert.Contains("Lukas Berger", call.Text);
            Assert.IsTrue(LappingWatch.CoversBlue(now.AddSeconds(5)), "die blaue Flagge danach bringt nichts Neues");
        }

        [Test]
        public void Lapping_call_needs_three_seconds_same_class_and_goes_to_ben_without_sara()
        {
            var gs = Race();
            var watch = new LappingWatch();
            watch.Observe(gs, View(-2f), true, T); watch.Observe(gs, View(-2f), true, T.AddSeconds(1));
            Assert.IsNull(watch.Take(gs, T.AddSeconds(1), false, true, true), "nur kurz hinter Rob: noch nichts");

            watch = new LappingWatch();
            for (int i = 0; i <= 8; i++) watch.Observe(gs, View(-2f, classId: 2), true, T.AddMilliseconds(500 * i));
            Assert.IsNull(watch.Take(gs, T.AddSeconds(4), false, true, true), "andere Klasse: eigener Mehrklassenverkehr");

            watch = new LappingWatch();
            for (int i = 0; i <= 8; i++) watch.Observe(gs, View(-2f, lapDelta: 0), true, T.AddMilliseconds(500 * i));
            Assert.IsNull(watch.Take(gs, T.AddSeconds(4), false, true, true), "gleiche Runde ist Zweikampf, keine Überrundung");

            watch = new LappingWatch();
            for (int i = 0; i <= 8; i++) watch.Observe(gs, View(-2f, place: 5), false, T.AddMilliseconds(500 * i));
            var call = watch.Take(gs, T.AddSeconds(4), false, false, true);
            Assert.IsNotNull(call);
            Assert.AreEqual(TeamMember.Ben, call.Member, "Sara aus: Ben sagt es");
            StringAssert.DoesNotContain("Lukas", call.Text, "ohne Namen-Freigabe kein Name");
            StringAssert.DoesNotContain("Führende", call.Text);
        }

        [Test]
        public void Lapping_texts_exist_in_three_languages_with_variants()
        {
            foreach (var lang in new[] { RadioLanguage.German, RadioLanguage.English, RadioLanguage.Spanish })
            {
                RadioLanguage.Current = lang;
                var seen = new HashSet<string>();
                for (int v = 0; v < 5; v++) { seen.Add(LappingWatch.Compose(2.3f, "Lukas Berger", true, v)); seen.Add(LappingWatch.Compose(2.3f, null, false, v)); }
                Assert.GreaterOrEqual(seen.Count, 8, lang);
            }
        }

        // ---------- Strafe ----------

        [Test]
        public void Typed_race_control_penalty_replaces_the_generic_one()
        {
            var gs = Race(); var d = new LiveWarningDispatcher();
            IncidentWatch.LastGenericPenaltyUtc = T;
            d.Offer("warning-penalty", "Wir haben eine Strafe bekommen. Die Art meldet das Spiel nicht.", TeamMember.Ben, 9, gs, T, live => true, "mapped_penalty_data",
                hold: TimeSpan.FromSeconds(2.5));
            Assert.IsNull(d.Take(gs, T.AddSeconds(1), false, m => true), "die Strafe ohne Art wartet kurz");
            d.Offer("warning-rc-pen-type", "Durchfahrtsstrafe für uns.", TeamMember.Ben, 9, gs, T.AddSeconds(1.5), live => true, "lmu_race_control:dt");
            var first = d.Take(gs, T.AddSeconds(3), false, m => true);
            Assert.AreEqual("warning-rc-pen-type", first?.Topic);
            var second = d.Take(gs, T.AddSeconds(3), false, m => true);
            Assert.IsTrue(second == null || second.Topic != "warning-penalty", "dieselbe Strafe nicht ein zweites Mal ohne Art");
        }

        [Test]
        public void Penalty_still_open_is_not_said_right_after_serving()
        {
            var gs = Race();
            Assert.IsTrue(NativeRaceControl.StillCurrent("pen-still", gs));
            NativeRaceControl.LastServedUtc = DateTime.UtcNow;
            Assert.IsFalse(NativeRaceControl.StillCurrent("pen-still", gs), "eben abgesessen: nicht mehr offen");
        }

        // ---------- Ton bei Platzgewinn ----------

        [Test]
        public void Position_gain_without_confirmed_pass_gets_no_manoeuvre_praise()
        {
            Assert.IsTrue(BattleVoice.InheritedEvidence("position", "stable_rank_cause_unknown"));
            Assert.IsTrue(BattleVoice.InheritedEvidence("position", "same_class_front_rival_entered_pit_before_rank_gain"));
            Assert.IsFalse(BattleVoice.InheritedEvidence("position", "stable_rank_and_same_active_rival_crossing"));
            for (int i = 0; i < 12; i++)
            {
                string tone = BattleVoice.Tone("position", "Platz 8.", DriverMoodState.Neutral, false, true);
                StringAssert.DoesNotContain("Manöver", tone);
                StringAssert.DoesNotContain("begeistert", tone);
            }
            StringAssert.Contains("ohne bestätigtes Überholmanöver", BattleVoice.Occasion("position", "Platz 8.", false, true));
        }
    }
}
