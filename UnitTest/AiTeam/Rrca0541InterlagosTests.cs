using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.AMS2;
using CrewChiefV4.Events;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.54.1: Robs AMS2-Rennen in Interlagos vom 24.12.2026 (erste Fahrt mit 0.54), LiveDiagnostics 20261224T191940-8c051e52a0.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0541InterlagosTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 24, 19, 47, 11, DateTimeKind.Utc);
        private const int Session = 541;

        [SetUp]
        public void German() { RadioLanguage.Current = RadioLanguage.German; FuelCarry.Reset(); }

        [TearDown]
        public void Cleanup() { RadioLanguage.Current = RadioLanguage.German; FuelCarry.Reset(); }

        private static GameStateData Race(int position = 6, int laps = 3, SessionPhase phase = SessionPhase.Green)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = Session; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = phase;
            s.SessionData.ClassPosition = position; s.SessionData.OverallPosition = position; s.SessionData.CompletedLaps = laps;
            s.SessionData.TrackDefinition = new TrackDefinition("Interlagos", 4295f);
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = 50;
            return s;
        }

        private static void Hold(ActiveRaceObserver observer, GameStateData gs, int position, double from, double to)
        {
            gs.SessionData.ClassPosition = position;
            for (int i = 0; from + i * .1 <= to + .001; i++) observer.Observe(gs, T.AddSeconds(from + i * .1), "Rob", 0);
        }

        // ---------- 1. Platzgewinne ----------

        [Test]
        public void Own_new_place_goes_before_news_about_others_but_not_before_the_fight_or_safety()
        {
            // 19:47:11 Platz gewonnen, Text nach einer Sekunde fertig; vorher liefen Klassenbestzeit und Topspeed 20 s lang.
            var observer = new ActiveRaceObserver();
            var gs = Race();
            Hold(observer, gs, 6, 0, .2);
            Assert.IsFalse(observer.Desk.GoesFirst("field-fastest", gs, T.AddSeconds(.2)), "ohne neuen Platz wartet nichts");
            Hold(observer, gs, 5, .3, 3);
            Assert.IsTrue(observer.Desk.GoesFirst("field-fastest", gs, T.AddSeconds(3)));
            Assert.IsTrue(observer.Desk.GoesFirst("field-topspeed", gs, T.AddSeconds(3)));
            Assert.IsFalse(observer.Desk.GoesFirst("position", gs, T.AddSeconds(3)), "die Platzmeldung hält sich nicht selbst auf");
            Assert.IsFalse(observer.Desk.GoesFirst("race-finish", gs, T.AddSeconds(3)));
            Assert.IsFalse(observer.Desk.GoesFirst("field-fastest", gs, T.AddSeconds(12)), "nach acht Sekunden ist der Weg wieder frei");
        }

        // ---------- 2. Ausfall statt „Im Ziel“ ----------

        [TestCase(3u, SessionPhase.Green, false, false, TestName = "Finished_is_a_finish")]
        [TestCase(6u, SessionPhase.Green, false, true, TestName = "Dnf_is_a_retirement")]
        [TestCase(5u, SessionPhase.Green, false, true, TestName = "Retired_is_a_retirement")]
        [TestCase(0u, SessionPhase.Green, false, true, TestName = "Invalid_out_of_a_running_race_is_a_retirement")]
        [TestCase(0u, SessionPhase.Finished, false, false, TestName = "Invalid_after_a_real_finish_stays_a_finish")]
        [TestCase(0u, SessionPhase.Finished, true, true, TestName = "Invalid_after_a_retirement_stays_a_retirement")]
        [TestCase(3u, SessionPhase.Finished, true, true, TestName = "Race_end_after_a_retirement_is_no_finish")]
        [TestCase(4u, SessionPhase.Green, false, false, TestName = "Disqualified_has_its_own_message")]
        [TestCase(1u, SessionPhase.Finished, true, false, TestName = "New_grid_starts_clean")]
        [TestCase(2u, SessionPhase.Green, false, false, TestName = "Racing_is_racing")]
        public void Own_retirement(uint raceState, SessionPhase previous, bool alreadyOut, bool expected) =>
            Assert.AreEqual(expected, AMS2GameStateMapper.OwnRetirement(SessionType.Race, raceState, previous, alreadyOut));

        [Test]
        public void Only_a_race_can_be_retired_from() =>
            Assert.IsFalse(AMS2GameStateMapper.OwnRetirement(SessionType.Qualify, 6, SessionPhase.Green, false));

        [Test]
        public void Ben_tells_the_retirement_with_measured_facts()
        {
            var watch = new PitDamageWatch();
            var gs = Race(5, 4); gs.SessionData.PlayerLapTimeSessionBest = 120.459f;
            watch.Observe(gs, null, "Rob", T);
            // Garage: Phase Finished, Platz schon 6 – gemeldet wird der letzte Platz auf der Strecke.
            var outside = Race(6, 4, SessionPhase.Finished); outside.SessionData.IsDNF = true; outside.PitData.InPitlane = true;
            outside.SessionData.PlayerLapTimeSessionBest = 120.459f; outside.PositionAndMotionData.CarSpeed = 0;
            watch.Observe(outside, null, "Rob", T.AddSeconds(4));
            var call = watch.Take(outside, T.AddSeconds(4.1), false, _ => true);
            Assert.IsNotNull(call, "Ausfall wird gemeldet");
            Assert.AreEqual("race-retired", call.Topic);
            StringAssert.Contains("Runde 5", call.Text);
            StringAssert.Contains("latz 5", call.Text);
            StringAssert.Contains("2:00,459", call.Text);
            StringAssert.DoesNotContain("Ziel", call.Text);
        }

        [Test]
        public void Retirement_facts_vary_and_need_a_measured_lap()
        {
            var s = Race().SessionData; s.PlayerLapTimeSessionBest = 120.459f;
            foreach (var lang in new[] { RadioLanguage.German, RadioLanguage.English, RadioLanguage.Spanish })
            {
                RadioLanguage.Current = lang;
                Assert.AreEqual(4, Enumerable.Range(0, 4).Select(v => PitDamageWatch.RetirementFacts(s, 5, 5, v)).Distinct().Count(), lang);
            }
            Assert.IsNull(PitDamageWatch.RetirementFacts(s, -1, 5, 0));
            s.PlayerLapTimeSessionBest = -1;
            for (int v = 0; v < 4; v++) StringAssert.DoesNotContain("  ", PitDamageWatch.RetirementFacts(s, 5, 5, v));
        }

        // ---------- 3. Tank ----------

        [Test]
        public void Ams2_grid_fuel_is_not_the_race_fuel()
        {
            Assert.IsTrue(SessionGreetingDirector.GridFuelUnset(SessionPhase.Gridwalk, true));
            Assert.IsFalse(SessionGreetingDirector.GridFuelUnset(SessionPhase.Countdown, true), "ab dem Countdown stimmt der Tank");
            Assert.IsFalse(SessionGreetingDirector.GridFuelUnset(SessionPhase.Gridwalk, false), "andere Sims wie bisher");
            Assert.AreEqual("Verbrauch laut Training: 1,3 Liter pro Runde, für 12 Runden rund 16 Liter. ", SessionGreetingDirector.FuelNeed(1.3f, 12));
            StringAssert.DoesNotContain("Runden", SessionGreetingDirector.FuelNeed(1.3f, 0));
        }

        // ---------- 4. Schaden und Box ----------

        private static CornerData FrontLeft(DamageLevel level)
        {
            var data = new CornerData(); data.cornersForEachStatus.Add(level, CornerData.Corners.FRONT_LEFT); return data;
        }

        private static CarDamageData Contact() => new CarDamageData
        {
            DamageEnabled = true, OverallAeroDamage = DamageLevel.MINOR, AeroDamagePercent = 35, OverallEngineDamage = DamageLevel.NONE,
            OverallTransmissionDamage = DamageLevel.NONE, EngineDamagePercent = 0, TransmissionDamagePercent = 0,
            SuspensionDamagePercent = new[] { 61f, 0f, 0f, 0f },
            SuspensionDamageStatus = FrontLeft(DamageLevel.MAJOR)
        };

        [Test]
        public void Spoken_damage_names_the_heavy_part_first_and_nothing_twice()
        {
            string radio = IncidentWatch.DamageReport(Contact(), spoken: true);
            StringAssert.StartsWith("Aufhängung vorne links stark beschädigt", radio);
            StringAssert.Contains("Aero leicht beschädigt (35 Prozent)", radio);
            StringAssert.DoesNotContain("Schadenswert", radio);
            StringAssert.Contains("Box", radio);
            StringAssert.DoesNotContain("Box", IncidentWatch.DamageReport(Contact(), includeAdvice: false, spoken: true));
            StringAssert.Contains("Schadenswert", IncidentWatch.DamageReport(Contact()), "auf Nachfrage weiter alle Werte");
        }

        [Test]
        public void Damage_known_only_as_a_number_is_still_told()
        {
            var d = Contact(); d.OverallAeroDamage = DamageLevel.NONE; d.AeroDamagePercent = 3; d.SuspensionDamagePercent = new[] { 0f, 0f, 0f, 0f }; d.SuspensionDamageStatus = new CornerData();
            StringAssert.Contains("3,0 Prozent", IncidentWatch.DamageReport(d, spoken: true));
        }

        private static GameStateData Lane(float t, bool lane, float speed)
        {
            var s = Race(5, 0); s.SessionData.SessionRunningTime = t; s.PitData.InPitlane = lane; s.PositionAndMotionData.CarSpeed = speed;
            return s;
        }

        [Test]
        public void First_lap_stop_is_timed_although_the_clock_restarts_at_green()
        {
            // 19:40:52 Grün: Uhr von 142 auf 0. Einfahrt 27 s später: „Boxenausfahrt: bleib hinter der weißen Linie …“ kam bei der Einfahrt.
            var timer = new PitStopTimer();
            for (int i = 0; i < 20; i++) timer.Observe(Lane(122 + i, false, 40), T.AddSeconds(-20 + i));
            double at = 0; float t = 0;
            for (; t < 27; t += .5f, at += .5) timer.Observe(Lane(t, false, 45), T.AddSeconds(at));
            for (; t < 49; t += .5f, at += .5)
            {
                var state = Lane(t, true, 17); timer.Observe(state, T.AddSeconds(at));
                Assert.IsNull(timer.Take(state, T.AddSeconds(at), false, true), "bei der Einfahrt gibt es keine Ausfahrtswarnung");
            }
            for (; t < 67; t += .5f, at += .5) timer.Observe(Lane(t, true, 0), T.AddSeconds(at));
            var leaving = Lane(t += .5f, true, 12); timer.Observe(leaving, T.AddSeconds(at += .5));
            Assert.AreEqual("pit-exit", timer.Take(leaving, T.AddSeconds(at), false, true)?.Topic, "Warnung beim Losfahren");
            for (; t < 74; t += .5f, at += .5) timer.Observe(Lane(t, true, 16), T.AddSeconds(at));
            timer.Observe(Lane(t, false, 25), T.AddSeconds(at));
            Assert.IsNotNull(timer.Last, "der Stopp ist gemessen");
            Assert.AreEqual(18, timer.Last.StationarySeconds, 1.1);
        }

        [Test]
        public void Repair_is_confirmed_once_when_the_damage_is_gone()
        {
            var watch = new PitDamageWatch();
            GameStateData State(CarDamageData d, bool pit, float speed) { var s = Race(5, 0); s.CarDamageData = d; s.PitData.InPitlane = pit; s.PositionAndMotionData.CarSpeed = speed; return s; }
            var whole = new CarDamageData { DamageEnabled = true, OverallAeroDamage = DamageLevel.NONE, OverallEngineDamage = DamageLevel.NONE, OverallTransmissionDamage = DamageLevel.NONE,
                AeroDamagePercent = 0, EngineDamagePercent = 0, TransmissionDamagePercent = 0, SuspensionDamagePercent = new[] { 0f, 0f, 0f, 0f }, SuspensionDamageStatus = new CornerData() };
            Assert.IsFalse(PitDamageWatch.Repaired(Contact())); Assert.IsTrue(PitDamageWatch.Repaired(whole));
            watch.Observe(State(Contact(), false, 50), null, "Rob", T);
            for (int i = 0; i < 25; i++) watch.Observe(State(Contact(), true, 17), null, "Rob", T.AddSeconds(8 + i));
            ObservedRaceCall done = null; int count = 0;
            for (int i = 0; i < 18; i++)
            {
                var gs = State(whole, true, 0); var now = T.AddSeconds(34 + i);
                watch.Observe(gs, null, "Rob", now);
                var call = watch.Take(gs, now, false, _ => true);
                if (call == null) continue;
                call.MarkPlaybackStarted(now); count++; done = call;
            }
            Assert.AreEqual(1, count); Assert.AreEqual("pit-repair-done", done.Topic); Assert.AreEqual(TeamMember.Mik, done.Member);
            foreach (var lang in new[] { RadioLanguage.German, RadioLanguage.English, RadioLanguage.Spanish })
            { RadioLanguage.Current = lang; Assert.AreEqual(6, Enumerable.Range(0, 6).Select(PitDamageWatch.RepairDone).Distinct().Count(), lang); }
        }

        // ---------- 5. Ausfälle in Runde 1 ----------

        [Test]
        public void Retirements_of_lap_one_wait_only_for_the_first_bustle()
        {
            // MOURA (19:42:11), Otavio Almeida (19:42:43) und Alan (19:43:12) verfielen, während Rob in Runde 1 war.
            var x = new RaceSituation { SessionId = Session, Phase = RacePhase.Start, Attention = RaceAttention.Open };
            foreach (var topic in new[] { "field-retired", "field-left", "field-dq", "field-pit" })
            {
                var call = new ObservedRaceCall { Topic = topic, Text = "MOURA ist ausgefallen.", Priority = 5, Position = -1, SessionId = Session, SessionType = SessionType.Race,
                    DetectedUtc = T, ExpiresUtc = T.AddSeconds(NativeFieldEvents.OutNewsSeconds) };
                x.Utc = T.AddSeconds(5);
                Assert.AreEqual(MindVerdict.Hold, RaceMind.Judge(x, call, T.AddSeconds(5), out _), topic);
                x.Utc = T.AddSeconds(16);
                Assert.AreEqual(topic == "field-pit" ? MindVerdict.Hold : MindVerdict.Admit, RaceMind.Judge(x, call, T.AddSeconds(16), out string why), topic + ": " + why);
            }
            Assert.GreaterOrEqual(NativeFieldEvents.OutNewsSeconds, 90);
        }

        [Test]
        public void Retired_car_stays_out_until_it_really_drives_again()
        {
            // Alan: ausgefallen 19:43:12, ab 19:43:14 eingefroren bei 1200,5 m mit 44 m/s; 19:44:25 „In 12 Sekunden läufst du auf Alan auf“.
            var ghosts = new AMS2GameStateMapper.RetiredGhosts();
            for (int i = 0; i < 500; i++) Assert.IsTrue(ghosts.StaysOut("Alan", 1200.53f));
            Assert.IsTrue(ghosts.StaysOut("Alan", 0), "Sprung in die Garage ist keine Fahrt");
            bool back = false;
            for (int i = 0; i < 40 && !back; i++) back = !ghosts.StaysOut("Alan", i * 10);
            Assert.IsTrue(back, "wer wirklich wieder fährt, ist wieder da");
            ghosts.Forget("Alan");
            Assert.IsTrue(ghosts.StaysOut("Alan", 900));
        }

        // ---------- 6. kurze Bestzeiten ----------

        [Test]
        public void Race_class_best_gives_the_gap_or_a_push_but_not_both()
        {
            // 11,3 s: „Neue Referenz in der Klasse: 2:00,318 von Paiva. Auf dich fehlen da 0,14. Sauber fahren, dann kommst du ran.“
            for (int v = 0; v < 8; v++)
            {
                string brief = SessionLapObserver.GapAndPush(120.318f, 120.459f, v, true);
                StringAssert.Contains("0,14", brief);
                Assert.AreEqual(1, brief.Count(c => c == '.'), brief);
                Assert.IsFalse(string.IsNullOrWhiteSpace(SessionLapObserver.GapAndPush(120.318f, -1, v, true)), "ohne eigene Zeit ein Ansporn");
            }
            Assert.Greater(SessionLapObserver.GapAndPush(120.318f, 120.459f, 0).Count(c => c == '.'), 1, "Training und Quali wie bisher");
        }

        // ---------- 7. Kleinigkeiten ----------

        [Test]
        public void Gap_before_the_flying_lap_never_says_one_seconds()
        {
            foreach (double gap in new[] { 1.0, 1.2, 1.4, 1.49, 1.5, 2.0 })
                for (int v = 0; v < 8; v++)
                    foreach (bool flying in new[] { true, false })
                    {
                        string text = SessionLapObserver.OutlapGapText(gap, flying, -1, false, v) + SessionLapObserver.OutlapGapText(-1, false, gap, true, v);
                        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(text, @"(?<![\d,])1 Sekunden"), text);
                    }
        }

        [Test]
        public void Same_gap_is_not_repeated_seconds_later_but_the_trend_is()
        {
            // 19:48:51 „… liegt ungefähr 2,3 Sekunden hinter dir“, 19:48:55 „Du hast ungefähr 2,2 Sekunden Vorsprung auf felipe-schmidt. Hinten fällt er zurück.“
            var echo = new GapEcho(); var names = new[] { "felipe-schmidt" };
            echo.Note("Felipe-schmidt liegt ungefähr 2,3 Sekunden hinter dir.", names, T);
            Assert.AreEqual("Hinten fällt er zurück.",
                echo.WithoutEcho("Du hast ungefähr 2,2 Sekunden Vorsprung auf felipe-schmidt. Hinten fällt er zurück.", names, T.AddSeconds(4)));
        }

        [Test]
        public void Start_verdict_after_an_early_stop_does_not_blame_the_start()
        {
            var s = Race(6, 0).SessionData;
            foreach (var lang in new[] { RadioLanguage.German, RadioLanguage.English, RadioLanguage.Spanish })
            {
                RadioLanguage.Current = lang;
                var texts = Enumerable.Range(0, 4).Select(v => ActiveRaceObserver.EarlyStopVerdict(s, "Rob", v)).ToList();
                Assert.AreEqual(4, texts.Distinct().Count(), lang);
                Assert.IsTrue(texts.All(t => t.Contains("6")), lang);
                if (lang == RadioLanguage.German) Assert.IsTrue(texts.All(t => t.IndexOf("stopp", StringComparison.OrdinalIgnoreCase) >= 0));
            }
        }

        [Test]
        public void First_lap_stop_changes_the_start_verdict()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race(4, 0, SessionPhase.Countdown); observer.Observe(gs, T, "Rob", 0);
            gs.SessionData.SessionPhase = SessionPhase.Green; Hold(observer, gs, 4, .1, 1.5);
            gs.PitData.InPitlane = true; Hold(observer, gs, 6, 1.6, 9);
            gs.PitData.InPitlane = false; gs.PositionAndMotionData.DistanceRoundTrack = 2400;
            Hold(observer, gs, 6, 9.1, 10.5);
            var call = observer.Take(gs, T.AddSeconds(10.6), false, false, false, 0, null, "Rob");
            Assert.IsNotNull(call); Assert.AreEqual("start-verdict", call.Topic);
            StringAssert.Contains("topp", call.Text); StringAssert.DoesNotContain("am Start", call.Text);
        }

        private static FieldCarView Car(string name, int place, float best, bool player = false) =>
            new FieldCarView { Name = name, Slot = place, Place = place, ClassId = 1, BestLap = best, FastestAnyLap = best, IsPlayer = player, InPit = true };

        [Test]
        public void Quali_rank_does_not_count_drivers_who_are_gone()
        {
            var rob = Car("Rob", 4, 120.979f, true);
            var cars = new List<FieldCarView> { Car("A", 1, 117.9f), Car("B", 2, 119.5f), Car("C", 3, 119.9f), rob, Car("D", 5, 121.4f), Car("E", 6, 122f) };
            FieldView View(IEnumerable<FieldCarView> list) => new FieldView { Utc = T, Sim = "AMS2", Track = "Interlagos", Session = FieldSession.Qualify, Phase = FieldPhase.Checkered,
                TimedSession = true, TimeRemaining = 0, TrackLength = 4295, Cars = list.ToList(), Player = rob, RaceMinutes = new[] { -1, -1, -1 }, RaceLaps = new[] { -1, -1, -1 } };
            var memory = new SessionBestMemory();
            memory.Observe(View(cars.Concat(new[] { Car("Abgereist", 7, 118.5f) })));
            var now = View(cars);
            Assert.AreEqual(4, SessionDebrief.SimRank(now, false));
            string text = SessionDebrief.Compose(now, "Rob", 1.3f, 3, 0, remembered: memory);
            StringAssert.Contains("Rang 4", text);
        }
    }
}
