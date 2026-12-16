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
            string who = string.IsNullOrWhiteSpace(name) ? RadioLanguage.Get("battle_sector_watch.the_car_ahead") : name;
            string pos = s != null && s.ClassPosition > 0 ? s.ClassPosition.ToString(RadioLanguage.Culture) : null;
            string place = pos == null ? RadioLanguage.Get("race_goal.the_place") : RadioLanguage.Format("race_goal.p", pos);
            if (IncidentsCritical(s))
            {
                string c = s.CurrentIncidentCount.ToString(RadioLanguage.Culture), m = s.MaxIncidentCount.ToString(RadioLanguage.Culture);
                return RadioVariants.At(variant,
                    RadioLanguage.Format("race_goal.is_ahead_at_of_incident_points", who, interval, c, m, place),
                    RadioLanguage.Format("race_goal.to_we_re_at_of_only", interval, who, c, m),
                    RadioLanguage.Format("race_goal.ahead_but_of_points_no_risk", who, interval, c, m, place),
                    RadioLanguage.Format("race_goal.let_go_at_of_we_bring", who, interval, c, m, place),
                    RadioLanguage.Format("race_goal.of_incident_points_ahead_cool_head", c, m, who, interval, place));
            }
            return RadioVariants.At(variant,
                RadioLanguage.Format("race_goal.is_ahead_that_won_t_close", who, interval, place),
                RadioLanguage.Format("race_goal.to_too_far_for_the_last", interval, who, place),
                RadioLanguage.Format("race_goal.ahead_he_s_gone_clean_to", who, interval, place),
                RadioLanguage.Format("race_goal.ahead_we_won_t_get_that", interval, place),
                RadioLanguage.Format("race_goal.is_ahead_no_heroics_now_get", who, interval, place));
        }

        /// <summary>Kurzer Schlusssatz für Briefings im Heimbring-Modus wegen Vorfallpunkten.</summary>
        internal static string IncidentHomeLine(SessionData s, int variant)
        {
            string c = s.CurrentIncidentCount.ToString(RadioLanguage.Culture), m = s.MaxIncidentCount.ToString(RadioLanguage.Culture);
            return RadioVariants.At(variant,
                RadioLanguage.Format("race_goal.at_of_incident_points_no_risk", c, m),
                RadioLanguage.Format("race_goal.of_points_so_just_a_clean", c, m),
                RadioLanguage.Format("race_goal.mind_the_incident_points_of_bring", c, m),
                RadioLanguage.Format("race_goal.with_of_points_only_the_flag", c, m));
        }
    }
}
