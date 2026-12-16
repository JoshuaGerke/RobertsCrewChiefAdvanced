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
                    RadioLanguage.Format("time_left_watch.two_minutes_left_p_bring_it", p),
                    RadioLanguage.Format("time_left_watch.two_minutes_on_the_clock_full", p),
                    RadioLanguage.Format("time_left_watch.final_two_minutes_you_re_p", p),
                    RadioLanguage.Format("time_left_watch.two_minutes_to_go_p_give", p),
                    RadioLanguage.Format("time_left_watch.two_minutes_hold_p_and_it", p),
                    RadioLanguage.Format("time_left_watch.two_minutes_remain_p_let_s", p),
                    RadioLanguage.Format("time_left_watch.closing_stages_two_minutes_p_stay", p),
                    RadioLanguage.Format("time_left_watch.two_minutes_to_go_p_every", p));
            return AiRadioSchedule.Of(variant,
                RadioLanguage.Format("time_left_watch.minutes_left_you_re_p", m, p),
                RadioLanguage.Format("time_left_watch.minutes_on_the_clock_p", m, p),
                RadioLanguage.Format("time_left_watch.for_info_minutes_to_go_p", m, p),
                RadioLanguage.Format("time_left_watch.minutes_of_racing_left_p_hold", m, p),
                RadioLanguage.Format("time_left_watch.minutes_to_go_you_re_p", m, p),
                RadioLanguage.Format("time_left_watch.time_left_minutes_you_re_p", m, p),
                RadioLanguage.Format("time_left_watch.p_minutes_still_to_run", p, m),
                RadioLanguage.Format("time_left_watch.clock_check_minutes_p_stay_on", m, p));
        }
    }
}
