using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Renningenieur liest den Verkehr (Rob 16.11.2026: „neue Phrasen gegründet auf Verkehr, Stand, Ereignisse“). Läuft Rob im Rennen
    /// auf einen Überrundeten auf (gleiche Strecke, mindestens eine Runde zurück, räumlich bestätigt), sagt Ben das 3 bis 10 Sekunden
    /// vorher – und ordnet es ein: Ist ein Klassengegner dicht hinter dir, nicht hängen bleiben; ist einer dicht vor dir, kann es die
    /// Chance sein. Je Überrundetem höchstens einmal pro Minute, insgesamt höchstens alle 25 Sekunden.
    /// </summary>
    internal sealed class BackmarkerWatch
    {
        private int session = int.MinValue, variant;
        private readonly Dictionary<string, DateTime> reported = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private DateTime lastCall = DateTime.MinValue;
        private ObservedRaceCall call;
        // RaceRoom Salzburg 24.11.: Alvaro Garcia (zwei Runden zurück) fuhr neun Minuten lang konstant 5 bis 7 s vor Rob und wurde
        // sechsmal „in etwa 10 Sekunden bist du dran“ angesagt: Die Momentan-Annäherung in einer Bremszone reichte. Jetzt zählt die
        // gemessene Annäherung über mehrere Sekunden.
        private readonly Dictionary<string, List<KeyValuePair<DateTime, double>>> gaps = new Dictionary<string, List<KeyValuePair<DateTime, double>>>(StringComparer.Ordinal);
        internal static readonly TimeSpan ClosingWindow = TimeSpan.FromSeconds(6);
        internal static readonly TimeSpan RepeatPerCar = TimeSpan.FromSeconds(150);
        internal const float MinimumClosingMps = 3f;

        internal void Reset() { session = int.MinValue; reported.Clear(); gaps.Clear(); lastCall = DateTime.MinValue; call = null; }

        /// <summary>Gemessene mittlere Annäherung (m/s) an einen Wagen über das Fenster; null, wenn noch zu wenig Verlauf.</summary>
        internal double? SustainedClosing(string key, double gapNow, DateTime now)
        {
            if (!gaps.TryGetValue(key, out var list)) gaps[key] = list = new List<KeyValuePair<DateTime, double>>();
            list.Add(new KeyValuePair<DateTime, double>(now, gapNow));
            list.RemoveAll(p => now - p.Key > ClosingWindow + TimeSpan.FromSeconds(2) || p.Key > now);
            var first = list[0];
            double span = (now - first.Key).TotalSeconds;
            if (span < ClosingWindow.TotalSeconds * .75) return null;
            return (first.Value - gapNow) / span;
        }

        /// <summary>Text je nach Lage: Gegner dicht hinten (Verteidigen), dicht vorne (Chance) oder frei.</summary>
        internal static string Compose(double seconds, string backmarker, float gapAhead, string frontName, float gapBehind, string rearName, int variant)
        {
            string when = RadioLanguage.Num((float)Math.Round(seconds), "0");
            string who = string.IsNullOrWhiteSpace(backmarker) ? "" : RadioLanguage.Format("backmarker_watch.that_s", backmarker);
            string lead = RadioVariants.At(variant / 4,
                RadioLanguage.Format("backmarker_watch.lapped_car_ahead_you_ll_be", when, who),
                RadioLanguage.Format("backmarker_watch.backmarker_a_lap_down_you_re", when, who),
                RadioLanguage.Format("backmarker_watch.traffic_ahead_backmarker_in_around_seconds", when, who),
                RadioLanguage.Format("backmarker_watch.backmarker_coming_up_in_seconds", when, who),
                    RadioLanguage.Format("backmarker_watch.backmarker_coming_up_about_seconds", when, who),
                    RadioLanguage.Format("backmarker_watch.lapped_car_in_sight_roughly_seconds", when, who));
            if (gapBehind > 0 && gapBehind < 2f)
            {
                string r = string.IsNullOrWhiteSpace(rearName) ? RadioLanguage.Get("backmarker_watch.the_car_behind") : rearName;
                string g = GermanRadioText.Interval(gapBehind);
                return lead + " " + RadioVariants.At(variant,
                    RadioLanguage.Format("backmarker_watch.is_behind_so_get_by_cleanly", Cap(r), g),
                    RadioLanguage.Format("backmarker_watch.show_early_where_you_want_to", r, g),
                    RadioLanguage.Format("backmarker_watch.don_t_get_stuck_behind_him", r, g),
                    RadioLanguage.Format("backmarker_watch.get_by_decisively_is_behind_waiting", r, g),
                        RadioLanguage.Format("backmarker_watch.get_past_the_backmarker_quickly_is", r, g),
                        RadioLanguage.Format("backmarker_watch.no_time_lost_in_traffic_follows", r, g));
            }
            if (gapAhead > 0 && gapAhead < 1.5f)
            {
                string f = string.IsNullOrWhiteSpace(frontName) ? RadioLanguage.Get("backmarker_watch.the_car_ahead") : frontName;
                return lead + " " + RadioVariants.At(variant,
                    RadioLanguage.Format("backmarker_watch.that_could_be_your_chance_on", f),
                    RadioLanguage.Format("backmarker_watch.whoever_handles_traffic_better_gains_time", f),
                    RadioLanguage.Format("backmarker_watch.traffic_is_opportunity_if_gets_held", f),
                    RadioLanguage.Format("backmarker_watch.stay_with_him_can_lose_time", f),
                        RadioLanguage.Format("backmarker_watch.in_traffic_the_gap_to_can", f),
                        RadioLanguage.Format("backmarker_watch.watch_where_loses_time_and_use", f));
            }
            return lead + " " + RadioVariants.At(variant,
                RadioLanguage.Get("backmarker_watch.show_early_where_you_want_to_2"),
                RadioLanguage.Get("backmarker_watch.pass_calmly_no_risk"),
                RadioLanguage.Get("backmarker_watch.clean_pass_on_the_straight_not"),
                RadioLanguage.Get("backmarker_watch.patience_he_ll_make_room_for"),
                RadioLanguage.Get("backmarker_watch.clear_line_then_past"),
                RadioLanguage.Get("backmarker_watch.take_your_time_the_right_moment"));
        }

        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        internal void Observe(GameStateData gs, TrackPositionSnapshot track, RaceSituation mind, bool names, string frontName, string rearName, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            // LMU 18.11.: „Überrundeter vorne …“ kurz vor der Boxeneinfahrt nach angemeldetem Stopp – „die Ansage war unnötig“.
            if (s.SessionPhase != SessionPhase.Green || s.CompletedLaps < 1 || gs.PitData.InPitlane || PitDamageWatch.HeadingToPits(gs) || track == null || now < track.Utc ||
                now - track.Utc > TimeSpan.FromSeconds(1)) return;
            var closing = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var c in track.Cars)
            {
                if (c == null || c.InPits || c.IsSafetyCar || !c.SpatiallyConsistent || !c.LapOffset.HasValue || c.LapOffset.Value > -1 ||
                    !c.RouteGapM.HasValue || c.RouteGapM.Value < 0 || c.RouteGapM.Value > 1500) continue;
                string id = c.NativeIdentity ?? c.Key;
                var mps = SustainedClosing(id, c.RouteGapM.Value, now);
                if (mps.HasValue) closing[id] = mps.Value;
            }
            foreach (var stale in gaps.Where(p => p.Value.Count == 0 || now - p.Value[p.Value.Count - 1].Key > TimeSpan.FromSeconds(10)).Select(p => p.Key).ToList()) gaps.Remove(stale);
            if (now - lastCall < TimeSpan.FromSeconds(25) || call != null && call.IsValid(gs, now)) return;
            var candidate = track.Cars.Where(c => c != null && !c.InPits && !c.IsSafetyCar && c.SpatiallyConsistent && c.LapOffset.HasValue && c.LapOffset.Value <= -1 &&
                    c.RouteGapM.HasValue && c.RouteGapM.Value >= 60 && c.RouteGapM.Value <= 450 && c.ClosingMps.HasValue && c.ClosingMps.Value > MinimumClosingMps &&
                    closing.TryGetValue(c.NativeIdentity ?? c.Key, out var sustained) && sustained > MinimumClosingMps)
                .Select(c => new { Car = c, Seconds = c.RouteGapM.Value / closing[c.NativeIdentity ?? c.Key] })
                .Where(x => x.Seconds >= 3 && x.Seconds <= 12)
                .OrderBy(x => x.Seconds).FirstOrDefault();
            if (candidate == null) return;
            string key = candidate.Car.NativeIdentity ?? candidate.Car.Key;
            if (reported.TryGetValue(key, out var last) && now - last < RepeatPerCar) return;
            reported[key] = now; lastCall = now;
            float ahead = mind != null && mind.Fresh(now) ? mind.GapAhead : -1, behind = mind != null && mind.Fresh(now) ? mind.GapBehind : -1;
            string text = Compose(candidate.Seconds, names ? candidate.Car.Name : null, ahead, frontName, behind, rearName, variant++);
            call = new ObservedRaceCall
            {
                Topic = "traffic-backmarker", Text = text, Evidence = "lapped_car_ahead_route_gap_and_closing_speed", Member = TeamMember.Ben, Priority = 5,
                Position = -1, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(4),
                AdditionalValidity = live => !live.PitData.InPitlane && !PitDamageWatch.HeadingToPits(live)
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
