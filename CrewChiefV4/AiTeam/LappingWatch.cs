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
                string who = named ? RadioLanguage.Format("lapping_watch.the_leader", name)
                    : RadioLanguage.Get("lapping_watch.the_leader_2");
                string Who = Cap(who);
                return RadioVariants.At(variant,
                    RadioLanguage.Format("lapping_watch.heads_up_is_coming_from_behind", who, gap),
                    RadioLanguage.Format("lapping_watch.blue_flag_coming_is_behind_and", who, gap),
                    RadioLanguage.Format("lapping_watch.leader_on_tail", Who, gap),
                    RadioLanguage.Format("lapping_watch.quick_one_is_about_to_lap", who, gap),
                    RadioLanguage.Format("lapping_watch.leader_coming_to_lap", Who, gap));
            }
            string car = named ? name : RadioLanguage.Get("lapping_watch.a_car_a_lap_ahead");
            string Car = Cap(car);
            return RadioVariants.At(variant,
                RadioLanguage.Format(named ? "lapping_watch.car_lap_up_behind_named" : "lapping_watch.car_lap_up_behind_unnamed", Car, gap),
                RadioLanguage.Format(named ? "lapping_watch.blue_flag_coming_named" : "lapping_watch.blue_flag_coming_unnamed", car, gap),
                RadioLanguage.Format("lapping_watch.lapping_car_coming_is_behind_no", car, gap),
                RadioLanguage.Format("lapping_watch.wants_to_lap_you_back_give", Car, gap),
                RadioLanguage.Format("lapping_watch.from_behind_is_coming_to_lap", car, gap));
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
