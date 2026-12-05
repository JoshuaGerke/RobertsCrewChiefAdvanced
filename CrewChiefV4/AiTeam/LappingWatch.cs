using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// 0.48 (LMU Paul Ricard 05.12.): Rob wurde vom Führenden überrundet und bekam nur die blaue Flagge, keine Vorwarnung.
    /// Rob im Rennen: „Sowas musst du mir natürlich angeben, wenn ich blaue Flaggen kriege und der Führende hinter mir ist.
    /// Erwarte ich von dir, dass du mir das früh genug sagst.“
    /// Ausnahme von der 0.46-Regel „nichts von hinten“: Nur ein Wagen der eigenen Klasse, der eine Runde oder mehr vor Rob liegt
    /// und gleich überrundet, wird angesagt – einige Sekunden vor der blauen Flagge, mit Namen, Abstand und, wenn es der
    /// Führende ist, genau so. Sara sagt es (Ben, wenn Sara aus ist); „Spotter aus“ schaltet es nicht ab.
    /// Je Wagen höchstens alle 4 Minuten, insgesamt höchstens alle 20 Sekunden.
    /// </summary>
    internal sealed class LappingWatch
    {
        internal const float MinGapS = .6f, MaxGapS = 4f;
        internal static readonly TimeSpan Sustain = TimeSpan.FromSeconds(3);
        internal static readonly TimeSpan RepeatPerCar = TimeSpan.FromSeconds(240);
        internal static readonly TimeSpan MinSpacing = TimeSpan.FromSeconds(20);
        /// <summary>So lange nach der Vorwarnung bringt „Blaue Flagge“ nichts Neues.</summary>
        internal static readonly TimeSpan BlueCoveredFor = TimeSpan.FromSeconds(25);

        private static long lastSpokenTicks;
        internal static DateTime LastSpokenUtc => new DateTime(System.Threading.Interlocked.Read(ref lastSpokenTicks), DateTimeKind.Utc);
        internal static bool CoversBlue(DateTime now) { var at = LastSpokenUtc; return at != default(DateTime) && now >= at && now - at <= BlueCoveredFor; }

        private sealed class Track { public DateTime Since, Seen; public float FirstGap; }
        private int session = int.MinValue, variant;
        private readonly Dictionary<int, Track> tracks = new Dictionary<int, Track>();
        private readonly Dictionary<int, DateTime> reported = new Dictionary<int, DateTime>();
        private DateTime lastCall = DateTime.MinValue;
        private ObservedRaceCall call;

        internal void Reset()
        {
            session = int.MinValue; tracks.Clear(); reported.Clear(); lastCall = DateTime.MinValue; call = null;
            System.Threading.Interlocked.Exchange(ref lastSpokenTicks, 0);
        }

        /// <summary>Wagen der eigenen Klasse, mindestens eine Runde vor Rob, auf der Strecke dicht hinter ihm.</summary>
        internal static bool Candidate(FieldCarView car, FieldCarView player, DateTime now)
        {
            if (car == null || player == null || car.IsPlayer || car.InPit || car.InPitZone || car.LapDelta < 1) return false;
            if (car.ClassId != player.ClassId) return false; // andere Klasse: eigener Mehrklassen-Verkehr
            if (float.IsNaN(car.GapS) || car.GapS > -MinGapS || car.GapS < -MaxGapS) return false;
            return car.DataAgeMs(now) < 2000;
        }

        internal static string Compose(float gapS, string name, bool leader, int variant)
        {
            string gap = GermanRadioText.Interval(Math.Round(gapS * 2, MidpointRounding.AwayFromZero) / 2);
            bool named = !string.IsNullOrWhiteSpace(name);
            if (leader)
            {
                string who = named ? RadioLanguage.T("der Führende, " + name + ",", "the leader, " + name + ",", "el líder, " + name + ",")
                    : RadioLanguage.T("der Führende", "the leader", "el líder");
                string Who = Cap(who);
                return RadioVariants.At(variant,
                    RadioLanguage.T("Achtung, " + who + " kommt von hinten, " + gap + " hinter dir. Er überrundet dich gleich, Linie halten und auf der Geraden Platz lassen.",
                        "Heads up, " + who + " is coming from behind, " + gap + " back. He'll lap you shortly, hold your line and give him room on the straight.",
                        "Atento, " + who + " viene por detrás, a " + gap + ". Te dobla enseguida, mantén la línea y déjale sitio en la recta."),
                    RadioLanguage.T("Gleich kommt Blau: " + who + " ist " + gap + " hinter dir und will vorbei. Berechenbar fahren.",
                        "Blue flag coming: " + who + " is " + gap + " behind and wants through. Stay predictable.",
                        "Viene la azul: " + who + " está a " + gap + " y quiere pasar. Sé predecible."),
                    RadioLanguage.T(Who + " sitzt dir " + gap + " im Nacken, er ist eine Runde vor dir. Keine Tür zumachen, sauber vorbeilassen.",
                        Who + " is " + gap + " on your tail, a lap ahead. Don't close the door, let him by cleanly.",
                        Cap(who) + " está a " + gap + " detrás, con una vuelta de ventaja. No cierres la puerta, déjale pasar limpio."),
                    RadioLanguage.T("Kurz zur Info: " + who + " überrundet dich gleich, " + gap + " hinter dir. Linie halten, nicht ausweichen.",
                        "Quick one: " + who + " is about to lap you, " + gap + " behind. Hold your line, don't jink.",
                        "Un aviso: " + who + " te va a doblar, a " + gap + ". Mantén la línea, sin movimientos raros."),
                    RadioLanguage.T(Who + " kommt zum Überrunden, " + gap + " hinter dir. Lass ihn ziehen, dein Rennen läuft gegen die anderen.",
                        Who + " is coming through to lap you, " + gap + " back. Let him go, your race is with the others.",
                        Cap(who) + " llega para doblarte, a " + gap + ". Déjale ir, tu carrera es con los demás."));
            }
            string car = named ? name : RadioLanguage.T("ein Wagen eine Runde vor dir", "a car a lap ahead", "un coche con una vuelta de ventaja");
            string Car = Cap(car);
            return RadioVariants.At(variant,
                RadioLanguage.T(Car + (named ? " ist eine Runde vor dir und" : "") + " kommt von hinten, " + gap + ". Er überrundet dich gleich, Linie halten.",
                    Car + (named ? " is a lap up and" : "") + " is coming from behind, " + gap + ". He'll lap you shortly, hold your line.",
                    Car + (named ? " tiene una vuelta de ventaja y" : "") + " viene por detrás, a " + gap + ". Te dobla enseguida, mantén la línea."),
                RadioLanguage.T("Gleich blaue Flagge: " + car + ", " + gap + " hinter dir" + (named ? ", eine Runde vor." : "."),
                    "Blue flag coming: " + car + ", " + gap + " behind" + (named ? ", a lap up." : "."),
                    "Viene la azul: " + car + ", a " + gap + (named ? ", con una vuelta de ventaja." : ".")),
                RadioLanguage.T("Überrundung kommt: " + car + " ist " + gap + " hinter dir. Kein Zweikampf, sonst verlieren wir nur Zeit.",
                    "Lapping car coming: " + car + " is " + gap + " behind. No fight, it only costs us time.",
                    "Te van a doblar: " + car + " está a " + gap + ". Sin pelea, solo perderíamos tiempo."),
                RadioLanguage.T(Car + " will überrunden, " + gap + " hinter dir. Auf der Geraden Platz lassen.",
                    Car + " wants to lap you, " + gap + " back. Give him room on the straight.",
                    Car + " quiere doblarte, a " + gap + ". Déjale sitio en la recta."),
                RadioLanguage.T("Von hinten kommt " + car + " zum Überrunden, " + gap + ". Linie halten, sauber vorbeilassen.",
                    "From behind, " + car + " is coming to lap you, " + gap + ". Hold your line, let him by cleanly.",
                    "Por detrás llega " + car + " para doblarte, a " + gap + ". Mantén la línea y déjale pasar limpio."));
        }

        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        internal void Observe(GameStateData gs, FieldView view, bool names, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (s.SessionPhase != SessionPhase.Green || s.CompletedLaps < 1 || s.IsDNF || gs.PitData.InPitlane || PitDamageWatch.HeadingToPits(gs) ||
                view == null || view.Player == null || view.Player.InPit || view.Player.InPitZone || view.Cars == null) { tracks.Clear(); return; }
            var seen = new HashSet<int>();
            foreach (var car in view.Cars)
            {
                if (!Candidate(car, view.Player, now)) continue;
                seen.Add(car.Slot);
                if (!tracks.TryGetValue(car.Slot, out var t) || now - t.Seen > TimeSpan.FromSeconds(1.5))
                    tracks[car.Slot] = t = new Track { Since = now, FirstGap = -car.GapS };
                t.Seen = now;
            }
            foreach (var gone in tracks.Keys.Where(k => !seen.Contains(k)).ToList()) tracks.Remove(gone);
            if (now - lastCall < MinSpacing || call != null && call.IsValid(gs, now)) return;
            var pick = view.Cars.Where(c => c != null && seen.Contains(c.Slot))
                .Select(c => new { Car = c, T = tracks[c.Slot] })
                // gehalten oder näher gekommen, nicht nur kurz hinter Rob aufgetaucht
                .Where(x => now - x.T.Since >= Sustain && -x.Car.GapS <= x.T.FirstGap + .3f)
                .Where(x => !reported.TryGetValue(x.Car.Slot, out var last) || now - last >= RepeatPerCar)
                .OrderBy(x => -x.Car.GapS).FirstOrDefault();
            if (pick == null) return;
            var target = pick.Car;
            bool leader = target.PlaceClass == 1 || target.Place == 1;
            string name = names ? RadioPhraseCatalog.SafeRivalName(target.Name) : null;
            string text = Compose(-target.GapS, name, leader, variant++);
            reported[target.Slot] = now; lastCall = now;
            int slot = target.Slot;
            call = new ObservedRaceCall
            {
                Topic = "traffic-lapping", Text = text, Member = TeamMember.Sara, Priority = 6, Position = -1,
                Evidence = (leader ? "class_leader" : "car") + "_lap_ahead_behind_" + (-target.GapS).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "s",
                SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(6),
                AdditionalValidity = live =>
                {
                    if (live.PitData.InPitlane || PitDamageWatch.HeadingToPits(live)) return false;
                    var v = FieldService.Fresh(2);
                    var c = v?.Cars?.FirstOrDefault(x => x != null && x.Slot == slot);
                    // noch hinter Rob und nicht schon vorbei
                    return c == null || float.IsNaN(c.GapS) || c.GapS < -.2f && c.GapS > -MaxGapS - 1.5f && c.LapDelta >= 1;
                }
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool saraEnabled, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || call == null || !saraEnabled && !benEnabled) return null;
            call.Member = saraEnabled ? TeamMember.Sara : TeamMember.Ben;
            if (!call.TryReserve(now)) return null;
            System.Threading.Interlocked.Exchange(ref lastSpokenTicks, now.Ticks);
            return call;
        }
    }
}
