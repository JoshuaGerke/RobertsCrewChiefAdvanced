using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Restzeit im Zeitrennen (LMU Sebring 23.11., Rob: „Keine Ansagen mehr über die Rennzeit“). Die englischen Zeitansagen von
    /// Crew Chief (noch 15, 10, 5, 2 Minuten) werden durch die Crew ersetzt und gefiltert; der Ersatz war ein Routinebericht und
    /// fiel mit „Ruhig“ weg. Die Marken sind jetzt ein eigenes Rennereignis: Ben sagt sie kurz an, auch wenn die Routine ruht.
    /// Eine Marke wird nur angesagt, wenn sie mindestens ein Viertel der Renndauer vor dem Ende liegt (kein „noch 15 Minuten“
    /// in einem 15-Minuten-Rennen) und das Rennen läuft.
    /// </summary>
    internal sealed class TimeLeftWatch
    {
        internal static readonly int[] Marks = { 15, 10, 5, 2 };
        private int session = int.MinValue, nextMark;
        private ObservedRaceCall call;
        private int variant;

        internal void Reset() { session = int.MinValue; nextMark = 0; call = null; }

        /// <summary>Gemeinsame Sperre für Restzeit-Erwähnungen (Marke, Routinebericht, Status).</summary>
        internal const int MentionSpacingSeconds = 170;
        private static DateTime lastMentionUtc = DateTime.MinValue;
        internal static bool MentionAllowed(DateTime now) => lastMentionUtc == DateTime.MinValue || now < lastMentionUtc || (now - lastMentionUtc).TotalSeconds >= MentionSpacingSeconds;
        internal static void NoteMention(DateTime now) { lastMentionUtc = now; }
        private static readonly System.Text.RegularExpressions.Regex ClockWords = new System.Text.RegularExpressions.Regex(
            @"\b(\d+|zwei|two|dos)\s+(Minuten?|minutes?|minutos?)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        /// <summary>Beim Abspielen jeder Crew-Ansage: nennt sie Restminuten, beginnt die Sperre neu (Zusammenstellen allein zählt nicht).</summary>
        internal static void NoteSpoken(string text, DateTime now) { if (!string.IsNullOrEmpty(text) && ClockWords.IsMatch(text)) NoteMention(now); }
        internal static void ResetMentions() { lastMentionUtc = DateTime.MinValue; }
        internal static readonly TimeSpan MarkAfterMention = TimeSpan.FromSeconds(60);
        internal static bool SaidMomentsAgo(string evidence, DateTime now) =>
            evidence != null && !evidence.EndsWith("_2_minutes", StringComparison.Ordinal) && lastMentionUtc != DateTime.MinValue &&
            now >= lastMentionUtc && now - lastMentionUtc < MarkAfterMention;

        internal void Observe(GameStateData gs, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (call != null && (call.DeliveryStartedUtc != DateTime.MinValue || now > call.ExpiresUtc || call.DeliveryFailed)) call = null;
            if (s.SessionType != SessionType.Race || !s.SessionHasFixedTime || s.SessionPhase != SessionPhase.Green) return;
            float left = s.SessionTimeRemaining, total = s.SessionTotalRunTime;
            if (left <= 0 || total <= 0) return;
            while (nextMark < Marks.Length && left < Marks[nextMark] * 60 - 20) nextMark++; // verpasste Marken nicht nachholen
            if (nextMark >= Marks.Length) return;
            int mark = Marks[nextMark];
            if (left > mark * 60) return;
            nextMark++;
            if (mark * 60 > total * .75f) { LiveDiagnostics.Decision("time-left", "skipped", "mark_too_close_to_race_start", mark + " min"); return; }
            string text = Text(mark, s.ClassPosition, variant++);
            int position = s.ClassPosition;
            call = new ObservedRaceCall
            {
                Topic = "time-left", Text = text, Evidence = "session_time_remaining_crossed_" + mark + "_minutes", Member = TeamMember.Ben,
                Priority = 4, Position = position, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now,
                ExpiresUtc = now.AddSeconds(40),
                AdditionalValidity = live => live.SessionData.SessionTimeRemaining > (mark - 1) * 60 && live.SessionData.ClassPosition == position
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool enabled)
        {
            if (call == null || busy || !enabled) return null;
            // 0.53.7 (RaceRoom Red Bull Ring 20.12.): „10 Minuten bleiben dir noch“ im Routinebericht und 24 s später die Marke „Restzeit
            // 10 Minuten“. Hat die Crew die Restzeit eben erst genannt, entfällt die Marke; die Zwei-Minuten-Marke bleibt.
            if (SaidMomentsAgo(call.Evidence, now))
            {
                LiveDiagnostics.Decision(call.Topic, "suppressed", "time_left_said_moments_ago", call.Text, call.EventId);
                call = null;
                return null;
            }
            if (!call.IsValid(gs, now))
            {
                if (now > call.ExpiresUtc) { LiveDiagnostics.Decision(call.Topic, "suppressed", "expired", call.Text, call.EventId); call = null; }
                return null;
            }
            return call.TryReserve(now) ? call : null;
        }

        /// <summary>Restzeit mit Platz, fünf Formulierungen je Marke (DE/EN/ES).</summary>
        internal static string Text(int minutes, int position, int variant)
        {
            string m = minutes.ToString(RadioLanguage.Culture), p = position.ToString(RadioLanguage.Culture);
            if (minutes <= 2)
                return AiRadioSchedule.Of(variant,
                    RadioLanguage.T("Noch zwei Minuten. Platz " + p + ", jetzt alles sauber nach Hause.", "Two minutes left. P" + p + ", bring it home clean.", "Quedan dos minutos. P" + p + ", llévalo a casa limpio."),
                    RadioLanguage.T("Zwei Minuten auf der Uhr. Volle Konzentration, Platz " + p + ".", "Two minutes on the clock. Full focus, P" + p + ".", "Dos minutos en el reloj. Concentración total, P" + p + "."),
                    RadioLanguage.T("Letzte zwei Minuten. Du bist Platz " + p + ", keine Fehler jetzt.", "Final two minutes. You're P" + p + ", no mistakes now.", "Últimos dos minutos. Vas P" + p + ", nada de errores ahora."),
                    RadioLanguage.T("Noch zwei Minuten, Platz " + p + ". Gib alles, was sauber geht.", "Two minutes to go, P" + p + ". Give it everything that's clean.", "Dos minutos, P" + p + ". Dalo todo, pero limpio."),
                    RadioLanguage.T("Zwei Minuten. Platz " + p + " halten, dann ist es geschafft.", "Two minutes. Hold P" + p + " and it's done.", "Dos minutos. Mantén la P" + p + " y está hecho."),
                    RadioLanguage.T("Zwei Minuten bleiben. Platz " + p + ", das bringen wir heim.", "Two minutes remain. P" + p + ", let's bring it home.", "Quedan dos minutos. P" + p + ", lo llevamos a casa."),
                    RadioLanguage.T("Schlussphase, zwei Minuten. Platz " + p + ", ruhig bleiben.", "Closing stages, two minutes. P" + p + ", stay calm.", "Recta final, dos minutos. P" + p + ", con calma."),
                    RadioLanguage.T("Zwei Minuten noch, Platz " + p + ". Jetzt jede Kurve sauber.", "Two minutes to go, P" + p + ". Every corner clean now.", "Dos minutos, P" + p + ". Cada curva limpia ahora."));
            return AiRadioSchedule.Of(variant,
                RadioLanguage.T("Noch " + m + " Minuten. Du liegst auf Platz " + p + ".", m + " minutes left. You're P" + p + ".", "Quedan " + m + " minutos. Vas P" + p + "."),
                RadioLanguage.T(m + " Minuten auf der Uhr, Platz " + p + ".", m + " minutes on the clock, P" + p + ".", m + " minutos en el reloj, P" + p + "."),
                RadioLanguage.T("Zur Info: noch " + m + " Minuten. Platz " + p + ", weiter so.", "For info: " + m + " minutes to go. P" + p + ", keep it up.", "Para que lo sepas: quedan " + m + " minutos. P" + p + ", sigue así."),
                RadioLanguage.T("Noch " + m + " Minuten Rennzeit. Platz " + p + ", Rhythmus halten.", m + " minutes of racing left. P" + p + ", hold the rhythm.", "Quedan " + m + " minutos de carrera. P" + p + ", mantén el ritmo."),
                RadioLanguage.T(m + " Minuten noch. Du bist Platz " + p + ", das passt.", m + " minutes to go. You're P" + p + ", that's good.", "Faltan " + m + " minutos. Vas P" + p + ", va bien."),
                RadioLanguage.T("Restzeit " + m + " Minuten, du bist Platz " + p + ".", "Time left " + m + " minutes, you're P" + p + ".", "Tiempo restante " + m + " minutos, vas P" + p + "."),
                RadioLanguage.T("Platz " + p + ", noch " + m + " Minuten zu fahren.", "P" + p + ", " + m + " minutes still to run.", "P" + p + ", quedan " + m + " minutos por rodar."),
                RadioLanguage.T("Uhr-Check: " + m + " Minuten, Platz " + p + ". Schön dranbleiben.", "Clock check: " + m + " minutes, P" + p + ". Stay on it.", "Control de reloj: " + m + " minutos, P" + p + ". Sigue así."));
        }
    }
}
