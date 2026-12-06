using System;
using System.Collections.Generic;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// „Zu dicht“ vor Bremszonen (0.50, Suzuka 06.12.): Zwei der drei 4x-Kontakte waren Auffahrunfälle. Rob folgte der KI in
    /// Bremszonen und langsamen Kurven auf 4 bis 9 m; die KI bremst dort früher. Fährt Rob im Rennen länger als
    /// <see cref="Sustain"/> dichter als <see cref="CloseMetres"/> hinter einem Auto und kommt ein gelernter Bremspunkt mit
    /// deutlicher Verzögerung in 1,5 bis 4 Sekunden, sagt Sara kurz „Luft lassen“. Nebeneinander (unter <see cref="BesideMetres"/>)
    /// ist Sache des Spotters. Höchstens alle <see cref="MinSpacing"/>, je Kurve höchstens alle <see cref="PerCorner"/>.
    /// </summary>
    internal sealed class CloseFollowWatch
    {
        internal const float CloseMetres = 11f, BesideMetres = 5f, MinSpeedKmh = 70f;
        internal const float MinLeadS = 1.5f, MaxLeadS = 4f;
        internal static readonly TimeSpan Sustain = TimeSpan.FromSeconds(1);
        internal static readonly TimeSpan MinSpacing = TimeSpan.FromSeconds(30);
        internal static readonly TimeSpan PerCorner = TimeSpan.FromSeconds(90);

        private int session = int.MinValue, variant;
        private DateTime closeSince = DateTime.MinValue, lastWarn = DateTime.MinValue;
        private readonly Dictionary<string, DateTime> cornerWarned = new Dictionary<string, DateTime>();

        internal void Reset() { session = int.MinValue; closeSince = lastWarn = DateTime.MinValue; cornerWarned.Clear(); }

        /// <summary>Abstand zum nächsten Auto vor Rob auf der Strecke (Mittelpunkte, Meter), NaN ohne Auto in 200 m.</summary>
        internal static float GapAheadMetres(GameStateData gs)
        {
            float track = gs.SessionData.TrackDefinition?.trackLength ?? 0, mine = gs.PositionAndMotionData.DistanceRoundTrack;
            if (gs.OpponentData == null || track <= 100 || mine < 0) return float.NaN;
            float best = float.NaN;
            foreach (var op in gs.OpponentData.Values)
            {
                if (op == null || op.InPits || !op.IsActive) continue;
                float d = op.DistanceRoundTrack - mine;
                if (d < 0) d += track;
                if (d <= 0 || d > 200) continue;
                if (float.IsNaN(best) || d < best) best = d;
            }
            return best;
        }

        /// <summary>Prüft pro Tick. Liefert den Funkspruch, wenn jetzt gewarnt werden soll, sonst null.</summary>
        internal string Observe(GameStateData gs, CornerCoach corners, DateTime now, bool overlap)
        {
            if (gs == null) return null;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            float speed = gs.PositionAndMotionData.CarSpeed;
            bool racing = s.SessionType == SessionType.Race && s.SessionPhase == SessionPhase.Green && !gs.PitData.InPitlane &&
                speed * 3.6f >= MinSpeedKmh;
            float gap = racing ? GapAheadMetres(gs) : float.NaN;
            return Decide(racing && !overlap, gap, speed, gs.PositionAndMotionData.DistanceRoundTrack, corners, now);
        }

        /// <summary>Kern ohne Spielzustand (für Tests).</summary>
        internal string Decide(bool eligible, float gapM, float speedMs, float distance, CornerCoach corners, DateTime now)
        {
            if (!eligible || float.IsNaN(gapM) || gapM < BesideMetres || gapM > CloseMetres) { closeSince = DateTime.MinValue; return null; }
            if (closeSince == DateTime.MinValue) closeSince = now;
            if (now - closeSince < Sustain) return null;
            if (lastWarn != DateTime.MinValue && now - lastWarn < MinSpacing) return null;
            if (corners == null || !corners.BrakePointAhead(distance, speedMs, MinLeadS, MaxLeadS, out string corner, out _)) return null;
            string key = corner ?? "";
            if (cornerWarned.TryGetValue(key, out var at) && now - at < PerCorner) return null;
            cornerWarned[key] = now; lastWarn = now;
            return Text(corner, variant++);
        }

        internal static string Text(string corner, int variant)
        {
            bool named = !string.IsNullOrWhiteSpace(corner);
            string before = named ? RadioLanguage.T(" vor " + corner, " into " + corner, " antes de " + corner) : "";
            return RadioVariants.At(variant,
                RadioLanguage.T("Zu dicht" + before + ", Luft lassen!", "Too close" + before + ", leave a gap!", "¡Demasiado cerca" + before + ", deja aire!"),
                RadioLanguage.T("Abstand! Er bremst früher" + before + ".", "Gap! He brakes earlier" + before + ".", "¡Distancia! Él frena antes" + before + "."),
                RadioLanguage.T("Halbe Wagenlänge Luft" + before + "!", "Half a car length" + before + "!", "¡Media longitud de aire" + before + "!"),
                RadioLanguage.T("Vorsicht, nicht auffahren" + before + "!", "Careful, don't run into him" + before + "!", "¡Cuidado, no le toques" + before + "!"),
                RadioLanguage.T("Luft lassen" + before + ", nur innen angreifen.", "Leave a gap" + before + ", attack only on the inside.", "Deja aire" + before + ", ataca solo por dentro."),
                RadioLanguage.T("Zu nah dran" + before + ". Etwas früher bremsen.", "Too close" + before + ". Brake a bit earlier.", "Muy pegado" + before + ". Frena un poco antes."));
        }
    }
}
