using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// 0.56 (RaceRoom Daytona 26.12.): Rob verlor den Podestplatz 130 m vor dem Ziel um sieben Tausendstel und hörte „Platz 4. 5 Plätze gewonnen,
    /// starke Aufholjagd“. Wechselt der Platz in den letzten Sekunden vor der eigenen Ziellinie, gehört genau das zuerst in die Zielansage.
    /// </summary>
    internal sealed class PhotoFinish
    {
        internal static readonly TimeSpan Window = TimeSpan.FromSeconds(12);
        private int session = int.MinValue, place, before;
        private DateTime changedUtc = DateTime.MinValue;

        internal void Observe(SessionData s, DateTime now)
        {
            if (s == null || s.SessionType != SessionType.Race) { session = int.MinValue; return; }
            if (s.SessionId != session) { session = s.SessionId; place = before = 0; changedUtc = DateTime.MinValue; }
            if (s.SessionPhase != SessionPhase.Green && s.SessionPhase != SessionPhase.Checkered && s.SessionPhase != SessionPhase.Finished || s.ClassPosition <= 0) return;
            if (s.ClassPosition == place) return;
            // Hin und her auf der letzten Geraden: Es zählt der Platz, von dem aus Rob in das Finish ging.
            if (now - changedUtc > Window) before = place;
            place = s.ClassPosition; changedUtc = now;
        }

        /// <summary>Der Satz zum Platzwechsel im Zieleinlauf, null ohne.</summary>
        internal string Line(SessionData s, DateTime now, int variant)
        {
            if (s == null || before <= 0 || place != s.ClassPosition || before == place || now - changedUtc > Window) return null;
            bool lost = place > before;
            float gap = lost ? s.TimeDeltaFront : s.TimeDeltaBehind;
            string by = gap >= .1f && gap < 2 ? RadioLanguage.T("um ", "by ", "por ") + GermanRadioText.Interval(gap) :
                gap > 0 && gap < .1f ? RadioLanguage.T("um einen Wimpernschlag", "by a whisker", "por un suspiro") : null;
            string rank = RaceRadioLanguage.Rank(s, before), end = by == null ? "" : " " + by;
            if (!lost)
                return AiRadioSchedule.Of(variant,
                    RadioLanguage.T("Auf den letzten Metern noch geholt" + end + "! Unglaublich!", "Grabbed it in the final metres" + end + "! Unbelievable!", "¡Lo has cogido en los últimos metros" + end + "! ¡Increíble!"),
                    RadioLanguage.T("Den hast du dir auf der Zielgeraden geschnappt" + end + ". Was für ein Finish!", "You snatched that on the run to the line" + end + ". What a finish!", "Se lo quitaste en la recta de meta" + end + ". ¡Qué final!"),
                    RadioLanguage.T("Im letzten Moment vorbei" + end + "! Ganz stark!", "Past him at the very last moment" + end + "! Superb!", "¡Lo pasaste en el último momento" + end + "! ¡Enorme!"),
                    RadioLanguage.T("Das war knapp" + end + ", aber der Platz gehört dir. Riesig!", "That was close" + end + ", but the place is yours. Huge!", "Por muy poco" + end + ", pero el puesto es tuyo. ¡Enorme!"));
            if (before <= 3 && place == 4)
                return AiRadioSchedule.Of(variant,
                    RadioLanguage.T("Ach, wie bitter! Das Podest" + end + " auf den letzten Metern verloren. Du hast alles gegeben.", "Oh, that hurts! The podium gone in the final metres" + end + ". You gave it everything.", "¡Qué rabia! El podio se fue en los últimos metros" + end + ". Lo diste todo."),
                    RadioLanguage.T("So kurz vor der Linie, das tut weh. Das Podest" + end + " verpasst, aber was für ein Kampf!", "So close to the line, that hurts. Missed the podium" + end + ", but what a fight!", "Tan cerca de la línea, duele. Sin podio" + end + ", ¡pero qué lucha!"),
                    RadioLanguage.T("Das Podest geht" + end + " weg, direkt vor dem Ziel. Kopf hoch, das war großer Kampf.", "The podium slips away" + end + ", right before the flag. Head up, that was a great fight.", "El podio se escapa" + end + " justo antes de meta. Ánimo, fue una gran lucha."),
                    RadioLanguage.T("Mensch, auf der Zielgeraden" + end + " noch vorbei. Das Podest hattest du verdient.", "Ah, passed on the run to the line" + end + ". You deserved that podium.", "Vaya, te pasó en la recta de meta" + end + ". Merecías ese podio."));
            return AiRadioSchedule.Of(variant,
                RadioLanguage.T(rank + end + " auf den letzten Metern verloren. Ärgerlich, aber stark gekämpft.", "Lost " + rank + " in the final metres" + end + ". Annoying, but well fought.", "Perdiste " + rank + " en los últimos metros" + end + ". Fastidia, pero bien luchado."),
                RadioLanguage.T("Direkt vor der Linie noch einer vorbei" + end + ". Das war knapp.", "One got past right before the line" + end + ". That was close.", "Uno te pasó justo antes de la línea" + end + ". Por poco."),
                RadioLanguage.T("Schade, " + rank + " ging erst auf der Zielgeraden weg" + end + ".", "Shame, " + rank + " only went on the run to the line" + end + ".", "Lástima, " + rank + " se fue en la recta de meta" + end + "."),
                RadioLanguage.T("Auf der Linie noch abgefangen" + end + ". Abhaken, gut gekämpft.", "Caught on the line" + end + ". Move on, well fought.", "Te cazaron en la línea" + end + ". A otra cosa, bien luchado."));
        }

        /// <summary>Setzt den Satz direkt hinter „Im Ziel! Platz 4.“.</summary>
        internal static string Into(string finish, SessionData s, string line)
        {
            if (line == null || string.IsNullOrEmpty(finish)) return finish;
            string head = RaceRadioLanguage.FinishShort(s);
            return head != null && finish.StartsWith(head, StringComparison.Ordinal) ? head + " " + line + finish.Substring(head.Length) : finish + " " + line;
        }
    }
}
