using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.AiTeam.Field;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Arbeitsmappe 0.43, A1: Das Lagebild lernt nur saubere Werte und meldet „Stillstand“ nur über frische Bilder.
    /// Grundlage: AMS2 Imola 30.11. (Geisterwerte nach Quali-Ende, Einbahnlernen, sechs falsche „langsam“-Warnungen) und
    /// Jerez 30.11. (Foxi kriecht mit 4 bis 13 m/s und bleibt stehen; die Warnung muss bleiben).
    /// </summary>
    [TestFixture, Category("AiTeam")]
    public class Rrca043HazardTests
    {
        private const float L = 1000f;
        private static readonly DateTime T0 = new DateTime(2026, 11, 30, 18, 0, 0, DateTimeKind.Utc);

        private sealed class Car
        {
            public int Slot; public string Name; public float Dist; public int Laps; public bool Player;
            /// <summary>Tatsächliche Fahrt in m/s (Ortsänderung).</summary>
            public float Move = 50f;
            /// <summary>Was die Sim als Tacho meldet; null = gleich der Fahrt.</summary>
            public float? Tacho;
            /// <summary>Streckenmeter fest auf diesem Wert (AMS2: klebt am Streckenende).</summary>
            public float? StuckAt;
        }

        private static float X(float d) => (float)(L / (2 * Math.PI) * Math.Cos(d / L * 2 * Math.PI));
        private static float Z(float d) => (float)(L / (2 * Math.PI) * Math.Sin(d / L * 2 * Math.PI));

        private static FieldFrame Frame(DateTime utc, IList<Car> cars, FieldSession session, float timeLeft, double simTime)
        {
            var f = new FieldFrame { Utc = utc, Sim = "AMS2", Track = "Imola", Layout = "GP", TrackLength = L, Session = session, Phase = FieldPhase.Green,
                RawSession = (int)session, TimedSession = true, TimeRemaining = timeLeft, NumCars = cars.Count, LayoutVerified = true, SimTime = simTime };
            f.Cars = cars.Select(c => new FieldCarFrame { Slot = c.Slot, Name = c.Name, LapDistance = c.StuckAt ?? c.Dist, CompletedLaps = c.Laps,
                Speed = c.Tacho ?? c.Move, X = X(c.Dist), Z = Z(c.Dist), IsPlayer = c.Player, Place = c.Slot + 1 }).ToArray();
            f.PlayerIndex = cars.ToList().FindIndex(c => c.Player);
            return f;
        }

        /// <summary>Fährt alle Wagen weiter (20 Hz). frozen = die Sim-Zeit läuft nicht weiter (gleiches Bild).</summary>
        private static FieldView Run(FieldPicture p, ref DateTime t, IList<Car> cars, double seconds, FieldSession session = FieldSession.Race,
            float timeLeft = 600f, bool frozen = false)
        {
            FieldView v = null;
            int steps = (int)Math.Round(seconds / .05);
            for (int i = 0; i < steps; i++)
            {
                t = t.AddMilliseconds(50);
                if (!frozen)
                    foreach (var c in cars)
                    {
                        float d = c.Dist + c.Move * .05f;
                        if (d >= L) { d -= L; c.Laps++; }
                        c.Dist = d;
                    }
                double sim = frozen ? 1000 : (t - T0).TotalSeconds + 1;
                v = p.Observe(Frame(t, cars, session, timeLeft, sim));
            }
            return v;
        }

        private static List<Car> Grid(float speed, int n = 6)
        {
            var list = new List<Car> { new Car { Slot = 0, Name = "Rob", Player = true, Dist = 0, Move = speed } };
            for (int i = 1; i < n; i++) list.Add(new Car { Slot = i, Name = "Fahrer " + i, Dist = i * (L / n), Move = speed });
            return list;
        }

        private static CarMotion MotionOf(FieldView v, string name) => v.Cars.Single(c => c.Name == name).Motion;

        [Test]
        public void QualiGhost_TachoAboveProgress_NotLearned()
        {
            // Imola 30.11.: 54 Geisterwerte liefen vorwärts, der Tacho lag aber etwa 25 % über dem Streckenfortschritt.
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(50f);
            Run(p, ref t, cars, 30, FieldSession.Qualify);
            Assert.AreEqual(50f, p.FieldSpeedAt(500), 1f);
            foreach (var c in cars.Skip(1)) c.Tacho = 110f;
            Run(p, ref t, cars, 20, FieldSession.Qualify);
            Assert.AreEqual(50f, p.FieldSpeedAt(500), 1f, "Tacho 110 bei 50 m/s Fortschritt darf nicht gelernt werden");
            Assert.AreEqual(50f, p.HazardSpeedAt(500), 1f);
        }

        [Test]
        public void QualiGhost_AfterClock_NotLearned()
        {
            // Nach Ablauf der Quali-Uhr lernt das Lagebild nichts mehr, auch wenn Tacho und Fortschritt zusammenpassen.
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(50f);
            Run(p, ref t, cars, 30, FieldSession.Qualify);
            foreach (var c in cars) c.Move = 80f;
            Run(p, ref t, cars, 30, FieldSession.Qualify, timeLeft: 0f);
            Assert.AreEqual(50f, p.FieldSpeedAt(300), 1f);
        }

        [Test]
        public void QualiGhost_AtTrackEnd_NotLearned()
        {
            Assert.IsTrue(FieldPicture.AtTrackEdge(L - 1f, L));
            Assert.IsTrue(FieldPicture.AtTrackEdge(.5f, L));
            Assert.IsFalse(FieldPicture.AtTrackEdge(500f, L));
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(50f);
            Run(p, ref t, cars, 30);
            float before = p.FieldSpeedAt(L - 1f);
            cars[3].StuckAt = L - 1f; cars[3].Tacho = 110f;
            Run(p, ref t, cars, 5);
            Assert.AreEqual(before, p.FieldSpeedAt(L - 1f), 1f, "Streckenmeter klebt am Ende: kein Lernen");
        }

        [Test]
        public void TachoFitsProgress_Bounds()
        {
            Assert.IsTrue(FieldPicture.TachoFitsProgress(50, 50));
            Assert.IsTrue(FieldPicture.TachoFitsProgress(55, 50));
            Assert.IsFalse(FieldPicture.TachoFitsProgress(100, 80), "25 % über dem Fortschritt");
            Assert.IsFalse(FieldPicture.TachoFitsProgress(40, -10), "Streckenmeter rückwärts");
            Assert.IsFalse(FieldPicture.TachoFitsProgress(40, float.NaN));
        }

        [Test]
        public void SessionChange_ResetsHazardProfile_KeepsGaps()
        {
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(50f);
            Run(p, ref t, cars, 30, FieldSession.Qualify);
            Assert.IsFalse(float.IsNaN(p.HazardSpeedAt(500)));
            var v = Run(p, ref t, cars, .1, FieldSession.Race);
            Assert.IsTrue(float.IsNaN(p.HazardSpeedAt(500)), "neue Session: kein Soll für „langsam“ aus der Quali");
            Assert.IsFalse(float.IsNaN(p.FieldSpeedAt(500)), "Abstände in Sekunden bleiben verfügbar");
            Assert.IsTrue(v.Cars.All(c => c.Motion == CarMotion.Normal));
        }

        [Test]
        public void HazardProfile_NeedsFourDifferentCars()
        {
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(50f, 3);
            Run(p, ref t, cars, 60);
            Assert.IsTrue(float.IsNaN(p.HazardSpeedAt(500)), "drei Wagen reichen nicht");
            Assert.IsFalse(float.IsNaN(p.FieldSpeedAt(500)));
        }

        [Test]
        public void NoRatchet_HighCellComesBackToMedian()
        {
            // Imola 30.11.: Eine zu hoch gelernte Stelle stieg nur noch. Jetzt kommt sie mit normalen Durchfahrten zurück.
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(70f);
            Run(p, ref t, cars, 30);
            foreach (var c in cars) c.Move = 35f;
            var v = Run(p, ref t, cars, 70);
            Assert.AreEqual(35f, p.HazardSpeedAt(500), 2f);
            Assert.IsFalse(v.Cars.Any(c => c.Motion == CarMotion.Slow), string.Join(", ", v.Cars.Select(c => c.Name + ":" + c.Motion)));
        }

        [Test]
        public void Stopped_FrozenFrames_IsNotStopped()
        {
            // Gleiche Werte über viele Bilder ohne neue Sim-Zeit sind kein Stillstand.
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(50f);
            Run(p, ref t, cars, 20);
            cars[2].Move = 0f;
            var v = Run(p, ref t, cars, 2, frozen: true);
            Assert.AreNotEqual(CarMotion.Stopped, MotionOf(v, "Fahrer 2"));
            v = Run(p, ref t, cars, 1.5);
            Assert.AreEqual(CarMotion.Stopped, MotionOf(v, "Fahrer 2"), "mit neuen Bildern gilt der Stillstand");
        }

        [Test]
        public void Crawl_FiveMps_WithDisplacement_IsStopped()
        {
            // Jerez 30.11. (Foxi): 13, 9, 8, 7, 4 m/s, dann Stillstand. Kriechen bis 5 m/s über 1,5 s gilt wie Stillstand.
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(50f);
            Run(p, ref t, cars, 20);
            var foxi = cars[2];
            foreach (var sp in new[] { 13f, 9f, 8f, 7f }) { foxi.Move = sp; Run(p, ref t, cars, .25); }
            foxi.Move = 4f;
            var v = Run(p, ref t, cars, 1.0);
            Assert.AreNotEqual(CarMotion.Stopped, MotionOf(v, "Fahrer 2"), "nach 1 s Kriechen noch nicht");
            v = Run(p, ref t, cars, .6);
            Assert.AreEqual(CarMotion.Stopped, MotionOf(v, "Fahrer 2"), "nach 1,5 s Kriechen bestätigt");
        }

        [Test]
        public void Crawl_TachoZeroWhileMoving_IsNotStopped()
        {
            // Ein Tacho von 0 bei echter Fahrt (Ortsänderung 40 m/s) ist kein Stillstand.
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(40f);
            Run(p, ref t, cars, 20);
            cars[4].Tacho = 0f;
            var v = Run(p, ref t, cars, 3);
            Assert.AreNotEqual(CarMotion.Stopped, MotionOf(v, "Fahrer 4"));
        }

        [Test]
        public void NormalCornerBraking_StaysNormal_WithMedianProfile()
        {
            // Imola 30.11.: Wer an einer Stelle so schnell fährt wie alle anderen, ist nicht langsam.
            var p = new FieldPicture(); var t = T0;
            var cars = Grid(60f, 8);
            foreach (var c in cars) c.Move = 60f;
            FieldView v = null;
            for (int i = 0; i < 1200; i++)
            {
                t = t.AddMilliseconds(50);
                foreach (var c in cars)
                {
                    c.Move = c.Dist >= 400 && c.Dist < 500 ? 25f : 60f;
                    float d = c.Dist + c.Move * .05f; if (d >= L) { d -= L; c.Laps++; } c.Dist = d;
                }
                v = p.Observe(Frame(t, cars, FieldSession.Race, 600f, (t - T0).TotalSeconds + 1));
                Assert.IsFalse(v.Cars.Any(c => c.Motion == CarMotion.Slow || c.Motion == CarMotion.Stopped || c.Motion == CarMotion.Spun),
                    i + ": " + string.Join(", ", v.Cars.Select(c => c.Name + ":" + c.Motion)));
            }
            Assert.AreEqual(25f, p.HazardSpeedAt(450), 2f);
        }
    }
}
