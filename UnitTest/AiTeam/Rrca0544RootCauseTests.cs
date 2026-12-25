using System;
using System.IO;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Hazards;
using CrewChiefV4.GameState;
using iRSDKSharp;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>0.54.4: gemeinsame Ursachen aus der Auswertung von 47 aufgezeichneten Rennen (25.12.2026) und die iRacing-Namen in Anführungszeichen.</summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca0544RootCauseTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        private string folder;

        [SetUp]
        public void Start()
        {
            RadioLanguage.Current = RadioLanguage.German;
            folder = Path.Combine(Path.GetTempPath(), "rrca0544-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void End() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        private static GameStateData Race(int position, bool pit = false, int laps = 5)
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 544; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = s.SessionData.OverallPosition = position; s.SessionData.CompletedLaps = laps; s.SessionData.CurrentLapIsValid = true;
            s.SessionData.TrackDefinition = new TrackDefinition("Oulton", 4286f);
            s.carClass = new CarData.CarClass(); s.PositionAndMotionData.CarSpeed = pit ? 20 : 50; s.PitData.InPitlane = pit;
            return s;
        }

        private double clock;
        private ObservedRaceCall Hold(ActiveRaceObserver observer, GameStateData gs, double from, double to)
        {
            for (double t = from; t <= to; t += .25)
            {
                observer.Observe(gs, T.AddSeconds(t), "Rob", 0);
                clock = t;
                var call = observer.Take(gs, T.AddSeconds(t), false, false, false, 0, null, "Rob");
                if (call != null) return call;
            }
            return null;
        }

        private static DateTime Say(ActiveRaceObserver observer, ObservedRaceCall call, double at)
        {
            call.MarkPlaybackStarted(T.AddSeconds(at));
            observer.NotePositionHeard(call.StatedPosition, call.SessionId, call.DeliveryStartedUtc);
            return call.DeliveryStartedUtc;
        }

        // ---------- 1. Der Platz zählt erst, wenn Rob ihn gehört hat ----------

        [Test]
        public void Place_after_the_own_stop_is_told_although_it_did_not_change_on_track()
        {
            var observer = new ActiveRaceObserver();
            Hold(observer, Race(9), 0, 30);
            Hold(observer, Race(16, pit: true), 30.25, 60);
            var call = Hold(observer, Race(16), 60.25, 80);
            Assert.IsNotNull(call, "„du bist raus, Platz 16“ kam nicht an");
            Assert.AreEqual(16, call.StatedPosition);
            StringAssert.Contains("16", call.Text);
            Assert.GreaterOrEqual(clock, 72, "zuerst hat die Boxenausfahrt das Wort");
            Say(observer, call, clock + .1);
            call.MarkPlaybackFinished(T.AddSeconds(clock + 2), false);
            Assert.IsNull(Hold(observer, Race(16), clock + 2.25, clock + 60), "einmal genügt");
        }

        [Test]
        public void Cut_place_comes_back_short_and_soon()
        {
            var observer = new ActiveRaceObserver();
            Hold(observer, Race(9), 0, 30);
            var first = Hold(observer, Race(8), 30.25, 45);
            Assert.IsNotNull(first);
            var started = Say(observer, first, clock + .1);
            first.MarkPlaybackFinished(T.AddSeconds(clock + .5), true);
            observer.NotePositionCut(started);
            Assert.AreEqual(9, observer.KnownPosition);
            double cutAt = clock + .5;
            var again = Hold(observer, Race(8), cutAt + .25, cutAt + 10);
            Assert.IsNotNull(again);
            Assert.AreEqual(8, again.StatedPosition);
            Assert.LessOrEqual(again.Text.Length, 32, again.Text);
            Assert.LessOrEqual(clock - cutAt, 6, "gleich danach, nicht irgendwann");
        }

        [Test]
        public void Short_forms_vary_and_name_the_place()
        {
            var s = Race(7).SessionData;
            var all = Enumerable.Range(0, 5).SelectMany(i => new[] { ActiveRaceObserver.PlaceShort(s, 7, i), ActiveRaceObserver.BackOnTrack(s, 7, i) }).ToArray();
            Assert.AreEqual(10, all.Distinct().Count());
            foreach (var text in all) StringAssert.Contains("latz 7", text);
        }

        [Test]
        public void Places_count_again_without_a_start_verdict_after_ninety_seconds()
        {
            var rhythm = new RaceRhythm();
            for (int t = 0; t <= 100; t++) rhythm.Observe(Race(10, laps: 0), T.AddSeconds(t));
            Assert.IsFalse(rhythm.Sorted(false, T.AddSeconds(60)));
            Assert.IsTrue(rhythm.Sorted(true, T.AddSeconds(60)));
            Assert.IsTrue(rhythm.Sorted(false, T.AddSeconds(95)));
        }

        // ---------- 2. Abgeschnitten heißt nicht gesagt ----------

        [Test]
        public void Cut_field_news_and_own_lap_come_back_once()
        {
            var cut = new PlaybackOutcome { State = AudioState.Interrupted, PlayedSeconds = .5, LengthSeconds = 3 };
            foreach (var topic in new[] { "field-retired", "field-pit", "own-lap" })
            {
                var call = new ObservedRaceCall { Topic = topic, Text = "Smith ist in der Box.", Priority = 5, DetectedUtc = T, SessionType = SessionType.Race, SessionId = 544 };
                var again = RadioPlayback.Repeat(call, cut, T.AddSeconds(6));
                Assert.IsNotNull(again, topic);
                Assert.AreEqual(call.Text, again.Text); Assert.AreEqual(5, again.Priority);
                Assert.IsNull(RadioPlayback.Repeat(again, cut, T.AddSeconds(9)), "nur einmal");
                Assert.IsNull(RadioPlayback.Repeat(call, cut, T.AddSeconds(25)), "veraltet");
            }
            Assert.IsFalse(RadioPlayback.Protected("field-pit"), "Gefahr und Spotter dürfen weiter unterbrechen");
        }

        // ---------- 4. Klassen (Crew-Chief-Abgleich) ----------

        private static CarData.CarClass Class(CarData.CarClassEnum e, int performance) => new CarData.CarClass { carClassEnum = e, ClassPerformanceIndex = performance };

        private static GameStateData TwoClasses(int own, int other)
        {
            var gs = Race(4); gs.carClass = Class(CarData.CarClassEnum.DTM_2026, own);
            for (int p = 1; p <= 5; p++)
                if (p != 4) gs.OpponentData["d" + p] = new OpponentData { DriverRawName = "d" + p, OverallPosition = p, CarClass = p < 3 ? Class(CarData.CarClassEnum.GT3, other) : gs.carClass };
            return gs;
        }

        [Test]
        public void Raceroom_ranks_by_performance_index()
        {
            var game = CrewChief.gameDefinition; int classes = GameStateData.NumberOfClasses; bool multi = GameStateData.Multiclass;
            try
            {
                CrewChief.gameDefinition = GameDefinition.raceRoom;
                foreach (int before in new[] { 1, 2 })
                {
                    GameStateData.NumberOfClasses = before;
                    var one = TwoClasses(334, 334); one.sortClassPositions();
                    Assert.AreEqual(4, one.SessionData.ClassPosition, "eine Wertung"); Assert.IsFalse(GameStateData.Multiclass);
                }
                GameStateData.NumberOfClasses = 2;
                var two = TwoClasses(315, 334); two.sortClassPositions();
                Assert.AreEqual(2, two.SessionData.ClassPosition); Assert.IsTrue(GameStateData.Multiclass);
                foreach (int missing in new[] { 0, -1 })
                {
                    GameStateData.NumberOfClasses = 2;
                    var old = TwoClasses(missing, missing); old.sortClassPositions();
                    Assert.AreEqual(2, old.SessionData.ClassPosition, "ohne Index zählt weiter die Klassenkennung");
                    Assert.IsFalse(CarData.IsCarClassEqual(Class(CarData.CarClassEnum.DTM_2026, missing), Class(CarData.CarClassEnum.GT3, missing), false));
                }
            }
            finally { CrewChief.gameDefinition = game; GameStateData.NumberOfClasses = classes; GameStateData.Multiclass = multi; }
            Assert.AreEqual(334, CrewChiefV4.AiTeam.Field.R3EFieldSource.RankingClass(13136, 334));
            Assert.AreEqual(13136, CrewChiefV4.AiTeam.Field.R3EFieldSource.RankingClass(13136, -1));
        }

        [Test]
        public void Lmu_start_call_waits_for_the_own_class()
        {
            var old = RaceSituationWatch.ClassesReleasedSeparately;
            try
            {
                GameStateData At(SessionPhase phase, float kmh) { var gs = Race(12, laps: 0); gs.SessionData.SessionPhase = phase; gs.PositionAndMotionData.CarSpeed = kmh / 3.6f; return gs; }
                foreach (bool several in new[] { true, false })
                {
                    RaceSituationWatch.ClassesReleasedSeparately = () => several;
                    var watch = new RaceSituationWatch(); var before = At(SessionPhase.Formation, 60); watch.Evaluate(null, before, T);
                    double said = -1;
                    for (double t = .1; t < 12; t += .1)
                    {
                        var gs = At(SessionPhase.Green, t < 5.2 ? 60 : 60 + (float)(t - 5.2) * 24);
                        if (Math.Abs(t - .4) < .01) watch.NoteCrewChiefGreen(T.AddSeconds(t));
                        foreach (var call in watch.Evaluate(before, gs, T.AddSeconds(t)).Where(c => c.Topic == "race-start")) { Assert.Less(said, 0, "ein Startruf je Start"); said = t; }
                        before = gs;
                    }
                    if (several) { Assert.Greater(said, 5.2); Assert.Less(said, 5.6); } else Assert.Less(said, .2);
                }
            }
            finally { RaceSituationWatch.ClassesReleasedSeparately = old; }
        }

        // ---------- 3. iRacing-Namen in Anführungszeichen ----------

        [Test]
        public void Yaml_values_lose_their_quotes()
        {
            const string yaml = "---\nWeekendInfo:\n TrackName: \"suzuka grandprix\"\n TrackID: 168\n TrackDisplayName: Suzuka International\n TrackCity: \"\"\n TrackCountry: Japan\n TrackPitSpeedLimit: 59.99 kph\n";
            Assert.AreEqual("suzuka grandprix", YamlParser.Parse(yaml, "WeekendInfo:TrackName:"));
            Assert.AreEqual("168", YamlParser.Parse(yaml, "WeekendInfo:TrackID:"));
            Assert.AreEqual("Suzuka International", YamlParser.Parse(yaml, "WeekendInfo:TrackDisplayName:"));
            Assert.IsNull(YamlParser.Parse(yaml, "WeekendInfo:TrackCity:"));
        }

        [Test]
        public void Old_quoted_names_are_recognised_by_their_checksum_only()
        {
            Assert.AreEqual("FIA F4", RaceFactContext.WithoutQuotes("FIA F4/9DF917632606436D"));
            Assert.AreEqual("donington gp", RaceFactContext.WithoutQuotes("donington gp/383734F4E2450A83"));
            Assert.AreEqual("donington gp/0/3945m", RaceFactContext.WithoutQuotes("donington gp /0/3945m/72082C86A0F7F3F3"));
            Assert.AreEqual("FIA F4/9DF917632606436E", RaceFactContext.WithoutQuotes("FIA F4/9DF917632606436E"), "falscher Prüfrest");
            Assert.AreEqual("The Bend Manthey 2026 92:WEC/C2DBC5372DC7AC92", RaceFactContext.WithoutQuotes("The Bend Manthey 2026 92:WEC/C2DBC5372DC7AC92"), "LMU bleibt");
            Assert.AreEqual("Oulton/0/4286m", RaceFactContext.WithoutQuotes("Oulton/0/4286m"));
            Assert.AreEqual(RaceFactContext.Label("FIA F4"), RaceFactContext.Label("\"FIA F4\""));
        }

        private static JObject Lap(string car, string track, string layout, double seconds) => new JObject
        {
            ["simulator"] = "iRacing", ["fahrzeug"] = car, ["strecke"] = track, ["layout"] = layout, ["klasse"] = "3188", ["bestzeit_s"] = seconds,
            ["datum_utc"] = "2026-12-07T19:58:00.0000000Z", ["verbesserungen"] = 4
        };

        [Test]
        public void Best_laps_survive_the_new_names_and_the_old_file_is_kept()
        {
            string path = Path.Combine(folder, PersonalBestStore.FileFor("iRacing"));
            File.WriteAllText(path, new JObject { ["schema"] = 1, ["simulation"] = "iRacing", ["bestzeiten"] = new JArray(
                Lap("FIA F4/9DF917632606436D", "suzuka grandprix/C45711BF86C112A5", "suzuka grandprix /0/5754m/675E7979342F49CE", 122.82),
                Lap("FIA F4/9DF917632606436D", "donington gp/383734F4E2450A83", "donington gp /0/3945m/72082C86A0F7F3F3", 90.638),
                Lap("FIA F4", "donington gp", "donington gp/0/3945m", 91.2)) }.ToString());
            string before = File.ReadAllText(path);
            var store = new PersonalBestStore(folder, "iRacing");
            Assert.AreEqual(2, store.Count);
            Assert.AreEqual(122.82f, store.Find("iRacing", "FIA F4", "suzuka grandprix", "suzuka grandprix/0/5754m").LapSeconds, .001f);
            Assert.AreEqual(90.638f, store.Find("iRacing", "FIA F4", "donington gp", "donington gp/0/3945m").LapSeconds, .001f, "die schnellere zählt");
            Assert.AreEqual(before, File.ReadAllText(path + ".vor-umbenennung"));
            Assert.AreEqual(2, new PersonalBestStore(folder, "iRacing").Count, "zweites Laden ändert nichts");
        }

        [Test]
        public void Current_state_finds_the_lap_stored_under_the_quoted_name()
        {
            var gs = Race(1); gs.carName = "FIA F4"; gs.SessionData.TrackDefinition = new TrackDefinition("donington gp", 3945.2f);
            var now = RaceFactContext.FromGameState("iRacing", gs, T);
            var old = new RaceFactContext("iRacing", "FIA F4/9DF917632606436D", "donington gp/383734F4E2450A83", "donington gp /0/3945m/72082C86A0F7F3F3", now.CarClass);
            Assert.IsTrue(now.SameVehicleTrack(old));
        }
    }
}
