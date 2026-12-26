using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Funkbilanz einer Session (Rob 04.12.: „wir basteln seit Wochen daran herum“). Zählt aus den Ereignissen der Live-Diagnose,
    /// was je Kategorie gesagt und was von welchem Filter weggelassen wurde, und welche Signale die Sim wirklich geliefert hat.
    /// Derselbe Code läuft live (gefüttert aus <see cref="LiveDiagnostics.Emit"/>, Bericht nach der Session im Ordner „Funkbilanz“)
    /// und im Test über echte Aufnahmen. Vergleich je Kategorie mit 0.38, dem Stand, mit dem Rob zufrieden war.
    /// </summary>
    internal sealed class RadioBalance
    {
        internal static readonly RadioBalance Current = new RadioBalance { WriteReports = true };

        internal const string SafetyCategory = "Sara: Gefahren und Verkehr";
        /// <summary>Unter diesem Anteil des 0.38-Werts gilt eine Kategorie als deutlich abgefallen.</summary>
        internal const double DropFactor = .5;
        /// <summary>Kategorien, die in 0.38 seltener kamen, werden nicht bewertet (zu wenig für eine Aussage).</summary>
        internal const double MinBaselinePerMinute = .25;

        private readonly object gate = new object();
        internal bool WriteReports;
        internal string Folder;
        private string game, track, sessionType, sessionUid;
        private DateTime startUtc = DateTime.MinValue, lastTelemetryUtc = DateTime.MinValue, finishedUtc = DateTime.MinValue;
        private double greenSeconds;
        private bool reportWritten;
        private readonly Dictionary<string, string> topicByEvent = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> spoken = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> filtered = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> filteredByCategory = new Dictionary<string, int>(StringComparer.Ordinal);
        private int ccRejected, invalidated;
        // Signal-Inventar
        private bool ccLaps, ccTime, ccOffSurface, ccGaps, ccFuel, ccTyreWear, fieldSeen, fieldLaps, fieldTimed, ownOffTrack;
        private double fuelMax = double.NaN, fuelMin = double.NaN;

        internal string Game { get { lock (gate) return game; } }
        internal string SessionType { get { lock (gate) return sessionType; } }
        internal double GreenMinutes { get { lock (gate) return greenSeconds / 60.0; } }

        internal int Spoken(string category) { lock (gate) return spoken.TryGetValue(category, out int n) ? n : 0; }
        internal int Filtered(string rule) { lock (gate) return filtered.TryGetValue(rule, out int n) ? n : 0; }
        internal IReadOnlyDictionary<string, int> SpokenAll { get { lock (gate) return new Dictionary<string, int>(spoken); } }
        internal IReadOnlyDictionary<string, int> FilteredAll { get { lock (gate) return new Dictionary<string, int>(filtered); } }

        internal double PerMinute(string category)
        {
            double minutes = GreenMinutes;
            return minutes > 0 ? Spoken(category) / minutes : 0;
        }

        // ---------------------------------------------------------------- Einordnung

        /// <summary>Kategorie einer Ansage aus ihrem Thema; ohne Thema nach Sprecher bzw. Klangquelle.</summary>
        internal static string Category(string topic, string soundKey = null, string speaker = null)
        {
            if (!string.IsNullOrEmpty(soundKey) && soundKey != "ai")
                return soundKey.StartsWith("spotter", StringComparison.Ordinal) ? "Sara: Spotter (links/rechts)" : "Crew Chief (eigene Ansagen)";
            string t = topic ?? "";
            if (t.Length == 0) return "Ohne Thema (meist Antworten)";
            bool P(params string[] prefixes) => prefixes.Any(p => t.StartsWith(p, StringComparison.Ordinal));
            if (P("race-hazard", "race-traffic", "race-class", "warning-incident", "spotter", "yellow-ahead", "hazard", "traffic-")) return SafetyCategory;
            if (P("warning-flag", "warning-rc", "warning-penalty", "warning-tracklimit", "warning-invalid", "race-disqualified", "penalty")) return "Flaggen, Strafen, Rennleitung";
            if (P("judge-incidents")) return "Flaggen, Strafen, Rennleitung";
            if (P("incident", "insight-offtrack", "dynamics-offtrack", "warning-offtrack", "judge-impact", "judge-spin")) return "Ausritt, Kontakt, Schaden";
            if (P("warning-engine")) return "Technik, Strategie, Rundenzeiten";
            if (P("warning-")) return "Flaggen, Strafen, Rennleitung";
            if (t == "audio" || t == "radio") return "Funkablauf (allgemein)";
            if (P("position", "battle", "start-verdict", "ahead", "behind", "gap", "opponent_", "rear-pressure", "class-gap", "duel", "story", "judge-", "native-gap", "chase-"))
                return "Zweikampf und Platz";
            if (P("field-", "race-retired", "pit-other", "rival-")) return "Feld: Stopps, Ausfälle, Bestzeiten";
            if (P("greeting", "track-welcome", "debrief", "race-summary", "finish", "session-", "race-end")) return "Begrüßung und Bilanz";
            if (P("fuel", "tyre", "tyres", "damage", "insight", "dynamics", "pace", "stint", "vehicle", "weather", "coach", "sector", "own-lap",
                "near-best", "pit-", "corner-", "front-pressure", "first-lap-fuel", "personal-best", "own-best")) return "Technik, Strategie, Rundenzeiten";
            if (P("status", "progress", "focus-brief", "endgame", "lap", "last-lap", "race-start", "race-lap", "time-left", "formation", "routine", "resume"))
                return "Rennverlauf und Status";
            return "Sonstiges";
        }

        /// <summary>Filterregel hinter einem Grund; Regeln mit Robs Namen bleiben erkennbar.</summary>
        internal static string Rule(string reason)
        {
            string r = reason ?? "";
            int semi = r.IndexOf(';'); if (semi >= 0) r = r.Substring(0, semi);
            if (r.StartsWith(FilterNote.BeyondReach, StringComparison.Ordinal)) return "200-m-Regel (0.41, Robs Entscheidung)";
            if (r.StartsWith(FilterNote.AheadOnly, StringComparison.Ordinal)) return "Nur voraus, nichts von hinten (0.46, Robs Entscheidung)";
            if (r.StartsWith(FilterNote.PitZone, StringComparison.Ordinal)) return "Boxengasse/Pitstop ist keine Gefahr (0.46)";
            // Kein verlorener Funkspruch: Ein Trend (Pace, Verbrauch) braucht 3 gegen 3 saubere Runden.
            if (r.StartsWith("minimum_six_", StringComparison.Ordinal)) return "Trend braucht 6 saubere Runden (kein Funkverlust)";
            if (r == "same_holder_gain_below_0.3s") return "Bestzeit desselben Fahrers unter 0,3 s (0.46)";
            if (r == "same_gap_said_seconds_ago") return "Abstand gerade gesagt (0.46)";
            if (r.StartsWith(FilterNote.SlowNotHazard, StringComparison.Ordinal) || r.StartsWith("field_picture_slow", StringComparison.Ordinal) || r == "classify_none")
                return "Langsames Auto ist keine Gefahr (0.43)";
            if (r == "race_start_phase_essentials_only" || r == "race_start_phase") return "Startphase: nur das Nötigste";
            if (r == "rob_no_plain_yellow") return "Kein reines „Gelb“ am Funk (Rob 23.11.)";
            if (r.StartsWith("same_yellow_as", StringComparison.Ordinal)) return "Gelb doppelt";
            if (r == "spotter_off") return "Spotter aus";
            if (r == "player_out_of_race") return "Rob aus dem Rennen";
            return r.Length == 0 ? "ohne Grund" : r;
        }

        private static readonly HashSet<string> DropStatuses = new HashSet<string>(StringComparer.Ordinal)
            { "suppressed", "rejected", "skipped", "hazard_lead_skipped" };

        // ---------------------------------------------------------------- Füttern

        /// <summary>Live: ein Ereignis der Diagnose (Felder wie geschrieben).</summary>
        internal void Feed(string kind, IDictionary<string, object> fields, DateTime utc)
        {
            if (kind == null) return;
            Feed(kind, key => fields != null && fields.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null, utc);
        }

        /// <summary>Aufnahme: eine JSON-Zeile der Live-Diagnose.</summary>
        internal void FeedLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            JObject j;
            try { j = JObject.Parse(line); } catch (Exception) { return; }
            var d = j["data"] as JObject;
            if (!DateTime.TryParse((string)j["utc"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime utc)) return;
            Feed((string)j["kind"], key =>
            {
                var t = d?[key];
                if (t == null || t.Type == JTokenType.Null) return null;
                return t.Type == JTokenType.Float ? ((double)t).ToString("R", CultureInfo.InvariantCulture) :
                    t.Type == JTokenType.Boolean ? ((bool)t ? "True" : "False") : t.ToString();
            }, utc);
        }

        /// <summary>Bilanz der letzten Session in den Zeilen (jede „session.start“ beginnt neu).</summary>
        internal static RadioBalance FromLines(IEnumerable<string> lines)
        {
            var b = new RadioBalance();
            foreach (var line in lines ?? Enumerable.Empty<string>()) b.FeedLine(line);
            return b;
        }

        private static bool Flag(Func<string, string> get, string key) => string.Equals(get(key), "True", StringComparison.OrdinalIgnoreCase);
        private static double Num(Func<string, string> get, string key) =>
            double.TryParse(get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;

        private void Feed(string kind, Func<string, string> get, DateTime utc)
        {
            if (kind != "session.start" && kind != "telemetry" && kind != "decision" && kind != "audio.selected" && kind != "audio.invalidated" &&
                kind != "queue.rejected" && kind != "field.native") return;
            string report = null, file = null;
            lock (gate)
            {
                if (kind == "session.start")
                {
                    if (startUtc != DateTime.MinValue && !reportWritten) { report = ReportLocked(); file = FileNameLocked(); }
                    ResetLocked(get("game"), get("track"), get("session_type"), utc);
                }
                else if (startUtc == DateTime.MinValue) ResetLocked(null, null, null, utc);
                switch (kind)
                {
                    case "telemetry":
                        if (sessionType == null) sessionType = get("session_type");
                        string phase = get("phase");
                        if ((phase == "Green" || phase == "FullCourseYellow") && lastTelemetryUtc != DateTime.MinValue && utc > lastTelemetryUtc)
                            greenSeconds += Math.Min(2.0, (utc - lastTelemetryUtc).TotalSeconds);
                        lastTelemetryUtc = utc;
                        // 0.47 (RaceRoom Silverstone 04.12.): Das Rennen meldete beim Laden noch „Finished“ aus dem Training davor; die
                        // Bilanz war nach 3 min geschrieben, das echte Rennen bekam keine. Ziel zählt erst nach gefahrener Grünphase.
                        if ((phase == "Finished" || phase == "Checkered") && finishedUtc == DateTime.MinValue && greenSeconds > 0) finishedUtc = utc;
                        double laps = Num(get, "laps_remaining"), time = Num(get, "time_remaining_s");
                        if (laps >= 0 && laps < 100000) ccLaps = true;
                        if (time > 0 && time < 100000) ccTime = true;
                        if (Flag(get, "off_racing_surface")) ccOffSurface = true;
                        if (Num(get, "gap_front_s") > 0 || Num(get, "gap_behind_s") > 0) ccGaps = true;
                        double fuel = Num(get, "fuel_l");
                        if (fuel > 0 && Flag(get, "fuel_active"))
                        {
                            ccFuel = true;
                            if (double.IsNaN(fuelMax) || fuel > fuelMax) fuelMax = fuel;
                            if (double.IsNaN(fuelMin) || fuel < fuelMin) fuelMin = fuel;
                        }
                        if (Flag(get, "tyre_wear_active")) ccTyreWear = true;
                        // Nach dem Ziel (spätestens 3 min danach) steht die Bilanz fest.
                        if (WriteReports && !reportWritten && finishedUtc != DateTime.MinValue && utc - finishedUtc >= TimeSpan.FromMinutes(3))
                        { report = ReportLocked(); file = FileNameLocked(); reportWritten = true; }
                        break;
                    case "field.native":
                        fieldSeen = true;
                        if (Num(get, "session_laps") > 0) fieldLaps = true;
                        if (Flag(get, "timed")) fieldTimed = true;
                        break;
                    case "decision":
                        string topic = get("topic"), status = get("status"), eventId = get("event_id");
                        if (topic == null) break;
                        if (eventId != null && !topicByEvent.ContainsKey(eventId))
                        {
                            if (topicByEvent.Count > 5000) topicByEvent.Clear();
                            topicByEvent[eventId] = topic;
                        }
                        if (topic == "chronicle-ownmistake" && (get("text") ?? "").Contains("ausritt")) ownOffTrack = true;
                        if (status != null && DropStatuses.Contains(status) && !topic.StartsWith("dynamics", StringComparison.Ordinal) &&
                            !topic.StartsWith("chronicle", StringComparison.Ordinal))
                        {
                            Add(filtered, Rule(get("reason")));
                            Add(filteredByCategory, Category(topic));
                        }
                        break;
                    case "audio.selected":
                        string key = get("sound_key"), id = get("event_id"), text = get("text");
                        // Funkklick („acknowledge“) ist keine Ansage.
                        if (key != null && key.StartsWith("acknowledge", StringComparison.Ordinal)) break;
                        string speaker = text != null && text.IndexOf(':') > 0 ? text.Substring(0, text.IndexOf(':')) : null;
                        string t = id != null && topicByEvent.TryGetValue(id, out string known) ? known : null;
                        Add(spoken, Category(t, key, speaker));
                        break;
                    case "audio.invalidated": invalidated++; break;
                    case "queue.rejected": ccRejected++; break;
                }
            }
            if (report != null) Write(file, report);
        }

        private static void Add(Dictionary<string, int> d, string k) { d[k] = d.TryGetValue(k, out int n) ? n + 1 : 1; }

        private void ResetLocked(string g, string tr, string type, DateTime utc)
        {
            game = g; track = tr; sessionType = type; startUtc = utc; lastTelemetryUtc = finishedUtc = DateTime.MinValue; greenSeconds = 0;
            reportWritten = false; topicByEvent.Clear(); spoken.Clear(); filtered.Clear(); filteredByCategory.Clear(); ccRejected = invalidated = 0;
            ccLaps = ccTime = ccOffSurface = ccGaps = ccFuel = ccTyreWear = fieldSeen = fieldLaps = fieldTimed = ownOffTrack = false;
            fuelMax = fuelMin = double.NaN;
        }

        /// <summary>Am Programmende: Bericht der laufenden Session schreiben, falls noch keiner da ist.</summary>
        internal void Flush()
        {
            string report = null, file = null;
            lock (gate)
            {
                if (!WriteReports || reportWritten || startUtc == DateTime.MinValue || greenSeconds < 60) return;
                report = ReportLocked(); file = FileNameLocked(); reportWritten = true;
            }
            Write(file, report);
        }

        // ---------------------------------------------------------------- Vergleich mit 0.38

        /// <summary>
        /// Gesprochene Ansagen je Minute unter Grün im Rennen mit 0.38 (25.11.), aus den Aufnahmen berechnet
        /// (Test <c>Baseline_matches_the_recorded_0_38_races</c>): AMS2 Oulton Park, RaceRoom Hockenheim.
        /// Andere Sims vergleichen mit dem Mittel beider.
        /// </summary>
        internal static readonly Dictionary<string, Dictionary<string, double>> Baseline038 = new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal)
        {
            ["AMS2"] = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                { "Ausritt, Kontakt, Schaden", 0.504 },
                { "Begrüßung und Bilanz", 0.252 },
                { "Feld: Stopps, Ausfälle, Bestzeiten", 0.504 },
                { "Flaggen, Strafen, Rennleitung", 1.134 },
                { "Ohne Thema (meist Antworten)", 1.008 },
                { "Rennverlauf und Status", 0.630 },
                { "Sara: Gefahren und Verkehr", 3.403 },
                { "Sara: Spotter (links/rechts)", 2.143 },
                { "Technik, Strategie, Rundenzeiten", 0.756 },
                { "Zweikampf und Platz", 1.134 }
            },
            ["R3E"] = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                { "Ausritt, Kontakt, Schaden", 0.191 },
                { "Begrüßung und Bilanz", 0.128 },
                { "Feld: Stopps, Ausfälle, Bestzeiten", 0.383 },
                { "Flaggen, Strafen, Rennleitung", 0.574 },
                { "Ohne Thema (meist Antworten)", 0.574 },
                { "Rennverlauf und Status", 0.766 },
                { "Sara: Gefahren und Verkehr", 0.128 },
                { "Sara: Spotter (links/rechts)", 4.213 },
                { "Technik, Strategie, Rundenzeiten", 0.511 },
                { "Zweikampf und Platz", 0.957 }
            },
        };

        internal static Dictionary<string, double> BaselineFor(string game)
        {
            if (game != null && Baseline038.TryGetValue(Sim(game), out var b)) return b;
            var all = Baseline038.Values.ToList();
            if (all.Count == 0) return new Dictionary<string, double>();
            return all.SelectMany(x => x.Keys).Distinct().ToDictionary(k => k, k => all.Average(x => x.TryGetValue(k, out double v) ? v : 0));
        }

        internal static string Sim(string game)
        {
            string g = (game ?? "").ToLowerInvariant();
            return g.Contains("automobilista") || g.Contains("ams2") ? "AMS2" : g.Contains("raceroom") || g.Contains("r3e") ? "R3E" :
                g.Contains("iracing") ? "iRacing" : g.Contains("le mans") || g.Contains("lmu") ? "LMU" : g.Contains("assetto") ? "AC" : game ?? "";
        }

        /// <summary>Kategorien, die gegenüber 0.38 deutlich abgefallen sind (Anteil unter <see cref="DropFactor"/>).</summary>
        internal List<string> DropsAgainst(Dictionary<string, double> baseline)
        {
            var drops = new List<string>();
            if (baseline == null || GreenMinutes < 3) return drops;
            foreach (var pair in baseline.Where(p => p.Value >= MinBaselinePerMinute).OrderBy(p => p.Key, StringComparer.Ordinal))
                if (PerMinute(pair.Key) < pair.Value * DropFactor) drops.Add(pair.Key);
            return drops;
        }

        // ---------------------------------------------------------------- Bericht

        private static string F(double v) => v.ToString("0.00", CultureInfo.GetCultureInfo("de-DE"));

        internal string Report() { lock (gate) return ReportLocked(); }

        private string ReportLocked()
        {
            double minutes = greenSeconds / 60.0;
            var sb = new StringBuilder();
            sb.AppendLine("# Funkbilanz " + (Sim(game) ?? "") + " · " + (track ?? "?") + " · " + (sessionType ?? "?") + " · " +
                startUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture));
            sb.AppendLine();
            sb.AppendLine("Grün gefahren: " + F(minutes) + " min. Vergleich: 0.38 (25.11.), Ansagen je Minute unter Grün.");
            sb.AppendLine();
            var baseline = BaselineFor(game);
            bool race = sessionType == "Race";
            sb.AppendLine("| Kategorie | gesagt | je min | 0.38 je min | weggelassen |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (string cat in spoken.Keys.Union(race ? baseline.Keys : Enumerable.Empty<string>()).Union(filteredByCategory.Keys).Distinct().OrderBy(k => k, StringComparer.Ordinal))
            {
                int n = spoken.TryGetValue(cat, out int x) ? x : 0;
                string base038 = race && baseline.TryGetValue(cat, out double b) ? F(b) : "–";
                int f = filteredByCategory.TryGetValue(cat, out int y) ? y : 0;
                sb.AppendLine("| " + cat + " | " + n + " | " + (minutes > 0 ? F(n / minutes) : "–") + " | " + base038 + " | " + f + " |");
            }
            sb.AppendLine();
            if (race)
            {
                var drops = DropsAgainst(baseline);
                sb.AppendLine(drops.Count == 0 ? "**Keine Kategorie deutlich unter 0.38.**" :
                    "**Deutlich unter 0.38 (weniger als die Hälfte):** " + string.Join("; ", drops) + ".");
                sb.AppendLine();
            }
            sb.AppendLine("## Weggelassen, nach Regel");
            sb.AppendLine();
            foreach (var pair in filtered.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(25))
                sb.AppendLine("- " + pair.Key + ": " + pair.Value);
            if (filtered.Count == 0) sb.AppendLine("- nichts");
            sb.AppendLine("- Crew Chief hat eigene Ansagen verworfen: " + ccRejected + "; vor dem Abspielen ungültig geworden: " + invalidated);
            sb.AppendLine();
            sb.AppendLine("## Signale aus der Sim");
            sb.AppendLine();
            foreach (string line in SignalLinesLocked()) sb.AppendLine("- " + line);
            // 0.52: Was hat die Session gekostet (ElevenLabs, OpenRouter)? Alle Sessions stehen in Verbrauch/verbrauch.csv.
            sb.AppendLine();
            sb.AppendLine("## Verbrauch");
            sb.AppendLine();
            foreach (string line in CrewUsage.ReportLines(CrewUsage.For(sessionType))) sb.AppendLine("- " + line);
            return sb.ToString();
        }

        internal IReadOnlyList<string> SignalLines() { lock (gate) return SignalLinesLocked(); }

        private List<string> SignalLinesLocked()
        {
            var lines = new List<string>();
            string J(bool b) => b ? "ja" : "nein";
            lines.Add("Renndistanz von Crew Chief: Runden " + J(ccLaps) + ", Restzeit " + J(ccTime) +
                (fieldSeen ? "; aus der Sim (Lagebild): Runden " + J(fieldLaps) + ", Zeit " + J(fieldTimed) : "; kein Lagebild") +
                (!ccLaps && !ccTime && (fieldLaps || fieldTimed) ? " → Crew Chief kennt die Distanz nicht, RRCA nimmt die der Sim." : ""));
            lines.Add("Untergrund (neben der Strecke) von Crew Chief: " + J(ccOffSurface) + "; eigene Messung hat Ausritte gesehen: " + J(ownOffTrack) +
                (!ccOffSurface && ownOffTrack ? " → Signal fehlt in der Sim, Ausritt-Warnung läuft über die eigene Messung." : ""));
            lines.Add("Abstände vorn/hinten von Crew Chief: " + J(ccGaps));
            // AMS2 Buenos Aires 04.12.: Der Tank stand das ganze Wochenende bei 10,0 l. Ohne Verbrauch gibt es keine Spritmeldung.
            bool fuelUse = ccFuel && fuelMax - fuelMin >= .2;
            lines.Add("Kraftstoff: " + J(ccFuel) + (ccFuel ? "; Verbrauch: " + J(fuelUse) + (fuelUse ? "" : " → Tank bleibt bei " +
                fuelMax.ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + " l, Spritverbrauch im Spiel aus: keine Spritmeldungen möglich.") : "") +
                "; Reifenverschleiß: " + J(ccTyreWear));
            return lines;
        }

        private string FileNameLocked()
        {
            string safe(string s) => new string((s ?? "unbekannt").Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
            return startUtc.ToLocalTime().ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + "-" + safe(Sim(game)) + "-" + safe(sessionType) + ".md";
        }

        private void Write(string file, string report)
        {
            if (!WriteReports || file == null || report == null) return;
            try
            {
                string folder = Folder ?? Path.Combine(LiveDiagnostics.DefaultFolder, "Funkbilanz");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, file), report, new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// Filter, die bisher stumm wegließen, schreiben jetzt einen Grund in die Diagnose (je Wagen und Regel höchstens alle 30 s).
    /// So zeigt die Funkbilanz, was Robs 200-m-Regel (0.41) und „langsam ist keine Gefahr“ (0.43) im Rennen weggelassen haben.
    /// </summary>
    internal static class FilterNote
    {
        internal const string BeyondReach = "rule_041_beyond_200m", SlowNotHazard = "rule_043_slow_not_hazard";
        /// <summary>0.46 (Rob 04.12.): nur noch Gefahren bis 200 m voraus, nichts mehr von hinten; Wagen in der Boxenzone nie.</summary>
        internal const string AheadOnly = "rule_046_ahead_only", PitZone = "rule_046_pit_zone";
        internal static readonly TimeSpan Every = TimeSpan.FromSeconds(30);
        private static readonly object gate = new object();
        private static readonly Dictionary<string, DateTime> last = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        /// <summary>true, wenn notiert wurde (nicht schon in den letzten 30 s für denselben Wagen und dieselbe Regel).</summary>
        internal static bool Note(string topic, string rule, string car, DateTime now, string detail = null)
        {
            string key = topic + "|" + rule + "|" + (car ?? "");
            lock (gate)
            {
                if (last.TryGetValue(key, out DateTime t) && now >= t && now - t < Every) return false;
                if (last.Count > 512) last.Clear();
                last[key] = now;
            }
            LiveDiagnostics.Decision(topic, "suppressed", rule + (car == null ? "" : ";opponent=" + car) + (detail == null ? "" : ";" + detail));
            return true;
        }

        internal static void Reset() { lock (gate) last.Clear(); }
    }
}
