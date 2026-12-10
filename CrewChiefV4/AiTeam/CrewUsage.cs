using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// RRCA 0.52, Verbrauchsübersicht (Rob 10.12.): Was kostet ein Rennen? ElevenLabs-Zeichen und Credits (Flash/Turbo 0,5 je
    /// Zeichen, sonst 1), OpenRouter-Tokens und Kosten in Dollar, je Session. Jede Session landet als Zeile in
    /// „RCCA-LiveDiagnostics\Verbrauch\verbrauch.csv“ (auch ohne Live-Diagnose), die Funkbilanz bekommt einen Abschnitt, und die
    /// Oberfläche zeigt Heute, Monat und den ElevenLabs-Rest bis zum nächsten Abrechnungstag (unter 10 % mit Warnung).
    /// </summary>
    internal static class CrewUsage
    {
        internal sealed class Counts
        {
            public string Sim, Track, SessionType;
            public DateTime StartUtc = DateTime.MinValue;
            public long ElChars, ElCachedChars, ElCalls, ElCacheHits, OrCalls, OrPrompt, OrCompletion;
            public double ElCredits, OrCostUsd;
            public bool Any => ElCalls > 0 || ElCacheHits > 0 || OrCalls > 0;
            public Counts Copy() => (Counts)MemberwiseClone();
            public void Add(Counts o)
            {
                ElChars += o.ElChars; ElCachedChars += o.ElCachedChars; ElCalls += o.ElCalls; ElCacheHits += o.ElCacheHits;
                OrCalls += o.OrCalls; OrPrompt += o.OrPrompt; OrCompletion += o.OrCompletion; ElCredits += o.ElCredits; OrCostUsd += o.OrCostUsd;
            }
        }

        private static readonly object gate = new object();
        private static Counts current = new Counts(), previous;
        private static string sessionKey;
        /// <summary>Im Test: eigener Ordner, damit die echte CSV unberührt bleibt.</summary>
        internal static string FolderOverride;
        internal static string Folder => FolderOverride ?? Path.Combine(LiveDiagnostics.DefaultFolder, "Verbrauch");
        internal static string CsvPath => Path.Combine(Folder, "verbrauch.csv");
        internal const string CsvHeader = "datum;start;sim;strecke;session;el_zeichen;el_cache_zeichen;el_credits;el_aufrufe;el_cache_treffer;or_aufrufe;or_prompt;or_completion;or_kosten_usd";

        static CrewUsage()
        {
            try { AppDomain.CurrentDomain.ProcessExit += (s, e) => CloseSession(); } catch (Exception) { }
        }

        /// <summary>Credits je Zeichen: Flash und Turbo kosten die Hälfte (ElevenLabs-Preisliste), alle anderen Modelle ein Credit.</summary>
        internal static double CreditFactor(string modelId)
        {
            string m = (modelId ?? "").ToLowerInvariant();
            return m.Contains("flash") || m.Contains("turbo") ? .5 : 1.0;
        }

        internal static void AddTts(string modelId, string text, bool cached)
        {
            int chars = (text ?? "").Length;
            lock (gate)
            {
                if (cached) { current.ElCacheHits++; current.ElCachedChars += chars; }
                else { current.ElCalls++; current.ElChars += chars; current.ElCredits += chars * CreditFactor(modelId); }
            }
        }

        internal static void AddChat(JObject usage)
        {
            lock (gate)
            {
                current.OrCalls++;
                if (usage == null) return;
                current.OrPrompt += (long?)usage["prompt_tokens"] ?? 0;
                current.OrCompletion += (long?)usage["completion_tokens"] ?? 0;
                // OpenRouter liefert die Kosten der Anfrage in „usage.cost“ (Credits = US-Dollar).
                var cost = usage["cost"];
                if (cost != null && (cost.Type == JTokenType.Float || cost.Type == JTokenType.Integer)) current.OrCostUsd += (double)cost;
            }
        }

        /// <summary>Jeder Tick: Wechselt die Session, wird die alte als CSV-Zeile geschrieben.</summary>
        internal static void Observe(string sim, string track, string sessionType, int sessionId, DateTime nowUtc)
        {
            string key = (sim ?? "") + "|" + (track ?? "") + "|" + (sessionType ?? "") + "|" + sessionId.ToString(CultureInfo.InvariantCulture);
            Counts done = null;
            lock (gate)
            {
                if (key == sessionKey) return;
                if (sessionKey != null && current.Any) done = current;
                if (done != null) previous = done;
                current = new Counts { Sim = sim, Track = track, SessionType = sessionType, StartUtc = nowUtc };
                sessionKey = key;
            }
            if (done != null) AppendCsv(done);
        }

        /// <summary>Am Programmende die laufende Session schreiben.</summary>
        internal static void CloseSession()
        {
            Counts done = null;
            lock (gate)
            {
                if (current.Any) { done = current; previous = done; current = new Counts { Sim = done.Sim, Track = done.Track, SessionType = done.SessionType, StartUtc = DateTime.UtcNow }; }
            }
            if (done != null) AppendCsv(done);
        }

        internal static void ResetForTests() { lock (gate) { current = new Counts(); previous = null; sessionKey = null; totalsKey = null; } subscription = null; }

        internal static Counts Current { get { lock (gate) return current.Copy(); } }

        /// <summary>Für die Funkbilanz: die laufende Session, wenn sie zur Sessionart passt, sonst die gerade beendete.</summary>
        internal static Counts For(string sessionType)
        {
            lock (gate)
            {
                if (current.Any && (sessionType == null || current.SessionType == sessionType)) return current.Copy();
                if (previous != null && (sessionType == null || previous.SessionType == sessionType)) return previous.Copy();
                return current.Any ? current.Copy() : null;
            }
        }

        private static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
        private static string De(double v, string f) => v.ToString(f, CultureInfo.GetCultureInfo("de-DE"));

        internal static string CsvLine(Counts c)
        {
            var local = (c.StartUtc == DateTime.MinValue ? DateTime.UtcNow : c.StartUtc).ToLocalTime();
            string clean(string s) => (s ?? "").Replace(";", ",").Replace("\r", " ").Replace("\n", " ");
            return string.Join(";", local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), local.ToString("HH:mm", CultureInfo.InvariantCulture),
                clean(c.Sim), clean(c.Track), clean(c.SessionType), c.ElChars, c.ElCachedChars, N(c.ElCredits, "0.0"), c.ElCalls, c.ElCacheHits,
                c.OrCalls, c.OrPrompt, c.OrCompletion, N(c.OrCostUsd, "0.0000"));
        }

        private static void AppendCsv(Counts c)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                bool fresh = !File.Exists(CsvPath);
                File.AppendAllText(CsvPath, (fresh ? CsvHeader + Environment.NewLine : "") + CsvLine(c) + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        /// <summary>Summen aus der CSV plus laufender Session: heute und im laufenden Monat (Ortszeit).</summary>
        private static string totalsKey; private static Counts cachedToday, cachedMonth;

        internal static void Totals(DateTime localNow, out Counts today, out Counts month)
        {
            today = new Counts(); month = new Counts();
            string key = null;
            try { key = CsvPath + "|" + localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + (File.Exists(CsvPath) ? File.GetLastWriteTimeUtc(CsvPath).Ticks : 0); } catch (Exception) { }
            lock (gate) if (key != null && key == totalsKey) { today = cachedToday.Copy(); month = cachedMonth.Copy(); }
            if (key == null || key != totalsKey)
            try
            {
                if (File.Exists(CsvPath))
                    foreach (string line in File.ReadLines(CsvPath).Skip(1))
                    {
                        var p = line.Split(';');
                        if (p.Length < 14 || !DateTime.TryParseExact(p[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
                        var c = new Counts();
                        long.TryParse(p[5], out c.ElChars); long.TryParse(p[6], out c.ElCachedChars);
                        double.TryParse(p[7], NumberStyles.Float, CultureInfo.InvariantCulture, out c.ElCredits);
                        long.TryParse(p[8], out c.ElCalls); long.TryParse(p[9], out c.ElCacheHits); long.TryParse(p[10], out c.OrCalls);
                        long.TryParse(p[11], out c.OrPrompt); long.TryParse(p[12], out c.OrCompletion);
                        double.TryParse(p[13], NumberStyles.Float, CultureInfo.InvariantCulture, out c.OrCostUsd);
                        if (day.Year == localNow.Year && day.Month == localNow.Month) { month.Add(c); if (day.Date == localNow.Date) today.Add(c); }
                    }
            }
            catch (Exception) { }
            finally { if (key != null && key != totalsKey) lock (gate) { totalsKey = key; cachedToday = today.Copy(); cachedMonth = month.Copy(); } }
            var live = Current;
            if (live.Any) { today.Add(live); month.Add(live); }
        }

        // ---------------------------------------------------------------- ElevenLabs-Abo

        internal sealed class Subscription
        {
            public long Used, Limit;
            public DateTime ResetUtc = DateTime.MinValue;
            public DateTime FetchedUtc;
            public long Left => Math.Max(0, Limit - Used);
            public bool Low => Limit > 0 && Left < Limit * .1;
        }

        private static Subscription subscription;
        private static int fetching;
        internal static Subscription Plan => Volatile.Read(ref subscription);

        internal static Subscription ParseSubscription(string json, DateTime nowUtc)
        {
            var o = JObject.Parse(json);
            var s = new Subscription { Used = (long?)o["character_count"] ?? 0, Limit = (long?)o["character_limit"] ?? 0, FetchedUtc = nowUtc };
            long? reset = (long?)o["next_character_count_reset_unix"];
            if (reset > 0) s.ResetUtc = DateTimeOffset.FromUnixTimeSeconds(reset.Value).UtcDateTime;
            return s;
        }

        /// <summary>Höchstens alle 10 Minuten (die Oberfläche fragt öfter); Fehler lassen den alten Stand stehen.</summary>
        internal static void RefreshPlan(Func<string, CancellationToken, Task<string>> getJson)
        {
            var s = Plan;
            if (getJson == null || s != null && DateTime.UtcNow - s.FetchedUtc < TimeSpan.FromMinutes(10)) return;
            if (Interlocked.Exchange(ref fetching, 1) == 1) return;
            Task.Run(async () =>
            {
                try
                {
                    using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                    {
                        string json = await getJson("/v1/user/subscription", cts.Token).ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(json)) Volatile.Write(ref subscription, ParseSubscription(json, DateTime.UtcNow));
                    }
                }
                catch (Exception) { var old = Plan; if (old != null) old.FetchedUtc = DateTime.UtcNow; }
                finally { Interlocked.Exchange(ref fetching, 0); }
            });
        }

        // ---------------------------------------------------------------- Anzeige

        /// <summary>Abschnitt für die Funkbilanz (Deutsch, wie der Rest des Berichts).</summary>
        internal static List<string> ReportLines(Counts c)
        {
            var lines = new List<string>();
            if (c == null || !c.Any) { lines.Add("Kein Verbrauch in dieser Session (keine Funksprüche über ElevenLabs, keine KI-Anfragen)."); return lines; }
            lines.Add("ElevenLabs: " + c.ElChars + " Zeichen in " + c.ElCalls + " Aufrufen, etwa " + De(c.ElCredits, "0") + " Credits" +
                (c.ElCacheHits > 0 ? "; aus dem Satz-Speicher: " + c.ElCacheHits + " Sätze, " + c.ElCachedChars + " Zeichen gespart" : "") + ".");
            lines.Add("OpenRouter: " + c.OrCalls + " Anfragen, " + c.OrPrompt + " Prompt- und " + c.OrCompletion + " Antwort-Tokens" +
                (c.OrCostUsd > 0 ? ", " + De(c.OrCostUsd, "0.0000") + " US-Dollar" : "") + ".");
            var plan = Plan;
            if (plan != null && plan.Limit > 0)
                lines.Add("ElevenLabs-Abo: " + plan.Left + " von " + plan.Limit + " Zeichen übrig" +
                    (plan.ResetUtc > DateTime.MinValue ? " bis " + plan.ResetUtc.ToLocalTime().ToString("dd.MM.", CultureInfo.InvariantCulture) : "") +
                    (plan.Low ? " – weniger als 10 %!" : "") + ".");
            return lines;
        }

        /// <summary>Daten für die Kachel in der Oberfläche; die Beschriftung übersetzt rrca.js.</summary>
        internal static JObject UiState(DateTime localNow)
        {
            Totals(localNow, out var today, out var month);
            JObject Part(Counts c) => new JObject { ["elChars"] = c.ElChars, ["elCredits"] = Math.Round(c.ElCredits), ["elSaved"] = c.ElCachedChars,
                ["orTokens"] = c.OrPrompt + c.OrCompletion, ["orUsd"] = Math.Round(c.OrCostUsd, 4) };
            var o = new JObject { ["today"] = Part(today), ["month"] = Part(month) };
            var plan = Plan;
            if (plan != null && plan.Limit > 0)
            {
                o["left"] = plan.Left; o["limit"] = plan.Limit; o["low"] = plan.Low;
                if (plan.ResetUtc > DateTime.MinValue) o["reset"] = plan.ResetUtc.ToLocalTime().ToString("dd.MM.", CultureInfo.InvariantCulture);
            }
            return o;
        }
    }

    /// <summary>
    /// RRCA 0.52: Satz-Speicher für feste, kurze Sätze ohne Zahlen („Grün, Grün, Grün!“, „Box, Box“, „Frei.“). Sie klingen jedes
    /// Mal gleich gut, kosten aber jedes Mal Credits und Wartezeit. Gespeichert wird das rohe PCM je Stimme, Modell, Sprache und
    /// Wortlaut, höchstens 2000 Sätze bzw. 200 MB; die ältesten fallen zuerst heraus.
    /// </summary>
    internal static class TtsPhraseCache
    {
        internal const int MaxChars = 48, MaxWords = 7, MaxFiles = 2000;
        internal const long MaxBytes = 200L * 1024 * 1024;
        internal static string FolderOverride;
        internal static volatile bool Disabled;
        internal static string Folder => FolderOverride ?? Path.Combine(Path.GetDirectoryName(LiveDiagnostics.DefaultFolder.TrimEnd('\\', '/')) ?? ".", "RCCA-TtsCache");

        /// <summary>Feste Sätze: kurz, ohne Ziffern, ohne Namen-Platzhalter. Alles mit Zahlen (Zeiten, Abstände, Plätze) wird immer neu gesprochen.</summary>
        internal static bool Cacheable(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (t.Length > MaxChars || t.Any(char.IsDigit)) return false;
            return t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length <= MaxWords;
        }

        internal static string Key(string voiceId, string modelId, string language, string text)
        {
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes((voiceId ?? "") + "\n" + (modelId ?? "") + "\n" + (language ?? "") + "\n" + text.Trim()));
                return string.Concat(h.Take(16).Select(b => b.ToString("x2")));
            }
        }

        internal static byte[] TryGet(string key)
        {
            if (Disabled) return null;
            try
            {
                string path = Path.Combine(Folder, key + ".pcm");
                if (!File.Exists(path)) return null;
                byte[] pcm = File.ReadAllBytes(path);
                if (pcm.Length == 0 || pcm.Length % 2 != 0) return null;
                File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
                return pcm;
            }
            catch (Exception) { return null; }
        }

        internal static void Put(string key, byte[] pcm)
        {
            if (Disabled || pcm == null || pcm.Length == 0 || pcm.Length % 2 != 0) return;
            try
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, key + ".pcm"), tmp = path + ".tmp";
                File.WriteAllBytes(tmp, pcm);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                Trim();
            }
            catch (Exception) { }
        }

        private static void Trim()
        {
            var files = new DirectoryInfo(Folder).GetFiles("*.pcm").OrderByDescending(f => f.LastAccessTimeUtc).ToList();
            long total = 0; int n = 0;
            foreach (var f in files)
            {
                total += f.Length; n++;
                if (n > MaxFiles || total > MaxBytes) try { f.Delete(); } catch (Exception) { }
            }
        }
    }
}
