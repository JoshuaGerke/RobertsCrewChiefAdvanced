using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Rennziel für die Ansagen nach vorn (0.50, Suzuka 06.12.): In der Schlussrunde kam bei 16 von 17 Vorfallpunkten
    /// „Luis Lopez Teran ist dein nächstes Ziel, 2,2 Sekunden vor dir“. Angriff empfehlen wir nur, wenn der Rückstand kleiner ist als
    /// der erwartete Tempogewinn bis zur Flagge; ab 80 % des Vorfalllimits heißt es immer „heimbringen“.
    /// </summary>
    internal static class RaceGoal
    {
        /// <summary>Anteil des Vorfalllimits, ab dem kein Angriff mehr empfohlen wird.</summary>
        internal const double IncidentShare = 0.8;
        /// <summary>Optimistischer Tempogewinn je Runde, wenn kein gemessener Wert vorliegt (Sekunden).</summary>
        internal const float AttackGainPerLap = 0.4f;

        internal static bool IncidentsCritical(SessionData s) =>
            s != null && IncidentsCritical(s.CurrentIncidentCount, s.MaxIncidentCount);

        internal static bool IncidentsCritical(int count, int max) =>
            max > 0 && max < 10000 && count >= 0 && count >= Math.Ceiling(IncidentShare * max);

        /// <summary>Holt der Fahrer den Vordermann bis zur Flagge? Unbekannte Restrunden gelten als erreichbar.</summary>
        internal static bool Reachable(float gapAhead, int lapsLeft, float measuredRate = float.NaN)
        {
            if (lapsLeft < 1 || float.IsNaN(gapAhead) || gapAhead <= 0) return true;
            float rate = !float.IsNaN(measuredRate) && measuredRate > AttackGainPerLap ? measuredRate : AttackGainPerLap;
            return gapAhead <= rate * lapsLeft;
        }

        /// <summary>
        /// Heimbringen statt Angriff: im Rennen bei kritischem Vorfallstand, oder in den letzten drei Runden, wenn der Vordermann
        /// nicht mehr erreichbar ist.
        /// </summary>
        internal static bool BringHome(SessionData s, float gapAhead, float measuredRate = float.NaN)
        {
            if (s == null || s.SessionType != SessionType.Race) return false;
            if (IncidentsCritical(s)) return true;
            int left = LapWatch.LapsLeft(s);
            return left >= 1 && left <= 3 && !Reachable(gapAhead, left, measuredRate);
        }

        /// <summary>Arbeitsmappe 0.51, A5: Abstandsänderung, ab der der Heimbring-Plan neu gesagt wird (Sekunden).</summary>
        internal const float PlanGapChange = 1.0f;
        private static readonly object planGate = new object();
        private static string planKey;
        private static float planGap = float.NaN;

        /// <summary>
        /// Arbeitsmappe 0.51, A5 (iRacing Suzuka 07.12.): „Peter Hembrow ist ungefähr 6,7 Sekunden vorn. Kein Harakiri mehr, Platz 4 ins
        /// Ziel bringen“ kam dreimal (21:28:49, 21:29:46, 21:30:30). Der Plan wird intern gehalten und nur neu gesagt, wenn sich
        /// Vordermann, Platz, Vorfalllage oder der Abstand um mindestens <see cref="PlanGapChange"/> s ändert. True = schon gesagt.
        /// </summary>
        internal static bool PlanAlreadyTold(SessionData s, string name, float gap)
        {
            if (s == null) return false;
            string key = s.SessionId + "|" + (name ?? "") + "|" + s.ClassPosition + "|" + IncidentsCritical(s);
            lock (planGate)
            {
                if (key == planKey && !float.IsNaN(planGap) && !float.IsNaN(gap) && Math.Abs(gap - planGap) < PlanGapChange) return true;
                planKey = key; planGap = gap;
                return false;
            }
        }

        internal static void ResetPlan() { lock (planGate) { planKey = null; planGap = float.NaN; } }

        /// <summary>Satz nach vorn im Heimbring-Modus (statt „nächstes Ziel“). name darf leer sein.</summary>
        internal static string AheadHome(SessionData s, string name, string interval, int variant)
        {
            string who = string.IsNullOrWhiteSpace(name) ? RadioLanguage.T("Der Vordermann", "The car ahead", "El de delante") : name;
            string pos = s != null && s.ClassPosition > 0 ? s.ClassPosition.ToString(RadioLanguage.Culture) : null;
            string place = pos == null ? RadioLanguage.T("den Platz", "the place", "el puesto") : RadioLanguage.T("Platz " + pos, "P" + pos, "el puesto " + pos);
            if (IncidentsCritical(s))
            {
                string c = s.CurrentIncidentCount.ToString(RadioLanguage.Culture), m = s.MaxIncidentCount.ToString(RadioLanguage.Culture);
                return RadioVariants.At(variant,
                    RadioLanguage.T(who + " liegt " + interval + " vorn. Bei " + c + " von " + m + " Vorfallpunkten kein Angriff mehr, " + place + " heimbringen.",
                        who + " is " + interval + " ahead. At " + c + " of " + m + " incident points, no more attacking, bring " + place + " home.",
                        who + " va a " + interval + ". Con " + c + " de " + m + " puntos de incidente, nada de atacar, lleva " + place + " a casa."),
                    RadioLanguage.T("Vorn " + interval + " auf " + who + ". Wir sind bei " + c + " von " + m + ", jetzt zählt nur sauber ins Ziel.",
                        interval + " to " + who + ". We're at " + c + " of " + m + ", only a clean finish counts now.",
                        interval + " a " + who + ". Estamos en " + c + " de " + m + ", ahora solo cuenta llegar limpio."),
                    RadioLanguage.T(who + " " + interval + " vorn, aber " + c + " von " + m + " Punkten. Kein Risiko, " + place + " sichern.",
                        who + " " + interval + " ahead, but " + c + " of " + m + " points. No risk, secure " + place + ".",
                        who + " a " + interval + ", pero " + c + " de " + m + " puntos. Sin riesgo, asegura " + place + "."),
                    RadioLanguage.T("Lass " + who + " ziehen, " + interval + ". Bei " + c + " von " + m + " bringen wir " + place + " nach Hause.",
                        "Let " + who + " go, " + interval + ". At " + c + " of " + m + " we bring " + place + " home.",
                        "Deja ir a " + who + ", " + interval + ". Con " + c + " de " + m + " llevamos " + place + " a casa."),
                    RadioLanguage.T(c + " von " + m + " Vorfallpunkten, " + who + " " + interval + " vorn. Kopf kühl, " + place + " heimbringen.",
                        c + " of " + m + " incident points, " + who + " " + interval + " ahead. Cool head, bring " + place + " home.",
                        c + " de " + m + " puntos de incidente, " + who + " a " + interval + ". Cabeza fría, lleva " + place + " a casa."));
            }
            return RadioVariants.At(variant,
                RadioLanguage.T(who + " liegt " + interval + " vorn, das reicht bis zur Flagge nicht mehr. " + place + " sauber heimbringen.",
                    who + " is " + interval + " ahead, that won't close by the flag. Bring " + place + " home clean.",
                    who + " va a " + interval + ", no llega antes de la bandera. Lleva " + place + " limpio a casa."),
                RadioLanguage.T("Vorn " + interval + " auf " + who + ", zu weit für die letzten Runden. " + place + " sichern.",
                    interval + " to " + who + ", too far for the last laps. Secure " + place + ".",
                    interval + " a " + who + ", demasiado para las últimas vueltas. Asegura " + place + "."),
                RadioLanguage.T(who + " " + interval + " vorn, der ist weg. Fehlerfrei ins Ziel, " + place + " gehört uns.",
                    who + " " + interval + " ahead, he's gone. Clean to the flag, " + place + " is ours.",
                    who + " a " + interval + ", se ha ido. Sin errores a meta, " + place + " es nuestro."),
                RadioLanguage.T("Nach vorn " + interval + ", das holen wir nicht mehr. Jetzt " + place + " heimbringen.",
                    interval + " ahead, we won't get that back. Bring " + place + " home now.",
                    interval + " por delante, eso ya no se recupera. Ahora lleva " + place + " a casa."),
                RadioLanguage.T(who + " ist " + interval + " vorn. Kein Harakiri mehr, " + place + " ins Ziel bringen.",
                    who + " is " + interval + " ahead. No heroics now, get " + place + " to the flag.",
                    who + " va a " + interval + ". Nada de locuras, lleva " + place + " a meta."));
        }

        /// <summary>Kurzer Schlusssatz für Briefings im Heimbring-Modus wegen Vorfallpunkten.</summary>
        internal static string IncidentHomeLine(SessionData s, int variant)
        {
            string c = s.CurrentIncidentCount.ToString(RadioLanguage.Culture), m = s.MaxIncidentCount.ToString(RadioLanguage.Culture);
            return RadioVariants.At(variant,
                RadioLanguage.T("Bei " + c + " von " + m + " Vorfallpunkten: kein Risiko, heimbringen.", "At " + c + " of " + m + " incident points: no risk, bring it home.", "Con " + c + " de " + m + " puntos de incidente: sin riesgo, a casa."),
                RadioLanguage.T(c + " von " + m + " Punkten, also nur noch sauber ins Ziel.", c + " of " + m + " points, so just a clean finish now.", c + " de " + m + " puntos, así que solo llegar limpio."),
                RadioLanguage.T("Denk an die Vorfallpunkte, " + c + " von " + m + ". Heimbringen.", "Mind the incident points, " + c + " of " + m + ". Bring it home.", "Ojo a los puntos de incidente, " + c + " de " + m + ". A casa."),
                RadioLanguage.T("Mit " + c + " von " + m + " Punkten zählt nur die Zielflagge.", "With " + c + " of " + m + " points only the flag counts.", "Con " + c + " de " + m + " puntos solo cuenta la bandera."));
        }
    }
}
