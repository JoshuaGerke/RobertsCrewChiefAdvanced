using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Short local wording for already confirmed facts. Selection never adds a cause,
    /// strategy, penalty or performance claim. The small per-topic memory survives a
    /// session reset so the same crew does not start every session with the same line.
    /// </summary>
    public sealed class RaceRadioLanguage
    {
        private readonly Random random;
        private readonly Dictionary<string, int> previous = new Dictionary<string, int>();

        public RaceRadioLanguage(int? seed = null)
        { random = seed.HasValue ? new Random(seed.Value) : new Random(); }

        private string Select(string topic, string[] phrases)
        {
            // Callers below use a fixed set of topics and immutable catalogues.
            // Keep a bound as a safeguard if another local topic is added later.
            int last;
            bool known = previous.TryGetValue(topic, out last);
            int next = random.Next(known && phrases.Length > 1 ? phrases.Length - 1 : phrases.Length);
            if (known && phrases.Length > 1 && next >= last) next++;
            if (!known && previous.Count >= 16) previous.Clear();
            previous[topic] = next;
            return phrases[next];
        }

        public string InvalidLap(bool repeated)
        {
            return Select(repeated ? "invalid-repeat" : "invalid-first", repeated
                ? CrewSpeechPolicy.RepeatedInvalidLapPhrases : CrewSpeechPolicy.FirstInvalidLapPhrases);
        }

        public string TrackLimit(bool repeated, bool lapInvalid)
        {
            string text = Select(repeated ? "limits-repeat" : "limits-first", repeated
                ? CrewSpeechPolicy.RepeatedTrackLimitPhrases : CrewSpeechPolicy.FirstTrackLimitPhrases);
            return lapInvalid ? text + CrewSpeechPolicy.LapInvalidSuffix : text;
        }

        public string Contact(bool heavy)
        { return heavy ? Select("contact-heavy", CrewSpeechPolicy.HeavyContactPhrases) : Select("contact", CrewSpeechPolicy.ContactPhrases); }

        public string WeatherRain(bool raining)
        { return Select(raining?"rain-start":"rain-stop",raining?CrewSpeechPolicy.RainStartPhrases:CrewSpeechPolicy.RainStopPhrases); }
        public string WeatherWetness(bool wetter)
        { return Select(wetter?"wetter":"drier",wetter?CrewSpeechPolicy.WetterPhrases:CrewSpeechPolicy.DrierPhrases); }

        public string DamageChanged() { return Select("damage-detected", CrewSpeechPolicy.DamageDetectedPhrases); }

        public string Stopped() { return Select("stopped", CrewSpeechPolicy.StoppedPhrases); }

        public string OffTrack(bool wet)
        { return Select("off-track", CrewSpeechPolicy.OffTrackPhrases) + (wet ? CrewSpeechPolicy.WetTrackHint : ""); }

        // Gleiche Klassen- und Gesamtposition: einfach "Platz", auch wenn die Fahrzeugzahlen abweichen (R3E zählt dort uneinheitlich)
        internal static bool SeparateClass(SessionData s) => s.ClassPosition > 0 &&
            (s.OverallPosition > 0 ? s.OverallPosition != s.ClassPosition :
             s.NumCarsInPlayerClass > 0 && s.NumCarsOverall > s.NumCarsInPlayerClass);

        // EN/ES nennen Positionen als "P7".
        internal static string Rank(SessionData s, int position) => RadioLanguage.IsGerman ?
            (SeparateClass(s) ? "Klassenplatz " : "Platz ") + position :
            "P" + position + (SeparateClass(s) ? RadioLanguage.T("", " in class", " en tu clase") : "");

        internal static string RaceRanks(SessionData s) => s.ClassPosition <= 0 ?
            (s.OverallPosition > 0 ? RadioLanguage.T("Gesamtplatz " + s.OverallPosition, "P" + s.OverallPosition + " overall", "P" + s.OverallPosition + " en la general") : null) :
            Rank(s, s.ClassPosition) + (SeparateClass(s) && s.OverallPosition > 0 ? RadioLanguage.T(", gesamt Platz " + s.OverallPosition, ", P" + s.OverallPosition + " overall", ", P" + s.OverallPosition + " en la general") : "");

        private static DateTime classTagUtc = DateTime.MinValue;
        /// <summary>So lange weiß Rob nach „In deiner Klasse: …“ noch, dass es um die Klasse geht.</summary>
        internal static readonly TimeSpan ClassTagPause = TimeSpan.FromMinutes(4);

        /// <summary>
        /// 0.54 (Daytona 21.12.): „In deiner Klasse:“ kam 13-mal in 16 Minuten, viermal doppelt in einer Ansage. Der Gegner wird ohnehin mit
        /// Namen genannt; der Vorspann bleibt höchstens einmal je Ansage und entfällt, wenn er gerade erst zu hören war. „Position 6 in
        /// deiner Klasse“ heißt bei jeder zweiten Ansage „Klassenplatz 6“ (gleicher Text, gleiche Wahl, damit ein Wiederholversuch passt).
        /// </summary>
        internal static string ThinClassTag(string text, DateTime now)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string tag = RadioLanguage.T("In deiner Klasse: ", "In your class: ", "En tu clase: ");
            bool keep = now < classTagUtc || now - classTagUtc >= ClassTagPause;
            int from = 0, at;
            while ((at = text.IndexOf(tag, from, StringComparison.Ordinal)) >= 0)
            {
                if (keep) { keep = false; from = at + tag.Length; continue; }
                string rest = text.Substring(at + tag.Length);
                text = text.Substring(0, at) + (rest.Length > 0 ? char.ToUpper(rest[0], RadioLanguage.Culture) + rest.Substring(1) : "");
                from = at;
            }
            if (RadioLanguage.IsGerman && text.Length % 2 == 0)
                text = System.Text.RegularExpressions.Regex.Replace(text, @"\b(Position|Platz) (\d+) in deiner Klasse\b", "Klassenplatz $2");
            return text;
        }

        /// <summary>Die Ansage ist zu hören: ab hier läuft die Pause für den Klassen-Vorspann.</summary>
        internal static void NoteClassTag(string text, DateTime now)
        {
            if ((text ?? "").IndexOf(RadioLanguage.T("In deiner Klasse: ", "In your class: ", "En tu clase: "), StringComparison.Ordinal) >= 0) classTagUtc = now;
        }

        internal static void ResetClassTag() { classTagUtc = DateTime.MinValue; }

        internal static string MeasuredGap(bool ahead, string name, string interval, bool separateClass, int variant = 0)
        {
            bool named = !string.IsNullOrWhiteSpace(name);
            if (named)
                return (separateClass ? RadioLanguage.T("In deiner Klasse: ", "In your class: ", "En tu clase: ") : "") + RadioPhraseCatalog.Current.Format(
                    ahead ? "gap-front-measured" : "gap-rear-measured", variant, interval, name);
            if (RadioLanguage.Current == RadioLanguage.English)
            {
                if (separateClass)
                {
                    if ((variant & 1) == 0)
                        return ahead ? "In your class, there's " + interval + " between you and " + (named ? name : "the car ahead") + "." :
                            "In your class, you have " + interval + " on " + (named ? name : "the car behind") + ".";
                    return "Class gap " + (ahead ? "ahead " : "behind ") + interval + (named ? " to " + name : "") + ".";
                }
                if ((variant & 1) == 1)
                    return "Gap " + (ahead ? "ahead " : "behind ") + interval + (named ? " to " + name : "") + ".";
                return (named ? name : ahead ? "The car ahead" : "The car behind") + " is " + interval + (ahead ? " ahead of you." : " behind you.");
            }
            if (RadioLanguage.Current == RadioLanguage.Spanish)
            {
                if (separateClass)
                {
                    if ((variant & 1) == 0)
                        return ahead ? "En tu clase hay " + interval + " entre tú y " + (named ? name : "el coche de delante") + "." :
                            "En tu clase tienes " + interval + " de ventaja sobre " + (named ? name : "el coche de detrás") + ".";
                    return "Distancia en clase " + (ahead ? "hacia delante " : "hacia atrás ") + interval + (named ? " con " + name : "") + ".";
                }
                if ((variant & 1) == 1)
                    return "Distancia " + (ahead ? "hacia delante " : "hacia atrás ") + interval + (named ? " con " + name : "") + ".";
                return (named ? name : ahead ? "El coche de delante" : "El coche de detrás") + " está a " + interval + (ahead ? " por delante de ti." : " por detrás de ti.");
            }
            if (separateClass)
            {
                if ((variant & 1) == 0)
                    return "In deiner Klasse " + (ahead ? "liegen " : "hast du ") + interval +
                        (ahead ? " zwischen dir und " : " Vorsprung auf ") +
                        (named ? name : ahead ? "dem Vordermann" : "den Hintermann") + ".";
                return "Klassenabstand " + (ahead ? "nach vorn " : "nach hinten ") + interval +
                    (named ? " zu " + name : "") + ".";
            }
            if ((variant & 1) == 1)
                return (ahead ? "Nach vorn " : "Nach hinten ") + interval + (named ? " zu " + name : "") + ".";
            string opponent = named ? name : ahead ? "Der Wagen vor dir" : "Der Wagen hinter dir";
            return opponent + " liegt " + interval + (ahead ? " vor dir." : " hinter dir.");
        }

        internal static string DisqualificationCall => RadioLanguage.T("Die Rennleitung meldet eine Disqualifikation.",
            "Race control has disqualified us.", "Dirección de carrera nos ha descalificado.");

        /// <summary>Kurze Zielansage, wenn die ausführliche abgeschnitten wurde.</summary>
        internal static string FinishShort(SessionData s)
        {
            if (s == null || s.IsDNF || s.IsDisqualified) return null;
            string ranks = RaceRanks(s);
            return ranks == null ? null : RadioLanguage.T("Im Ziel! ", "Chequered flag! ", "¡En meta! ") + ranks + ".";
        }

        /// <param name="ownBest">Beste eigene Runde nennen; false, wenn Bens Rennbilanz sie gleich nennt.</param>
        public string Finish(SessionData s, bool ownBest = true)
        {
            if (s == null || s.SessionPhase != SessionPhase.Finished) return null;
            // These flags take precedence over a numeric rank left over in the game state.
            if (s.IsDNF) return RadioLanguage.T("Die Session ist beendet. Du bist als ausgefallen geführt.", "The session is over. You're classified as a retirement.", "La sesión ha terminado. Figuras como abandono.");
            if (s.IsDisqualified) return DisqualificationCall;
            if (s.ClassPosition == 1 && !SeparateClass(s)) return (Select("victory", CrewSpeechPolicy.FinishPhrases) + " " + Debrief(s, ownBest)).TrimEnd();
            string ranks = RaceRanks(s);
            if (ranks == null) return RadioLanguage.T("Im Ziel. Die endgültige Platzierung ist noch nicht gemeldet.", "Chequered flag. Final position isn't confirmed yet.", "En meta. La posición final aún no está confirmada.");
            string text = RadioLanguage.T("Im Ziel! ", "Chequered flag! ", "¡En meta! ") + ranks + ".";
            if (s.ClassPosition == 1) return (text + RadioVariants.Pick("finish-class-win", RadioLanguage.T(" Klassensieg. Stark gefahren!", " Class win. Strong drive!", " Victoria de clase. ¡Gran carrera!"), RadioLanguage.T(" Klassensieg! Das war richtig gut.", " Class win! That was really good.", " ¡Victoria de clase! Eso ha estado muy bien."), RadioLanguage.T(" Sieg in der Klasse, großartig gefahren!", " Winning the class, brilliant drive!", " Ganamos la clase, ¡carrerón!"), RadioLanguage.T(" Klassensieg, Glückwunsch vom ganzen Team!", " Class win, congratulations from the whole team!", " Victoria de clase, ¡enhorabuena de todo el equipo!"),
                RadioLanguage.T(" Klassensieg! Ganz oben in deiner Klasse, Wahnsinn!", " Class win! Top of your class, incredible!", " ¡Victoria de clase! Lo más alto de tu clase, ¡increíble!"),
                RadioLanguage.T(" Jaaa, Klassensieg! Was für eine Fahrt!", " Yesss, class win! What a drive!", " ¡Síii, victoria de clase! ¡Qué carrera!"),
                RadioLanguage.T(" Klassensieg, Erster in deiner Klasse! Das ganze Team jubelt!", " Class win, first in your class! The whole team is cheering!", " ¡Victoria de clase, primero de tu clase! ¡Todo el equipo lo celebra!"),
                RadioLanguage.T(" Klassensieg! Gänsehaut hier am Funk!", " Class win! Goosebumps on the radio here!", " ¡Victoria de clase! ¡Piel de gallina en la radio!")) + " " + Debrief(s, ownBest)).TrimEnd();
            if (s.ClassPosition > 0 && s.SessionStartClassPosition > s.ClassPosition)
            {
                int gain = s.SessionStartClassPosition - s.ClassPosition;
                bool separate = SeparateClass(s);
                string pl = gain + (gain == 1 ? " Platz" : " Plätze"), pe = gain + (gain == 1 ? " place" : " places"), ps = gain + (gain == 1 ? " puesto" : " puestos");
                string inDe = separate ? " in deiner Klasse" : "", inEn = separate ? " in your class" : "", inEs = separate ? " en tu clase" : "";
                text += RadioVariants.Pick("finish-gained",
                    RadioLanguage.T(" " + pl + inDe + " gutgemacht.", " Gained " + pe + inEn + ".", " Has ganado " + ps + inEs + "."),
                    RadioLanguage.T(" Seit dem Start " + pl + inDe + " nach vorn.", " " + pe + " up" + inEn + " since the start.", " " + ps + " arriba" + inEs + " desde la salida."),
                    RadioLanguage.T(" " + pl + inDe + " gewonnen, starke Aufholjagd.", " " + pe + " gained" + inEn + ", strong comeback.", " " + ps + " ganados" + inEs + ", gran remontada."),
                    RadioLanguage.T(" Unterm Strich " + pl + inDe + " besser als am Start.", " Net " + pe + " better than the start" + inEn + ".", " En total " + ps + " mejor que en la salida" + inEs + "."),
                    RadioLanguage.T(" Was für eine Aufholjagd: " + pl + inDe + " nach vorn!", " What a charge: " + pe + " up" + inEn + "!", " ¡Qué remontada: " + ps + " arriba" + inEs + "!"),
                    RadioLanguage.T(" Von Startplatz " + s.SessionStartClassPosition + " nach vorn gefahren, " + pl + inDe + " gewonnen.", " From grid slot " + s.SessionStartClassPosition + " you climbed " + pe + inEn + ".", " Desde la posición " + s.SessionStartClassPosition + " de salida, " + ps + " ganados" + inEs + "."));
            }
            // Funkfeuer 30.11. (Rob): Steigerung der Freude – Platz 3 Podium, Platz 2 noch mehr, der Sieg (oben) ganz groß.
            // Die Freude kommt vor dem Fazit, danach folgt keine zweite Podiumszeile aus dem Katalog.
            bool podium = s.ClassPosition == 2 || s.ClassPosition == 3;
            if (podium) text += " " + (s.ClassPosition == 2 ? Select("finish-p2", SecondPlacePhrases) : Select("finish-p3", ThirdPlacePhrases));
            string debrief = Debrief(s, ownBest);
            if (debrief.Length > 0) text += " " + debrief;
            if (podium) return text;
            string group = s.ClassPosition > 0 && s.ClassPosition <= 3 ? "finish-podium" : "finish-other";
            var catalog = RadioPhraseCatalog.Current;
            var variants = Enumerable.Range(0, catalog.Count(group)).Select(i => catalog.Format(group, i))
                .Where(line => !line.StartsWith("Im Ziel", StringComparison.OrdinalIgnoreCase)).ToArray();
            return variants.Length == 0 ? text : text + " " + Select(group, variants);
        }

        private static readonly string[] ThirdPlaceDe = {
            "Podium! Platz drei, das Treppchen gehört dir!",
            "Jawohl, aufs Treppchen! Platz drei, stark gefahren!",
            "Top drei! Da hast du dir den Pokal verdient.",
            "Podestplatz! Ganz starke Leistung, Glückwunsch!",
            "Ja! Platz drei! Du stehst auf dem Podium!",
            "Das Podium ist unser! Klasse Rennen, Glückwunsch!",
            "Bronze! Richtig gut gemacht, freu dich drüber!",
            "Aufs Treppchen gefahren! Das ganze Team freut sich mit dir!"
        };
        private static readonly string[] ThirdPlaceEn = {
            "Podium! P3, that step is yours!",
            "Yes, onto the podium! P3, strong drive!",
            "Top three! You've earned that trophy.",
            "Podium finish! Really strong, congratulations!",
            "Yes! P3! You're on the podium!",
            "The podium is ours! Great race, congratulations!",
            "Bronze! Really well done, enjoy that!",
            "Onto the podium! The whole team's celebrating with you!"
        };
        private static readonly string[] ThirdPlaceEs = {
            "¡Podio! Tercero, ¡ese escalón es tuyo!",
            "¡Sí, al podio! Tercero, ¡gran carrera!",
            "¡Top tres! Te has ganado ese trofeo.",
            "¡Podio! Muy fuerte, ¡enhorabuena!",
            "¡Sí! ¡Tercero! ¡Estás en el podio!",
            "¡El podio es nuestro! Gran carrera, ¡enhorabuena!",
            "¡Bronce! Muy bien hecho, ¡disfrútalo!",
            "¡Al podio! ¡Todo el equipo lo celebra contigo!"
        };
        /// <summary>Platz 3 im Ziel: Freude über das Podium (Funkfeuer 30.11.).</summary>
        internal static string[] ThirdPlacePhrases => RadioLanguage.Pick(ThirdPlaceDe, ThirdPlaceEn, ThirdPlaceEs);
        // Platz 2: eine Stufe mehr Emotion als Platz 3, aber nie „Sieg“ oder „gewonnen“.
        private static readonly string[] SecondPlaceDe = {
            "Jaaa, Platz zwei! Was für ein Rennen, riesig!",
            "Zweiter! Ganz starke Fahrt, das ist ein Mega-Ergebnis!",
            "P2! Hammer! Du stehst ganz weit oben auf dem Podium!",
            "Platz zwei! Wahnsinn, so knapp an der Spitze!",
            "Ja, Zweiter! Die ganze Box jubelt hier!",
            "Was für eine Fahrt! Platz zwei, richtig, richtig stark!",
            "Silber! Riesenergebnis, Glückwunsch vom ganzen Team!",
            "Zweiter Platz! Das war Weltklasse heute!"
        };
        private static readonly string[] SecondPlaceEn = {
            "Yesss, P2! What a race, huge!",
            "Second! Massive drive, that's a mega result!",
            "P2! Awesome! You're right up there on the podium!",
            "Second place! Incredible, so close to the top!",
            "Yes, P2! The whole garage is cheering here!",
            "What a drive! P2, really, really strong!",
            "Silver! Huge result, congratulations from the whole team!",
            "Second place! That was world class today!"
        };
        private static readonly string[] SecondPlaceEs = {
            "¡Síii, segundo! ¡Qué carrera, enorme!",
            "¡Segundo! Carrerón, ¡qué resultado!",
            "¡P2! ¡Brutal! ¡Estás bien arriba en el podio!",
            "¡Segundo puesto! Increíble, ¡tan cerca de lo más alto!",
            "¡Sí, segundo! ¡Todo el box está celebrando!",
            "¡Qué carrera! Segundo, ¡muy, muy fuerte!",
            "¡Plata! Resultado enorme, ¡enhorabuena de todo el equipo!",
            "¡Segundo puesto! ¡Hoy ha sido de otro nivel!"
        };
        /// <summary>Platz 2 im Ziel: mehr Emotion als Platz 3 (Funkfeuer 30.11.).</summary>
        internal static string[] SecondPlacePhrases => RadioLanguage.Pick(SecondPlaceDe, SecondPlaceEn, SecondPlaceEs);

        /// <summary>Kurzes Rennfazit (Rob 16.11.2026): schnellste eigene Runde und Vorfallpunkte, nur aus bestätigten Werten.</summary>
        internal static string Debrief(SessionData s, bool ownBest = true)
        {
            var parts = new List<string>();
            float best = s.PlayerLapTimeSessionBest;
            if (ownBest && best > 10 && best < 3600)
                parts.Add(RadioLanguage.T("Schnellste Runde ", "Fastest lap ", "Vuelta rápida ") + LocalAnswers.LapTime(best) + ".");
            if (IncidentPointsWatch.Known(s))
                parts.Add(s.CurrentIncidentCount == 0
                    ? RadioVariants.Pick("debrief-clean", RadioLanguage.T("Ohne einen Vorfallpunkt, sauber gefahren.", "Not a single incident point, clean drive.", "Sin un solo punto de incidente, carrera limpia."), RadioLanguage.T("Null Vorfallpunkte, blitzsauber.", "Zero incident points, spotless.", "Cero puntos de incidente, impecable."), RadioLanguage.T("Kein einziger Vorfallpunkt, so muss das.", "Not one incident point, that's how it's done.", "Ni un punto de incidente, así se hace."), RadioLanguage.T("Sauber durchgefahren, keine Vorfallpunkte.", "Clean all the way, no incident points.", "Limpio de principio a fin, sin puntos de incidente."))
                    : RadioLanguage.T("Vorfallpunkte " + s.CurrentIncidentCount + " von " + s.MaxIncidentCount + ".",
                        "Incident points " + s.CurrentIncidentCount + " of " + s.MaxIncidentCount + ".",
                        "Puntos de incidente " + s.CurrentIncidentCount + " de " + s.MaxIncidentCount + "."));
            return string.Join(" ", parts);
        }

        /// <summary>Use only after a same-rival on-track pass has been confirmed.</summary>
        public static string Overtake(int confirmedPassCount, int position, string driverName, bool classRank = false, int firstVariant = 0)
        {
            if (confirmedPassCount <= 0 || position <= 0) return null;
            string name = new string((driverName ?? "Rob").Where(c => char.IsLetter(c) || c == ' ' || c == '-').Take(30).ToArray()).Trim();
            if (name.Length == 0) name = "Rob";
            var catalog = RadioPhraseCatalog.Current;
            string rank = position + (classRank ? RadioLanguage.T(" in deiner Klasse", " in your class", " en tu clase") : "");
            if (confirmedPassCount == 1) return catalog.Format("pass-first", firstVariant, rank, name);
            string repeat = catalog.Format("pass-repeat", confirmedPassCount - 2, rank);
            // Rob 16.11.: auch beim zweiten, dritten Überholen persönlich – im Wechsel mit und ohne Namen.
            return confirmedPassCount % 2 == 0 ? RadioPhraseCatalog.Address(repeat, name) : repeat;
        }

    }
}
