using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace CrewChiefV4.AiTeam.Field
{
    /// <summary>
    /// Liest das Feld 20-mal pro Sekunde direkt aus der Sim in einem eigenen Hintergrundfaden und hält das
    /// <see cref="FieldPicture"/> aktuell – auch im Boxenmenü, bevor Crew Chief einen Spielzustand liefert.
    /// Läuft, solange Crew Chief das Spiel liest (<see cref="Ensure"/>), und beendet sich 15 s nach dem letzten Aufruf.
    /// </summary>
    internal static class FieldService
    {
        internal const int IntervalMs = 50;
        private static readonly object gate = new object();
        private static Thread thread;
        private static GameEnum wanted = GameEnum.NONE;
        private static long lastEnsure;
        private static volatile string status = "aus";

        internal static string Status => status;
        /// <summary>Empfänger für jedes neue Lagebild (im Lagebild-Faden aufgerufen, muss schnell zurückkehren).</summary>
        internal static Action<FieldView> ViewSink;
        internal static FieldPicture Picture => FieldPicture.Shared;

        /// <summary>Aktuelles Lagebild, wenn es höchstens <paramref name="maxAgeSeconds"/> alt ist; sonst null.</summary>
        internal static FieldView Fresh(double maxAgeSeconds = 1.0)
        {
            var v = FieldPicture.Shared.Current;
            return v != null && v.Fresh(DateTime.UtcNow, maxAgeSeconds) ? v : null;
        }

        internal static bool Supports(GameEnum game) => game == GameEnum.RACE_ROOM || game == GameEnum.AMS2 || game == GameEnum.LMU ||
            game == GameEnum.ASSETTO_32BIT || game == GameEnum.ASSETTO_64BIT || game == GameEnum.ASSETTO_128CARS || game == GameEnum.IRACING ||
            game == GameEnum.ASSETTO_EVO;

        internal static IFieldSource Create(GameEnum game)
        {
            switch (game)
            {
                case GameEnum.RACE_ROOM: return new R3EFieldSource();
                case GameEnum.AMS2: return new AMS2FieldSource();
                case GameEnum.LMU: return new LMUFieldSource();
                case GameEnum.ASSETTO_32BIT: case GameEnum.ASSETTO_64BIT: case GameEnum.ASSETTO_128CARS: return new ACFieldSource();
                case GameEnum.IRACING: return new IRacingFieldSource();
                case GameEnum.ASSETTO_EVO: return new ACEFieldSource();
                default: return null;
            }
        }

        /// <summary>Von Crew Chiefs Lese-Schleife aufgerufen, solange ein Spiel gelesen wird.</summary>
        internal static void Ensure(GameEnum game)
        {
            if (!Supports(game)) return;
            Interlocked.Exchange(ref lastEnsure, Stopwatch.GetTimestamp());
            lock (gate)
            {
                wanted = game;
                if (thread != null && thread.IsAlive) return;
                thread = new Thread(Run) { IsBackground = true, Name = "RRCA Lagebild 20 Hz", Priority = ThreadPriority.AboveNormal };
                thread.Start();
            }
        }

        /// <summary>Gemessene Rate neuer Bilder der Sim (Bilder mit neuer Sim-Zeit je Sekunde), NaN = noch nicht gemessen.</summary>
        internal static double MeasuredHz => Volatile.Read(ref measuredHz);
        /// <summary>Sim, für die <see cref="MeasuredHz"/> gilt (Name der Quelle).</summary>
        internal static string MeasuredSim => Volatile.Read(ref measuredSim);
        /// <summary>Fehler im Lesetakt seit dem Start (ein Fehler beendet den Faden nicht mehr).</summary>
        internal static int Errors => Volatile.Read(ref errors);
        /// <summary>Takte, die wegen Verspätung übersprungen wurden.</summary>
        internal static int Overruns => Volatile.Read(ref overruns);
        private static double measuredHz = double.NaN;
        private static string measuredSim;
        private static int errors, overruns;

        /// <summary>Zählt neue Bilder (neue Sim-Zeit bzw. veränderte Positionen) und rechnet sie in Hz um.</summary>
        internal sealed class RateMeter
        {
            private readonly TimeSpan window;
            private DateTime windowStart = DateTime.MinValue;
            private int fresh;
            private double lastSimTime = double.NaN;
            private float lastX = float.NaN, lastDist = float.NaN;
            internal double Hz { get; private set; } = double.NaN;
            internal RateMeter(double windowSeconds = 2) { window = TimeSpan.FromSeconds(windowSeconds); }

            /// <summary>Ein gelesenes Bild melden; true, wenn es neue Daten enthielt.</summary>
            internal bool Observe(FieldFrame f, DateTime now)
            {
                if (windowStart == DateTime.MinValue || now < windowStart) { windowStart = now; fresh = 0; }
                var p = f.Player ?? (f.Cars.Length > 0 ? f.Cars[0] : null);
                bool isNew;
                if (!double.IsNaN(f.SimTime) && f.SimTime > 0) isNew = f.SimTime != lastSimTime;
                else isNew = p != null && (!Same(p.X, lastX) || !Same(p.LapDistance, lastDist));
                lastSimTime = f.SimTime;
                if (p != null) { lastX = p.X; lastDist = p.LapDistance; }
                if (isNew) fresh++;
                if (now - windowStart >= window)
                {
                    Hz = Math.Round(fresh / (now - windowStart).TotalSeconds, 1);
                    windowStart = now; fresh = 0;
                }
                return isNew;
            }

            private static bool Same(float a, float b) => float.IsNaN(a) && float.IsNaN(b) || a == b;
        }

        /// <summary>
        /// Fester Takt: Der nächste Lesezeitpunkt liegt immer ein Intervall nach dem geplanten letzten, nicht nach dem Ende der
        /// Arbeit (kein Wandern). Wer mehr als ein Intervall zu spät ist, springt auf den nächsten Takt und zählt einen Überlauf.
        /// </summary>
        internal static long NextDue(long due, long now, long interval, out bool overrun)
        {
            due += interval;
            overrun = false;
            if (now - due >= interval)
            {
                long behind = (now - due) / interval;
                due += behind * interval;
                overrun = true;
            }
            return due;
        }

        private static void Run()
        {
            IFieldSource source = null;
            GameEnum sourceGame = GameEnum.NONE;
            var frame = new FieldFrame();
            var rate = new RateMeter();
            DateTime lastNative = DateTime.MinValue, lastRelative = DateTime.MinValue;
            long interval = Stopwatch.Frequency * IntervalMs / 1000, due = Stopwatch.GetTimestamp();
            int consecutive = 0;
            try
            {
                while (true)
                {
                    long idle = (Stopwatch.GetTimestamp() - Interlocked.Read(ref lastEnsure)) / Stopwatch.Frequency;
                    if (idle > 15) break;
                    GameEnum want;
                    lock (gate) want = wanted;
                    try
                    {
                        if (source == null || sourceGame != want)
                        {
                            source?.Dispose();
                            sourceGame = want; source = Create(want); frame = new FieldFrame(); rate = new RateMeter();
                            if (source == null) { Thread.Sleep(1000); due = Stopwatch.GetTimestamp(); continue; }
                        }
                        if (!source.IsOpen && !source.Open()) { status = "wartet auf " + source.Name; Thread.Sleep(2000); due = Stopwatch.GetTimestamp(); continue; }
                        DateTime now = DateTime.UtcNow;
                        if (source.Read(frame, now))
                        {
                            rate.Observe(frame, now);
                            if (!double.IsNaN(rate.Hz)) { Volatile.Write(ref measuredHz, rate.Hz); Volatile.Write(ref measuredSim, source.Name); }
                            var view = FieldPicture.Shared.Observe(frame, rate.Hz);
                            try { ViewSink?.Invoke(view); } catch (Exception) { }
                            status = source.Name + " · " + view.Cars.Count + " Wagen · " + (view.LayoutVerified ? "geprüft" : "Layout ungeprüft") +
                                (double.IsNaN(rate.Hz) ? "" : " · " + rate.Hz.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " Hz") +
                                (Errors > 0 ? " · " + Errors + " Fehler" : "");
                            if (LiveDiagnostics.Enabled)
                            {
                                if (now - lastNative >= TimeSpan.FromSeconds(2)) { lastNative = now; EmitNative(view); }
                                if (view.Player != null && !view.InMenus && now - lastRelative >= TimeSpan.FromMilliseconds(500)) { lastRelative = now; EmitRelative(view); }
                            }
                        }
                        consecutive = 0;
                    }
                    catch (Exception e)
                    {
                        // Ein Fehler kostet einen Takt, nicht den Faden. Nach drei Fehlern in Folge wird die Quelle neu geöffnet.
                        Interlocked.Increment(ref errors);
                        status = "Fehler · " + e.GetType().Name + " · " + Errors;
                        if (++consecutive >= 3) { try { source?.Dispose(); } catch (Exception) { } source = null; consecutive = 0; }
                    }
                    bool late;
                    due = NextDue(due, Stopwatch.GetTimestamp(), interval, out late);
                    if (late) Interlocked.Increment(ref overruns);
                    long wait = (due - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency;
                    if (wait > 0) Thread.Sleep((int)Math.Min(wait, IntervalMs));
                }
            }
            catch (Exception e) { status = "Fehler · " + e.GetType().Name; }
            finally
            {
                source?.Dispose();
                lock (gate) { if (thread == Thread.CurrentThread) thread = null; }
                if (!status.StartsWith("Fehler", StringComparison.Ordinal)) status = "aus";
            }
        }

        private static void EmitNative(FieldView v)
        {
            var p = v.Player;
            LiveDiagnostics.Emit("field.native", LiveDiagnostics.Data("sim", v.Sim, "track", v.Track, "layout", v.Layout, "length_m", v.TrackLength,
                "session", v.Session.ToString(), "phase", v.Phase.ToString(), "in_menus", v.InMenus, "in_garage", v.PlayerInGarage, "paused", v.Paused,
                "timed", v.TimedSession, "time_left_s", v.TimeRemaining, "duration_s", v.TimeDuration, "session_laps", v.SessionLaps,
                "race_minutes", v.RaceMinutes, "race_laps", v.RaceLaps, "num_cars", v.NumCars, "listed_cars", v.Cars.Count, "max_place", v.MaxPlace,
                "player_place", p == null ? -1 : p.Place, "player_laps_left", v.PlayerLapsLeft, "laps_left_uncertain", v.PlayerLapsLeftUncertain, "give_back", v.PositionsToGiveBack,
                "layout_verified", v.LayoutVerified, "profile_coverage", v.ProfileCoverage,
                "moving", v.Cars.Count(c => c.Motion == CarMotion.Slow || c.Motion == CarMotion.Stopped || c.Motion == CarMotion.Spun)));
        }

        private static string Row(FieldCarView c) => c.Name + "|" + Math.Round(c.GapS, 2) + "s|" + Math.Round(c.GapM) + "m|" + c.Motion + "|" + c.LapDelta + (c.OffTrack ? "|off" : "") +
            (float.IsNaN(c.EstTime) ? "" : "|est=" + Math.Round(c.EstTime, 2).ToString(System.Globalization.CultureInfo.InvariantCulture)) +
            (c.FastRepairsUsed > 0 ? "|fr=" + c.FastRepairsUsed : "") +
            (c.Motion == CarMotion.Slow || c.Motion == CarMotion.Stopped || c.Motion == CarMotion.Spun ? "|" + Math.Round(c.Speed) + "/" + Math.Round(c.ExpectedSpeed) + "|since_ms=" +
                (c.MotionSinceUtc == default(DateTime) ? -1 : (int)(DateTime.UtcNow - c.MotionSinceUtc).TotalMilliseconds) : "");

        private static void EmitRelative(FieldView v)
        {
            LiveDiagnostics.Emit("field.relative", LiveDiagnostics.Data("ahead", string.Join("; ", v.Ahead(3).Select(Row)),
                "behind", string.Join("; ", v.Behind(3).Select(Row)), "player_dist_m", v.Player.LapDistance, "player_speed", v.Player.Speed,
                "player_est_s", float.IsNaN(v.Player.EstTime) ? (object)null : Math.Round(v.Player.EstTime, 2),
                "hazards", string.Join("; ", v.Cars.Where(c => c.Motion == CarMotion.Slow || c.Motion == CarMotion.Stopped || c.Motion == CarMotion.Spun)
                    .Select(Row).Take(6))));
        }
    }
}
