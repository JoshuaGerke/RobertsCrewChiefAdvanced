using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// RaceRoom Daytona 26.12.2026 mit 0.55. Rob: „manche Zeiten werden sehr undeutlich angesagt, als hätte die KI ein Sprachproblem … wenig
    /// Emotionen und Rennanteilnahme … meine Abstandsveränderungen … zum Vordermann, obwohl es um P1 ging.“
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca056DaytonaTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 26, 17, 5, 0, DateTimeKind.Utc);

        [SetUp]
        public void Start() { RadioLanguage.Current = RadioLanguage.German; GapEcho.Shared.Reset(); FuelCarry.Reset(); RaceFuelPlan.Forget(); SessionLapObserver.ResetTodayBest(); }

        [TearDown]
        public void End() { RadioLanguage.Current = RadioLanguage.German; GapEcho.Shared.Reset(); FuelCarry.Reset(); RaceFuelPlan.Forget(); SessionLapObserver.ResetTodayBest(); }

        // ---------- 1. Zeiten so, dass man sie versteht ----------

        [TestCase("Rob, das ist deine schnellste Runde überhaupt hier! 1:48,788, 0,440 besser als die alte Marke.",
            "Rob, das ist deine schnellste Runde überhaupt hier! eins achtundvierzig Komma sieben, vier Zehntel besser als die alte Marke.")]
        [TestCase("1:49,678 gefahren, 0,89 Sekunden langsamer als dein Bestes.", "eins neunundvierzig Komma sechs gefahren, neun Zehntel langsamer als dein Bestes.")]
        [TestCase("Rob, Piotr Syldatk legt in deiner Klasse eine 1:48,451 hin. Das ist die Marke. Deine Beste heute liegt 0,34 dahinter.",
            "Rob, Piotr Syldatk legt in deiner Klasse eine eins achtundvierzig Komma vier hin. Das ist die Marke. Deine Beste heute liegt drei Zehntel dahinter.")]
        [TestCase("Jan Hradil liegt 3,6 Sekunden vor dir.", "Jan Hradil liegt drei Komma sechs Sekunden vor dir.")]
        [TestCase("2:03,120 an der Linie.", "zwei null drei Komma eins an der Linie.")]
        [TestCase("Sprit reicht noch 2,9 Runden.", "Sprit reicht noch zwei Komma neun Runden.")]
        [TestCase("Sektor 1: 0,42 langsamer.", "Sektor eins: vier Zehntel langsamer.")]
        [TestCase("Genau 1,000 Sekunden, Porsche 992 GT3, Robert 17.", "Genau eine Sekunde, Porsche 992 GT3, Robert 17.")]
        [TestCase("Sektor 3 mit 0,989 Rückstand.", "Sektor drei mit einer Sekunde Rückstand.")]
        public void Times_leave_as_words_like_at_the_pit_wall(string written, string spoken) => Assert.AreEqual(spoken, GermanRadioText.Prepare(written, true));

        [TestCase("Topspeed bisher: Svetlana Baklanova 277, Art Zei 276 und Matheus Mendes 275 km/h, Rang 21.",
            "Topspeed bisher: Svetlana Baklanova zweihundertsiebenundsiebzig, Art Zei zweihundertsechsundsiebzig und Matheus Mendes zweihundertfünfundsiebzig Kilometer pro Stunde, Rang einundzwanzig.")]
        [TestCase("Bilanz: 3 ungültige Runden, 6 Tracklimit-Meldungen. Dazu 1 Kontakt.", "Bilanz: drei ungültige Runden, sechs Tracklimit-Meldungen. Dazu ein Kontakt.")]
        [TestCase("Vorfallpunkte jetzt 11 von 40.", "Vorfallpunkte jetzt elf von vierzig.")]
        [TestCase("Das ist Pedro Almeida11 im Porsche 992 GT3, Robert 17.", "Das ist Pedro Almeida11 im Porsche 992 GT3, Robert 17.")]
        [TestCase("Reparatur: 2:11 Minuten.", "Reparatur: zwei Minuten elf.")]
        [TestCase("Bestzeit in Sektor 2. 43,2 gefahren.", "Bestzeit in Sektor zwei. dreiundvierzig Komma zwei gefahren.")]
        public void Whole_numbers_leave_as_words_too(string written, string spoken) => Assert.AreEqual(spoken, GermanRadioText.Prepare(written, true));

        [Test]
        public void Mik_reads_times_slower_than_the_rest()
        {
            double plain = (double)ElevenLabsClient.VoiceSettings(TeamMember.Mik, "Reifen sind gut.")["speed"];
            double figures = (double)ElevenLabsClient.VoiceSettings(TeamMember.Mik, "eins achtundvierzig Komma sieben, vier Zehntel besser.")["speed"];
            Assert.Less(figures, plain); Assert.GreaterOrEqual(figures, .7);
            Assert.AreEqual(1.0, (double)ElevenLabsClient.VoiceSettings(TeamMember.Ben, "drei Komma sechs Sekunden")["speed"], .001);
        }

        [Test]
        public void A_stumbling_voice_is_recognised_by_its_length()
        {
            var guard = new SpeechLengthGuard();
            string line = "Erste Messrunde: drei Komma null Liter Sprit.";
            Assert.IsTrue(guard.TooLong("mik", line, 8.2), "so lang war der verhaspelte Satz");
            Assert.IsFalse(guard.TooLong("mik", line, 2.6));
            for (int i = 0; i < 12; i++) Assert.IsFalse(guard.TooLong("ben", "Du kommst näher, zwei Komma eins auf ihn. Genau so weiter.", 3.8));
            Assert.AreEqual(15, guard.Rate("ben"), 1);
            Assert.IsFalse(guard.TooLong("ben", "Box!", 1.4), "sehr kurze Sätze verraten nichts");
        }

        // ---------- 2. Der Kampf nach vorn, laufend ----------

        private static ChaseView View(double t, float front, float rear = -1, int place = 2, int lapsLeft = 6, bool lastLap = false, double silent = 30) => new ChaseView
        {
            SessionId = 56, Place = place, LapsLeft = lapsLeft, LastLap = lastLap, Progress = t * 52, TrackLength = 5748, SilentSeconds = silent,
            Front = front > 0 ? new ChaseCar { Id = "a", Name = "Hradil", Gap = front, Place = place - 1 } : default(ChaseCar),
            Rear = rear > 0 ? new ChaseCar { Id = "b", Name = "Ciao", Gap = rear, Place = place + 1 } : default(ChaseCar)
        };

        /// <summary>Läuft mit zwei Bildern je Sekunde; jede Ansage ist sofort zu hören.</summary>
        private static List<KeyValuePair<double, string>> Drive(Func<double, ChaseView> view, double seconds, double pace = 1)
        {
            var watch = new ChaseWatch(); var heard = new List<KeyValuePair<double, string>>(); double spoke = -30; var gs = Rrca055MustSayTests.Race(2, 56);
            for (double t = 0; t <= seconds; t += .5)
            {
                var v = view(t); v.SilentSeconds = Math.Max(0, t - spoke);
                gs.SessionData.ClassPosition = gs.SessionData.OverallPosition = v.Place;
                var kind = watch.Step(v, T.AddSeconds(t), pace);
                if (kind == null) continue;
                var call = watch.Pending;
                heard.Add(new KeyValuePair<double, string>(t, kind + "|" + call.Text));
                Assert.IsTrue(call.TryReserve(T.AddSeconds(t))); call.MarkPlaybackStarted(T.AddSeconds(t)); spoke = t + call.Text.Length / 15.0;
            }
            return heard;
        }

        [Test]
        public void Closing_in_is_told_all_the_way_up_to_the_attack()
        {
            var heard = Drive(t => View(t, (float)Math.Max(.5, 4 - t * .02)), 180);
            StringAssert.StartsWith("FrontIntro", heard[0].Value);
            Assert.GreaterOrEqual(heard.Count(h => h.Value.StartsWith("FrontCloser")), 5, string.Join("\n", heard));
            Assert.AreEqual(1, heard.Count(h => h.Value.StartsWith("FrontRange")), "„du bist dran“ genau einmal");
            Assert.AreEqual(heard.Count, heard.Select(h => h.Value).Distinct().Count(), "kein Satz doppelt");
            Assert.LessOrEqual(heard.Zip(heard.Skip(1), (a, b) => b.Key - a.Key).Max(), 45, "nie wieder Minuten ohne Abstand");
        }

        [Test]
        public void A_rival_who_loses_time_is_called_at_once()
        {
            // Daytona, 17:09:34: Hradil dreht sich, der Abstand fällt in wenigen Sekunden von 3,8 auf unter 2.
            var heard = Drive(t => View(t, t < 40 ? 3.8f : (float)Math.Max(1.4, 3.8 - (t - 40) * .5)), 50);
            var slip = heard.FirstOrDefault(h => h.Value.StartsWith("FrontSlip"));
            Assert.IsNotNull(slip.Value, string.Join("\n", heard));
            Assert.LessOrEqual(slip.Key - 40, 5);
        }

        [Test]
        public void A_constant_gap_gets_a_word_about_once_a_lap()
        {
            var heard = Drive(t => View(t, 3.7f + (float)Math.Sin(t / 7) * .1f), 240);
            Assert.That(heard.Count, Is.InRange(4, 6), string.Join("\n", heard));
            Assert.Greater(Drive(t => View(t, 3.7f + (float)Math.Sin(t / 7) * .1f), 240, .65).Count, heard.Count, "„Abstände häufiger“ wirkt");
        }

        [Test]
        public void Leading_under_pressure_is_not_silent()
        {
            // 17:10:37 bis 17:12:01: Rob führt mit ciao 0,2 bis 0,6 s im Heck, Ben schwieg 80 s.
            var heard = Drive(t => View(t, -1, .45f + (float)Math.Sin(t / 5) * .1f, 1), 130);
            Assert.GreaterOrEqual(heard.Count, 2, string.Join("\n", heard));
            Assert.IsTrue(heard.All(h => h.Value.StartsWith("RearHeld")));
            StringAssert.Contains("Du führst dieses Rennen!", heard[0].Value);
        }

        [Test]
        public void Last_lap_with_a_rival_in_the_mirror_gets_a_word()
        {
            var heard = Drive(t => View(t, 3.4f, .3f, 3, 1, true), 60);
            Assert.IsTrue(heard.Any(h => h.Value.Contains("Letzte Runde, halt ihn hinter dir!")), string.Join("\n", heard));
        }

        [Test]
        public void The_number_is_read_again_and_a_false_line_never_goes_out()
        {
            Assert.IsTrue(ChaseWatch.StillTrue(ChaseKind.FrontCloser, 3.1f, 3.6f));
            Assert.IsFalse(ChaseWatch.StillTrue(ChaseKind.FrontCloser, 3.6f, 3.6f), "nicht mehr näher");
            Assert.IsFalse(ChaseWatch.StillTrue(ChaseKind.FrontRange, 1.6f, 2f));
        }

        [TestCase("Hole ich auf zu dem Vordermann oder wie sieht's da aus?", true)]
        [TestCase("Bin ich schneller als der vor mir?", true)]
        [TestCase("Kommt der Hintermann näher?", false)]
        [TestCase("Warum hole ich nicht auf?", null)]
        [TestCase("Wie hole ich in Kurve 3 Zeit raus, bin ich da zu langsam auf der Bremse?", null)]
        [TestCase("Wie viel Sprit habe ich noch?", null)]
        public void Am_I_closing_is_understood(string question, bool? ahead) => Assert.AreEqual(ahead, ChaseWatch.AsksTrend(question));

        [Test]
        public void Am_I_closing_is_answered_without_valid_laps()
        {
            var watch = new ChaseWatch();
            for (double t = 0; t <= 60; t += .5) watch.Step(View(t, (float)(4 - t * .01)), T.AddSeconds(t));
            string answer = watch.Trend(true, T.AddSeconds(60));
            StringAssert.StartsWith("Ja, du holst auf", answer); StringAssert.Contains("Hradil", answer); StringAssert.Contains("3,4", answer);
            Assert.IsNull(watch.Trend(false, T.AddSeconds(60)), "kein Hintermann gemessen");
            StringAssert.Contains("Hradil liegt 3,4", watch.Now(true, T.AddSeconds(60)));
        }

        // ---------- 3. Rob redet, die Crew handelt ----------

        [TestCase("Es kommen mir zu wenig Ansagen von euch, was meinen Abstand zum Vordermann betrifft. Ich meine, ich versuche den einzuholen, da brauche ich ein paar mehr Infos.")]
        [TestCase("Es kommen wieder keine Ansagen zum Vordermann. Wie lange soll ich noch darum betteln?")]
        public void A_complaint_about_missing_gaps_is_a_wish(string rob)
        {
            Assert.AreEqual("abstaende haeufiger", DriverRadioPreferences.LooseGapWish(rob));
            Assert.AreEqual(true, DriverRadioPreferences.WantsMoreGaps(rob));
        }

        [TestCase("Wie ist der Abstand zum Vordermann?")]
        [TestCase("Ich brauche keine Ansagen zum Hintermann, das reicht so.")]
        [TestCase("Der Vordermann ist mir egal, sag mir lieber was zum Wetter.")]
        public void Other_remarks_do_not_switch_gaps_to_more(string rob) => Assert.AreNotEqual("abstaende haeufiger", DriverRadioPreferences.LooseGapWish(rob));

        [TestCase("No more gap calls", "abstaende seltener")]
        [TestCase("No more gap updates please", "abstaende seltener")]
        [TestCase("I don't need more gap updates", null)]
        [TestCase("No quiero más avisos de distancia", null)]
        [TestCase("More gap calls please", "abstaende haeufiger")]
        public void Negated_gap_wish_is_never_stored_as_more(string wish, string expected) => Assert.AreEqual(expected, DriverRadioPreferences.LooseGapWish(wish));

        private static GameStateData Fuel(SessionType type, int session)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = session; s.SessionData.SessionType = type; s.SessionData.SessionPhase = type == SessionType.Race ? SessionPhase.Formation : SessionPhase.Green;
            s.SessionData.TrackDefinition = new TrackDefinition("Daytona", 5748.65f); s.carName = "BMW M4 GT3";
            s.FuelData.FuelUseActive = true; s.FuelData.FuelLeft = 50;
            return s;
        }

        [Test]
        public void Three_practice_kilometres_are_enough_for_a_rough_fuel_figure()
        {
            SessionLapObserver.RememberTodayBest(Fuel(SessionType.HotLap, 1), new LapRecord { LapNumber = 3, LapTime = 109.2f, Valid = true });
            FuelCarry.RememberProjection(Fuel(SessionType.Practice, 2), (50 - 48.26f) / 3010 * 5748.65f, 3010);
            var race = Fuel(SessionType.Race, 3); double t = 0;
            foreach (var rob in new[] { "Gib mir mal einen Tipp, wie viel Sprit ich mitnehmen muss für 15 Minuten.",
                "Du hast aber den Spritbedarf aus der Schätzung der ersten paar hundert Meter aus dem Practice.", "Du sollst nicht sauber berechnen, du sollst circa berechnen." })
            {
                string answer = RaceFuelPlan.Reply(rob, race, new AiRaceMemory(), () => null, T.AddSeconds(t += 17));
                Assert.IsNotNull(answer, rob);
                StringAssert.Contains("10 Runden", answer); StringAssert.IsMatch(@"3[3-8] Liter", answer);
                StringAssert.Contains("Training", answer, "die Grundlage wird genannt");
            }
            Assert.IsNull(RaceFuelPlan.Reply("Wie ist das Wetter?", race, new AiRaceMemory(), () => null, T.AddSeconds(60)));
            Assert.IsNull(RaceFuelPlan.Reply("Rechne das mal grob.", race, new AiRaceMemory(), () => null, T.AddMinutes(9)), "die Frage ist lange vorbei");
        }

        [Test]
        public void A_longer_practice_run_replaces_the_first_guess_and_another_car_forgets_it()
        {
            var practice = Fuel(SessionType.Practice, 2);
            FuelCarry.RememberProjection(practice, 5f, 900); FuelCarry.RememberProjection(practice, 3.3f, 3010); FuelCarry.RememberProjection(practice, 9f, 1000);
            Assert.AreEqual(3.3f, FuelCarry.Projection(practice), .001f);
            FuelCarry.RememberProjection(practice, 9f, 300);
            var other = Fuel(SessionType.Practice, 4); other.carName = "Audi R8";
            Assert.AreEqual(-1, FuelCarry.Projection(other));
        }

        // ---------- 4. Stimmt es, und kommt es an? ----------

        [Test]
        public void The_practice_place_held_in_the_garage_is_no_grid_slot()
        {
            var director = new SessionGreetingDirector();
            GameStateData State(SessionType type, SessionPhase phase, int place) { var gs = Rrca055MustSayTests.Race(place, 56, phase); gs.SessionData.SessionType = type; return gs; }
            director.GridSettled(State(SessionType.HotLap, SessionPhase.Green, 1), T);
            for (int i = 0; i < 55; i++) director.GridSettled(State(SessionType.Race, SessionPhase.Garage, 28), T.AddSeconds(1 + i));
            Assert.IsFalse(director.GridSettled(State(SessionType.Race, SessionPhase.Gridwalk, 28), T.AddSeconds(56)), "Platz 28 stammt aus dem Training");
            Assert.IsFalse(director.GridSettled(State(SessionType.Race, SessionPhase.Gridwalk, 28), T.AddSeconds(56.8)));
            Assert.IsFalse(director.GridSettled(State(SessionType.Race, SessionPhase.Gridwalk, 9), T.AddSeconds(57)));
            Assert.IsTrue(director.GridSettled(State(SessionType.Race, SessionPhase.Gridwalk, 9), T.AddSeconds(58.1)));
        }

        [Test]
        public void A_fight_ahead_is_no_news_once_Rob_is_part_of_it()
        {
            var gs = Rrca055MustSayTests.Race(3, 57); gs.SessionData.TimeDeltaFront = .9f; gs.SessionData.TimeDeltaBehind = 4f;
            foreach (var r in new[] { new { N = "Syldatk", P = 1 }, new { N = "Ciao", P = 2 } })
                gs.OpponentData[r.N] = new OpponentData { DriverRawName = r.N, ClassPosition = r.P, OverallPosition = r.P, CarClass = gs.carClass, LastLapTime = 109, LastLapValid = true, IsActive = true };
            var watch = new RaceInsightWatch(1) { Gap = (a, b) => .4f };
            watch.Observe(gs, null, "Rob", true, T, true);
            var call = watch.Take(gs, T, false, true);
            Assert.AreEqual("insight-battle-ahead", call?.Topic);
            Assert.IsTrue(call.AdditionalValidity(gs));
            gs.SessionData.ClassPosition = 2; gs.OpponentData["Ciao"].ClassPosition = 3;
            Assert.IsFalse(call.AdditionalValidity(gs), "Rob ist an Ciao vorbei");
        }

        private static ObservedRaceCall Hold(ActiveRaceObserver observer, int place, ref double t, double until)
        {
            for (; t <= until; t += .25)
            {
                var gs = Rrca055MustSayTests.Race(place, 58); observer.Observe(gs, T.AddSeconds(t), "Rob", 0);
                var call = observer.Take(gs, T.AddSeconds(t), false, false, false, 0, null, "Rob");
                if (call != null) { t += .25; return call; }
            }
            return null;
        }

        [Test]
        public void A_place_won_back_is_told_although_the_loss_was_cut_off()
        {
            // 17:15:31 „Platz 3“ nach 1,7 s abgeschnitten, 17:15:45 zurück auf Platz 2: kein Wort.
            var observer = new ActiveRaceObserver(); double t = 0;
            Hold(observer, 2, ref t, 30);
            var lost = Hold(observer, 3, ref t, 40);
            Assert.AreEqual(3, lost?.StatedPosition);
            lost.MarkPlaybackStarted(T.AddSeconds(t)); observer.NotePositionHeard(3, 58, lost.DeliveryStartedUtc);
            lost.MarkPlaybackFinished(T.AddSeconds(t + .5), true); observer.NotePositionCut(lost.DeliveryStartedUtc);
            t += .75;
            var back = Hold(observer, 2, ref t, t + 12);
            Assert.IsNotNull(back, "Rob holt sich Platz 2 zurück");
            Assert.AreEqual(2, back.StatedPosition);
        }

        [Test]
        public void The_same_lap_time_is_not_read_twice()
        {
            GapEcho.Shared.Note("Rob, das ist deine schnellste Runde überhaupt hier! 1:48,788, 0,440 besser als die alte Marke.", new string[0], T.AddSeconds(14));
            Assert.IsTrue(GapEcho.Shared.ClockSaid("1:48,788 für diese Runde.", T));
            Assert.IsFalse(GapEcho.Shared.ClockSaid("1:49,126 für diese Runde.", T));
            Assert.IsFalse(GapEcho.Shared.ClockSaid("1:48,788 für diese Runde.", T.AddSeconds(20)), "eine frühere Runde zählt nicht");
        }

        // ---------- 5. Das Ende eines Rennens ----------

        private static SessionData Line(int place, SessionPhase phase, float front = -1, float rear = -1)
        {
            var s = Rrca055MustSayTests.Race(place, 59, phase).SessionData; s.SessionStartClassPosition = 9; s.TimeDeltaFront = front; s.TimeDeltaBehind = rear;
            return s;
        }

        [Test]
        public void A_podium_lost_on_the_line_is_not_told_as_a_comeback_only()
        {
            var photo = new PhotoFinish();
            photo.Observe(Line(3, SessionPhase.Green), T); photo.Observe(Line(3, SessionPhase.Checkered), T.AddSeconds(100));
            photo.Observe(Line(4, SessionPhase.Checkered, .0097f), T.AddSeconds(106));
            var end = Line(4, SessionPhase.Finished, .007f); photo.Observe(end, T.AddSeconds(108));
            var lines = Enumerable.Range(0, 4).Select(i => photo.Line(end, T.AddSeconds(108), i)).ToArray();
            Assert.AreEqual(4, lines.Distinct().Count());
            foreach (var l in lines) { StringAssert.Contains("Podest", l); StringAssert.Contains("Wimpernschlag", l); }
            string all = PhotoFinish.Into(new RaceRadioLanguage().Finish(end, false), end, lines[0]);
            StringAssert.StartsWith("Im Ziel! Platz 4. Ach, wie bitter!", all);
            Assert.IsNull(photo.Line(end, T.AddSeconds(130), 0), "lange her");
        }

        [Test]
        public void An_early_place_change_is_no_photo_finish()
        {
            var photo = new PhotoFinish();
            photo.Observe(Line(5, SessionPhase.Green), T); photo.Observe(Line(4, SessionPhase.Green), T.AddSeconds(60));
            var end = Line(4, SessionPhase.Finished); photo.Observe(end, T.AddSeconds(100));
            Assert.IsNull(photo.Line(end, T.AddSeconds(100), 0));
            photo = new PhotoFinish(); photo.Observe(Line(2, SessionPhase.Green), T); photo.Observe(Line(1, SessionPhase.Checkered, -1, .05f), T.AddSeconds(90));
            var won = Line(1, SessionPhase.Finished, -1, .04f); photo.Observe(won, T.AddSeconds(92));
            StringAssert.Contains("Wimpernschlag", photo.Line(won, T.AddSeconds(92), 0));
        }

        [Test]
        public void The_debrief_remembers_the_time_in_the_lead_and_the_last_lap()
        {
            ChronicleEntry E(double at, ChronicleKind kind, int place) => new ChronicleEntry { Utc = T.AddSeconds(at), Kind = kind, Position = place };
            var story = new List<ChronicleEntry> { E(0, ChronicleKind.Grid, 9), E(30, ChronicleKind.PositionGained, 2), E(429, ChronicleKind.PositionGained, 1),
                E(752, ChronicleKind.PositionLost, 2), E(820, ChronicleKind.PositionLost, 3), E(897, ChronicleKind.LastLap, 0), E(999, ChronicleKind.Finish, 4) };
            string text = SessionDebrief.Lead(story, 4, 0);
            StringAssert.Contains("5 Minuten", text); StringAssert.Contains("Platz 3 ging erst in der letzten Runde verloren", text);
            story.RemoveAt(2); story.RemoveAt(2);
            Assert.IsNull(SessionDebrief.Lead(story, 3, 0), "nie geführt, nichts verloren");
        }

        // ---------- 5b. Das zweite Rennen in Daytona (19:02 bis 19:19) ----------

        [Test]
        public void Second_place_under_yellow_is_told_at_once_without_praise()
        {
            // 18:08:14: Platz 2, aber örtliches Gelb nahm der Ansage das Lob und damit alles; der Platz kam 11 s später.
            var desk = new MustSayDesk(); var gs = Rrca055MustSayTests.Race(2, 60); gs.FlagData.isLocalYellow = true;
            var call = new ObservedRaceCall { Topic = "position", Text = "Vorbei an Mendes! Stark gemacht, Platz 2!", Priority = 5, Position = 2, StatedPosition = 2, SessionId = 60,
                SessionType = SessionType.Race, DetectedUtc = T, ExpiresUtc = T.AddSeconds(30), Evidence = "test", AdditionalValidity = live => !live.FlagData.isLocalYellow };
            desk.Offer(call, T);
            var heard = desk.Take(gs, T.AddSeconds(.5), false);
            Assert.IsNotNull(heard, "der Platz stimmt");
            StringAssert.Contains("Platz 2", heard.Text); StringAssert.DoesNotContain("Mendes", heard.Text);
            desk = new MustSayDesk(); gs.SessionData.ClassPosition = 3; desk.Offer(call, T.AddSeconds(1));
            Assert.IsNull(desk.Take(gs, T.AddSeconds(2), false), "der Platz ist wieder weg");
        }

        [Test]
        public void Side_by_side_at_the_line_the_finish_call_waits_for_the_order()
        {
            GameStateData At(int place, SessionPhase phase, double t, float rear)
            {
                var gs = new GameStateData(T.AddSeconds(t).Ticks); var from = Rrca055MustSayTests.Race(place, 61, phase);
                gs.SessionData = from.SessionData; gs.SessionData.TimeDeltaBehind = rear; gs.SessionData.TimeDeltaFront = 4; gs.carClass = from.carClass;
                return gs;
            }
            var watch = new LapWatch(); var before = At(2, SessionPhase.Checkered, 0, .1f);
            var line = At(2, SessionPhase.Finished, .1, .01f);
            Assert.IsNull(watch.Evaluate(before, line, 4, .01f, false), "Mendes ist gleichauf");
            Assert.IsNull(watch.Evaluate(line, At(2, SessionPhase.Finished, .8, .01f), 4, .01f, false));
            StringAssert.Contains("Platz 3", watch.Evaluate(line, At(3, SessionPhase.Finished, 1.2, 3), 0, 3, false));
            watch = new LapWatch(); Assert.IsNull(watch.Evaluate(before, line, 4, .01f, false));
            StringAssert.Contains("Platz 2", watch.Evaluate(line, At(2, SessionPhase.Finished, 1.8, .02f), 4, .02f, false), "die Reihenfolge blieb");
            StringAssert.Contains("Platz 2", new LapWatch().Evaluate(before, At(2, SessionPhase.Finished, .1, 1.4f), 4, 1.4f, false), "mit Luft sofort");
        }

        [Test]
        public void A_place_lost_on_the_line_is_in_the_story_but_later_sorting_is_not()
        {
            var chronicle = new RaceChronicle(); var rec = new ChronicleRecorder(chronicle);
            GameStateData At(int place, SessionPhase phase, float rear) { var gs = Rrca055MustSayTests.Race(place, 62, phase); gs.SessionData.TimeDeltaBehind = rear; gs.SessionData.TimeDeltaFront = 4; return gs; }
            rec.Observe(At(2, SessionPhase.Green, .3f), T); rec.Observe(At(2, SessionPhase.Checkered, .1f), T.AddSeconds(900));
            rec.Observe(At(2, SessionPhase.Finished, .01f), T.AddSeconds(1000)); rec.Observe(At(3, SessionPhase.Finished, 3), T.AddSeconds(1001.1));
            Assert.AreEqual(3, chronicle.Of(ChronicleKind.Finish).Single().Position);
            Assert.AreEqual(1, chronicle.Of(ChronicleKind.PositionLost).Count);
            rec.Observe(At(4, SessionPhase.Finished, 3), T.AddSeconds(1002)); rec.Observe(At(7, SessionPhase.Finished, 3), T.AddSeconds(1010));
            Assert.AreEqual(3, chronicle.Of(ChronicleKind.Finish).Single().Position, "späteres Umsortieren zählt nicht");
        }

        [Test]
        public void In_a_fight_the_top_speed_list_is_one_short_line()
        {
            string list = "Topspeed bisher: Svetlana Baklanova 277, Art Zei 276, Matheus Mendes 275. Du liegst mit 267 auf Rang 21.";
            Assert.Greater(RadioLoad.EstimateSeconds(list), RadioLoad.LongCallSeconds, "das lief 13 bis 15 s");
            var best = new TopSpeedWatch.TopSpeedEntry { Name = "Baklanova", Kmh = "277" };
            var lines = Enumerable.Range(0, 3).Select(i => TopSpeedWatch.ShortText(best, "267", 21, i)).ToArray();
            Assert.AreEqual(3, lines.Distinct().Count());
            foreach (var l in lines) { StringAssert.Contains("277", l); StringAssert.Contains("267", l); Assert.Less(RadioLoad.EstimateSeconds(l), 7); }
        }

        [Test]
        public void Behind_the_own_finish_line_the_crew_talks_first()
        {
            Assert.IsTrue(CrewSpeechPolicy.FinishTalkFirst(Rrca055MustSayTests.Race(3, 63, SessionPhase.Finished), true));
            Assert.IsFalse(CrewSpeechPolicy.FinishTalkFirst(Rrca055MustSayTests.Race(3, 63, SessionPhase.Finished), false), "in den Lücken meldet sich der Spotter");
            Assert.IsFalse(CrewSpeechPolicy.FinishTalkFirst(Rrca055MustSayTests.Race(3, 63), true), "im Rennen nie");
        }

        [TestCase("Ich meine nur jetzt hier für dieses Hotlapping.", true)]
        [TestCase("Sag mir nur für diese Session die Höchstgeschwindigkeit.", true)]
        [TestCase("Bitte nur heute die Sektoren ansagen.", true)]
        [TestCase("Das gilt vorübergehend.", true)]
        [TestCase("Merk dir, dass ich Abstände zum Vordermann häufiger hören will.", false)]
        [TestCase("Ich will nur die Abstände nach vorn hören.", false)]
        [TestCase("Sag mir ab jetzt immer die Rundenzeit.", false)]
        public void A_wish_for_now_does_not_become_a_permanent_note(string said, bool passing) => Assert.AreEqual(passing, DriverRadioPreferences.OnlyForNow(said));

        [TestCase("Auf Art Zei fehlen eine Sekunde.", "Auf Art Zei fehlt eine Sekunde.")]
        [TestCase("Auf Art Zei fehlen noch 1,0 Sekunden.", "Auf Art Zei fehlt noch eine Sekunde.")]
        [TestCase("Auf Art Zei fehlen 1,4 Sekunden.", "Auf Art Zei fehlen eins Komma vier Sekunden.")]
        public void One_second_is_missing_in_the_singular(string written, string spoken) => Assert.AreEqual(spoken, GermanRadioText.Prepare(written, true));

        [Test]
        public void Cold_tyres_are_no_news_with_the_rival_three_tenths_ahead()
        {
            string Heard(float front, string folder)
            {
                var gs = Rrca055MustSayTests.Race(3, 64); gs.SessionData.TimeDeltaFront = front; gs.SessionData.TimeDeltaBehind = 5; gs.SessionData.CompletedLaps = 2;
                var w = new LiveWarningDispatcher();
                var q = (QueuedMessage)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(QueuedMessage));
                q.messageName = folder; q.messageFolders = new List<string> { folder };
                Assert.IsTrue(w.Capture(q, gs, T)); w.Observe(gs, T);
                return w.Take(gs, T.AddSeconds(.1), false, m => true)?.Text;
            }
            Assert.IsNull(Heard(.3f, "tyre_monitor/cold_tyres_all_round"));
            Assert.IsNotNull(Heard(4, "tyre_monitor/cold_tyres_all_round"));
            Assert.IsNotNull(Heard(.3f, "tyre_monitor/hot_tyres_all_round"), "Hitze bleibt eine Warnung");
        }

        [Test]
        public void Under_yellow_the_gaps_go_on_but_nobody_calls_for_an_attack()
        {
            var heard = Drive(t => { var v = View(t, (float)Math.Max(.6, 2.6 - t * .02)); v.Yellow = true; return v; }, 140);
            Assert.GreaterOrEqual(heard.Count, 4, string.Join("\n", heard));
            foreach (var h in heard) StringAssert.DoesNotMatch("FrontRange|FrontSlip|FrontDuel|jetzt drauf|pushen|Druck machen", h.Value);
        }

        [Test]
        public void Two_cars_swapping_ahead_are_one_story()
        {
            // 18:05 bis 18:08: Art Zei und Mendes tauschten achtmal; jedes Mal ein neuer „Vordermann“ wäre Unsinn.
            var heard = Drive(t =>
            {
                bool first = (int)(t / 25) % 2 == 0; var v = View(t, .6f, -1, 3);
                v.Front.Id = first ? "a" : "c"; v.Front.Name = first ? "Zei" : "Mendes"; v.SecondAheadId = first ? "c" : "a"; return v;
            }, 170);
            Assert.AreEqual(0, heard.Count(h => h.Value.StartsWith("FrontIntro")), string.Join("\n", heard));
            Assert.That(heard.Count(h => h.Value.StartsWith("FrontSwap")), Is.InRange(1, 3), string.Join("\n", heard));
            Assert.AreEqual(1, heard.Count(h => h.Value.StartsWith("FrontRange")), string.Join("\n", heard));
        }

        // ---------- 6. Das echte Rennen noch einmal ----------

        /// <summary>
        /// Abstände am selben Streckenpunkt aus dem Mitschnitt (Kennungen statt Namen) und die Zeiten, in denen der Funk belegt war. Liegt nur auf
        /// Robs PC. Gibt aus, was er mit dieser Fassung wann gehört hätte.
        /// </summary>
        [Test, Category("Wiedergabe")]
        public void What_Rob_would_have_heard_in_this_race()
        {
            string folder = Environment.GetEnvironmentVariable("RRCA_VERFOLGUNG") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RRCA", "Rennpruefung", "verfolgung");
            if (!Directory.Exists(folder)) Assert.Ignore("nur auf Robs PC");
            double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
            foreach (var file in Directory.GetFiles(folder, "*.txt").OrderBy(f => f))
            {
                GapEcho.Shared.Reset();
                var rows = new List<string[]>(); var clips = new List<double[]>(); double length = 0; bool radio = false;
                foreach (var line in File.ReadLines(file))
                {
                    var p = line.Split(';');
                    if (p[0] == "laenge") length = D(p[1]); else if (p[0] == "[funk]") radio = true;
                    else if (radio) clips.Add(new[] { D(p[0]), D(p[1]) }); else rows.Add(p);
                }
                var watch = new ChaseWatch(); ObservedRaceCall waiting = null; ChaseKind kind = default(ChaseKind); double ownUntil = 0, measured = 0, before = 0, offered = 0;
                var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc); int calls = 0; double pace = ChaseWatch.Pace(file.Contains("haeufiger") ? .5 : 1); bool normal = !file.Contains("haeufiger");
                Console.WriteLine("== " + Path.GetFileNameWithoutExtension(file));
                foreach (var p in rows)
                {
                    double t = D(p[0]); var now = epoch.AddSeconds(t); int place = int.Parse(p[3]);
                    if (p[1] != "Green" || p[4] == "1") { before = 0; continue; }
                    int left = D(p[12]) >= 0 && D(p[13]) > 10 ? (int)Math.Ceiling(D(p[12]) / D(p[13])) + 1 : 1;
                    double busyUntil = Math.Max(ownUntil, clips.Where(c => c[0] <= t).Select(c => c[1]).DefaultIfEmpty(0).Max());
                    double share = clips.Where(c => c[1] > t - 120 && c[0] < t).Sum(c => Math.Min(c[1], t) - Math.Max(c[0], t - 120)) / 120;
                    var v = new ChaseView
                    {
                        SessionId = 1, Place = place, LapsLeft = left, LastLap = D(p[12]) < 0, Yellow = p.Length > 16 && p[16] == "1", Progress = D(p[5]), TrackLength = length, SilentSeconds = Math.Max(0, t - busyUntil),
                        TalkedEnough = normal && share >= RadioLoad.ShareLimit, SecondAheadId = p.Length > 15 && p[15] != "-1" ? p[15] : null,
                        Front = place > 1 && p[6] != "-1" ? new ChaseCar { Id = p[6], Name = "Vorn" + p[6], Gap = (float)D(p[7]), Place = place - 1 } : default(ChaseCar),
                        Rear = p[9] != "-1" ? new ChaseCar { Id = p[9], Name = "Hinten" + p[9], Gap = (float)D(p[10]), Place = place + 1 } : default(ChaseCar)
                    };
                    float near = Math.Min(v.Front.Seen ? v.Front.Gap : 99, v.Rear.Seen ? v.Rear.Gap * 2 : 99);
                    if (before > 0 && t - before < 2 && near < 6) measured += t - before;
                    before = t;
                    var fresh = watch.Step(v, now, pace);
                    if (fresh != null) { waiting = watch.Pending; kind = fresh.Value; offered = t; }
                    if (waiting == null || t < busyUntil + .3 || t < offered + .8) continue;
                    if (watch.Pending != waiting) { waiting = null; continue; }
                    waiting.TryReserve(now); waiting.MarkPlaybackStarted(now); double seconds = GermanRadioText.Prepare(waiting.Text, true).Length / 15.0; ownUntil = t + seconds; calls++;
                    Console.WriteLine(now.ToString("HH:mm:ss") + " P" + place + " v" + (v.Front.Seen ? v.Front.Gap.ToString("0.0") : "-") + " h" + (v.Rear.Seen ? v.Rear.Gap.ToString("0.0") : "-") + " " + kind + " | " + waiting.Text);
                    waiting = null;
                }
                Console.WriteLine(calls + " Ansagen, " + (measured / 60).ToString("0.0") + " min mit Gegner in Reichweite");
            }
        }
    }
}
