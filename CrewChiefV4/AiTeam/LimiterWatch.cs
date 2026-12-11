using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// „Begrenzer an!“ auf der Strecke (0.50, Suzuka 06.12.): In Runde 6 war der Boxenbegrenzer 0,6 s auf der Zielgeraden aktiv,
    /// vermutlich ein versehentlicher Tastendruck (−6 km/h). Crew Chief warnt nur nach der Boxenausfahrt; das bleibt bei Crew
    /// Chief (Out-Lap wird hier ausgelassen). Bleibt der Begrenzer außerhalb der Boxengasse und ohne Anfahrt zur Box länger als
    /// <see cref="Sustain"/> an, kommt sofort „Begrenzer an!“. War er schon wieder aus, bevor die Warnung lief, sagt Mik danach
    /// kurz, wo es war, damit Rob die Tastenbelegung prüfen kann.
    /// </summary>
    internal sealed class LimiterWatch
    {
        internal static readonly TimeSpan Sustain = TimeSpan.FromSeconds(.4);
        internal static readonly TimeSpan MinBlip = TimeSpan.FromSeconds(.25);
        internal const float MinSpeedKmh = 40f;

        internal enum Result { None, Warn, Blip }

        private int session = int.MinValue, variant, blipVariant;
        private DateTime since = DateTime.MinValue;
        private bool warned;
        private float startDistance = float.NaN;
        private int startLap = -1;
        /// <summary>Wurde die laufende Warnung schon abgespielt (vom Funk gesetzt)?</summary>
        internal bool Delivered;

        internal float LastBlipSeconds { get; private set; }
        internal float LastBlipDistance { get; private set; } = float.NaN;
        internal int LastBlipLap { get; private set; } = -1;

        internal void Reset() { session = int.MinValue; since = DateTime.MinValue; warned = Delivered = false; startDistance = float.NaN; startLap = -1; }

        /// <summary>Begrenzer aktiv, wo er nichts zu suchen hat (Strecke, nicht Boxengasse, keine Out-Lap, keine Anfahrt zur Box).</summary>
        internal static bool OnTrack(GameStateData gs)
        {
            var p = gs.PitData;
            // 0.53.3 (iRacing Summit Point 12.12.): Mit Reparaturflagge rollte Rob mit dem Wrack zur Box, Begrenzer schon drin.
            // „Limiter drin, raus damit!“ kam vor der Antwort auf „Das Auto ist Schrott, ich komm rein.“ – auf dem Weg zur
            // Pflichtreparatur ist der Begrenzer richtig.
            if (gs.PenaltiesData.HasMeatballFlag || gs.CarDamageData.RepairFlag) return false;
            return p.limiterStatus == PitData.LimiterStatus.ACTIVE && !p.InPitlane && !p.OnOutLap && !p.IsApproachingPitlane && !p.IsAtPitExit &&
                gs.PositionAndMotionData.CarSpeed * 3.6f >= MinSpeedKmh &&
                (gs.SessionData.SessionPhase == SessionPhase.Green || gs.SessionData.SessionPhase == SessionPhase.FullCourseYellow);
        }

        internal Result Observe(GameStateData gs, DateTime now)
        {
            if (gs == null) return Result.None;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            return Step(OnTrack(gs), now, gs.PositionAndMotionData.DistanceRoundTrack, s.CompletedLaps + 1);
        }

        /// <summary>Kern ohne Spielzustand (für Tests).</summary>
        internal Result Step(bool active, DateTime now, float distance, int lap)
        {
            if (active)
            {
                if (since == DateTime.MinValue) { since = now; warned = Delivered = false; startDistance = distance; startLap = lap; }
                if (!warned && now - since >= Sustain) { warned = true; return Result.Warn; }
                return Result.None;
            }
            if (since == DateTime.MinValue) return Result.None;
            var length = now - since;
            bool spoken = Delivered;
            since = DateTime.MinValue;
            if (length < MinBlip || spoken) return Result.None;
            LastBlipSeconds = (float)length.TotalSeconds; LastBlipDistance = startDistance; LastBlipLap = startLap;
            return Result.Blip;
        }

        internal string WarnText() => RadioVariants.At(variant++,
            RadioLanguage.Get("limiter_watch.limiter_on"),
            RadioLanguage.Get("limiter_watch.pit_limiter_is_on_switch_it"),
            RadioLanguage.Get("limiter_watch.careful_limiter"),
            RadioLanguage.Get("limiter_watch.limiter_engaged_get_it_off"),
            RadioLanguage.Get("limiter_watch.limiter_you_re_losing_speed"));

        internal string BlipText(string corner)
        {
            string secs = RadioLanguage.Num(LastBlipSeconds, "0.0");
            string where = string.IsNullOrWhiteSpace(corner) ? "" : RadioLanguage.Format("limiter_watch.at", corner);
            return RadioVariants.At(blipVariant++,
                RadioLanguage.Format("limiter_watch.the_pit_limiter_was_on_briefly", where, secs),
                RadioLanguage.Format("limiter_watch.caught_the_limiter_briefly_seconds_is", where, secs),
                RadioLanguage.Format("limiter_watch.for_info_limiter_active_for_seconds", secs, where),
                RadioLanguage.Format("limiter_watch.the_limiter_was_just_on_for", secs, where));
        }
    }
}
