using System;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.54, Paket A: verlorene Plätze sofort melden. Belege aus Robs Rennen vom 21.12.2026 (Build 0.53.8), LiveDiagnostics
    /// 20261221T175511-a9b4e527c0 (AMS2 Mantorp) und 20261221T193606-55e941caf6 (RaceRoom Daytona).
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca054LostPlacesTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 21, 21, 7, 56, DateTimeKind.Utc);
        private const int Session = 54;

        private static GameStateData Race(int position = 6, float speed = 50)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = Session; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = position; s.SessionData.OverallPosition = position; s.SessionData.CompletedLaps = 4;
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = speed;
            return s;
        }

        /// <summary>Lässt den Platz ab <paramref name="from"/> Sekunden bis <paramref name="to"/> stehen (Telemetrie alle 0,1 s).</summary>
        private static void Hold(ActiveRaceObserver observer, GameStateData gs, int position, double from, double to)
        {
            gs.SessionData.ClassPosition = position;
            for (int i = 0; from + i * .1 <= to + .001; i++) observer.Observe(gs, T.AddSeconds(from + i * .1), "Rob", 0);
        }

        private static ObservedRaceCall Report(string topic, int stated, int priority = 5) => new ObservedRaceCall
        {
            Topic = topic, Text = topic + " Platz " + stated, Member = TeamMember.Ben, Priority = priority, Position = -1, SessionId = Session,
            StatedPosition = stated, DetectedUtc = T, ExpiresUtc = T.AddSeconds(30), Evidence = "test"
        };

        [Test]
        public void Unheard_place_is_forgotten_even_if_another_report_came_in_between()
        {
            // Daytona 21:15:05: „Zoran Mučalov hat dich erwischt, Klassenplatz 7“ verworfen, dazwischen eine Bewertung mit Platz 7.
            var memory = new CrewMemory();
            memory.Remember(Report("position", 6), T.AddSeconds(-60));
            var loss = Report("position", 7);
            memory.Remember(loss, T);
            var judged = Report("judge-dropped", 7);
            memory.Remember(judged, T.AddSeconds(.5));
            memory.Forget(loss, T);
            memory.Forget(judged, T.AddSeconds(.5));
            Assert.IsFalse(memory.NothingNew(Report("position", 7), T.AddSeconds(2), out string why), why);
            Assert.IsTrue(memory.NothingNew(Report("position", 6), T.AddSeconds(2), out _), "der gehörte Platz 6 bleibt gemeldet");
        }

        [Test]
        public void A_judgement_does_not_replace_the_place_itself()
        {
            var memory = new CrewMemory();
            memory.Remember(Report("judge-dropped", 9), T);
            Assert.IsFalse(memory.NothingNew(Report("position-loss", 9), T.AddSeconds(3), out string why), why);
            Assert.IsTrue(memory.NothingNew(Report("judge-slide", 9), T.AddSeconds(3), out _), "zwei Bewertungen zum selben Platz bleiben eine");
        }

        [Test]
        public void Lost_place_has_the_same_rank_as_a_pass_and_goes_before_pressure()
        {
            // Daytona 21:08:06: „Druck von hinten“ (5) ging vor den verlorenen Platz (4).
            var observer = new ActiveRaceObserver();
            var gs = Race();
            Hold(observer, gs, 6, 0, .2);
            observer.Enqueue(new ObservedRaceCall { Topic = "rear-pressure", Text = "Der Hintermann schließt auf.", Priority = 5, Position = -1,
                SessionId = Session, DetectedUtc = T, ExpiresUtc = T.AddSeconds(20), Evidence = "test" });
            Hold(observer, gs, 7, .3, .7);
            var call = observer.Desk.Take(gs, T.AddSeconds(.8), false);
            Assert.AreEqual("position", call.Topic);
            Assert.AreEqual(ActiveRaceObserver.LossPriority, call.Priority);
            Assert.AreEqual(5, call.Priority);
            StringAssert.Contains("position_loss", call.Evidence);
        }

        [Test]
        public void Second_loss_before_the_first_was_heard_gives_one_call_with_both()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race();
            Hold(observer, gs, 6, 0, .2);
            Hold(observer, gs, 7, .3, 1.5);
            Hold(observer, gs, 8, 1.6, 2.1);
            var call = observer.Desk.Take(gs, T.AddSeconds(2.1), false);
            Assert.AreEqual("position-loss", call.Topic);
            Assert.AreEqual(8, call.StatedPosition);
            StringAssert.Contains("6", call.Text);
            StringAssert.Contains("8", call.Text);
            StringAssert.Contains(";places=2", call.Evidence);
        }

        [Test]
        public void Heard_loss_starts_a_new_count()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race();
            Hold(observer, gs, 6, 0, .2);
            Hold(observer, gs, 7, .3, .7);
            var first = observer.Desk.Take(gs, T.AddSeconds(.8), false);
            first.MarkPlaybackStarted(T.AddSeconds(1.5));
            Hold(observer, gs, 7, 1.6, 3);
            Assert.AreEqual(7, observer.KnownPosition);
            Hold(observer, gs, 8, 3.1, 3.6);
            var second = observer.Desk.Take(gs, T.AddSeconds(3.7), false);
            Assert.AreEqual("position", second.Topic, "Platz 7 hat Rob gehört, es fehlt nur ein Platz");
        }

        [Test]
        public void Single_place_lost_while_slow_is_reported_after_five_seconds()
        {
            // Daytona 21:07:56: Rob drehte sich, verlor einen Platz und hörte nichts – unter 12 m/s wartete die Meldung auf den zweiten.
            var observer = new ActiveRaceObserver();
            var gs = Race(6, 5);
            Hold(observer, gs, 6, 0, .2);
            Hold(observer, gs, 7, .3, 4.8);
            Assert.IsNull(observer.Desk.Take(gs, T.AddSeconds(4.8), false), "erst abwarten, ob es bei einem Platz bleibt");
            Hold(observer, gs, 7, 4.9, 6);
            var call = observer.Desk.Take(gs, T.AddSeconds(6), false);
            Assert.IsNotNull(call);
            Assert.AreEqual(7, call.StatedPosition);
            Assert.AreEqual("stable_position_loss_catch_up_unheard", call.Evidence);
        }

        [Test]
        public void Every_loss_that_never_reached_the_driver_is_caught_up()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race();
            Hold(observer, gs, 6, 0, .2);
            Hold(observer, gs, 7, .3, .7);
            var lost = observer.Desk.Take(gs, T.AddSeconds(.8), false);
            lost.MarkConsumed(T.AddSeconds(1)); // verworfen, nie gehört
            Hold(observer, gs, 7, 1, 6);
            var again = observer.Desk.Take(gs, T.AddSeconds(6.1), false);
            Assert.IsNotNull(again, "Garantie: spätestens nach fünf Sekunden kommt der Platz noch einmal");
            again.MarkPlaybackStarted(T.AddSeconds(6.5));
            Hold(observer, gs, 7, 6.6, 30);
            Assert.IsNull(observer.Desk.Take(gs, T.AddSeconds(30), false), "gehört: keine Wiederholung");
        }

        [Test]
        public void A_cut_call_does_not_count_as_heard()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race();
            Hold(observer, gs, 6, 0, .2);
            Hold(observer, gs, 7, .3, .7);
            var call = observer.Desk.Take(gs, T.AddSeconds(.8), false);
            call.MarkPlaybackStarted(T.AddSeconds(1));
            observer.NotePositionHeard(call.StatedPosition, Session, call.DeliveryStartedUtc);
            Assert.AreEqual(7, observer.KnownPosition);
            call.MarkPlaybackFinished(T.AddSeconds(1.2), true);
            observer.NotePositionCut(call.DeliveryStartedUtc); observer.Desk.Outcome(call, Rrca055MustSayTests.Cut, call.PlaybackEndedUtc);
            Assert.AreEqual(6, observer.KnownPosition, "Sara hat nach 0,2 s abgeschnitten");
            Hold(observer, gs, 7, 1.3, 7);
            Assert.IsNotNull(observer.Desk.Take(gs, T.AddSeconds(7), false));
        }

        [Test]
        public void Quick_swap_back_before_the_call_says_nothing()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race();
            Hold(observer, gs, 6, 0, .2);
            Hold(observer, gs, 7, .3, .8);
            Hold(observer, gs, 6, .9, 10);
            Assert.IsNull(observer.Desk.Take(gs, T.AddSeconds(10), false), "Rob kennt Platz 6 und liegt auf Platz 6");
        }

        [Test]
        public void Places_lost_by_the_own_stop_are_told_once_and_not_as_lost()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race();
            Hold(observer, gs, 6, 0, .2);
            gs.PitData.InPitlane = true;
            Hold(observer, gs, 14, .3, 25);
            gs.PitData.InPitlane = false;
            Hold(observer, gs, 14, 25.1, 35);
            Assert.IsNull(observer.Desk.Take(gs, T.AddSeconds(35), false), "zuerst hat die Boxenausfahrt das Wort");
            Assert.AreEqual(14, observer.KnownPosition);
            // „Du bist raus, Platz 14“ war zu hören: kein zweites Mal.
            observer.NotePositionHeard(14, Session, T.AddSeconds(35));
            Hold(observer, gs, 14, 35.1, 60);
            Assert.IsNull(observer.Desk.Take(gs, T.AddSeconds(60), false));
        }

        [Test]
        public void A_gained_place_nobody_heard_comes_again()
        {
            // RaceRoom Mantorp 23.12., 21:35:43: „Es geht vorwärts, Rob: Platz 9.“ nach 0,01 s abgeschnitten, danach nie wieder.
            var observer = new ActiveRaceObserver();
            var gs = Race(11);
            Hold(observer, gs, 11, 0, .2);
            Hold(observer, gs, 9, .3, .7);
            var call = observer.Desk.Take(gs, T.AddSeconds(.8), false);
            Assert.IsNotNull(call);
            call.MarkPlaybackStarted(T.AddSeconds(1));
            observer.NotePositionHeard(call.StatedPosition, Session, call.DeliveryStartedUtc);
            call.MarkPlaybackFinished(T.AddSeconds(1.1), true);
            observer.NotePositionCut(call.DeliveryStartedUtc); observer.Desk.Outcome(call, Rrca055MustSayTests.Cut, call.PlaybackEndedUtc);
            Assert.AreEqual(11, observer.KnownPosition);
            Hold(observer, gs, 9, 1.2, 7);
            var again = observer.Desk.Take(gs, T.AddSeconds(7.1), false);
            Assert.IsNotNull(again);
            StringAssert.IsMatch("(?i)platz 9", again.Text); StringAssert.DoesNotContain("Einen Platz", again.Text, "es waren zwei");
            StringAssert.StartsWith("repeat_after_interruption", again.Evidence);
            again.MarkPlaybackStarted(T.AddSeconds(7.5));
            Hold(observer, gs, 9, 7.6, 30);
            Assert.IsNull(observer.Desk.Take(gs, T.AddSeconds(30), false), "gehört: keine Wiederholung");
        }

        [Test]
        public void Place_news_stands_before_backmarkers_in_the_queue()
        {
            // Mantorp 19:45:21: nach 1,1 s fertig, nach 40 s gehört – zwei Ansagen zu Überrundeten (5) standen davor.
            Assert.Greater(CrewSpeechPolicy.QueuePriority("position", 5), 5);
            Assert.Greater(CrewSpeechPolicy.QueuePriority("position-loss", 5), 5);
            Assert.AreEqual(5, CrewSpeechPolicy.QueuePriority("traffic-backmarker", 5));
            Assert.AreEqual(5, CrewSpeechPolicy.QueuePriority("rear-pressure", 5));
            Assert.AreEqual(8, CrewSpeechPolicy.QueuePriority("race-hazard-ahead", 8));
            Assert.IsTrue(CrewSpeechPolicy.PlaceNewsGoesFirst("position", 6, "traffic-backmarker", 5));
            Assert.IsFalse(CrewSpeechPolicy.PlaceNewsGoesFirst("position", 6, "race-hazard-ahead", 8), "Gefahr geht vor");
            Assert.IsFalse(CrewSpeechPolicy.PlaceNewsGoesFirst("position", 6, null, 5), "Antwort an Rob geht vor");
            Assert.IsFalse(CrewSpeechPolicy.PlaceNewsGoesFirst("position", 6, "race-end", 4), "letzte Runde ist geschützt");
            Assert.IsFalse(CrewSpeechPolicy.PlaceNewsGoesFirst("insight-target", 6, "traffic-backmarker", 5));
            Assert.IsFalse(CrewSpeechPolicy.MayInterruptCrew(TeamMember.Ben), "Rob 17.11.: laufenden Funk unterbricht nur Sara");
        }
    }
}
