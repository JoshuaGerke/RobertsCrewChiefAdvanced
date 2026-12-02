using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.ACE.aceData;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.AiTeam.Probe;
using CrewChiefV4.AMS2;
using CrewChiefV4.RaceRoom.RaceRoomData;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.45 Paket 1 (Rob 02.12.): Die fünf Feldleser einzeln, je ein positiver Fall und ein gezielter Grenzfall.
    /// Alle Bilder sind synthetisch gebaut (gekennzeichnet), Layouts aus Crew Chiefs Strukturen des getaggten Stands.
    /// Grundsatz: Doppelte Lesevorgänge sind kein neuer Beleg; derselbe Ort in neuen Sim-Bildern ist der Beleg für einen stehenden Wagen.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class Rrca045ReaderTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 2, 19, 30, 0, DateTimeKind.Utc);
        private const float L = 4000;

        private static void I(byte[] b, int o, int v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void U(byte[] b, int o, uint v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void F(byte[] b, int o, float v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void D(byte[] b, int o, double v) => BitConverter.GetBytes(v).CopyTo(b, o);
        private static void S(byte[] b, int o, string s) => System.Text.Encoding.UTF8.GetBytes(s).CopyTo(b, o);

        // ---------- Gemeinsam: Lagebild mit Quelltakt ----------

        private static FieldFrame Frame(DateTime utc, double simTime, float hazardSpeed, float hazardDist = 2000)
        {
            var f = new FieldFrame { Utc = utc, Sim = "Test", Track = "Ring", Layout = "GP", TrackLength = L, Session = FieldSession.Race,
                Phase = FieldPhase.Green, RawSession = 2, LayoutVerified = true, SimTime = simTime, NumCars = 2 };
            f.Cars = new[] {
                new FieldCarFrame { Slot = 1, Name = "Rob", IsPlayer = true, LapDistance = 1000, Speed = 50, X = 0, Z = 1000, Place = 3 },
                new FieldCarFrame { Slot = 2, Name = "Stehend", LapDistance = hazardDist, Speed = hazardSpeed, X = 0, Z = hazardDist, Place = 4 }
            };
            f.PlayerIndex = 0;
            return f;
        }

        [Test]
        public void Frozen_source_clock_does_not_confirm_a_stopped_car()
        {
            var p = new FieldPicture(); var t = T; double sim = 100;
            FieldView v = null;
            // Drei neue Sim-Bilder in 0,1 s, dann friert der Quelltakt ein (die Sim schreibt nicht mehr) – 1,4 s lang.
            for (int i = 0; i < 3; i++) { v = p.Observe(Frame(t, sim, 1f)); t = t.AddMilliseconds(50); sim += .05; }
            sim -= .05;
            for (int i = 0; i < 28; i++) { v = p.Observe(Frame(t, sim, 1f)); t = t.AddMilliseconds(50); }
            Assert.AreNotEqual(CarMotion.Stopped, v.Cars.Single(c => c.Name == "Stehend").Motion,
                "0,1 s Sim-Zeit plus eingefrorene Kopien sind kein Stillstand über eine Sekunde");
        }

        [Test]
        public void Same_place_in_new_source_frames_confirms_a_stopped_car()
        {
            var p = new FieldPicture(); var t = T; double sim = 100;
            FieldView v = null;
            for (int i = 0; i < 26; i++) { v = p.Observe(Frame(t, sim, 1f)); t = t.AddMilliseconds(50); sim += .05; }
            Assert.AreEqual(CarMotion.Stopped, v.Cars.Single(c => c.Name == "Stehend").Motion, "1,25 s neue Sim-Bilder am selben Ort");
        }

        // ---------- AMS2 ----------

        private static byte[] Ams2(uint seq, params (string name, string cls, float dist, float speed)[] cars)
        {
            var b = new byte[AMS2FieldSource.StructSize];
            U(b, AMS2FieldSource.oSeq, seq);
            U(b, AMS2FieldSource.oGame, (uint)eGameState.GAME_INGAME_PLAYING);
            U(b, AMS2FieldSource.oSession, (uint)eSessionState.SESSION_RACE);
            U(b, AMS2FieldSource.oRace, (uint)eRaceState.RACESTATE_RACING);
            F(b, AMS2FieldSource.oLength, L); S(b, AMS2FieldSource.oTrack, "Imola"); U(b, AMS2FieldSource.oLapsInEvent, 20);
            I(b, AMS2FieldSource.oNum, cars.Length); I(b, AMS2FieldSource.oViewed, 0);
            for (int i = 0; i < cars.Length; i++)
            {
                int o = AMS2FieldSource.oParts + i * AMS2FieldSource.PartSize;
                b[o + AMS2FieldSource.pActive] = 1;
                S(b, o + AMS2FieldSource.pName, cars[i].name);
                S(b, AMS2FieldSource.oClassNames + i * 64, cars[i].cls);
                F(b, o + AMS2FieldSource.pPos, 0); F(b, o + AMS2FieldSource.pPos + 8, cars[i].dist);
                F(b, o + AMS2FieldSource.pDist, cars[i].dist);
                U(b, o + AMS2FieldSource.pPlace, (uint)(i + 1)); U(b, o + AMS2FieldSource.pLaps, 3);
                F(b, AMS2FieldSource.oSpeeds + 4 * i, cars[i].speed);
            }
            return b;
        }

        [Test]
        public void Ams2_rereading_the_same_written_frame_is_no_new_evidence()
        {
            var p = new FieldPicture(); var f = new FieldFrame(); var t = T;
            var same = Ams2(40, ("Rob", "GT3", 1000, 50), ("Liegen", "GT3", 2000, 1f));
            FieldView v = null;
            for (int i = 0; i < 30; i++)
            {
                Assert.IsTrue(AMS2FieldSource.ParseBuffer(same, f, t));
                v = p.Observe(f); t = t.AddMilliseconds(50);
            }
            Assert.AreNotEqual(CarMotion.Stopped, v.Cars.Single(c => c.Name == "Liegen").Motion,
                "dieselbe Sequenznummer 1,5 s lang gelesen: kein neues Sim-Bild, kein Stillstand");
        }

        [Test]
        public void Ams2_new_frames_at_the_same_place_confirm_a_stopped_car()
        {
            var p = new FieldPicture(); var f = new FieldFrame(); var t = T;
            FieldView v = null;
            for (int i = 0; i < 26; i++)
            {
                Assert.IsTrue(AMS2FieldSource.ParseBuffer(Ams2((uint)(40 + 2 * i), ("Rob", "GT3", 1000 + i * 2.5f, 50), ("Liegen", "GT3", 2000, 1f)), f, t));
                v = p.Observe(f); t = t.AddMilliseconds(50);
            }
            Assert.AreEqual(CarMotion.Stopped, v.Cars.Single(c => c.Name == "Liegen").Motion);
        }

        [Test]
        public void Ams2_reordered_participants_keep_name_class_and_place_on_their_car()
        {
            var f = new FieldFrame();
            Assert.IsTrue(AMS2FieldSource.ParseBuffer(Ams2(2, ("Rob", "GT3", 1000, 50), ("Anna", "GT4", 1500, 40), ("Bert", "GT3", 900, 55)), f, T));
            int gt3 = FieldClasses.IdOf("GT3"), gt4 = FieldClasses.IdOf("GT4");
            Assert.AreEqual(gt4, f.Cars.Single(c => c.Name == "Anna").ClassId);
            // Online verlässt Anna den Server, Bert rückt auf Index 1.
            Assert.IsTrue(AMS2FieldSource.ParseBuffer(Ams2(4, ("Rob", "GT3", 1002, 50), ("Bert", "GT3", 903, 55)), f, T.AddMilliseconds(50)));
            Assert.AreEqual(2, f.Cars.Length);
            var bert = f.Cars.Single(c => c.Name == "Bert");
            Assert.AreEqual(gt3, bert.ClassId); Assert.AreEqual(903, bert.LapDistance, .01); Assert.AreEqual(55, bert.Speed, .01);
            Assert.IsFalse(f.Cars.Any(c => c.Name == "Anna"));
        }

        // ---------- RaceRoom ----------

        private static readonly Type R3ERoot = typeof(RaceRoomShared);
        private static void RI(byte[] b, string path, int v) => I(b, PackedLayout.Offset(R3ERoot, path), v);
        private static void RF(byte[] b, string path, float v) => F(b, PackedLayout.Offset(R3ERoot, path), v);
        private static void RD(byte[] b, string path, double v) => D(b, PackedLayout.Offset(R3ERoot, path), v);
        private static void RS(byte[] b, string path, string s) => S(b, PackedLayout.Offset(R3ERoot, path), s);

        private static byte[] R3E(int driverSize, double simTime, float hazardSpeed)
        {
            var b = new byte[R3EFieldSource.Size];
            RI(b, "VersionMajor", 3); RI(b, "AllDriversOffset", R3EFieldSource.NumCarsOffset); RI(b, "DriverDataSize", driverSize);
            RD(b, "Player.GameSimulationTime", simTime);
            RS(b, "TrackName", "Laguna Seca"); RF(b, "LayoutLength", L); RI(b, "SessionType", 2); RI(b, "SessionPhase", 5);
            RI(b, "NumCars", 2); RI(b, "VehicleInfo.SlotId", 7);
            RS(b, "DriverData[0].DriverInfo.Name", "Rob"); RI(b, "DriverData[0].DriverInfo.SlotId", 7); RI(b, "DriverData[0].Place", 5);
            RF(b, "DriverData[0].LapDistance", 1000); RF(b, "DriverData[0].CarSpeed", 50);
            RS(b, "DriverData[1].DriverInfo.Name", "Kevin Steiner"); RI(b, "DriverData[1].DriverInfo.SlotId", 3); RI(b, "DriverData[1].Place", 4);
            RI(b, "DriverData[1].PlaceClass", 4); RF(b, "DriverData[1].LapDistance", 2000); RF(b, "DriverData[1].CarSpeed", hazardSpeed);
            RF(b, "DriverData[1].Position.Z", 2000);
            return b;
        }

        [Test]
        public void RaceRoom_known_layout_gives_names_places_and_a_stopped_car()
        {
            var p = new FieldPicture(); var f = new FieldFrame(); var t = T; FieldView v = null;
            for (int i = 0; i < 26; i++)
            {
                var b = R3E(R3EFieldSource.DriverSize, 300 + i * .05, 0f);
                Assert.IsTrue(R3EFieldSource.Parse(b, b.Length, f, t));
                v = p.Observe(f); t = t.AddMilliseconds(50);
            }
            Assert.IsTrue(v.LayoutVerified);
            var k = v.Cars.Single(c => c.Name == "Kevin Steiner");
            Assert.AreEqual(4, k.Place); Assert.AreEqual(CarMotion.Stopped, k.Motion);
        }

        [Test]
        public void RaceRoom_contradicting_header_gives_no_name_rank_or_incident()
        {
            var p = new FieldPicture(); var f = new FieldFrame(); var t = T; FieldView v = null;
            for (int i = 0; i < 26; i++)
            {
                var b = R3E(R3EFieldSource.DriverSize + 8, 300 + i * .05, 0f);
                Assert.IsTrue(R3EFieldSource.Parse(b, b.Length, f, t));
                v = p.Observe(f); t = t.AddMilliseconds(50);
            }
            Assert.IsFalse(v.LayoutVerified);
            Assert.IsFalse(v.Cars.Any(c => !c.IsPlayer && !string.IsNullOrEmpty(c.Name)), "kein Gegnername aus einem ungeprüften Block");
            Assert.IsFalse(v.Cars.Any(c => !c.IsPlayer && c.Place > 0), "kein Rang aus einem ungeprüften Block");
            Assert.IsFalse(v.Cars.Any(c => c.Motion == CarMotion.Stopped || c.Motion == CarMotion.Spun || c.Motion == CarMotion.Slow),
                "kein Unfall aus einem ungeprüften Block");
        }

        [Test]
        public void RaceRoom_identical_simulation_clock_over_seconds_confirms_nothing_new()
        {
            var p = new FieldPicture(); var f = new FieldFrame(); var t = T; FieldView v = null;
            for (int i = 0; i < 30; i++)
            {
                var b = R3E(R3EFieldSource.DriverSize, i < 3 ? 300 + i * .05 : 300.10, 0f);
                Assert.IsTrue(R3EFieldSource.Parse(b, b.Length, f, t));
                v = p.Observe(f); t = t.AddMilliseconds(50);
            }
            Assert.AreNotEqual(CarMotion.Stopped, v.Cars.Single(c => c.Name == "Kevin Steiner").Motion);
        }

        // ---------- AC EVO ----------

        private static SPageFileGraphicEvo Evo(int packet, ACEVO_STATUS status, float npos, params aceVec3[] positions)
        {
            var g = new SPageFileGraphicEvo
            {
                packetId = packet, status = status, playerCarIdA = 11, playerCarIdB = 1, npos = npos, totalLapCount = 3,
                currentPos = 4, displaySpeedMs = 50, isValidLap = true, totalDrivers = (uint)positions.Length,
                carIds = new carId[64], carCoordinates = new aceVec3[60], driverName = "Rob", driverSurname = ""
            };
            for (int i = 0; i < positions.Length; i++) { g.carIds[i] = new carId { carIdA = (ulong)(11 + i), carIdB = 1 }; g.carCoordinates[i] = positions[i]; }
            return g;
        }

        private static ACEFieldSource.State EvoState(out Func<float, aceVec3> at)
        {
            var state = new ACEFieldSource.State { SplineProjector = null };
            float r = (float)(L / (2 * Math.PI));
            state.Path.Prepare("Ring|GP", L);
            for (float d = 0; d < L; d += 2) { double a = d / L * 2 * Math.PI; state.Path.Learn((float)(r * Math.Cos(a)), 0, (float)(r * Math.Sin(a)), d); }
            at = d => { double a = d / L * 2 * Math.PI; return new aceVec3((float)(r * Math.Cos(a)), 0, (float)(r * Math.Sin(a))); };
            return state;
        }

        private static readonly SPageFileStaticEvo EvoStatic = new SPageFileStaticEvo { track = "Ring", trackConfiguration = "GP", trackLengthM = L,
            session = ACEVO_SESSION_TYPE.AC_RACE, isTimedRace = false };

        [Test]
        public void AcEvo_car_that_stops_abruptly_is_a_stopped_hazard_without_a_name()
        {
            var state = EvoState(out var at); var f = new FieldFrame(); var p = new FieldPicture(); var t = T; FieldView v = null;
            int packet = 1; float rob = 1000, other = 1200;
            // Gegner fährt 30 m/s und schlägt dann ein: ab Bild 6 dieselbe Position in jedem neuen Paket.
            for (int i = 0; i < 40; i++)
            {
                rob += 2.5f; if (i < 6) other += 1.5f;
                Assert.IsTrue(ACEFieldSource.Fill(Evo(packet++, ACEVO_STATUS.AC_LIVE, rob / L, at(rob), at(other)), EvoStatic, f, t, state));
                v = p.Observe(f); t = t.AddMilliseconds(50);
            }
            var car = v.Cars.Single(c => !c.IsPlayer);
            Assert.IsNull(car.Name, "EVO liefert keinen Gegnernamen, wir erfinden keinen");
            Assert.AreEqual(-1, car.ClassId, "keine abgeleitete Klasse");
            Assert.AreEqual(0, car.LapDelta, "keine Überrundungsbehauptung");
            Assert.AreEqual(CarMotion.Stopped, car.Motion, "stabile ID, bestätigte Position in neuen Paketen: warnbar");
        }

        [Test]
        public void AcEvo_after_menu_only_fresh_live_data_count()
        {
            var state = EvoState(out var at); var f = new FieldFrame(); var t = T;
            Assert.IsTrue(ACEFieldSource.Fill(Evo(1, ACEVO_STATUS.AC_LIVE, .25f, at(1000), at(1200)), EvoStatic, f, t, state));
            Assert.IsTrue(ACEFieldSource.Fill(Evo(2, ACEVO_STATUS.AC_LIVE, .25f, at(1002.5f), at(1203f)), EvoStatic, f, t.AddMilliseconds(100), state));
            Assert.AreEqual(30, f.Cars.Single(c => !c.IsPlayer).Speed, 2);
            // Menü, 20 s später wieder live, Gegner steht woanders: kein altes Tempo weiterreichen.
            Assert.IsTrue(ACEFieldSource.Fill(Evo(50, ACEVO_STATUS.AC_LIVE, .30f, at(1200), at(1600)), EvoStatic, f, t.AddSeconds(20), state));
            Assert.IsNaN(f.Cars.Single(c => !c.IsPlayer).Speed, "nach der Pause gibt es noch kein frisches Tempo");
        }

        // ---------- iRacing ----------

        private const string IrYaml = @"WeekendInfo:
 TrackDisplayName: Watkins Glen
 TrackLength: 4.00 km
 SessionID: 777
 SubSessionID: {0}
SessionInfo:
 Sessions:
 - SessionNum: 0
   SessionLaps: unlimited
   SessionTime: 1800.0000 sec
   SessionType: Race
DriverInfo:
 DriverCarIdx: 1
 Drivers:
 - CarIdx: 1
   UserName: Rob Driver
   CarIsPaceCar: 0
 - CarIdx: 2
   UserName: Max Mustermann
   CarIsPaceCar: 0
";

        private static Dictionary<string, CrewChiefV4.AiTeam.IRacingDynamicsSource.Slot> IrMap(out byte[] b)
        {
            var map = new Dictionary<string, CrewChiefV4.AiTeam.IRacingDynamicsSource.Slot>();
            int o = 0;
            foreach (var v in new[] { Tuple.Create("SessionNum", 2, 1), Tuple.Create("SessionState", 2, 1), Tuple.Create("SessionTime", 5, 1),
                Tuple.Create("PlayerCarIdx", 2, 1), Tuple.Create("IsOnTrack", 1, 1), Tuple.Create("CarIdxLapDistPct", 4, 64), Tuple.Create("CarIdxLapCompleted", 2, 64),
                Tuple.Create("CarIdxPosition", 2, 64), Tuple.Create("CarIdxTrackSurface", 2, 64), Tuple.Create("CarIdxLastLapTime", 4, 64) })
            {
                map[v.Item1] = new CrewChiefV4.AiTeam.IRacingDynamicsSource.Slot { Type = v.Item2, Offset = o, Count = v.Item3 };
                o += v.Item3 * (v.Item2 == 5 ? 8 : v.Item2 <= 1 ? 1 : 4);
            }
            b = new byte[o];
            I(b, map["SessionState"].Offset, 4); I(b, map["PlayerCarIdx"].Offset, 1); b[map["IsOnTrack"].Offset] = 1;
            for (int i = 0; i < 64; i++) { F(b, map["CarIdxLapDistPct"].Offset + 4 * i, -1); I(b, map["CarIdxTrackSurface"].Offset + 4 * i, -1); }
            foreach (int i in new[] { 1, 2 }) { I(b, map["CarIdxTrackSurface"].Offset + 4 * i, 3); I(b, map["CarIdxPosition"].Offset + 4 * i, i); }
            return map;
        }

        [Test]
        public void Iracing_new_session_with_the_same_slot_does_not_inherit_its_history()
        {
            var map = IrMap(out var b);
            var lastPct = Enumerable.Repeat(float.NaN, 64).ToArray(); var lastAt = new DateTime[64]; var speed = Enumerable.Repeat(float.NaN, 64).ToArray();
            var p = new FieldPicture(); var f = new FieldFrame();
            var first = IRacingFieldSource.ParseInfo(string.Format(IrYaml, 1001));
            // Erste Session: Max fährt eine Runde in 101,5 s.
            F(b, map["CarIdxLapDistPct"].Offset + 4 * 2, .99f); I(b, map["CarIdxLapCompleted"].Offset + 4 * 2, 4);
            IRacingFieldSource.Fill(map, b, first, f, T, lastPct, lastAt, speed); p.Observe(f);
            F(b, map["CarIdxLapDistPct"].Offset + 4 * 2, .01f); I(b, map["CarIdxLapCompleted"].Offset + 4 * 2, 5); F(b, map["CarIdxLastLapTime"].Offset + 4 * 2, 101.5f);
            IRacingFieldSource.Fill(map, b, first, f, T.AddSeconds(1), lastPct, lastAt, speed);
            var v = p.Observe(f);
            Assert.AreEqual(101.5f, v.Cars.Single(c => c.Name == "Max Mustermann").FastestAnyLap, .01, "Gegenprobe: Runde in Session 1 gemessen");
            // Neues Event (andere SubSessionID), gleicher Slot, gleicher Name, wieder SessionNum 0.
            var second = IRacingFieldSource.ParseInfo(string.Format(IrYaml, 1002));
            F(b, map["CarIdxLapDistPct"].Offset + 4 * 2, .30f); I(b, map["CarIdxLapCompleted"].Offset + 4 * 2, 0); F(b, map["CarIdxLastLapTime"].Offset + 4 * 2, -1);
            IRacingFieldSource.Fill(map, b, second, f, T.AddMinutes(30), lastPct, lastAt, speed);
            v = p.Observe(f);
            Assert.IsNaN(v.Cars.Single(c => c.Name == "Max Mustermann").FastestAnyLap, "neue Session erbt keine Runde aus der alten");
        }

        [Test]
        public void Iracing_speed_uses_the_simulation_clock_not_the_read_time()
        {
            var map = IrMap(out var b);
            var info = IRacingFieldSource.ParseInfo(string.Format(IrYaml, 1001));
            var lastPct = Enumerable.Repeat(float.NaN, 64).ToArray(); var lastAt = new DateTime[64]; var speed = Enumerable.Repeat(float.NaN, 64).ToArray();
            var f = new FieldFrame();
            F(b, map["CarIdxLapDistPct"].Offset + 4 * 2, .100f); D(b, map["SessionTime"].Offset, 500.000);
            IRacingFieldSource.Fill(map, b, info, f, T, lastPct, lastAt, speed);
            // Gelesen 100 ms später, die Sim hat aber nur 50 ms weitergerechnet: 3,5 m in 0,05 s = 70 m/s.
            F(b, map["CarIdxLapDistPct"].Offset + 4 * 2, .100875f); D(b, map["SessionTime"].Offset, 500.050);
            IRacingFieldSource.Fill(map, b, info, f, T.AddMilliseconds(100), lastPct, lastAt, speed);
            Assert.AreEqual(70f, f.Cars.Single(c => c.Name == "Max Mustermann").Speed, 1f);
            Assert.AreEqual(500.050, f.SimTime, 1e-6, "Quelltakt im Bild");
        }

        private const string IrYamlTwoClasses = @"WeekendInfo:
 TrackDisplayName: Watkins Glen
 TrackLength: 4.00 km
 NumCarClasses: 2
 SessionID: 777
 SubSessionID: 1001
SessionInfo:
 Sessions:
 - SessionNum: 0
   SessionLaps: unlimited
   SessionTime: 1800.0000 sec
   SessionType: Race
DriverInfo:
 DriverCarIdx: 1
 Drivers:
 - CarIdx: 1
   UserName: Rob Driver
   CarClassID: 11
   CarIsPaceCar: 0
 - CarIdx: 2
   UserName: Max Mustermann
   CarClassID: 22
   CarIsPaceCar: 0
 - CarIdx: 3
   UserName: Tom Beispiel
   CarClassID: 11
   CarIsPaceCar: 0
 - CarIdx: 4
   UserName: Ohne Klasse
   CarIsPaceCar: 0
";

        /// <summary>Synthetisch: zwei Klassen, Max (Klasse 22) gesamt vorn, Rob P2 gesamt = P1 seiner Klasse, Tom P3 = P2 der Klasse.</summary>
        private static FieldFrame IrTwoClasses(Dictionary<string, CrewChiefV4.AiTeam.IRacingDynamicsSource.Slot> map, byte[] b)
        {
            foreach (int i in new[] { 3, 4 }) { I(b, map["CarIdxTrackSurface"].Offset + 4 * i, 3); }
            I(b, map["CarIdxPosition"].Offset + 4 * 1, 2); I(b, map["CarIdxPosition"].Offset + 4 * 2, 1);
            I(b, map["CarIdxPosition"].Offset + 4 * 3, 3); I(b, map["CarIdxPosition"].Offset + 4 * 4, 4);
            var info = IRacingFieldSource.ParseInfo(IrYamlTwoClasses);
            var f = new FieldFrame();
            IRacingFieldSource.Fill(map, b, info, f, T, Enumerable.Repeat(float.NaN, 64).ToArray(), new DateTime[64], Enumerable.Repeat(float.NaN, 64).ToArray());
            return f;
        }

        [Test]
        public void Iracing_two_classes_without_the_class_arrays_take_the_class_from_the_session_info()
        {
            // Telemetrie ohne CarIdxClass und CarIdxClassPosition (optionale Variablen fehlen).
            var map = IrMap(out var b);
            var f = IrTwoClasses(map, b);
            var rob = f.Cars.Single(c => c.IsPlayer); var tom = f.Cars.Single(c => c.Name == "Tom Beispiel"); var max = f.Cars.Single(c => c.Name == "Max Mustermann");
            Assert.AreEqual(11, rob.ClassId, "Klasse aus der Fahrerliste");
            Assert.AreEqual(1, rob.PlaceClass, "Rob führt seine Klasse, auch wenn Max gesamt vorn ist");
            Assert.AreEqual(2, tom.PlaceClass);
            Assert.AreEqual(1, max.PlaceClass);
            var unknown = f.Cars.Single(c => c.Name == "Ohne Klasse");
            Assert.AreEqual(-1, unknown.ClassId, "keine Zuordnung: Klasse bleibt unbekannt");
            Assert.AreEqual(0, unknown.PlaceClass, "unbekannte Klasse im Mehrklassenfeld: kein Klassenplatz behauptet");
        }

        [Test]
        public void Iracing_class_position_from_the_sim_still_wins_when_present()
        {
            // Gegenprobe: liefert iRacing Klasse und Klassenplatz, gelten diese Werte.
            var map = IrMap(out var b);
            int o = b.Length;
            map["CarIdxClass"] = new CrewChiefV4.AiTeam.IRacingDynamicsSource.Slot { Type = 2, Offset = o, Count = 64 };
            map["CarIdxClassPosition"] = new CrewChiefV4.AiTeam.IRacingDynamicsSource.Slot { Type = 2, Offset = o + 256, Count = 64 };
            Array.Resize(ref b, o + 512);
            for (int i = 0; i < 64; i++) I(b, o + 4 * i, -1);
            I(b, o + 4 * 1, 11); I(b, o + 4 * 2, 22); I(b, o + 4 * 3, 11); I(b, o + 4 * 4, 33);
            I(b, o + 256 + 4 * 1, 1); I(b, o + 256 + 4 * 2, 1); I(b, o + 256 + 4 * 3, 2); I(b, o + 256 + 4 * 4, 1);
            var f = IrTwoClasses(map, b);
            Assert.AreEqual(1, f.Cars.Single(c => c.IsPlayer).PlaceClass);
            Assert.AreEqual(2, f.Cars.Single(c => c.Name == "Tom Beispiel").PlaceClass);
            Assert.AreEqual(33, f.Cars.Single(c => c.Name == "Ohne Klasse").ClassId);
            Assert.AreEqual(1, f.Cars.Single(c => c.Name == "Ohne Klasse").PlaceClass);
        }

        // ---------- LMU ----------

        [Test]
        public void Lmu_faster_position_updates_move_cars_but_never_change_place_or_cross_the_line()
        {
            var f = new FieldFrame { TrackLength = L, Cars = new[] {
                new FieldCarFrame { Slot = 5, Name = "Rob", IsPlayer = true, LapDistance = 3990, Speed = 60, Place = 7, CompletedLaps = 3 },
                new FieldCarFrame { Slot = 9, Name = "Hypercar", LapDistance = 3950, Speed = 80, Place = 2, CompletedLaps = 4 } } };
            var baseDist = new Dictionary<int, float> { [5] = 3990, [9] = 3950 };
            var native = new LMUNativeField { Utc = T, Sequence = 1, Cars = new[] {
                new LMUNativeField.Car { Id = 5, Et = 100.2, Speed = 60, X = 1, Z = 1 },
                new LMUNativeField.Car { Id = 9, Et = 100.2, Speed = 80, X = 2, Z = 2 } } };
            Assert.AreEqual(2, LMUNativeField.Apply(f, native, 100.0, baseDist));
            var rob = f.Cars[0]; var hyper = f.Cars[1];
            Assert.IsTrue(hyper.Extrapolated, "zwischen Wertungsbildern fortgeschrieben = Schätzung");
            Assert.AreEqual(3966, hyper.LapDistance, .5, "räumliche Annäherung darf sichtbar werden");
            Assert.Less(rob.LapDistance, L, "nicht über die Ziellinie fortschreiben");
            Assert.AreEqual(7, rob.Place); Assert.AreEqual(2, hyper.Place); Assert.AreEqual(3, rob.CompletedLaps);
            // Zu alte Telemetrie (über 0,6 s nach der Wertung) wird nicht verwendet.
            var stale = new LMUNativeField { Utc = T, Sequence = 2, Cars = new[] { new LMUNativeField.Car { Id = 9, Et = 101.0, Speed = 80 } } };
            Assert.AreEqual(0, LMUNativeField.Apply(f, stale, 100.0, baseDist));
        }
    }
}
