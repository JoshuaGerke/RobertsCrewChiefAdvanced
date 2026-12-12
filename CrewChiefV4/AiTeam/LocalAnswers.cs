using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Einfache Standardfragen, die ohne KI-Aufruf zuverlässig aus der Telemetrie beantwortet werden
    /// (spart Latenz und Kosten). Alles mit "warum", "Strategie", "analysier" usw. geht an die KI.
    /// </summary>
    public static class LocalAnswers
    {
        private static readonly string[] complexMarkers = { "warum", "wieso", "weshalb", "analys", "strategie", "sollten", "sollen wir", "meinst du",
            "undercut", "overcut", "vergleich", "besser", "was hältst", "wie kann ich", "was kann ich", "reicht", "schaffen", "kommen wir", "kriege ich", "krieg ich",
            // Englisch
            "why", "analyz", "strategy", "should we", "should i", "do you think", "compare", "better", "how can i", "what can i", "enough", "make it", "will we", "can we",
            // Spanisch
            "por qué", "por que", "analiz", "estrategia", "deberíamos", "deberiamos", "debería", "deberia", "crees", "compar", "mejor", "opinas",
            "cómo puedo", "como puedo", "qué puedo", "que puedo", "alcanza", "llega", "llegamos", "llego" };

        private static readonly char[] trimChars = { ' ', '?', '.', '!', '¿', '¡' };

        private static bool AnyOf(string q, params string[] parts) => parts.Any(q.Contains);
        private static readonly CultureInfo de = CultureInfo.GetCultureInfo("de-DE");
        private static readonly Regex SafetyTopic = new Regex(
            @"\b(?:vorf(?:ä|ae)ll\w*|unf(?:ä|ae)ll\w*|unfall|dreher|crash\w*|gefahr|gefahrenmeldung\w*|langsamen? (?:fahrzeug|auto|wagen)\w*|stehenden? (?:fahrzeug|auto|wagen)\w*|" +
            @"incidents?|accidents?|spins?|slow cars?|hazards?|incidentes?|accidentes?|trompos?|peligros?)\b", RegexOptions.CultureInvariant);
        private static readonly Regex SafetyReport = new Regex(
            @"\b(?:meld\w*|ansag\w*|durchsag\w*|report\w*|call\w*|warn\w*|avis\w*)\b", RegexOptions.CultureInvariant);
        private static readonly Regex SaraPresence = new Regex(
            @"\b(?:bist du (?:noch )?da|h(?:ö|oe)rst du mich|h(?:ö|oe)re? ich (?:ja )?(?:gar |überhaupt )?nichts|so (?:ruhig|still)|sagst (?:ja )?(?:gar )?nichts|" +
            @"are you (?:still )?there|so quiet|est(?:á|a)s (?:ah(?:í|i)|ahi)|tan callada)\b", RegexOptions.CultureInvariant);

        /// <summary>
        /// Watkins Glen 01.12.: Rob fragte Sara, ob sie noch da ist und dass sie Vorfälle, langsame Autos und Unfälle melden soll.
        /// Das Sprachmodell antwortete „Ich melde Verkehr und Abstände“ und „automatisch kommt das noch nicht, das muss eingebaut
        /// werden“, beides falsch. Die Regel ist fest: Gefahren bis 200 m vor und hinter Rob, Gelb und Safety Car, auch bei
        /// „Spotter aus“, das nur links und rechts abschaltet. Fragen nach dem Warum gehen weiter an die KI.
        /// </summary>
        internal static string SafetyReportingAnswer(string question, bool toSara, bool spotterOn)
        {
            string q = (question ?? "").ToLowerInvariant().Trim();
            if (q.Length == 0 || AnyOf(q, "warum", "wieso", "weshalb", "why", "por qué", "por que")) return null;
            bool presence = toSara && SaraPresence.IsMatch(q);
            bool wish = SafetyTopic.IsMatch(q) && SafetyReport.IsMatch(q);
            if (!presence && !wish) return null;
            string head = presence ? RadioLanguage.Get("local_answers.yes_rob_i_m_here") : RadioLanguage.Get("local_answers.already_on_rob");
            string rule = RadioLanguage.Get("local_answers.spins_stopped_or_crawling_cars_and");
            string spotter = spotterOn ? "" : RadioLanguage.Get("local_answers.only_left_and_right_are_off");
            return head + rule + spotter;
        }

        internal static bool AsksAboutRecentRaceAction(string question) => Regex.IsMatch(question ?? "",
            @"\b(?:überholt|überholen|vorbeigegangen|vorbeigekommen|platzgewinn|positionswechsel)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string RecentOwnPass(string question, RaceDataContext ctx)
        {
            if (!AsksAboutRecentRaceAction(question) || ctx?.Memory == null ||
                ctx.GameState?.SessionData.SessionType != SessionType.Race || ctx.TelemetryAgeSeconds < 0 || ctx.TelemetryAgeSeconds > 1 ||
                !Regex.IsMatch(question, @"\b(?:ich\s+hab(?:e)?|hab(?:e)?\s+ich|ich\s+bin|bin\s+ich)\b", RegexOptions.IgnoreCase))
                return null;
            var gs = ctx.GameState;
            var requested = RaceFieldTools.NamedInQuestion(question, gs);
            if (requested.Count > 1 || requested.Count > 0 && !ctx.SendDriverNames) return null;
            string key = requested.Count == 1 ? gs.OpponentData.FirstOrDefault(p => ReferenceEquals(p.Value, requested[0])).Key : null;
            if (requested.Count == 1 && key == null) return null;
            var events = ctx.Memory.GetEvents(TimeSpan.FromSeconds(45), ctx.NowUtc)
                .Where(e => e.TimeUtc <= ctx.NowUtc && e.Topic == "confirmed-on-track-pass" && (key == null || e.SubjectKey == key))
                .ToArray();
            if (events.Length == 0 || key == null && events.Length > 1) return null;
            string rank = gs.SessionData.ClassPosition > 0 ? " Jetzt " + RaceRadioLanguage.Rank(gs.SessionData, gs.SessionData.ClassPosition) + "." : "";
            return "Ja. " + (ctx.SendDriverNames ? events.Last().Text : "Du bist auf der Strecke an einem Klassengegner vorbeigegangen.") + rank;
        }

        internal static string FuelToFinish(string question, RaceDataContext ctx)
        {
            string q = DriverRadioPreferences.Normalize(question);
            bool fuel = Regex.IsMatch(q, @"\b(?:sprit|tank|kraftstoff|verbrauch|reichweite|liter)\b");
            bool range = Regex.IsMatch(q, @"\b(?:reicht|reichen|reicht's|hin|auskommen|schaff\w*|ziel|rennende|durchkommen|reichweite)\b");
            if (!fuel || !range || ctx?.GameState?.SessionData.SessionType != SessionType.Race ||
                Regex.IsMatch(q, @"\b(?:merke|speicher\w*|wunsch|strategie|undercut|overcut)\b")) return null;
            if (ctx.TelemetryAgeSeconds < 0 || ctx.TelemetryAgeSeconds > 1) return "Für die Spritrechnung fehlen frische Daten.";
            var gs = ctx.GameState;
            var f = gs.FuelData;
            if (!f.FuelUseActive || !TrackAwareness.InRange(f.FuelLeft, 0, 10000).HasValue)
                return "Ich habe gerade keinen verlässlichen Tankstand.";
            float consumption = FuelEstimate.Consumption(ctx.Memory, gs, out bool provisional, out _);
            if (!(consumption > 0)) return "Noch " + FuelWatch.Litres(f.FuelLeft) + ". Für die Reichweite fehlt ein gemessener Verbrauch.";
            int requestedLaps = 0;
            var explicitLaps = Regex.Match(q, @"\bfuer (\d{1,3}) runden\b");
            if (explicitLaps.Success) int.TryParse(explicitLaps.Groups[1].Value, out requestedLaps);
            var estimate = FuelEstimate.From(ctx, minimumMeasuredLaps: 1);
            string basis = provisional ? "Hochgerechnet etwa " : "Rechnerisch etwa ";
            string rangeText = basis + (f.FuelLeft / consumption).ToString("0.0", de) + " Runden Sprit.";
            if (requestedLaps <= 0 && estimate == null) return rangeText + " Die Restdistanz bis ins Ziel ist noch offen.";
            float balance = requestedLaps > 0 ? f.FuelLeft - requestedLaps * consumption : -estimate.AdditionalWithoutReserve;
            float reserve = requestedLaps > 0 ? consumption * FuelWatch.SafetyMarginLaps : estimate.ReserveLitres;
            string distance = requestedLaps > 0 ? "für " + requestedLaps + " Runden" : "bis ins Ziel";
            string reference = requestedLaps <= 0 && estimate != null && !float.IsNaN(estimate.ReferenceLap)
                ? " Gerechnet mit deiner Bestzeit von heute, " + LapTime(estimate.ReferenceLap) + ", für etwa " + Math.Round(estimate.LapsRemaining).ToString("0", de) + " Runden." : "";
            if (balance < 0) return "Nach aktueller Rechnung fehlen " + FuelWatch.Litres(-balance) + " " + distance + "." + reference;
            if (balance < reserve) return "Der Sprit reicht rechnerisch " + distance + ". Die Reserve ist knapp." + reference;
            return "Der Sprit reicht rechnerisch " + distance + ". Etwa " + FuelWatch.Litres(balance) + " bleiben übrig." + reference;
        }

        internal static string PreviousStintFuel(string question, RaceDataContext ctx)
        {
            if (ctx?.GameState == null || string.IsNullOrWhiteSpace(question) ||
                !Regex.IsMatch(question,@"\b(?:verbrauch|verbrauch\w*|liter pro runde|sprit pro runde)\b",RegexOptions.IgnoreCase) ||
                complexMarkers.Any(question.ToLowerInvariant().Contains) ||
                Regex.IsMatch(question,@"\b(?:gegner|vordermann|hintermann)\b",RegexOptions.IgnoreCase) ||
                RaceFieldTools.NamedInQuestion(question,ctx.GameState).Count != 0) return null;
            var stint = DriverMemory.PreviousStint(ctx);
            double? litres = (double?)stint?["gemessener_sprit_pro_runde_l"];
            return litres.HasValue ? "Aus dieser Sitzung fehlt mir noch eine stabile Messung. Beim letzten Stint hier waren es " +
                litres.Value.ToString("0.0",de) + " Liter pro Runde." : null;
        }
        private static readonly Regex TrackNeighbourQuestion = new Regex(
            @"^(?:wer (?:ist|liegt|fährt)|(?:fährt|ist|liegt) (?:aktuell |gerade |noch )?(?:jemand|ein (?:auto|wagen|fahrzeug))|wie weit (?:ist|liegt)|wie (?:groß|knapp) ist der abstand|abstand|wie viel (?:abstand|zeit))\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        private static readonly Regex PresenceQuestion = new Regex(@"^(?:fährt|ist|liegt) (?:aktuell |gerade |noch )?(?:jemand|ein (?:auto|wagen|fahrzeug))\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        private static readonly Regex Ahead = new Regex(@"\b(?:vor mir|vor uns|nach vorn(?:e)?|vordermann|vorne)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        private static readonly Regex Behind = new Regex(@"\b(?:hinter mir|hinter uns|nach hinten|hintermann|hinten)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal static bool NeighbourReplyStillCurrent((string Text, string Evidence) original, (string Text, string Evidence) live)
        {
            if (original.Equals(live)) return true;
            if (original.Evidence == null || original.Evidence != live.Evidence || live.Text == null) return false;
            const string interval = @"(?<v>\d+,\d+) Sekunden";
            var a = Regex.Matches(original.Text, interval);
            var b = Regex.Matches(live.Text, interval);
            if (a.Count == 0 || a.Count != b.Count || Regex.Replace(original.Text, interval, "") != Regex.Replace(live.Text, interval, ""))
                return false;
            for (int i = 0; i < a.Count; i++)
                if (Math.Abs(double.Parse(a[i].Groups["v"].Value, de) - double.Parse(b[i].Groups["v"].Value, de)) > .4)
                    return false;
            return true;
        }

        internal static string TrackNeighbour(string question, RaceDataContext ctx) => TrackNeighbour(question, ctx, out _);

        internal static string TrackNeighbour(string question, RaceDataContext ctx, out string evidence)
        {
            evidence = null;
            if (string.IsNullOrWhiteSpace(question) || !TrackNeighbourQuestion.IsMatch(question.Trim()) ||
                complexMarkers.Any(marker => question.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0) ||
                Regex.IsMatch(question, @"\bbox\w*\b|\b(?:stopp|reifen|sektor|unfall|überrund)\w*\b", RegexOptions.IgnoreCase))
                return null;
            bool ahead = Ahead.IsMatch(question), behind = Behind.IsMatch(question);
            if (!ahead && !behind) return null;
            if (ctx?.GameState == null) return "Ich habe gerade keine aktuellen Verkehrsdaten.";
            var gs = ctx.GameState;
            DateTime source = gs.SourceTelemetryUtc == DateTime.MinValue ? gs.Now : gs.SourceTelemetryUtc;
            if (source == DateTime.MinValue || ctx.NowUtc < source || ctx.NowUtc - source > TimeSpan.FromSeconds(1))
                return "Ich habe gerade keine aktuellen Verkehrsdaten.";

            bool physical = gs.SessionData.SessionType != SessionType.Race ||
                PresenceQuestion.IsMatch(question.Trim()) ||
                question.IndexOf("auf der strecke", StringComparison.OrdinalIgnoreCase) >= 0 ||
                question.IndexOf("in metern", StringComparison.OrdinalIgnoreCase) >= 0;
            bool presence = PresenceQuestion.IsMatch(question.Trim());
            bool metresOnly = question.IndexOf("in metern", StringComparison.OrdinalIgnoreCase) >= 0;
            string result = NeighbourAnswer(ctx, ahead, physical, presence, metresOnly, out evidence);
            if (!ahead || !behind) return result;
            string rear = NeighbourAnswer(ctx, false, physical, presence, metresOnly, out var rearEvidence);
            evidence = evidence + "|" + rearEvidence;
            return result + " " + rear;
        }

        private static string NeighbourAnswer(RaceDataContext ctx, bool ahead, bool physical, bool presence, bool metresOnly, out string evidence)
        {
            evidence = null;
            var gs = ctx.GameState;
            string direction = ahead ? "vor dir" : "hinter dir";
            if (physical)
            {
                var snapshot = ctx.Tracks?.Snapshot;
                var car = snapshot != null && snapshot.IsCurrent(ctx)
                    ? snapshot.Cars.Where(c => !c.InPits && c.SpatiallyConsistent &&
                        (ahead ? c.RouteGapM > 0 : c.RouteGapM < 0) &&
                        gs.OpponentData.TryGetValue(c.Key, out var live) && live != null && live.IsActive && !live.InPits &&
                        RaceReader.Identity("", live) == c.NativeIdentity)
                        .OrderBy(c => Math.Abs(c.RouteGapM.Value)).FirstOrDefault()
                    : null;
                if (car == null) return "Ich kann das nächste Auto " + direction + " auf der Strecke gerade nicht sicher zuordnen.";
                evidence = car.NativeIdentity;
                string name = ctx.SendDriverNames ? car.Name : null;
                if (presence) return (string.IsNullOrWhiteSpace(name) ? "Da fährt ein Wagen" : name + " fährt") + " " + direction + ".";
                if (!metresOnly && car.TrackIntervalSeconds.HasValue)
                    return (string.IsNullOrWhiteSpace(name) ? "Ein Wagen" : name) + " ist auf der Strecke ungefähr " +
                        car.TrackIntervalSeconds.Value.ToString("0.0", de) + " Sekunden " + direction + ".";
                double distance = Math.Round(Math.Abs(car.RouteGapM.Value) / 5) * 5;
                return (string.IsNullOrWhiteSpace(name) ? "Ein Wagen" : name) +
                    " ist auf der Strecke " + (distance < 5 ? "direkt " : "etwa " + distance.ToString("0", de) + " Meter ") + direction + ".";
            }

            var rival = RaceDataTools.Neighbour(gs, ahead);
            if (rival == null) return "Ich kann den Nachbarn " + direction + " in der Wertung gerade nicht sicher zuordnen.";
            evidence = RaceReader.Identity(ahead ? gs.SessionData.OpponentKeyInFront : gs.SessionData.OpponentKeyBehind, rival);
            string who = ctx.SendDriverNames && rival.CanUseName ? RadioPhraseCatalog.SafeRivalName(rival.DriverRawName) : "";
            var gap = RaceDataTools.ReadGap(ctx, rival, ahead);
            string basis = RaceRadioLanguage.SeparateClass(gs.SessionData) ? "In deiner Klasse " : "In der Wertung ";
            if (!gap.IsRaceGap || gap.Kind == RaceGapKind.TrackDistanceEstimate)
                return basis + "liegt " + (string.IsNullOrWhiteSpace(who) ? "ein Gegner" : who) + " " + direction +
                    ". Einen Zeitabstand habe ich gerade nicht sicher.";
            string interval = (gap.IsEstimated ? "etwa " : "") + gap.Seconds.ToString("0.0", de) + " Sekunden";
            return RaceRadioLanguage.MeasuredGap(ahead, who, interval, RaceRadioLanguage.SeparateClass(gs.SessionData));
        }

        internal static string CompareRivalLap(string question, RaceDataContext ctx)
        {
            if (ctx?.GameState == null || string.IsNullOrWhiteSpace(question) || ctx.TelemetryAgeSeconds < 0 ||
                ctx.TelemetryAgeSeconds > 1 || !Regex.IsMatch(question, @"\b(rundenzeitvergleich|rundenzeit(en)?|bestzeit(en)?|letzte runde)\b",
                    RegexOptions.IgnoreCase) || !Regex.IsMatch(question, @"\b(vergleich\w*|schneller|langsamer|rundenzeitvergleich|gegen|gegenüberstell\w*|unterschied|differenz)\b",
                    RegexOptions.IgnoreCase)) return null;
            var gs = ctx.GameState;
            var matches = RaceFieldTools.NamedInQuestion(question, gs);
            if (matches.Count > 0 && !ctx.SendDriverNames) return "Die Namensfreigabe ist ausgeschaltet.";
            if (matches.Count > 1) return "Welche Startnummer meinst du?";
            bool ahead = Ahead.IsMatch(question), behind = Behind.IsMatch(question);
            var car = matches.Count == 1 ? matches[0] : ahead != behind && gs.SessionData.SessionType == SessionType.Race ?
                RaceDataTools.Neighbour(gs, ahead) : null;
            if (car == null || !car.IsActive || car.InPits) return null;
            if (ctx.Tracks != null && !ctx.Tracks.OpponentFresh(ctx, car))
                return "Für den Vergleich fehlen mir gerade frische Daten zu diesem Fahrer.";
            bool best = Regex.IsMatch(question, @"\bbestzeit(en)?\b", RegexOptions.IgnoreCase);
            float own = best ? gs.SessionData.PlayerLapTimeSessionBest : gs.SessionData.LapTimePrevious;
            float rival = best ? car.CurrentBestLapTime : car.LastLapTime;
            if (!best && (!gs.SessionData.PreviousLapWasValid || !car.LastLapValid) ||
                !TrackAwareness.InRange(own, 10, 3600).HasValue || !TrackAwareness.InRange(rival, 10, 3600).HasValue)
                return "Für den Rundenzeitvergleich fehlen gültige Zeiten.";
            string name = ctx.SendDriverNames && car.CanUseName ? RadioPhraseCatalog.SafeRivalName(car.DriverRawName) : "";
            if (name.Length == 0) name = "Der Gegner";
            double delta = rival - own;
            if (Math.Abs(delta) < .05) return (best ? "Eure Bestzeiten" : "Eure letzten gültigen Runden") + " liegen fast gleichauf.";
            return (best ? "Bei der Bestzeit liegt " + name + " " + GermanRadioText.Interval(Math.Abs(delta)) +
                (delta < 0 ? " vorn." : " hinter dir.") : "Letzte Runde war " + name + " " +
                GermanRadioText.Interval(Math.Abs(delta)) + (delta < 0 ? " schneller." : " langsamer."));
        }

        /// <summary>
        /// Frage nach dem aktuellen Verbrauch („was ich ungefähr an Sprit verbrauche“). Rob 16.11., Bathurst: Die erste Antwort sagte
        /// „noch nicht zuverlässig“, obwohl eine vorläufige Schätzung vorlag. Jetzt kommt sofort die Zahl – als Schätzung gekennzeichnet.
        /// Auch längere, umgangssprachliche Fragen; Gegnerfragen und Strategiefragen gehen weiter an die Auswertung.
        /// </summary>
        /// <summary>Geschätzter Verbrauch aus Training und Quali, ausdrücklich ohne belastbare Rennwerte (5 Formulierungen).</summary>
        internal static string SessionSplit(GameStateData gs)
        {
            var parts = FuelCarry.Breakdown(gs);
            if (parts.Count < 2) return null;
            var spoken = parts.Select(p => (p.Key == SessionType.Qualify || p.Key == SessionType.PrivateQualify ? RadioLanguage.Get("local_answers.qualifying") :
                RadioLanguage.Get("local_answers.practice")) + RadioLanguage.Num(p.Value.Key, "0.00") +
                RadioLanguage.Format(p.Value.Value == 1 ? "local_answers.over_laps_single" : "local_answers.over_laps_plural", p.Value.Value));
            return string.Join(", ", spoken) + ".";
        }

        internal static string CarriedFuelAnswer(float perLap, int laps, GameStateData gs, string driverName = null)
        {
            string c = RadioLanguage.Num(perLap, "0.00");
            string name = string.IsNullOrWhiteSpace(driverName) ? "Rob" : driverName.Trim();
            string basis = laps > 0 ? RadioLanguage.Format("local_answers.from_laps", laps) : "";
            // Rob 21.11.: „Practice und Quali zusammengerechnet“ – bei mehreren Sessions jede einzeln, dann das gemeinsame Mittel.
            string split = SessionSplit(gs);
            string text = RadioVariants.Pick("fuel-carried",
                RadioLanguage.Format("local_answers.we_don_t_have_solid_race", c, basis, name),
                RadioLanguage.Format("local_answers.just_an_estimate_practice_and_qualifying", name, c),
                RadioLanguage.Format("local_answers.estimated_average_from_practice_and_qualifying", c),
                RadioLanguage.Format("local_answers.from_the_practice_laps_about_litres", c, name),
                RadioLanguage.Format("local_answers.roughly_litres_per_lap_estimated_from", c));
            if (split != null) text = split + " " + text;
            float left = gs == null ? -1 : gs.FuelData.FuelLeft;
            if (gs != null && gs.FuelData.FuelUseActive && left > 0 && !float.IsNaN(left) && !float.IsInfinity(left))
                text += " " + RadioLanguage.Format("local_answers.with_litres_that_would_be_about", RadioLanguage.Num(left, "0"), (int)Math.Floor(left / perLap));
            return text;
        }

        public static string FuelConsumption(string question, GameStateData gs, AiRaceMemory memory, string driverName = null)
        {
            if (gs == null || string.IsNullOrWhiteSpace(question)) return null;
            string q = question.ToLowerInvariant();
            if (q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length > 22 || complexMarkers.Any(m => q.Contains(m))) return null;
            bool consumption = AnyOf(q, "verbrauch", "verbräuch", "consumption", "consum", "pro runde", "per lap", "por vuelta", "burn");
            // Rob 20.11.: „die ca. Verbräuche aus Practice und Quali“ – ohne das Wort Sprit.
            bool fuelWord = AnyOf(q, "sprit", "benzin", "kraftstoff", "fuel", "combustible", "gasolina") ||
                consumption && AnyOf(q, "practice", "training", "quali", "libres", "clasificación");
            if (!fuelWord || !consumption) return null;
            if (AnyOf(q, "gegner", "vordermann", "hintermann", " hat ", "opponent", "rival", " tiene ")) return null;
            // Rob 20.11.: In der Box vor dem Rennen nach dem Verbrauch aus Training und Quali gefragt: ehrlich als Schätzung.
            float carried = FuelCarry.For(gs);
            bool measuredHere = memory != null && (memory.AverageFuelPerLap(out int ownLaps) > 0 && ownLaps > 0 || memory.ProvisionalFuelPerLap(gs) > 0);
            if (carried > 0 && !measuredHere) return CarriedFuelAnswer(carried, FuelCarry.Laps(gs), gs, driverName);
            if (!gs.FuelData.FuelUseActive || float.IsNaN(gs.FuelData.FuelLeft) || float.IsInfinity(gs.FuelData.FuelLeft) || gs.FuelData.FuelLeft < 0)
                return RadioLanguage.Get("local_answers.no_reliable_fuel_reading_right_now");
            float perLap = FuelEstimate.Consumption(memory, gs, out bool provisional, out int measuredLaps);
            if (!(perLap > 0))
                return RadioLanguage.Get("local_answers.i_need_a_few_hundred_metres");
            string l = RadioLanguage.Num(perLap, "0.0"), left = RadioLanguage.Num(gs.FuelData.FuelLeft, "0");
            int laps = (int)Math.Floor(gs.FuelData.FuelLeft / perLap);
            return provisional
                ? RadioLanguage.Format("local_answers.first_estimate_about_litres_per_lap", l, left, laps)
                : RadioLanguage.Format("local_answers.measured_litres_per_lap_with_litres", l, left, laps);
        }

        private static bool Sector(float v) => !float.IsNaN(v) && !float.IsInfinity(v) && v > 1 && v < 1000;

        /// <summary>
        /// Hochrechnung der laufenden Runde (Rob 16.11.2026, Bathurst: „Kannst du abschätzen, wie ich diese Runde zu Ende bringe?“ –
        /// „Ihr habt doch die Sektorenbestzeiten.“). Bereits gefahrene Sektoren dieser Runde plus die Sektoren deiner Bestrunde für den
        /// Rest; dazu, was mit deinen besten Einzelsektoren drin wäre. Im ersten Sektor gibt es noch nichts Gemessenes dieser Runde.
        /// </summary>
        public static string LapPrediction(string question, GameStateData gs)
        {
            if (gs == null || string.IsNullOrWhiteSpace(question)) return null;
            string q = question.ToLowerInvariant();
            if (!AnyOf(q, "hochrechn", "vorausschätz", "voraussch", "abschätz", "abschaetz", "zu ende bring", "wie beende", "welche zeit wird", "was für eine zeit wird",
                "rundenzeit wird", "predict", "projected lap", "what time will", "estimar la vuelta", "qué tiempo voy", "que tiempo voy")) return null;
            if (AnyOf(q, "sprit", "fuel", "combustible", "reifen", "tyre", "neumátic", "gegner", "rival", "vordermann", "hintermann")) return null;
            var s = gs.SessionData;
            float b1 = s.PlayerBestLapSector1Time, b2 = s.PlayerBestLapSector2Time, b3 = s.PlayerBestLapSector3Time;
            float best = s.PlayerLapTimeSessionBest;
            if (!Sector(b1) || !Sector(b2) || !Sector(b3) || !(best > 10 && best < 3600))
                return RadioLanguage.Get("local_answers.i_need_a_valid_lap_with");
            float predicted, theoretical;
            if (s.SectorNumber == 2 && Sector(s.LastSector1Time))
            {
                predicted = s.LastSector1Time + b2 + b3;
                theoretical = s.LastSector1Time + Best(s.PlayerBestSector2Time, b2) + Best(s.PlayerBestSector3Time, b3);
            }
            else if (s.SectorNumber == 3 && Sector(s.LastSector1Time) && Sector(s.LastSector2Time))
            {
                predicted = s.LastSector1Time + s.LastSector2Time + b3;
                theoretical = s.LastSector1Time + s.LastSector2Time + Best(s.PlayerBestSector3Time, b3);
            }
            else
                return RadioLanguage.Get("local_answers.still_in_sector_one_nothing_measured");
            float delta = predicted - best;
            string verdict = Math.Abs(delta) < .05f ? RadioLanguage.Get("local_answers.right_on_your_best")
                : delta < 0 ? RadioLanguage.Format("local_answers.quicker_than_your_best", RadioLanguage.Num(-delta, "0.0"))
                : RadioLanguage.Format("local_answers.off_your_best", RadioLanguage.Num(delta, "0.0"));
            string text = RadioLanguage.Format("local_answers.projection_if_you_drive_the_rest", LapTime(predicted), verdict);
            if (theoretical < predicted - .05f)
                text += RadioLanguage.Format("local_answers.with_your_best_individual_sectors_is", LapTime(theoretical));
            if (!s.CurrentLapIsValid)
                text += RadioLanguage.Get("local_answers.the_lap_is_invalid_though");
            return text;
        }

        private static float Best(float individual, float fallback) => Sector(individual) && individual < fallback ? individual : fallback;

        internal static bool AskedTimeLeft(string q) =>
            AnyOf(q, "zeit bleibt", "zeit noch", "restzeit", "wie lange noch", "wie lange geht", "minuten noch", "wie viel zeit", "wieviel zeit",
                "time left", "time remaining", "how long left", "how long to go", "how much time", "minutes left",
                "tiempo queda", "tiempo me queda", "tiempo restante", "cuánto queda", "cuanto queda", "minutos quedan") &&
            !AnyOf(q, "runde", " lap", "vuelta", "stint", "reifen", "tyre", "tire", "neumátic", "sprit", "fuel", "combustible", "box", "pit");

        /// <summary>Restzeit wie auf der Uhr: Minuten abgerundet, unter zehn Minuten mit Sekunden.</summary>
        internal static string TimeLeftAnswer(SessionData s)
        {
            if (s == null || !s.SessionHasFixedTime || !(s.SessionTimeRemaining >= 0) || s.SessionTimeRemaining > 200000)
            {
                if (s != null && !s.SessionHasFixedTime && s.SessionNumberOfLaps > 0 && s.SessionLapsRemaining > 0 && s.SessionLapsRemaining < 10000)
                    return RadioLanguage.Format(
                        s.SessionLapsRemaining == 1 ? "local_answers.lap_race_remaining_single" : "local_answers.lap_race_remaining_plural",
                        s.SessionLapsRemaining);
                return RadioLanguage.Get("local_answers.the_sim_isn_t_giving_a");
            }
            return RadioLanguage.Get("local_answers.msg") + TimeLeftText(s.SessionTimeRemaining) + RadioLanguage.Get("local_answers.to_go");
        }

        internal static string TimeLeftText(double seconds)
        {
            int total = (int)Math.Floor(Math.Max(0, seconds)), m = total / 60, sec = total % 60;
            if (m >= 10) return m + RadioLanguage.Get("local_answers.minutes");
            if (m == 0) return sec + RadioLanguage.Get("active_race_observer.seconds");
            string min = m == 1 ? RadioLanguage.Get("local_answers.1_minute") : m + RadioLanguage.Get("local_answers.minutes");
            return sec == 0 ? min : min + RadioLanguage.Format("local_answers.msg_2", sec);
        }

        private static readonly HashSet<string> commonCapitalWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Hintermann", "Vordermann", "Platz", "Position", "Runde", "Runden", "Box", "Führende", "Führender", "Leader", "Sektor", "Klasse",
            "Auto", "Wagen", "Gegner", "Fahrer", "Ben", "Mik", "Sara", "Sarah", "Rob", "Spitze", "Abstand", "Zweikampf", "Gelb", "Strecke",
        };

        /// <summary>Steht in der Frage ein Wort, das wie ein Name aussieht (groß geschrieben, nicht am Satzanfang, kein Allerweltswort)?</summary>
        internal static bool MentionsUnknownName(string question)
        {
            var words = System.Text.RegularExpressions.Regex.Split(question ?? "", @"[^\p{L}'-]+").Where(w => w.Length >= 3).ToList();
            return words.Skip(1).Any(w => char.IsUpper(w[0]) && !commonCapitalWords.Contains(w));
        }

        public static string TryAnswer(string question, GameStateData gs, AiRaceMemory memory, bool allowDriverNames = true)
        {
            if (gs == null || string.IsNullOrWhiteSpace(question))
            {
                return null;
            }
            string q = question.ToLowerInvariant();
            // LMU 18.11.: Spritmenge für eine genannte Renndistanz rechnet die Crew sofort selbst, auch bei längerer Frage.
            if (RaceFuelPlan.AsksFuelForDistance(q))
            {
                string plan = RaceFuelPlan.Answer(question, gs, memory);
                if (plan != null) return plan;
            }
            if (q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length > 10 || complexMarkers.Any(m => q.Contains(m)))
            {
                return null;
            }

            string trimmed = q.Trim(trimChars);
            if (q.Contains("wo bin ich") || q.Contains("wo auf der strecke") || q.Contains("welchem sektor") ||
                trimmed == "where am i" || trimmed == "where am i on track" || AnyOf(q, "which sector", "what sector") ||
                trimmed == "dónde estoy" || trimmed == "donde estoy" || AnyOf(q, "qué sector", "que sector"))
            {
                int sector = gs.SessionData.SectorNumber;
                return gs.PitData.InPitlane ? RadioLanguage.Get("local_answers.you_re_in_the_pit_lane") :
                    sector >= 1 && sector <= 3 ? RadioLanguage.Get("local_answers.you_re_in_sector") + sector + "." :
                    RadioLanguage.Get("local_answers.the_sim_isn_t_giving_a_2");
            }

            // LMU Sebring 23.11.: „Wer ist dieser Wilcox hinter mir?“ – die Sim schreibt „Willcox“, die schnelle Antwort nannte den
            // Hintermann laut Abstand (Bartosz). Wer nach einer Person fragt, deren Name nicht eindeutig im Feld steht, bekommt die
            // Antwort vom Sprachmodell mit dem ganzen Feld.
            if (AnyOf(q, "wer ist", "wer war", "who is", "who's", "who was", "quién es", "quien es", "quién era", "quien era") &&
                RaceFieldTools.NamedInQuestion(question, gs).Count == 0 && MentionsUnknownName(question))
                return null;

            bool lapTimeWords = AnyOf(q, "rundenzeit", "letzte runde", "lap time", "laptime", "last lap", "tiempo de vuelta", "última vuelta", "ultima vuelta");
            var named = RaceFieldTools.NamedInQuestion(question, gs);
            if (named.Count > 0 && !allowDriverNames)
                return RadioLanguage.Get("local_answers.driver_names_are_switched_off");
            if (named.Count > 1)
                return RadioLanguage.Get("local_answers.that_name_isn_t_unique_which");
            if (named.Count == 1)
            {
                var opponent = named[0];
                if (lapTimeWords)
                    return opponent.LastLapTime > 0 && opponent.LastLapTime < 3600 ?
                        RadioPhraseCatalog.SafeRivalName(opponent.DriverRawName) + RadioLanguage.Get("local_answers.last_lap") + LapTime(opponent.LastLapTime) + "." :
                        RadioLanguage.Get("local_answers.no_lap_time_for_that_driver");
                if (AnyOf(q, "position", "platz", "place", "posición", "posicion", "puesto"))
                    return opponent.ClassPosition > 0 ?
                        RadioPhraseCatalog.SafeRivalName(opponent.DriverRawName) + RadioLanguage.Get("local_answers.class_position") + opponent.ClassPosition + "." :
                        RadioLanguage.Get("local_answers.no_reliable_position_for_that_driver");
                return null;
            }
            if (AnyOf(q, "sprit", "benzin", "kraftstoff", "tank", "fuel", "combustible", "gasolina", "depósito", "deposito") &&
                AnyOf(q, "wie viel", "wieviel", "stand", "noch", "how much", "left", "remaining", "level", "cuánt", "cuant", "queda", "nivel"))
            {
                // Unknown rival names must never fall through to our own tank value.
                if (q.Contains(" hat ") || q.Contains(" haben die ") || q.Contains("gegner") || q.Contains("vordermann") || q.Contains("hintermann") ||
                    AnyOf(q, " has ", " does ", " have they", "opponent", "rival", "car ahead", "car in front", "car behind", " tiene ", " tienen ",
                        "el de delante", "el de detrás", "el de detras")) return null;
                if (!gs.FuelData.FuelUseActive || float.IsNaN(gs.FuelData.FuelLeft) || float.IsInfinity(gs.FuelData.FuelLeft) || gs.FuelData.FuelLeft < 0)
                {
                    return RadioLanguage.Get("local_answers.no_reliable_fuel_reading_right_now_2");
                }
                string litres = RadioLanguage.Num(gs.FuelData.FuelLeft, "0");
                float perLap = FuelEstimate.Consumption(memory, gs, out bool provisional, out _);
                if (perLap > 0)
                {
                    int laps = (int)Math.Floor(gs.FuelData.FuelLeft / perLap);
                    string key = provisional
                        ? (laps == 1 ? "local_answers.fuel_left_provisional_single" : "local_answers.fuel_left_provisional_plural")
                        : (laps == 1 ? "local_answers.fuel_left_laps_single" : "local_answers.fuel_left_laps_plural");
                    return RadioLanguage.Format(key, litres, laps);
                }
                return RadioLanguage.Format("local_answers.litres_in_the_tank_i_haven", litres);
            }

            // LMU 18.11.: „Wie viel Zeit bleibt mir noch?“ beantwortete das Modell aus einem älteren Stand (5:18 statt 6:17).
            // Die Restzeit kommt jetzt direkt aus dem aktuellen Spielstand, auf die Sekunde wie die Anzeige.
            if (AskedTimeLeft(q))
                return TimeLeftAnswer(gs.SessionData);

            // Startplatz (Rob 16.11.2026: „Welche Position zum Start?“ blieb unbeantwortet). Ohne Gegnerbezug ist der eigene Platz gemeint.
            bool rivalWords = AnyOf(q, "gegner", "vordermann", "hintermann", "führende", "fuehrende", "leader", "opponent", "rival", "car ahead",
                "car behind", "líder", "lider");
            if (!rivalWords && (AnyOf(q, "startplatz", "startposition", "grid position", "on the grid", "posición de salida", "posicion de salida", "parrilla") ||
                q.Contains("start") && AnyOf(q, "position", "platz", "place", "posición", "posicion", "puesto")))
                return StartPositionAnswer(gs.SessionData);
            if (!rivalWords && AnyOf(q, "welche position", "welcher platz", "welchem platz", "auf welcher position", "what position", "what place",
                "qué posición", "que posicion", "qué puesto", "que puesto") && q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length <= 5)
                q = "mein " + q; // kurze Frage ohne „mein“ meint den eigenen Platz

            // Only explicitly self-referential short questions qualify for the own-car shortcut.
            bool ownQuestion = q.Contains("mein ") || q.Contains("meine") || q.Contains("unsere") || q.Contains("bin ich") || q.Contains("sind wir") ||
                q.Trim(' ', '?', '.', '!') == "letzte runde" || q.Trim(' ', '?', '.', '!') == "wie war die letzte runde" || q.Trim(' ', '?', '.', '!') == "rundenzeit" ||
                new[] { "my", "our", "am i", "are we", "mi", "mis", "nuestro", "nuestra", "estoy", "vamos", "voy" }.Any(w => TeamRouter.HasWord(q, w)) ||
                new[] { "last lap", "lap time", "how was the last lap", "última vuelta", "ultima vuelta", "tiempo de vuelta",
                    "cómo fue la última vuelta", "como fue la ultima vuelta" }.Contains(trimmed);
            if (!ownQuestion) return null;
            if (OwnTyreAnswer.Matches(question)) return OwnTyreAnswer.Answer(gs, DateTime.UtcNow);

            if (q.Contains("gesamtplatz") || q.Contains("klassenplatz") || q.Contains("position") || q.Contains("welcher platz") || q.Contains("welchem platz") || q.Contains("wievielter") || q.Contains("wie vielter") ||
                AnyOf(q, "what place", "which place", "posición", "posicion", "puesto", "qué lugar", "que lugar"))
            {
                var session = gs.SessionData;
                if (session.SessionType == SessionType.Race)
                {
                    if (AnyOf(q, "gesamt", "overall", "general"))
                        return session.OverallPosition > 0 ? RadioLanguage.Format("local_answers.p_overall", session.OverallPosition) :
                            RadioLanguage.Get("local_answers.i_don_t_have_your_overall");
                    if (AnyOf(q, "klasse", "class", "clase"))
                        return session.ClassPosition > 0 ? RadioLanguage.Format("local_answers.p_in_class", session.ClassPosition) :
                            RadioLanguage.Get("local_answers.i_don_t_have_your_class");
                    if (RaceRadioLanguage.SeparateClass(session)) return RaceRadioLanguage.RaceRanks(session) + ".";
                }
                int pos = session.ClassPosition > 0 ? session.ClassPosition : session.OverallPosition;
                if (pos <= 0)
                {
                    return RadioLanguage.Get("local_answers.i_m_not_sure_of_your");
                }
                int cars = gs.SessionData.NumCarsInPlayerClass;
                return cars > 0 ? RadioLanguage.Format("local_answers.p_of", pos, cars) :
                    RadioLanguage.Format("local_answers.p", pos);
            }

            if (lapTimeWords)
            {
                float last = gs.SessionData.LapTimePrevious;
                if (float.IsNaN(last) || float.IsInfinity(last) || last <= 0 || last >= 3600)
                {
                    return RadioLanguage.Get("local_answers.no_timed_lap_yet");
                }
                string answer = RadioLanguage.Get("local_answers.last_lap_2") + LapTime(last) +
                    (gs.SessionData.PreviousLapWasValid ? "." : RadioLanguage.Get("local_answers.but_invalid"));
                float best = gs.SessionData.PlayerLapTimeSessionBest;
                if (best > 0 && best < last - 0.05f)
                {
                    answer += RadioLanguage.Get("local_answers.best") + LapTime(best) + ".";
                }
                return answer;
            }
            return null;
        }

        internal static string StartPositionAnswer(SessionData s)
        {
            // 0.43 A7 (AMS2 Imola 30.11.): Startplatz in drei Fassungen. Die Sprachfrage las den Startplatz direkt aus der Sim,
            // Status, Zwischenstand und Start-Urteil aus RaceStartLatch (Startaufstellung beim Wechsel auf Grün). Jetzt eine Quelle.
            int start = RaceStartLatch.Position(s);
            if (start <= 0) start = s.SessionStartClassPosition;
            bool race = s.SessionType == SessionType.Race;
            bool running = race && s.SessionPhase != SessionPhase.Countdown && s.SessionPhase != SessionPhase.Gridwalk &&
                s.SessionPhase != SessionPhase.Formation && s.SessionPhase != SessionPhase.Garage && s.SessionPhase != SessionPhase.Unavailable;
            if (race && !running && s.ClassPosition > 0)
                return RadioLanguage.Format("local_answers.you_start_from_p", s.ClassPosition);
            if (race && start > 0)
            {
                int gained = s.ClassPosition > 0 ? start - s.ClassPosition : 0;
                string tail = gained > 0 ? RadioLanguage.Format("local_answers.now_p_up", s.ClassPosition, gained)
                    : gained < 0 ? RadioLanguage.Format("local_answers.now_p", s.ClassPosition)
                    : RadioLanguage.Get("local_answers.and_that_s_where_you_are");
                return RadioLanguage.Format("local_answers.started_from_p", start) + tail;
            }
            return RadioLanguage.Get("local_answers.i_don_t_have_the_grid");
        }

        public static string LapTime(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0 || seconds >= 86400)
                return RadioLanguage.Get("local_answers.time_not_available");
            var culture = RadioLanguage.Culture;
            long milliseconds = (long)Math.Round((double)seconds * 1000, MidpointRounding.AwayFromZero);
            long minutes = milliseconds / 60000;
            decimal remainder = (milliseconds % 60000) / 1000m;
            return minutes > 0 ? minutes + ":" + remainder.ToString("00.000", culture) : remainder.ToString("0.000", culture);
        }
    }
}
