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
            RadioLanguage.T("Begrenzer an!", "Limiter on!", "¡Limitador puesto!"),
            RadioLanguage.T("Boxenbegrenzer ist an, aus damit!", "Pit limiter is on, switch it off!", "¡El limitador está puesto, quítalo!"),
            RadioLanguage.T("Achtung, Begrenzer!", "Careful, limiter!", "¡Ojo, limitador!"),
            RadioLanguage.T("Limiter drin, raus damit!", "Limiter engaged, get it off!", "¡Limitador activo, quítalo!"),
            RadioLanguage.T("Begrenzer! Du verlierst Tempo.", "Limiter! You're losing speed.", "¡Limitador! Estás perdiendo velocidad."));

        internal string BlipText(string corner)
        {
            string secs = RadioLanguage.Num(LastBlipSeconds, "0.0");
            string where = string.IsNullOrWhiteSpace(corner) ? "" : RadioLanguage.T(" bei " + corner, " at " + corner, " en " + corner);
            return RadioVariants.At(blipVariant++,
                RadioLanguage.T("Eben war kurz der Boxenbegrenzer an" + where + ", rund " + secs + " Sekunden. Prüf mal die Tastenbelegung.",
                    "The pit limiter was on briefly" + where + ", about " + secs + " seconds. Check your button mapping.",
                    "El limitador estuvo puesto un momento" + where + ", unos " + secs + " segundos. Revisa la asignación del botón."),
                RadioLanguage.T("Kurz den Begrenzer erwischt" + where + ", " + secs + " Sekunden. Liegt die Taste zu nah an einer anderen?",
                    "Caught the limiter briefly" + where + ", " + secs + " seconds. Is that button too close to another one?",
                    "Tocaste el limitador" + where + ", " + secs + " segundos. ¿Está ese botón muy cerca de otro?"),
                RadioLanguage.T("Zur Info: Begrenzer " + secs + " Sekunden aktiv" + where + ". Vermutlich aus Versehen gedrückt.",
                    "For info: limiter active for " + secs + " seconds" + where + ". Probably pressed by accident.",
                    "Para que lo sepas: limitador activo " + secs + " segundos" + where + ". Seguramente sin querer."),
                RadioLanguage.T("Der Begrenzer war gerade " + secs + " Sekunden an" + where + ". Kostet Tempo, achte auf die Taste.",
                    "The limiter was just on for " + secs + " seconds" + where + ". That costs speed, mind that button.",
                    "El limitador estuvo " + secs + " segundos puesto" + where + ". Cuesta velocidad, ojo con el botón."));
        }
    }
}
