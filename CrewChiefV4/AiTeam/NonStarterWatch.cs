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
                RadioLanguage.T("Im Rennen sind damit " + count + " Autos.", "That makes " + count + " cars in the race.", "Así que hay " + count + " coches en carrera."),
                RadioLanguage.T("Es fahren also " + count + " Autos.", "So " + count + " cars are racing.", "Corren " + count + " coches."),
                RadioLanguage.T("Damit sind " + count + " Autos unterwegs.", "So " + count + " cars are out there.", "Así que hay " + count + " coches en pista."),
                RadioLanguage.T("Das Feld hat also " + count + " Autos.", "The field is " + count + " cars.", "El pelotón es de " + count + " coches."));
            if (names.Count == 0) return null;
            string list = names.Count == 1 ? names[0] :
                string.Join(", ", names.Take(names.Count - 1)) + RadioLanguage.T(" und ", " and ", " y ") + names[names.Count - 1];
            bool one = names.Count == 1;
            return RadioVariants.At(variant,
                RadioLanguage.T("Nicht gestartet: " + list + ".", "Did not start: " + list + ".", "No salieron: " + list + "."),
                RadioLanguage.T(list + (one ? " ist" : " sind") + " nicht gestartet.", list + " didn't start.", list + (one ? " no salió." : " no salieron.")),
                RadioLanguage.T("Zur Info: " + list + (one ? " ist" : " sind") + " gar nicht losgefahren.", "For info: " + list + " never got going.", "Para que lo sepas: " + list + (one ? " no llegó a salir." : " no llegaron a salir.")),
                RadioLanguage.T("Am Start gefehlt " + (one ? "hat " : "haben ") + list + ".", "Missing from the start: " + list + ".", "Faltaron en la salida: " + list + ".")) + tail;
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
                RadioLanguage.T((dns.Count == 1 ? "Ein Fahrer ist" : dns.Count + " Fahrer sind") + " nicht gestartet.",
                    (dns.Count == 1 ? "One driver" : dns.Count + " drivers") + " did not start.",
                    (dns.Count == 1 ? "Un piloto no salió." : dns.Count + " pilotos no salieron.")) +
                (running > 1 ? RadioLanguage.T(" Im Rennen sind " + running + " Autos.", " " + running + " cars in the race.", " Hay " + running + " coches en carrera.") : "");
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
