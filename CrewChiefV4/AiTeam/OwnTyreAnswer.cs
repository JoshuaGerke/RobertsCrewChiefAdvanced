using System;
using System.Globalization;
using System.Linq;
using CrewChiefV4.Events;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    public static class OwnTyreAnswer
    {
        public static bool Matches(string question)
        {
            string q = RaceFieldTools.Normalize(question);
            return q.Contains("was machen meine reifen") || q.Contains("wie sind meine reifen") ||
                q.Contains("wie geht es meinen reifen") || q.Contains("sind meine reifen") &&
                new[] { "okay", "ok", "bedenklich", "in ordnung", "noch gut" }.Any(q.Contains) ||
                // Englisch und Spanisch (Normalize entfernt Akzente und Satzzeichen)
                new[] { "how are my tyres", "how are my tires", "what are my tyres doing", "what are my tires doing",
                    "como estan mis neumaticos", "como van mis neumaticos", "como estan mis gomas", "como van mis gomas",
                    "que tal mis neumaticos", "que tal mis gomas" }.Any(q.Contains) ||
                (q.Contains("are my tyres") || q.Contains("are my tires")) && new[] { "okay", "ok", "alright", "all right", "fine", "good" }.Any(q.Contains) ||
                (q.Contains("mis neumaticos") || q.Contains("mis gomas")) && q.Contains("bien");
        }

        /// <summary>
        /// 0.43 (A5, iRacing Navarra 28.11., 09:19:02): Dieselben 66 bis 69 °C kamen einmal als „letzter Messstand“ und einmal
        /// ohne Hinweis, dazu ein Richtwertfenster. Jede Reifenzahl geht nur mit dem Stand ihres Kanals hinaus
        /// (<see cref="Hazards.RrcaRules.MeasurementLabel"/>): „aktuell“, „letzter Messstand“ oder „unbekannt“.
        /// iRacing misst Reifen nur beim Halt in der Box; dort ist es immer der letzte Messstand.
        /// </summary>
        internal static string Stand(SimChannel channel, bool available) =>
            Hazards.RrcaRules.MeasurementLabel(available, available && DataTruth.Current.MaySpeakAsCurrent(channel) && !PitTyreReport.Applies());

        internal const string Current = "aktuell";

        private static string LastMeasurement(string text) => RadioLanguage.Get("own_tyre_answer.last_measurement") + text;

        private static bool Good(float value, float maximum) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0 && value <= maximum;
        private static float Mean(float a, float b, float c) => a > 1 && b > 1 && c > 1 && Good(a, 500) && Good(b, 500) && Good(c, 500) ? (a + b + c) / 3 : -1;

        /// <summary>Ein kurzer Reifensatz für das Zwischenresümee; null, wenn nichts Verlässliches vorliegt.</summary>
        internal static string Brief(GameStateData gs)
        {
            if (gs == null) return null;
            var t = gs.TyreData;
            float[] temps = { Mean(t.FrontLeft_LeftTemp, t.FrontLeft_CenterTemp, t.FrontLeft_RightTemp),
                Mean(t.FrontRight_LeftTemp, t.FrontRight_CenterTemp, t.FrontRight_RightTemp),
                Mean(t.RearLeft_LeftTemp, t.RearLeft_CenterTemp, t.RearLeft_RightTemp),
                Mean(t.RearRight_LeftTemp, t.RearRight_CenterTemp, t.RearRight_RightTemp) };
            bool temperaturesKnown = temps.All(v => v > 1 && Good(v, 500));
            bool tempsCurrent = Stand(SimChannel.TyreTemperature, temperaturesKnown) == Current;
            if (tempsCurrent && (t.TyreTempStatus.hasValueAtLevel(TyreTemp.COOKING) || t.TyreTempStatus.hasValueAtLevel(TyreTemp.HOT)))
                return RadioLanguage.Get("own_tyre_answer.tyres_are_hot_ease_the_load");
            if (t.TyreWearActive && t.TyreConditionStatus.hasValueAtLevel(TyreCondition.WORN_OUT))
                return RadioLanguage.Get("own_tyre_answer.the_tyres_are_going_off_badly");
            float[] wear = { t.FrontLeftPercentWear, t.FrontRightPercentWear, t.RearLeftPercentWear, t.RearRightPercentWear };
            if (!t.TyreWearActive || !wear.All(v => Good(v, 100))) return null;
            // Ein eingefrorener Verschleiß ist im Zwischenresümee keine Neuigkeit.
            if (Stand(SimChannel.TyreWear, true) != Current) return null;
            float worst = wear.Max();
            if (worst < 8) return RadioLanguage.Get("own_tyre_answer.tyres_are_still_in_good_shape");
            string percent = Math.Round(worst).ToString(CultureInfo.InvariantCulture);
            return RadioLanguage.Format("own_tyre_answer.tyres_worst_wear_percent", percent);
        }

        public static string Answer(GameStateData gs, DateTime now)
        {
            if (gs == null) return RadioLanguage.Get("own_tyre_answer.i_don_t_have_tyre_data");
            DateTime source = gs.SourceTelemetryUtc == DateTime.MinValue ? gs.Now : gs.SourceTelemetryUtc;
            if (now < source || now - source > TimeSpan.FromSeconds(2))
                return RadioLanguage.Get("own_tyre_answer.no_fresh_tyre_data_right_now");
            var t = gs.TyreData;
            float[] temps = { Mean(t.FrontLeft_LeftTemp, t.FrontLeft_CenterTemp, t.FrontLeft_RightTemp),
                Mean(t.FrontRight_LeftTemp, t.FrontRight_CenterTemp, t.FrontRight_RightTemp),
                Mean(t.RearLeft_LeftTemp, t.RearLeft_CenterTemp, t.RearLeft_RightTemp),
                Mean(t.RearRight_LeftTemp, t.RearRight_CenterTemp, t.RearRight_RightTemp) };
            bool temperaturesKnown = temps.All(v => v > 1 && Good(v, 500));
            bool tempsCurrent = Stand(SimChannel.TyreTemperature, temperaturesKnown) == Current;
            if (tempsCurrent && t.TyreTempStatus.hasValueAtLevel(TyreTemp.COOKING))
                return RadioLanguage.Get("own_tyre_answer.tyres_are_overheating_take_the_next");
            if (tempsCurrent && t.TyreTempStatus.hasValueAtLevel(TyreTemp.HOT))
                return RadioLanguage.Get("own_tyre_answer.tyres_are_getting_too_hot_ease");
            if (t.TyreWearActive && t.TyreConditionStatus.hasValueAtLevel(TyreCondition.WORN_OUT))
                return RadioLanguage.Get("own_tyre_answer.tyres_are_reported_worn_out_look");
            float[] wear = { t.FrontLeftPercentWear, t.FrontRightPercentWear, t.RearLeftPercentWear, t.RearRightPercentWear };
            bool wearKnown = t.TyreWearActive && wear.All(v => Good(v, 100));
            string minTemp = Math.Round(temps.Min()).ToString(CultureInfo.InvariantCulture), maxTemp = Math.Round(temps.Max()).ToString(CultureInfo.InvariantCulture);
            string tempText = temperaturesKnown ? RadioLanguage.Format("own_tyre_answer.temperatures_to_degrees", minTemp, maxTemp) : null;
            // Rob 16.11.: das Fenster dazusagen, wenn Crew Chief für Klasse und Reifentyp einen engen Richtwert kennt.
            // 0.43 (A5): nur zu aktuellen Temperaturen; ein alter Messstand ist kein Vergleich mit dem Fenster.
            if (tempText != null && !tempsCurrent) tempText = LastMeasurement(tempText);
            else if (tempText != null && TyreGripWatch.Window(gs, out float low, out float high))
                tempText += RadioLanguage.Format("own_tyre_answer.guide_window_to_degrees", Math.Round(low), Math.Round(high));
            if (wearKnown)
            {
                int worst = Array.IndexOf(wear, wear.Max());
                string percent = Math.Round(wear[worst]).ToString(CultureInfo.InvariantCulture);
                string wearText = RadioLanguage.Format("own_tyre_answer.highest_wear_percent", RadioLanguage.Pick("own_tyre_answer.corners")[worst], percent);
                if (Stand(SimChannel.TyreWear, true) != Current) wearText = LastMeasurement(wearText);
                return wearText + (tempText == null ? RadioLanguage.Get("own_tyre_answer.no_temperatures_yet") : " " + tempText);
            }
            return tempText == null ? RadioLanguage.Get("own_tyre_answer.no_reliable_tyre_data_right_now") :
                tempText + RadioLanguage.Get("own_tyre_answer.the_sim_isn_t_reporting_wear");
        }
    }
}
