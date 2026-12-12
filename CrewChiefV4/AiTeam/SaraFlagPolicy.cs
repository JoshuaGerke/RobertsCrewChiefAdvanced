using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Rob, 23.11.2026: „Sara meldet kein Gelb mehr ab sofort! Sie meldet nur, wenn vor uns ein langsamer Fahrer ist, jemand steht
    /// oder ein Unfall voraus ist. Nicht, wenn jemand kurz die Strecke verlässt. Alle anderen sicherheitsrelevanten Infos meldet
    /// sie weiter unverzüglich, z. B. in allen Sims Full Course Yellow und Safety Car.“
    /// Im Monza-Rennen am 22.11. kamen von Saras 36 Funksprüchen 26 nur zu gewöhnlichem Gelb oder „Gelb aufgehoben“.
    /// Gilt für alle Sims: die Flaggen aus dem Spielstand (FlagWatch) und die Gelb-/Grün-Meldungen der Rennleitung.
    /// Erkannt und in der Rennchronik festgehalten wird Gelb weiterhin – nur der Funk entfällt.
    /// </summary>
    /// <summary>
    /// Schwere Kontakte und Einschläge anderer Fahrer (LMU-Ergebnisstrom). Sie werden nicht gesprochen (Rob 24.11.: „nicht jeden
    /// Kontakt“), machen aber aus einem stehenden oder gedrehten Wagen voraus einen Unfall.
    /// </summary>
    internal static class FieldImpacts
    {
        /// <summary>Ab dieser Stärke zählt ein Kontakt zwischen zwei Autos bzw. ein Einschlag als Unfall (Algarve: 80–2100 bzw. bis 8000).</summary>
        internal const double CarImpact = 500, ObjectImpact = 1500;
        internal static readonly TimeSpan Window = TimeSpan.FromSeconds(30);
        private static readonly System.Collections.Generic.Dictionary<string, DateTime> recent =
            new System.Collections.Generic.Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        internal static string Key(string rawName)
        {
            string spoken = RadioPhraseCatalog.SafeRivalName(rawName);
            return string.IsNullOrWhiteSpace(spoken) ? null : RaceTrafficWatch.NameClipText(spoken);
        }

        internal static void Note(string rawName, double severity, bool withObject, DateTime now)
        {
            if (double.IsNaN(severity) || severity < (withObject ? ObjectImpact : CarImpact)) return;
            string key = Key(rawName);
            if (key == null) return;
            lock (recent)
            {
                if (recent.Count > 64) recent.Clear();
                recent[key] = now;
            }
        }

        /// <summary>Hatte der Wagen hinter diesem Namensclip („Das ist …“) eben einen schweren Kontakt?</summary>
        internal static bool Recent(string nameClip, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(nameClip)) return false;
            lock (recent) return recent.TryGetValue(nameClip, out var at) && now >= at && now - at <= Window;
        }

        internal static void Reset() { lock (recent) recent.Clear(); }
    }

    internal static class SaraFlagPolicy
    {
        /// <summary>Gewöhnliches Gelb am Funk (Sektor, lokal, doppelt, aufgehoben). Rob: aus.</summary>
        internal static bool PlainYellowRadio = false;

        /// <summary>„Unfall voraus“ nur, wenn ein Wagen so nah voraus wirklich steht, sich gedreht hat oder fast steht.</summary>
        internal const float IncidentAheadM = 400f;
        /// <summary>Ohne Lagebild: so langsam (m/s, etwa 30 km/h) muss ein Wagen bis 300 m voraus sein.</summary>
        internal const float CrawlingMps = 8f;

        /// <summary>Gewöhnliches Gelb oder das Ende davon (Spielflagge oder Rennleitung).</summary>
        internal static bool IsPlainYellow(string topic)
        {
            string t = topic ?? "";
            // FlagWatch: 0 lokales Gelb, 1 Gelb aufgehoben, 2 Sektor-Gelb, 3 Doppelt Gelb.
            if (t == "warning-flag-0" || t == "warning-flag-1" || t == "warning-flag-2" || t == "warning-flag-3") return true;
            return t.StartsWith("warning-rc-yellow-", StringComparison.Ordinal) || t.StartsWith("warning-rc-dyellow-", StringComparison.Ordinal) ||
                t.StartsWith("warning-rc-green-", StringComparison.Ordinal);
        }

        /// <summary>Darf Sara diese Flaggen-/Gefahrenmeldung sprechen? Sonst nennt reason den Grund.</summary>
        internal static bool Allows(string topic, GameStateData gs, FieldView view, DateTime now, out string reason)
        {
            reason = null;
            if (IsPlainYellow(topic) && !PlainYellowRadio) { reason = "rob_no_plain_yellow"; return false; }
            // FlagWatch 8 „Unfall voraus!“ kommt aus der Unfall-Entfernung des Spiels – die steht auch, wenn jemand nur kurz neben
            // die Strecke fährt und weiterfährt. Gesprochen wird es nur mit einem stehenden, gedrehten oder fast stehenden Wagen voraus.
            if (topic == "warning-flag-8" && !IncidentConfirmed(gs, view, now)) { reason = "incident_without_stopped_car_ahead"; return false; }
            return true;
        }

        /// <summary>
        /// Rob 24.11. (LMU Algarve): „Sara muss nicht jeden Kontakt der anderen melden, nur Unfälle, Dreher, langsame Fahrzeuge.
        /// Kurz mit Gelb ankündigen: ‚Gelb – vorne ist ein Unfall – Fahrername‘, ‚Gelb – vorne steht ein Wagen‘.“ Saras
        /// Gefahrenmeldungen voraus bekommen einen kurzen Auftakt: „Gelb!“, wenn die Sim Gelb zeigt, „Unfall“, wenn der Wagen
        /// eben einen schweren Kontakt oder Einschlag hatte. Der Name folgt wie bisher am Ende. Gewöhnliches Gelb ohne Gefahr und
        /// Kontakte anderer bleiben stumm.
        /// </summary>
        internal static bool HazardLeadTopic(string topic) =>
            topic == "warning-hazard-far" || topic == "race-hazard-ahead";

        /// <summary>Audit 25.11. (Astra 2 x 1,5 s): Gefahr voraus wartet nicht auf neu erzeugte Clips für Auftakt oder Namen.
        /// Fehlt einer, geht der Kernspruch sofort raus und der Clip wird für das nächste Mal erzeugt.</summary>
        internal static bool NoRenderWait(string topic) => HazardLeadTopic(topic) ||
            (topic ?? "").StartsWith("race-hazard", StringComparison.Ordinal) || (topic ?? "").StartsWith("warning-hazard", StringComparison.Ordinal);

        internal static string HazardLead(string topic, GameStateData gs, string nameClip, DateTime now)
        {
            if (!HazardLeadTopic(topic)) return null;
            bool yellow = YellowAheadWatch.SimShowsYellow(gs);
            bool crash = FieldImpacts.Recent(nameClip, now);
            return HazardLead(yellow, crash);
        }

        internal static string[] LeadOptions(bool yellow, bool crash)
        {
            if (crash && yellow)
                return new[] {
                    RadioLanguage.Get("sara_flag_policy.yellow_there_s_a_crash_ahead"),
                    RadioLanguage.Get("sara_flag_policy.yellow_accident_ahead"),
                    RadioLanguage.Get("sara_flag_policy.yellow_there_s_been_a_crash"),
                    RadioLanguage.Get("sara_flag_policy.careful_yellow_crash_ahead"),
                    RadioLanguage.Get("sara_flag_policy.yellow_flag_accident_ahead"),
                    RadioLanguage.Get("sara_flag_policy.yellow_crash_in_front"),
                    RadioLanguage.Get("sara_flag_policy.yellow_somebody_s_crashed_up_ahead"),
                    RadioLanguage.Get("sara_flag_policy.yellow_careful_incident") };
            if (crash)
                return new[] {
                    RadioLanguage.Get("sara_flag_policy.there_s_a_crash_ahead"),
                    RadioLanguage.Get("sara_flag_policy.accident_ahead_of_you"),
                    RadioLanguage.Get("sara_flag_policy.there_s_been_a_crash_up"),
                    RadioLanguage.Get("sara_flag_policy.careful_crash_ahead"),
                    RadioLanguage.Get("sara_flag_policy.watch_out_accident_ahead"),
                    RadioLanguage.Get("sara_flag_policy.crash_in_front_careful"),
                    RadioLanguage.Get("sara_flag_policy.something_s_happened_up_ahead"),
                    RadioLanguage.Get("sara_flag_policy.heads_up_someone_s_hit_it") };
            if (yellow)
                return new[] {
                    RadioLanguage.Get("sara_flag_policy.yellow"),
                    RadioLanguage.Get("sara_flag_policy.yellow_ahead"),
                    RadioLanguage.Get("sara_flag_policy.careful_yellow"),
                    RadioLanguage.Get("sara_flag_policy.yellow_flag"),
                    RadioLanguage.Get("sara_flag_policy.yellow_yellow"),
                    RadioLanguage.Get("sara_flag_policy.yellow_heads_up"),
                    RadioLanguage.Get("sara_flag_policy.yellow_up_ahead"),
                    RadioLanguage.Get("sara_flag_policy.watch_it_yellow") };
            return new string[0];
        }

        internal static string HazardLead(bool yellow, bool crash)
        {
            var options = LeadOptions(yellow, crash);
            return options.Length == 0 ? null : RadioVariants.Pick("hazard-lead-" + (yellow ? "y" : "") + (crash ? "c" : ""), options);
        }

        /// <summary>Alle Auftakte in der aktuellen Sprache (zum Vorbereiten in Saras Stimme).</summary>
        internal static IEnumerable<string> HazardLeadPhrases =>
            LeadOptions(true, true).Concat(LeadOptions(false, true)).Concat(LeadOptions(true, false));

        /// <summary>RaceRoom Road America 02.12. (21:39:10): „Vorne Unfall“ verworfen, obwohl Carlo Logi 15 m vor Rob mit 23,7 m/s
        /// (Rob 33,5 m/s) aus dem Dreher kam. Ein deutlich langsamer Wagen dicht voraus bestätigt den Unfall auch.</summary>
        internal const float SlowAheadM = 150f;
        internal static bool SlowAhead(FieldCarView c, float ownSpeed)
        {
            if (c.Motion == CarMotion.Slow) return true;
            float reference = c.ExpectedSpeed >= 20 ? c.ExpectedSpeed : c.GapM <= 60 ? ownSpeed : float.NaN;
            return !float.IsNaN(reference) && !float.IsNaN(c.Speed) && c.Speed >= 0 && c.Speed < .75f * reference && reference - c.Speed > 6;
        }

        /// <summary>„Unfall voraus“ ohne bestätigten Wagen wartet bis zu 4 s auf das Lagebild, statt sofort zu entfallen.</summary>
        internal static bool AwaitsConfirmation(string topic, string reason, DateTime detectedUtc, DateTime now) =>
            topic == "warning-flag-8" && reason == "incident_without_stopped_car_ahead" && detectedUtc != DateTime.MinValue &&
            now >= detectedUtc && now - detectedUtc < TimeSpan.FromSeconds(4);

        /// <summary>Steht, dreht oder schleicht ein Wagen kurz vor Rob?</summary>
        internal static bool IncidentConfirmed(GameStateData gs, FieldView view, DateTime now)
        {
            if (view != null && view.Cars != null && view.Fresh(now, 2))
            {
                float ownSpeed = gs != null ? gs.PositionAndMotionData.CarSpeed : view.Player != null ? view.Player.Speed : float.NaN;
                return view.Cars.Any(c => c != null && !c.IsPlayer && !c.InPit && !(c.InPitZone && c.Motion != CarMotion.Spun) &&
                    !float.IsNaN(c.GapM) && c.GapM > 0 &&
                    ((c.Motion == CarMotion.Stopped || c.Motion == CarMotion.Spun) && c.GapM <= IncidentAheadM || c.GapM <= SlowAheadM && SlowAhead(c, ownSpeed)));
            }
            if (gs == null || gs.OpponentData == null || gs.SessionData.TrackDefinition == null) return false;
            float length = gs.SessionData.TrackDefinition.trackLength, own = gs.PositionAndMotionData.DistanceRoundTrack;
            if (!(length > 100) || float.IsNaN(own)) return false;
            var offTrack = TrackAwareness.ParkedOffTrack(gs.OpponentData.ToList());
            foreach (var pair in gs.OpponentData)
            {
                var o = pair.Value;
                if (o == null || !o.IsActive || o.InPits || offTrack.Contains(pair.Key) || !(o.Speed >= 0) || o.Speed > CrawlingMps) continue;
                float gap = ((o.DistanceRoundTrack - own) % length + length) % length;
                if (gap >= 5 && gap <= 300) return true;
            }
            return false;
        }
    }
}
