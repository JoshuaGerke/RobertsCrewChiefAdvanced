using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CrewChiefV4.AiTeam.Hazards;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Spritmenge für eine vom Fahrer genannte Renndistanz (LMU-Test 18.11.2026). Rob: „Geh von den zweieinhalb Litern aus und
    /// rechne hoch, was das bei 30 Minuten bedeutet.“ Die Crew verweigerte die Rechnung, weil die Renndistanz noch nicht aus
    /// dem Spiel kam. Die Distanz des Fahrers ist eine belegte Vorgabe: gerechnet wird mit gemessenem Verbrauch (sonst dem
    /// genannten) und der eigenen Rundenzeit; im Zeitrennen eine Runde nach Ablauf, dazu eine Runde Reserve.
    /// </summary>
    internal static class RaceFuelPlan
    {
        private static readonly Regex minutes = new Regex(@"(\d+(?:[.,]\d+)?)\s*(?:minuten|minute|min\b|minutes|minute|minutos|minuto)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex hours = new Regex(@"(\d+(?:[.,]\d+)?)\s*(?:stunden|stunde|std\b|hours|hour|horas|hora)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex laps = new Regex(@"(\d+)\s*(?:runden|runde|laps|lap|vueltas|vuelta)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex litres = new Regex(@"(\d+(?:[.,]\d+)?)\s*(?:liter|litern|litre|litres|liters|litros|l\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool AsksFuelForDistance(string q)
        {
            string s = (q ?? "").ToLowerInvariant();
            bool fuel = new[] { "sprit", "benzin", "kraftstoff", "tank", "liter", "fuel", "combustible", "gasolina", "litros" }.Any(s.Contains);
            bool plan = new[] { "mitnehm", "tanken", "brauch", "rechne", "hochrechn", "soll ich", "wie viel", "wieviel", "how much", "take", "need", "carry",
                "cuánto", "cuanto", "llevar", "necesito", "calcula" }.Any(s.Contains);
            return fuel && plan && (minutes.IsMatch(s) || hours.IsMatch(s) || laps.IsMatch(s) || s.Contains("halbe stunde") || s.Contains("half an hour") || s.Contains("media hora"));
        }

        // RaceRoom Daytona 26.12.: „… wie viel Sprit für 15 Minuten?“ – „Du hast aber den Spritbedarf aus dem Practice.“ – „Du sollst nicht sauber
        // berechnen, du sollst circa berechnen.“ Die Nachfragen nannten die Renndauer nicht noch einmal; sie gilt für zwei Minuten weiter.
        private static readonly Regex again = new Regex(@"\b(?:sprit\w*|benzin|kraftstoff|liter\w*|verbrauch\w*|circa|ca|ungef(?:ä|ae)hr|grob|sch(?:ä|ae)tz\w*|(?:be|hoch)?rechn\w*|fuel|litres|roughly|estimate|about|combustible|litros|aproximad\w*|calcula\w*)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex wholeRace = new Regex(@"\b(?:f(?:ü|ue)rs|f(?:ü|ue)r das|for the|para la) (?:rennen|race|carrera)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly object askedGate = new object();
        private static double askedSeconds; private static int askedLaps; private static DateTime askedUtc = DateTime.MinValue;
        internal static readonly TimeSpan FollowUp = TimeSpan.FromMinutes(2);

        /// <summary>Antwort auf eine Spritfrage mit Renndistanz oder auf die Nachfrage dazu; null, wenn es keine ist oder jede Grundlage fehlt.</summary>
        internal static string Reply(string question, GameStateData gs, AiRaceMemory memory, Func<Newtonsoft.Json.Linq.JObject> lastStint, DateTime now)
        {
            string q = question ?? "";
            double seconds = -1; int lapCount = -1;
            if (AsksFuelForDistance(q)) Distance(q, out seconds, out lapCount);
            else if (wholeRace.IsMatch(q) && again.IsMatch(q)) WholeRace(gs, out seconds, out lapCount);
            else lock (askedGate) if (now >= askedUtc && now - askedUtc < FollowUp && again.IsMatch(q)) { seconds = askedSeconds; lapCount = askedLaps; }
            if (seconds <= 0 && lapCount <= 0) return null;
            lock (askedGate) { askedSeconds = seconds; askedLaps = lapCount; askedUtc = now; }
            return Answer(q, gs, memory, seconds, lapCount, lastStint);
        }

        internal static void Forget() { lock (askedGate) askedUtc = DateTime.MinValue; }

        private static void WholeRace(GameStateData gs, out double seconds, out int lapCount)
        {
            seconds = -1; lapCount = -1;
            var s = gs?.SessionData;
            if (s == null || s.SessionType != SessionType.Race || s.CompletedLaps > 0) return;
            if (s.SessionHasFixedTime) { if (s.SessionTotalRunTime >= 180 && s.SessionTotalRunTime < 48 * 3600) seconds = s.SessionTotalRunTime; }
            else if (s.SessionNumberOfLaps > 0 && s.SessionNumberOfLaps < 1000) lapCount = s.SessionNumberOfLaps;
        }

        private static double Number(string text) => double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture);

        /// <summary>Genannte Dauer in Sekunden oder genannte Runden; beides -1, wenn nichts erkannt.</summary>
        internal static void Distance(string q, out double seconds, out int lapCount)
        {
            string s = (q ?? "").ToLowerInvariant();
            seconds = -1; lapCount = -1;
            var h = hours.Match(s); var m = minutes.Match(s); var l = laps.Match(s);
            if (h.Success) seconds = Number(h.Groups[1].Value) * 3600;
            if (m.Success) seconds = Math.Max(0, seconds) + Number(m.Groups[1].Value) * 60;
            if (seconds < 0 && (s.Contains("halbe stunde") || s.Contains("half an hour") || s.Contains("media hora"))) seconds = 1800;
            if (seconds < 0 && l.Success) lapCount = int.Parse(l.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        /// <summary>Vom Fahrer genannter Verbrauch pro Runde (auch „zweieinhalb“), sonst -1.</summary>
        internal static float StatedPerLap(string q)
        {
            string s = (q ?? "").ToLowerInvariant();
            var m = litres.Match(s);
            if (m.Success) { double v = Number(m.Groups[1].Value); if (v > .2 && v < 30) return (float)v; }
            if (s.Contains("zweieinhalb") || s.Contains("two and a half") || s.Contains("dos y medio")) return 2.5f;
            if (s.Contains("dreieinhalb") || s.Contains("three and a half") || s.Contains("tres y medio")) return 3.5f;
            return -1;
        }

        /// <summary>Rundenzahl und Liter. Zeitrennen: angefangene Runden plus eine nach Ablauf; dazu eine Runde Reserve.</summary>
        internal static bool Compute(double seconds, int lapCount, float lapTime, float perLap, out int raceLaps, out double needed, out double withReserve)
        {
            raceLaps = -1; needed = withReserve = -1;
            if (!(perLap > .2f && perLap < 30)) return false;
            if (lapCount > 0) raceLaps = lapCount;
            else if (seconds > 0 && lapTime > 10 && lapTime < 3600) raceLaps = (int)Math.Ceiling(seconds / lapTime) + 1;
            else return false;
            needed = raceLaps * perLap;
            withReserve = Math.Ceiling(needed + perLap);
            return true;
        }

        internal static float LapTimeBasis(AiRaceMemory memory, GameStateData gs) => LapTimeBasis(memory, gs, out _);

        /// <summary>
        /// 0.43 (A2, Mastercode SelectLapBasis): Zuerst die laufende Session (gültige, volle Runden ohne Box; im Rennen ohne
        /// Startrunde, die im stehenden Start 5 bis 10 s langsamer ist). Gibt es dort noch keine, Robs beste gültige Runde von heute
        /// auf derselben Strecke mit derselben Fahrzeugklasse (Training, Quali), ausdrücklich als Schätzung.
        /// LMU Algarve 25.11. und iRacing Watkins Glen 28.11.: Zu Rennbeginn gab es keine Zeit, das Sprachmodell rechnete selbst
        /// (einmal mit 1:28,518 statt 2:08,518).
        /// </summary>
        internal static float LapTimeBasis(AiRaceMemory memory, GameStateData gs, out TimeBasis basis)
        {
            var s = gs?.SessionData;
            bool race = s != null && s.SessionType == SessionType.Race;
            double? current = null;
            var clean = memory?.GetLaps().Where(l => l.Valid && !l.InPitLap && !l.Neutralised && l.LapTime > 10 && l.LapTime < 3600 && !(race && l.LapNumber <= 1))
                .Select(l => l.LapTime).ToList();
            if (clean != null && clean.Count >= 1) current = clean.OrderBy(t => t).Take(3).Average();
            else if (s != null && s.PlayerLapTimeSessionBest > 10 && s.PlayerLapTimeSessionBest < 3600 && (!race || s.CompletedLaps >= 2))
                current = s.PlayerLapTimeSessionBest;
            float today = SessionLapObserver.TodayBest(gs);
            double? previous = today > 10 && today < 3600 ? today : (double?)null;
            basis = RrcaRules.SelectLapBasis(current, previous, out double seconds);
            return basis == TimeBasis.Unknown ? -1 : (float)seconds;
        }

        /// <summary>Herkunft der Rundenzeit für den Funksatz; leer, wenn sie aus der laufenden Session stammt.</summary>
        internal static string LapBasisText(TimeBasis basis) => basis == TimeBasis.PreviousSessionSameCombination
            ? RadioLanguage.T(" (deine Bestzeit von heute, geschätzt)", " (your best lap today, estimated)", " (tu mejor vuelta de hoy, estimado)")
            : "";

        /// <summary>
        /// 0.43 (A2, Mastercode FitsUsableTank): Passt die Menge mit Reserve in den Tank? Unbekannte Tankgröße ist ein eigener Zustand.
        /// RaceRoom Laguna Seca 27.11.: „durchfahren mit rund 90 Litern“, ohne dass jemand die Tankgröße prüfte.
        /// </summary>
        internal static string TankText(double withReserve, GameStateData gs)
        {
            float capacity = gs?.FuelData?.FuelCapacity ?? float.NaN;
            double? usable = capacity > 0 && capacity <= 10000 && !float.IsInfinity(capacity) ? capacity : (double?)null;
            bool? fits = RrcaRules.FitsUsableTank(withReserve, usable);
            string r = RadioLanguage.Num(withReserve, "0");
            if (fits == false)
            {
                string c = RadioLanguage.Num(usable.Value, "0");
                return RadioLanguage.T(" Das passt nicht in den Tank, da gehen " + c + " Liter rein. Du brauchst einen Stopp.",
                    " That won't fit in the tank, it only takes " + c + " litres. You'll need a stop.",
                    " Eso no cabe en el depósito, solo entran " + c + " litros. Necesitas una parada.");
            }
            if (fits == null)
                return RadioLanguage.T(" Die Tankgröße meldet das Spiel nicht, prüf im Setup, ob " + r + " Liter reingehen.",
                    " The game doesn't report the tank size, check in the setup that " + r + " litres fit.",
                    " El juego no informa del tamaño del depósito, comprueba en el reglaje que caben " + r + " litros.");
            return "";
        }

        /// <summary>Herkunft des Verbrauchs für den Funksatz: gemessen, hochgerechnet oder aus Training und Quali geschätzt.</summary>
        internal static string BasisText(FuelEstimate.Basis source)
        {
            switch (source)
            {
                case FuelEstimate.Basis.Measured: return RadioLanguage.T("gemessen", "measured", "medido");
                case FuelEstimate.Basis.Projected: return RadioLanguage.T("hochgerechnet, noch keine volle Runde", "projected, no full lap yet", "proyectado, aún sin vuelta completa");
                case FuelEstimate.Basis.PracticeProjection: return RadioLanguage.T("grob hochgerechnet aus dem Training", "roughly projected from practice", "proyectado a grandes rasgos de los libres");
                case FuelEstimate.Basis.LastStint: return RadioLanguage.T("von deinem letzten Mal hier", "from your last time here", "de tu última vez aquí");
                default: return RadioLanguage.T("geschätzt aus Training und Quali", "estimated from practice and qualifying", "estimado de entrenamientos y clasificación");
            }
        }

        internal static string Answer(string question, GameStateData gs, AiRaceMemory memory)
        {
            Distance(question, out double seconds, out int lapCount);
            return Answer(question, gs, memory, seconds, lapCount, null);
        }

        private static string Answer(string question, GameStateData gs, AiRaceMemory memory, double seconds, int lapCount, Func<Newtonsoft.Json.Linq.JObject> lastStint)
        {
            if (seconds <= 0 && lapCount <= 0) return null;
            float measured = FuelEstimate.Consumption(memory, gs, out bool provisional, out _, out var source);
            if (!(measured > 0) && FuelCarry.Projection(gs) > 0) { measured = FuelCarry.Projection(gs); provisional = true; source = FuelEstimate.Basis.PracticeProjection; }
            Newtonsoft.Json.Linq.JObject before = null;
            if (!(measured > 0) && (before = lastStint?.Invoke()) != null && (double?)before["gemessener_sprit_pro_runde_l"] is double used && used > 0)
            { measured = (float)used; provisional = true; source = FuelEstimate.Basis.LastStint; }
            float stated = StatedPerLap(question);
            bool useMeasured = measured > 0 && !provisional, useStated = !useMeasured && stated > 0;
            float perLap = useMeasured ? measured : useStated ? stated : measured;
            float lap = LapTimeBasis(memory, gs, out var lapBasis);
            string lapSource = LapBasisText(lapBasis);
            if (!(lap > 0) && seconds > 0 && (before = before ?? lastStint?.Invoke()) != null &&
                ((double?)before["sauberer_rundenschnitt_s"] ?? (double?)before["persoenliche_bestzeit_s"]) is double pace && pace > 10)
            { lap = (float)pace; lapSource = RadioLanguage.T(" (dein Schnitt vom letzten Mal hier)", " (your average from last time here)", " (tu media de la última vez aquí)"); }
            // LMU Sebring 23.11.: Zu Rennbeginn fehlte die Rundenzeit der neuen Sitzung, die schnelle Antwort sagte „Mir fehlt noch eine
            // Rundenzeit“, obwohl Training und Quali Verbrauch und Zeiten hatten. Ohne eigene Grundlage antwortet jetzt das Sprachmodell
            // mit dem Lagebild, das die Werte der vorherigen Sitzung enthält.
            if (!Compute(seconds, lapCount, lap, perLap, out int raceLaps, out double needed, out double reserve))
                return null;
            string pl = RadioLanguage.Num(perLap, "0.0"), n = RadioLanguage.Num(needed, "0"), r = RadioLanguage.Num(reserve, "0");
            // Review 24.11.: Eine Schätzung der Crew hieß bisher „dein Wert“, obwohl Rob keine Zahl genannt hatte (Prüfliste 9).
            string basis = useStated ? RadioLanguage.T("dein Wert", "your figure", "tu valor") : BasisText(source);
            if (lapCount > 0)
                return RadioLanguage.T(raceLaps + " Runden mit " + pl + " Litern (" + basis + ") sind " + n + " Liter. Mit einer Runde Reserve nimm " + r + " Liter mit.",
                    raceLaps + " laps at " + pl + " litres (" + basis + ") is " + n + " litres. With one lap in reserve, take " + r + " litres.",
                    raceLaps + " vueltas a " + pl + " litros (" + basis + ") son " + n + " litros. Con una vuelta de reserva, lleva " + r + " litros.") + TankText(reserve, gs);
            string lt = LocalAnswers.LapTime(lap) + lapSource, mins = RadioLanguage.Num(seconds / 60, "0");
            return RadioLanguage.T("Bei " + mins + " Minuten und " + lt + " pro Runde sind das " + raceLaps + " Runden, eine nach Ablauf schon eingerechnet. Mit " + pl + " Litern (" + basis + ") brauchst du " + n + " Liter, mit einer Runde Reserve " + r + " Liter.",
                mins + " minutes at " + lt + " a lap makes " + raceLaps + " laps, including one after the clock. At " + pl + " litres (" + basis + ") you need " + n + " litres, " + r + " with one lap in reserve.",
                "Con " + mins + " minutos y " + lt + " por vuelta son " + raceLaps + " vueltas, ya contando una tras el tiempo. Con " + pl + " litros (" + basis + ") necesitas " + n + " litros, " + r + " con una vuelta de reserva.") + TankText(reserve, gs);
        }
    }
}
