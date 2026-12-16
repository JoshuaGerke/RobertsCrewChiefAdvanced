using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Der Renningenieur beurteilt, was der Fahrer tut (Rob 16.11.2026): gute Überholmanöver, Verteidigung gegen Schnellere und
    /// konstante Runden lobt er und spornt an; nach Einschlägen, Kontakten oder mehreren Platzverlusten zeigt er Mitgefühl oder
    /// fragt nach („Rob, was ist los? …“). Grundlage sind nur Messwerte aus dem Rundengedächtnis und der Telemetrie.
    /// Die Sätze wechseln zufällig ohne direkte Wiederholung. Mitten im Zweikampf, unter Gelb und in den letzten Runden hält der
    /// Rennkopf (RaceMind, Themen „judge-…“) die Meldungen zurück bzw. lässt sie verfallen.
    /// </summary>
    internal static class DriverJudgement
    {
        internal const int ConsistencyLaps = 5;
        internal const float ConsistencySpread = .5f;
        internal const float DefenceGap = 1f;

        private static bool Clean(LapRecord l) => l != null && l.Valid && !l.InPitLap && l.LapTime > 0 && l.LapTime < 3600;

        /// <summary>Streuung (schnellste bis langsamste) der letzten <paramref name="count"/> sauberen, zusammenhängenden Runden; -1 wenn nicht belegt.</summary>
        internal static float Spread(IList<LapRecord> laps, int count, out float average)
        {
            average = -1;
            if (laps == null || laps.Count < count) return -1;
            var last = laps.Skip(laps.Count - count).ToList();
            if (!last.All(Clean)) return -1;
            for (int i = 1; i < last.Count; i++) if (last[i].LapNumber != last[i - 1].LapNumber + 1) return -1;
            average = last.Average(l => l.LapTime);
            return last.Max(l => l.LapTime) - last.Min(l => l.LapTime);
        }

        /// <summary>Wie viele Runden in Folge derselbe Hintermann unter einer Sekunde dran war, ohne dass Rob den Platz verloren hat.</summary>
        internal static int DefendedLaps(IList<LapRecord> laps, out string attacker)
        {
            attacker = null;
            if (laps == null || laps.Count == 0) return 0;
            var last = laps[laps.Count - 1];
            if (!Clean(last) || string.IsNullOrEmpty(last.BehindIdentity) || !(last.GapBehind > 0 && last.GapBehind < DefenceGap)) return 0;
            attacker = last.BehindIdentity;
            int n = 0;
            for (int i = laps.Count - 1; i >= 0; i--)
            {
                var l = laps[i];
                if (l.InPitLap || l.BehindIdentity != attacker || !(l.GapBehind > 0 && l.GapBehind < DefenceGap) || l.Position != last.Position) break;
                if (i < laps.Count - 1 && l.LapNumber != laps[i + 1].LapNumber - 1) break;
                n++;
            }
            return n;
        }

        /// <summary>Plätze, die in den letzten <paramref name="lapsBack"/> Runden ohne eigenen Boxenstopp verloren gingen (positiv = verloren).</summary>
        internal static int PositionsLost(IList<LapRecord> laps, int lapsBack)
        {
            if (laps == null || laps.Count <= lapsBack) return 0;
            var now = laps[laps.Count - 1];
            var then = laps[laps.Count - 1 - lapsBack];
            if (now.Position <= 0 || then.Position <= 0 || now.LapNumber - then.LapNumber != lapsBack) return 0;
            for (int i = laps.Count - lapsBack; i < laps.Count; i++) if (laps[i].InPitLap) return 0;
            return now.Position - then.Position;
        }

        /// <summary>Setzt den Namen ein oder lässt die Anrede sauber weg (dann Satzanfang großschreiben, auch nach ¿ und ¡).</summary>
        internal static string WithName(string text, string name)
        {
            if (!string.IsNullOrWhiteSpace(name)) return text.Replace("{n}", name);
            bool atStart = text.StartsWith("{n}, ", StringComparison.Ordinal);
            string t = text.Replace(", {n}", "").Replace("{n}, ", "").Replace(" {n}", "").Replace("{n}", "");
            if (!atStart) return t;
            for (int i = 0; i < t.Length; i++)
                if (char.IsLetter(t[i])) return t.Substring(0, i) + char.ToUpper(t[i], RadioLanguage.Culture) + t.Substring(i + 1);
            return t;
        }

        private static string Pick(int variant, string name, string key, params object[] args)
        {
            var templates = RadioLanguage.Pick(key);
            string raw = templates[((variant % templates.Length) + templates.Length) % templates.Length];
            if (args.Length > 0)
            {
                raw = raw.Replace("{n}", "\x01");
                raw = string.Format(RadioLanguage.Culture, raw, args);
                raw = raw.Replace("\x01", "{n}");
            }
            return WithName(raw, name);
        }

        /// <summary>Lob nach einem sauberen, gehaltenen Überholmanöver; mit Ansporn zum Nächsten, wenn der Abstand bekannt ist.</summary>
        internal static string Overtake(string name, string passed, bool hardFought, bool stronger, float gapToNext, int variant)
        {
            string p = string.IsNullOrWhiteSpace(passed) ? null : passed;
            string praise;
            if (stronger && p != null)
                praise = Pick(variant, name, "driver_judgement_watch.overtake_stronger", p);
            else if (hardFought)
                praise = p != null
                    ? Pick(variant, name, "driver_judgement_watch.overtake_hard_fought_named", p)
                    : Pick(variant, name, "driver_judgement_watch.overtake_hard_fought_anon");
            else
                praise = p != null
                    ? Pick(variant, name, "driver_judgement_watch.overtake_clean_named", p)
                    : Pick(variant, name, "driver_judgement_watch.overtake_clean_anon");
            string push;
            int v = ((variant / 3) % 3 + 3) % 3; // Lob und Ansporn wechseln unabhängig voneinander
            if (gapToNext > 0 && gapToNext < 4f)
            {
                string g = GermanRadioText.Interval(gapToNext);
                push = v == 0 ? RadioLanguage.Format("driver_judgement_watch.the_next_one_is_up_the", g)
                    : v == 1 ? RadioLanguage.Format("driver_judgement_watch.to_the_next_car_keep_it", g)
                    : RadioLanguage.Format("driver_judgement_watch.carry_that_momentum_now_it_s", g);
            }
            else
                push = v == 0 ? RadioLanguage.Get("driver_judgement_watch.now_settle_into_the_position_and")
                    : v == 1 ? RadioLanguage.Get("driver_judgement_watch.now_keep_it_clean_the_place")
                    : RadioLanguage.Get("driver_judgement_watch.first_build_a_little_gap_behind");
            return praise + " " + push;
        }

        /// <summary>Lob für eine Verteidigung über mehrere Runden gegen einen nachweislich schnelleren Gegner.</summary>
        internal static string Defence(string name, string attacker, int laps, int variant)
        {
            string a = string.IsNullOrWhiteSpace(attacker) ? null : attacker;
            string who = a ?? RadioLanguage.Get("backmarker_watch.the_car_behind");
            string whoCap = char.ToUpper(who[0], RadioLanguage.Culture) + who.Substring(1);
            string l = laps.ToString(RadioLanguage.Culture);
            return Pick(variant, name, "driver_judgement_watch.defence", who, whoCap, l);
        }

        /// <summary>Lob für gleichmäßige Runden.</summary>
        internal static string Consistency(string name, int laps, float spread, int variant)
        {
            string s = RadioLanguage.Num(spread, "0.0") + RadioLanguage.Get("active_race_observer.seconds");
            if (spread < .05f) s = RadioLanguage.Get("driver_judgement_watch.under_a_tenth");
            string l = laps.ToString(RadioLanguage.Culture);
            return Pick(variant, name, "driver_judgement_watch.consistency", l, s);
        }

        /// <summary>Nachfragen und Aufbauen nach mehreren Platzverlusten.</summary>
        internal static string Slide(string name, int lost, int laps, int variant)
        {
            string p = lost.ToString(RadioLanguage.Culture), l = laps.ToString(RadioLanguage.Culture);
            return Pick(variant, name, "driver_judgement_watch.slide", p, l);
        }

        /// <summary>Rob 21.11.: auch auf weniger gute Manöver reagieren. Vorbei, aber mit neuem Schaden oder Vorfallpunkten.</summary>
        internal static string RoughPass(string name, string passed, int variant)
        {
            string p = string.IsNullOrWhiteSpace(passed) ? null : passed;
            return p != null
                ? Pick(variant, name, "driver_judgement_watch.rough_pass_named", p)
                : Pick(variant, name, "driver_judgement_watch.rough_pass_anon");
        }

        /// <summary>Rob 21.11.: Überholt und gleich wieder vom selben Auto zurücküberholt.</summary>
        internal static string Countered(string name, string passed, int variant)
        {
            string p = string.IsNullOrWhiteSpace(passed) ? null : passed;
            var templates = RadioLanguage.Pick(p != null ? "driver_judgement_watch.countered_named" : "driver_judgement_watch.countered_anon");
            string raw = templates[((variant % templates.Length) + templates.Length) % templates.Length];
            return WithName(p != null ? raw.Replace("{0}", p) : raw, name);
        }

        /// <summary>
        /// LMU 22.11. (Rob): „Überholmanöver kommentieren nach Note: spitzenmäßig, sehr gut, gut, mittelmäßig, nicht so gut,
        /// schlecht.“ Die Note kommt nur aus Messwerten: schnelleren Gegner sauber überholt (spitzenmäßig), lange erarbeitet oder
        /// Platz zurückgeholt (sehr gut), sauber (gut), mit Tracklimit oder ungültiger Runde (mittelmäßig), sofort wieder verloren
        /// (nicht so gut), mit Kontakt, Schaden oder Vorfallpunkten (schlecht).
        /// </summary>
        internal enum PassGrade { Top, VeryGood, Good, Average, NotSoGood, Bad }

        internal static PassGrade Grade(bool clean, bool rough, bool countered, bool shaky, bool stronger, bool hardFought, bool retake)
        {
            if (rough) return PassGrade.Bad;
            if (countered) return PassGrade.NotSoGood;
            if (shaky) return PassGrade.Average;
            if (!clean) return PassGrade.Average;
            if (stronger) return PassGrade.Top;
            return hardFought || retake ? PassGrade.VeryGood : PassGrade.Good;
        }

        /// <summary>Die Note als erstes Wort der Ansage (kurz, wechselnd).</summary>
        internal static string GradeWord(PassGrade grade, int variant)
        {
            bool b = (variant & 1) == 1;
            switch (grade)
            {
                case PassGrade.Top: return b ? RadioLanguage.Get("driver_judgement_watch.top_class_move") : RadioLanguage.Get("driver_judgement_watch.outstanding");
                case PassGrade.VeryGood: return b ? RadioLanguage.Get("driver_judgement_watch.very_good_move") : RadioLanguage.Get("driver_judgement_watch.very_good");
                case PassGrade.Good: return b ? RadioLanguage.Get("driver_judgement_watch.good_move") : RadioLanguage.Get("driver_judgement_watch.good");
                case PassGrade.Average: return b ? RadioLanguage.Get("driver_judgement_watch.so_so") : RadioLanguage.Get("driver_judgement_watch.so_so_that_was_close");
                case PassGrade.NotSoGood: return b ? RadioLanguage.Get("driver_judgement_watch.not_so_good") : RadioLanguage.Get("driver_judgement_watch.that_wasn_t_so_good");
                default: return b ? RadioLanguage.Get("driver_judgement_watch.badly_done") : RadioLanguage.Get("driver_judgement_watch.that_was_a_bad_one");
            }
        }

        /// <summary>Note vor den Satz; steht das Notenwort schon am Anfang („Gut gemacht …“), nicht doppelt.</summary>
        internal static string Graded(PassGrade grade, string sentence, int variant)
        {
            string word = GradeWord(grade, variant);
            if (string.IsNullOrWhiteSpace(sentence)) return word;
            // Nur lobende Noten können schon im Satz stecken („Gut gemacht, Rob“); eine Kritik steht immer vorn.
            bool positive = grade == PassGrade.Top || grade == PassGrade.VeryGood || grade == PassGrade.Good;
            string stem = word.TrimStart('¡').Split(' ', '.', '!', ',')[0];
            string head = sentence.TrimStart('¡', '¿');
            if (positive && stem.Length >= 3 && head.StartsWith(stem.Substring(0, 3), StringComparison.OrdinalIgnoreCase)) return sentence;
            return word + " " + sentence;
        }

        /// <summary>Vorbei und gehalten, aber über die Streckenbegrenzung oder mit ungültiger Runde.</summary>
        internal static string ShakyPass(string name, string passed, int variant)
        {
            string p = string.IsNullOrWhiteSpace(passed) ? null : passed;
            return p != null
                ? Pick(variant, name, "driver_judgement_watch.shaky_pass_named", p)
                : Pick(variant, name, "driver_judgement_watch.shaky_pass_anon");
        }

        /// <summary>Den Platz gegen denselben Gegner zurückgeholt, der uns vorher überholt hatte.</summary>
        internal static string Retake(string name, string passed, int variant)
        {
            string p = string.IsNullOrWhiteSpace(passed) ? null : passed;
            return p != null
                ? Pick(variant, name, "driver_judgement_watch.retake_named", p)
                : Pick(variant, name, "driver_judgement_watch.retake_anon");
        }

        /// <summary>Rob 18.11.: Viele Plätze in kurzer Zeit verloren – nachfragen, beruhigen, neu fokussieren.</summary>
        internal static string Dropped(string name, int lost, int variant)
        {
            string p = lost.ToString(RadioLanguage.Culture);
            return Pick(variant, name, RaceRhythm.PlentyLeftNow ? "driver_judgement_watch.dropped_plenty" : "driver_judgement_watch.dropped_late", p);
        }

        /// <summary>Nach einem Dreher oder Abflug ohne Kontakt, sobald das Auto wieder fährt.</summary>
        internal static string Spin(string name, int variant) => Pick(variant, name, "driver_judgement_watch.spin");

        /// <summary>Vorfallpunkte steigen schnell (iRacing u. a.): ruhig und sauber werden.</summary>
        internal static string IncidentsRising(string name, int added, int variant)
        {
            string a = added.ToString(RadioLanguage.Culture);
            return Pick(variant, name, "driver_judgement_watch.incidents_rising", a);
        }

        /// <summary>Nach einer schwierigen Phase wieder im Tritt: das bestätigen.</summary>
        internal static string Recovered(string name, int variant) => Pick(variant, name, "driver_judgement_watch.recovered");

        /// <summary>Mitgefühl nach einem Einschlag oder Kontakt, sobald das Auto wieder fährt; beim zweiten Treffer kurz hintereinander deutlicher.</summary>
        internal static string Impact(string name, bool repeated, int variant)
        {
            var templates = RadioLanguage.Pick(repeated ? "driver_judgement_watch.incident_repeat" : "driver_judgement_watch.incident_single");
            return WithName(templates[((variant % templates.Length) + templates.Length) % templates.Length], name);
        }
    }

    internal sealed class DriverJudgementWatch
    {
        private static readonly TimeSpan PraiseGap = TimeSpan.FromSeconds(120), AnyGap = TimeSpan.FromSeconds(60);
        /// <summary>
        /// LMU 22.11.: Dubus überholt – keine Reaktion; Valgo überholt – Kommentar 28 s später. Das Manöver wurde 15 s auf „gehalten“
        /// geprüft und durfte nur kommen, wenn eine Minute lang keine andere Bewertung lief. Jetzt: 8 s halten, 20 s Abstand.
        /// </summary>
        internal static readonly TimeSpan PassSettle = TimeSpan.FromSeconds(8), PassGap = TimeSpan.FromSeconds(20), PraisePassGap = TimeSpan.FromSeconds(45);
        private readonly Random random;
        private int session = int.MinValue, lastPosition = -1, lastConsistencyLap = -100, lastSlideLap = -100, lastDefenceLap = -100;
        private int overtakeCount, spokenCount;
        private string defendedAttacker;
        private DateTime lastPraise = DateTime.MinValue, lastAny = DateTime.MinValue, lastImpact = DateTime.MinValue, lastImpactCall = DateTime.MinValue;
        private readonly Dictionary<string, int> lastVariant = new Dictionary<string, int>(StringComparer.Ordinal);
        private Pending overtake, countered;
        internal static readonly TimeSpan CounterWindow = TimeSpan.FromSeconds(20);
        private DateTime impactUtc = DateTime.MinValue;
        private bool impactRepeated;
        private int lastIncidents = -1;
        // Rob 18.11.: schneller Platzverlust, Dreher, steigende Vorfallpunkte, wieder im Tritt.
        internal static readonly TimeSpan DropWindow = TimeSpan.FromSeconds(45), DropSettle = TimeSpan.FromSeconds(5), IncidentWindow = TimeSpan.FromMinutes(3);
        internal const int DropPlaces = 3, IncidentStep = 4;
        private readonly Queue<KeyValuePair<DateTime, int>> positions = new Queue<KeyValuePair<DateTime, int>>();
        private readonly Queue<KeyValuePair<DateTime, int>> incidentHistory = new Queue<KeyValuePair<DateTime, int>>();
        private DateTime lastPositionChange = DateTime.MinValue, lastDropCall = DateTime.MinValue, spinUtc = DateTime.MinValue, lastSpinCall = DateTime.MinValue, lastIncidentCall = DateTime.MinValue;
        private int frustratedLap = -100;
        private float lastImpactTime = -1;
        private bool impactBaseline;
        private DateTime impactCandidateUtc = DateTime.MinValue;
        private readonly Queue<KeyValuePair<DateTime, float>> speeds = new Queue<KeyValuePair<DateTime, float>>();
        private readonly Queue<KeyValuePair<DateTime, float>> damage = new Queue<KeyValuePair<DateTime, float>>();
        private ObservedRaceCall call;

        private sealed class Pending
        {
            public DateTime Utc; public int Position, Incidents, Cuts; public float Damage; public string PassedName, PassedIdentity; public bool Stronger, Retake, Rough, LapValid;
        }
        // RRCA 2.0 (4.2) Rivalengeschichte: wer uns zuletzt überholt hat. Holt Rob sich den Platz gegen denselben Gegner zurück,
        // ist das eine Geschichte („den hast du dir zurückgeholt“), nicht nur ein weiteres Überholen.
        internal static readonly TimeSpan RetakeWindow = TimeSpan.FromMinutes(10);
        /// <summary>So lange muss ein Platz verloren gewesen sein, damit das Zurückerobern als „zurückgeholt“ zählt.</summary>
        internal static readonly TimeSpan RetakeMinimumLost = TimeSpan.FromSeconds(5);
        private string lastBehindIdentity;
        private readonly Dictionary<string, DateTime> passedBy = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        internal DriverJudgementWatch(int? seed = null) { random = seed.HasValue ? new Random(seed.Value) : new Random(); }

        internal void Reset()
        {
            session = int.MinValue; lastPosition = -1; lastConsistencyLap = lastSlideLap = lastDefenceLap = -100; overtakeCount = spokenCount = 0;
            defendedAttacker = null; overtake = null; passedBy.Clear(); lastBehindIdentity = null; impactUtc = DateTime.MinValue; impactRepeated = false; lastIncidents = -1; damage.Clear();
            lastImpactTime = -1; impactBaseline = false; impactCandidateUtc = DateTime.MinValue; speeds.Clear();
            lastPraise = lastAny = lastImpact = lastImpactCall = DateTime.MinValue; lastVariant.Clear(); call = null;
            positions.Clear(); incidentHistory.Clear(); frustratedLap = -100; lastGrade = null; lastGradeLap = -100;
            lastPositionChange = lastDropCall = spinUtc = lastSpinCall = lastIncidentCall = DateTime.MinValue;
        }

        /// <summary>Zufällige Variante ohne direkte Wiederholung derselben Formulierung.</summary>
        private int Variant(string group, int count)
        {
            int v = random.Next(count);
            if (count > 1 && lastVariant.TryGetValue(group, out int last) && v == last) v = (v + 1 + random.Next(count - 1)) % count;
            lastVariant[group] = v;
            return v;
        }

        /// <summary>Wie <see cref="Variant(string,int)"/>, aber ein Satz, der gerade erst im Funk war (egal von welcher Stelle), kommt
        /// erst wieder, wenn die anderen dran waren (Rob 23.11., Monza: viermal dieselbe Überholreaktion).</summary>
        private int Variant(string group, int count, Func<int, string> render)
        {
            int v = PhraseMemory.FreshVariant(Variant(group, count), count, render);
            lastVariant[group] = v;
            return v;
        }

        /// <summary>Mal mit Namen, mal ohne – wie am echten Funk.</summary>
        private string Name(string radioName) => spokenCount % 2 == 0 ? radioName : null;

        /// <summary>Schadenswerte, die bei Einschlag und Kontakt steigen (Aero, Aufhängung); -1 ohne Daten.</summary>
        internal static float ImpactDamage(CarDamageData d)
        {
            if (d == null || !d.DamageEnabled) return -1;
            var values = new List<float> { d.AeroDamagePercent };
            if (d.SuspensionDamagePercent != null) values.AddRange(d.SuspensionDamagePercent);
            var known = values.Where(x => !float.IsNaN(x) && x >= 0 && x <= 100).ToList();
            return known.Count > 0 ? known.Sum() : -1;
        }

        private static int Incidents(SessionData s) => s != null && s.CurrentIncidentCount >= 0 && s.CurrentIncidentCount < 10000 ? s.CurrentIncidentCount : -1;

        internal void Observe(GameStateData gs, IList<LapRecord> laps, bool lapCompleted, string radioName, bool names, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (call != null && (call.DeliveryStartedUtc != DateTime.MinValue || !call.IsValid(gs, now)))
            {
                if (call.DeliveryStartedUtc != DateTime.MinValue) spokenCount++;
                call = null;
            }
            bool race = s.SessionType == SessionType.Race;
            bool green = s.SessionPhase == SessionPhase.Green && !gs.PitData.InPitlane;
            ObserveImpact(gs, now, green);
            if (race) ObserveOvertake(gs, laps, names, now, green);
            ObservePositions(gs, now, race && green);
            ObserveSpin(gs, now, green);
            ObserveIncidents(s, now);
            if (call != null || !green) return;
            string name = Name(radioName);

            // Viele Plätze in kurzer Zeit verloren: erst wenn sich die Reihenfolge kurz beruhigt hat.
            int dropped = race && s.CompletedLaps >= 1 ? LostInWindow(s.ClassPosition) : 0;
            // LMU 21.11.: Rad ab, Rob auf dem Weg zur Box – „Das waren gerade 8 Plätze, die holen wir uns wieder“ passte nicht.
            // Nach schwerem Schaden erklärt die Schadensmeldung den Platzverlust; Ansporn gibt es dann keinen.
            if (dropped >= DropPlaces && IncidentWatch.IsSerious(gs.CarDamageData))
            {
                LiveDiagnostics.Decision("judge-dropped", "suppressed", "serious_damage_explains_the_loss", null);
                lastDropCall = now; positions.Clear();
            }
            else if (dropped >= DropPlaces && now - lastPositionChange >= DropSettle && now - lastDropCall > TimeSpan.FromMinutes(3))
            {
                Offer(gs, now, "judge-dropped", DriverJudgement.Dropped(name, dropped, Variant("dropped", 6, alt => DriverJudgement.Dropped(name, dropped, alt))), "class_position_lost_" + dropped + "_within_45s_without_own_stop", 5, TimeSpan.FromSeconds(40));
                lastDropCall = now; positions.Clear();
                if (laps != null && laps.Count > 0) lastSlideLap = laps[laps.Count - 1].LapNumber + 1; // nicht gleich noch einmal als Rundenbilanz
                return;
            }
            // Dreher oder Abflug ohne Kontakt: wenn das Auto wieder Fahrt aufnimmt.
            if (spinUtc != DateTime.MinValue)
            {
                if (now - spinUtc > TimeSpan.FromSeconds(40) || now - lastImpact < TimeSpan.FromSeconds(15)) spinUtc = DateTime.MinValue;
                else if (now - spinUtc >= TimeSpan.FromSeconds(5) && gs.PositionAndMotionData.CarSpeed > 15 && now - lastSpinCall > TimeSpan.FromMinutes(2) &&
                    IncidentWatch.LastStopCheckUtc != DateTime.MinValue && now >= IncidentWatch.LastStopCheckUtc && now - IncidentWatch.LastStopCheckUtc < TimeSpan.FromSeconds(40))
                {
                    // RaceRoom Laguna 27.11.: Mik („Alles okay? …“) und 5 s später Ben („Ausrutscher abhaken“) zum selben Dreher.
                    LiveDiagnostics.Decision("judge-spin", "suppressed", "same_spin_as_mik_incident_check", null);
                    lastSpinCall = now; spinUtc = DateTime.MinValue;
                }
                else if (now - spinUtc >= TimeSpan.FromSeconds(5) && gs.PositionAndMotionData.CarSpeed > 15 && now - lastSpinCall > TimeSpan.FromMinutes(2))
                {
                    Offer(gs, now, "judge-spin", DriverJudgement.Spin(name, Variant("spin", 6, alt => DriverJudgement.Spin(name, alt))), "speed_from_above_20_to_below_3_mps_within_3s_no_impact", 5, TimeSpan.FromSeconds(25));
                    lastSpinCall = now; spinUtc = DateTime.MinValue;
                    return;
                }
            }
            // Vorfallpunkte steigen schnell (ohne den Kontakt, den schon das Mitgefühl abdeckt).
            int added = IncidentsAdded(s);
            if (added >= IncidentStep && now - lastIncidentCall > TimeSpan.FromMinutes(5) && now - lastImpactCall > TimeSpan.FromSeconds(60))
            {
                Offer(gs, now, "judge-incidents", DriverJudgement.IncidentsRising(name, added, Variant("incidents", 5, alt => DriverJudgement.IncidentsRising(name, added, alt))), "incident_points_plus_" + added + "_within_3_minutes", 4, TimeSpan.FromSeconds(30));
                lastIncidentCall = now; incidentHistory.Clear();
                return;
            }

            // Mitgefühl nach einem Einschlag: erst wenn das Auto wieder rollt, nicht im Moment selbst.
            if (impactUtc != DateTime.MinValue)
            {
                if (now - impactUtc > TimeSpan.FromSeconds(30)) impactUtc = DateTime.MinValue;
                // iRacing Montreal 27.11.: Pflichtreparatur, Meatball – und Ben: „Konzentrier dich auf die nächste Runde“. Bei schwerem
                // Schaden sagt die Schadensmeldung, was zu tun ist; kein Weiterfahr-Zuspruch.
                else if (IncidentWatch.IsSerious(gs.CarDamageData))
                {
                    LiveDiagnostics.Decision("judge-impact", "suppressed", "serious_damage_needs_the_pit_not_encouragement", null);
                    lastImpactCall = now; impactUtc = DateTime.MinValue;
                }
                else if (now - impactUtc >= TimeSpan.FromSeconds(8) && gs.PositionAndMotionData.CarSpeed > 25 && now - lastImpactCall > TimeSpan.FromSeconds(90))
                {
                    Offer(gs, now, "judge-impact", DriverJudgement.Impact(name, impactRepeated, Variant(impactRepeated ? "impact2" : "impact", 5)),
                        "damage_or_incident_increase_then_moving_again", 5, TimeSpan.FromSeconds(20));
                    lastImpactCall = now; impactUtc = DateTime.MinValue;
                    return;
                }
            }

            if (countered != null && (!race || now - countered.Utc > TimeSpan.FromSeconds(60))) countered = null;
            if (countered != null && now - lastAny >= PassGap)
            {
                var o = countered; countered = null;
                Offer(gs, now, "judge-overtake-countered", DriverJudgement.Graded(DriverJudgement.PassGrade.NotSoGood,
                        DriverJudgement.Countered(name, o.PassedName, Variant("countered", 5, alt => DriverJudgement.Countered(name, o.PassedName, alt))), Variant("grade", 2)),
                    "same_rival_retook_the_place_within_20s", 4, TimeSpan.FromSeconds(20));
                return;
            }
            // 0.50 (Suzuka 06.12.): drei Bewertungen in 13 s. Zwischen zwei Lob-Sätzen fürs Überholen liegen jetzt mindestens 45 s;
            // was dazwischen passiert, zählt als derselbe Angriff (der jüngste Platzgewinn wird bewertet).
            if (overtake != null && race && now - lastAny >= PassGap && now - lastPraise >= PraisePassGap && now - overtake.Utc >= PassSettle)
            {
                var o = overtake; overtake = null;
                bool clean = !o.Rough && s.ClassPosition > 0 && s.ClassPosition <= o.Position && (o.Incidents < 0 || Incidents(s) == o.Incidents) &&
                    (o.Damage < 0 || ImpactDamage(gs.CarDamageData) - o.Damage < 1f) && now - o.Utc < TimeSpan.FromSeconds(45);
                bool hardFought = laps != null && o.PassedIdentity != null && laps.Reverse().Take(3)
                    .Any(l => l.FrontIdentity == o.PassedIdentity && l.GapAhead > 0 && l.GapAhead < 1.2f);
                // Platz gegen denselben Gegner zurückgeholt: immer erwähnenswert.
                if (clean && o.Retake)
                {
                    passedBy.Remove(o.PassedIdentity);
                    Offer(gs, now, "judge-retake", DriverJudgement.Graded(DriverJudgement.PassGrade.VeryGood,
                            DriverJudgement.Retake(name, o.PassedName, Variant("retake", 6, alt => DriverJudgement.Retake(name, o.PassedName, alt))), Variant("grade", 2)),
                        "class_position_regained_against_the_rival_who_passed_us_held_without_new_damage", 4, TimeSpan.FromSeconds(25));
                    lastPraise = now;
                    return;
                }
                // Nicht jedes Überholen braucht ein Lob – nur hart erarbeitete, gegen Schnellere oder jedes dritte saubere.
                // Rob 21.11.: „auf gute oder weniger gute Überholmanöver reagieren“. Vorbei und gehalten, aber mit neuem Schaden
                // oder neuen Vorfallpunkten: ein ehrlicher Hinweis statt Lob.
                bool held = s.ClassPosition > 0 && s.ClassPosition <= o.Position && now - o.Utc < TimeSpan.FromSeconds(45);
                bool rough = held && (o.Rough || o.Incidents >= 0 && Incidents(s) > o.Incidents || o.Damage >= 0 && ImpactDamage(gs.CarDamageData) - o.Damage >= 1f);
                if (rough && !IncidentWatch.IsSerious(gs.CarDamageData))
                {
                    Offer(gs, now, "judge-overtake-rough", DriverJudgement.Graded(DriverJudgement.PassGrade.Bad,
                            DriverJudgement.RoughPass(name, o.PassedName, Variant("overtake-rough", 5, alt => DriverJudgement.RoughPass(name, o.PassedName, alt))), Variant("grade", 2)),
                        "position_gain_with_new_damage_or_incident_points", 4, TimeSpan.FromSeconds(25));
                    lastPraise = now;
                    return;
                }
                // Rob 21.11.: Jedes saubere, gehaltene Überholmanöver bekommt eine Reaktion (höchstens eine pro Minute).
                if (clean)
                {
                    overtakeCount++;
                    float next = s.TimeDeltaFront > 0 ? s.TimeDeltaFront : -1;
                    // 0.50 (Suzuka): Bei kritischem Vorfallstand oder unerreichbarem Vordermann kein „hol ihn dir“.
                    if (next > 0 && RaceGoal.BringHome(s, next)) next = -1;
                    bool shaky = o.Cuts >= 0 && gs.PenaltiesData.CutTrackWarnings > o.Cuts || o.LapValid && !s.CurrentLapIsValid;
                    var grade = DriverJudgement.Grade(true, false, false, shaky, o.Stronger, hardFought, false);
                    string sentence = grade == DriverJudgement.PassGrade.Average ? DriverJudgement.ShakyPass(name, o.PassedName, Variant("overtake-shaky", 3, alt => DriverJudgement.ShakyPass(name, o.PassedName, alt))) :
                        DriverJudgement.Overtake(name, o.PassedName, hardFought, o.Stronger, next, Variant("overtake", 9, alt => DriverJudgement.Overtake(name, o.PassedName, hardFought, o.Stronger, next, alt)));
                    Offer(gs, now, "judge-overtake", DriverJudgement.Graded(grade, sentence, Variant("grade", 2)),
                        "position_gain_held_without_new_damage_or_incidents", 4, TimeSpan.FromSeconds(25));
                    lastPraise = now;
                    return;
                }
            }

            if (!lapCompleted || laps == null || laps.Count == 0) return;
            int lap = laps[laps.Count - 1].LapNumber;
            // Wieder im Tritt nach einer frustrierenden Phase (Rennstimmung des Rennkopfs).
            var mind = RaceMind.Latest;
            if (race && mind != null && mind.SessionId == s.SessionId && mind.Fresh(now))
            {
                if (mind.Mood == DriverMoodState.Frustration) frustratedLap = lap;
                else if ((mind.Mood == DriverMoodState.Flow || mind.Mood == DriverMoodState.Neutral) && frustratedLap > 0 && lap - frustratedLap <= 6 &&
                    laps[laps.Count - 1].Valid && now - lastAny >= AnyGap)
                {
                    frustratedLap = -100;
                    Offer(gs, now, "judge-recovered", DriverJudgement.Recovered(name, Variant("recovered", 5, alt => DriverJudgement.Recovered(name, alt))), "race_mind_mood_back_from_frustration_valid_lap", 3, TimeSpan.FromSeconds(30));
                    lastPraise = now;
                    return;
                }
            }
            if (race && s.CompletedLaps >= 3 && lap - lastSlideLap >= 4)
            {
                int lost = DriverJudgement.PositionsLost(laps, 2);
                if (lost >= 2)
                {
                    lastSlideLap = lap;
                    Offer(gs, now, "judge-slide", DriverJudgement.Slide(name, lost, 2, Variant("slide", 5, alt => DriverJudgement.Slide(name, lost, 2, alt))), "lap_memory_positions_lost_without_own_stop", 4, TimeSpan.FromSeconds(30));
                    return;
                }
            }
            if (now - lastPraise < PraiseGap || now - lastAny < AnyGap) return;
            if (race)
            {
                int defended = DriverJudgement.DefendedLaps(laps, out string attacker);
                bool again = attacker != defendedAttacker || lap - lastDefenceLap >= 4;
                if (defended >= 2 && again && AttackerFaster(gs, attacker, out string attackerName))
                {
                    lastDefenceLap = lap; defendedAttacker = attacker;
                    Offer(gs, now, "judge-defence", DriverJudgement.Defence(name, names ? attackerName : null, defended, Variant("defence", 5, alt => DriverJudgement.Defence(name, names ? attackerName : null, defended, alt))),
                        "lap_memory_same_faster_car_within_one_second_position_kept", 4, TimeSpan.FromSeconds(30));
                    lastPraise = now;
                    return;
                }
            }
            if ((race || s.SessionType == SessionType.Practice) && lap - lastConsistencyLap >= 6)
            {
                float spread = DriverJudgement.Spread(laps, DriverJudgement.ConsistencyLaps, out _);
                if (spread >= 0 && spread <= DriverJudgement.ConsistencySpread)
                {
                    lastConsistencyLap = lap;
                    Offer(gs, now, "judge-consistency", DriverJudgement.Consistency(name, DriverJudgement.ConsistencyLaps, spread, Variant("consistency", 5, alt => DriverJudgement.Consistency(name, DriverJudgement.ConsistencyLaps, spread, alt))),
                        "five_clean_consecutive_laps_within_half_a_second", 3, TimeSpan.FromSeconds(30));
                    lastPraise = now;
                    return;
                }
            }
            // Rob 20.11.: Bewertung der eigenen Runde – höchstens alle zwei Runden, gleiche Note erst nach fünf Runden wieder.
            if (race && s.CompletedLaps >= 3)
            {
                var grade = LapGrade.Of(laps, out float behindBest);
                if (grade.HasValue && (grade != lastGrade && lap - lastGradeLap >= 2 || lap - lastGradeLap >= 5))
                {
                    lastGrade = grade; lastGradeLap = lap;
                    Offer(gs, now, "judge-lap", LapGrade.Text(grade.Value, behindBest, name), "clean_lap_vs_own_best_" + grade.Value + "_" + behindBest.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture), 2, TimeSpan.FromSeconds(25));
                    if (grade.Value <= LapGrade.Grade.Good) lastPraise = now;
                }
            }
        }

        private LapGrade.Grade? lastGrade;
        private int lastGradeLap = -100;

        private static bool AttackerFaster(GameStateData gs, string identity, out string name)
        {
            name = null;
            var hit = gs.OpponentData.FirstOrDefault(p => p.Value != null && RaceReader.Identity(p.Key, p.Value) == identity);
            var op = hit.Value;
            if (op == null) return false;
            if (op.CanUseName) name = RadioPhraseCatalog.SafeRivalName(op.DriverRawName);
            float mine = gs.SessionData.PlayerLapTimeSessionBest;
            return op.CurrentBestLapTime > 0 && mine > 0 && op.CurrentBestLapTime < mine - .1f;
        }

        private void ObserveImpact(GameStateData gs, DateTime now, bool green)
        {
            var s = gs.SessionData;
            int incidents = Incidents(s);
            bool hit = false;
            if (incidents >= 0 && lastIncidents >= 0 && incidents - lastIncidents >= 2) hit = true; // Kontaktwertung, nicht nur Streckenverlassen
            lastIncidents = incidents;
            // Einschlag-Zeitpunkt, den Crew Chief je Simulation schon pflegt (LMU/rF2: Zeitpunkt des letzten Einschlags aus der
            // Telemetrie; AMS2: Kollision über Schwelle; iRacing: Reparatur nötig). Damit nicht jeder Kerb-Kontakt Mitgefühl
            // auslöst, zählt er erst mit spürbarem Tempoverlust (≥ 5 m/s binnen 2 s) oder neuem Schaden.
            float impactTime = gs.CarDamageData == null ? -1 : gs.CarDamageData.LastImpactTime;
            if (impactBaseline && impactTime > 0 && impactTime != lastImpactTime) impactCandidateUtc = now;
            lastImpactTime = impactTime; impactBaseline = true; // erster Wert ist nur Ausgangslage (Einschlag vor Sitzungsbeginn)
            float speed = gs.PositionAndMotionData.CarSpeed;
            while (speeds.Count > 0 && now - speeds.Peek().Key > TimeSpan.FromSeconds(3)) speeds.Dequeue();
            speeds.Enqueue(new KeyValuePair<DateTime, float>(now, speed));
            if (impactCandidateUtc != DateTime.MinValue)
            {
                if (now - impactCandidateUtc > TimeSpan.FromSeconds(2)) impactCandidateUtc = DateTime.MinValue;
                else if (SpeedLoss(speeds, impactCandidateUtc) >= 5f) { hit = true; impactCandidateUtc = DateTime.MinValue; }
            }
            float d = ImpactDamage(gs.CarDamageData);
            while (damage.Count > 0 && now - damage.Peek().Key > TimeSpan.FromSeconds(3)) damage.Dequeue();
            if (d >= 0)
            {
                if (damage.Count > 0 && d - damage.Min(p => p.Value) >= 2f) hit = true;
                damage.Enqueue(new KeyValuePair<DateTime, float>(now, d));
            }
            if (!hit || !green || s.SessionType != SessionType.Race && s.SessionType != SessionType.Practice && s.SessionType != SessionType.Qualify) return;
            if (now - lastImpact < TimeSpan.FromSeconds(10)) { lastImpact = now; return; } // derselbe Abflug
            impactRepeated = lastImpact != DateTime.MinValue && now - lastImpact < TimeSpan.FromMinutes(4);
            // Kontakt direkt beim Überholen: kein Mitgefühl, sondern später ein ehrlicher Satz zum Manöver.
            if (overtake != null && now >= overtake.Utc && now - overtake.Utc < TimeSpan.FromSeconds(15) && !IncidentWatch.IsSerious(gs.CarDamageData))
                overtake.Rough = true;
            else { impactUtc = now; overtake = null; }
            lastImpact = now; damage.Clear(); impactCandidateUtc = DateTime.MinValue; spinUtc = DateTime.MinValue;
        }

        private void ObservePositions(GameStateData gs, DateTime now, bool racingGreen)
        {
            int pos = gs.SessionData.ClassPosition;
            if (!racingGreen || pos <= 0 || gs.PitData.InPitlane || gs.PitData.OnOutLap) { positions.Clear(); return; } // eigener Stopp ist kein Platzverlust
            if (positions.Count > 0 && positions.Last().Value != pos) lastPositionChange = now;
            while (positions.Count > 0 && (now < positions.Peek().Key || now - positions.Peek().Key > DropWindow)) positions.Dequeue();
            if (positions.Count == 0 || positions.Last().Value != pos || now - positions.Last().Key > TimeSpan.FromSeconds(1))
                positions.Enqueue(new KeyValuePair<DateTime, int>(now, pos));
        }

        /// <summary>Plätze, die im Fenster der letzten 45 s verloren gingen (aktueller Platz minus bester Platz im Fenster).</summary>
        private int LostInWindow(int pos) => pos <= 0 || positions.Count == 0 ? 0 : pos - positions.Min(p => p.Value);

        private void ObserveSpin(GameStateData gs, DateTime now, bool green)
        {
            if (!green) return;
            float speed = gs.PositionAndMotionData.CarSpeed;
            // „speeds“ hält die letzten 3 s (siehe ObserveImpact): von über 20 m/s auf unter 3 m/s ohne Box = Dreher oder Abflug.
            if (spinUtc == DateTime.MinValue && speed < 3 && speeds.Count > 0 && speeds.Max(p => p.Value) > 20 && now - lastImpact > TimeSpan.FromSeconds(15))
                spinUtc = now;
        }

        private void ObserveIncidents(SessionData s, DateTime now)
        {
            int incidents = Incidents(s);
            if (incidents < 0) return;
            while (incidentHistory.Count > 0 && (now < incidentHistory.Peek().Key || now - incidentHistory.Peek().Key > IncidentWindow)) incidentHistory.Dequeue();
            if (incidentHistory.Count == 0 || incidentHistory.Last().Value != incidents) incidentHistory.Enqueue(new KeyValuePair<DateTime, int>(now, incidents));
        }

        private int IncidentsAdded(SessionData s)
        {
            int incidents = Incidents(s);
            return incidents < 0 || incidentHistory.Count == 0 ? 0 : incidents - incidentHistory.Min(p => p.Value);
        }

        /// <summary>Höchstes Tempo kurz vor dem Einschlag minus geringstes Tempo danach (m/s).</summary>
        internal static float SpeedLoss(IEnumerable<KeyValuePair<DateTime, float>> samples, DateTime impact)
        {
            var list = samples.ToList();
            var before = list.Where(p => p.Key <= impact && impact - p.Key <= TimeSpan.FromSeconds(1)).Select(p => p.Value).ToList();
            var after = list.Where(p => p.Key >= impact).Select(p => p.Value).ToList();
            return before.Count == 0 || after.Count == 0 ? 0 : before.Max() - after.Min();
        }

        private void ObserveOvertake(GameStateData gs, IList<LapRecord> laps, bool names, DateTime now, bool green)
        {
            var s = gs.SessionData;
            int pos = s.ClassPosition;
            if (pos <= 0) { lastPosition = -1; return; }
            int before = lastPosition; lastPosition = pos;
            string behindBefore = lastBehindIdentity;
            var behindNow = RaceDataTools.Neighbour(gs, false);
            var behindKey = behindNow == null ? null : gs.OpponentData.FirstOrDefault(p => ReferenceEquals(p.Value, behindNow)).Key;
            lastBehindIdentity = behindKey == null ? null : RaceReader.Identity(behindKey, behindNow);
            if (before <= 0) return;
            if (overtake != null && pos > overtake.Position)
            {
                // Platz gleich wieder verloren. Vom selben Auto kurz danach: ein Konter, auf den die Crew reagiert.
                var front = RaceDataTools.Neighbour(gs, true);
                var frontKey = front == null ? null : gs.OpponentData.FirstOrDefault(p => ReferenceEquals(p.Value, front)).Key;
                if (front != null && frontKey != null && overtake.PassedIdentity != null && RaceReader.Identity(frontKey, front) == overtake.PassedIdentity &&
                    now >= overtake.Utc && now - overtake.Utc < CounterWindow && green && !gs.PitData.InPitlane)
                    countered = overtake;
                overtake = null;
            }
            if (pos == before + 1 && green && !gs.PitData.InPitlane)
            {
                // Ein Platz verloren: Wer steht jetzt direkt vor uns? Nur ein Gegner auf der Strecke (kein eigener Stopp).
                var by = RaceDataTools.Neighbour(gs, true);
                var byKey = by == null ? null : gs.OpponentData.FirstOrDefault(p => ReferenceEquals(p.Value, by)).Key;
                // Wer uns überholt, war vorher direkt hinter uns. Sonst ist es ein Sprung der Zeitnahme, kein verlorener Zweikampf.
                if (by != null && !by.InPits && byKey != null && behindBefore != null && RaceReader.Identity(byKey, by) == behindBefore)
                {
                    if (passedBy.Count > 32) passedBy.Clear();
                    passedBy[RaceReader.Identity(byKey, by)] = now;
                }
            }
            if (pos != before - 1 || !green || s.CompletedLaps < 1) return;
            var passed = RaceDataTools.Neighbour(gs, false);
            if (passed == null || passed.InPits || passed.isEnteringPits()) return; // Platz durch Boxenstopp des Gegners ist kein Überholmanöver
            // LMU 18.11.: „du bist trotzdem vorbei“ – Rob hatte niemanden überholt, der Gegner stand weit weg (Garage/Unfall).
            // Lob nur, wenn der Überholte jetzt wirklich auf der Strecke dicht hinter uns fährt.
            if (!PassedOnTrack(gs, passed)) return;
            // 0.53.3 (iRacing Summit Point 12.12.): „Jawohl, starkes Manöver gegen Joshua C Brown!“ – Brown stand nach einem Dreher
            // auf der Strecke, Sara hatte ihn gerade als stehendes Auto gemeldet. An einem stehenden oder sehr langsamen Auto
            // vorbeizufahren ist kein Überholmanöver.
            if (PassedSlowCar(passed.Speed, gs.PositionAndMotionData.CarSpeed)) return;
            var key = gs.OpponentData.FirstOrDefault(p => ReferenceEquals(p.Value, passed)).Key;
            float mine = s.PlayerLapTimeSessionBest;
            overtake = new Pending
            {
                Utc = now, Position = pos, Incidents = Incidents(s), Damage = ImpactDamage(gs.CarDamageData),
                Cuts = gs.PenaltiesData.CutTrackWarnings, LapValid = s.CurrentLapIsValid,
                PassedName = names && passed.CanUseName ? RadioPhraseCatalog.SafeRivalName(passed.DriverRawName) : null,
                PassedIdentity = key == null ? null : RaceReader.Identity(key, passed),
                Stronger = passed.CurrentBestLapTime > 0 && mine > 0 && passed.CurrentBestLapTime < mine - .1f
            };
            // LMU Sebring 24.11.: „Den Platz gegen Agostini hast du dir zurückgeholt“ – Agostini lag nie hinter Rob. Ein Platz, der nur
            // für einen Augenblick wechselt (Zeitnahme an der Linie, Seite an Seite), ist kein verlorener Platz.
            if (overtake.PassedIdentity != null && passedBy.TryGetValue(overtake.PassedIdentity, out var lostAt) && now >= lostAt &&
                now - lostAt >= RetakeMinimumLost && now - lostAt < RetakeWindow)
                overtake.Retake = true;
            // Kontakt kurz vor dem Platzwechsel gehört zum Manöver: statt Mitgefühl später ein Satz zum Überholen.
            if (lastImpact != DateTime.MinValue && now >= lastImpact && now - lastImpact < TimeSpan.FromSeconds(5) && !IncidentWatch.IsSerious(gs.CarDamageData))
            { overtake.Rough = true; impactUtc = DateTime.MinValue; }
            // 0.50 (iRacing Suzuka 06.12.): 4x-Kontakt um 19:25:00, Platz um 19:25:05, um 19:25:18 „sauber gemacht, ohne Berührung vorbei“.
            // Neue Vorfallpunkte bis 15 s vor dem Platzwechsel gehören zum Manöver.
            if (IncidentsRoseBefore(incidentHistory, Incidents(s), now, ContactLookback)) overtake.Rough = true;
        }

        /// <summary>Der Überholte stand oder rollte nur (unter 12 m/s oder unter der Hälfte von Robs Tempo).</summary>
        internal static bool PassedSlowCar(float passedSpeed, float ownSpeed) =>
            passedSpeed >= 0 && (passedSpeed < 12f || ownSpeed > 0 && passedSpeed < .5f * ownSpeed);

        /// <summary>Zeitraum vor einem Platzwechsel, in dem neue Vorfallpunkte zum Manöver zählen.</summary>
        internal static readonly TimeSpan ContactLookback = TimeSpan.FromSeconds(15);

        /// <summary>Sind die Vorfallpunkte in den letzten <paramref name="window"/> vor <paramref name="now"/> gestiegen?</summary>
        internal static bool IncidentsRoseBefore(IEnumerable<KeyValuePair<DateTime, int>> history, int current, DateTime now, TimeSpan window)
        {
            if (current < 0 || history == null) return false;
            int? before = null;
            foreach (var p in history) if (p.Key <= now - window) before = p.Value;
            if (before == null) before = history.Where(p => p.Key <= now).Select(p => (int?)p.Value).FirstOrDefault();
            return before.HasValue && current > before.Value && history.Any(p => p.Key > now - window && p.Key <= now && p.Value > before.Value);
        }

        internal const float PassEvidenceMetres = 300;

        /// <summary>Der Überholte liegt in der Renndistanz knapp hinter uns und fährt (kein Platzgewinn durch Ausfall oder Garage).</summary>
        internal static bool PassedOnTrack(GameStateData gs, OpponentData passed)
        {
            float length = gs?.SessionData.TrackDefinition?.trackLength ?? 0;
            if (passed == null || length <= 100 || passed.Speed < 5 || passed.DistanceRoundTrack < 0) return false;
            double own = (double)gs.SessionData.CompletedLaps * length + gs.PositionAndMotionData.DistanceRoundTrack;
            double rival = (double)passed.CompletedLaps * length + passed.DistanceRoundTrack;
            double behind = own - rival;
            return behind > 0 && behind <= PassEvidenceMetres;
        }

        private void Offer(GameStateData gs, DateTime now, string topic, string text, string evidence, int priority, TimeSpan life)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            lastAny = now;
            call = new ObservedRaceCall
            {
                Topic = topic, Text = text.Trim(), Evidence = evidence, Member = TeamMember.Ben, Priority = priority,
                Position = -1, SessionId = gs.SessionData.SessionId, SessionType = gs.SessionData.SessionType, DetectedUtc = now, ExpiresUtc = now.Add(life),
                AdditionalValidity = live => !live.PitData.InPitlane && !live.FlagData.isLocalYellow
            };
            // Audit 25.11. (P3.2/P3.3): Urteile zu einem Platzwechsel („zurückgeholt“, „Revanche“, Plätze verloren) nennen den Platz
            // nicht ausdrücklich, gehören aber zur selben Lage. Mit dem Platz erkennt das Crew-Gedächtnis die Doppelung.
            if (topic.StartsWith("judge-overtake", StringComparison.Ordinal) || topic == "judge-retake" || topic == "judge-dropped" || topic == "judge-slide")
                call.StatedPosition = gs.SessionData.ClassPosition;
            // 0.48 (LMU Paul Ricard 05.12.): „Platz zurückgeholt“ kam, als der Gegner schon wieder vorbei war. Lob für einen Platzgewinn
            // gilt nur, solange Rob den Platz noch hält.
            if ((topic == "judge-overtake" || topic == "judge-retake") && call.StatedPosition > 0)
            {
                int held = call.StatedPosition;
                call.AdditionalValidity = live => !live.PitData.InPitlane && !live.FlagData.isLocalYellow &&
                    live.SessionData.ClassPosition > 0 && live.SessionData.ClassPosition <= held;
            }
            LiveDiagnostics.Decision(topic, "detected", evidence, call.Text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) return null;
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Bewertung der eigenen Runde im Rennen (Rob 20.11.2026: „Kommentare für sehr gute, gute, mittelmäßige, mäßige und schlechte
    /// Aktionen haben gefehlt“). Maßstab ist Robs eigene persönliche Bestzeit dieses Rennens aus sauberen Runden; Box-, Out- und
    /// ungültige Runden zählen nicht. Neue persönliche Bestzeit meldet bereits die Rundenzeit-Ansage.
    /// </summary>
    internal static class LapGrade
    {
        internal enum Grade { VeryGood, Good, Medium, Weak, Bad }

        private static bool Clean(LapRecord l) => l != null && l.Valid && !l.InPitLap && l.LapTime > 10 && l.LapTime < 3600;

        /// <summary>Note der letzten Runde gegen die bisher beste saubere Runde; null ohne Vergleich oder bei neuer Bestzeit / Ausreißer.</summary>
        internal static Grade? Of(IList<LapRecord> laps, out float delta)
        {
            delta = 0;
            if (laps == null || laps.Count < 3) return null;
            var last = laps[laps.Count - 1];
            if (!Clean(last)) return null;
            var earlier = laps.Take(laps.Count - 1).Where(Clean).ToList();
            if (earlier.Count < 2) return null;
            float best = earlier.Min(l => l.LapTime);
            delta = last.LapTime - best;
            if (delta < 0) return null;            // neue persönliche Bestzeit: eigene Ansage
            if (delta > 15) return null;           // Zwischenfall oder Verkehr: sagen die anderen Meldungen
            return delta <= .15f ? Grade.VeryGood : delta <= .5f ? Grade.Good : delta <= 1.2f ? Grade.Medium : delta <= 3f ? Grade.Weak : Grade.Bad;
        }

        internal static string Text(Grade grade, float delta, string name)
        {
            string n = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            string d = GermanRadioText.Interval(delta);
            string[] o;
            switch (grade)
            {
                case Grade.VeryGood:
                    o = new[] {
                        RadioLanguage.Format("driver_judgement_watch.very_strong_lap_only_off_your", d),
                        RadioLanguage.Get("driver_judgement_watch.great_that_was_almost_your_personal"),
                        RadioLanguage.Format("driver_judgement_watch.top_lap_just_like_that_from", d),
                        RadioLanguage.Get("driver_judgement_watch.that_s_spot_on_clean_and"),
                        RadioLanguage.Get("driver_judgement_watch.superbly_driven_the_pace_is_fully") };
                    break;
                case Grade.Good:
                    o = new[] {
                        RadioLanguage.Format("driver_judgement_watch.good_lap_off_your_personal_best", d),
                        RadioLanguage.Get("driver_judgement_watch.solid_the_rhythm_is_right"),
                        RadioLanguage.Format("driver_judgement_watch.good_pace_just_to_your_mark", d),
                        RadioLanguage.Get("driver_judgement_watch.clean_lap_keep_it_up"),
                        RadioLanguage.Get("driver_judgement_watch.good_consistent_and_quick") };
                    break;
                case Grade.Medium:
                    o = new[] {
                        RadioLanguage.Format("driver_judgement_watch.okay_but_there_s_still_in", d),
                        RadioLanguage.Format("driver_judgement_watch.average_lap_slower_than_your_personal", d),
                        RadioLanguage.Format("driver_judgement_watch.solid_but_not_quite_on_the", d),
                        RadioLanguage.Format("driver_judgement_watch.given_away_focus_on_your_braking", d),
                        RadioLanguage.Format("driver_judgement_watch.there_s_more_to_come_in", d) };
                    break;
                case Grade.Weak:
                    o = new[] {
                        RadioLanguage.Format("driver_judgement_watch.that_one_was_weaker_slower_stay", d),
                        RadioLanguage.Format("driver_judgement_watch.lost_don_t_rush_clean_lines", d),
                        RadioLanguage.Get("driver_judgement_watch.so_so_lap_let_it_go"),
                        RadioLanguage.Format("driver_judgement_watch.time_went_missing_there_back_to", d),
                        RadioLanguage.Format("driver_judgement_watch.a_bit_sticky_off_your_mark", d) };
                    break;
                default:
                    o = new[] {
                        RadioLanguage.Format("driver_judgement_watch.that_wasn_t_a_good_lap", d),
                        RadioLanguage.Format("driver_judgement_watch.slower_than_your_personal_best_easy", d),
                        RadioLanguage.Get("driver_judgement_watch.bad_lap_forget_it_the_next"),
                        RadioLanguage.Format("driver_judgement_watch.a_lot_of_time_dropped_clean", d),
                        RadioLanguage.Get("driver_judgement_watch.that_one_went_wrong_focus_clean") };
                    break;
            }
            string text = RadioVariants.Pick("lap-grade-" + grade, o);
            return n != null && grade <= Grade.Good ? RadioPhraseCatalog.Address(text, n) : text;
        }
    }
}
