using System;
using System.Collections.Generic;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Abwechslung im Funk (Rob 17.11.2026, RRCA 2.0 Abschnitt 6.2): Jede Ansage hat 4–6 gleichwertige Formulierungen.
    /// Gewählt wird wie aus einem Beutel: zufällig, aber ohne die zuletzt gehörten Formulierungen derselben Situation
    /// (Schlüssel) – bei sechs Varianten werden die letzten drei gemieden, bei weniger entsprechend weniger. Mit
    /// <see cref="Seed"/> ist die Folge reproduzierbar (Tests, Replay). In den Tests ist die Wahl außerdem fest auf die
    /// erste Formulierung stellbar (<see cref="Deterministic"/>), damit vorhandene Prüfungen des Wortlauts weiter gelten.
    /// </summary>
    internal static class RadioVariants
    {
        private static readonly object gate = new object();
        private static Random random = new Random();
        private static readonly Dictionary<string, List<int>> recent = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, KeyValuePair<int, DateTime>> held = new Dictionary<string, KeyValuePair<int, DateTime>>(StringComparer.Ordinal);

        /// <summary>
        /// So lange bleibt eine mit <see cref="At"/> gewählte Formulierung für denselben Zähler stehen. Die Auffrischung vor dem
        /// Sprechen (frische Zahlen) und der Abgleich „schon mitgesagt?“ bilden den Satz mit demselben Zähler neu – sie müssen
        /// dieselbe Formulierung bekommen (AMS2 Spa 23.11.), sonst würde z. B. die Restzeit im selben Funkspruch doppelt genannt.
        /// </summary>
        internal static readonly TimeSpan HoldFor = TimeSpan.FromMinutes(2);

        /// <summary>Nur für Tests: immer die erste Formulierung.</summary>
        internal static bool Deterministic { get; set; }

        /// <summary>
        /// 0.54: Rob ist im Zweikampf (Gegner näher als <see cref="BriefGapSeconds"/>). Dann kommen nur die kürzeren Fassungen zum Zug, sonst alle
        /// – so mischen sich kurze und lange Sätze von selbst nach Lage.
        /// </summary>
        internal static bool Brief { get => brief; set => brief = value; }
        private static volatile bool brief;
        internal const float BriefGapSeconds = 1.5f;

        internal static bool CloseFight(RaceGapMeasurement gap) => gap != null && gap.IsRaceGap && gap.Seconds > 0 && gap.Seconds < BriefGapSeconds;

        /// <summary>Im Zweikampf die kürzere Hälfte (mindestens zwei) der erlaubten Fassungen, sonst alle.</summary>
        internal static List<int> ForSituation(List<int> free, Func<int, int> length)
        {
            if (!brief || length == null || free == null || free.Count < 3) return free;
            var sorted = new List<int>(free);
            sorted.Sort((a, b) => length(a) != length(b) ? length(a).CompareTo(length(b)) : a.CompareTo(b));
            return sorted.GetRange(0, (sorted.Count + 1) / 2);
        }

        /// <summary>Kleinste erlaubte Zahl an Formulierungen je Ansage (Robs Vorgabe; seit „Funkfeuer“ 30.11.: 6, häufige Ansagen 8).</summary>
        internal const int Minimum = 6;

        /// <summary>Zielzahl für Ansagen, die in einem Rennen oft fallen (Flaggen, Abstände, Position, Boxenlimit, Restzeit).</summary>
        internal const int Frequent = 8;

        /// <summary>Höchstens so viele zuletzt gehörte Formulierungen werden gemieden.</summary>
        internal const int AvoidLast = 3;

        /// <summary>Reproduzierbare Folge (Tests, Replay): neuer Zufallsgenerator mit Startwert, Gedächtnis geleert.</summary>
        internal static void Seed(int seed) { lock (gate) { random = new Random(seed); recent.Clear(); held.Clear(); } }

        /// <summary>
        /// Gemeinsamer Zufall für alle Formulierungswahlen, auch die Vorlagen-Cursor im Satzkatalog. Josh 30.11.: Die 90-Minuten-
        /// Rennsimulationen (iRacing, AC EVO) scheiterten etwa jedes zweite Mal („ahead Lücke bei 3742.5 s“). Ursache: Der Cursor
        /// für die Abstandssätze würfelte mit einem eigenen, nicht setzbaren Zufall; je nach Satzlänge wurde gebündelt oder nicht,
        /// und der Takt verschob sich. Mit <see cref="Seed"/> ist jetzt die ganze Wahl reproduzierbar.
        /// </summary>
        internal static int Next(int maxExclusive) { lock (gate) return random.Next(maxExclusive); }

        /// <summary>Wie viele der letzten Formulierungen bei <paramref name="count"/> Varianten gemieden werden.</summary>
        internal static int Avoided(int count) => Math.Max(0, Math.Min(AvoidLast, count / 2));

        /// <summary>Zufällige Formulierung ohne die zuletzt gehörten je <paramref name="key"/>.</summary>
        internal static string Pick(string key, params string[] options)
        {
            if (options == null || options.Length == 0) return null;
            if (options.Length == 1 || Deterministic) return options[0];
            // Satzgedächtnis der ganzen Crew (Rob 23.11., Monza): was in den letzten Minuten tatsächlich zu hören war, kommt erst
            // wieder, wenn die anderen Formulierungen auch dran waren – egal, welche Stelle den Satz gebildet hat.
            DateTime now = PhraseMemory.Clock();
            lock (gate) return options[NextIndex(key ?? "", options.Length, i => PhraseMemory.LastHeard(options[i], now), i => (options[i] ?? "").Length)];
        }

        private static int NextIndex(string key, int count, Func<int, DateTime> lastHeard = null, Func<int, int> length = null)
        {
            if (!recent.TryGetValue(key, out var heard)) recent[key] = heard = new List<int>();
            heard.RemoveAll(i => i >= count);
            int avoid = Avoided(count);
            while (heard.Count > avoid) heard.RemoveAt(0);
            var free = new List<int>(count);
            for (int i = 0; i < count; i++) if (!heard.Contains(i)) free.Add(i);
            if (lastHeard != null)
            {
                var all = new List<int>(count);
                for (int i = 0; i < count; i++) all.Add(i);
                var fresh = PhraseMemory.Freshest(free.Count > 0 ? free : all, lastHeard);
                // Sind alle freien schon gehört, aber eine kürzlich gemiedene nicht, hat die ungehörte Vorrang.
                var unheard = PhraseMemory.Freshest(all, lastHeard);
                if (fresh.Count > 0 && lastHeard(fresh[0]) != DateTime.MinValue && unheard.Count > 0 && lastHeard(unheard[0]) == DateTime.MinValue)
                    fresh = unheard;
                if (fresh.Count > 0) free = fresh;
            }
            free = ForSituation(free, length);
            int pick = free.Count > 0 ? free[random.Next(free.Count)] : random.Next(count);
            heard.Add(pick);
            while (heard.Count > avoid) heard.RemoveAt(0);
            if (recent.Count > 512) recent.Clear(); // begrenztes Gedächtnis
            return pick;
        }

        /// <summary>
        /// Wahl für Stellen, die einen Variantenzähler führen. Früher feste Reihenfolge (1, 2, 3, 1, …) – Rob 30.11. („Funkfeuer“):
        /// zufällig wie <see cref="Pick"/>, ohne die zuletzt gehörten. Der Schlüssel ergibt sich aus dem festen Wortlaut der ersten
        /// Formulierung (Zahlen und Namen ändern ihn nicht). Derselbe Zähler ergibt für <see cref="HoldFor"/> dieselbe Formulierung.
        /// In den Tests (<see cref="Deterministic"/>) bleibt die alte Reihenfolge.
        /// </summary>
        internal static string At(int variant, params string[] options) => At(null, variant, options);

        /// <summary>0.54: mit festem Schlüssel, wenn die Sätze mit einem Namen beginnen – sonst hätte jeder Fahrer sein eigenes Gedächtnis.</summary>
        internal static string At(string fixedKey, int variant, params string[] options)
        {
            if (options == null || options.Length == 0) return null;
            if (Deterministic || options.Length == 1) return options[((variant % options.Length) + options.Length) % options.Length];
            string key = fixedKey ?? AutoKey(options), hold = key + "#" + variant;
            DateTime now = PhraseMemory.Clock();
            lock (gate)
            {
                if (held.TryGetValue(hold, out var chosen) && chosen.Key < options.Length && now >= chosen.Value && now - chosen.Value < HoldFor)
                    return options[chosen.Key];
                int i = NextIndex(key, options.Length, k => PhraseMemory.LastHeard(options[k], now), k => (options[k] ?? "").Length);
                if (held.Count > 512) held.Clear();
                held[hold] = new KeyValuePair<int, DateTime>(i, now);
                return options[i];
            }
        }

        /// <summary>
        /// Wie <see cref="At"/>, für Stellen, die bisher mit <c>liste[zähler++ % liste.Length]</c> reihum gewählt haben. Der Zähler läuft
        /// weiter (Tests prüfen die Reihenfolge), im Rennen entscheidet der Zufall mit Gedächtnis.
        /// </summary>
        internal static string Cycle(string key, ref int variant, params string[] options)
        {
            if (options == null || options.Length == 0) return null;
            int i = variant++;
            if (Deterministic || options.Length == 1) return options[((i % options.Length) + options.Length) % options.Length];
            return Pick(key ?? AutoKey(options), options);
        }

        /// <summary>Schlüssel aus dem festen Wortlaut: Ziffern raus, auf 40 Zeichen gekürzt, plus Zahl der Varianten.</summary>
        internal static string AutoKey(string[] options)
        {
            string first = options == null || options.Length == 0 || options[0] == null ? "" : options[0];
            var sb = new System.Text.StringBuilder(48);
            foreach (char c in first) { if (!char.IsDigit(c)) sb.Append(c); if (sb.Length >= 40) break; }
            return "auto:" + (options == null ? 0 : options.Length) + ":" + sb;
        }
    }
}
