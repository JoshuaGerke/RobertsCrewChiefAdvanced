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
        private string callKey;
        // RaceRoom Salzburg 24.11.: Alvaro Garcia (zwei Runden zurück) fuhr neun Minuten lang konstant 5 bis 7 s vor Rob und wurde
        // sechsmal „in etwa 10 Sekunden bist du dran“ angesagt: Die Momentan-Annäherung in einer Bremszone reichte. Jetzt zählt die
        // gemessene Annäherung über mehrere Sekunden.
        private readonly Dictionary<string, List<KeyValuePair<DateTime, double>>> gaps = new Dictionary<string, List<KeyValuePair<DateTime, double>>>(StringComparer.Ordinal);
        internal static readonly TimeSpan ClosingWindow = TimeSpan.FromSeconds(6);
        internal static readonly TimeSpan RepeatPerCar = TimeSpan.FromSeconds(150);
        internal const float MinimumClosingMps = 3f;

        internal void Reset() { session = int.MinValue; reported.Clear(); gaps.Clear(); lastCall = DateTime.MinValue; call = null; traffic = null; }

        /// <summary>
        /// 0.54: Letztes Streckenbild mit der gemessenen Annäherung, unveränderlich. Der Funk liest es kurz vor dem Sprechen (anderer Thread).
        /// Mantorp 21.12., 20:45: „Ah GUN lauert 0,2 Sekunden hinter dir“, er lag da längst 4,5 s voraus; zwei von elf Ansagen kamen erst,
        /// als der Überrundete schon hinter Rob war.
        /// </summary>
        private sealed class Traffic { public DateTime Utc; public TrackPositionSnapshot Track; public Dictionary<string, double> Closing; }
        private volatile Traffic traffic;
        /// <summary>So viel Zeit muss beim Sprechen noch bleiben, sonst ist Rob schon dran.</summary>
        internal const double MinimumSeconds = 2;
        /// <summary>So weit darf die genannte Zeit beim Sprechen danebenliegen.</summary>
        internal const double SpokenTolerance = 3;

        /// <summary>Sekunden bis zu diesem Überrundeten nach dem letzten Streckenbild; null = vorbei, in der Box oder keine Annäherung mehr.</summary>
        internal double? SecondsTo(string key, DateTime now)
        {
            var seen = traffic;
            if (seen == null || now < seen.Utc || now - seen.Utc > TimeSpan.FromSeconds(1.5)) return null;
            var car = seen.Track.Cars.FirstOrDefault(c => c != null && (c.NativeIdentity ?? c.Key) == key);
            if (car == null || car.InPits || !car.LapOffset.HasValue || car.LapOffset.Value > -1 || !car.RouteGapM.HasValue || car.RouteGapM.Value <= 0 ||
                car.RouteGapM.Value > 600 || !seen.Closing.TryGetValue(key, out var mps) || mps <= MinimumClosingMps) return null;
            return car.RouteGapM.Value / mps;
        }

        /// <summary>Ansage mit den Werten von jetzt; null, wenn der Überrundete kein Thema mehr ist.</summary>
        private string Refresh(ObservedRaceCall spoken, string key, string name, int chosen, RaceDataContext ctx)
        {
            var seconds = SecondsTo(key, ctx.NowUtc);
            if (!seconds.HasValue || seconds.Value < MinimumSeconds || seconds.Value > 15) return null;
            var front = RaceDataTools.Neighbour(ctx.GameState, true); var rear = RaceDataTools.Neighbour(ctx.GameState, false);
            float ahead = LiveGap(ctx, front, true), behind = LiveGap(ctx, rear, false);
            // Der genannte Gegner gehört zur Aussage: Die Meldung gilt nur, solange er es noch ist und sein Abstand stimmt.
            if (behind > 0 && behind < 2f) spoken.IncludeNeighbour(ctx, false, false);
            spoken.SpokenSeconds = seconds.Value; spoken.SpokenSecondsUtc = ctx.NowUtc;
            return Compose(seconds.Value, ctx.SendDriverNames ? name : null, ahead, SafeName(ctx, front), behind, SafeName(ctx, rear), chosen);
        }

        private static float LiveGap(RaceDataContext ctx, OpponentData car, bool ahead)
        {
            if (car == null) return -1;
            var gap = RaceDataTools.ReadGap(ctx, car, ahead);
            return gap.IsRaceGap ? gap.Seconds : -1;
        }

        private static string SafeName(RaceDataContext ctx, OpponentData car) =>
            ctx.SendDriverNames && car != null && car.CanUseName ? RadioPhraseCatalog.SafeRivalName(car.DriverRawName) : null;

        /// <summary>Stimmt die genannte Zeit noch? Vor dem Auffrischen genügt, dass der Wagen noch vor Rob liegt.</summary>
        private bool StillAhead(ObservedRaceCall spoken, string key, DateTime now)
        {
            var seconds = SecondsTo(key, now);
            if (!seconds.HasValue) return false;
            if (spoken.SpokenSecondsUtc == DateTime.MinValue) return true;
            return seconds.Value >= MinimumSeconds - .5 && Math.Abs(seconds.Value - spoken.SpokenSeconds) <= SpokenTolerance;
        }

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

        /// <summary>
        /// Text je nach Lage: Gegner dicht hinten (nicht hängen bleiben), dicht vorne (Chance) oder frei.
        /// 0.54: kurz halten. Mantorp 21.12.: elf Ansagen mit im Schnitt 13 s, und jede hieß „…, das ist &lt;Name&gt;“. Der Name steht jetzt im
        /// Satz; bei freier Fahrt kommt nur noch jeder zweiten Ansage ein Tipp nach.
        /// </summary>
        internal static string Compose(double seconds, string backmarker, float gapAhead, string frontName, float gapBehind, string rearName, int variant)
        {
            string when = RadioLanguage.Num((float)Math.Round(seconds), "0"), b = Cap(backmarker);
            string lead = string.IsNullOrWhiteSpace(backmarker) ? RadioVariants.At("backmarker-lead", variant,
                RadioLanguage.T("Überrundeter vorne, in etwa " + when + " Sekunden bist du dran.", "Lapped car ahead, you'll be on him in about " + when + " seconds.", "Doblado delante, lo alcanzas en unos " + when + " segundos."),
                RadioLanguage.T("Verkehr voraus, Überrundeter in rund " + when + " Sekunden.", "Traffic ahead, backmarker in around " + when + " seconds.", "Tráfico delante, doblado en unos " + when + " segundos."),
                RadioLanguage.T("In " + when + " Sekunden kommt ein Überrundeter.", "Backmarker coming up in " + when + " seconds.", "En " + when + " segundos llega un doblado."),
                RadioLanguage.T("Überrundeter in Sicht, ungefähr " + when + " Sekunden.", "Lapped car in sight, roughly " + when + " seconds.", "Doblado a la vista, más o menos " + when + " segundos."),
                RadioLanguage.T("Gleich Überrundungsverkehr, etwa " + when + " Sekunden.", "Backmarker coming up, about " + when + " seconds.", "Llega un doblado, unos " + when + " segundos."),
                RadioLanguage.T("Da vorne fährt ein Überrundeter, noch " + when + " Sekunden.", "There's a lapped car up there, " + when + " seconds to go.", "Ahí delante va un doblado, faltan " + when + " segundos.")) :
                RadioVariants.At("backmarker-lead-named", variant,
                RadioLanguage.T(b + " vor dir ist überrundet, in etwa " + when + " Sekunden bist du dran.", b + " ahead is a lap down, you're on him in about " + when + " seconds.", b + ", delante de ti, va doblado, lo alcanzas en unos " + when + " segundos."),
                RadioLanguage.T("Überrundeter voraus: " + b + ", noch rund " + when + " Sekunden.", "Backmarker ahead: " + b + ", around " + when + " seconds.", "Doblado delante: " + b + ", unos " + when + " segundos."),
                RadioLanguage.T("In " + when + " Sekunden läufst du auf " + b + " auf, der ist überrundet.", "In " + when + " seconds you catch " + b + ", a lap down.", "En " + when + " segundos alcanzas a " + b + ", va doblado."),
                RadioLanguage.T("Gleich überrundest du " + b + ", etwa " + when + " Sekunden.", "You're about to lap " + b + ", about " + when + " seconds.", "Enseguida doblas a " + b + ", unos " + when + " segundos."),
                RadioLanguage.T("Verkehr: " + b + ", überrundet, " + when + " Sekunden voraus.", "Traffic: " + b + ", lapped, " + when + " seconds ahead.", "Tráfico: " + b + ", doblado, a " + when + " segundos."),
                RadioLanguage.T(b + " ist der nächste Überrundete, ungefähr " + when + " Sekunden.", b + " is the next backmarker, roughly " + when + " seconds.", b + " es el próximo doblado, más o menos " + when + " segundos."),
                RadioLanguage.T("Da vorne fährt " + b + ", überrundet, noch " + when + " Sekunden.", "That's " + b + " up there, a lap down, " + when + " seconds.", "Ahí delante va " + b + ", doblado, faltan " + when + " segundos."),
                RadioLanguage.T("Noch " + when + " Sekunden bis " + b + ", der ist überrundet.", when + " seconds to " + b + ", he's off the lead lap.", when + " segundos hasta " + b + ", va con vuelta perdida."));
            int tail = variant / 2;
            if (gapBehind > 0 && gapBehind < 2f)
            {
                string r = string.IsNullOrWhiteSpace(rearName) ? RadioLanguage.T("der Hintermann", "the car behind", "el de detrás") : rearName;
                string g = GermanRadioText.Interval(gapBehind);
                return lead + " " + RadioVariants.At("backmarker-rear", tail,
                    RadioLanguage.T("Nicht hängen bleiben, " + r + " ist " + g + " hinter dir.", "Don't get stuck, " + r + " is " + g + " behind.", "No te atasques, " + r + " está a " + g + " detrás."),
                    RadioLanguage.T(Cap(r) + " folgt mit " + g + ", also zügig vorbei.", Cap(r) + " follows at " + g + ", so get by quickly.", Cap(r) + " te sigue a " + g + ", pasa rápido."),
                    RadioLanguage.T("Entschlossen vorbei, " + r + " wartet " + g + " dahinter.", "Get by decisively, " + r + " is waiting " + g + " back.", "Pasa con decisión, " + r + " espera a " + g + "."),
                    RadioLanguage.T("Früh zeigen, wo du vorbei willst. " + Cap(r) + ": " + g + " hinter dir.", "Show early where you want to pass. " + Cap(r) + ": " + g + " behind.", "Indica pronto por dónde pasas. " + Cap(r) + ": a " + g + "."),
                    RadioLanguage.T("Hier keine Zeit lassen, " + r + " lauert " + g + " dahinter.", "Don't lose time here, " + r + " is lurking " + g + " back.", "No pierdas tiempo aquí, " + r + " acecha a " + g + "."),
                    RadioLanguage.T("Nimm ihn als Puffer: " + Cap(r) + " ist " + g + " hinter dir.", "Use him as a buffer: " + r + " is " + g + " behind you.", "Úsalo de colchón: " + r + " está a " + g + "."));
            }
            if (gapAhead > 0 && gapAhead < 1.5f)
            {
                string f = string.IsNullOrWhiteSpace(frontName) ? RadioLanguage.T("den Vordermann", "the car ahead", "el de delante") : frontName;
                bool named = !string.IsNullOrWhiteSpace(frontName);
                string who = named ? frontName : RadioLanguage.T("der Vordermann", "the car ahead", "el de delante");
                return lead + " " + RadioVariants.At("backmarker-front", tail,
                    RadioLanguage.T("Das kann deine Chance auf " + f + " sein.", "That could be your chance on " + f + ".", "Puede ser tu oportunidad con " + f + "."),
                    RadioLanguage.T("Bleibt " + who + " hängen, bist du da.", "If " + who + " gets held up, you're there.", "Si " + who + " se queda atascado, ahí estás."),
                    RadioLanguage.T("Dranbleiben, " + who + " kann hier Zeit verlieren.", "Stay close, " + who + " can lose time here.", "Pégate, " + who + " puede perder tiempo aquí."),
                    RadioLanguage.T("Schau, welche Seite " + who + " nimmt, und nimm die andere.", "Watch which side " + who + " takes and take the other.", "Mira por qué lado va " + who + " y ve por el otro."),
                    RadioLanguage.T("Verkehr ist Chance, " + who + " muss zuerst vorbei.", "Traffic is opportunity, " + who + " has to get by first.", "El tráfico es una oportunidad, " + who + " tiene que pasar primero."),
                    RadioLanguage.T("Jetzt eng dran an " + (named ? frontName : "ihm") + ", das wird spannend.", "Stay tight to " + who + " now, this gets interesting.", "Ahora bien pegado a " + who + ", esto se pone interesante."));
            }
            if (variant % 2 != 0) return lead;
            return lead + " " + RadioVariants.At("backmarker-tip", tail,
                RadioLanguage.T("Früh zeigen, wo du vorbei willst.", "Show early where you want to pass.", "Indica pronto por dónde quieres pasar."),
                RadioLanguage.T("Ruhig vorbei, kein Risiko.", "Pass calmly, no risk.", "Pasa con calma, sin riesgo."),
                RadioLanguage.T("Am besten auf der Geraden.", "Best done on the straight.", "Mejor en la recta."),
                RadioLanguage.T("Geduld, der richtige Moment kommt.", "Patience, the right moment will come.", "Paciencia, llegará el momento."),
                RadioLanguage.T("Klare Linie, dann vorbei.", "Clear line, then past.", "Línea clara y luego pasas."),
                RadioLanguage.T("Rechne nicht damit, dass er dich sieht.", "Don't assume he's seen you.", "No des por hecho que te ha visto."));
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
            traffic = new Traffic { Utc = now, Track = track, Closing = closing };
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
            reported[key] = now; lastCall = now; callKey = key;
            float ahead = mind != null && mind.Fresh(now) ? mind.GapAhead : -1, behind = mind != null && mind.Fresh(now) ? mind.GapBehind : -1;
            int chosen = variant++;
            string text = Compose(candidate.Seconds, names ? candidate.Car.Name : null, ahead, frontName, behind, rearName, chosen);
            var spoken = call = new ObservedRaceCall
            {
                Topic = "traffic-backmarker", Text = text, Evidence = "lapped_car_ahead_route_gap_and_closing_speed", Member = TeamMember.Ben, Priority = 5,
                Position = -1, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(4),
                AdditionalValidity = live => !live.PitData.InPitlane && !PitDamageWatch.HeadingToPits(live)
            };
            string lapped = candidate.Car.Name;
            spoken.TimedValidity = (live, at) => StillAhead(spoken, key, at);
            spoken.RefreshText = ctx => Refresh(spoken, key, lapped, chosen, ctx);
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && call.DeliveryStartedUtc != DateTime.MinValue) call = null;
            else if (call != null && !call.IsValid(gs, now))
            {
                // 0.54: Nie gesprochen heißt nicht gemeldet. Kommt der Wagen wieder in Reichweite, gibt es eine neue Ansage mit neuen Werten.
                if (callKey != null) reported.Remove(callKey);
                lastCall = DateTime.MinValue; call = null;
            }
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
