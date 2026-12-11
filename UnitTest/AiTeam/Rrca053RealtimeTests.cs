using System;
using System.Collections.Generic;
using CrewChiefV4;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.AiTeam;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.53 (Rob: „optimieren wir lieber Fehler und zu späte Ansagen, also Echtzeit-Erkennung und Logik“). Belegt mit der
    /// Latenzmessung aller LiveDiagnostics vom 02. bis 07.12.2026: Platzwechsel im Mittel 5,7 s (90 % bis 18,6 s), Druck von
    /// hinten 6,7 s (bis 17 s), Abstandsberichte mit bis zu 53 s alten Zahlen.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca053RealtimeTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 2, 20, 37, 25, DateTimeKind.Utc);

        private static GameStateData Race(int position = 6)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 5; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = position; s.SessionData.CompletedLaps = 6;
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = 60;
            return s;
        }

        private static ObservedRaceCall Call(string topic, int priority, string text, double ageSeconds = 0, string evidence = "test") => new ObservedRaceCall
        {
            Topic = topic, Text = text, Member = TeamMember.Ben, Priority = priority, Position = -1, SessionId = 5,
            SessionType = SessionType.Race, DetectedUtc = T.AddSeconds(-ageSeconds), ExpiresUtc = T.AddSeconds(30), Evidence = evidence
        };

        [Test]
        public void Lost_position_goes_before_waiting_insights_and_routine()
        {
            // AMS2 02.12.: „Jesus Castro ist vorbei“ erkannt 20:37:25, gespielt erst nach Feldbestzeit, Restzeit und „Da vorne
            // wartet die Führung“ (20:37:51).
            var observer = new ActiveRaceObserver();
            var gs = Race();
            observer.Enqueue(Call("summary", 6, "Zwischenstand"));
            observer.Enqueue(Call("position-loss", 2, "Jesus Castro ist vorbei."));
            Assert.IsNull(observer.TakeFight(gs, T, true), "Seite an Seite oder dringender Funk geht vor");
            var call = observer.TakeFight(gs, T, false);
            Assert.IsNotNull(call);
            Assert.AreEqual("position-loss", call.Topic, "der eigene Zweikampf, nicht der Zwischenstand");
            Assert.IsNull(observer.TakeFight(gs, T.AddSeconds(.1), false), "schon reserviert, sonst nichts aus dem Zweikampf");
        }

        [Test]
        public void Fight_first_only_in_the_race()
        {
            var observer = new ActiveRaceObserver();
            var gs = Race();
            gs.SessionData.SessionType = SessionType.Practice;
            observer.Enqueue(Call("rear-pressure", 5, "Mickey Rinaldi ist bis auf 1,7 Sekunden ran."));
            Assert.IsNull(observer.TakeFight(gs, T, false));
            Assert.IsTrue(ActiveRaceObserver.FightFirst("position"));
            Assert.IsTrue(ActiveRaceObserver.FightFirst("rear-pressure"));
            Assert.IsFalse(ActiveRaceObserver.FightFirst("time-left"));
            Assert.IsFalse(ActiveRaceObserver.FightFirst("insight-target"));
        }

        [Test]
        public void Defending_is_not_held_by_battle_tension_but_one_fight_analysis_per_lap_remains()
        {
            // 35 × rear-pressure „load_tension_too_high_for_event“: die Anspannung war der Zweikampf selbst.
            var load = new RadioLoad();
            load.Update(1, T);
            Assert.IsTrue(load.Allows("rear-pressure", 5, T, out string why), why);
            Assert.IsTrue(load.Allows("race-rear-pressure", 5, T, out why), why);
            Assert.IsFalse(load.Allows("battle-sector", 4, T, out why), "Sektorvergleich bleibt beim Rundenfenster (Road America 02.12.)");
            Assert.AreEqual("load_tension_too_high_for_event", why);
        }

        [Test]
        public void Battle_rewrite_is_fast_for_the_moment_itself()
        {
            Assert.AreEqual(TimeSpan.FromSeconds(1.5), BattleVoice.DeadlineFor("position"));
            Assert.AreEqual(TimeSpan.FromSeconds(1.5), BattleVoice.DeadlineFor("position-loss"));
            Assert.AreEqual(TimeSpan.FromSeconds(1.5), BattleVoice.DeadlineFor("judge-overtake"));
            Assert.AreEqual(TimeSpan.FromSeconds(1.5), BattleVoice.DeadlineFor("rear-pressure"));
            Assert.AreEqual(BattleVoice.Deadline, BattleVoice.DeadlineFor("story-duel-front"));
            Assert.AreEqual(BattleVoice.Deadline, BattleVoice.DeadlineFor(null));
            Assert.AreEqual("none", BattleVoice.ReasoningEffort, "ein Funksatz braucht kein Nachdenken");
        }

        [Test]
        public void Old_gap_numbers_are_never_spoken()
        {
            // AMS2 02.12.: „Da vorne wartet die Führung: 0,1 Sekunden“ nach 44 s.
            var target = Call("insight-target", 3, "Da vorne wartet die Führung: 0,1 Sekunden.", 44);
            Assert.AreEqual("gap_facts_too_old", FreshFacts.Verdict(target, target.Text, T));
            var fresh = Call("insight-target", 3, "Da vorne wartet die Führung: 0,1 Sekunden.", 5);
            Assert.IsNull(FreshFacts.Verdict(fresh, fresh.Text, T));
            var english = Call("rear-pressure", 5, "Rinaldi is within 1.7 seconds.", 20);
            Assert.AreEqual("gap_facts_too_old", FreshFacts.Verdict(english, english.Text, T));
            // Keine Abstände: Stoppzeit, Sektorzeit, Platzwechsel bleiben, wie sie sind.
            var stop = Call("pit-stop-time", 4, "Stopp in 23,4 Sekunden.", 40);
            Assert.IsNull(FreshFacts.Verdict(stop, stop.Text, T));
            var pass = Call("position-loss", 2, "Jesus Castro ist vorbei.", 26);
            Assert.IsNull(FreshFacts.Verdict(pass, pass.Text, T));
            var practice = Call("insight-target", 3, "0,1 Sekunden.", 44);
            practice.SessionType = SessionType.Practice;
            Assert.IsNull(FreshFacts.Verdict(practice, practice.Text, T));
        }

        [TestCase("Die Rennleitung warnt wegen Tracklimits. Bleib sauber innerhalb der Strecke.", true)]
        [TestCase("Noch einmal über den Limits. Das zählt mit – bitte etwas Reserve. Diese Runde ist ungültig.", true)]
        [TestCase("Rob, gleich geht's raus: weiße Linie an der Ausfahrt nicht überfahren und auf den Verkehr achten.", true)]
        [TestCase("Ruhig, das kostet nur kurz. Mit Dreck auf den Reifen fehlt Grip – eine halbe Runde sauber fahren, dann ist er wieder da.", false)]
        [TestCase("Noch zwei Minuten. Platz 4, jetzt alles sauber nach Hause.", false)]
        public void Bigger_phrase_cache_keeps_repeated_fixed_sentences(string text, bool cacheable)
        {
            Assert.AreEqual(cacheable, TtsPhraseCache.Cacheable(text));
        }

        [Test]
        public void Practice_debrief_gives_no_gaps_from_an_incomplete_timesheet()
        {
            // iRacing Donington 11.12. (Training, 48 Autos): „Rang 14. Rückstand: 2,3 Sekunden auf die Spitze, 0,2 Sekunden auf Platz 3,
            // 0,0 Sekunden auf die Top 5.“ Die Zeitenliste kannte nur vier andere Zeiten, Platz 5 der Liste war Rob selbst.
            string was = RadioLanguage.Current; RadioLanguage.Current = RadioLanguage.German;
            try
            {
                var rob = new FieldCarView { Name = "Rob", Place = 14, PlaceClass = 14, BestLap = 90.638f, FastestAnyLap = 90.638f, IsPlayer = true, Motion = CarMotion.Normal, InPit = true };
                var cars = new List<FieldCarView> { rob };
                float[] bests = { 88.331f, 90.1f, 90.44f, 90.6f };
                for (int i = 0; i < bests.Length; i++)
                    cars.Add(new FieldCarView { Name = "Car" + i, Slot = i + 2, Place = i + 1, PlaceClass = i + 1, BestLap = bests[i], FastestAnyLap = bests[i], Motion = CarMotion.Normal });
                var v = new FieldView { Utc = T, Sim = "iRacing", Track = "Donington", Session = FieldSession.Practice, Phase = FieldPhase.Checkered, TimedSession = true,
                    TimeRemaining = 0, Cars = cars, Player = rob, RaceMinutes = new[] { -1, -1, -1 }, RaceLaps = new[] { -1, -1, -1 }, TrackLength = 4020f };
                string text = SessionDebrief.Compose(v, "Rob", 1.0f, 3, 1);
                StringAssert.Contains("Rang 14", text);
                StringAssert.Contains("2,3 Sekunden auf die Spitze", text);
                StringAssert.DoesNotContain("auf Platz 3", text, "Liste kennt Robs Rang nicht");
                StringAssert.DoesNotContain("Top 5", text);
                StringAssert.DoesNotContain("0,0 Sekunden", text);

                // Vollständige Liste: Abstände auf Platz 3 und Top 5 gegen die anderen, nie gegen Rob selbst.
                rob.Place = rob.PlaceClass = 7;
                cars.Add(new FieldCarView { Name = "Car5", Slot = 9, Place = 5, PlaceClass = 5, BestLap = 90.62f, FastestAnyLap = 90.62f, Motion = CarMotion.Normal });
                cars.Add(new FieldCarView { Name = "Car6", Slot = 10, Place = 6, PlaceClass = 6, BestLap = 90.63f, FastestAnyLap = 90.63f, Motion = CarMotion.Normal });
                text = SessionDebrief.Compose(v, "Rob", 1.0f, 3, 1);
                StringAssert.Contains("Rang 7", text);
                StringAssert.Contains("0,2 Sekunden auf Platz 3", text);
                StringAssert.DoesNotContain("Top 5", text, "0,02 s ist kein Rückstand, der sich ansagen lässt");
            }
            finally { RadioLanguage.Current = was; }
        }

        [Test]
        public void Dirty_tyre_tip_does_not_wait_for_the_end_of_the_lap()
        {
            // Donington 11.12.: „… die nächsten zwei Kurven etwas vorsichtiger“ 30 s nach dem Ausritt. Nach 15 s ist der Hinweis überholt.
            Assert.AreEqual(TimeSpan.FromSeconds(15), DrivingDynamicsWatch.DirtyTyresLifetime);
        }

        [Test]
        public void Whats_the_time_uses_the_drivers_clock()
        {
            var utc = new DateTime(2026, 12, 10, 20, 5, 0, DateTimeKind.Utc);
            Assert.AreEqual(utc.ToLocalTime().ToString("HH:mm"), RaceDataTools.Clock(utc));
            Assert.AreEqual(5, RaceDataTools.Clock(default(DateTime)).Length);
        }

        [Test]
        public void Waiting_gap_report_is_rebuilt_with_fresh_numbers()
        {
            // LMU Paul Ricard 05.12.: „Nach hinten bleiben ungefähr 1,3 Sekunden …“ 53 s nach der Messung gesprochen.
            var behind = Call("behind", 1, "Nach hinten bleiben ungefähr 1,3 Sekunden.", 53, "configured_interval_current_measurements");
            Assert.IsFalse(behind.CanRefresh);
            Assert.IsTrue(FreshFacts.NeedsRefresh(behind, T));
            Assert.IsFalse(FreshFacts.NeedsRefresh(Call("behind", 1, "x", 5, "configured_interval_current_measurements"), T), "frisch genug");
            // 0.53.2 (Donington 11.12.): auch Reifen/Technik werden nach 15 s Wartezeit frisch gebildet, Positionsmeldungen nicht.
            Assert.IsTrue(FreshFacts.NeedsRefresh(Call("tyres", 1, "x", 53, "configured_interval_current_measurements"), T), "Routine nach 15 s");
            Assert.IsFalse(FreshFacts.NeedsRefresh(Call("tyres", 1, "x", 10, "configured_interval_current_measurements"), T), "Routine frisch genug");
            Assert.IsFalse(FreshFacts.NeedsRefresh(Call("position", 3, "x", 53, "stable_rank_cause_unknown"), T), "keine Routine");
            FreshFacts.MakeRefreshable(behind);
            Assert.IsTrue(behind.CanRefresh, "frischt vor dem Sprechen mit denselben Formulierungen und mitgesagten Berichten auf");
            Assert.IsFalse(FreshFacts.NeedsRefresh(behind, T));
            Assert.IsNull(FreshFacts.Verdict(behind, behind.Text, T), "auffrischbar: kein Verwerfen");
        }
    }
}
