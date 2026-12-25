using System;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;
using CrewChiefV4.RaceRoom;
using CrewChiefV4.RaceRoom.RaceRoomData;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>0.54.3: Robs RaceRoom-Rennen in Zandvoort vom 25.12.2026, LiveDiagnostics 20261225T101855-590da198bd.</summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0543ZandvoortTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 25, 10, 38, 42, DateTimeKind.Utc);
        private const int Session = 543;

        [SetUp]
        public void German() { RadioLanguage.Current = RadioLanguage.German; }

        private static GameStateData Race(int position = 10, int laps = 3, float speed = 50, SessionPhase phase = SessionPhase.Green, SessionType type = SessionType.Race)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = Session; s.SessionData.SessionType = type; s.SessionData.SessionPhase = phase;
            s.SessionData.ClassPosition = position; s.SessionData.OverallPosition = position; s.SessionData.CompletedLaps = laps;
            s.SessionData.CurrentLapIsValid = true;
            s.SessionData.TrackDefinition = new TrackDefinition("Circuit Zandvoort:Grand Prix", 4259f);
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = speed;
            return s;
        }

        private static ObservedRaceCall Call(string topic, int place = -1, string evidence = "test") => new ObservedRaceCall
        {
            Topic = topic, Text = place > 0 ? "Jetzt Platz " + place + "." : "Text", Evidence = evidence, Member = TeamMember.Ben, Priority = 5, SessionId = Session,
            SessionType = SessionType.Race, Position = place, StatedPosition = Math.Max(0, place), DetectedUtc = T, ExpiresUtc = T.AddMinutes(3)
        };

        // ---------- 1. Eigener Ausfall ----------

        [Test]
        public void Own_retirement_in_raceroom_is_no_new_session()
        {
            int dnf = (int)RaceRoomConstant.FinishStatus.DNF, none = (int)RaceRoomConstant.FinishStatus.None;
            var previous = Race().SessionData;
            Assert.IsFalse(R3EGameStateMapper.OutOfRunningRace(previous, SessionType.Race, dnf, 400, 400.1f), "erster Takt: regulär über den Status");
            R3EGameStateMapper.ApplyRaceFinishStatus(previous, dnf);
            Assert.AreEqual(SessionPhase.Finished, previous.SessionPhase);
            Assert.IsTrue(R3EGameStateMapper.OutOfRunningRace(previous, SessionType.Race, dnf, 400, 400.1f));
            Assert.IsFalse(R3EGameStateMapper.OutOfRunningRace(previous, SessionType.Race, dnf, 400, 0), "Neustart: die Uhr beginnt von vorn");
            Assert.IsFalse(R3EGameStateMapper.OutOfRunningRace(previous, SessionType.Race, none, 400, 401), "Status gelöscht: neues Rennen");
            Assert.IsFalse(R3EGameStateMapper.OutOfRunningRace(previous, SessionType.Practice, dnf, 400, 401));
            Assert.IsFalse(R3EGameStateMapper.OutOfRunningRace(null, SessionType.Race, dnf, 400, 401));
        }

        [Test]
        public void Retirement_names_the_place_before_the_car_stopped()
        {
            var watch = new PitDamageWatch();
            var gs = Race(10, 3); gs.SessionData.PlayerLapTimeSessionBest = 100.5f;
            watch.Observe(gs, null, "Rob", T);
            for (int place = 11; place <= 25; place++) watch.Observe(Race(place, 3, speed: 0), null, "Rob", T.AddSeconds(place - 8));
            var outside = Race(25, 3, 0, SessionPhase.Finished); outside.SessionData.IsDNF = true; outside.PitData.InPitlane = true;
            outside.SessionData.PlayerLapTimeSessionBest = 100.5f;
            watch.Observe(outside, null, "Rob", T.AddSeconds(18));
            var call = watch.Take(outside, T.AddSeconds(18.1), false, _ => true);
            Assert.IsNotNull(call);
            Assert.AreEqual("race-retired", call.Topic);
            StringAssert.Contains("latz 10", call.Text);
            StringAssert.DoesNotContain("25", call.Text);
        }

        // ---------- 2. Stillstand nach dem Unfall ----------

        [Test]
        public void Stopped_driver_is_asked_even_after_a_damage_value()
        {
            var watch = new IncidentWatch();
            GameStateData Damaged(float speed)
            {
                var g = Race(speed: speed); g.CarDamageData.DamageEnabled = true; g.CarDamageData.OverallAeroDamage = DamageLevel.MINOR; return g;
            }
            var before = Race(speed: 45); before.CarDamageData.DamageEnabled = true; before.CarDamageData.OverallAeroDamage = DamageLevel.NONE;
            var hit = watch.Evaluate(before, Damaged(40), T, false);
            CollectionAssert.Contains(CrewSpeechPolicy.DamageDetectedPhrases, hit[0].Value);
            var stopped = watch.Evaluate(Damaged(40), Damaged(0), T.AddSeconds(3), false);
            Assert.IsTrue(stopped.Any(r => CrewSpeechPolicy.StoppedPhrases.Any(p => r.Value.StartsWith(p))), "nach dem Schadenswert fragt Mik im Stand nach");
            Assert.IsEmpty(watch.Evaluate(Damaged(0), Damaged(0), T.AddSeconds(4), false), "aber nur einmal");
        }

        [Test]
        public void No_track_limit_reminder_while_stopped_or_just_hit()
        {
            var watch = new IncidentWatch();
            Assert.IsTrue(watch.InTrouble(0, T));
            Assert.IsFalse(watch.InTrouble(45, T));
            var before = Race(speed: 45); before.CarDamageData.DamageEnabled = true; before.CarDamageData.OverallAeroDamage = DamageLevel.NONE;
            var after = Race(speed: 45); after.CarDamageData.DamageEnabled = true; after.CarDamageData.OverallAeroDamage = DamageLevel.MINOR;
            watch.Evaluate(before, after, T, false);
            Assert.IsTrue(watch.InTrouble(45, T.AddSeconds(5)));
            Assert.IsFalse(watch.InTrouble(45, T.AddSeconds(13)));
        }

        // ---------- 3. Startplatz ----------

        [Test]
        public void Grid_place_waits_while_the_sim_itself_says_another_one()
        {
            var s = Race(8, 0).SessionData;
            FieldView View(int place, FieldSession session = FieldSession.Race) => new FieldView { Utc = T, Session = session, Player = new FieldCarView { Place = place, IsPlayer = true } };
            Assert.IsTrue(SessionGreetingDirector.PlaceDisputed(s, View(15)));
            Assert.IsFalse(SessionGreetingDirector.PlaceDisputed(s, View(8)));
            Assert.IsFalse(SessionGreetingDirector.PlaceDisputed(s, View(0)), "ohne eigenen Wert der Sim kein Streit");
            Assert.IsFalse(SessionGreetingDirector.PlaceDisputed(s, View(15, FieldSession.Practice)));
            Assert.IsFalse(SessionGreetingDirector.PlaceDisputed(s, null));
        }

        [Test]
        public void Session_change_seen_every_tick_restarts_the_settling()
        {
            var director = new SessionGreetingDirector();
            Assert.IsTrue(director.GridSettled(Race(8, 0, type: SessionType.Practice), T), "Training läuft");
            Assert.IsFalse(director.GridSettled(Race(8, 0), T.AddSeconds(1)));
            Assert.IsFalse(director.GridSettled(Race(15, 0), T.AddSeconds(1.9)), "neuer Platz: wieder eine Sekunde warten");
            Assert.IsTrue(director.GridSettled(Race(15, 0), T.AddSeconds(3)));
        }

        // ---------- 4. Plätze in Runde 1 ----------

        [Test]
        public void Own_places_count_again_once_the_start_is_sorted()
        {
            var s = new RadioSituation { StartPhase = true, Now = T };
            foreach (var topic in new[] { "position", "position-loss" })
            {
                s.FieldSorted = false;
                Assert.AreEqual(RadioVerdict.Drop, RadioDirectorPolicy.Decide(topic, s, out _), topic);
                s.FieldSorted = true;
                Assert.AreEqual(RadioVerdict.Send, RadioDirectorPolicy.Decide(topic, s, out _), topic);
            }
            Assert.AreEqual(RadioVerdict.Drop, RadioDirectorPolicy.Decide("weather", s, out _), "Routine wartet weiter");
        }

        // ---------- 5. Verschluckter Platz ----------

        [Test]
        public void Place_lost_to_a_named_rival_is_news_although_the_number_was_heard_before()
        {
            var memory = new CrewMemory();
            memory.Remember(Call("position", 10), T);
            Assert.IsTrue(memory.NothingNew(Call("position", 10, "stable_position_loss_cause_unknown"), T.AddSeconds(63), out _));
            Assert.IsFalse(memory.NothingNew(Call("position", 10, "stable_position_loss_same_class_rival_crossed"), T.AddSeconds(63), out _));
            Assert.IsTrue(memory.NothingNew(Call("position", 10, "stable_position_loss_same_class_rival_crossed"), T.AddSeconds(5), out _), "nicht im selben Atemzug");
        }

        [Test]
        public void Own_place_does_not_wait_for_incident_points()
        {
            var arbiter = new RadioArbiter();
            arbiter.Note("incident-points", RadioArbiter.Tier("incident-points", 5), T, T);
            Assert.IsFalse(arbiter.ShouldYield("position", RadioTier.OwnRace, T, T, out _));
            Assert.IsTrue(arbiter.ShouldYield("weather", RadioTier.Routine, T, T, out _), "Routine lässt ihnen weiter den Vortritt");
        }

        // ---------- 6. Boxeneinfahrt im Feld ----------

        [Test]
        public void Pit_news_survive_two_interruptions_by_the_spotter()
        {
            int Attempts(string topic)
            {
                var call = Call(topic); int n = 0;
                for (var now = T; n < 20 && call.TryReserve(now); now = now.AddSeconds(5)) { n++; call.ReleaseForRetry(now, "audio_discarded_before_playback"); }
                return n;
            }
            Assert.AreEqual(6, Attempts("field-pit"));
            Assert.AreEqual(6, Attempts("field-retired"));
            Assert.AreEqual(ObservedRaceCall.MaximumDeliveryAttempts, Attempts("position"));

            var guard = new PaidRenderGuard();
            for (int i = 0; i < 3; i++) { guard.Rendered("pit"); guard.Rendered("fuel"); }
            Assert.IsTrue(guard.MayRender("field-pit", "pit", "Genis Valls fährt an die Box.", T, out _));
            Assert.IsFalse(guard.MayRender("fuel-baseline", "fuel", "Verbrauch 2,9 Liter.", T, out _));
        }

        // ---------- 7. Sara schneidet sich nicht selbst ab ----------

        [Test]
        public void Bare_accident_call_does_not_cut_the_named_hazard()
        {
            Assert.IsTrue(SaraFlagPolicy.JustNamed("warning-flag-8", T, T.AddSeconds(.7)));
            Assert.IsFalse(SaraFlagPolicy.JustNamed("warning-flag-8", T, T.AddSeconds(9)));
            Assert.IsFalse(SaraFlagPolicy.JustNamed("warning-flag-8", new DateTime(0, DateTimeKind.Utc), T), "noch keine Gefahr genannt");
            Assert.IsFalse(SaraFlagPolicy.JustNamed("warning-flag-1", T, T.AddSeconds(.7)), "andere Flaggen bleiben");
        }

        // ---------- 8. Wortlaut ----------

        [Test]
        public void Debrief_without_a_timed_lap_does_not_praise_the_base()
        {
            var me = new FieldCarView { Name = "Rob", Place = 1, PlaceClass = 1, IsPlayer = true, BestLap = float.NaN, FastestAnyLap = float.NaN, TopSpeed = float.NaN };
            var view = new FieldView { Utc = T, Sim = "RaceRoom", Track = "Zandvoort", TrackLength = 4259, Session = FieldSession.Practice, Phase = FieldPhase.Checkered,
                NumCars = 1, MaxPlace = 1, Player = me, Cars = new System.Collections.Generic.List<FieldCarView> { me } };
            int spoken = 0;
            for (int variant = 0; variant < 12; variant++)
            {
                string text = SessionDebrief.Compose(view, "Rob", 0, 0, variant);
                if (text == null) continue;
                spoken++;
                foreach (var praise in new[] { "Gute Basis", "aneinanderreihen", "Weiter so", "unsere Daten" }) StringAssert.DoesNotContain(praise, text);
            }
            Assert.Greater(spoken, 0);
        }

        [Test]
        public void Pass_wording_never_claims_he_was_there_before() =>
            Assert.IsFalse(Enumerable.Range(0, RadioPhraseCatalog.Current.Count("pass-repeat")).Any(i => RadioPhraseCatalog.Current.Format("pass-repeat", i, "8").Contains("erneut")));
    }
}
