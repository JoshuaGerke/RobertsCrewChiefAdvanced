using System;
using System.Text.RegularExpressions;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// RRCA 0.53 (Prüfliste 7 „keine Fehler bei Abständen“): Eine Ansage mit einem gemessenen Abstand darf nicht mit alten Zahlen
    /// gesprochen werden. LMU Paul Ricard 05.12.: „Nach hinten bleiben ungefähr 1,3 Sekunden … auf Hana Nanami fehlen dir
    /// 0,5 Sekunden“ kam 53 s nach der Messung (die wartende Meldung bekommt die Funkzeit der anderen gutgeschrieben).
    /// AMS2 02.12.: „Da vorne wartet die Führung: 0,1 Sekunden“ kam nach 44 s. Der eingestellte Abstandsbericht wird mit frischen
    /// Werten neu gebaut, andere Abstands-Ansagen mit alten Zahlen entfallen.
    /// </summary>
    internal static class FreshFacts
    {
        /// <summary>Ab diesem Alter wird der Abstandsbericht neu berechnet.</summary>
        internal static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(8);
        /// <summary>
        /// 0.53.2 (iRacing Donington 11.12.): Der Reifen- und Technikbericht wurde vor einem Einschlag (16 g, Meatball) gebildet und
        /// 61 s später als „Auto ist in Ordnung: kein nennenswerter Schaden“ gesprochen. Wartende Routineberichte werden ab diesem Alter
        /// mit frischen Werten neu gebildet.
        /// </summary>
        internal static readonly TimeSpan RoutineRefreshAfter = TimeSpan.FromSeconds(15);
        /// <summary>Ab diesem Alter entfällt eine sonstige Ansage mit einem Abstand in Sekunden.</summary>
        internal static readonly TimeSpan GapMaxAge = TimeSpan.FromSeconds(12);

        private static readonly Regex GapSeconds = new Regex(@"\d+([,.]\d+)?\s*(Sekunden?|Zehntel|seconds?|tenths?|segundos?|décimas?)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool HasGap(string text) => !string.IsNullOrEmpty(text) && GapSeconds.IsMatch(text);

        /// <summary>Ansagen, deren Kern ein gerade gemessener Abstand zu Vorder- oder Hintermann ist.</summary>
        internal static bool LiveGapTopic(string topic) =>
            topic == "ahead" || topic == "behind" || topic == "insight-target" || topic == "insight-battle-ahead" ||
            topic == "rear-pressure" || topic == "race-rear-pressure" || topic == "gap-trend" || topic == "focus-brief" ||
            topic == "story-duel-front" || topic == "story-duel-rear" || topic == "native-gap-front" || topic == "native-gap-behind" ||
            ChaseWatch.Topic(topic);

        /// <summary>Eingestellter Abstandsbericht nach vorn/hinten: neu berechnen statt alte Zahlen sagen.</summary>
        internal static bool RefreshableGapReport(ObservedRaceCall call) =>
            call != null && RaceMind.RoutineReport(call) && !call.RaceStatus && (call.Topic == "ahead" || call.Topic == "behind");

        /// <summary>Routineberichte, die <see cref="AiRadioSchedule.Compose(string, RaceDataContext, int)"/> jederzeit frisch bilden kann.</summary>
        internal static bool RefreshableRoutine(ObservedRaceCall call) =>
            call != null && RaceMind.RoutineReport(call) && !call.RaceStatus &&
            (call.Topic == "tyres" || call.Topic == "vehicle" || call.Topic == "fuel" || call.Topic == "weather" ||
             call.Topic == "pace" || call.Topic == "progress" || call.Topic == "stint");

        /// <summary>Wie alt sind die Zahlen dieser Ansage, wenn sie jetzt gesprochen würde?</summary>
        internal static TimeSpan Age(ObservedRaceCall call, DateTime now) =>
            call == null || call.DetectedUtc == default(DateTime) || now < call.DetectedUtc ? TimeSpan.Zero : now - call.DetectedUtc;

        /// <summary>Der Abstandsbericht wartet zu lange: vor dem Sprechen mit frischen Werten (und denselben Formulierungen) neu bauen.</summary>
        internal static bool NeedsRefresh(ObservedRaceCall call, DateTime now) =>
            call != null && !call.CanRefresh && call.SessionType == CrewChiefV4.GameState.SessionType.Race &&
            (RefreshableGapReport(call) && Age(call, now) > RefreshAfter || RefreshableRoutine(call) && Age(call, now) > RoutineRefreshAfter);

        /// <summary>Grund für die Diagnose beim Auffrischen.</summary>
        internal static string RefreshReason(ObservedRaceCall call) =>
            RefreshableGapReport(call) ? "gap_report_older_than_8s" : "routine_older_than_15s";

        /// <summary>Macht den Abstandsbericht auffrischbar; das Auffrischen selbst (mit mitgesagten Berichten) übernimmt die Meldung.</summary>
        internal static void MakeRefreshable(ObservedRaceCall call)
        {
            string topic = call.Topic; int variant = call.StatusVariant;
            call.RefreshText = context => AiRadioSchedule.Compose(topic, context, variant);
        }

        /// <summary>
        /// Urteil vor dem Sprechen: null = so sprechen, sonst Grund zum Verwerfen. Betroffen sind nur Abstands-Ansagen, die sich
        /// nicht selbst auffrischen können und älter als <see cref="GapMaxAge"/> sind; Rundenzeiten, Stoppzeiten und Sektoren nicht.
        /// </summary>
        internal static string Verdict(ObservedRaceCall call, string text, DateTime now)
        {
            if (call == null || call.CanRefresh || call.SessionType != CrewChiefV4.GameState.SessionType.Race ||
                !LiveGapTopic(call.Topic) || !HasGap(text)) return null;
            return Age(call, now) > GapMaxAge ? "gap_facts_too_old" : null;
        }
    }
}
