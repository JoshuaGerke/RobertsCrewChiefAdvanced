using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Fahrzeugsysteme aus Crew Chiefs eigener Erkennung (Rob 23.11.2026: „Alles, was Crew Chief erkennt, sofort melden und mit
    /// vier bis sechs Formulierungen wie eine echte Boxencrew sagen“). Bei „nur das KI-Team spricht“ gingen DRS, Push-to-Pass,
    /// Fahrerwechsel und Batterie bisher stumm verloren. Crew Chief entscheidet weiter, wann etwas zu sagen ist; die Crew sagt es
    /// in eigenen Worten: Mik für Technik und Energie, Ben für Fahrerwechsel und das DRS-Fenster zum Gegner.
    /// </summary>
    internal static class NativeCarSystems
    {
        /// <summary>Crew-Chief-Klangordner je Meldung, in der Reihenfolge der Prüfung (zusammengesetzte Meldungen zuerst).</summary>
        private static readonly string[][] Rules =
        {
            new[] { "overtaking_aids/push_to_pass_now_available", "ptp-ready" },
            new[] { "overtaking_aids/no_activations_remaining", "ptp-left:0" },
            new[] { "overtaking_aids/one_activation_remaining", "ptp-left:1" },
            new[] { "overtaking_aids/three_ptp_activations_remaining", "ptp-left:3" },
            new[] { "overtaking_aids/five_ptp_activations_remaining", "ptp-left:5" },
            new[] { "overtaking_aids/ten_ptp_activations_remaining", "ptp-left:10" },
            new[] { "overtaking_aids/remember_to_use_ptp", "ptp-use" },
            new[] { "overtaking_aids/drs_enabled", "drs-on" },
            new[] { "overtaking_aids/drs_disabled", "drs-off" },
            new[] { "overtaking_aids/dont_forget_drs", "drs-missed" },
            new[] { "overtaking_aids/remember_to_use_kers", "kers-missed" },
            new[] { "overtaking_aids/a_second_off_drs_range", "drs-reach:second" },
            new[] { "overtaking_aids/a_few_tenths_off_drs_range", "drs-reach:tenths" },
            new[] { "overtaking_aids/guy_behind_has_drs", "drs-behind" },
            new[] { "overtaking_aids/no_drs_activations_remaining", "drs-left:0" },
            new[] { "overtaking_aids/one_drs_activation_remaining", "drs-left:1" },
            new[] { "overtaking_aids/drs_activations_remaining", "drs-left" },
            new[] { "driver_swaps/pit_this_lap_driver_change_no_more_stints", "stint-final" },
            new[] { "driver_swaps/pit_this_lap_for_driver_change", "stint-box" },
            new[] { "driver_swaps/pit_now_for_driver_change", "stint-boxnow" },
            new[] { "driver_swaps/15_minutes_left_in_stint", "stint-min:15" },
            new[] { "driver_swaps/10_minutes_left_in_stint", "stint-min:10" },
            new[] { "driver_swaps/5_minutes_left_in_stint", "stint-min:5" },
            new[] { "driver_swaps/2_minutes_left_in_stint", "stint-min:2" },
            new[] { "battery/about_to_run_out", "batt-out" },
            new[] { "battery/critical_battery", "batt-critical" },
            new[] { "battery/low_battery", "batt-low" },
            new[] { "battery/one_lap_battery", "batt-laps:1" },
            new[] { "battery/two_laps_battery", "batt-laps:2" },
            new[] { "battery/three_laps_battery", "batt-laps:3" },
            new[] { "battery/four_laps_battery", "batt-laps:4" },
            new[] { "battery/two_minutes_battery", "batt-min:2" },
            new[] { "battery/five_minutes_battery", "batt-min:5" },
            new[] { "battery/ten_minutes_battery", "batt-min:10" },
            new[] { "battery/half_distance_low_battery", "batt-half:low" },
            new[] { "battery/half_distance_good_battery", "batt-half:good" },
            new[] { "battery/we_estimate", "batt-half:swap" },
            new[] { "battery/half_charge_warning", "batt-halfcharge" },
            new[] { "battery/battery_use_increasing", "batt-use:up" },
            new[] { "battery/battery_use_reducing", "batt-use:down" },
        };

        /// <summary>Teile von Crew Chiefs Antworten auf Sprachbefehle: die beantwortet die Crew selbst, sie sind keine Erkennung.</summary>
        private static readonly string[] AnswerParts =
        {
            "battery/plenty_of_battery", "battery/percent_remaining", "battery/we_will_get_another", "battery/on_last_lap_you_used",
            "battery/percent_of_your_battery", "battery/battery_use_stable",
        };

        /// <summary>Art der Meldung, null = nicht von hier. Zähler (DRS, Push-to-Pass) kommen aus dem Spielstand im Moment der Erkennung.</summary>
        internal static string Classify(IEnumerable<string> folders, string messageName, GameStateData gs)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in folders ?? new string[0]) seen.Add(Normalize(raw));
            if (!string.IsNullOrEmpty(messageName)) seen.Add(Normalize(messageName));
            if (AnswerParts.Any(seen.Contains)) return null;
            foreach (var rule in Rules)
            {
                if (!seen.Contains(rule[0])) continue;
                string kind = rule[1];
                if (kind == "ptp-ready" || kind == "drs-left")
                {
                    int left = gs == null ? -1 : kind == "ptp-ready" ? gs.OvertakingAids.PushToPassActivationsRemaining : gs.OvertakingAids.DrsActivationsRemaining;
                    if (left < 0 || left > 99) return kind == "ptp-ready" ? "ptp-ready:" : null;
                    return kind + ":" + left.ToString(CultureInfo.InvariantCulture);
                }
                if (kind == "batt-out" && seen.Contains("mandatory_pit_stops/pit_this_lap")) return "batt-out:box";
                return kind;
            }
            return null;
        }

        private static string Normalize(string raw) => (raw ?? "").Replace('\\', '/').Trim('/');

        private static string Family(string kind) { int i = kind.IndexOf(':'); return i < 0 ? kind : kind.Substring(0, i); }

        private static string Arg(string kind) { int i = kind.IndexOf(':'); return i < 0 ? "" : kind.Substring(i + 1); }

        /// <summary>Muss jetzt rein oder droht liegenzubleiben: das ist Sicherheit und darf auch unter Gelb und im Zweikampf durch.</summary>
        internal static bool Urgent(string kind)
        {
            string f = Family(kind);
            return f == "stint-box" || f == "stint-boxnow" || f == "stint-final" || f == "batt-out" || f == "batt-critical" ||
                kind == "batt-laps:1" || kind == "batt-min:2";
        }

        internal static string Topic(string kind) => (Urgent(kind) ? "warning-car-" : "car-") + Family(kind);

        internal static TeamMember Member(string kind)
        {
            string f = Family(kind);
            return f.StartsWith("stint", StringComparison.Ordinal) || f == "drs-reach" || f == "drs-behind" ? TeamMember.Ben : TeamMember.Mik;
        }

        internal static int Priority(string kind)
        {
            if (Urgent(kind)) return 8;
            string f = Family(kind);
            if (f == "drs-behind" || f == "batt-low" || f == "batt-laps" || f == "batt-min" || f == "stint-min" && Arg(kind) == "2") return 6;
            if (f == "drs-missed" || f == "kers-missed" || f == "ptp-use" || f == "batt-use") return 3;
            return 5;
        }

        /// <summary>„Box diese Runde“ und vergessenes DRS gelten nur in der Runde, in der Crew Chief es erkannt hat.</summary>
        internal static bool LapBound(string kind)
        {
            string f = Family(kind);
            return f == "stint-box" || f == "stint-final" || f == "batt-out" || f == "drs-reach" || f == "drs-behind";
        }

        /// <summary>Gilt die Meldung noch? Zähler müssen noch stimmen, sonst wäre die Zahl falsch.</summary>
        internal static bool StillCurrent(string kind, GameStateData live)
        {
            if (live == null || live.SessionData.SessionType != SessionType.Race && !Family(kind).StartsWith("batt", StringComparison.Ordinal)) return false;
            string f = Family(kind), n = Arg(kind);
            int count;
            if ((f == "ptp-left" || f == "ptp-ready") && int.TryParse(n, NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
                return live.OvertakingAids.PushToPassActivationsRemaining == count;
            if (f == "drs-left" && int.TryParse(n, NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
                return live.OvertakingAids.DrsActivationsRemaining == count;
            if (f == "drs-on") return live.OvertakingAids.DrsEnabled;
            if (f == "drs-off") return !live.OvertakingAids.DrsEnabled;
            return true;
        }

        /// <summary>Gesprochener Satz (DE/EN/ES, mehrere Formulierungen, zuletzt gehörte werden gemieden).</summary>
        internal static string Text(string kind)
        {
            var options = Options(kind);
            if (options == null) return null;
            string text = RadioVariants.Pick("car-" + kind, options);
            if (Family(kind) == "ptp-ready")
            {
                string left = Arg(kind);
                if (left.Length > 0)
                {
                    var rest = Options("ptp-left:" + left);
                    if (rest != null) text += " " + RadioVariants.Pick("car-ptp-left:" + left, rest);
                }
            }
            return text;
        }

        private static string[] FormatPick(string key, string arg) =>
            RadioLanguage.Pick(key).Select(s => string.Format(RadioLanguage.Culture, s, arg)).ToArray();

        /// <summary>Alle Formulierungen der aktuellen Sprache.</summary>
        internal static string[] Options(string kind)
        {
            string n = Arg(kind);
            switch (Family(kind))
            {
                case "drs-on": return RadioLanguage.Pick("native_car_systems.drs_on");
                case "drs-off": return RadioLanguage.Pick("native_car_systems.drs_off");
                case "drs-missed": return RadioLanguage.Pick("native_car_systems.drs_missed");
                case "kers-missed": return RadioLanguage.Pick("native_car_systems.kers_missed");
                case "drs-reach":
                    return RadioLanguage.Pick(n == "second" ? "native_car_systems.drs_reach_second" : "native_car_systems.drs_reach_tenths");
                case "drs-behind": return RadioLanguage.Pick("native_car_systems.drs_behind");
                case "drs-left":
                    if (n == "0") return RadioLanguage.Pick("native_car_systems.drs_left_0");
                    if (n == "1") return RadioLanguage.Pick("native_car_systems.drs_left_1");
                    if (n.Length == 0) return null;
                    return FormatPick("native_car_systems.drs_left_n", n);
                case "ptp-ready": return RadioLanguage.Pick("native_car_systems.ptp_ready");
                case "ptp-left":
                    if (n == "0") return RadioLanguage.Pick("native_car_systems.ptp_left_0");
                    if (n == "1") return RadioLanguage.Pick("native_car_systems.ptp_left_1");
                    if (n.Length == 0) return null;
                    return FormatPick("native_car_systems.ptp_left_n", n);
                case "ptp-use": return RadioLanguage.Pick("native_car_systems.ptp_use");
                case "stint-min": return FormatPick("native_car_systems.stint_min", n);
                case "stint-box": return RadioLanguage.Pick("native_car_systems.stint_box");
                case "stint-final": return RadioLanguage.Pick("native_car_systems.stint_final");
                case "stint-boxnow": return RadioLanguage.Pick("native_car_systems.stint_boxnow");
                case "batt-out":
                    return RadioLanguage.Pick(n == "box" ? "native_car_systems.batt_out_box" : "native_car_systems.batt_out");
                case "batt-critical": return RadioLanguage.Pick("native_car_systems.batt_critical");
                case "batt-low": return RadioLanguage.Pick("native_car_systems.batt_low");
                case "batt-laps":
                    if (n == "1") return RadioLanguage.Pick("native_car_systems.batt_laps_1");
                    return FormatPick("native_car_systems.batt_laps_n", n);
                case "batt-min": return FormatPick("native_car_systems.batt_min", n);
                case "batt-half":
                    if (n == "good") return RadioLanguage.Pick("native_car_systems.batt_half_good");
                    if (n == "swap") return RadioLanguage.Pick("native_car_systems.batt_half_swap");
                    return RadioLanguage.Pick("native_car_systems.batt_half_low");
                case "batt-halfcharge": return RadioLanguage.Pick("native_car_systems.batt_halfcharge");
                case "batt-use":
                    return RadioLanguage.Pick(n == "up" ? "native_car_systems.batt_use_up" : "native_car_systems.batt_use_down");
            }
            return null;
        }

        /// <summary>Alle Arten, für die die Crew Formulierungen hat (für Tests und die Übersicht).</summary>
        internal static IEnumerable<string> Kinds()
        {
            foreach (var rule in Rules)
            {
                string kind = rule[1];
                if (kind == "ptp-ready") { yield return "ptp-ready:"; yield return "ptp-ready:4"; continue; }
                if (kind == "drs-left") { yield return "drs-left:3"; continue; }
                yield return kind;
            }
            yield return "batt-out:box";
        }
    }

    /// <summary>Übergabe von Crew Chiefs Fahrzeugsystem-Meldungen an die Crew: abgreifen im Stimmfilter, prüfen, sagen.</summary>
    internal sealed class NativeCarSystemEvents
    {
        private sealed class Native { public string Kind, Source; public int Session, Lap; public SessionType Type; public DateTime Utc; }
        private sealed class Pending
        {
            public string Kind, Topic, Text, Evidence; public TeamMember Member; public int Priority, Session, Lap; public SessionType Type;
            public DateTime CapturedUtc; public ObservedRaceCall Call;
        }

        /// <summary>Dieselbe Meldung (gleiche Art und Zahl) nicht zweimal kurz hintereinander, auch wenn Crew Chief sie erneut erkennt.</summary>
        internal static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(45);
        internal static readonly TimeSpan MaximumAge = TimeSpan.FromSeconds(2);
        internal static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(8);

        private readonly ConcurrentQueue<Native> incoming = new ConcurrentQueue<Native>();
        private readonly Dictionary<string, Pending> pending = new Dictionary<string, Pending>();
        private readonly Dictionary<string, DateTime> delivered = new Dictionary<string, DateTime>();

        internal int PendingCount => pending.Count;

        public void Reset()
        {
            Native unused; while (incoming.TryDequeue(out unused)) { }
            pending.Clear(); delivered.Clear();
        }

        /// <summary>Aus dem Stimmfilter (Crew-Chief-Thread): nur Werte, keine Verarbeitung.</summary>
        public bool Capture(IEnumerable<string> folders, string messageName, GameStateData gs, DateTime now)
        {
            if (gs == null) return false;
            string kind = NativeCarSystems.Classify(folders, messageName, gs);
            if (kind == null) return false;
            incoming.Enqueue(new Native { Kind = kind, Source = messageName, Session = gs.SessionData.SessionId, Type = gs.SessionData.SessionType,
                Lap = gs.SessionData.CompletedLaps, Utc = now });
            Native unused; while (incoming.Count > 32) incoming.TryDequeue(out unused);
            LiveDiagnostics.Decision(NativeCarSystems.Topic(kind), "captured", kind, messageName);
            return true;
        }

        public void Observe(GameStateData gs, DateTime now)
        {
            if (gs == null) return;
            Native n;
            while (incoming.TryDequeue(out n))
            {
                if (n.Session != gs.SessionData.SessionId || n.Type != gs.SessionData.SessionType || now < n.Utc || now - n.Utc > MaximumAge) continue;
                string topic = NativeCarSystems.Topic(n.Kind);
                DateTime last;
                if (delivered.TryGetValue(n.Kind, out last) && now >= last && now - last < RepeatWindow)
                { LiveDiagnostics.Decision(topic, "suppressed", "said_recently", n.Source); continue; }
                Pending same;
                if (pending.TryGetValue(topic, out same) && same.Kind == n.Kind && same.Call != null) continue;
                string text = NativeCarSystems.Text(n.Kind);
                if (string.IsNullOrWhiteSpace(text)) continue;
                pending[topic] = new Pending { Kind = n.Kind, Topic = topic, Text = text, Member = NativeCarSystems.Member(n.Kind),
                    Priority = NativeCarSystems.Priority(n.Kind), Session = n.Session, Type = n.Type,
                    Lap = NativeCarSystems.LapBound(n.Kind) ? n.Lap : -1, CapturedUtc = n.Utc,
                    Evidence = "native:" + n.Source + ";kind=" + n.Kind + ";captured=" + n.Utc.ToString("o") };
                LiveDiagnostics.Decision(topic, "detected", "native:" + n.Source, text);
            }
            foreach (var pair in pending.ToArray())
            {
                var p = pair.Value;
                if (p.Call != null && p.Call.DeliveryStartedUtc != DateTime.MinValue)
                { delivered[p.Kind] = p.Call.DeliveryStartedUtc; pending.Remove(pair.Key); continue; }
                if (gs.SessionData.SessionId != p.Session || gs.SessionData.SessionType != p.Type ||
                    p.Lap >= 0 && gs.SessionData.CompletedLaps != p.Lap || !NativeCarSystems.StillCurrent(p.Kind, gs) ||
                    p.Call == null && now - p.CapturedUtc > Lifetime || p.Call != null && (p.Call.DeliveryFailed || now > p.Call.ExpiresUtc))
                { LiveDiagnostics.Decision(p.Topic, "suppressed", "no_longer_current", p.Evidence); pending.Remove(pair.Key); }
            }
        }

        /// <summary>Dringendes (Box, Batterie leer) wartet nur auf Sara und dringenden Funk, der Rest auf freien Funk.</summary>
        public ObservedRaceCall Take(GameStateData gs, DateTime now, bool urgentBusy, bool busy, Func<TeamMember, bool> enabled)
        {
            if (gs == null) return null;
            foreach (var p in pending.Values.OrderByDescending(p => p.Priority).ThenBy(p => p.CapturedUtc))
            {
                if ((NativeCarSystems.Urgent(p.Kind) ? urgentBusy : busy) || enabled != null && !enabled(p.Member)) continue;
                if (p.Call == null)
                {
                    string kind = p.Kind;
                    p.Call = new ObservedRaceCall { Topic = p.Topic, Text = p.Text, Member = p.Member, Priority = p.Priority, Position = -1,
                        SessionId = p.Session, SessionType = p.Type, CompletedLaps = p.Lap, DetectedUtc = now, ExpiresUtc = now.AddSeconds(8),
                        AdditionalValidity = live => NativeCarSystems.StillCurrent(kind, live), Evidence = p.Evidence };
                }
                if (p.Call.IsValid(gs, now) && p.Call.TryReserve(now)) return p.Call;
            }
            return null;
        }
    }
}
