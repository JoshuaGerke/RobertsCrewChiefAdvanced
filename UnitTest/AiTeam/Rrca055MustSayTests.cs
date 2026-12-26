using System;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Hazards;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>0.55: Die zentrale Stelle hält eine Pflichtansage, bis Rob sie gehört hat oder bis sie nicht mehr stimmt.</summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca055MustSayTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 25, 15, 0, 0, DateTimeKind.Utc);
        internal static readonly PlaybackOutcome Cut = new PlaybackOutcome { State = AudioState.Interrupted, PlayedSeconds = .5, LengthSeconds = 3 };

        [SetUp]
        public void Start() => RadioLanguage.Current = RadioLanguage.German;

        internal static GameStateData Race(int position, int session = 55, SessionPhase phase = SessionPhase.Green)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = session; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = phase;
            s.SessionData.ClassPosition = s.SessionData.OverallPosition = position; s.SessionData.CompletedLaps = 5; s.SessionData.CurrentLapIsValid = true;
            s.SessionData.TrackDefinition = new TrackDefinition("Oulton", 4286f);
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = 50;
            return s;
        }

        /// <summary>Die Wiederholung, die nach einem Abbruch von der zentralen Stelle kommt, oder null.</summary>
        internal static ObservedRaceCall Again(GameStateData live, ObservedRaceCall call, PlaybackOutcome outcome, DateTime at)
        {
            var desk = new MustSayDesk();
            desk.Outcome(call, outcome, at);
            return desk.Take(live, at.AddSeconds(.1), false);
        }

        private static ObservedRaceCall Call(string topic, string text, double seconds = 30, int session = 55) => new ObservedRaceCall
        {
            Topic = topic, Text = text, Priority = 5, Position = -1, SessionId = session, SessionType = SessionType.Race, DetectedUtc = T, ExpiresUtc = T.AddSeconds(seconds), Evidence = "test"
        };

        [Test]
        public void The_most_important_call_goes_first()
        {
            var desk = new MustSayDesk(); var gs = Race(9);
            foreach (var topic in new[] { "own-lap", "field-pit", "field-retired", "position", "race-end", "warning-penalty", "race-retired" }) desk.Offer(Call(topic, topic + " Text"), T);
            var order = new System.Collections.Generic.List<string>();
            for (double t = 0; t < 30; t += 2)
            {
                var call = desk.Take(gs, T.AddSeconds(t), false);
                if (call == null) break;
                order.Add(call.Topic); call.MarkPlaybackStarted(T.AddSeconds(t + .1));
            }
            Assert.AreEqual("race-retired,warning-penalty,race-end,position,field-retired,field-pit,own-lap", string.Join(",", order));
        }

        [Test]
        public void A_busy_channel_never_uses_the_call_up()
        {
            var desk = new MustSayDesk(); var gs = Race(9);
            desk.Offer(Call("field-pit", "Smith ist in der Box."), T);
            for (double t = 0; t < 20; t += .5)
            {
                Assert.IsNull(desk.Take(gs, T.AddSeconds(t), true), "Auto daneben");
                var call = desk.Take(gs, T.AddSeconds(t + .1), false);
                call?.HoldBack(T.AddSeconds(t + .1), MustSayDesk.RetryAfter, "belegt");
            }
            Assert.IsNotNull(desk.Take(gs, T.AddSeconds(21), false), "nach vierzig belegten Momenten steht sie immer noch bereit");
        }

        [Test]
        public void What_is_no_longer_true_is_dropped_and_not_delivered_late()
        {
            var desk = new MustSayDesk(); bool inPit = true;
            var pit = Call("field-pit", "Smith ist in der Box."); pit.AdditionalValidity = live => inPit;
            desk.Offer(pit, T);
            inPit = false;
            Assert.IsNull(desk.Take(Race(9), T.AddSeconds(3), false));
            Assert.AreEqual(0, desk.Count);
            var place = Call("position", "Platz 8."); place.Position = place.StatedPosition = 8;
            desk.Offer(place, T);
            Assert.IsNull(desk.Take(Race(7), T.AddSeconds(3), false), "Rob ist schon Siebter");
        }

        [Test]
        public void A_new_place_replaces_the_old_one()
        {
            var desk = new MustSayDesk();
            desk.Offer(Call("position", "Platz 8."), T); desk.Offer(Call("position-loss", "Von 7 auf 9 zurückgefallen."), T.AddSeconds(1));
            Assert.AreEqual(1, desk.Count);
            Assert.AreEqual("position-loss", desk.Take(Race(9), T.AddSeconds(2), false).Topic);
        }

        [Test]
        public void After_six_seconds_only_the_short_form_is_left()
        {
            var desk = new MustSayDesk(); var gs = Race(9);
            ObservedRaceCall Place() { var c = Call("position", "Luca Toni ist vorbei. Platz 9. Kopf hoch, den holen wir uns zurück."); c.ShortText = live => "Jetzt Platz 9."; return c; }
            desk.Offer(Place(), T);
            StringAssert.StartsWith("Luca Toni", desk.Take(gs, T.AddSeconds(2), false).Text);
            desk.Offer(Place(), T);
            var late = desk.Take(gs, T.AddSeconds(8), false);
            Assert.AreEqual("Jetzt Platz 9.", late.Text); Assert.IsTrue(late.Brief, "ohne Sprachmodell");
        }

        [Test]
        public void A_cut_call_comes_back_until_it_was_heard()
        {
            var desk = new MustSayDesk(); var gs = Race(9);
            var call = Call("field-retired", "Smith ist ausgeschieden.", 90); desk.Offer(call, T);
            double t = 1; int heard = 0;
            for (int i = 0; i < 3; i++, t += 3)
            {
                call = desk.Take(gs, T.AddSeconds(t), false);
                Assert.IsNotNull(call, "Versuch " + i);
                call.MarkPlaybackStarted(T.AddSeconds(t + .5)); call.MarkPlaybackFinished(T.AddSeconds(t + 1), i < 2);
                desk.Outcome(call, i < 2 ? Cut : new PlaybackOutcome { State = AudioState.Ended, PlayedSeconds = 2, LengthSeconds = 2 }, T.AddSeconds(t + 1));
                if (i == 2) heard++;
            }
            Assert.AreEqual(1, heard);
            Assert.IsNull(desk.Take(gs, T.AddSeconds(t + 5), false), "gehört: keine Wiederholung"); Assert.AreEqual(0, desk.Count);
        }

        [Test]
        public void The_own_retirement_survives_the_session_change()
        {
            // RaceRoom Zandvoort 25.12., 10:38:59: Aufgabe erkannt, 0,1 s später neue Session, die Ansage wurde verworfen.
            var desk = new MustSayDesk();
            var retired = Call("race-retired", "Rob, du hast aufgegeben. Durchatmen.", 20); retired.AllowPitlane = true;
            desk.Offer(retired, T); desk.Offer(Call("position", "Platz 25."), T);
            desk.Reset();
            var next = Race(25, 56, SessionPhase.Countdown);
            var call = desk.Take(next, T.AddSeconds(1), false);
            Assert.AreSame(retired, call); Assert.AreEqual(1, desk.Count, "der Platz aus dem alten Rennen ist weg");
            call.HoldBack(T.AddSeconds(1.1), TimeSpan.FromMilliseconds(100), "test");
            Assert.IsNull(desk.Take(Race(25, 56), T.AddSeconds(3), false), "läuft das neue Rennen schon, ist es vorbei");
        }

        [Test]
        public void Field_news_wait_in_the_start_phase_and_reach_the_driver_in_his_own_pit_stop()
        {
            var call = Call("field-pit", "Smith ist in der Box.");
            Assert.AreEqual(RadioVerdict.Hold, MustSayDesk.Decide(call, new RadioSituation { StartPhase = true, Now = T }, out _));
            Assert.AreEqual(RadioVerdict.Drop, MustSayDesk.Decide(call, new RadioSituation { PlayerOut = true, Now = T }, out _));
            Assert.AreEqual(RadioVerdict.Send, MustSayDesk.Decide(Call("race-retired", "Aus."), new RadioSituation { StartPhase = true, Now = T }, out _));
            Assert.AreEqual(RadioVerdict.Drop, MustSayDesk.Decide(Call("field-topspeed", "Topspeed."), new RadioSituation { StartPhase = true, Now = T }, out _));
            var gs = Race(9); gs.PitData.InPitlane = true;
            Assert.IsTrue(call.IsValid(gs, T.AddSeconds(1)));
            gs.SessionData.SessionPhase = SessionPhase.FullCourseYellow;
            Assert.IsTrue(call.IsValid(gs, T.AddSeconds(1)));
        }

        [Test]
        public void Routine_waits_for_a_must_say_call_but_not_forever()
        {
            var desk = new MustSayDesk(); var gs = Race(9);
            desk.Offer(Call("field-retired", "Smith ist ausgeschieden.", 90), T);
            Assert.IsTrue(desk.GoesFirst("status", gs, T.AddSeconds(3)));
            foreach (var topic in new[] { "field-pit", "rear-pressure", "race-hazard-ahead", "warning-temps", "race-finish", "start-verdict" })
                Assert.IsFalse(desk.GoesFirst(topic, gs, T.AddSeconds(3)), topic);
            Assert.IsFalse(desk.GoesFirst("status", gs, T.AddSeconds(9)));
        }

        [Test]
        public void While_the_driver_asks_only_the_last_lap_and_above_go_in_between()
        {
            var desk = new MustSayDesk(); var gs = Race(9);
            desk.Offer(Call("position", "Platz 9."), T);
            Assert.IsNull(desk.Take(gs, T.AddSeconds(1), false, true));
            desk.Offer(Call("race-end", "Letzte Runde!"), T);
            Assert.AreEqual("race-end", desk.Take(gs, T.AddSeconds(1), false, true).Topic);
        }

        [Test]
        public void Last_lap_survives_a_place_change()
        {
            var observer = new ActiveRaceObserver(); var gs = Race(9);
            gs.SessionData.SessionNumberOfLaps = 10; gs.SessionData.SessionLapsRemaining = 2; gs.SessionData.CompletedLaps = 8;
            for (double t = 0; t <= 2; t += .5) observer.Observe(gs, T.AddSeconds(t), "Rob", 0);
            gs.SessionData.CompletedLaps = 9; gs.SessionData.SessionLapsRemaining = 1;
            observer.Observe(gs, T.AddSeconds(2.5), "Rob", 0);
            gs.SessionData.ClassPosition = 8;
            for (double t = 2.6; t <= 10; t += .1) observer.Observe(gs, T.AddSeconds(t), "Rob", 0);
            var call = observer.Desk.Take(gs, T.AddSeconds(10), false);
            Assert.AreEqual("race-end", call.Topic); Assert.AreEqual("Letzte Runde!", call.Text, "7 s danach kurz");
            call.MarkPlaybackStarted(T.AddSeconds(10.5));
            Assert.AreEqual("position", observer.Desk.Take(gs, T.AddSeconds(12.5), false).Topic, "dann der Platz");
        }

        [Test]
        public void A_place_heard_from_someone_else_is_not_told_twice()
        {
            var observer = new ActiveRaceObserver(); var gs = Race(9);
            for (double t = 0; t <= 1; t += .1) observer.Observe(gs, T.AddSeconds(t), "Rob", 0);
            gs.SessionData.ClassPosition = 8;
            for (double t = 1.1; t <= 2; t += .1) observer.Observe(gs, T.AddSeconds(t), "Rob", 0);
            Assert.AreEqual(1, observer.Desk.Count);
            observer.NotePositionHeard(8, 55, T.AddSeconds(2.1)); // „Zwischenstand: Platz 8“
            Assert.IsNull(observer.Desk.Take(gs, T.AddSeconds(2.5), false));
            Assert.AreEqual(0, observer.Desk.Count);
        }

        [Test]
        public void A_rephrased_place_call_is_short_and_names_the_place()
        {
            string Why(string candidate, string template) { CrewChiefV4.AiTeam.BattleVoice.Validate(candidate, template, new System.Collections.Generic.List<string>(), null, null, out var why, false, "position"); return why; }
            Assert.AreEqual("place_missing", Why("David geht durch, Rob. Konzentrier dich auf die nächste Kurve!", "David ist vorbei. Platz 8."));
            Assert.IsNull(Why("David geht durch, Rob. Platz acht, dranbleiben!", "David ist vorbei. Platz 8."));
            Assert.IsNull(Why("Du bist vorbei, du führst jetzt!", "Das Manöver sitzt. Platz 1."));
            Assert.AreEqual("too_long", Why("Rob, endlich vorbei an David, das war die Antwort auf Runde 3 und du liegst jetzt auf Position 6 in deiner Klasse.", "Vorbei an David. Platz 6."));
            StringAssert.Contains("höchstens 13", CrewChiefV4.AiTeam.BattleVoice.Prompt("Rob", TeamMember.Ben, "position"));
            StringAssert.Contains("höchstens 22", CrewChiefV4.AiTeam.BattleVoice.Prompt("Rob", TeamMember.Ben, "gap-trend"));
        }

        [Test]
        public void After_a_stop_on_lap_one_the_place_is_told()
        {
            // RaceRoom 12.12.: In Runde 1 an die Box, danach 22 s lang Platz 17 – nie gesagt, weil noch auf das Startfazit gewartet wurde.
            var observer = new ActiveRaceObserver(); var gs = Race(8); gs.SessionData.CompletedLaps = 0;
            for (double t = 0; t <= 20; t += .25) observer.Observe(gs, T.AddSeconds(t), "Rob", 0);
            gs.PitData.InPitlane = true; gs.SessionData.ClassPosition = 17; gs.PositionAndMotionData.CarSpeed = 15;
            for (double t = 20.25; t <= 60; t += .25) observer.Observe(gs, T.AddSeconds(t), "Rob", 0);
            gs.PitData.InPitlane = false; gs.PositionAndMotionData.CarSpeed = 50;
            for (double t = 60.25; t <= 80; t += .25) observer.Observe(gs, T.AddSeconds(t), "Rob", 0);
            var call = observer.Desk.Take(gs, T.AddSeconds(80), false);
            Assert.IsNotNull(call); Assert.AreEqual(17, call.StatedPosition); StringAssert.Contains("17", call.Text);
        }

        [Test]
        public void The_paid_voice_limit_does_not_apply_to_must_say_calls()
        {
            foreach (var topic in new[] { "position", "race-end", "field-pit", "race-retired" }) Assert.IsTrue(MustSayDesk.MustSay(topic), topic);
            foreach (var topic in new[] { "status", "field-topspeed", "own-lap", "warning-penalty", "race-start", null }) Assert.IsFalse(MustSayDesk.MustSay(topic), topic);
            Assert.IsFalse(MustSayDesk.MustSay(new ObservedRaceCall { Topic = "field-pit", SessionType = SessionType.Qualify }), "nur im Rennen");
        }
    }
}
