using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using CrewChiefV4.AiTeam;
using CrewChiefV4.AiTeam.Field;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Feldleser für AMS2, LMU, AC und iRacing (Rob 21.11.2026: „danach für die anderen Sims“): jedes Rohbild wird aus einem
    /// selbst gebauten Speicherabbild mit den Offsets der Crew-Chief-Strukturen gelesen.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class FieldSourceTests
    {
        private static readonly DateTime T = new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);
        private string wasLanguage;
        [SetUp] public void Setup() { wasLanguage = RadioLanguage.Current; RadioLanguage.Current = RadioLanguage.German; }
        [TearDown] public void TearDown() { RadioLanguage.Current = wasLanguage; }

        private static void I(byte[] b, int o, int v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void U(byte[] b, int o, uint v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void F(byte[] b, int o, float v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void D(byte[] b, int o, double v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void S(byte[] b, int o, string s) => Encoding.UTF8.GetBytes(s).CopyTo(b, o);

        [Test]
        public void Ams2_reads_all_participants_session_and_temperatures()
        {
            var b = new byte[AMS2FieldSource.StructSize];
            U(b, AMS2FieldSource.oGame, 2); U(b, AMS2FieldSource.oSession, 5); U(b, AMS2FieldSource.oRace, 2);
            I(b, AMS2FieldSource.oViewed, 1); I(b, AMS2FieldSource.oNum, 2);
            S(b, AMS2FieldSource.oTrack, "Interlagos"); S(b, AMS2FieldSource.oVariation, "GP"); F(b, AMS2FieldSource.oLength, 4309f);
            F(b, AMS2FieldSource.oDuration, 1200f); F(b, AMS2FieldSource.oRemaining, 900f); F(b, AMS2FieldSource.oAir, 24f); F(b, AMS2FieldSource.oTrackTemp, 36f);
            for (int i = 0; i < 2; i++)
            {
                int o = AMS2FieldSource.oParts + i * AMS2FieldSource.PartSize;
                b[o + AMS2FieldSource.pActive] = 1; S(b, o + AMS2FieldSource.pName, i == 0 ? "Ayrton" : "Rob");
                F(b, o + AMS2FieldSource.pDist, 1000f + i * 50); U(b, o + AMS2FieldSource.pPlace, (uint)(i + 1)); U(b, o + AMS2FieldSource.pLaps, 3);
                F(b, AMS2FieldSource.oSpeeds + 4 * i, 60f + i); F(b, AMS2FieldSource.oFastLap + 4 * i, 82.5f + i);
                F(b, AMS2FieldSource.oFast1 + 4 * i, 25f); F(b, AMS2FieldSource.oFast2 + 4 * i, 30f); F(b, AMS2FieldSource.oFast3 + 4 * i, 27f);
            }
            b[AMS2FieldSource.oInvalid + 1] = 1;
            U(b, AMS2FieldSource.oPitModes, 2);
            var f = new FieldFrame();
            Assert.IsTrue(AMS2FieldSource.ParseBuffer(b, f, T));
            Assert.AreEqual("Interlagos", f.Track); Assert.AreEqual(FieldSession.Race, f.Session); Assert.AreEqual(FieldPhase.Green, f.Phase);
            Assert.IsTrue(f.TimedSession); Assert.AreEqual(900f, f.TimeRemaining); Assert.AreEqual(20, f.RaceMinutes[0]);
            Assert.AreEqual(24f, f.AirTempC); Assert.AreEqual(36f, f.TrackTempC);
            Assert.AreEqual(2, f.Cars.Length); Assert.AreEqual("Rob", f.Player.Name); Assert.AreEqual(2, f.Player.Place);
            Assert.AreEqual(61f, f.Player.Speed); Assert.IsFalse(f.Player.CurrentLapValid);
            Assert.IsTrue(f.Cars[0].InPit); Assert.AreEqual(27f, f.Cars[0].SplitBest3);
            var view = new FieldPicture().Observe(f);
            Assert.AreEqual(30f, view.Cars[0].BestS2, "getrennte Bestsektoren werden direkt übernommen");
            Assert.That(view.Cars[0].GapM, Is.EqualTo(-50).Within(.01));
        }

        [Test]
        public void Ams2_safety_car_is_no_competitor_and_extra_laps_are_read()
        {
            var b = new byte[AMS2FieldSource.StructSize];
            U(b, AMS2FieldSource.oGame, 2); U(b, AMS2FieldSource.oSession, 5); U(b, AMS2FieldSource.oRace, 2);
            I(b, AMS2FieldSource.oViewed, 0); I(b, AMS2FieldSource.oNum, 3);
            S(b, AMS2FieldSource.oTrack, "Donington"); F(b, AMS2FieldSource.oLength, 4023f);
            F(b, AMS2FieldSource.oDuration, 600f); F(b, AMS2FieldSource.oRemaining, 100f); I(b, AMS2FieldSource.oExtraLaps, 1);
            for (int i = 0; i < 3; i++)
            {
                int o = AMS2FieldSource.oParts + i * AMS2FieldSource.PartSize;
                b[o + AMS2FieldSource.pActive] = 1; S(b, o + AMS2FieldSource.pName, new[] { "Rob", "Ayrton", "Safety Car" }[i]);
                U(b, o + AMS2FieldSource.pPlace, (uint)(i + 1));
            }
            var f = new FieldFrame();
            Assert.IsTrue(AMS2FieldSource.ParseBuffer(b, f, T));
            Assert.AreEqual(2, f.NumCars); Assert.AreEqual(3, f.Cars.Length, "auf der Strecke bleibt es sichtbar");
            Assert.AreEqual(1, f.ExtraLaps);
        }

        [Test]
        public void Ams2_without_game_is_no_frame()
        {
            var b = new byte[AMS2FieldSource.StructSize];
            Assert.IsFalse(AMS2FieldSource.ParseBuffer(b, new FieldFrame(), T));
        }

        [Test]
        public void Lmu_reads_scoring_with_menu_state_and_lap_based_race()
        {
            var b = new byte[LMUFieldSource.StructSize];
            int info = LMUFieldSource.oInfo;
            S(b, info + LMUFieldSource.iTrack, "Circuit de la Sarthe"); I(b, info + LMUFieldSource.iSession, 10);
            D(b, info + LMUFieldSource.iEt, 30); D(b, info + LMUFieldSource.iEnd, 0); I(b, info + LMUFieldSource.iMaxLaps, 12);
            D(b, info + LMUFieldSource.iLapDist, 13626); I(b, info + LMUFieldSource.iNum, 2); b[info + LMUFieldSource.iPhase] = 5;
            b[info + LMUFieldSource.iRealtime] = 0; D(b, info + LMUFieldSource.iAir, 21); D(b, info + LMUFieldSource.iTrackTemp, 29);
            for (int i = 0; i < 2; i++)
            {
                int o = LMUFieldSource.oVeh + i * LMUFieldSource.VehSize;
                I(b, o + LMUFieldSource.vId, 10 + i); S(b, o + LMUFieldSource.vName, i == 0 ? "Kubica" : "Rob");
                BitConverter.GetBytes((short)4).CopyTo(b, o + LMUFieldSource.vLaps); D(b, o + LMUFieldSource.vDist, 5000 + i * 100);
                D(b, o + LMUFieldSource.vBest1, 60); D(b, o + LMUFieldSource.vBest2, 140); D(b, o + LMUFieldSource.vBest, 215);
                b[o + LMUFieldSource.vPlayer] = (byte)i; b[o + LMUFieldSource.vPlace] = (byte)(i + 1); b[o + LMUFieldSource.vCount] = 2;
                D(b, o + LMUFieldSource.vVel, 3); D(b, o + LMUFieldSource.vVel + 16, 4);
            }
            var f = new FieldFrame();
            Assert.IsTrue(LMUFieldSource.ParseBuffer(b, f, T));
            Assert.AreEqual("Circuit de la Sarthe", f.Track); Assert.AreEqual(FieldSession.Race, f.Session);
            Assert.IsTrue(f.InMenus, "Garagenmonitor"); Assert.IsTrue(f.LapsSession); Assert.IsFalse(f.TimedSession); Assert.AreEqual(12, f.RaceLaps[0]);
            Assert.AreEqual(21f, f.AirTempC); Assert.AreEqual("Rob", f.Player.Name); Assert.AreEqual(5f, f.Player.Speed, 1e-4);
            Assert.AreEqual(140f, f.Player.BestS12);
        }

        /// <summary>LMU Sebring Multiclass: zwei Hypercars, zwei GT3, Rob im GT3 auf Gesamtplatz 3.</summary>
        private static byte[] LmuMulticlass(byte phase)
        {
            var b = new byte[LMUFieldSource.StructSize];
            int info = LMUFieldSource.oInfo;
            S(b, info + LMUFieldSource.iTrack, "Sebring International Raceway"); I(b, info + LMUFieldSource.iSession, 10);
            D(b, info + LMUFieldSource.iEt, 600); D(b, info + LMUFieldSource.iEnd, 3600); I(b, info + LMUFieldSource.iMaxLaps, 0);
            D(b, info + LMUFieldSource.iLapDist, 6019); I(b, info + LMUFieldSource.iNum, 4); b[info + LMUFieldSource.iPhase] = phase;
            b[info + LMUFieldSource.iRealtime] = 1;
            var cars = new[] { Tuple.Create("Kubica", "Hyper", 1), Tuple.Create("Lopez", "GT3", 2), Tuple.Create("Rob", "gt3", 3), Tuple.Create("Estre", "Hyper", 4) };
            for (int i = 0; i < cars.Length; i++)
            {
                int o = LMUFieldSource.oVeh + i * LMUFieldSource.VehSize;
                I(b, o + LMUFieldSource.vId, 20 + i); S(b, o + LMUFieldSource.vName, cars[i].Item1); S(b, o + LMUFieldSource.vClass, cars[i].Item2);
                BitConverter.GetBytes((short)8).CopyTo(b, o + LMUFieldSource.vLaps); D(b, o + LMUFieldSource.vDist, 1000 + i * 200);
                b[o + LMUFieldSource.vPlayer] = (byte)(cars[i].Item1 == "Rob" ? 1 : 0); b[o + LMUFieldSource.vPlace] = (byte)cars[i].Item3;
                b[o + LMUFieldSource.vCount] = 2; D(b, o + LMUFieldSource.vVel + 16, 50);
            }
            return b;
        }

        [Test]
        public void Lmu_multiclass_ranks_each_car_within_its_own_class()
        {
            var f = new FieldFrame();
            Assert.IsTrue(LMUFieldSource.ParseBuffer(LmuMulticlass(5), f, T));
            var car = f.Cars.ToDictionary(c => c.Name);
            Assert.AreEqual(car["Lopez"].ClassId, car["Rob"].ClassId, "GT3 ist eine Klasse, auch bei anderer Schreibweise");
            Assert.AreNotEqual(car["Kubica"].ClassId, car["Rob"].ClassId);
            Assert.AreEqual(3, car["Rob"].Place); Assert.AreEqual(2, car["Rob"].PlaceClass, "Gesamt 3, aber Zweiter der GT3");
            Assert.AreEqual(1, car["Lopez"].PlaceClass); Assert.AreEqual(1, car["Kubica"].PlaceClass); Assert.AreEqual(2, car["Estre"].PlaceClass);
        }

        [Test]
        public void Lmu_race_debrief_names_the_class_winner_not_the_overall_winner()
        {
            var f = new FieldFrame();
            Assert.IsTrue(LMUFieldSource.ParseBuffer(LmuMulticlass(8), f, T));
            var view = new FieldPicture().Observe(f);
            string text = SessionDebrief.ComposeRace(view, "Rob", new List<ChronicleEntry>(), 0);
            StringAssert.Contains("Gewonnen hat Lopez", text);
            StringAssert.DoesNotContain("Kubica", text); StringAssert.DoesNotContain("Estre", text);
        }

        [Test]
        public void Ams2_multiclass_reads_the_class_name_of_each_participant()
        {
            var b = new byte[AMS2FieldSource.StructSize];
            U(b, AMS2FieldSource.oGame, 2); U(b, AMS2FieldSource.oSession, 5); U(b, AMS2FieldSource.oRace, 2);
            I(b, AMS2FieldSource.oViewed, 2); I(b, AMS2FieldSource.oNum, 3);
            var cars = new[] { Tuple.Create("Senna", "F-Reiza", 1u), Tuple.Create("Piquet", "GT3", 2u), Tuple.Create("Rob", "GT3", 3u) };
            for (int i = 0; i < cars.Length; i++)
            {
                int o = AMS2FieldSource.oParts + i * AMS2FieldSource.PartSize;
                b[o + AMS2FieldSource.pActive] = 1; S(b, o + AMS2FieldSource.pName, cars[i].Item1); U(b, o + AMS2FieldSource.pPlace, cars[i].Item3);
                S(b, AMS2FieldSource.oClassNames + i * 64, cars[i].Item2);
            }
            var f = new FieldFrame();
            Assert.IsTrue(AMS2FieldSource.ParseBuffer(b, f, T));
            Assert.AreEqual("Rob", f.Player.Name); Assert.AreEqual(3, f.Player.Place);
            Assert.AreEqual(2, f.Player.PlaceClass, "Zweiter der GT3");
            Assert.AreEqual(f.Cars[1].ClassId, f.Player.ClassId); Assert.AreNotEqual(f.Cars[0].ClassId, f.Player.ClassId);
        }

        [Test]
        public void Without_class_names_the_class_place_stays_the_overall_place()
        {
            var cars = new[] { new FieldCarFrame { Place = 2 }, new FieldCarFrame { Place = 1 } };
            FieldClasses.RankWithinClass(cars);
            Assert.AreEqual(2, cars[0].PlaceClass); Assert.AreEqual(1, cars[1].PlaceClass);
            Assert.AreEqual(-1, FieldClasses.IdOf("  ")); Assert.AreEqual(FieldClasses.IdOf("LMP2"), FieldClasses.IdOf("lmp2"));
        }

        [Test]
        public void Ac_reads_plugin_field_and_needs_the_plugin()
        {
            var g = new byte[ACFieldSource.gSize]; var s = new byte[ACFieldSource.sSize]; var p = new byte[ACFieldSource.pSize]; var c = new byte[ACFieldSource.cSize];
            I(g, ACFieldSource.gStatus, 2); I(g, ACFieldSource.gSession, 1); F(g, ACFieldSource.gTimeLeft, 600000f);
            F(s, ACFieldSource.sLength, 5793f); F(p, ACFieldSource.pAir, 26f); F(p, ACFieldSource.pRoad, 38f);
            string key = null; float max = float.NaN;
            Assert.IsFalse(ACFieldSource.Parse(g, s, p, c, "monza", "", new FieldFrame(), T, ref key, ref max), "ohne Plugin kein Feld");
            I(c, ACFieldSource.cNum, 2); I(c, ACFieldSource.cFocus, 0);
            for (int i = 0; i < 2; i++)
            {
                int o = ACFieldSource.cVeh + i * ACFieldSource.vSize;
                I(c, o + ACFieldSource.vId, i); S(c, o + ACFieldSource.vName, i == 0 ? "Rob" : "Lucas Auer"); F(c, o + ACFieldSource.vSpeed, 70f);
                I(c, o + ACFieldSource.vBest, 107238); I(c, o + ACFieldSource.vLaps, 2); I(c, o + ACFieldSource.vPlace, i + 1);
                F(c, o + ACFieldSource.vSpline, .5f + i * .01f); I(c, o + ACFieldSource.vConnected, 1);
            }
            var f = new FieldFrame();
            Assert.IsTrue(ACFieldSource.Parse(g, s, p, c, "monza", "", f, T, ref key, ref max));
            Assert.AreEqual(FieldSession.Qualify, f.Session); Assert.AreEqual(600f, f.TimeRemaining); Assert.AreEqual(600f, f.TimeDuration);
            Assert.AreEqual(26f, f.AirTempC); Assert.AreEqual("Rob", f.Player.Name);
            Assert.That(f.Cars[1].LapDistance, Is.EqualTo(5793f * .51f).Within(.1));
            Assert.That(f.Player.BestLap, Is.EqualTo(107.238f).Within(1e-3));
        }

        private const string Yaml = @"WeekendInfo:
 TrackDisplayName: Spa-Francorchamps
 TrackConfigName: Grand Prix
 TrackLength: 7.00 km
 TrackAirTemp: 19.40 C
 TrackSurfaceTemp: 27.10 C
SessionInfo:
 Sessions:
 - SessionNum: 0
   SessionLaps: unlimited
   SessionTime: 600.0000 sec
   SessionType: Practice
 - SessionNum: 1
   SessionLaps: unlimited
   SessionTime: 900.0000 sec
   SessionType: Lone Qualify
 - SessionNum: 2
   SessionLaps: unlimited
   SessionTime: 1800.0000 sec
   SessionType: Race
DriverInfo:
 DriverCarIdx: 1
 Drivers:
 - CarIdx: 0
   UserName: Pace Car
   CarIsPaceCar: 1
 - CarIdx: 1
   UserName: Rob Driver
   CarIsPaceCar: 0
 - CarIdx: 2
   UserName: Max Mustermann
   CarIsPaceCar: 0
";

        [Test]
        public void Iracing_session_info_gives_names_length_and_whole_schedule()
        {
            var info = IRacingFieldSource.ParseInfo(Yaml);
            Assert.AreEqual("Spa-Francorchamps", info.Track); Assert.AreEqual(7000f, info.LengthM, .5f);
            Assert.AreEqual(19.4f, info.AirC, 1e-3); Assert.AreEqual(1, info.PlayerIdx);
            Assert.IsFalse(info.Names.ContainsKey(0), "Pace Car ist kein Gegner");
            Assert.AreEqual("Max Mustermann", info.Names[2]);
            Assert.AreEqual(3, info.Sessions.Count); Assert.AreEqual(FieldSession.Qualify, info.Sessions[1].Type); Assert.AreEqual(1800f, info.Sessions[2].Seconds);
        }

        private static void Car(Dictionary<string, IRacingDynamicsSource.Slot> map, byte[] b, int i, float pct, int pos)
        {
            F(b, map["CarIdxLapDistPct"].Offset + 4 * i, pct); I(b, map["CarIdxTrackSurface"].Offset + 4 * i, 3); I(b, map["CarIdxPosition"].Offset + 4 * i, pos);
        }

        [Test]
        public void Iracing_fill_derives_speed_from_track_position_and_lists_upcoming_sessions()
        {
            var info = IRacingFieldSource.ParseInfo(Yaml);
            var map = new Dictionary<string, IRacingDynamicsSource.Slot>();
            int at = 0;
            foreach (var v in new[] { Tuple.Create("SessionNum", 2, 1), Tuple.Create("SessionState", 2, 1), Tuple.Create("SessionTimeRemain", 5, 1),
                Tuple.Create("PlayerCarIdx", 2, 1), Tuple.Create("IsOnTrack", 1, 1), Tuple.Create("CarIdxLapDistPct", 4, 64), Tuple.Create("CarIdxLapCompleted", 2, 64),
                Tuple.Create("CarIdxPosition", 2, 64), Tuple.Create("CarIdxTrackSurface", 2, 64), Tuple.Create("CarIdxClass", 2, 64) })
            {
                map[v.Item1] = new IRacingDynamicsSource.Slot { Type = v.Item2, Offset = at, Count = v.Item3 };
                at += v.Item3 * (v.Item2 == 5 ? 8 : v.Item2 <= 1 ? 1 : 4);
            }
            var b = new byte[at];
            I(b, map["SessionNum"].Offset, 0); I(b, map["SessionState"].Offset, 4); D(b, map["SessionTimeRemain"].Offset, 300); I(b, map["PlayerCarIdx"].Offset, 1); b[map["IsOnTrack"].Offset] = 1;
            for (int i = 0; i < 64; i++) { F(b, map["CarIdxLapDistPct"].Offset + 4 * i, -1); I(b, map["CarIdxTrackSurface"].Offset + 4 * i, -1); }
            Car(map, b, 1, .10f, 2); Car(map, b, 2, .20f, 1);
            I(b, map["CarIdxClass"].Offset + 4 * 1, 11); I(b, map["CarIdxClass"].Offset + 4 * 2, 22);
            var lastPct = Enumerable.Repeat(float.NaN, 64).ToArray(); var lastAt = new DateTime[64]; var speed = Enumerable.Repeat(float.NaN, 64).ToArray();
            var f = new FieldFrame();
            Assert.IsTrue(IRacingFieldSource.Fill(map, b, info, f, T, lastPct, lastAt, speed));
            Assert.AreEqual(2, f.Cars.Length, "Pace Car und leere Plätze fehlen");
            Assert.AreEqual(FieldSession.Practice, f.Session); Assert.AreEqual(600f, f.TimeDuration); Assert.AreEqual(300f, f.TimeRemaining);
            Assert.AreEqual(2, f.Upcoming.Length); Assert.AreEqual(FieldSession.Qualify, f.Upcoming[0].Session); Assert.AreEqual(30, f.Upcoming[1].Minutes);
            Assert.AreEqual(30, f.RaceMinutes[0]);
            Assert.AreEqual(11, f.Player.ClassId, "Klasse aus CarIdxClass"); Assert.AreEqual(22, f.Cars.First(c => !c.IsPlayer).ClassId);
            Car(map, b, 1, .101f, 2); // 7 m in 0,1 s = 70 m/s
            Assert.IsTrue(IRacingFieldSource.Fill(map, b, info, f, T.AddMilliseconds(100), lastPct, lastAt, speed));
            Assert.That(f.Player.Speed, Is.EqualTo(70f).Within(.5));
            Assert.IsTrue(float.IsNaN(f.Player.X), "iRacing meldet keine Weltposition");
        }

        [Test]
        public void Iracing_race_finish_is_detected_from_laps_after_the_checkered_flag()
        {
            // 0.50 (Suzuka 06.12.): iRacing meldet keinen Zielstatus je Wagen – die Rennbilanz kam deshalb nie.
            var info = IRacingFieldSource.ParseInfo(Yaml);
            var map = new Dictionary<string, IRacingDynamicsSource.Slot>();
            int at = 0;
            foreach (var v in new[] { Tuple.Create("SessionNum", 2, 1), Tuple.Create("SessionState", 2, 1), Tuple.Create("SessionTimeRemain", 5, 1),
                Tuple.Create("PlayerCarIdx", 2, 1), Tuple.Create("IsOnTrack", 1, 1), Tuple.Create("CarIdxLapDistPct", 4, 64), Tuple.Create("CarIdxLapCompleted", 2, 64),
                Tuple.Create("CarIdxPosition", 2, 64), Tuple.Create("CarIdxTrackSurface", 2, 64), Tuple.Create("CarIdxClass", 2, 64) })
            {
                map[v.Item1] = new IRacingDynamicsSource.Slot { Type = v.Item2, Offset = at, Count = v.Item3 };
                at += v.Item3 * (v.Item2 == 5 ? 8 : v.Item2 <= 1 ? 1 : 4);
            }
            var b = new byte[at];
            I(b, map["SessionNum"].Offset, 2); I(b, map["SessionState"].Offset, 4); D(b, map["SessionTimeRemain"].Offset, 10); I(b, map["PlayerCarIdx"].Offset, 1); b[map["IsOnTrack"].Offset] = 1;
            for (int i = 0; i < 64; i++) { F(b, map["CarIdxLapDistPct"].Offset + 4 * i, -1); I(b, map["CarIdxTrackSurface"].Offset + 4 * i, -1); }
            Car(map, b, 1, .90f, 2); Car(map, b, 2, .02f, 1);
            I(b, map["CarIdxLapCompleted"].Offset + 4 * 1, 7); I(b, map["CarIdxLapCompleted"].Offset + 4 * 2, 8);
            var lastPct = Enumerable.Repeat(float.NaN, 64).ToArray(); var lastAt = new DateTime[64]; var speed = Enumerable.Repeat(float.NaN, 64).ToArray();
            var finish = IRacingFieldSource.NewFinish();
            var f = new FieldFrame();
            Assert.IsTrue(IRacingFieldSource.Fill(map, b, info, f, T, lastPct, lastAt, speed, finish));
            Assert.IsTrue(f.Cars.All(c => c.FinishStatus == 0), "vor der Flagge ist niemand im Ziel");
            I(b, map["SessionState"].Offset, 5); // Max fährt als Führender über die Linie: Zielflagge
            Assert.IsTrue(IRacingFieldSource.Fill(map, b, info, f, T.AddSeconds(1), lastPct, lastAt, speed, finish));
            Assert.AreEqual(1, f.Cars.First(c => !c.IsPlayer).FinishStatus, "der Führende ist im Ziel");
            Assert.AreEqual(0, f.Player.FinishStatus, "Rob fährt noch seine letzte Runde");
            Car(map, b, 1, .01f, 2); I(b, map["CarIdxLapCompleted"].Offset + 4 * 1, 8);
            Assert.IsTrue(IRacingFieldSource.Fill(map, b, info, f, T.AddSeconds(15), lastPct, lastAt, speed, finish));
            Assert.AreEqual(1, f.Player.FinishStatus, "eine Runde nach der Flagge ist Rob im Ziel");
        }

        [Test]
        public void Iracing_lagging_leader_lap_counter_does_not_finish_rob_early()
        {
            // 0.52 (Le Mans Bugatti 09.12.): Flagge fiel, der Zähler des Führenden stand noch auf Robs Runde – die Rennbilanz kam
            // 40 s vor Robs Zieldurchfahrt.
            var info = IRacingFieldSource.ParseInfo(Yaml);
            var map = new Dictionary<string, IRacingDynamicsSource.Slot>();
            int at = 0;
            foreach (var v in new[] { Tuple.Create("SessionNum", 2, 1), Tuple.Create("SessionState", 2, 1), Tuple.Create("SessionTimeRemain", 5, 1),
                Tuple.Create("PlayerCarIdx", 2, 1), Tuple.Create("IsOnTrack", 1, 1), Tuple.Create("CarIdxLapDistPct", 4, 64), Tuple.Create("CarIdxLapCompleted", 2, 64),
                Tuple.Create("CarIdxPosition", 2, 64), Tuple.Create("CarIdxTrackSurface", 2, 64), Tuple.Create("CarIdxClass", 2, 64) })
            {
                map[v.Item1] = new IRacingDynamicsSource.Slot { Type = v.Item2, Offset = at, Count = v.Item3 };
                at += v.Item3 * (v.Item2 == 5 ? 8 : v.Item2 <= 1 ? 1 : 4);
            }
            var b = new byte[at];
            I(b, map["SessionNum"].Offset, 2); I(b, map["SessionState"].Offset, 5); D(b, map["SessionTimeRemain"].Offset, 0); I(b, map["PlayerCarIdx"].Offset, 1); b[map["IsOnTrack"].Offset] = 1;
            for (int i = 0; i < 64; i++) { F(b, map["CarIdxLapDistPct"].Offset + 4 * i, -1); I(b, map["CarIdxTrackSurface"].Offset + 4 * i, -1); }
            Car(map, b, 1, .55f, 11); Car(map, b, 2, .995f, 1); // Führender kurz vor/auf der Linie, Zähler noch alt
            I(b, map["CarIdxLapCompleted"].Offset + 4 * 1, 13); I(b, map["CarIdxLapCompleted"].Offset + 4 * 2, 13);
            var lastPct = Enumerable.Repeat(float.NaN, 64).ToArray(); var lastAt = new DateTime[64]; var speed = Enumerable.Repeat(float.NaN, 64).ToArray();
            var finish = IRacingFieldSource.NewFinish();
            var f = new FieldFrame();
            Assert.IsTrue(IRacingFieldSource.Fill(map, b, info, f, T, lastPct, lastAt, speed, finish));
            Assert.AreEqual(0, f.Player.FinishStatus, "gleiche Rundenzahl wie der Führende heißt nicht im Ziel");
            Car(map, b, 2, .01f, 1); I(b, map["CarIdxLapCompleted"].Offset + 4 * 2, 14);
            Assert.IsTrue(IRacingFieldSource.Fill(map, b, info, f, T.AddSeconds(1), lastPct, lastAt, speed, finish));
            Assert.AreEqual(1, f.Cars.First(c => !c.IsPlayer).FinishStatus, "der Führende ist nach seinem Zählerwechsel im Ziel");
            Assert.AreEqual(0, f.Player.FinishStatus, "Rob fährt noch");
            Car(map, b, 1, .01f, 11); I(b, map["CarIdxLapCompleted"].Offset + 4 * 1, 14);
            Assert.IsTrue(IRacingFieldSource.Fill(map, b, info, f, T.AddSeconds(42), lastPct, lastAt, speed, finish));
            Assert.AreEqual(1, f.Player.FinishStatus, "erst Robs eigene Zieldurchfahrt zählt");
        }

        [Test]
        public void Menu_briefing_with_temperatures_and_whole_schedule()
        {
            var cars = new List<FieldCarView> { new FieldCarView { Name = "Rob", Place = 1, IsPlayer = true } };
            var v = new FieldView { Utc = T, Sim = "iRacing", Track = "Spa-Francorchamps", Session = FieldSession.Practice, Phase = FieldPhase.Green, InMenus = true,
                TimedSession = true, TimeDuration = 600, NumCars = 29, AirTempC = 19.4f, TrackTempC = 36.2f, RaceMinutes = new[] { 30, -1, -1 }, RaceLaps = new[] { -1, -1, -1 },
                Upcoming = new[] { new FieldUpcoming { Session = FieldSession.Qualify, Minutes = 10 }, new FieldUpcoming { Session = FieldSession.Race, Minutes = 20 } },
                Cars = cars, Player = cars[0] };
            string text = MenuBriefing.Compose(v, "Rob", "Ben", 0);
            StringAssert.Contains("Luft 19 Grad, Strecke 36 Grad.", text);
            StringAssert.Contains("29 Fahrer im Feld.", text);
            StringAssert.Contains("Vor uns liegen 10 Minuten Training.", text);
            StringAssert.Contains("Danach Qualifying über 10 Minuten und das Rennen über 20 Minuten.", text);
        }
    }
}
