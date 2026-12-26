using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CrewChiefV4.GameState;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Menschlicher Zweikampf-Kommentar (Rob 23.11., LMU Sebring: „Gute Zweikämpfe wurden nicht menschlich kommentiert, nur
    /// Daten und Fakten. Die Crew soll das Rennen wirklich lesen und mit Emotionen immer unterschiedlich kommentieren.“).
    ///
    /// Die lokale Rennlogik erkennt weiter, WAS passiert ist (Überholt, überholt worden, Duell seit Runden, freigefahren,
    /// Sektorvergleich, Abstandstrend) und bildet daraus einen festen Satz mit allen Fakten. Für diese Meldungen formuliert das
    /// schnelle Sprachmodell den Satz neu: mit der Vorgeschichte des Duells aus der Rennchronik, der Rennphase, der Stimmung des
    /// Fahrers und einem wechselnden Ton, so wie ein Renningenieur am Kommandostand mitfiebert.
    ///
    /// Sicherheitsnetz: Der neue Satz darf keine Zahl und keinen Namen enthalten, die nicht im festen Satz stehen, muss den Gegner
    /// nennen, wenn der feste Satz ihn nennt, darf nicht nach Maschine klingen und keine der letzten Formulierungen wiederholen.
    /// Kommt die Antwort nicht rechtzeitig oder fällt sie durch, wird der feste Satz gesprochen. Die Meldung geht nie verloren.
    /// </summary>
    internal static class BattleVoice
    {
        /// <summary>Längste Wartezeit auf den neuen Satz; danach spricht die Crew den festen Satz.</summary>
        internal static readonly TimeSpan Deadline = TimeSpan.FromSeconds(2.5);
        /// <summary>
        /// 0.53 (Latenz 02.–07.12.): Das Umformulieren kostete bei Platzwechseln im Mittel 1,7 s (bis 2,4 s), weil das Modell erst
        /// nachdachte. Für den Moment selbst (Platz gewonnen/verloren, Druck von hinten) höchstens 1,5 s, ohne Nachdenken; sonst
        /// kommt der feste Satz aus 10–16 Fassungen.
        /// </summary>
        internal static readonly TimeSpan InstantDeadline = TimeSpan.FromSeconds(1.5);
        internal static TimeSpan DeadlineFor(string topic) =>
            topic == "position" || topic == "position-loss" || topic == "rear-pressure" || topic == "race-rear-pressure" ||
            (topic ?? "").StartsWith("judge-", StringComparison.Ordinal) ? InstantDeadline : Deadline;
        /// <summary>Ein kurzer Funksatz braucht kein Nachdenken des Modells.</summary>
        internal const string ReasoningEffort = "none";
        internal const int MaxWords = 26, MaxChars = 190, RecentLines = 10;
        /// <summary>0.55: Eine Platzansage dauerte im Mittel 7 s (18 Wörter) und wurde so leicht abgeschnitten. Hier reicht ein kurzer Funksatz.</summary>
        internal static int WordsFor(string topic) => ActiveRaceObserver.PlaceNews(topic) ? 13 : 22;
        private const int WordsOver = 4;
        internal const double RepeatSimilarity = .6;

        private static readonly object gate = new object();
        private static readonly List<string> recent = new List<string>();
        private static int toneCursor;

        /// <summary>Zweikämpfe, Manöver und das Duell mit dem direkten Gegner.</summary>
        internal static bool Covers(string topic)
        {
            if (string.IsNullOrEmpty(topic)) return false;
            if (topic == "story-followup") return false; // Miks kurze Reaktion bleibt bewusst knapp
            return topic.StartsWith("story-", StringComparison.Ordinal) ||
                topic == "position" || topic == "position-loss" || topic == "judge-overtake" || topic == "judge-retake" ||
                topic == "judge-overtake-rough" || topic == "judge-overtake-countered" ||
                topic == "battle-sector" || topic == "gap-trend" || topic == "rear-pressure" || topic == "race-rear-pressure" ||
                topic == "insight-battle-ahead" || topic == "rival-topspeed" || topic == "start-verdict" || ChaseWatch.Topic(topic);
        }

        internal static void Reset() { lock (gate) { recent.Clear(); toneCursor = 0; } }

        internal static void Remember(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (gate)
            {
                recent.Add(line);
                if (recent.Count > RecentLines) recent.RemoveAt(0);
            }
        }

        internal static List<string> Recent() { lock (gate) return recent.ToList(); }

        /// <summary>Worum es geht, in Worten für das Sprachmodell.</summary>
        internal static string Occasion(string topic, string text, bool lossKnown = false, bool inherited = false)
        {
            switch (topic)
            {
                case "position":
                    if (inherited && !lossKnown && !LooksLikeLoss(text))
                        return "Der Fahrer ist einen Platz nach vorn gerückt, ohne bestätigtes Überholmanöver (zum Beispiel ist der Gegner an die Box gefahren oder ausgefallen). Kein Lob für ein Manöver, sachlich einordnen.";
                    return lossKnown || LooksLikeLoss(text) ? "Der Fahrer hat gerade einen Platz verloren." : "Der Fahrer hat gerade einen Platz gewonnen.";
                case "position-loss": return "Der Fahrer hat mehrere Plätze verloren.";
                case "judge-overtake": return "Der Fahrer hat sauber überholt.";
                case "judge-retake": return "Der Fahrer hat sich den Platz zurückgeholt.";
                case "judge-overtake-rough": return "Der Fahrer hat überholt, aber es war hart an der Grenze.";
                case "judge-overtake-countered": return "Der Fahrer hat überholt, der Gegner hat sofort gekontert.";
                case "story-duel-front": return "Der Fahrer hängt seit mehreren Runden am Vordermann fest (Zweikampf nach vorn).";
                case "story-duel-rear": return "Der Fahrer verteidigt sich seit mehreren Runden gegen den Hintermann.";
                case "story-free": return "Der Fahrer hat sich nach einem Zweikampf vom Hintermann gelöst.";
                case "story-escaped": return "Der Vordermann ist dem Fahrer nach einem Zweikampf weggefahren.";
                case "story-kept-ahead": return "Der Fahrer hat den Vordermann eingeholt, wie vorher hochgerechnet.";
                case "story-kept-behind": return "Der Hintermann ist angekommen, wie vorher hochgerechnet.";
                case "battle-sector": return "Sektorvergleich mit dem direkten Gegner im Zweikampf.";
                case "gap-trend": return "Abstandstrend zum direkten Gegner über mehrere Runden.";
                case "rear-pressure":
                case "race-rear-pressure": return "Der Hintermann kommt in Angriffsreichweite.";
                case "insight-battle-ahead": return "Vor dem Fahrer kämpfen andere, daraus kann eine Chance werden.";
                case ChaseWatch.FrontTopic: return "Der Fahrer jagt den Vordermann; du hältst ihn über den Abstand auf dem Laufenden und treibst ihn an.";
                case ChaseWatch.RearTopic: return "Der Fahrer verteidigt gegen den Hintermann; du hältst ihm den Rücken frei und machst ihm Mut.";
                case "rival-topspeed": return "Topspeed-Vergleich mit dem direkten Gegner.";
                case "start-verdict": return "Fazit nach dem Start.";
                default: return "Rennszene um den Fahrer.";
            }
        }

        /// <summary>
        /// 0.43 A7 (AMS2 Jerez 30.11., 19:45:06): „Das war Purity. Klassenplatz 5. Kopf hoch …“ las die Textprüfung als Gewinn, der
        /// Ton wurde „trocken-anerkennend“ und Ben sagte „Sauber, Rob: Purity war's.“ Ob Rob einen Platz verloren hat, steht im Beleg
        /// der Erkennung und nicht im Wortlaut der Vorlage.
        /// </summary>
        /// <summary>
        /// 0.48 (LMU Paul Ricard 05.12.): Rob rückte vor, weil der Vordermann an die Box fuhr – Ben sprach „voller Respekt für das
        /// Manöver“. Ein Platz ohne bestätigtes Überholen (Ursache unbekannt oder Gegner an der Box) bekommt einen sachlichen Ton.
        /// </summary>
        internal static bool InheritedEvidence(string topic, string evidence)
        {
            if (topic != "position") return false;
            string e = evidence ?? "";
            return e.IndexOf("stable_rank_cause_unknown", StringComparison.Ordinal) >= 0 ||
                e.IndexOf("entered_pit_before_rank_gain", StringComparison.Ordinal) >= 0 ||
                e.IndexOf("stable_rank_with_track_limit_uncertainty", StringComparison.Ordinal) >= 0;
        }

        internal static bool LossEvidence(string topic, string evidence) =>
            topic == "position-loss" || topic == "position" && (evidence ?? "").IndexOf("position_loss", StringComparison.Ordinal) >= 0;

        private static bool LooksLikeLoss(string text)
        {
            string t = (text ?? "").ToLowerInvariant();
            return t.Contains("verlor") || t.Contains("vorbei an dir") || t.Contains("überholt dich") || t.Contains("hat dich") ||
                t.Contains(" lost") || t.Contains("passed you") || t.Contains("got by") || t.Contains("perdid") || t.Contains("te ha pasado") ||
                t.Contains("te adelant");
        }

        /// <summary>Wechselnder Ton passend zur Szene und zur Stimmung (Rob: „immer unterschiedlich, mit Emotionen“).</summary>
        internal static string Tone(string topic, string text, DriverMoodState mood, bool lossKnown = false, bool inherited = false)
        {
            string[] tones;
            bool loss = topic == "position" && (lossKnown || LooksLikeLoss(text)) || topic == "position-loss" || topic == "story-escaped";
            bool gain = topic == "position" && !loss || topic == "judge-overtake" || topic == "judge-retake" || topic == "story-kept-ahead";
            if (gain && inherited && topic == "position")
                tones = new[] { "sachlich zufrieden", "ruhig, den Platz mitnehmen", "nüchtern, Blick nach vorn", "konzentriert und knapp" };
            else if (gain)
                tones = new[] { "begeistert, hörbar mitgerissen", "stolz und anerkennend", "jubelnd, aber sofort wieder fokussiert",
                    "trocken-anerkennend mit einem Augenzwinkern", "erleichtert und euphorisch", "voller Respekt für das Manöver" };
            else if (loss)
                tones = new[] { "aufmunternd, ruhig", "kämpferisch, der Platz ist noch nicht verloren", "gelassen, mit Blick auf die nächste Chance",
                    "verständnisvoll und motivierend", "entschlossen, gemeinsam zurückholen" };
            else if (topic == "story-free" || topic == "story-followup")
                tones = new[] { "erleichtert", "anerkennend, durchatmen", "zufrieden und ruhig", "stolz auf die Verteidigung" };
            else if (topic == "story-duel-rear" || topic == "story-kept-behind" || topic == "rear-pressure" || topic == "race-rear-pressure" || topic == ChaseWatch.RearTopic)
                tones = new[] { "ruhig und bestärkend", "angespannt mitfiebernd, aber klar", "entschlossen, Rücken frei halten",
                    "vertrauensvoll: du machst das", "konzentriert und knapp" };
            else
                tones = new[] { "mitfiebernd, Spannung in der Stimme", "taktisch-listig, wie ein Komplize", "anspornend",
                    "geduldig und überlegt", "kämpferisch", "neugierig auf die nächste Runde" };
            if (mood == DriverMoodState.Frustration) tones = tones.Concat(new[] { "besonders aufbauend" }).ToArray();
            if (mood == DriverMoodState.Flow) tones = tones.Concat(new[] { "locker, der Fahrer ist im Fluss" }).ToArray();
            int i;
            lock (gate) i = toneCursor++;
            return tones[i % tones.Length];
        }

        internal static string Prompt(string driverName, TeamMember member, string topic = null) => AiPersonas.Localize(
            "Du bist " + TeamRouter.DisplayName(member) + " am Kommandostand und funkst Fahrer " + driverName + " mitten im Rennen. " +
            "Du liest das Rennen wie ein echter Renningenieur, der mitfiebert: Du kennst die Vorgeschichte des Duells, die Rennphase und die Stimmung des Fahrers. " +
            "Aufgabe: Formuliere die KERNAUSSAGE neu, als einen oder zwei kurze, gesprochene Funksätze mit echter Emotion im angegebenen TON. " +
            "Greife, wenn es passt, die Vorgeschichte auf (zum Beispiel wie lange das Duell schon geht, ob ihr euch schon getauscht habt, ob es eine Revanche ist). " +
            (ActiveRaceObserver.PlaceNews(topic) ? "Der Platz und der Gegner aus der Kernaussage müssen vorkommen, Beiwerk lässt du weg. " : "Behalte jeden Fakt der Kernaussage bei. ") +
            "Nenne den Gegner mit genau dem Namen aus der Kernaussage. " +
            "Keine neuen Zahlen, keine neuen Namen, keine erfundenen Details wie spät gebremst, Kurvennamen oder Reifenzustand. " +
            "Klinge wie ein Mensch, nicht wie ein Datenansager: keine Aufzählung, kein Bericht, kein Ich habe analysiert. " +
            "Wiederhole keine Formulierung aus ZULETZT_GESAGT und beginne anders als diese Sätze. " +
            "Sprich durchgehend Deutsch, in vollständigen kurzen Sätzen ohne fremdsprachigen Nachspann. " +
            "Antwort ausschließlich als JSON: {\"text\":\"höchstens " + WordsFor(topic) + " natürliche deutsche Wörter\"}.");

        /// <summary>Lage und Vorgeschichte für das Sprachmodell. Nur belegte Dinge, Namen nur, wenn erlaubt.</summary>
        internal static JObject Facts(string topic, string text, string tone, GameStateData gs, RaceSituation situation,
            IEnumerable<ChronicleEntry> chronicle, IList<string> rivalNames, IList<string> recentLines, bool lossKnown = false, bool inherited = false)
        {
            var o = new JObject
            {
                ["anlass"] = Occasion(topic, text, lossKnown, inherited),
                ["kernaussage"] = text,
                ["ton"] = tone,
                ["zuletzt_gesagt"] = new JArray(recentLines ?? new List<string>()),
            };
            if (gs != null)
            {
                var s = gs.SessionData;
                o["runde"] = s.CompletedLaps + 1;
                int left = LapWatch.LapsLeft(s);
                if (left > 0) o["runden_uebrig"] = left;
                o["rennabschnitt"] = left > 0 && left <= 3 ? "Schlussphase" : s.CompletedLaps < 3 ? "Anfangsphase" : "Rennmitte";
            }
            if (situation != null)
            {
                o["stimmung"] = DriverMood.Name(situation.Mood);
                o["lage"] = situation.Describe();
            }
            var history = new JArray();
            if (chronicle != null && rivalNames != null && rivalNames.Count > 0)
            {
                foreach (var e in chronicle.Where(e => e.Subject != null && rivalNames.Contains(e.Subject)).Reverse().Take(8).Reverse())
                    history.Add(new JObject { ["runde"] = e.Lap, ["art"] = e.Kind.ToString(), ["gegner"] = e.Subject,
                        ["wie"] = e.Detail ?? "" });
                int swaps = chronicle.Count(e => e.Subject != null && rivalNames.Contains(e.Subject) &&
                    (e.Kind == ChronicleKind.PositionGained || e.Kind == ChronicleKind.PositionLost) && e.Detail == ChronicleRecorder.OnTrack);
                o["platztausche_mit_gegner"] = swaps;
            }
            o["vorgeschichte_mit_gegner"] = history;
            return o;
        }

        /// <summary>Sprechbare Namen aus dem Feld, die im festen Satz vorkommen.</summary>
        internal static List<string> NamesIn(string text, IEnumerable<string> fieldNames)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(text) || fieldNames == null) return list;
            foreach (var n in fieldNames)
                if (!string.IsNullOrWhiteSpace(n) && text.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0 && !list.Contains(n)) list.Add(n);
            return list;
        }

        private static readonly Regex Number = new Regex(@"\d+(?:[.,]\d+)?", RegexOptions.Compiled);
        private static readonly Dictionary<string, string> NumberWords = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["zwei"] = "2", ["drei"] = "3", ["vier"] = "4", ["fünf"] = "5", ["sechs"] = "6", ["sieben"] = "7", ["acht"] = "8", ["neun"] = "9", ["zehn"] = "10",
            ["elf"] = "11", ["zwölf"] = "12", ["zehntel"] = "0,", ["hundertstel"] = "0,",
            ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5", ["six"] = "6", ["seven"] = "7", ["eight"] = "8", ["nine"] = "9", ["ten"] = "10",
            ["tenths"] = "0.", ["hundredths"] = "0.",
            ["dos"] = "2", ["tres"] = "3", ["cuatro"] = "4", ["cinco"] = "5", ["seis"] = "6", ["siete"] = "7", ["ocho"] = "8", ["nueve"] = "9", ["diez"] = "10",
            ["décimas"] = "0,", ["centésimas"] = "0,",
        };
        private static readonly string[] Machine =
        {
            "kann ich nicht", "als ki", "sprachmodell", "muss eingebaut", "keine daten", "ich habe analysiert", "laut daten", "json",
            "i can't", "i cannot", "as an ai", "language model", "no data", "no puedo", "como ia", "modelo de lenguaje", "sin datos",
        };

        /// <summary>
        /// Prüft den neuen Satz gegen den festen. Liefert den sprechbaren Satz oder null (dann bleibt der feste Satz).
        /// </summary>
        internal static string Validate(string candidate, string template, IList<string> allowedNames, IEnumerable<string> fieldNames,
            IList<string> recentLines, out string reason, bool lossKnown = false, string topic = null)
        {
            reason = null;
            string c = AiPersonas.CleanForRadio(candidate ?? "", MaxChars + 20, true)?.Trim().Trim('"', '\'', '„', '“') ?? "";
            if (c.Length < 8) { reason = "empty"; return null; }
            if (c.Length > MaxChars || c.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length > (topic == null ? MaxWords : WordsFor(topic) + WordsOver)) { reason = "too_long"; return null; }
            string lower = c.ToLowerInvariant();
            if (Machine.Any(m => lower.Contains(m))) { reason = "sounds_like_machine"; return null; }
            string templ = template ?? "";
            foreach (Match m in Number.Matches(c))
            {
                string v = m.Value, alt = v.Contains(",") ? v.Replace(',', '.') : v.Replace('.', ',');
                if (!HasNumber(templ, v) && !HasNumber(templ, alt)) { reason = "new_number:" + v; return null; }
            }
            foreach (var word in Regex.Split(lower, @"[^\p{L}]+"))
            {
                if (word.Length == 0 || !NumberWords.TryGetValue(word, out var digit)) continue;
                if (templ.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (digit.EndsWith(",") || digit.EndsWith(".")) { if (!Regex.IsMatch(templ, @"\d[.,]\d")) { reason = "new_number:" + word; return null; } continue; }
                if (!Regex.IsMatch(templ, @"(?<![\d.,])" + digit + @"(?![\d])")) { reason = "new_number:" + word; return null; }
            }
            if (ActiveRaceObserver.PlaceNews(topic) && !NamesPlaceOf(templ, c)) { reason = "place_missing"; return null; }
            string meaning = MeaningChange(lower, templ.ToLowerInvariant(), lossKnown);
            if (meaning != null) { reason = meaning; return null; }
            var allowed = allowedNames ?? new List<string>();
            foreach (var n in allowed)
                if (c.IndexOf(n, StringComparison.OrdinalIgnoreCase) < 0) { reason = "rival_name_missing"; return null; }
            if (fieldNames != null)
                foreach (var n in fieldNames)
                {
                    if (string.IsNullOrWhiteSpace(n) || allowed.Any(a => string.Equals(a, n, StringComparison.OrdinalIgnoreCase))) continue;
                    if (allowed.Any(a => a.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    if (Regex.IsMatch(c, @"(?<!\p{L})" + Regex.Escape(n) + @"(?!\p{L})", RegexOptions.IgnoreCase)) { reason = "other_name:" + n; return null; }
                }
            if (recentLines != null && recentLines.Any(r => Similarity(r, c) >= RepeatSimilarity)) { reason = "repeats_recent_line"; return null; }
            if (Similarity(templ, c) >= .9) { reason = "same_as_template"; return null; }
            return c;
        }

        private static readonly Regex PlaceNumber = new Regex(@"(?:platz|position|place|puesto|posición|\bp|\bauf|\bto)\s?(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// 0.55: „David Cocianga geht durch, Rob. Runde 1 ist ausgeglichen“ nannte den neuen Platz nicht, galt aber als gehört (4 von 231).
        /// </summary>
        internal static bool NamesPlaceOf(string template, string candidate)
        {
            var places = PlaceNumber.Matches(template ?? "");
            if (places.Count == 0) return true;
            string place = places[places.Count - 1].Groups[1].Value, c = (candidate ?? "").ToLowerInvariant();
            if (HasNumber(c, place)) return true;
            var words = Regex.Split(c, @"[^\p{L}]+");
            return words.Any(w => NumberWords.TryGetValue(w, out var digit) && digit == place) ||
                place == "1" && Regex.IsMatch(c, @"(?<!\p{L})(eins|erster|führst|spitze|vorne|one|first|lead|leading|uno|primero|lideras)(?!\p{L})");
        }

        // Prüfbericht Alpha 0.38 (Fälle 11 und 12) und Hockenheim 25.11.: Die Zahlenprüfung ließ „Keller fällt zurück“ für
        // „Keller holt auf“ durch, einen erfundenen Reifenschaden für bloßen Zeitverlust und „Jawohl, Patrick SWAYZEE!“ beim
        // eigenen Platzverlust. Richtung, Ursache und Stimmung gehören zur Kernaussage und dürfen sich nicht drehen.
        private static readonly string[] Closing =
        {
            "holt auf", "holt dich", "holt sich", "schließt auf", "schliesst auf", "kommt näher", "kommt ran", "rückt näher", "rückt an", "ist dran", "wird enger",
            "näher", "aufgeholt", "läuft auf", "closing", "catching", "gaining", "reeling", "coming back", "se acerca", "recorta", "te alcanza", "acercando",
        };
        private static readonly string[] Opening =
        {
            "fällt zurück", "fällt ab", "zurückgefallen", "lässt abreißen", "reißt ab", "baust aus", "bauen den vorsprung aus", "bauen aus", "vorsprung wächst",
            "zieht davon", "setzt sich ab", "wird größer", "dropping back", "falling back", "pulling away", "gap is growing", "extending", "se aleja", "se escapa", "pierde terreno",
        };
        private static readonly string[] Causes =
        {
            "reifenschaden", "plattfuß", "schaden", "beschädigt", "defekt", "dreher", "gedreht", "abflug", "ausritt", "verbremst", "fehler", "problem mit", "technik",
            "puncture", "damage", "damaged", "spun", "spin", "mistake", "off track", "pinchazo", "daño", "dañado", "trompo", "error", "avería",
        };
        private static readonly string[] Cheers =
        {
            "jawohl", "jaaa", "super", "stark", "klasse", "genial", "wahnsinn", "großartig", "bravo", "sauber gemacht", "geschafft", "yes!", "great", "brilliant",
            "fantastic", "awesome", "get in", "¡sí", "genial", "fantástico", "estupendo", "bravo",
        };
        /// <summary>Vorlage meldet, dass Rob einen Platz verloren hat (nicht „du bist vorbei“).</summary>
        private static readonly Regex OwnLoss = new Regex(
            @"zurückgefallen|plätze? verloren|verloren an|gleich wieder verloren|platz weg|überholt dich|geht durch|zieht vorbei|vorbei ist|(?<!b)ist (wieder )?vorbei|" +
            @"ist durch|konter von|hat direkt gekontert|konter bekommen|kam zurück|places? lost|lost (the place|straight back)|passed you|got past|is through|is back ahead|" +
            @"puesto perdido|te ha pasado|te adelanta|vuelve a ir delante|perdido otra vez",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        /// <summary>Lob als Satzeinstieg („Sauber, …“, „Stark!“, „Gut gemacht“, „Nice“).</summary>
        private static readonly Regex PraiseLead = new Regex(
            @"^\W*(sauber|stark|schön|klasse|top|gut gemacht|sehr gut|perfekt|nice|good job|well done|clean|lovely|great|bien hecho|perfecto|muy bien|limpio)(?!\p{L})",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex Negated = new Regex(@"(?:kein|keine|keinen|ohne|no|sin|nicht)\s+(?:\p{L}+\s+)?$", RegexOptions.Compiled);

        private static bool AnyOf(string text, string[] words) => words.Any(w => text.Contains(w));

        /// <summary>Hat der neue Satz die Bedeutung der Vorlage gedreht? Liefert den Grund oder null.</summary>
        internal static string MeaningChange(string candidate, string template, bool lossKnown = false)
        {
            string c = candidate ?? "", t = template ?? "";
            bool tClosing = AnyOf(t, Closing), tOpening = AnyOf(t, Opening);
            if (AnyOf(c, Opening) && !tOpening && tClosing) return "direction_flipped";
            if (AnyOf(c, Closing) && !tClosing && tOpening) return "direction_flipped";
            // Granja Viana 25.12.: Aus „0,9 Vorteil in Sektor 2 gegenüber Vega“ wurde „Vega liegt in Sektor 2 neun Zehntel hinter dir“.
            if (t.Contains("sektor") || t.Contains("sector"))
                foreach (var place in new[] { "hinter dir", "vor dir", "behind you", "ahead of you", "detrás de ti", "delante de ti" })
                    if (c.Contains(place) && !t.Contains(place)) return "sector_time_as_gap";
            foreach (var cause in Causes)
            {
                if (t.Contains(cause)) continue;
                foreach (Match m in Regex.Matches(c, Regex.Escape(cause)))
                    if (!Negated.IsMatch(c.Substring(0, m.Index))) return "invented_cause:" + cause;
            }
            bool loss = lossKnown || OwnLoss.IsMatch(t);
            if (loss && !AnyOf(t, Cheers))
                foreach (var cheer in Cheers)
                    if (Regex.IsMatch(c, @"(?<!\p{L})" + Regex.Escape(cheer) + @"(?!\p{L})")) return "cheer_on_loss:" + cheer.Trim('!', '¡');
            // Granja Viana 25.12.: „Caio Teixeira zieht vorbei – Platz 8 ist nicht verloren.“ zum Verlust von Platz 7.
            if (loss && c.Contains("nicht verloren") && !t.Contains("nicht verloren")) return "denies_loss";
            if (loss)
            {
                // „Sauber, Rob: Purity war's.“ Ein Lob am Satzanfang klingt nach Gewinn, auch wenn „sauber“ sonst ein Ratschlag ist.
                var lead = PraiseLead.Match(c);
                if (lead.Success && !t.TrimStart().StartsWith(lead.Groups[1].Value, StringComparison.Ordinal)) return "praise_on_loss:" + lead.Groups[1].Value;
            }
            if ((c.Contains("bist schneller") || c.Contains("you're quicker") || c.Contains("you're faster") || c.Contains("eres más rápido")) &&
                !(t.Contains("schneller") || t.Contains("quicker") || t.Contains("faster") || t.Contains("más rápido") || tClosing))
                return "unproven_claim";
            return null;
        }

        /// <summary>
        /// Die Zahl steht als ganze Zahl in der Vorlage. Review 24.11.: Als Teilzeichenfolge bestand „2 Sekunden“ gegen „12 Sekunden“
        /// und „8“ gegen „1,8“.
        /// </summary>
        internal static bool HasNumber(string template, string number) =>
            !string.IsNullOrEmpty(number) && Regex.IsMatch(template ?? "", @"(?<![\d.,])" + Regex.Escape(number) + @"(?![\d]|[.,]\d)");

        internal static double Similarity(string a, string b)
        {
            var x = Words(a); var y = Words(b);
            if (x.Count == 0 || y.Count == 0) return 0;
            return (double)x.Intersect(y).Count() / x.Union(y).Count();
        }

        private static HashSet<string> Words(string s) =>
            new HashSet<string>(Regex.Split((s ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 2));

        internal static string ParseText(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return null;
            try { return (string)JObject.Parse(content)["text"]; }
            catch (Exception)
            {
                int a = content.IndexOf('{'), b = content.LastIndexOf('}');
                if (a >= 0 && b > a) { try { return (string)JObject.Parse(content.Substring(a, b - a + 1))["text"]; } catch (Exception) { } }
                return null;
            }
        }

        /// <summary>
        /// Holt den menschlichen Satz. <paramref name="ask"/> schickt die Nachrichten an das schnelle Sprachmodell und liefert den
        /// Antworttext. Ergebnis null: fester Satz bleibt (Grund in <paramref name="reason"/>).
        /// </summary>
        internal static async Task<Tuple<string, string>> ColorAsync(Func<JArray, CancellationToken, Task<string>> ask, string systemPrompt,
            JObject facts, string template, IList<string> allowedNames, IEnumerable<string> fieldNames, TimeSpan deadline, bool lossKnown = false, string topic = null)
        {
            var messages = new JArray
            {
                new JObject { ["role"] = "system", ["content"] = systemPrompt },
                new JObject { ["role"] = "user", ["content"] = facts.ToString(Newtonsoft.Json.Formatting.None) },
            };
            string content;
            try
            {
                using (var cts = new CancellationTokenSource(deadline))
                {
                    var work = ask(messages, cts.Token);
                    var done = await Task.WhenAny(work, Task.Delay(deadline)).ConfigureAwait(false);
                    if (done != work) { cts.Cancel(); return Tuple.Create<string, string>(null, "deadline"); }
                    content = await work.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { return Tuple.Create<string, string>(null, "deadline"); }
            catch (Exception e) { return Tuple.Create<string, string>(null, "model_error:" + e.GetType().Name); }
            string text = Validate(ParseText(content), template, allowedNames, fieldNames, Recent(), out string why, lossKnown, topic);
            return Tuple.Create(text, why);
        }
    }
}
