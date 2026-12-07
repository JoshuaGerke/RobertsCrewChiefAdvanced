using System;
using System.Threading;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Funkstille, solange der Fahrer spricht (Rob 16.11.2026: „sobald ich den Funkknopf drücke, müssen alle Ansagen pausieren,
    /// in Warteschlange danach kommen“). Während die Funktaste gedrückt ist und kurz danach startet keine Ansage – weder
    /// Crew Chief noch KI-Team. Die Warteschlange bleibt erhalten und läuft danach weiter; veraltete Meldungen fallen über ihre
    /// normale Gültigkeitsprüfung heraus. Einzige Ausnahme sind Saras Seitenwarnungen (Auto neben dir), weil sie die Sicherheit
    /// betreffen und nach dem Loslassen bereits veraltet wären.
    /// </summary>
    internal static class DriverRadioGate
    {
        /// <summary>Kurze Ruhe nach dem Loslassen, damit die Antwort auf die Frage nicht von einer Routinemeldung überholt wird.</summary>
        internal static readonly TimeSpan AfterRelease = TimeSpan.FromSeconds(1.5);
        /// <summary>Schutz gegen eine hängende Taste: länger als so lange gilt die Funkstille nicht.</summary>
        /// <summary>Monza 21.11.: Nach 30 s Funkspruch sprach Ben in Robs Satz hinein – die Grenze war zu knapp. Sie folgt jetzt der
        /// längsten Aufnahme plus Reserve.</summary>
        internal static readonly TimeSpan MaxHold = TimeSpan.FromSeconds(AiMicRecorder.MaxSeconds + 5);

        private static long pressedTicks, releasedTicks;
        private static int talking;
        /// <summary>
        /// RaceRoom Hockenheim 23.11.: 17 fertig gesprochene Meldungen verfielen in der Warteschlange, gehäuft genau dann, wenn Rob
        /// funkte oder auf eine Antwort wartete – darunter „Zeit ist um, jetzt kommt die letzte Runde!“ (21:47:30) und Saras Warnung
        /// vor Miky Favia. Die Zeit, in der Rob spricht oder die Crew ihm antwortet, zählt nicht gegen die Lebensdauer einer
        /// Meldung: Sie wird gutgeschrieben, höchstens <see cref="MaxCredit"/>.
        /// </summary>
        /// <remarks>LMU Algarve 24.11.: Auch die Zeit, in der die Crew oder Crew Chief spricht, wird gutgeschrieben (Bens Zwischenstand
        /// dauerte 25 s, dahinter verfielen sechs Meldungen auf einmal). Deshalb 45 s statt 25 s.</remarks>
        internal static readonly TimeSpan MaxCredit = TimeSpan.FromSeconds(45);
        private static long heldTicksDone, answerTicksDone, answerSinceTicks;
        private static int answers;
        private static readonly object answerGate = new object();

        internal static void Pressed(DateTime nowUtc)
        {
            Interlocked.Exchange(ref pressedTicks, nowUtc.Ticks);
            Interlocked.Exchange(ref talking, 1);
        }

        internal static void Released(DateTime nowUtc)
        {
            long pressed = Interlocked.Read(ref pressedTicks);
            if (Interlocked.Exchange(ref talking, 0) == 1 && pressed > 0 && nowUtc.Ticks > pressed)
                Interlocked.Add(ref heldTicksDone, Math.Min(nowUtc.Ticks - pressed, MaxHold.Ticks) + AfterRelease.Ticks);
            Interlocked.Exchange(ref releasedTicks, nowUtc.Ticks);
        }

        internal static void Reset()
        {
            Interlocked.Exchange(ref talking, 0);
            Interlocked.Exchange(ref pressedTicks, 0);
            Interlocked.Exchange(ref releasedTicks, 0);
            Interlocked.Exchange(ref heldTicksDone, 0);
            lock (answerGate) { answers = 0; answerTicksDone = 0; answerSinceTicks = 0; }
            AnswerOnAir();
        }

        /// <summary>Eine Antwort an Rob wird vorbereitet (Frage erkannt bis Antwort eingereiht).</summary>
        internal static void AnswerStarted(DateTime nowUtc)
        {
            lock (answerGate) { if (answers++ == 0) answerSinceTicks = nowUtc.Ticks; }
        }

        internal static void AnswerEnded(DateTime nowUtc)
        {
            lock (answerGate)
            {
                if (answers == 0) return;
                if (--answers == 0 && answerSinceTicks > 0 && nowUtc.Ticks > answerSinceTicks) answerTicksDone += nowUtc.Ticks - answerSinceTicks;
            }
        }

        /// <summary>Eine Ansage läuft (Crew, Spotter oder Crew Chief); zählt wie eine offene Antwort, ohne doppelt zu zählen.</summary>
        internal static void OnAirStarted(DateTime nowUtc) => AnswerStarted(nowUtc);
        internal static void OnAirEnded(DateTime nowUtc) => AnswerEnded(nowUtc);

        /// <summary>Gesamte Zeit (Ticks), in der Rob gefunkt hat, auf eine Antwort wartete oder eine Ansage lief; steigt nur.</summary>
        internal static long BusyTicks(DateTime nowUtc)
        {
            long total = Interlocked.Read(ref heldTicksDone);
            long pressed = Interlocked.Read(ref pressedTicks);
            if (Volatile.Read(ref talking) == 1 && pressed > 0 && nowUtc.Ticks > pressed) total += Math.Min(nowUtc.Ticks - pressed, MaxHold.Ticks);
            lock (answerGate)
            {
                total += answerTicksDone;
                if (answers > 0 && answerSinceTicks > 0 && nowUtc.Ticks > answerSinceTicks) total += nowUtc.Ticks - answerSinceTicks;
            }
            return total;
        }

        /// <summary>Gutschrift für eine Meldung, die bei <paramref name="busyAtStart"/> eingereiht wurde.</summary>
        /// <summary>
        /// Nur für Simulationen mit eigener Uhr (ganze Rennen in einer Sekunde): Die Gutschrift misst echte Funkzeit an der echten Uhr.
        /// Läuft daneben noch eine Ansage oder Antwort aus einem anderen Ablauf, verlängert sie Meldungen der Simulation zufällig
        /// (CI 30.11. und 01.12.: „ahead Lücke bei 3742.5 s“ mal bei AC EVO, mal bei iRacing). Abgeschaltet gibt es keine Gutschrift.
        /// </summary>
        internal static volatile bool CreditDisabled;

        internal static TimeSpan Credit(long busyAtStart, DateTime nowUtc)
        {
            if (CreditDisabled) return TimeSpan.Zero;
            long d = BusyTicks(nowUtc) - busyAtStart;
            return d <= 0 ? TimeSpan.Zero : d >= MaxCredit.Ticks ? MaxCredit : TimeSpan.FromTicks(d);
        }

        /// <summary>True, solange die Funktaste gedrückt ist (höchstens <see cref="MaxHold"/>) und bis <see cref="AfterRelease"/> danach.</summary>
        internal static bool Holding(DateTime nowUtc)
        {
            long pressed = Interlocked.Read(ref pressedTicks), released = Interlocked.Read(ref releasedTicks);
            if (Volatile.Read(ref talking) == 1)
                return pressed > 0 && nowUtc.Ticks - pressed < MaxHold.Ticks;
            return released > 0 && nowUtc.Ticks >= released && nowUtc.Ticks - released < AfterRelease.Ticks;
        }

        /// <summary>
        /// Arbeitsmappe 0.51, A5 (iRacing Suzuka 07.12.): „Kann ich mich absetzen?“ um 21:30:29,5 erfasst, die Antwort war nach 3,3 s
        /// fertig – 1,2 s nach der Frage begann aber die Routineansage zu Hembrow und Sordini (fast derselbe Inhalt), die Antwort
        /// wartete 9,8 s dahinter. Vom Loslassen der Funktaste bis die Antwort auf Sendung geht, starten keine Routineansagen der Crew;
        /// höchstens <see cref="MaxQuestionWait"/>, nach erledigter Frage noch <see cref="AnswerGrace"/> für den Start der Antwort.
        /// </summary>
        internal static readonly TimeSpan MaxQuestionWait = TimeSpan.FromSeconds(20), AnswerGrace = TimeSpan.FromSeconds(6);
        private static long questionOpenedTicks, questionCloseByTicks;

        internal static void QuestionOpened(DateTime nowUtc)
        {
            Interlocked.Exchange(ref questionCloseByTicks, 0);
            Interlocked.Exchange(ref questionOpenedTicks, nowUtc.Ticks);
        }

        /// <summary>Die Frage ist verarbeitet (Antwort eingereiht oder keine Antwort nötig).</summary>
        internal static void QuestionHandled(DateTime nowUtc)
        {
            if (Interlocked.Read(ref questionOpenedTicks) > 0)
                Interlocked.CompareExchange(ref questionCloseByTicks, nowUtc.Ticks + AnswerGrace.Ticks, 0);
        }

        /// <summary>Die Antwort an Rob geht auf Sendung: Routineansagen dürfen danach wieder.</summary>
        internal static void AnswerOnAir()
        {
            Interlocked.Exchange(ref questionOpenedTicks, 0);
            Interlocked.Exchange(ref questionCloseByTicks, 0);
        }

        /// <summary>Wartet eine Frage von Rob auf ihre Antwort?</summary>
        internal static bool QuestionPending(DateTime nowUtc)
        {
            long opened = Interlocked.Read(ref questionOpenedTicks), closeBy = Interlocked.Read(ref questionCloseByTicks);
            return opened > 0 && nowUtc.Ticks >= opened && nowUtc.Ticks - opened < MaxQuestionWait.Ticks && (closeBy == 0 || nowUtc.Ticks < closeBy);
        }

        /// <summary>Darf diese Meldung jetzt starten? Seitenwarnungen des Spotters immer, alles andere nicht während der Funkstille.</summary>
        internal static bool MayStart(bool spotter, DateTime nowUtc) => spotter || !Holding(nowUtc);

        /// <summary>
        /// Wartet vor dem Abspielen, solange Funkstille gilt. Fängt den Fall ab, dass eine Ansage schon ausgewählt, aber noch
        /// nicht gestartet ist, wenn der Fahrer drückt (Quali 20.11.: Mik sprach 0,4 s nach dem Drücken los und redete über Rob).
        /// Gibt die gewartete Zeit in Millisekunden zurück.
        /// </summary>
        internal static int WaitForSilence(bool exempt, Func<DateTime> utcNow, Action<int> sleep, int stepMs = 50)
        {
            if (exempt || utcNow == null || sleep == null) return 0;
            int waited = 0, limit = (int)(MaxHold + AfterRelease).TotalMilliseconds;
            while (waited < limit && Holding(utcNow()))
            {
                sleep(stepMs);
                waited += stepMs;
            }
            return waited;
        }
    }
}
