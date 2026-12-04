using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CrewChiefV4.AiTeam.Field;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Rob 04.12.: „Sara hat auch Autos, die vor einer Kurve bremsen, als Warnung ausgegeben. Auch kommt die Warnung, wenn wir an
    /// der Boxengasse vorbeifahren und jemand im Pitstop ist.“ Wiedergabe echter Rennen durch das Lagebild (nur Positionen, Tempo,
    /// Box-Status; ohne Namen): AMS2 Imola 30.11. (0.42, Bremsen vor der Kurve als „sehr langsam“), AMS2 Buenos Aires 04.12.
    /// (0.45, echte Unfälle), RaceRoom Road America 02.12.
    /// </summary>
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class SlowCarReplayTests
    {
        internal sealed class Episode
        {
            public int Slot, StartMs, EndMs, LastMs;
            public float Gap, MinRatio = float.MaxValue, Speed, Expected;
            public bool Hazard, LaterStoppedOrSpun, InPit;
            public int HazardMs = -1;
            public override string ToString() => string.Format(CultureInfo.InvariantCulture,
                "t={0,7:0.0}s car={1,2} gap={2,4:0} v={3,4:0.0}/{4,4:0.0} dauer={5,4:0.0}s ratio={6:0.00} gefahr={7} dann_steht/dreht={8}",
                StartMs / 1000.0, Slot, Gap, Speed, Expected, (LastMs - StartMs) / 1000.0, MinRatio, Hazard ? (HazardMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) : "-", LaterStoppedOrSpun);
        }

        internal sealed class Replay
        {
            public readonly List<Episode> Slow = new List<Episode>();
            public readonly List<string> Hazards = new List<string>();
            public readonly List<string> Original = new List<string>();
            public int Frames, PitCarsAhead, PitHazards, PitZoneOnlyAhead, PitZoneStoppedAhead;
            public string Sim, Track;
        }

        internal static Replay Run(string name)
        {
            var lines = Lines(name);
            var pic = new FieldPicture();
            var r = new Replay();
            var t0 = new DateTime(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);
            float length = float.NaN;
            var phase = FieldPhase.Countdown;
            var last = new Dictionary<int, FieldCarFrame>();
            var lastMs = new Dictionary<int, int>();
            var laps = new Dictionary<int, int>();
            var open = new Dictionary<int, Episode>();
            var motionHistory = new Dictionary<int, List<KeyValuePair<int, CarMotion>>>();
            int playerSlot = -1;
            var hazardSince = new Dictionary<int, int>();
            int i = 0;
            while (i < lines.Count)
            {
                var p = lines[i].Split(',');
                if (p[0] == "H") { r.Sim = p[1]; r.Track = p[2]; i++; continue; }
                if (p[0] == "L") { length = float.Parse(p[1], CultureInfo.InvariantCulture); i++; continue; }
                if (p[0] == "S") { Enum.TryParse(p[2] == "Finished" ? "Checkered" : p[2], out phase); i++; continue; }
                if (p[0] == "D") { r.Original.Add(lines[i]); i++; continue; }
                if (p[0] != "P") { i++; continue; }
                int ms = int.Parse(p[1], CultureInfo.InvariantCulture);
                var fresh = new HashSet<int>();
                while (i < lines.Count && lines[i].StartsWith("P," + p[1] + ",", StringComparison.Ordinal))
                {
                    var q = lines[i].Split(',');
                    int slot = int.Parse(q[2], CultureInfo.InvariantCulture);
                    float F(string s) => s.Length == 0 ? float.NaN : float.Parse(s, CultureInfo.InvariantCulture);
                    float ld = F(q[5]);
                    if (last.TryGetValue(slot, out var prev) && !float.IsNaN(prev.LapDistance) && !float.IsNaN(ld) && prev.LapDistance - ld > length / 2)
                        laps[slot] = (laps.TryGetValue(slot, out var n) ? n : 0) + 1;
                    bool player = q[8] == "1";
                    if (player) playerSlot = slot;
                    last[slot] = new FieldCarFrame { Slot = slot, Name = "car" + slot, X = F(q[3]), Z = F(q[4]), LapDistance = ld, Speed = F(q[6]),
                        InPit = q[7] == "1", IsPlayer = player, CompletedLaps = laps.TryGetValue(slot, out var lp) ? lp : 0, FinishStatus = 0 };
                    lastMs[slot] = ms; fresh.Add(slot);
                    i++;
                }
                if (playerSlot < 0 || !last.ContainsKey(playerSlot)) continue;
                var cars = new List<FieldCarFrame>();
                foreach (int slot in fresh) cars.Add(last[slot]);
                if (!fresh.Contains(playerSlot))
                {
                    var pl = last[playerSlot].Copy();
                    float dt = (ms - lastMs[playerSlot]) / 1000f;
                    if (!float.IsNaN(pl.Speed) && !float.IsNaN(pl.LapDistance)) pl.LapDistance = (pl.LapDistance + pl.Speed * dt) % length;
                    pl.Extrapolated = true;
                    cars.Add(pl);
                }
                var frame = new FieldFrame { Utc = t0.AddMilliseconds(ms), Sim = r.Sim, Track = r.Track, Layout = "replay", TrackLength = length,
                    Session = FieldSession.Race, Phase = phase, RawSession = 4, SessionIteration = 1, LayoutVerified = true, NumCars = last.Count,
                    Cars = cars.ToArray(), PlayerIndex = cars.FindIndex(c => c.IsPlayer) };
                var view = pic.Observe(frame);
                r.Frames++;
                if (view?.Player == null) continue;
                foreach (var c in view.Cars)
                {
                    if (c.IsPlayer) continue;
                    if (!motionHistory.TryGetValue(c.Slot, out var hist)) motionHistory[c.Slot] = hist = new List<KeyValuePair<int, CarMotion>>();
                    hist.Add(new KeyValuePair<int, CarMotion>(ms, c.Motion));
                    bool ahead = phase == FieldPhase.Green && !float.IsNaN(c.GapM) && c.GapM >= 15 && c.GapM <= 200;
                    if (ahead && c.InPit) r.PitCarsAhead++;
                    if (ahead && !c.InPit && c.InPitZone) { r.PitZoneOnlyAhead++; if (c.Speed < 5) r.PitZoneStoppedAhead++; }
                    bool hazard = ahead && FieldPicture.SlowHazard(c, view.Utc);
                    if (hazard && c.InPit) r.PitHazards++;
                    if (c.Motion == CarMotion.Slow && ahead)
                    {
                        if (!open.TryGetValue(c.Slot, out var e) || ms - e.LastMs > 1500)
                        {
                            e = new Episode { Slot = c.Slot, StartMs = ms, Gap = c.GapM, Speed = c.Speed, Expected = c.ExpectedSpeed, InPit = c.InPit };
                            open[c.Slot] = e; r.Slow.Add(e);
                        }
                        e.LastMs = ms;
                        if (!float.IsNaN(c.ExpectedSpeed) && c.ExpectedSpeed > 0) e.MinRatio = Math.Min(e.MinRatio, c.Speed / c.ExpectedSpeed);
                        if (hazard && !e.Hazard) { e.Hazard = true; e.HazardMs = ms; }
                    }
                    if (hazard && (!hazardSince.TryGetValue(c.Slot, out var hs) || ms - hs > 30000))
                    {
                        hazardSince[c.Slot] = ms;
                        r.Hazards.Add(string.Format(CultureInfo.InvariantCulture, "t={0:0.0}s car={1} gap={2:0} v={3:0.0} soll={4:0.0} pit={5}",
                            ms / 1000.0, c.Slot, c.GapM, c.Speed, c.ExpectedSpeed, c.InPit));
                    }
                }
            }
            foreach (var e in r.Slow)
                e.LaterStoppedOrSpun = motionHistory.TryGetValue(e.Slot, out var h) &&
                    h.Any(x => x.Key >= e.StartMs && x.Key <= e.StartMs + 10000 && (x.Value == CarMotion.Stopped || x.Value == CarMotion.Spun));
            return r;
        }

        internal static List<string> Lines(string name)
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            string rel = Path.Combine("UnitTest", "AiTeam", "Data", "funkbilanz", name + ".csv.gz");
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, rel))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Aufnahme fehlt: " + rel);
            using (var file = File.OpenRead(Path.Combine(dir.FullName, rel)))
            using (var gz = new GZipStream(file, CompressionMode.Decompress))
            using (var reader = new StreamReader(gz, Encoding.UTF8))
            {
                var lines = new List<string>();
                string line;
                while ((line = reader.ReadLine()) != null) lines.Add(line);
                return lines;
            }
        }

        private static void Dump(Replay r)
        {
            TestContext.Out.WriteLine(r.Sim + " " + r.Track + ": " + r.Frames + " Bilder, Wagen in der Box 15–200 m voraus: " + r.PitCarsAhead +
                ", ohne Box-Status in der Boxenzone: " + r.PitZoneOnlyAhead + " (davon unter 5 m/s: " + r.PitZoneStoppedAhead + ")");
            TestContext.Out.WriteLine("Damals gemeldet: " + string.Join(" | ", r.Original));
            foreach (var e in r.Slow) TestContext.Out.WriteLine("langsam: " + e);
            foreach (var h in r.Hazards) TestContext.Out.WriteLine("GEFAHR: " + h);
        }

        [Test]
        public void Imola_braking_before_the_corners_is_no_longer_a_slow_car()
        {
            var r = Run("positions-042-ams2-imola-race");
            Dump(r);
            Assert.AreEqual(20, r.Original.Count(o => o.EndsWith(",slow", StringComparison.Ordinal)), "0.42 meldete 20-mal „sehr langsam“ (Bremsen vor Tamburello, Rivazza)");
            CollectionAssert.IsEmpty(r.Hazards, "heute: keine dieser Meldungen");
        }

        [Test]
        public void Buenos_Aires_real_incidents_are_called_as_early_as_before_or_earlier()
        {
            var r = Run("positions-045-ams2-buenosaires-race");
            Dump(r);
            // 0.45 meldete: 221,1 s steht (47 m), 250,5 s steht (129 m), 251,9 s Dreher (109 m).
            Assert.GreaterOrEqual(r.Hazards.Count, 4, "die Unfälle im Feld vor Rob");
            Assert.IsTrue(r.Slow.Any(e => e.Hazard && e.HazardMs <= 221100 && e.HazardMs >= 215000), "Unfall bei 221 s nicht später als 0.45");
            Assert.IsTrue(r.Slow.Any(e => e.Hazard && e.HazardMs <= 250500 && e.HazardMs >= 245000), "Unfall bei 250 s früher als 0.45");
            foreach (var e in r.Slow.Where(x => x.Hazard)) Assert.Less(e.MinRatio, .3f, "nur deutlich langsame Wagen: " + e);
        }

        [Test]
        public void RaceRoom_cars_in_the_pits_are_never_a_hazard()
        {
            var r = Run("positions-045-r3e-roadamerica-race");
            Dump(r);
            Assert.Greater(r.PitCarsAhead, 0, "die Aufnahme hat Wagen in der Box bis 200 m voraus");
            Assert.AreEqual(0, r.PitHazards);
            CollectionAssert.IsEmpty(r.Hazards, "kein Unfall bei Grün in diesem Rennen");
        }

        private const float L = 2000f;
        private static float X(float d, float offset) => (float)((L / (2 * Math.PI) + offset) * Math.Cos(d / L * 2 * Math.PI));
        private static float Z(float d, float offset) => (float)((L / (2 * Math.PI) + offset) * Math.Sin(d / L * 2 * Math.PI));

        [Test]
        public void Car_in_its_pit_box_without_pit_status_is_not_a_hazard_but_a_car_stopped_on_track_beside_it_is()
        {
            var pic = new FieldPicture();
            var t0 = new DateTime(2026, 12, 4, 19, 0, 0, DateTimeKind.Utc);
            var runners = Enumerable.Range(1, 6).Select(i => new FieldCarFrame { Slot = i, Name = "car" + i, FinishStatus = 0 }).ToArray();
            FieldView view = null;
            for (int k = 0; k < 600; k++)
            {
                var now = t0.AddMilliseconds(k * 100);
                var cars = new List<FieldCarFrame>();
                // Rob fährt mit 40 m/s, fünf Gegner mit 50 m/s auf der Strecke (Feldtempo lernen).
                float pd = (k * 4f) % L;
                cars.Add(new FieldCarFrame { Slot = 0, Name = "rob", IsPlayer = true, LapDistance = pd, Speed = 40, X = X(pd, 0), Z = Z(pd, 0), FinishStatus = 0, CompletedLaps = (int)(k * 4f / L) });
                for (int i = 1; i <= 5; i++)
                {
                    float d = (i * 300 + k * 5f) % L;
                    cars.Add(new FieldCarFrame { Slot = i, Name = "car" + i, LapDistance = d, Speed = 50, X = X(d, 0), Z = Z(d, 0), FinishStatus = 0, CompletedLaps = (int)((i * 300 + k * 5f) / L) });
                }
                // Wagen 6 fährt mit Box-Status die Boxengasse (12 m innen) von 100 bis 400 m, dann steht er auf seinem Boxenplatz
                // (16 m innen) – die Sim meldet ab dort keinen Box-Status mehr.
                float pitD = Math.Min(400, 100 + k * 3f);
                bool inBox = pitD >= 400;
                cars.Add(new FieldCarFrame { Slot = 6, Name = "car6", LapDistance = pitD, Speed = inBox ? 0 : 15, X = X(pitD, inBox ? -16 : -12), Z = Z(pitD, inBox ? -16 : -12), InPit = !inBox, FinishStatus = 0 });
                // Wagen 7 steht ab Bild 450 auf der Strecke neben der Boxengasse.
                if (k >= 450) cars.Add(new FieldCarFrame { Slot = 7, Name = "car7", LapDistance = 380, Speed = 0, X = X(380, 0), Z = Z(380, 0), FinishStatus = 0 });
                view = pic.Observe(new FieldFrame { Utc = now, Sim = "Test", Track = "Ring", Layout = "GP", TrackLength = L, Session = FieldSession.Race,
                    Phase = FieldPhase.Green, RawSession = 4, LayoutVerified = true, NumCars = cars.Count, Cars = cars.ToArray(), PlayerIndex = 0 });
            }
            var box = view.Cars.Single(c => c.Slot == 6);
            var track = view.Cars.Single(c => c.Slot == 7);
            Assert.IsFalse(box.InPit, "die Sim meldet keinen Box-Status mehr");
            Assert.IsTrue(box.InPitZone, "aber er steht neben der Boxengasse");
            Assert.AreEqual(CarMotion.Stopped, box.Motion);
            Assert.IsFalse(track.InPitZone, "der Wagen auf der Strecke liegt 12 m neben der Boxengasse");
            Assert.AreEqual(CarMotion.Stopped, track.Motion);
            var gs = new CrewChiefV4.GameState.GameStateData(t0.Ticks);
            CrewChiefV4.AiTeam.TrackCarPosition Pos(int id) => new CrewChiefV4.AiTeam.TrackCarPosition(id, "car" + id,
                new CrewChiefV4.GameState.OpponentData { DriverRawName = "car" + id, Speed = 0 }, gs, 0, 0, 380, 120, 120, 40, 0, true);
            var facts = CrewChiefV4.AiTeam.RaceTrafficWatch.HazardFacts(Pos(6), box, gs, false);
            Assert.AreEqual(CrewChiefV4.AiTeam.Hazards.Hazard.None, CrewChiefV4.AiTeam.Hazards.RrcaRules.Classify(facts), "Pitstop ist keine Gefahr");
            facts = CrewChiefV4.AiTeam.RaceTrafficWatch.HazardFacts(Pos(7), track, gs, false);
            Assert.AreEqual(CrewChiefV4.AiTeam.Hazards.Hazard.Stopped, CrewChiefV4.AiTeam.Hazards.RrcaRules.Classify(facts), "stehender Wagen auf der Strecke bleibt eine Gefahr");
        }

        [Test]
        public void Slow_car_hazard_needs_one_and_a_half_seconds_below_half_the_field_speed_and_never_in_the_pits()
        {
            var t = new DateTime(2026, 12, 4, 19, 0, 0, DateTimeKind.Utc);
            FieldCarView Car(double sinceS, float v, float expected, bool pit = false, bool zone = false) => new FieldCarView
                { Motion = CarMotion.Slow, MotionSinceUtc = t.AddSeconds(-sinceS), Speed = v, ExpectedSpeed = expected, InPit = pit, InPitZone = zone };
            Assert.IsFalse(FieldPicture.SlowHazard(Car(1.0, 10, 40), t), "Anbremsen: noch nicht lange genug");
            Assert.IsTrue(FieldPicture.SlowHazard(Car(1.5, 10, 40), t));
            Assert.IsFalse(FieldPicture.SlowHazard(Car(3, 22, 40), t), "über der Hälfte des Feldtempos");
            Assert.IsFalse(FieldPicture.SlowHazard(Car(3, 10, 40, pit: true), t), "Boxengasse");
            Assert.IsFalse(FieldPicture.SlowHazard(Car(3, 10, 40, zone: true), t), "Boxenzone ohne Box-Status");
            Assert.IsFalse(FieldPicture.SlowHazard(Car(3, 10, float.NaN), t), "ohne Feldtempo dieser Session kein Vergleich");
        }
    }
}
