using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using CrewChiefV4.AiTeam.Field;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.45 Paket 4: Befunde aus RaceRoom Road America 02.12.2026 (Hotlap und Rennen, Build 0.44).
    /// Bericht: analysen/bericht-0.44-raceroom-2026-12-02.md
    /// </summary>
    [TestFixture, Category("AiTeam")]
    public class Rrca045RaceRoomTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 2, 20, 11, 17, DateTimeKind.Utc);

        private static GameStateData Hotlap(int completedLaps, float runningTime, bool newLap = false, float lapTimePrevious = -1, bool previousValid = false)
        {
            var s = new GameStateData(1);
            s.SessionData.SessionId = -1; s.SessionData.SessionType = SessionType.HotLap; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.CompletedLaps = completedLaps; s.SessionData.SessionRunningTime = runningTime;
            s.SessionData.IsNewLap = newLap; s.SessionData.LapTimePrevious = lapTimePrevious; s.SessionData.PreviousLapWasValid = previousValid;
            s.SessionData.CurrentLapIsValid = true;
            s.SessionData.ClassPosition = s.SessionData.OverallPosition = 1;
            s.SessionData.TrackDefinition = new TrackDefinition("Road America", 6515f);
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = 57;
            return s;
        }

        // ---------- Fix 1: Begrüßung zählt erst beim Abspielen ----------

        private static ObservedRaceCall Welcome(string topic = "track-welcome") => new ObservedRaceCall
        {
            Topic = topic, Text = "Funkcheck", Member = TeamMember.Ben, Priority = 2, Position = -1, AllowPitlane = topic == "greeting",
            SessionId = -1, SessionType = SessionType.HotLap, DetectedUtc = T, ExpiresUtc = T.AddSeconds(20)
        };

        [Test]
        public void Road_america_hotlap_welcome_discarded_by_push_to_talk_is_not_counted_and_may_be_rebuilt()
        {
            // 02.12. 21:12:11,5 Begrüßung fertig, 21:12:12,0 Sprechtaste → verworfen. Danach galt sie als gesagt (greeted_moments_ago).
            var call = Welcome();
            Assert.IsTrue(call.TryReserve(T));
            call.ReleaseForRetry(T.AddMilliseconds(500), "audio_discarded_before_playback");
            Assert.IsFalse(AiTeamService.GreetingHeard(call), "verworfen ist nicht gesagt");
            Assert.IsTrue(AiTeamService.TrackWelcomeMayRebuild(call, 0));
            Assert.IsTrue(AiTeamService.TrackWelcomeMayRebuild(call, 2));
            Assert.IsFalse(AiTeamService.TrackWelcomeMayRebuild(call, 3), "höchstens drei neue Anläufe");
            Assert.IsTrue(AiTeamService.TrackWelcomeMayRebuild(Welcome(), 3), "nur abgelaufen, nie versucht: wie bisher");
            Assert.IsTrue(call.TryReserve(T.AddSeconds(2)));
            call.MarkPlaybackStarted(T.AddSeconds(3));
            Assert.IsTrue(AiTeamService.GreetingHeard(call), "erst der Abspielstart zählt");
            var consumed = Welcome(); consumed.TryReserve(T); consumed.MarkConsumed(T.AddSeconds(1));
            Assert.IsFalse(AiTeamService.GreetingHeard(consumed), "nur verbucht, nie gehört");
        }

        [Test]
        public void Road_america_race_greeting_dropped_after_grid_change_does_not_block_the_next_one()
        {
            // 02.12. 21:32:13,998 reserviert („Startplatz 4 von 27…“), 21:32:14,938 event_or_facts_changed (Platz 4 → 1).
            var greeting = Welcome("greeting");
            greeting.SessionType = SessionType.Race;
            Assert.IsTrue(greeting.TryReserve(T));
            greeting.ReleaseForRetry(T.AddMilliseconds(940), "event_or_facts_changed");
            Assert.IsFalse(AiTeamService.GreetingHeard(greeting));
            Assert.IsFalse(AiTeamService.GreetingHeard(null));
        }

        [Test]
        public void Flying_start_outside_the_race_gets_the_track_welcome_at_once()
        {
            var gs = Hotlap(0, 12);
            Assert.IsTrue(AiTeamService.FlyingStart(gs, null, T), "Hotlap mit 57 m/s, keine Standbegrüßung");
            var standing = Welcome("greeting");
            Assert.IsTrue(AiTeamService.FlyingStart(gs, standing, T), "Standbegrüßung passt nicht mehr");
            standing.TryReserve(T);
            Assert.IsFalse(AiTeamService.FlyingStart(gs, standing, T), "läuft gerade an: nicht doppelt");
            gs.PitData.InPitlane = true;
            Assert.IsFalse(AiTeamService.FlyingStart(gs, null, T), "Boxengasse: Standbegrüßung kommt noch");
            gs.PitData.InPitlane = false; gs.SessionData.SessionType = SessionType.Race;
            Assert.IsFalse(AiTeamService.FlyingStart(gs, null, T), "nie im Rennen");
            gs.SessionData.SessionType = SessionType.HotLap; gs.PositionAndMotionData.CarSpeed = 3;
            Assert.IsFalse(AiTeamService.FlyingStart(gs, null, T), "rollt nur");
        }

        // ---------- Fix 3: Rennende bleibt erkannt, auch in der Box ----------

        [Test]
        public void Road_america_race_stays_finished_when_the_field_picture_shows_the_player_in_the_pit()
        {
            // 02.12. nach der Zielflagge: Lagebild stuft InPit vor Finished ein – die Rennbilanz kam nicht.
            var v = new FieldView { Utc = T, Sim = "RaceRoom", Track = "Road America", Session = FieldSession.Race, Phase = FieldPhase.Checkered,
                Player = new FieldCarView { IsPlayer = true, Motion = CarMotion.Finished } };
            string latch = null;
            Assert.IsTrue(AiTeamService.RaceFinishLatched(v, "k", ref latch));
            v.Player = new FieldCarView { IsPlayer = true, Motion = CarMotion.InPit, InPit = true };
            Assert.IsTrue(AiTeamService.RaceFinishLatched(v, "k", ref latch), "in der Box weiter im Ziel");
            Assert.IsFalse(AiTeamService.RaceFinishLatched(v, "anderes Rennen", ref latch));
            v.Phase = FieldPhase.Gridwalk;
            Assert.IsFalse(AiTeamService.RaceFinishLatched(v, "k", ref latch), "neue Phase löst den Riegel");
            v.Phase = FieldPhase.Checkered;
            Assert.IsFalse(AiTeamService.RaceFinishLatched(v, "k", ref latch), "nie im Ziel gewesen");
        }

        // ---------- Fix 4: Warten auf Ruhe verbraucht keinen Versuch ----------

        [Test]
        public void Road_america_fuel_baseline_held_for_driver_workload_comes_back_instead_of_expiring()
        {
            // 02.12. 21:39–21:46: Sprit-Basis 4× erkannt, 0× gespielt (Warten auf Ruhe, nach zwei Versuchen verworfen).
            var gs = Hotlap(3, 600); gs.SessionData.SessionType = SessionType.Race;
            var call = new ObservedRaceCall { Topic = "fuel-baseline", Text = "Sprit", Member = TeamMember.Mik, Priority = 3, Position = -1,
                SessionId = -1, SessionType = SessionType.Race, CompletedLaps = 3, DetectedUtc = T, ExpiresUtc = T.AddSeconds(180) };
            for (int i = 0; i < 5; i++)
            {
                var at = T.AddSeconds(i * 3);
                Assert.IsTrue(call.TryReserve(at), "Versuch " + (i + 1));
                Assert.IsTrue(AiTeamService.HoldAfterWorkload(call, gs, at), "zurückgestellt statt verbraucht");
                Assert.IsFalse(call.CanReserve(at.AddSeconds(1)), "nicht sofort wieder");
            }
            Assert.IsFalse(call.DeliveryFailed);
            gs.SessionData.CompletedLaps = 4;
            Assert.IsTrue(call.TryReserve(T.AddSeconds(20)));
            Assert.IsFalse(AiTeamService.HoldAfterWorkload(call, gs, T.AddSeconds(20)), "neue Runde: nicht mehr gültig, normaler Weg");
            Assert.IsFalse(AiTeamService.HoldAfterWorkload(new ObservedRaceCall(), gs, T), "nicht reserviert");
        }

        // ---------- Fix 5: Zweikampf bekommt je Runde ein Fenster ----------

        private static ObservedRaceCall RaceCall(string topic, int priority = 4, int position = -1) => new ObservedRaceCall
        {
            Topic = topic, Text = topic + " text", Member = TeamMember.Ben, Priority = priority, Position = -1, StatedPosition = position,
            SessionId = 5, SessionType = SessionType.Race, DetectedUtc = T, ExpiresUtc = T.AddSeconds(30)
        };

        [Test]
        public void Road_america_long_battle_gets_one_fight_call_per_lap_despite_radio_load()
        {
            // 02.12. ab 21:41:44: insight-battle-ahead 20×, battle-sector 12×, endgame 17× gehalten (load_tension_too_high_for_event),
            // judge-* 30× busy_judgement_waits, 0 gespielt.
            var mind = new RaceMind();
            try
            {
                RaceMind.Publish(new RaceSituation { Utc = T, SessionId = 5, Phase = RacePhase.Middle, Attention = RaceAttention.Battle, Focus = RaceFocus.Rhythm });
                mind.Load.Update(1, T);
                Assert.AreEqual(MindVerdict.Admit, mind.Judge(RaceCall("insight-battle-ahead"), T, out string why), why);
                Assert.AreEqual(MindVerdict.Admit, mind.Judge(RaceCall("judge-defence"), T, out why), why);
                mind.NoteSpoken("insight-battle-ahead", "Vorne", T);
                Assert.AreEqual(MindVerdict.Hold, mind.Judge(RaceCall("battle-sector"), T, out why), "Fenster dieser Runde ist verbraucht");
                Assert.AreEqual("load_tension_too_high_for_event", why);
                Assert.AreEqual(MindVerdict.Hold, mind.Judge(RaceCall("judge-defence"), T, out why));
                Assert.AreEqual(MindVerdict.Hold, mind.Judge(RaceCall("status", 3), T, out why), "nur der eigene Kampf bekommt das Fenster");
            }
            finally { RaceMind.Publish(null); }
        }

        [Test]
        public void Judgement_after_a_pass_waits_for_the_pending_position_report_instead_of_being_dropped()
        {
            var memory = new CrewMemory();
            var position = RaceCall("position", 4, 7);
            memory.Remember(position, T);
            Assert.IsTrue(memory.NothingNew(RaceCall("judge-overtake", 4, 7), T.AddSeconds(1), out string why));
            Assert.AreEqual(CrewMemory.PositionReportPending, why, "Platzmeldung läuft noch nicht: warten");
            position.TryReserve(T); position.MarkPlaybackStarted(T.AddSeconds(2));
            Assert.IsTrue(memory.NothingNew(RaceCall("judge-overtake", 4, 7), T.AddSeconds(3), out why));
            Assert.AreEqual("crew_memory_position_already_reported", why);
            Assert.IsFalse(memory.NothingNew(RaceCall("judge-overtake", 4, 7), T.AddSeconds(25), out why), "für Bewertungen gilt die Platzregel 20 s");
            Assert.IsTrue(memory.NothingNew(RaceCall("position-gain", 4, 7), T.AddSeconds(25), out why), "andere Ansagen: weiter 90 s");
        }

        // ---------- Fix 6: Letzte Runde ohne Neu-Erkennen im 5-s-Takt ----------

        [Test]
        public void Road_america_last_lap_reports_dropped_by_the_race_mind_are_not_requeued_every_five_seconds()
        {
            // 02.12.: status/ahead/behind/tyres/vehicle alle ~5 s neu erkannt und verworfen (last_lap_only_essentials → requeued).
            var prefs = new AiRadioPreferences();
            foreach (var o in AiRadioPreferences.Options) prefs.Set(o.Id, 0);
            prefs.Set("status", 60); prefs.Set("tyres", 60); prefs.Set("vehicle", 60);
            var gs = new GameStateData(T.Ticks);
            gs.SessionData.SessionId = 5; gs.SessionData.SessionType = SessionType.Race; gs.SessionData.SessionPhase = SessionPhase.Green;
            gs.SessionData.ClassPosition = 4; gs.SessionData.SessionNumberOfLaps = 12; gs.SessionData.SessionLapsRemaining = 1; gs.SessionData.CompletedLaps = 11;
            gs.carClass = new CarData.CarClass(); gs.PositionAndMotionData.CarSpeed = 60;
            var schedule = new AiRadioSchedule(3);
            var taken = new List<string>();
            try
            {
                for (int t = 0; t <= 240; t++)
                {
                    var now = T.AddSeconds(t);
                    RaceMind.Publish(new RaceSituation { Utc = now, SessionId = 5, Phase = RacePhase.LastLap, Attention = RaceAttention.Open, Focus = RaceFocus.BringHome });
                    schedule.Observe(gs, now, prefs);
                    var call = schedule.Take(new RaceDataContext { GameState = gs, NowUtc = now, LastTelemetryUtc = now }, prefs, false, null, false);
                    if (call == null) continue;
                    taken.Add(call.Topic);
                    call.MarkConsumed(now); // Rennkopf: last_lap_only_essentials
                }
            }
            finally { RaceMind.Publish(null); }
            Assert.IsNotEmpty(taken, "ein Bericht wurde erkannt");
            Assert.LessOrEqual(taken.Count(x => x == "status"), 1, string.Join(",", taken));
            Assert.AreEqual(taken.Count, taken.Distinct().Count(), "kein Thema zweimal in derselben Runde: " + string.Join(",", taken));
            gs.SessionData.CompletedLaps = 12;
            Assert.IsFalse(schedule.QuietThisLap("status", gs), "nächste Runde: neu bewerten");
        }

        // ---------- Fix 7: Leere zweite Sprechtaste verdrängt die Frage nicht ----------

        [Test]
        public void Road_america_question_survives_an_empty_second_push_to_talk()
        {
            // 02.12. 21:33:55,7 zweite Sprechtaste ohne Text, 21:33:56 Frage erkannt – keine Antwort. Rob: „Keine Antwort?“
            var order = new UtteranceOrder();
            order.Pressed(1); order.Pressed(2);
            Assert.IsNull(order.Superseded(1), "zweite Aufnahme noch offen: warten");
            order.Resolved(1, true);
            order.Resolved(2, false);
            Assert.AreEqual(false, order.Superseded(1), "alle neueren leer: Frage beantworten");
            Assert.IsFalse(order.SupersededAsync(1, TimeSpan.FromSeconds(1)).Result);
            order.Pressed(3);
            order.Resolved(3, true);
            Assert.AreEqual(true, order.Superseded(1), "neuere Frage mit Text ersetzt sie");
            Assert.AreEqual(false, order.Superseded(3));
            order.Pressed(4);
            Assert.IsTrue(order.SupersededAsync(3, TimeSpan.FromMilliseconds(250)).Result, "bleibt offen: im Zweifel die neuere");
        }

        // ---------- Fix 8: Unfall voraus mit langsamem Wagen dicht vor Rob ----------

        [Test]
        public void Road_america_incident_ahead_is_confirmed_by_the_slow_car_right_in_front()
        {
            // 02.12. 20:39:11,65 UTC: Carlo Logi ~15 m vor Rob mit 23,7 m/s, Rob 33,5 m/s. „Vorne Unfall“ war 21:39:10 verworfen.
            var at = T.Date.AddHours(20).AddMinutes(39).AddSeconds(11.65);
            var gs = Hotlap(5, 1200); gs.SessionData.SessionType = SessionType.Race; gs.PositionAndMotionData.CarSpeed = 33.5f;
            var logi = new FieldCarView { Name = "Carlo Logi", Motion = CarMotion.Normal, Speed = 23.7f, GapM = 15 };
            var v = new FieldView { Utc = at, Sim = "RaceRoom", Session = FieldSession.Race, Phase = FieldPhase.Green,
                Player = new FieldCarView { IsPlayer = true, Speed = 33.5f }, Cars = new[] { logi } };
            Assert.IsTrue(SaraFlagPolicy.IncidentConfirmed(gs, v, at), "deutlich langsamer, 15 m voraus");
            Assert.IsTrue(SaraFlagPolicy.Allows("warning-flag-8", gs, v, at, out _));
            logi.Speed = 30f;
            Assert.IsFalse(SaraFlagPolicy.IncidentConfirmed(gs, v, at), "nur etwas langsamer: kein Unfall");
            logi.Speed = 23.7f; logi.GapM = 200;
            Assert.IsFalse(SaraFlagPolicy.IncidentConfirmed(gs, v, at), "zu weit weg");
            logi.GapM = 120; logi.ExpectedSpeed = 45;
            Assert.IsTrue(SaraFlagPolicy.IncidentConfirmed(gs, v, at), "weiter weg: Maßstab ist das übliche Tempo dort");
            logi.Motion = CarMotion.Slow; logi.ExpectedSpeed = float.NaN; logi.Speed = 40;
            Assert.IsTrue(SaraFlagPolicy.IncidentConfirmed(gs, v, at), "Lagebild meldet langsam");
        }

        [Test]
        public void Unconfirmed_incident_ahead_waits_briefly_for_the_field_picture()
        {
            Assert.IsTrue(SaraFlagPolicy.AwaitsConfirmation("warning-flag-8", "incident_without_stopped_car_ahead", T, T.AddSeconds(1.65)));
            Assert.IsFalse(SaraFlagPolicy.AwaitsConfirmation("warning-flag-8", "incident_without_stopped_car_ahead", T, T.AddSeconds(4)), "nach 4 s entfällt es");
            Assert.IsFalse(SaraFlagPolicy.AwaitsConfirmation("warning-flag-0", "rob_no_plain_yellow", T, T.AddSeconds(1)), "gewöhnliches Gelb bleibt stumm");
        }

        // ---------- Fix 9: Pause/Menü und Hotlap-Quali ----------

        [Test]
        public void Paused_with_the_car_standing_the_frozen_workload_no_longer_blocks_the_radio()
        {
            var gs = new GameStateData(T.Ticks);
            gs.SourceTelemetryUtc = gs.Now = T;
            gs.SessionData.SessionId = 9; gs.SessionData.SessionType = SessionType.Race; gs.SessionData.SessionPhase = SessionPhase.Green;
            gs.SessionData.SessionRunningTime = 330; gs.PositionAndMotionData.CarSpeed = 50;
            var workload = new DriverWorkload();
            gs.ControlData.SteeringWheelAngle = .3f;
            workload.Observe(gs, T, false, null, null, null, SteeringMeasurement.Normalized);
            Assert.AreEqual(DriverWorkloadMode.Corner, workload.Mode);
            // Pause: Uhr steht, Auto steht (Menü). Vorher blieb „Kurve“ eingefroren.
            for (int i = 1; i <= 30; i++)
            {
                gs.Now = gs.SourceTelemetryUtc = T.AddMilliseconds(100 * i);
                gs.PositionAndMotionData.CarSpeed = 0;
                workload.Observe(gs, gs.Now, false, null, null, null, SteeringMeasurement.Normalized);
            }
            Assert.AreEqual(DriverWorkloadMode.Management, workload.Mode);
            Assert.IsTrue(workload.AllowsRoutine(gs.Now), "in der Pause darf gefunkt werden");
            var moving = new DriverWorkload();
            gs.PositionAndMotionData.CarSpeed = 50; gs.SessionData.SessionRunningTime = 400;
            moving.Observe(gs, gs.Now, false, null, null, null, SteeringMeasurement.Normalized);
            gs.Now = gs.SourceTelemetryUtc = gs.Now.AddSeconds(2);
            moving.Observe(gs, gs.Now, false, null, null, null, SteeringMeasurement.Normalized);
            Assert.AreEqual(DriverWorkloadMode.Corner, moving.Mode, "eingefroren in voller Fahrt bleibt wie bisher");
        }

        [Test]
        public void Hotlap_qualifying_counts_as_the_same_session_as_the_field_picture_qualifying()
        {
            Assert.IsTrue(AiTeamService.SameSession(FieldSession.Qualify, SessionType.HotLap));
            Assert.IsTrue(AiTeamService.SameSession(FieldSession.Qualify, SessionType.Qualify));
            Assert.IsFalse(AiTeamService.SameSession(FieldSession.Race, SessionType.HotLap));
        }

        // ---------- Fix 2: Neustart der Hotlap ----------

        [Test]
        public void Road_america_hotlap_restart_records_the_first_valid_lap_after_the_counter_falls_back()
        {
            // 02.12. 21:21 Ortszeit: Neustart setzte den Rundenzähler 2 → 0 (Uhr 395,8 → 396,5 s, gleiche Session).
            // 21:23:45 die einzige gültige Runde, 2:14,490 – kein lap.analysis, keine Ansage.
            var memory = new AiRaceMemory();
            var observer = new SessionLapObserver();
            GameStateData prev = Hotlap(0, 160);
            memory.Update(null, prev, T); observer.Observe(prev, null, T, true);
            DateTime now = T;
            Func<GameStateData, LapRecord> tick = gs =>
            {
                now = now.AddSeconds(1);
                bool done = memory.Update(prev, gs, now);
                var lap = done ? memory.GetLaps(1).LastOrDefault() : null;
                observer.Observe(gs, lap, now, true, prev);
                prev = gs;
                return lap;
            };
            Assert.IsNotNull(tick(Hotlap(1, 163, true, -1, false)), "Runde 1 gestrichen, aber erfasst");
            tick(Hotlap(1, 164));
            Assert.IsNotNull(tick(Hotlap(2, 300, true, -1, false)), "Runde 2 gestrichen, aber erfasst");
            tick(Hotlap(2, 301));
            tick(Hotlap(0, 396.5f));            // Neustart
            tick(Hotlap(0, 397.5f));
            var valid = tick(Hotlap(1, 530.6f, true, 134.490f, true));
            Assert.IsNotNull(valid, "die Runde nach dem Neustart wird erfasst");
            Assert.AreEqual(134.490f, valid.LapTime, .001f);
            Assert.IsTrue(valid.Valid);
            var call = observer.Take(prev, now, false);
            Assert.IsNotNull(call, "die erste gültige Runde wird angesagt");
            Assert.AreEqual("own-lap", call.Topic);
            Assert.AreEqual("first_valid_lap", call.Evidence);
            StringAssert.Contains(LocalAnswers.LapTime(134.490f), call.Text);
        }

        [Test]
        public void A_falling_lap_counter_in_the_race_is_not_a_restart()
        {
            var a = Hotlap(1, 100); var b = Hotlap(0, 101);
            Assert.IsTrue(AiRaceMemory.LapCounterRestarted(a, b));
            a.SessionData.SessionType = b.SessionData.SessionType = SessionType.Race;
            Assert.IsFalse(AiRaceMemory.LapCounterRestarted(a, b), "Gridwalk 1 → 0 im Rennen bleibt wie bisher");
            b.SessionData.SessionType = SessionType.HotLap; a.SessionData.SessionType = SessionType.HotLap; b.SessionData.SessionId = 5;
            Assert.IsFalse(AiRaceMemory.LapCounterRestarted(a, b), "andere Session ist kein Neustart");
        }
    }
}
