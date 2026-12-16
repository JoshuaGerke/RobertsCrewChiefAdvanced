using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// 0.49 (iRacing Road America 06.12.): Kostas Doulakis und Adam Urbanski sind nie gestartet. Die Crew sagte nichts dazu, und Ben
    /// begrüßte mit „Startplatz 8 von 14“, obwohl nur 12 fuhren. Robs Regel: Ausfälle im ganzen Feld immer mit Namen.
    /// Vor dem Start lässt sich das nicht sagen (beim Einreihen stehen in iRacing noch viele Wagen „nicht in der Welt“). Deshalb:
    /// 45 s nach Grün, wer sich in diesem Rennen nie bewegt hat und keinen Platz auf der Strecke hat, ist nicht gestartet –
    /// einmal, mit Namen und der echten Zahl der Autos im Rennen. Ben sagt es, wenn Luft ist.
    /// </summary>
    internal sealed class NonStarterWatch
    {
        internal static readonly TimeSpan After = TimeSpan.FromSeconds(45), Latest = TimeSpan.FromMinutes(5);
        internal const float MovingMps = 3f;

        private int session = int.MinValue;
        private DateTime greenUtc = DateTime.MinValue;
        private bool done;
        private readonly HashSet<string> moved = new HashSet<string>();
        private ObservedRaceCall call;

        internal void Reset() { session = int.MinValue; greenUtc = DateTime.MinValue; done = false; moved.Clear(); call = null; }

        /// <summary>Nicht gestartet: aktiv gemeldet, im Rennen nie gefahren, keine Runde, kein Platz auf der Strecke (Garage, nicht in der Welt).</summary>
        internal static List<OpponentData> NonStarters(GameStateData gs, ICollection<string> moved)
        {
            var active = gs.OpponentData.Where(p => p.Value != null && p.Value.IsActive).ToList();
            var parked = TrackAwareness.ParkedOffTrack(active);
            return active.Where(p => parked.Contains(p.Key) && !moved.Contains(p.Key) && p.Value.CompletedLaps <= 0 &&
                !TrackCarPosition.IsSafetyCarName(p.Value.DriverRawName)).Select(p => p.Value).ToList();
        }

        internal static string Compose(IList<string> names, int running, int variant)
        {
            string count = running > 1 ? running.ToString(RadioLanguage.Culture) : null;
            string tail = count == null ? "" : " " + RadioVariants.At(variant,
                RadioLanguage.Format("non_starter_watch.that_makes_cars_in_the_race", count),
                RadioLanguage.Format("non_starter_watch.so_cars_are_racing", count),
                RadioLanguage.Format("non_starter_watch.so_cars_are_out_there", count),
                RadioLanguage.Format("non_starter_watch.the_field_is_cars", count));
            if (names.Count == 0) return null;
            string list = names.Count == 1 ? names[0] :
                string.Join(", ", names.Take(names.Count - 1)) + RadioLanguage.Get("top_speed_watch.and") + names[names.Count - 1];
            bool one = names.Count == 1;
            return RadioVariants.At(variant,
                RadioLanguage.Format("non_starter_watch.did_not_start", list),
                RadioLanguage.Format(one ? "non_starter_watch.did_not_start_alt1_single" : "non_starter_watch.did_not_start_alt1_plural", list),
                RadioLanguage.Format(one ? "non_starter_watch.did_not_start_alt2_single" : "non_starter_watch.did_not_start_alt2_plural", list),
                RadioLanguage.Format(one ? "non_starter_watch.did_not_start_alt3_single" : "non_starter_watch.did_not_start_alt3_plural", list)) + tail;
        }

        internal void Observe(GameStateData gs, bool names, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            foreach (var p in gs.OpponentData)
                if (p.Value != null && p.Value.IsActive && !p.Value.NotInWorld && p.Value.Speed > MovingMps) moved.Add(p.Key);
            if (done || s.SessionPhase != SessionPhase.Green) return;
            if (greenUtc == DateTime.MinValue) { greenUtc = now; return; }
            if (now - greenUtc < After) return;
            if (now - greenUtc > Latest) { done = true; return; }
            done = true;
            var dns = NonStarters(gs, moved);
            if (dns.Count == 0) return;
            int running = gs.OpponentData.Values.Count(o => o != null && o.IsActive) + 1 - dns.Count;
            var spoken = names ? dns.Where(o => o.CanUseName).Select(o => RadioPhraseCatalog.SafeRivalName(o.DriverRawName)).Where(n => !string.IsNullOrWhiteSpace(n)).ToList() : new List<string>();
            string text = spoken.Count == dns.Count ? Compose(spoken, running, dns.Count) :
                (dns.Count == 1 ? RadioLanguage.Get("non_starter_watch.one_driver_did_not_start") : RadioLanguage.Format("non_starter_watch.drivers_did_not_start", dns.Count)) +
                (running > 1 ? RadioLanguage.Format("non_starter_watch.cars_in_the_race", running) : "");
            call = new ObservedRaceCall
            {
                Topic = "field-dns", Text = text, Member = TeamMember.Ben, Priority = 3, Position = -1,
                Evidence = "never_moved_and_off_track;count=" + dns.Count + ";running=" + running,
                SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(90),
                AdditionalValidity = live => !live.PitData.InPitlane
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || call == null || !benEnabled) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
