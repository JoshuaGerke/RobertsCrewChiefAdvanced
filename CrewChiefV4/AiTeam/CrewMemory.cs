using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Gemeinsames Crew-Gedächtnis (Rob 17.11.2026, Masterprompt C1): Was hat die Crew wann gesagt – über alle Wächter
    /// hinweg. Bisher hatte jeder Wächter nur seine eigene Sperre; kamen zwei Wächter auf denselben Satz, hörte Rob ihn
    /// doppelt (Bathurst: „Rafa Rivera: 2:03,178 …“). Derselbe Satz (ohne Satzzeichen, Groß/klein) wird innerhalb von
    /// vier Minuten nicht wiederholt. Sicherheits- und Warnmeldungen sind ausgenommen: Die müssen immer durch.
    /// </summary>
    internal sealed class CrewMemory
    {
        internal static readonly TimeSpan Window = TimeSpan.FromMinutes(4);
        /// <summary>RRCA 2.0 (6.3): Wie lange ein gemeldeter eigener Platz als „schon gesagt“ gilt.</summary>
        internal static readonly TimeSpan PositionWindow = TimeSpan.FromSeconds(90);
        internal static readonly TimeSpan RoutinePositionWindow = TimeSpan.FromSeconds(20);
        private readonly Dictionary<string, DateTime> said = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTime> events = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private readonly Dictionary<string, KeyValuePair<string, DateTime>> observations = new Dictionary<string, KeyValuePair<string, DateTime>>(StringComparer.Ordinal);
        /// <summary>
        /// 0.54 (RaceRoom Daytona 21.12., 21:15:05): „Zoran Mučalov hat dich erwischt, Klassenplatz 7“ wurde verworfen, bevor Rob es
        /// hörte. Weil dazwischen eine Bewertung mit demselben Platz vorgemerkt und auch verworfen war, blieb Platz 7 als „schon
        /// gemeldet“ stehen und der neue Anlauf entfiel. Jede vorgemerkte Platzmeldung hat jetzt ihren eigenen Eintrag; verworfen
        /// wird genau dieser, gültig ist der letzte übrige.
        /// </summary>
        private sealed class PositionReport { public int Position, Session; public DateTime Utc; public ObservedRaceCall Call; }
        private const int PositionReports = 8;
        private readonly List<PositionReport> positionReports = new List<PositionReport>();
        private PositionReport LastReport => positionReports.Count == 0 ? null : positionReports[positionReports.Count - 1];

        /// <summary>Nennt die Ansage Robs Platz als Zahl? Bewertungen (judge-*) gehören zum selben Platz, sagen ihn aber nicht.</summary>
        internal static bool NamesPlace(ObservedRaceCall call) =>
            call != null && call.StatedPosition > 0 && !(call.Topic ?? "").StartsWith("judge-", StringComparison.Ordinal);
        private readonly object gate = new object();

        internal static string Normalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var b = new StringBuilder(text.Length);
            foreach (char c in text.ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) b.Append(c);
                else if (b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' ');
            string n = b.ToString().Trim();
            return n.Length < 8 ? null : n; // sehr kurze Sätze („Gelb.“) nicht unterdrücken
        }

        /// <summary>
        /// Sicherheit, Warnungen, Flaggen und Spotter laufen nie über das Gedächtnis. Die im Cockpit eingestellten Funkberichte auch
        /// nicht (AMS2 Spa 23.11.: Rennstatus alle 120 s kam fast nie, „Auto in Ordnung“ und Rennfortschritt fielen als „derselbe
        /// Satz“ weg). Ob ein unveränderter Bericht im Modus Normal gebündelt wird, entscheidet allein der Funkplan.
        /// </summary>
        internal static bool Exempt(ObservedRaceCall call) =>
            call == null || call.Priority >= 6 || call.Member == TeamMember.Sara || RaceMind.RoutineReport(call) ||
            (call.Topic ?? "").StartsWith("warning-", StringComparison.Ordinal) || (call.Topic ?? "").StartsWith("race-hazard", StringComparison.Ordinal) ||
            (call.Topic ?? "").StartsWith("flag", StringComparison.Ordinal) || (call.Topic ?? "").StartsWith("spotter", StringComparison.Ordinal);

        internal bool SaidRecently(ObservedRaceCall call, DateTime now)
        {
            if (Exempt(call)) return false;
            string key = Normalize(call.Text);
            if (key == null) return false;
            lock (gate) return said.TryGetValue(key, out var when) && now >= when && now - when < Window;
        }

        /// <summary>
        /// RRCA 2.0 (6.3) Semantische Wiederholsperre: Bringt die Ansage nichts Neues? Gleiche Ereignis-ID binnen vier Minuten,
        /// oder sie nennt nur denselben eigenen Klassenplatz, den die Crew in den letzten 90 s schon gemeldet hat (Mosport 16.11.:
        /// „guter Start, jetzt Platz 14“ und eine Sekunde später „du liegst jetzt auf Position 14“). Sicherheit und Warnungen
        /// sind ausgenommen; ein neuer Platz ist immer neu.
        /// </summary>
        internal bool NothingNew(ObservedRaceCall call, DateTime now, out string reason, int knownPosition = 0)
        {
            reason = null;
            // Ob ein Platz neu ist, entscheidet, was Rob zuletzt gehört hat, nicht wann die Zahl schon einmal fiel (Zandvoort 25.12.: Platz 10
            // ging an Luca Toni verloren und wurde verschwiegen, weil Platz 10 siebzig Sekunden vorher schon gemeldet war).
            if (knownPosition > 0 && ActiveRaceObserver.PlaceNews(call.Topic) && call.StatedPosition > 0 && call.StatedPosition != knownPosition) return false;
            if (RaceMind.RoutineReport(call))
            {
                // Mosport 16.11. bleibt gültig: Ein eingestellter Bericht wiederholt den gerade gemeldeten Platz nicht im selben Atemzug.
                lock (gate)
                    if (SamePlace(call, now, RoutinePositionWindow)) { reason = "crew_memory_position_just_reported"; return true; }
                return false;
            }
            if (Exempt(call)) return false;
            lock (gate)
            {
                if (call.SemanticKey != null && events.TryGetValue(call.SemanticKey, out var when) && now >= when && now - when < Window)
                { reason = "crew_memory_same_event"; return true; }
                if (call.ObservationKey != null && observations.TryGetValue(call.ObservationKey, out var seen) &&
                    seen.Key != call.ObservationSource && now >= seen.Value && now - seen.Value < Window)
                { reason = "crew_memory_same_observation_other_source"; return true; }
                // RaceRoom Road America 02.12.: Bewertungen nach Überholen/Zurückholen fielen weg, weil die Platzmeldung erst
                // vorgemerkt war (oder 90 s zurücklag). Für judge-* gilt die Platzregel 20 s; läuft die Platzmeldung noch nicht, wartet sie.
                bool judge = (call.Topic ?? "").StartsWith("judge-", StringComparison.Ordinal);
                if (SamePlace(call, now, judge ? RoutinePositionWindow : PositionWindow))
                {
                    var by = LastReport.Call;
                    reason = judge && by != null && !ReferenceEquals(by, call) && by.DeliveryStartedUtc == DateTime.MinValue && !by.DeliveryFailed ?
                        PositionReportPending : "crew_memory_position_already_reported";
                    return true;
                }
            }
            return false;
        }

        private bool SamePlace(ObservedRaceCall call, DateTime now, TimeSpan window)
        {
            // Eine Bewertung („Kopf hoch, weiter“) nennt den Platz nicht; die Platzmeldung danach ist also noch neu.
            var last = ActiveRaceObserver.PlaceNews(call.Topic) ? positionReports.LastOrDefault(r => NamesPlace(r.Call)) : LastReport;
            return call.StatedPosition > 0 && call.Topic != "pit-rejoin" && last != null && call.SessionId == last.Session && call.StatedPosition == last.Position &&
                now >= last.Utc && now - last.Utc < window;
        }

        internal const string PositionReportPending = "crew_memory_position_report_pending";

        internal void Remember(ObservedRaceCall call, DateTime now)
        {
            if (call != null)
                lock (gate)
                {
                    if (call.SemanticKey != null)
                    {
                        if (events.Count > 200)
                            foreach (var old in events.Where(p => now - p.Value > Window).Select(p => p.Key).ToArray()) events.Remove(old);
                        events[call.SemanticKey] = now;
                    }
                    if (call.ObservationKey != null)
                    {
                        if (observations.Count > 200)
                            foreach (var old in observations.Where(p => now - p.Value.Value > Window).Select(p => p.Key).ToArray()) observations.Remove(old);
                        observations[call.ObservationKey] = new KeyValuePair<string, DateTime>(call.ObservationSource, now);
                    }
                    if (call.StatedPosition > 0)
                    {
                        if (positionReports.Count >= PositionReports) positionReports.RemoveAt(0);
                        positionReports.Add(new PositionReport { Position = call.StatedPosition, Session = call.SessionId, Utc = now, Call = call });
                    }
                }
            string key = call == null ? null : Normalize(call.Text);
            if (key == null) return;
            lock (gate)
            {
                if (said.Count > 200)
                    foreach (var old in said.Where(p => now - p.Value > Window).Select(p => p.Key).ToArray()) said.Remove(old);
                said[key] = now;
            }
        }

        /// <summary>
        /// LMU Sebring 24.11.: Eine Meldung wurde vorgemerkt, kam aber nie bei Rob an (Funk belegt, Fakten geändert, Spotter
        /// daneben). Beim nächsten Anlauf galt sie als „derselbe Satz“ und fiel weg. Was nicht abgespielt wurde, gilt nicht als gesagt.
        /// Nur der Eintrag dieses Anlaufs wird entfernt; wurde derselbe Satz inzwischen anders gesprochen, bleibt er.
        /// </summary>
        internal void Forget(ObservedRaceCall call, DateTime rememberedAt)
        {
            if (call == null) return;
            string key = Normalize(call.Text);
            lock (gate)
            {
                if (key != null && said.TryGetValue(key, out var when) && when == rememberedAt) said.Remove(key);
                if (call.SemanticKey != null && events.TryGetValue(call.SemanticKey, out var ev) && ev == rememberedAt) events.Remove(call.SemanticKey);
                if (call.ObservationKey != null && observations.TryGetValue(call.ObservationKey, out var ob) && ob.Value == rememberedAt &&
                    ob.Key == call.ObservationSource) observations.Remove(call.ObservationKey);
                positionReports.RemoveAll(r => ReferenceEquals(r.Call, call) && r.Utc == rememberedAt);
            }
        }

        internal void Clear() { lock (gate) { said.Clear(); events.Clear(); observations.Clear(); positionReports.Clear(); } }
    }

    /// <summary>
    /// 0.46 (Buenos Aires 04.12., 19:30:30 und 19:30:37): Ben sagte „Visión kommt näher – 0,5 Sekunden Polster“ und sieben Sekunden
    /// später im eingestellten Abstandsbericht „Visión liegt 0,5 Sekunden hinter dir“. Gesprochene Abstände je Gegner werden 20 s
    /// gemerkt; der Routinebericht lässt einen Satz weg, der denselben Abstand zum selben Gegner nur wiederholt. Bleibt nichts übrig,
    /// entfällt der Bericht dieses Mal.
    /// </summary>
    internal sealed class GapEcho
    {
        internal static readonly GapEcho Shared = new GapEcho();
        internal static readonly TimeSpan Window = TimeSpan.FromSeconds(20);
        internal const double SameGap = .15;
        private static readonly System.Text.RegularExpressions.Regex Sentence = new System.Text.RegularExpressions.Regex(@"(?<=[.!?])\s+");
        private static readonly System.Text.RegularExpressions.Regex Gap = new System.Text.RegularExpressions.Regex(
            @"(?<i>\d+)(?:[,.](?<f>\d+))?\s*(?:Sekunden|Sekunde|seconds|second|segundos|segundo)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        private readonly Dictionary<string, KeyValuePair<double, DateTime>> said = new Dictionary<string, KeyValuePair<double, DateTime>>(StringComparer.OrdinalIgnoreCase);
        private readonly object gate = new object();

        internal void Reset() { lock (gate) { said.Clear(); clocks.Clear(); } }

        private static readonly System.Text.RegularExpressions.Regex Clock = new System.Text.RegularExpressions.Regex(@"\b\d{1,2}:\d{2}[,.]\d{3}\b");
        private readonly Dictionary<string, DateTime> clocks = new Dictionary<string, DateTime>();
        /// <summary>
        /// Daytona 26.12.: „deine schnellste Runde überhaupt hier! 1:48,788“ und 6 s später „1:48,788 für diese Runde“. Nennt der Satz nur eine
        /// Rundenzeit, die seit <paramref name="since"/> schon zu hören war?
        /// </summary>
        internal bool ClockSaid(string text, DateTime since)
        {
            var m = Clock.Matches(text ?? "");
            if (m.Count != 1) return false;
            lock (gate) return clocks.TryGetValue(m[0].Value, out var at) && at >= since;
        }

        private static bool OneFact(string sentence, IList<string> names, out string name, out double gap)
        {
            name = null; gap = double.NaN;
            var m = Gap.Matches(sentence);
            if (m.Count != 1) return false;
            string f = m[0].Groups["f"].Success ? m[0].Groups["f"].Value : "0";
            gap = double.Parse(m[0].Groups["i"].Value + "." + f, System.Globalization.CultureInfo.InvariantCulture);
            var found = (names ?? new string[0]).Where(n => !string.IsNullOrWhiteSpace(n) && n.Length >= 2 &&
                sentence.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (found.Count != 1) return false;
            name = found[0];
            return true;
        }

        /// <summary>Zuletzt genannter Abstand zu diesem Fahrer, gleich von wem (höchstens fünf Minuten alt).</summary>
        internal bool LastSaid(string name, DateTime now, out double gap, out DateTime at)
        {
            gap = double.NaN; at = DateTime.MinValue;
            if (string.IsNullOrEmpty(name)) return false;
            lock (gate)
            {
                if (!said.TryGetValue(name, out var last) || now < last.Value || now - last.Value > TimeSpan.FromMinutes(5)) return false;
                gap = last.Key; at = last.Value; return true;
            }
        }

        /// <summary>Merkt die Abstände, die beim Abspielen gerade gesagt werden.</summary>
        internal void Note(string text, IEnumerable<string> names, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var list = names?.ToList();
            lock (gate)
            {
                foreach (string s in Sentence.Split(text))
                    if (OneFact(s, list, out var name, out var gap)) said[name] = new KeyValuePair<double, DateTime>(gap, now);
                if (said.Count > 64) said.Clear();
                if (clocks.Count > 64) clocks.Clear();
                foreach (System.Text.RegularExpressions.Match m in Clock.Matches(text)) clocks[m.Value] = now;
            }
        }

        /// <summary>Der Bericht ohne Sätze, die nur einen gerade gesagten Abstand wiederholen; "" wenn nichts übrig bleibt.</summary>
        internal string WithoutEcho(string text, IEnumerable<string> names, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            var list = names?.ToList();
            var kept = new List<string>();
            lock (gate)
                foreach (string s in Sentence.Split(text))
                {
                    if (OneFact(s, list, out var name, out var gap) && said.TryGetValue(name, out var before) &&
                        now >= before.Value && now - before.Value <= Window && Math.Abs(before.Key - gap) <= SameGap) continue;
                    kept.Add(s);
                }
            return string.Join(" ", kept).Trim();
        }
    }
}
