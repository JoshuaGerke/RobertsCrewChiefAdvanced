using System;
using System.Collections.Generic;
using System.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// 0.56 (Daytona 26.12.): „Erste Messrunde: drei Liter Sprit“ dauerte 8,2 s statt 2,5 s, die Stimme hatte sich verhaspelt. Das
    /// Stimmmodell gibt darüber keine Auskunft, die Länge schon: Jede Stimme spricht ziemlich gleichmäßig viele Zeichen je Sekunde.
    /// Ist ein Satz weit zu lang, wird er einmal neu erzeugt, und der kürzere kommt in den Funk.
    /// </summary>
    internal sealed class SpeechLengthGuard
    {
        internal const double Factor = 1.6, SlackSeconds = 1.0;
        /// <summary>Median der Stimmen im Dezember (3.575 Sätze): Ben 15,0, Mik 19,4, Sara 14,4. Ein vorsichtiger Startwert.</summary>
        internal const double StartRate = 13;
        private const int Samples = 40, Enough = 8;
        private readonly Dictionary<string, List<double>> rates = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        private readonly object gate = new object();

        internal double Rate(string voice)
        {
            lock (gate)
            {
                if (voice == null || !rates.TryGetValue(voice, out var list) || list.Count < Enough) return StartRate;
                return list.OrderBy(x => x).ElementAt(list.Count / 2);
            }
        }

        /// <summary>Viel länger, als diese Stimme für diesen Text braucht. Ein normaler Satz verfeinert das Maß.</summary>
        internal bool TooLong(string voice, string spokenText, double seconds)
        {
            int chars = (spokenText ?? "").Trim().Length;
            if (chars < 8 || !(seconds > 0)) return false;
            if (seconds > chars / Rate(voice) * Factor + SlackSeconds) return true;
            if (voice == null || chars < 25) return false;
            lock (gate)
            {
                if (!rates.TryGetValue(voice, out var list)) rates[voice] = list = new List<double>();
                list.Add(chars / seconds);
                if (list.Count > Samples) list.RemoveAt(0);
            }
            return false;
        }
    }
}
