using System;
using System.Globalization;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Saras direkte Antworten auf Sicherheitsfragen. Ausschließlich lokal und deterministisch aus
    /// der Crew-Chief-Spotterlogik – keine KI, kein Netzwerk. "Frei" nur mit frischen Daten.
    /// Die Echtzeit-Warnungen ("Links!", "Frei!") spricht weiterhin der originale Crew-Chief-Spotter.
    /// </summary>
    public static class SaraLocal
    {
        public static string NoDataAnswer => RadioLanguage.Get("sara_local.no_reliable_spotter_data_right_now");

        /// <summary>Alle festen Spotter-Antworten in der aktuellen Funksprache (für vorbereitete Clips).</summary>
        public static string[] PreparedPhrases => new[] { Clear(true) + ".", Clear(false) + ".", Cars(1, true) + ".", Cars(1, false) + ".",
            Cars(2, true) + ".", Cars(2, false) + ".", AllClear, Cars(1, true) + ", " + ClearTail(false) + ".", Cars(1, false) + ", " + ClearTail(true) + ".", NoDataAnswer };

        /// <summary>Liefert die Antwort oder null, wenn die Frage keine Spotterfrage ist.</summary>
        public static string TryAnswer(string question, SpotterSnapshot spotter, GameStateData gs, DateTime nowUtc)
        {
            string q = " " + (question ?? "").ToLowerInvariant() + " ";
            bool askLeft = TeamRouter.AsksLeft(q);
            bool askRight = TeamRouter.AsksRight(q);
            bool askBeside = TeamRouter.IsSideQuestion(q);

            if (askBeside)
            {
                if (!spotter.IsFresh(nowUtc))
                {
                    return NoDataAnswer;
                }
                if (askLeft && !askRight)
                {
                    return spotter.CarsLeft > 0 ? Cars(spotter.CarsLeft, true) + "." : Clear(true) + ".";
                }
                if (askRight && !askLeft)
                {
                    return spotter.CarsRight > 0 ? Cars(spotter.CarsRight, false) + "." : Clear(false) + ".";
                }
                if (spotter.CarsLeft > 0 && spotter.CarsRight > 0)
                {
                    return RadioLanguage.Get("sara_local.you_re_three_wide_one_on");
                }
                if (spotter.CarsLeft > 0)
                {
                    return Cars(spotter.CarsLeft, true) + ", " + ClearTail(false) + ".";
                }
                if (spotter.CarsRight > 0)
                {
                    return Cars(spotter.CarsRight, false) + ", " + ClearTail(true) + ".";
                }
                return AllClear;
            }

            return null;
        }

        private static string AllClear => RadioLanguage.Get("sara_local.clear_nobody_alongside");

        /// <summary>"Noch einer links" usw., ohne Satzpunkt.</summary>
        private static string Cars(int cars, bool left)
        {
            bool two = cars >= 2;
            string key = two
                ? (left ? "sara_local.still_two_left" : "sara_local.still_two_right")
                : (left ? "sara_local.still_one_left" : "sara_local.still_one_right");
            return RadioLanguage.Get(key);
        }

        /// <summary>"Links frei" am Satzanfang.</summary>
        private static string Clear(bool left)
        {
            string tail = ClearTail(left);
            return char.ToUpperInvariant(tail[0]) + tail.Substring(1);
        }

        /// <summary>"links frei" als zweiter Satzteil.</summary>
        private static string ClearTail(bool left)
        {
            return RadioLanguage.Get(left ? "sara_local.clear_left" : "sara_local.clear_right");
        }

        internal static string Seconds(float seconds)
        {
            var culture = RadioLanguage.Culture;
            string unit = RadioLanguage.Get("active_race_observer.seconds");
            if (seconds < 10)
            {
                return seconds.ToString("0.0", culture) + unit;
            }
            return Math.Round(seconds).ToString("0", culture) + unit;
        }
    }
}
