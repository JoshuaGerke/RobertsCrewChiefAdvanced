using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.49: Befunde aus dem iRacing-Rennen Road America (Short West, GR86, 06.12.2026). Rob: „Jedes Mal, wenn ich an Start/Ziel
    /// vorbeifahre, meldet Sara ein langsames Auto.“ Zwei Fahrer (Kostas Doulakis, Adam Urbanski) waren nie gestartet und standen
    /// „nicht in der Welt“; Crew Chief setzte sie auf 0 m und Tempo 0 – genau auf die Ziellinie. Sara sagte neunmal „der stehende
    /// Wagen ist noch da“.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca049RoadAmericaTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 6, 11, 32, 30, DateTimeKind.Utc);
        private const float Length = 3413.3f;

        private static GameStateData Race()
        {
            var s = new GameStateData(T.Ticks);
            s.SessionData.SessionId = 49; s.SessionData.SessionType = SessionType.Race; s.SessionData.SessionPhase = SessionPhase.Green;
            s.SessionData.ClassPosition = 8; s.SessionData.NumCarsOverall = s.SessionData.NumCarsInPlayerClass = 14;
            s.SessionData.LapsDeltaFront = s.SessionData.LapsDeltaBehind = 0;
            s.SessionData.TrackDefinition = new TrackDefinition("Road America Short West", 0, Length, new float[] { 0, 0 }, new float[] { 0, 0 });
            s.carClass = new CarData.CarClass { carClassEnum = CarData.CarClassEnum.AUDI_TT_CUP };
            s.FuelData.FuelUseActive = true; s.FuelData.FuelLeft = 70; s.EngineData.EngineWaterTemp = 90;
            return s;
        }

        private static OpponentData Rival(GameStateData s, string key, string name)
        {
            var c = new OpponentData { DriverRawName = name, CarNumber = key, ClassPosition = 13, CarClass = s.carClass, CompletedLaps = 0 };
            s.OpponentData[key] = c;
            return c;
        }

        private static float[] World(double distance)
        {
            double a = distance / Length * 2 * Math.PI, r = Length / (2 * Math.PI);
            return new[] { (float)(Math.Cos(a) * r), 0f, (float)(Math.Sin(a) * r) };
        }

        /// <summary>Rob fährt mit 52 m/s von 3050 m über die Ziellinie (wie im Log), die Gegner bleiben, wo sie sind.</summary>
        private static ObservedRaceCall Drive(GameStateData s, out TrackAwareness tracks, Action<GameStateData> each = null)
        {
            tracks = new TrackAwareness(); var watch = new RaceTrafficWatch(); ObservedRaceCall call = null;
            for (int i = 0; i <= 80; i++)
            {
                double t = i * .1, own = 3050 + 52 * t;
                s.Now = T.AddSeconds(t); s.SessionData.SessionRunningTime = 100 + (float)t;
                s.SessionData.CompletedLaps = 2 + (int)Math.Floor(own / Length);
                s.PositionAndMotionData.DistanceRoundTrack = (float)(own % Length); s.PositionAndMotionData.CarSpeed = 52;
                s.PositionAndMotionData.WorldPosition = World(own);
                each?.Invoke(s);
                tracks.Observe(s, s.Now); watch.Observe(tracks, s, s.Now);
                call = watch.Take(s, s.Now, false, true) ?? call;
            }
            return call;
        }

        [Test]
        public void Car_not_in_the_world_is_no_stopped_car_on_the_finish_line()
        {
            var s = Race();
            foreach (var (key, name) in new[] { ("4", "Kostas Doulakis"), ("13", "Adam Urbanski") })
            {
                var c = Rival(s, key, name);
                c.NotInWorld = true; c.DistanceRoundTrack = 0; c.Speed = 0; c.WorldPosition = null;
            }
            var call = Drive(s, out var tracks);
            Assert.IsNull(call, "keine Warnung über Wagen in der Garage");
            Assert.IsFalse(tracks.Snapshot.Cars.Any(), "ohne Platz in der Welt keine Streckenposition");
        }

        [Test]
        public void Zero_position_with_zero_speed_and_no_world_is_an_adapter_default_in_every_sim()
        {
            var s = Race();
            var c = Rival(s, "4", "Kostas Doulakis");
            c.DistanceRoundTrack = 0; c.Speed = 0; c.WorldPosition = null; // ohne iRacing-Flag, z. B. eine andere Sim
            Assert.IsNull(Drive(s, out var tracks));
            Assert.IsFalse(tracks.Snapshot.Cars.Any());
        }

        [Test]
        public void Real_stopped_car_on_the_track_ahead_is_still_called()
        {
            var s = Race();
            var c = Rival(s, "7", "Pedro Almeida11");
            c.DistanceRoundTrack = 3300; c.Speed = 0; c.WorldPosition = World(3300);
            var call = Drive(s, out var tracks);
            Assert.IsNotNull(call, "eine echte Gefahr bis 200 m voraus bleibt");
            Assert.AreEqual("race-hazard-ahead", call.Topic);
        }

        [Test]
        public void Garage_stack_and_not_in_world_are_parked_off_track_but_a_lone_stopped_car_is_not()
        {
            var cars = new List<KeyValuePair<string, OpponentData>>
            {
                new KeyValuePair<string, OpponentData>("a", new OpponentData { Speed = 0, DistanceRoundTrack = 3032, WorldPosition = new[] { 101.7f, 0f, 101.7f } }),
                new KeyValuePair<string, OpponentData>("b", new OpponentData { Speed = 0, DistanceRoundTrack = 3032, WorldPosition = new[] { 101.75f, 0f, 101.68f } }),
                new KeyValuePair<string, OpponentData>("c", new OpponentData { Speed = 0, DistanceRoundTrack = 1200, WorldPosition = new[] { -40f, 0f, 250f } }),
                new KeyValuePair<string, OpponentData>("d", new OpponentData { Speed = 0, DistanceRoundTrack = 0, NotInWorld = true }),
                new KeyValuePair<string, OpponentData>("e", new OpponentData { Speed = 45, DistanceRoundTrack = 0, WorldPosition = null }),
            };
            var parked = TrackAwareness.ParkedOffTrack(cars);
            CollectionAssert.AreEquivalent(new[] { "a", "b", "d" }, parked.ToArray(),
                "RaceRoom-Garagenstapel und iRacing „nicht in der Welt“; der einzelne stehende Wagen und der fahrende auf der Linie zählen");
        }

        [Test]
        public void Safety_car_never_enters_the_field_picture()
        {
            var pic = new FieldPicture();
            var f = new FieldFrame
            {
                Utc = T, Sim = "LMU", Track = "Test", Layout = "GP", TrackLength = Length, LayoutVerified = true, NumCars = 3, Session = FieldSession.Race, Phase = FieldPhase.Green,
                Cars = new[]
                {
                    new FieldCarFrame { Slot = 0, Name = "Rob", IsPlayer = true, LapDistance = 3100, Speed = 50, X = float.NaN, Z = float.NaN, CurrentLapValid = true },
                    new FieldCarFrame { Slot = 1, Name = "Safety Car", LapDistance = 3300, Speed = 0, X = float.NaN, Z = float.NaN, CurrentLapValid = true },
                    new FieldCarFrame { Slot = 2, Name = "Pedro Almeida11", LapDistance = 3250, Speed = 48, X = float.NaN, Z = float.NaN, CurrentLapValid = true },
                },
                PlayerIndex = 0
            };
            var v = pic.Observe(f);
            Assert.IsNull(v.ByName("Safety Car"), "Safety Car ist kein Gegner und keine Gefahr");
            Assert.IsNotNull(v.ByName("Pedro Almeida11"));
        }

        [Test]
        public void Drivers_who_never_started_are_named_once_after_the_start_with_the_real_field_size()
        {
            RadioLanguage.Current = RadioLanguage.German;
            var s = Race();
            var kostas = Rival(s, "4", "Kostas Doulakis"); kostas.NotInWorld = true;
            var adam = Rival(s, "13", "Adam Urbanski"); adam.NotInWorld = true;
            var pedro = Rival(s, "7", "Pedro Almeida11"); pedro.WorldPosition = World(3300); pedro.DistanceRoundTrack = 3300;
            // Beim Einreihen steht auch Pedro noch „nicht in der Welt“ – das ist kein Nichtstarter.
            pedro.NotInWorld = true;
            var watch = new NonStarterWatch();
            s.SessionData.SessionPhase = SessionPhase.Gridwalk; watch.Observe(s, true, T);
            pedro.NotInWorld = false; pedro.Speed = 40;
            s.SessionData.SessionPhase = SessionPhase.Green;
            watch.Observe(s, true, T.AddSeconds(1));
            Assert.IsNull(watch.Take(s, T.AddSeconds(30), false, true), "erst nach 45 s");
            watch.Observe(s, true, T.AddSeconds(30));
            Assert.IsNull(watch.Take(s, T.AddSeconds(30), false, true));
            s.Now = T.AddSeconds(47);
            watch.Observe(s, true, T.AddSeconds(47));
            var call = watch.Take(s, T.AddSeconds(47), false, true);
            Assert.IsNotNull(call);
            Assert.AreEqual("field-dns", call.Topic);
            StringAssert.Contains("Kostas Doulakis", call.Text);
            StringAssert.Contains("Adam Urbanski", call.Text);
            StringAssert.DoesNotContain("Pedro", call.Text);
            StringAssert.Contains("2 Autos", call.Text, "Rob plus Pedro fahren");
            watch.Observe(s, true, T.AddSeconds(60));
            Assert.IsNull(watch.Take(s, T.AddSeconds(61), false, true), "nur einmal");
        }

        [Test]
        public void Sprint_fuel_report_skips_the_lap_range_when_the_tank_is_far_more_than_enough()
        {
            var plenty = new FuelEstimate { PerLap = 1f, LapsRemaining = 11 };
            Assert.IsTrue(AiRadioSchedule.PlentyOfFuel(77.8f, plenty), "78 Runden Reichweite bei 11 Runden Rest");
            Assert.IsFalse(AiRadioSchedule.PlentyOfFuel(20f, plenty), "knapp doppelt: Reichweite bleibt interessant");
            Assert.IsFalse(AiRadioSchedule.PlentyOfFuel(77.8f, null), "ohne Renndistanz keine Aussage");
            Assert.IsFalse(AiRadioSchedule.PlentyOfFuel(77.8f, new FuelEstimate { PerLap = 1f, LapsRemaining = 11, ProvisionalConsumption = true }),
                "nur mit gemessenem Verbrauch");
        }

        [Test]
        public void Quali_debrief_never_claims_rank_one_when_the_timesheet_was_already_cleared()
        {
            // 11:26:43: „Deine Bestzeit: 1:28,699, das ist Rang 1“ – Rob war Achter. Beim Sessionwechsel waren alle Bestzeiten gelöscht.
            RadioLanguage.Current = RadioLanguage.German;
            var rob = new FieldCarView { Name = "Rob", Place = 8, PlaceClass = 8, BestLap = float.NaN, FastestAnyLap = float.NaN, IsPlayer = true, Motion = CarMotion.InPit, InPit = true };
            var cars = new List<FieldCarView> { rob };
            for (int i = 1; i <= 13; i++)
                cars.Add(new FieldCarView { Name = "Fahrer " + i, Place = i < 8 ? i : i + 1, PlaceClass = i < 8 ? i : i + 1, BestLap = float.NaN, FastestAnyLap = float.NaN, Motion = CarMotion.Normal });
            var v = new FieldView { Utc = T, Sim = "iRacing", Track = "Road America", Session = FieldSession.Qualify, Phase = FieldPhase.Checkered,
                TimedSession = true, TimeRemaining = 0, Cars = cars, Player = rob, RaceMinutes = new[] { -1, -1, -1 }, RaceLaps = new[] { -1, -1, -1 } };
            string text = SessionDebrief.Compose(v, "Rob", 1.0f, 1, 0, 88.699f);
            StringAssert.Contains("1:28,699", text);
            StringAssert.DoesNotContain("Rang 1", text);
            StringAssert.Contains("Rang 8", text, "ohne Zeitenliste gilt der Platz der Sim");
            StringAssert.DoesNotContain("auf die Spitze", text, "ohne Zeiten der anderen kein Rückstand");
            rob.Place = 0;
            text = SessionDebrief.Compose(v, "Rob", 1.0f, 1, 0, 88.699f);
            StringAssert.DoesNotContain("Rang", text, "ohne Platz nur die Zeit");
        }
    }
}
