using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CrewChiefV4.AiTeam.Field
{
    /// <summary>Zustand eines Wagens im Lagebild.</summary>
    internal enum CarMotion { Unknown, Normal, Slow, Stopped, Spun, InPit, Finished, Retired }

    /// <summary>Ein Wagen im Lagebild. Unveränderlich, darf zwischen Fäden geteilt werden.</summary>
    internal sealed class FieldCarView
    {
        public int Slot, ClassId, Place, PlaceClass, CompletedLaps;
        public string Name;
        public bool IsPlayer, InPit;
        /// <summary>0.46 (Rob 04.12.): Der Wagen steht dort, wo in dieser Strecke schon Wagen mit Box-Status gefahren sind (Boxengasse,
        /// Boxenplatz, Ein- und Ausfahrt). Fängt Sims und Momente ab, in denen der Box-Status fehlt oder zu spät kommt.</summary>
        public bool InPitZone;
        public float LapDistance, Speed;
        /// <summary>Tempo, das das Feld an genau dieser Stelle normalerweise fährt (NaN = noch nicht gelernt).</summary>
        public float ExpectedSpeed = float.NaN;
        /// <summary>Die Sim meldet den Wagen neben der Strecke (nur iRacing).</summary>
        public bool OffTrack;
        public CarMotion Motion;
        public DateTime MotionSinceUtc;
        /// <summary>Auf der Strecke relativ zu Rob: positiv = vor ihm, negativ = hinter ihm (höchstens eine halbe Runde).</summary>
        public float GapM = float.NaN, GapS = float.NaN;
        /// <summary>Runden Unterschied im Rennen: +1 = eine Runde vor Rob, -1 = von Rob überrundet.</summary>
        public int LapDelta;
        public float TopSpeed = float.NaN, TopSpeedAtM = float.NaN;
        public float BestLap = float.NaN, BestS1 = float.NaN, BestS2 = float.NaN, BestS3 = float.NaN;
        public float LastLap = float.NaN;
        public bool LastLapValid;
        /// <summary>Schnellste Runde dieser Session, auch gestrichen (NaN = noch keine).</summary>
        public float FastestAnyLap = float.NaN;
        public int LapsTimed;
        /// <summary>Wann die Sim für diesen Wagen zuletzt neue Position oder Streckenmeter geliefert hat.</summary>
        public DateTime DataUtc;
        /// <summary>Streckenmeter und Position zwischen zwei Wertungsbildern fortgeschrieben (nicht direkt gemessen).</summary>
        public bool Extrapolated;
        /// <summary>iRacing: Zeitschätzung bis zur Streckenstelle (IR4) und verbrauchte Fast Repairs (IR5).</summary>
        public float EstTime = float.NaN;
        public int FastRepairsUsed = -1;

        /// <summary>Alter der Wagendaten in Millisekunden zum Zeitpunkt <paramref name="now"/>.</summary>
        public double DataAgeMs(DateTime now) => DataUtc == default(DateTime) || now < DataUtc ? 0 : (now - DataUtc).TotalMilliseconds;
    }

    /// <summary>Bestzeit eines Fahrers, der diese Session verlassen hat (AMS2 Jerez 30.11.: SrAdolfo, 1:47,595).</summary>
    internal sealed class FieldDeparted
    {
        public string Name;
        public int ClassId;
        public float BestLap;
        public DateTime LeftUtc;
    }

    /// <summary>Unveränderlicher Schnappschuss des Lagebilds.</summary>
    internal sealed class FieldView
    {
        public DateTime Utc;
        public string Sim, Track, Layout;
        public float TrackLength;
        public FieldSession Session;
        public FieldPhase Phase;
        public bool TimedSession, LapsSession, InMenus, Paused, InReplay, PlayerInGarage, LayoutVerified;
        public float TimeRemaining, TimeDuration;
        public float AirTempC = float.NaN, TrackTempC = float.NaN;
        public int SessionLaps, ExtraLaps, NumCars, MaxPlace, PositionsToGiveBack;
        /// <summary>Offene Slow-down-Zeit des Spielers in Sekunden (RaceRoom: Zeit zum Zurückgeben), -1 = keine.</summary>
        public float PlayerSlowDown = -1;
        public string PlayerCarModel;
        public int[] RaceMinutes, RaceLaps;
        public FieldUpcoming[] Upcoming = new FieldUpcoming[0];
        public IReadOnlyList<FieldCarView> Cars;
        public FieldCarView Player;
        /// <summary>Fahrer mit Bestzeit, die in dieser Session nicht mehr im Feld sind (die Sim streicht sie aus ihrer Liste).</summary>
        public IReadOnlyList<FieldDeparted> Departed = new FieldDeparted[0];
        /// <summary>Runden, die Rob noch fährt, inklusive der laufenden; -1 = unbekannt, 0 = fertig.</summary>
        public int PlayerLapsLeft = -1;
        /// <summary>
        /// 0.48 (LMU Paul Ricard 05.12.): Zeitrennen, Rob vom Führenden überrundet. An der Linie stand „1“, 30 s später wieder „2“ –
        /// der Führende kam nur 1,5 s vor Ablauf der Uhr an die Linie. Liegt die Entscheidung so knapp, ist die Restrundenzahl
        /// unsicher und darf nicht als „letzte Runde“ angesagt werden.
        /// </summary>
        public bool PlayerLapsLeftUncertain;
        public bool PlayerOnLastLap => PlayerLapsLeft == 1 && !PlayerLapsLeftUncertain;
        /// <summary>Anteil der Strecke, für den das Feldtempo schon gelernt ist (0–1).</summary>
        public float ProfileCoverage;
        /// <summary>Gemessene Rate neuer Bilder der Sim in Hz, NaN = noch nicht gemessen.</summary>
        public double MeasuredHz = double.NaN;

        public bool Fresh(DateTime now, double seconds = 1.0) => now >= Utc && (now - Utc).TotalSeconds <= seconds;

        /// <summary>Die nächsten Wagen vor Rob auf der Strecke (ohne Box), nächster zuerst.</summary>
        public IEnumerable<FieldCarView> Ahead(int n) => Cars.Where(c => !c.IsPlayer && !c.InPit && c.GapS > 0 && !float.IsNaN(c.GapS))
            .OrderBy(c => c.GapS).Take(n);
        /// <summary>Die nächsten Wagen hinter Rob auf der Strecke (ohne Box), nächster zuerst.</summary>
        public IEnumerable<FieldCarView> Behind(int n) => Cars.Where(c => !c.IsPlayer && !c.InPit && c.GapS <= 0 && !float.IsNaN(c.GapS))
            .OrderByDescending(c => c.GapS).Take(n);
        public FieldCarView ByName(string name) => string.IsNullOrWhiteSpace(name) ? null :
            Cars.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Das Lagebild (Rob 21.11.2026: „Die KI weiß nicht in Echtzeit, wo sich jeder Fahrer auf der Strecke befindet“).
    /// Rechnet aus den Rohbildern der Sim selbst – nicht aus Crew Chiefs Spielzustand:
    /// <list type="bullet">
    /// <item>Feldtempo je 10 m der Strecke, gelernt aus allen Wagen. Ein Wagen ist nur dann langsam oder gedreht, wenn er
    /// deutlich von dem abweicht, was das Feld an genau dieser Stelle fährt (Monza 21.11.: Bremsen vor der ersten
    /// Schikane galt als „Dreher“ bei zehn Fahrern).</item>
    /// <item>Fahrtrichtung gegen die gelernte Richtung der Strecke: quer oder rückwärts = Dreher.</item>
    /// <item>Abstand auf der Strecke in Sekunden über das Feldtempo (wie eine Relativ-Anzeige), mit Rundenunterschied.</item>
    /// <item>Höchsttempo und Ort, beste Sektoren, letzte und schnellste Runde je Fahrer – auch gestrichene Runden.</item>
    /// <item>Restrunden für Rob nach Uhr bzw. Rundenzahl, mit der Regel „Uhr bei null, die laufende Runde ist die letzte“.</item>
    /// </list>
    /// </summary>
    internal sealed class FieldPicture
    {
        internal const float CellM = 10f;
        internal const int ProfileMin = 3;
        /// <summary>Je Zelle die letzten so vielen Durchfahrten (je Wagen und Runde eine), Referenz ist der Median.</summary>
        internal const int PassRing = 12;
        /// <summary>Ein Soll für „langsam“ gibt es erst, wenn so viele verschiedene Wagen in dieser Session die Stelle gefahren sind.</summary>
        internal const int HazardMinCars = 4;
        /// <summary>Kriechen: bis 5 m/s (gleiche Grenze wie <c>NativeIncidentWatch.IsAhead</c>) über 1,5 s gilt wie Stillstand.</summary>
        internal const float CrawlMps = 5f, StopMps = 2.5f;
        internal static readonly TimeSpan StopConfirm = TimeSpan.FromSeconds(1), CrawlConfirm = TimeSpan.FromSeconds(1.5);
        /// <summary>Mindestens so viele neue Messbilder, bevor ein Stillstand gilt (ein eingefrorenes Bild zählt nicht).</summary>
        internal const int FreshFramesMin = 3;
        internal static readonly FieldPicture Shared = new FieldPicture();
        /// <summary>So lange muss ein Fahrer aus dem Feld fehlen, bevor er als „hat die Session verlassen“ gilt.</summary>
        internal static readonly TimeSpan DepartedAfter = TimeSpan.FromSeconds(10);

        private sealed class CarState
        {
            public string Name;
            public float LastX = float.NaN, LastZ = float.NaN, DirX, DirZ, LastDist = float.NaN;
            public float PitX = float.NaN, PitZ = float.NaN;
            public bool HasDir;
            public DateTime SlowSince, StopSince, SpinSince, NormalSince;
            public CarMotion Motion = CarMotion.Unknown;
            public DateTime MotionSince;
            public float Top = float.NaN, TopAt = float.NaN;
            public int LastLaps = -1;
            public float LastCurrent = float.NaN;
            public bool LastValid = true;
            public float LastLap = float.NaN, FastestAny = float.NaN, FastestValid = float.NaN;
            public readonly List<float> Struck = new List<float>(), Valid = new List<float>();
            // 0.56: letzte Weltposition und Streckenmeter für die Gegenprobe, ob der Streckenmeter springt.
            public float JumpX = float.NaN, JumpZ = float.NaN, JumpDist = float.NaN;
            public DateTime DistJumpUtc;
            public bool LastLapValid;
            public float DataX = float.NaN, DataDist = float.NaN;
            public DateTime DataUtc;
            public readonly List<float> Laps = new List<float>();
            // 0.43 (A1): Stillstand und Kriechen nur über neue Messbilder und bestätigt durch geringe Ortsänderung.
            public DateTime CrawlSince;
            public int StopFresh, CrawlFresh;
            // 0.45 (Rob 02.12.): Zeitpunkt des letzten neuen Sim-Bilds während Stillstand bzw. Kriechen. Die Bestätigungsdauer zählt
            // nur bis dorthin: Kopien eines eingefrorenen Bilds verlängern den Beleg nicht.
            public DateTime StopLastFresh, CrawlLastFresh;
            public float StopAnchorX = float.NaN, StopAnchorZ = float.NaN, StopAnchorDist = float.NaN;
            public float CrawlAnchorX = float.NaN, CrawlAnchorZ = float.NaN, CrawlAnchorDist = float.NaN;
            // Streckenfortschritt der letzten Sekunde (Gegenprobe zum Tacho).
            public readonly DateTime[] HistUtc = new DateTime[32];
            public readonly float[] HistDist = new float[32];
            public int HistNext, HistCount;
        }

        /// <summary>Die letzten Durchfahrten einer Zelle: je Wagen (Slot), Runde und Session-Generation ein Mittelwert.</summary>
        private sealed class CellPasses
        {
            public readonly int[] Slot = new int[PassRing], Lap = new int[PassRing], Gen = new int[PassRing], N = new int[PassRing];
            public readonly float[] Sum = new float[PassRing];
            public int Count, Next;
        }

        private readonly object gate = new object();
        // speed: Median aller gespeicherten Durchfahrten (für Abstände und Fahrzeiten).
        // hazard: Median nur der laufenden Session, erst ab HazardMinCars verschiedenen Wagen (für „langsam“).
        // count: Zahl der gespeicherten Durchfahrten; dirN: Zahl der Richtungsproben.
        private float[] speed = new float[0], hazard = new float[0], dirX = new float[0], dirZ = new float[0];
        private int[] count = new int[0], dirN = new int[0];
        private CellPasses[] passes = new CellPasses[0];
        private int generation;
        private double lastSimTime = double.NaN;
        private string profileKey, sessionKey;
        private float length = float.NaN;
        private readonly Dictionary<int, CarState> cars = new Dictionary<int, CarState>();
        /// <summary>0.46: Weltzellen (<see cref="PitCellM"/> m), in denen Wagen mit Box-Status waren; gilt je Strecke und Layout.</summary>
        private readonly HashSet<long> pitCells = new HashSet<long>();
        internal const float PitCellM = 4f;
        // 0.43 A7 (AMS2 Jerez 30.11.): SrAdolfo fuhr 1:47,595 und verließ um 19:18:07 die Session. Die Sim strich ihn aus der
        // Zeitenliste, Mik nannte Robs 1:48,020 um 19:21:11 „Platz 1“. Die Bestzeiten der Session bleiben hier erhalten.
        private readonly Dictionary<string, FieldDeparted> sessionBest = new Dictionary<string, FieldDeparted>(StringComparer.OrdinalIgnoreCase);
        private int lapsAtTimeZero = -1, leaderLapsAtTimeZero = -1;
        private FieldView view;

        internal FieldView Current => Volatile.Read(ref view);

        internal void Reset()
        {
            lock (gate)
            {
                speed = new float[0]; hazard = new float[0]; dirX = new float[0]; dirZ = new float[0]; count = new int[0]; dirN = new int[0];
                passes = new CellPasses[0]; generation = 0; lastSimTime = double.NaN;
                profileKey = null; sessionKey = null; length = float.NaN; cars.Clear(); sessionBest.Clear(); lapsAtTimeZero = leaderLapsAtTimeZero = -1;
                pitCells.Clear();
                Volatile.Write(ref view, null);
            }
        }

        internal FieldView Observe(FieldFrame f, double measuredHz = double.NaN)
        {
            if (f == null) return null;
            lock (gate)
            {
                PrepareTrack(f);
                string sk = f.Sim + "|" + f.Track + "|" + f.Layout + "|" + f.RawSession + "|" + f.SessionIteration;
                // 0.43 (A1): Neue Session = neue Generation. Das Soll für „langsam“ beginnt leer; Quali-Werte gehen nicht ins Rennen.
                if (sk != sessionKey) { sessionKey = sk; cars.Clear(); ownStruck.Clear(); sessionBest.Clear(); lapsAtTimeZero = leaderLapsAtTimeZero = -1; NewGeneration(); }
                // Unter FCY und bei Unterbrechung fährt das ganze Feld langsam oder steht: kein Wagen gilt dann als Gefahr, nichts wird gelernt.
                // 0.45 (Rob 02.12.): Ein Bild mit widersprüchlichem Kopf (RaceRoom „Layout ungeprüft“) liefert keine Gefahr und kein Feldtempo.
                bool racing = f.LayoutVerified && (f.Phase == FieldPhase.Green || f.Phase == FieldPhase.Checkered);
                // Gelernt wird nur bei Grün und nie nach Ablauf der Uhr in Training oder Quali (AMS2 Imola 30.11.: nach Quali-Ende
                // kamen 125 Werte über 85 m/s, Spitze 123 m/s, 47 davon mit consistent=1).
                bool learnPhase = LearnPhase(f);
                // Ein Bild ist neu, wenn die Sim-Zeit weiterläuft; ohne Sim-Zeit zählt jedes gelesene Bild.
                bool freshFrame = double.IsNaN(f.SimTime) || f.SimTime <= 0 || f.SimTime != lastSimTime;
                lastSimTime = f.SimTime;
                var result = new List<FieldCarView>(f.Cars.Length);
                FieldCarView player = null;
                foreach (var c in f.Cars)
                {
                    if (c == null || c.Slot < 0) continue;
                    // 0.49: Safety Car / Pace Car ist kein Gegner und nie eine Gefahr – auch nicht, wenn es auf seinem Platz parkt.
                    if (!c.IsPlayer && TrackCarPosition.IsSafetyCarName(c.Name)) continue;
                    var v = Track(c, f, racing, learnPhase, freshFrame);
                    result.Add(v);
                    if (c.IsPlayer) player = v;
                }
                if (player != null) Relate(player, result);
                var departed = Departed(result, f.Utc);
                var built = new FieldView
                {
                    Utc = f.Utc, Sim = f.Sim, Track = f.Track, Layout = f.Layout, TrackLength = length, Session = f.Session, Phase = f.Phase,
                    TimedSession = f.TimedSession, LapsSession = f.LapsSession, InMenus = f.InMenus, Paused = f.Paused, InReplay = f.InReplay,
                    PlayerInGarage = f.PlayerInGarage, LayoutVerified = f.LayoutVerified, TimeRemaining = f.TimeRemaining,
                    TimeDuration = f.TimeDuration, SessionLaps = f.SessionLaps, ExtraLaps = f.ExtraLaps, NumCars = f.NumCars,
                    MaxPlace = result.Count == 0 ? 0 : result.Max(x => x.Place), PositionsToGiveBack = f.PositionsToGiveBack,
                    RaceMinutes = (int[])f.RaceMinutes.Clone(), RaceLaps = (int[])f.RaceLaps.Clone(),
                    Cars = result.AsReadOnly(), Player = player, ProfileCoverage = Coverage(),
                    PlayerSlowDown = f.Player != null && f.Player.SlowDown > 0 ? f.Player.SlowDown : -1,
                    AirTempC = f.AirTempC, TrackTempC = f.TrackTempC, Upcoming = f.Upcoming ?? new FieldUpcoming[0], MeasuredHz = measuredHz,
                    PlayerCarModel = f.PlayerCarModel, Departed = departed
                };
                built.PlayerLapsLeft = LapsLeft(built, out bool lapsUncertain);
                built.PlayerLapsLeftUncertain = lapsUncertain;
                Volatile.Write(ref view, built);
                return built;
            }
        }

        /// <summary>Merkt die Bestzeit jedes Gegners dieser Session und liefert die, die nicht mehr im Feld sind.</summary>
        private IReadOnlyList<FieldDeparted> Departed(List<FieldCarView> present, DateTime now)
        {
            var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in present)
            {
                if (c == null || c.IsPlayer || string.IsNullOrWhiteSpace(c.Name)) continue;
                here.Add(c.Name);
                if (float.IsNaN(c.BestLap) || c.BestLap <= 0) continue;
                if (!sessionBest.TryGetValue(c.Name, out var known) || c.BestLap < known.BestLap)
                    sessionBest[c.Name] = new FieldDeparted { Name = c.Name, ClassId = c.ClassId, BestLap = c.BestLap };
            }
            var gone = new List<FieldDeparted>();
            foreach (var e in sessionBest.Values)
            {
                if (here.Contains(e.Name)) { e.LeftUtc = default(DateTime); continue; }
                if (e.LeftUtc == default(DateTime)) e.LeftUtc = now;
                if (now - e.LeftUtc < DepartedAfter) continue; // kurz fehlender Slot ist kein Verlassen
                gone.Add(new FieldDeparted { Name = e.Name, ClassId = e.ClassId, BestLap = e.BestLap, LeftUtc = e.LeftUtc });
            }
            return gone.OrderBy(e => e.BestLap).ToList().AsReadOnly();
        }

        private void PrepareTrack(FieldFrame f)
        {
            float len = f.TrackLength;
            if (float.IsNaN(len) || len < 200 || len > 100000)
                len = Math.Max(float.IsNaN(length) ? 0 : length, f.Cars.Where(c => c != null && !float.IsNaN(c.LapDistance)).Select(c => c.LapDistance).DefaultIfEmpty(0).Max());
            string key = f.Sim + "|" + f.Track + "|" + f.Layout;
            if (key != profileKey || len > 0 && (float.IsNaN(length) || Math.Abs(len - length) > 50))
            {
                if (key != profileKey) pitCells.Clear();
                profileKey = key; length = len;
                int n = Math.Max(1, (int)Math.Ceiling(Math.Max(len, CellM) / CellM));
                speed = new float[n]; hazard = new float[n]; dirX = new float[n]; dirZ = new float[n]; count = new int[n]; dirN = new int[n];
                passes = new CellPasses[n];
                for (int i = 0; i < n; i++) hazard[i] = float.NaN;
            }
        }

        private void NewGeneration()
        {
            generation++;
            for (int i = 0; i < hazard.Length; i++) hazard[i] = float.NaN;
        }

        /// <summary>Lernen nur bei Grün und nicht nach Ablauf der Uhr außerhalb des Rennens.</summary>
        internal static bool LearnPhase(FieldFrame f) =>
            f != null && f.LayoutVerified && f.Phase == FieldPhase.Green &&
            !(f.TimedSession && !float.IsNaN(f.TimeRemaining) && f.TimeRemaining <= 0 && f.Session != FieldSession.Race);

        /// <summary>Tacho passt zum Streckenfortschritt: höchstens 15 % plus 3 m/s daneben, Fortschritt vorwärts.</summary>
        internal static bool TachoFitsProgress(float v, float rate) =>
            !float.IsNaN(rate) && rate > 0 && v >= 0 && Math.Abs(v - rate) <= .15f * Math.Max(v, rate) + 3f;

        /// <summary>Streckenmeter klebt an 0 oder am Streckenende (AMS2 nach Quali-Ende, 52 von 125 Geisterwerten).</summary>
        internal static bool AtTrackEdge(float lapDistance, float trackLength) =>
            float.IsNaN(lapDistance) || lapDistance < 1f || !float.IsNaN(trackLength) && lapDistance > trackLength - 3f;

        /// <summary>Fortschritt in m/s aus dem Streckenmeter: ältestes Bild, das 0,3 bis 1 s alt ist; NaN, wenn keins da ist.</summary>
        private float ProgressRate(CarState s, float dist, DateTime now)
        {
            if (float.IsNaN(dist) || float.IsNaN(length) || length <= 0) return float.NaN;
            float best = float.NaN; double bestAge = 0;
            for (int i = 0; i < s.HistCount; i++)
            {
                double age = (now - s.HistUtc[i]).TotalSeconds;
                if (age < .3 || age > 1.0 || age <= bestAge) continue;
                float d = dist - s.HistDist[i];
                if (d < -length / 2) d += length; else if (d > length / 2) d -= length;
                best = (float)(d / age); bestAge = age;
            }
            return best;
        }

        private static void Remember(CarState s, float dist, DateTime now)
        {
            if (float.IsNaN(dist)) return;
            s.HistUtc[s.HistNext] = now; s.HistDist[s.HistNext] = dist;
            s.HistNext = (s.HistNext + 1) % s.HistUtc.Length;
            if (s.HistCount < s.HistUtc.Length) s.HistCount++;
        }

        /// <summary>
        /// 0.43 (A1): Eine Durchfahrt zählt einmal (Mittel je Wagen und Runde), die Zelle hält die letzten <see cref="PassRing"/>.
        /// Kein Einbahnlernen mehr: Auch eine zu hoch gelernte Stelle kommt mit normalen Durchfahrten auf den Median zurück.
        /// </summary>
        private void Learn(int cell, int slot, int lap, float v)
        {
            var p = passes[cell] ?? (passes[cell] = new CellPasses());
            int idx = -1;
            for (int i = 0; i < p.Count; i++)
                if (p.Slot[i] == slot && p.Lap[i] == lap && p.Gen[i] == generation) { idx = i; break; }
            if (idx >= 0) { p.Sum[idx] += v; p.N[idx]++; }
            else
            {
                idx = p.Next;
                p.Slot[idx] = slot; p.Lap[idx] = lap; p.Gen[idx] = generation; p.Sum[idx] = v; p.N[idx] = 1;
                p.Next = (p.Next + 1) % PassRing;
                if (p.Count < PassRing) p.Count++;
            }
            Recompute(cell);
        }

        private readonly float[] all = new float[PassRing], current = new float[PassRing];
        private readonly int[] currentSlots = new int[PassRing];

        private void Recompute(int cell)
        {
            var p = passes[cell];
            int na = 0, nc = 0, distinct = 0;
            for (int i = 0; i < p.Count; i++)
            {
                float mean = p.Sum[i] / Math.Max(1, p.N[i]);
                all[na++] = mean;
                if (p.Gen[i] != generation) continue;
                bool seen = false;
                for (int k = 0; k < nc; k++) if (currentSlots[k] == p.Slot[i]) { seen = true; break; }
                if (!seen) distinct++;
                currentSlots[nc] = p.Slot[i]; current[nc++] = mean;
            }
            count[cell] = p.Count;
            speed[cell] = Median(all, na);
            hazard[cell] = distinct >= HazardMinCars ? Median(current, nc) : float.NaN;
        }

        internal static float Median(float[] values, int n)
        {
            if (n <= 0) return float.NaN;
            var copy = new float[n];
            Array.Copy(values, copy, n);
            Array.Sort(copy);
            return n % 2 == 1 ? copy[n / 2] : (copy[n / 2 - 1] + copy[n / 2]) / 2f;
        }

        /// <summary>Ortsänderung seit dem Anker (Weltposition, sonst Streckenmeter), NaN wenn unbekannt.</summary>
        private float Displacement(float ax, float az, float ad, FieldCarFrame c)
        {
            if (!float.IsNaN(ax) && !float.IsNaN(c.X))
            {
                float dx = c.X - ax, dz = c.Z - az;
                return (float)Math.Sqrt(dx * dx + dz * dz);
            }
            if (!float.IsNaN(ad) && !float.IsNaN(c.LapDistance))
            {
                float d = Math.Abs(c.LapDistance - ad);
                if (!float.IsNaN(length) && length > 0 && d > length / 2) d = length - d;
                return d;
            }
            return float.NaN;
        }

        /// <summary>Die geringe Geschwindigkeit wird durch geringe Ortsänderung bestätigt (Tacho 0 bei 40 m/s Fahrt zählt nicht).</summary>
        internal static bool DisplacementFits(float moved, float limitMps, double seconds) =>
            float.IsNaN(moved) || moved <= limitMps * 1.5f * seconds + 5f;

        /// <summary>Neben der Strecke und unter 70 % des Feldtempos an dieser Stelle (oder ohne gelerntes Tempo unter 15 m/s).</summary>
        internal static bool OffTrackSpin(bool offTrack, float v, float expected) =>
            offTrack && v >= 0 && (float.IsNaN(expected) ? v < 15f : expected >= 15f && v < expected * .7f);

        /// <summary>Schnellster denkbarer Rundenschnitt (m/s, ~340 km/h); was schneller ist, war keine ganze Runde.</summary>
        internal const float MaxLapAverageSpeed = 95f;

        /// <summary>
        /// RaceRoom Mantorp 22.11.: „Deine schnellste Runde war 28,274, leider gestrichen. Gültig wäre das Rang 1 gewesen.“ Auf 3,1 km
        /// fährt niemand 28 s – das war ein Rundenstück (Boxenausfahrt bis Linie). Ohne bekannte Streckenlänge zählt jede Zeit.
        /// </summary>
        internal static bool PlausibleLap(float seconds, float trackLength) =>
            !float.IsNaN(seconds) && seconds > 0 && (float.IsNaN(trackLength) || trackLength < 200 || seconds >= trackLength / MaxLapAverageSpeed);

        private static bool SameValue(float a, float b) => float.IsNaN(a) ? float.IsNaN(b) : a == b;

        private int Cell(float d) => count.Length == 0 || float.IsNaN(d) ? -1 : Math.Max(0, Math.Min(count.Length - 1, (int)(d / CellM)));
        private float Expected(int cell) => cell >= 0 && count[cell] >= ProfileMin ? speed[cell] : float.NaN;
        /// <summary>Feldtempo dieser Session an der Stelle, nur aus mindestens <see cref="HazardMinCars"/> Wagen (NaN sonst).</summary>
        private float HazardExpected(int cell) => cell >= 0 ? hazard[cell] : float.NaN;
        /// <summary>Gelerntes Feldtempo am Streckenmeter (alle gespeicherten Durchfahrten), NaN = noch nicht gelernt.</summary>
        internal float FieldSpeedAt(float lapDistance) { lock (gate) return Expected(Cell(lapDistance)); }
        /// <summary>Soll für „langsam“ am Streckenmeter (nur diese Session, mindestens vier Wagen), NaN = keins.</summary>
        internal float HazardSpeedAt(float lapDistance) { lock (gate) return HazardExpected(Cell(lapDistance)); }
        private float Coverage() => count.Length == 0 ? 0 : count.Count(x => x >= ProfileMin) / (float)count.Length;

        /// <summary>0.46: So lange muss ein Wagen deutlich unter dem Feldtempo seiner Stelle bleiben, bevor er als Gefahr gilt.</summary>
        internal static readonly TimeSpan SlowHazardConfirm = TimeSpan.FromSeconds(1.5);
        internal const float SlowHazardRatio = .5f;

        /// <summary>
        /// 0.46 (Rob 04.12.): Langsames Auto voraus als Gefahr. Bremsen vor der Kurve ist es nicht: Verglichen wird mit dem, was das
        /// Feld dieser Session an genau dieser Stelle fährt, und der Wagen muss 1,5 s lang unter der Hälfte davon bleiben. Wagen in der
        /// Boxengasse oder im Pitstop sind nie eine Gefahr.
        /// </summary>
        internal static bool SlowHazard(FieldCarView c, DateTime now) =>
            c != null && !c.IsPlayer && !c.InPit && !c.InPitZone && c.Motion == CarMotion.Slow && c.MotionSinceUtc != default(DateTime) && now >= c.MotionSinceUtc &&
            now - c.MotionSinceUtc >= SlowHazardConfirm && !float.IsNaN(c.ExpectedSpeed) && c.Speed >= 0 && c.Speed < c.ExpectedSpeed * SlowHazardRatio;

        private FieldCarView Track(FieldCarFrame c, FieldFrame f, bool racing, bool learnPhase = true, bool freshFrame = true)
        {
            DateTime now = f.Utc;
            CarState s;
            if (!cars.TryGetValue(c.Slot, out s) || s.Name != c.Name) { s = new CarState { Name = c.Name, MotionSince = now, NormalSince = now }; cars[c.Slot] = s; }
            if (s.DataUtc == default(DateTime) || !SameValue(c.X, s.DataX) || !SameValue(c.LapDistance, s.DataDist))
            { s.DataUtc = now; s.DataX = c.X; s.DataDist = c.LapDistance; }
            int cell = Cell(c.LapDistance);
            float expected = HazardExpected(cell);
            float rate = ProgressRate(s, c.LapDistance, now);
            Remember(s, c.LapDistance, now);
            bool moved = false, jumped = false; float hx = 0, hz = 0;
            if (!float.IsNaN(c.X) && !float.IsNaN(s.LastX))
            {
                float dx = c.X - s.LastX, dz = c.Z - s.LastZ, len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len >= 0.3f && len < 80f) { moved = true; hx = dx / len; hz = dz / len; }
                else if (len >= 80f) { s.HasDir = false; jumped = true; } // Sprung (Box, Neustart): keine Richtung
            }
            // Nach einem Sprung gilt die neue Position als Ausgangspunkt (vorher blieb die alte stehen und jedes weitere Bild war ein „Sprung“).
            if (!float.IsNaN(c.X) && (moved || jumped || float.IsNaN(s.LastX))) { s.LastX = c.X; s.LastZ = c.Z; }
            // Jerez 30.11. (mcknight): Nach einem Sprung beginnt die Prüfung auf Stillstand neu (neue Identitätsprüfung).
            if (jumped) { s.StopSince = s.CrawlSince = default(DateTime); s.StopFresh = s.CrawlFresh = 0; }
            // Sims ohne Weltposition (iRacing): Richtung aus der Streckenposition – rückwärts = Dreher, vorwärts = Lernprobe.
            bool noWorld = float.IsNaN(c.X);
            float step = float.IsNaN(c.LapDistance) || float.IsNaN(s.LastDist) ? 0 : c.LapDistance - s.LastDist;
            bool backwards = noWorld && step <= -.3f && step > -50;
            if (!float.IsNaN(c.LapDistance) && (!noWorld || Math.Abs(step) >= .3f || float.IsNaN(s.LastDist))) s.LastDist = c.LapDistance;
            if (moved) { s.DirX = hx; s.DirZ = hz; s.HasDir = true; }
            bool placeUnsure = DistanceJumps(s, c, now);

            CarMotion m;
            float v = float.IsNaN(c.Speed) ? -1 : c.Speed;
            if (c.InPit) m = CarMotion.InPit;
            else if (c.FinishStatus == 1) m = CarMotion.Finished;
            else if (c.FinishStatus >= 2) m = CarMotion.Retired;
            else if (!racing || v < 0) { m = CarMotion.Normal; s.StopSince = s.SlowSince = s.SpinSince = s.CrawlSince = default(DateTime); s.StopFresh = s.CrawlFresh = 0; }
            else
            {
                bool stopCond = v < StopMps, crawlCond = v <= CrawlMps;
                bool slowCond = !float.IsNaN(expected) && expected >= 20 && v < expected * .55f && expected - v > 12;
                bool spinCond = backwards && v > 2;
                if (s.HasDir && v > 2 && cell >= 0 && dirN[cell] >= ProfileMin)
                {
                    float rx = dirX[cell], rz = dirZ[cell], rl = (float)Math.Sqrt(rx * rx + rz * rz);
                    if (rl > .5f) spinCond = (s.DirX * rx + s.DirZ * rz) / rl < .34f; // mehr als ~70° quer zur Fahrtrichtung
                }
                // Rob 28.11. (iRacing Navarra): Abflüge sofort. Neben der Strecke und klar unter dem Feldtempo dieser Stelle ist
                // ein Abflug, auch wenn sich die Streckenposition nicht rückwärts bewegt (iRacing hat keine Weltposition).
                if (OffTrackSpin(c.OffTrack, v, expected)) spinCond = true;
                if (placeUnsure) spinCond = slowCond = false;
                if (stopCond && s.StopSince == default(DateTime)) { s.StopSince = s.StopLastFresh = now; s.StopFresh = 0; s.StopAnchorX = c.X; s.StopAnchorZ = c.Z; s.StopAnchorDist = c.LapDistance; }
                else if (!stopCond) { s.StopSince = default(DateTime); s.StopFresh = 0; }
                if (crawlCond && s.CrawlSince == default(DateTime)) { s.CrawlSince = s.CrawlLastFresh = now; s.CrawlFresh = 0; s.CrawlAnchorX = c.X; s.CrawlAnchorZ = c.Z; s.CrawlAnchorDist = c.LapDistance; }
                else if (!crawlCond) { s.CrawlSince = default(DateTime); s.CrawlFresh = 0; }
                bool freshCar = freshFrame && !c.Extrapolated;
                if (stopCond && freshCar) { s.StopFresh++; s.StopLastFresh = now; }
                if (crawlCond && freshCar) { s.CrawlFresh++; s.CrawlLastFresh = now; }
                s.SlowSince = slowCond ? (s.SlowSince == default(DateTime) ? now : s.SlowSince) : default(DateTime);
                s.SpinSince = spinCond ? (s.SpinSince == default(DateTime) ? now : s.SpinSince) : default(DateTime);
                // 0.43 (A1, Mastercode StoppedAcrossFreshFrames): Stillstand unter 2,5 m/s über 1 s oder Kriechen bis 5 m/s über 1,5 s,
                // jeweils über mindestens drei neue Messbilder und mit einer Ortsänderung, die zum niedrigen Tempo passt.
                bool stopped = s.StopSince != default(DateTime) && s.StopLastFresh - s.StopSince >= StopConfirm && s.StopFresh >= FreshFramesMin &&
                    DisplacementFits(Displacement(s.StopAnchorX, s.StopAnchorZ, s.StopAnchorDist, c), StopMps, (s.StopLastFresh - s.StopSince).TotalSeconds);
                bool crawling = s.CrawlSince != default(DateTime) && s.CrawlLastFresh - s.CrawlSince >= CrawlConfirm && s.CrawlFresh >= FreshFramesMin &&
                    DisplacementFits(Displacement(s.CrawlAnchorX, s.CrawlAnchorZ, s.CrawlAnchorDist, c), CrawlMps, (s.CrawlLastFresh - s.CrawlSince).TotalSeconds);
                if (stopped || crawling) m = CarMotion.Stopped;
                else if (s.SpinSince != default(DateTime) && now - s.SpinSince >= TimeSpan.FromMilliseconds(200)) m = CarMotion.Spun;
                else if (s.SlowSince != default(DateTime) && now - s.SlowSince >= TimeSpan.FromMilliseconds(400)) m = CarMotion.Slow;
                else m = CarMotion.Normal;
                // Ein Dreher bleibt zwei Sekunden lang ein Dreher, auch wenn der Wagen schon wieder gerade steht.
                if (m == CarMotion.Normal && !placeUnsure && s.Motion == CarMotion.Spun && now - s.MotionSince < TimeSpan.FromSeconds(2)) m = CarMotion.Spun;
            }
            if (m != s.Motion) { s.Motion = m; s.MotionSince = now; }

            // 0.43 (A1): Feldtempo nur aus sauberen Messwerten lernen. Der Tacho muss zum Streckenfortschritt passen (AMS2 nach
            // Quali-Ende: rückwärts laufender Streckenmeter oder Tacho 25 % über dem Fortschritt), der Streckenmeter darf nicht am
            // Rand kleben, und die Session muss laufen. Langsame Wagen zählen mit (sonst steigt eine Stelle nur noch, Imola 30.11.);
            // gedrehte und stehende nicht.
            bool clean = learnPhase && !placeUnsure && !c.InPit && cell >= 0 && v > 5 && !AtTrackEdge(c.LapDistance, length) && TachoFitsProgress(v, rate);
            if (clean && (m == CarMotion.Normal || m == CarMotion.Slow)) Learn(cell, c.Slot, c.CompletedLaps, v);
            if (clean && m == CarMotion.Normal)
            {
                if (moved)
                {
                    float px = dirN[cell] == 0 ? hx : dirX[cell] * .8f + hx * .2f, pz = dirN[cell] == 0 ? hz : dirZ[cell] * .8f + hz * .2f;
                    float pl = (float)Math.Sqrt(px * px + pz * pz);
                    if (pl > 1e-3f) { dirX[cell] = px / pl; dirZ[cell] = pz / pl; }
                    if (dirN[cell] < int.MaxValue) dirN[cell]++;
                }
                if (float.IsNaN(s.Top) || v > s.Top) { s.Top = v; s.TopAt = c.LapDistance; }
            }

            // Runde abgeschlossen: Zeit (auch gestrichen) merken.
            if (s.LastLaps >= 0 && c.CompletedLaps == s.LastLaps + 1)
            {
                float t = !float.IsNaN(c.LastLap) && c.LastLap > 0 ? c.LastLap : s.LastCurrent;
                if (!float.IsNaN(t) && t > 5 && t < 7200 && PlausibleLap(t, length))
                {
                    s.LastLap = t; s.LastLapValid = s.LastValid; s.Laps.Add(t);
                    if (s.Laps.Count > 8) s.Laps.RemoveAt(0);
                    if (float.IsNaN(s.FastestAny) || t < s.FastestAny) s.FastestAny = t;
                    if (s.LastValid) s.Valid.Add(t);
                    if (!s.LastValid) s.Struck.Add(t); else if (float.IsNaN(s.FastestValid) || t < s.FastestValid) s.FastestValid = t;
                }
            }
            s.LastLaps = c.CompletedLaps;
            if (!float.IsNaN(c.LapTimeCurrent) && c.LapTimeCurrent > 0) s.LastCurrent = c.LapTimeCurrent;
            s.LastValid = c.CurrentLapValid;

            bool pitZone = PitZone(s, c);
            var r = new FieldCarView
            {
                InPitZone = pitZone,
                Slot = c.Slot, Name = c.Name, ClassId = c.ClassId, Place = c.Place, PlaceClass = c.PlaceClass, CompletedLaps = c.CompletedLaps,
                IsPlayer = c.IsPlayer, InPit = c.InPit, LapDistance = c.LapDistance, Speed = c.Speed, ExpectedSpeed = expected, OffTrack = c.OffTrack,
                Motion = m, MotionSinceUtc = s.MotionSince, TopSpeed = s.Top, TopSpeedAtM = s.TopAt, BestLap = c.IsPlayer ? OwnBest(c.BestLap, OwnFastestValid(s), s.Struck.Concat(ownStruck).ToList()) : c.BestLap,
                LastLap = s.LastLap, LastLapValid = s.LastLapValid && !(c.IsPlayer && ownStruck.Any(t => Same(t, s.LastLap))), FastestAnyLap = s.FastestAny, LapsTimed = s.Laps.Count,
                DataUtc = s.DataUtc, Extrapolated = c.Extrapolated, EstTime = c.EstTime, FastRepairsUsed = c.FastRepairsUsed
            };
            if (!float.IsNaN(c.SplitBest1) || !float.IsNaN(c.SplitBest2) || !float.IsNaN(c.SplitBest3))
            {
                r.BestS1 = c.SplitBest1; r.BestS2 = c.SplitBest2; r.BestS3 = c.SplitBest3;
            }
            else
            {
                if (!float.IsNaN(c.BestS1) && c.BestS1 > 0) r.BestS1 = c.BestS1;
                if (!float.IsNaN(c.BestS12) && c.BestS12 > 0 && !float.IsNaN(r.BestS1)) r.BestS2 = c.BestS12 - c.BestS1;
                if (!float.IsNaN(c.BestLap) && c.BestLap > 0 && !float.IsNaN(c.BestS12) && c.BestS12 > 0) r.BestS3 = c.BestLap - c.BestS12;
            }
            return r;
        }

        /// <summary>
        /// 0.56 (RaceRoom Daytona 26.12.): „Dreher direkt vor dir, Vorsicht!“ – Kistanov fuhr mit 50 m/s im Infield, und RaceRoom ordnete ihn nach seinem
        /// Abflug abwechselnd zwei Streckenteilen zu: Der Streckenmeter sprang um 1.200 m, der Wagen bewegte sich 24 m. Springt der Streckenmeter
        /// weiter, als der Wagen gefahren ist, weiß niemand, wo auf der Strecke er ist; Fahrtrichtung und Feldtempo der Stelle gelten dann nicht.
        /// </summary>
        private bool DistanceJumps(CarState s, FieldCarFrame c, DateTime now)
        {
            if (!float.IsNaN(c.X) && !float.IsNaN(c.LapDistance))
            {
                if (!float.IsNaN(s.JumpX) && !float.IsNaN(length) && length > 0)
                {
                    float dx = c.X - s.JumpX, dz = c.Z - s.JumpZ, run = Math.Abs(c.LapDistance - s.JumpDist);
                    if (run > length / 2) run = length - run;
                    if (run > (float)Math.Sqrt(dx * dx + dz * dz) + JumpM) s.DistJumpUtc = now;
                }
                s.JumpX = c.X; s.JumpZ = c.Z; s.JumpDist = c.LapDistance;
            }
            return s.DistJumpUtc != default(DateTime) && now >= s.DistJumpUtc && now - s.DistJumpUtc < JumpHold;
        }
        internal const float JumpM = 60f;
        internal static readonly TimeSpan JumpHold = TimeSpan.FromSeconds(5);

        private readonly List<float> ownStruck = new List<float>();
        private static bool Same(float a, float b) => Math.Abs(a - b) < .0015f;

        /// <summary>
        /// 0.56 (RaceRoom Daytona 26.12.): Mik sagte „1:49,043 ohne Wertung“, die Bilanz „Deine beste: 1:49,043“. RaceRoom meldete die Runde bis zur Linie als
        /// gültig und strich sie erst mit dem Ergebnis. Was die Rundenerfassung als gestrichen kennt, gilt auch hier.
        /// </summary>
        internal void OwnLapStruck(float seconds)
        {
            if (!(seconds > 0)) return;
            lock (gate) if (!ownStruck.Any(t => Same(t, seconds))) ownStruck.Add(seconds);
        }

        private float OwnFastestValid(CarState s) => ownStruck.Count == 0 ? s.FastestValid : s.Valid.Where(t => !ownStruck.Any(x => Same(x, t))).DefaultIfEmpty(float.NaN).Min();

        /// <summary>
        /// RaceRoom Mantorp 23.12.: Mik sagte „49,310, aber gestrichen“, die Bilanz nannte 49,310 als Robs beste – RaceRoom führt im Rennen
        /// auch gestrichene Runden als Bestzeit. Ist die gemeldete Bestzeit eine gestrichene Runde, gilt Robs schnellste gültige.
        /// </summary>
        internal static float OwnBest(float reported, float fastestValid, IReadOnlyCollection<float> struck)
        {
            if (float.IsNaN(reported) || reported <= 0 || !struck.Any(t => Math.Abs(t - reported) < .0015f)) return reported;
            return fastestValid <= reported + .0015f ? reported : fastestValid;
        }

        private static long PitKey(int ix, int iz) => ((long)ix << 32) ^ (uint)iz;

        /// <summary>
        /// 0.46 (Rob 04.12.: „Die Warnung kommt, wenn wir an der Boxengasse vorbeifahren und jemand im Pitstop ist“): Wo ein Wagen mit
        /// Box-Status fährt, wird die Weltposition als Boxenzone gemerkt (auch die Strecke zwischen zwei Bildern). Ein Wagen in der
        /// Boxenzone oder direkt daneben (Boxenplatz) ist nie langsam oder stehend auf der Strecke. Sims ohne Weltposition (iRacing)
        /// haben einen zuverlässigen Box-Status (CarIdxOnPitRoad).
        /// </summary>
        private bool PitZone(CarState s, FieldCarFrame c)
        {
            if (float.IsNaN(c.X) || float.IsNaN(c.Z)) { s.PitX = s.PitZ = float.NaN; return c.InPit; }
            if (c.InPit)
            {
                float fx = s.PitX, fz = s.PitZ;
                float dx = float.IsNaN(fx) ? 0 : c.X - fx, dz = float.IsNaN(fz) ? 0 : c.Z - fz;
                float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                int steps = float.IsNaN(fx) || dist > 60f ? 0 : (int)(dist / 2f);
                for (int k = 0; k <= steps && pitCells.Count < 200000; k++)
                {
                    float t = steps == 0 ? 1f : k / (float)steps;
                    float px = float.IsNaN(fx) || steps == 0 ? c.X : fx + dx * t, pz = float.IsNaN(fz) || steps == 0 ? c.Z : fz + dz * t;
                    pitCells.Add(PitKey((int)Math.Floor(px / PitCellM), (int)Math.Floor(pz / PitCellM)));
                }
                s.PitX = c.X; s.PitZ = c.Z;
                return true;
            }
            s.PitX = s.PitZ = float.NaN;
            int cx = (int)Math.Floor(c.X / PitCellM), cz = (int)Math.Floor(c.Z / PitCellM);
            for (int ix = -1; ix <= 1; ix++)
                for (int iz = -1; iz <= 1; iz++)
                    if (pitCells.Contains(PitKey(cx + ix, cz + iz))) return true;
            return false;
        }

        /// <summary>Zeit, die das Feld von Streckenmeter a bis b (vorwärts, über die Ziellinie hinweg) braucht.</summary>
        internal float TravelSeconds(float a, float b)
        {
            if (float.IsNaN(a) || float.IsNaN(b) || count.Length == 0 || float.IsNaN(length) || length <= 0) return float.NaN;
            float dist = b - a; if (dist < 0) dist += length;
            float fallback = FallbackSpeed();
            double t = 0; float pos = a, left = dist;
            int guard = count.Length + 2;
            while (left > 1e-3f && guard-- > 0)
            {
                int cell = Cell(pos % length);
                float cellEnd = (cell + 1) * CellM;
                float step = Math.Min(left, Math.Max(.01f, cellEnd - pos % length));
                float sp = Expected(cell);
                t += step / (float.IsNaN(sp) || sp < 5 ? fallback : sp);
                pos += step; left -= step;
                if (pos >= length) pos -= length;
            }
            return (float)t;
        }

        private float FallbackSpeed()
        {
            float sum = 0; int n = 0;
            for (int i = 0; i < count.Length; i++) if (count[i] >= ProfileMin) { sum += speed[i]; n++; }
            return n > 0 ? Math.Max(10, sum / n) : 40f;
        }

        private float LapSeconds() => float.IsNaN(length) ? float.NaN : TravelSeconds(0, length - .01f);

        private void Relate(FieldCarView p, List<FieldCarView> all)
        {
            if (float.IsNaN(length) || length <= 0 || float.IsNaN(p.LapDistance)) return;
            double pProg = p.CompletedLaps + p.LapDistance / length;
            foreach (var c in all)
            {
                if (c.IsPlayer) { c.GapM = 0; c.GapS = 0; continue; }
                if (float.IsNaN(c.LapDistance)) continue;
                float d = c.LapDistance - p.LapDistance;
                if (d > length / 2) d -= length; else if (d <= -length / 2) d += length;
                c.GapM = d;
                c.GapS = d >= 0 ? TravelSeconds(p.LapDistance, c.LapDistance) : -TravelSeconds(c.LapDistance, p.LapDistance);
                double cProg = c.CompletedLaps + c.LapDistance / length;
                c.LapDelta = (int)Math.Round(cProg - pProg - d / length);
            }
        }

        private float PaceOf(FieldCarView c)
        {
            CarState s;
            if (cars.TryGetValue(c.Slot, out s) && s.Laps.Count > 0)
            {
                // 0.48 (LMU 05.12.): Nach Reparaturstopp (196 s) und Durchfahrt galt der Median der letzten drei Runden als Tempo –
                // „noch zwei Runden“ statt drei. Box-, Unfall- und Strafrunden (über 107 % der schnellsten) zählen nicht.
                float fastest = s.Laps.Where(x => x > 0).DefaultIfEmpty(float.NaN).Min();
                if (!float.IsNaN(c.BestLap) && c.BestLap > 0 && (float.IsNaN(fastest) || c.BestLap < fastest)) fastest = c.BestLap;
                var clean = s.Laps.Where(x => x > 0 && (float.IsNaN(fastest) || x <= fastest * 1.07f)).ToList();
                if (clean.Count == 0) return !float.IsNaN(fastest) ? fastest : s.Laps[s.Laps.Count - 1];
                var recent = clean.Skip(Math.Max(0, clean.Count - 3)).OrderBy(x => x).ToList();
                return recent[recent.Count / 2];
            }
            if (!float.IsNaN(c.BestLap) && c.BestLap > 0) return c.BestLap;
            float lap = LapSeconds();
            return Coverage() > .5f ? lap : float.NaN;
        }

        private float ToLine(FieldCarView c, float pace)
        {
            if (float.IsNaN(c.LapDistance) || float.IsNaN(length) || length <= 0) return float.NaN;
            return pace * Math.Max(0, 1 - c.LapDistance / length);
        }

        /// <summary>
        /// Restrunden für Rob inklusive der laufenden. Zeitsession: Fällt die Uhr auf null, ist die laufende Runde die letzte
        /// (im Rennen: die, in der Rob nach dem Führenden die Linie kreuzt). Rennen nach Runden: bis der Führende fertig ist.
        /// </summary>
        /// <summary>Spielraum, in dem eine Linienankunft vor oder nach Ablauf der Uhr nicht sicher vorherzusagen ist (Sekunden).</summary>
        internal const float FinishMarginS = 4f;

        private int LapsLeft(FieldView v, out bool uncertain)
        {
            uncertain = false;
            var p = v.Player;
            if (p == null || float.IsNaN(length)) return -1;
            if (p.Motion == CarMotion.Finished) return 0;
            bool race = v.Session == FieldSession.Race;
            // 0.48 (LMU 05.12., 17:57:21): Nach der Zielflagge des Führenden stand „noch 2“ – die laufende Runde ist dann die letzte.
            if (race && v.Phase == FieldPhase.Checkered) return 1;
            if (v.TimedSession && !float.IsNaN(v.TimeRemaining) && v.TimeRemaining <= 0)
            {
                if (lapsAtTimeZero < 0) lapsAtTimeZero = p.CompletedLaps;
                if (p.CompletedLaps > lapsAtTimeZero && !race) return 0;
            }
            else lapsAtTimeZero = leaderLapsAtTimeZero = -1;
            float pp = PaceOf(p);
            if (float.IsNaN(pp) || pp <= 0) return -1;
            float tp = ToLine(p, pp);
            if (float.IsNaN(tp)) return -1;
            double finishAt;
            if (race)
            {
                var leader = v.Cars.Where(c => c.Place == 1).FirstOrDefault();
                if (leader == null) return -1;
                if (leader.Motion == CarMotion.Finished) return 1;
                float lp = leader.IsPlayer ? pp : PaceOf(leader);
                if (float.IsNaN(lp) || lp <= 0) return -1;
                float tl = ToLine(leader, lp);
                if (v.TimedSession && !float.IsNaN(v.TimeRemaining))
                {
                    int k = v.TimeRemaining <= tl ? 0 : (int)Math.Ceiling((v.TimeRemaining - tl) / lp);
                    finishAt = tl + k * lp;
                    // 0.54.2 (AMS2 Donington 25.12., 10 Minuten plus eine Runde): „Vorletzte Runde“ und „letzte Runde“ kamen je eine Runde zu
                    // früh. Zusatzrunden fährt der Führende voll, nachdem er nach Ablauf der Uhr über die Linie gekommen ist.
                    if (v.TimeRemaining <= 0 && leaderLapsAtTimeZero < 0) leaderLapsAtTimeZero = leader.CompletedLaps;
                    int sinceZero = v.TimeRemaining > 0 ? 0 : Math.Max(0, leader.CompletedLaps - leaderLapsAtTimeZero);
                    finishAt += Math.Max(0, v.ExtraLaps - sinceZero) * lp;
                    // Kommt der Führende nur knapp vor oder nach Ablauf der Uhr an die Linie, kann es eine Runde mehr oder weniger sein.
                    if (v.TimeRemaining > 0 && Math.Abs(v.TimeRemaining - (tl + Math.Max(0, k - 1) * lp)) < FinishMarginS) uncertain = true;
                    if (v.TimeRemaining > 0 && Math.Abs(tl + k * lp - v.TimeRemaining) < FinishMarginS) uncertain = true;
                }
                else if (v.LapsSession && v.SessionLaps > 0)
                {
                    int remaining = v.SessionLaps - leader.CompletedLaps; // inkl. laufender Runde
                    if (remaining <= 0) return 1;
                    finishAt = tl + (remaining - 1) * lp;
                }
                else return -1;
                if (leader.IsPlayer) return (int)Math.Round((finishAt - tp) / pp) + 1;
                // Rob kreuzt nach dem Führenden: erste Linie bei oder nach finishAt.
                int j = finishAt <= tp ? 0 : (int)Math.Ceiling((finishAt - tp) / pp - 1e-6);
                // Rob und der Führende kommen fast gleichzeitig an die Linie: wer zuerst, ist nicht sicher.
                double nearest = tp + j * pp;
                if (Math.Abs(nearest - finishAt) < FinishMarginS || j > 0 && Math.Abs(tp + (j - 1) * pp - finishAt) < FinishMarginS) uncertain = true;
                return j + 1;
            }
            if (v.TimedSession && !float.IsNaN(v.TimeRemaining))
            {
                if (v.TimeRemaining <= 0) return 1;
                int j = v.TimeRemaining <= tp ? 0 : (int)Math.Ceiling((v.TimeRemaining - tp) / pp - 1e-6);
                double line = tp + Math.Max(0, j - 1) * pp;
                if (Math.Abs(line - v.TimeRemaining) < FinishMarginS || Math.Abs(tp + j * pp - v.TimeRemaining) < FinishMarginS) uncertain = true;
                return j + 1;
            }
            if (v.LapsSession && v.SessionLaps > 0) return Math.Max(0, v.SessionLaps - p.CompletedLaps);
            return -1;
        }
    }
}
