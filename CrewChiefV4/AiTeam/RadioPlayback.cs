using System;
using System.Globalization;
using CrewChiefV4.AiTeam.Hazards;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Wie eine KI-Ansage wirklich ausgegeben wurde: Zustand, gespielte und volle Länge in Sekunden.</summary>
    public struct PlaybackOutcome
    {
        public AudioState State;
        public double PlayedSeconds, LengthSeconds;
        /// <summary>Beendet oder mindestens 70 % gespielt: Rob hat die Ansage gehört.</summary>
        public bool Heard => RadioPlayback.Heard(State, PlayedSeconds, LengthSeconds);
    }

    /// <summary>
    /// 0.43 (A3, Imola 30.11.): „Rob, letzte Runde! Alles geben, aber sauber.“ wartete 24,6 s hinter Mik und Bens Speedtrap
    /// und wurde dann nach 0,08 s von einem Fehlalarm abgeschnitten. Danach galt sie als gesagt: zwei weitere Sätze mit
    /// „letzte Runde“ fielen weg, und Ben glaubte später, er hätte sie nie angesagt. Hier stehen die Regeln, wann eine
    /// Ansage als gehört gilt, welche Ansagen geschützt sind und wie eine abgeschnittene einmal kurz wiederkommt.
    /// </summary>
    internal static class RadioPlayback
    {
        /// <summary>Ab diesem Anteil gilt eine abgebrochene Ansage als gehört.</summary>
        internal const double HeardShare = .7;
        /// <summary>So lange nach der Erkennung darf eine abgeschnittene Ansage noch einmal kommen.</summary>
        internal static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(20);

        internal static bool Heard(AudioState state, double playedSeconds, double lengthSeconds) =>
            state == AudioState.Ended ||
            state == AudioState.Interrupted && lengthSeconds > 0 && playedSeconds >= HeardShare * lengthSeconds;

        /// <summary>Rennstart und Rennende (Restrunden, letzte Runde, Zielankunft): nur eine bestätigte Gefahr darf sie abschneiden.</summary>
        internal static bool Protected(string topic) => topic == "race-end" || topic == "race-start" || topic == "race-finish";

        /// <summary>
        /// Auswertung aller Rennen (25.12.): Von 306 abgeschnittenen Ansagen kamen 282 nie wieder. Ausfall und Box im Feld (Prüfliste 11) und die
        /// eigene Rundenzeit kommen einmal unverändert wieder; der Satz ist schon gesprochen und kostet nichts. Den eigenen Platz holt der Platzwächter nach.
        /// </summary>
        internal static bool SaysItAgain(string topic) => NativeFieldEvents.SaraNews(topic) || topic == "own-lap";

        /// <summary>Wurde die geschützte Ansage abgeschnitten, bevor Rob sie hören konnte, kommt sie einmal kurz wieder (20 s lang).</summary>
        internal static bool ShouldRepeat(string topic, PlaybackOutcome outcome, bool alreadyRepeated, DateTime detectedUtc, DateTime now) =>
            (Protected(topic) || SaysItAgain(topic)) && outcome.State == AudioState.Interrupted && !outcome.Heard && !alreadyRepeated &&
            now >= detectedUtc && now - detectedUtc <= Window(topic);

        /// <summary>
        /// 0.47 (RaceRoom Silverstone 04.12.): Saras „links“ schnitt „Rob, grün“ nach 0,28 s ab; „Grün, los geht's!“ kam 4 s nach dem
        /// Start. Ein Startruf kommt nur innerhalb von <see cref="RaceSituationWatch.StartCallLife"/> nach Grün wieder, später nie.
        /// </summary>
        internal static TimeSpan Window(string topic) => topic == "race-start" ? RaceSituationWatch.StartCallLife : RepeatWindow;

        /// <summary>Kurzform zum Wiederholen. Null, wenn es keine gibt.</summary>
        internal static string ShortForm(string topic, int lapsRemaining)
        {
            if (topic == "race-end" && lapsRemaining == 1) return RadioLanguage.T("Letzte Runde!", "Last lap!", "¡Última vuelta!");
            if (topic == "race-end" && lapsRemaining > 1)
            {
                string n = lapsRemaining.ToString(CultureInfo.InvariantCulture);
                return RadioLanguage.T("Noch " + n + " Runden!", n + " laps to go!", "¡Quedan " + n + " vueltas!");
            }
            if (topic == "race-start") return RadioLanguage.T("Grün, los!", "Green, go!", "¡Verde, vamos!");
            return null;
        }

        /// <summary>Die Wiederholung einer abgeschnittenen Ansage, oder null.</summary>
        internal static ObservedRaceCall Repeat(ObservedRaceCall call, PlaybackOutcome outcome, DateTime now)
        {
            if (call == null || !ShouldRepeat(call.Topic, outcome, call.RepeatOfInterrupted, call.DetectedUtc, now)) return null;
            string text = SaysItAgain(call.Topic) ? call.Text : ShortForm(call.Topic, call.LapsRemaining);
            if (text == null) return null;
            return new ObservedRaceCall
            {
                Topic = call.Topic, Text = text, Member = call.Member, Priority = SaysItAgain(call.Topic) ? call.Priority : Math.Max(call.Priority, LastLapPriority),
                AllowLapFinish = call.AllowLapFinish, AdditionalValidity = call.AdditionalValidity,
                Position = -1, SessionId = call.SessionId, SessionType = call.SessionType, LapsRemaining = call.LapsRemaining,
                DetectedUtc = call.DetectedUtc, ExpiresUtc = call.DetectedUtc + Window(call.Topic), RepeatOfInterrupted = true,
                Evidence = "repeat_after_interruption;played_s=" + outcome.PlayedSeconds.ToString("0.00", CultureInfo.InvariantCulture) + ";" + call.Evidence
            };
        }

        /// <summary>Stufe der letzten Runde: vor Routine und Einordnungen, aber ohne Ben oder Mik ins Wort zu fallen.</summary>
        internal const int LastLapPriority = 6;

        /// <summary>Nennt dieser Satz die letzte Runde?</summary>
        internal static bool MentionsLastLap(string text)
        {
            // „Vorletzte Runde“ und „penúltima vuelta“ enthalten den Wortlaut, meinen aber nicht die letzte.
            return System.Text.RegularExpressions.Regex.IsMatch(text ?? "", @"\b(letzte runde|(?<!second to )last lap|[uú]ltima vuelta)\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }

        /// <summary>„vor 65 s (Ausgabe unterbrochen nach 0,1 s): Ben: Rob, letzte Runde!“ für den Funkverlauf des Sprachmodells.</summary>
        internal static string HistoryLine(RaceEventRecord e, DateTime now)
        {
            string age = "vor " + (int)(now - e.TimeUtc).TotalSeconds + " s";
            string state = null;
            if (e.Playback == AudioState.Interrupted)
                state = RrcaRules.PlaybackFact(AudioState.Interrupted) + " nach " +
                    e.PlayedSeconds.ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + " s";
            else if (e.Playback == AudioState.Discarded) state = RrcaRules.PlaybackFact(AudioState.Discarded);
            return age + (state == null ? "" : " (" + state + ")") + ": " + e.Text;
        }

        /// <summary>Länge eines WAV-Clips in Sekunden (0, wenn der Kopf fehlt).</summary>
        internal static double WavSeconds(byte[] wav)
        {
            if (wav == null || wav.Length < 44 || wav[0] != 'R' || wav[1] != 'I' || wav[8] != 'W') return 0;
            int byteRate = BitConverter.ToInt32(wav, 28);
            if (byteRate <= 0) return 0;
            for (int i = 12; i + 8 <= wav.Length;)
            {
                int size = BitConverter.ToInt32(wav, i + 4);
                if (wav[i] == 'd' && wav[i + 1] == 'a' && wav[i + 2] == 't' && wav[i + 3] == 'a')
                    return Math.Min(size < 0 ? int.MaxValue : size, wav.Length - i - 8) / (double)byteRate;
                if (size < 0 || size > wav.Length - i - 8) break;
                i += 8 + size + (size & 1);
            }
            return (wav.Length - 44) / (double)byteRate;
        }
    }
}
