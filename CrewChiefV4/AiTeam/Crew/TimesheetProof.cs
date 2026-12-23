using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// 0.54 (AMS2 online, Training Istanbul 21.12.2026): „P1 steht“ und „Klassenbestzeit, sauber!“, während die Zeitenliste Platz 3 zeigte;
    /// „Scar steht bei 1:46,674, 16,6 Sekunden schneller als du“ bei einer eigenen 1:30,041. AMS2 meldet online als Klassenbestzeit nur die
    /// eigene Runde, und die Bestzeiten der anderen kennt die App erst ab dem eigenen Einstieg. Gelobt wird deshalb nur, was Platz und
    /// Zeitenliste gemeinsam belegen. Gilt für Training und Qualifying; im Rennen ist der Platz kein Zeitenplatz.
    /// </summary>
    internal static class TimesheetProof
    {
        private struct Row { internal OpponentData Car; internal int Place; internal float Best; }

        private static bool Good(float t) => !float.IsNaN(t) && !float.IsInfinity(t) && t > 10 && t < 3600;

        /// <summary>Wagen aus Robs Klasse, Rob selbst als Zeile ohne Car.</summary>
        private static List<Row> Rows(GameStateData gs)
        {
            var rows = new List<Row> { new Row { Place = gs.SessionData.ClassPosition, Best = gs.SessionData.PlayerLapTimeSessionBest } };
            foreach (var o in gs.OpponentData.Values)
                if (o != null && o.IsActive && gs.carClass != null && CarData.IsCarClassEqual(gs.carClass, o.CarClass))
                    rows.Add(new Row { Car = o, Place = o.ClassPosition, Best = o.CurrentBestLapTime });
            return rows;
        }

        /// <summary>Passen die bekannten Bestzeiten zur Reihenfolge der Zeitenliste (vorn schneller als hinten)?</summary>
        private static bool Ordered(IEnumerable<Row> rows)
        {
            float slowest = -1;
            foreach (var row in rows.Where(r => r.Place > 0).OrderBy(r => r.Place))
            {
                if (!Good(row.Best)) continue;
                if (row.Best < slowest - .01f) return false;
                slowest = Math.Max(slowest, row.Best);
            }
            return true;
        }

        /// <summary>Vergleiche mit dem Feld („lila“, „so schnell war heute noch keiner“) sind erlaubt: Reihenfolge stimmt, und jeder vor Rob hat eine bekannte Zeit.</summary>
        internal static bool Reliable(GameStateData gs)
        {
            if (gs == null) return false;
            var rows = Rows(gs);
            int own = gs.SessionData.ClassPosition;
            return Ordered(rows) && !(own > 1 && Good(gs.SessionData.PlayerLapTimeSessionBest) && rows.Any(r => r.Car != null && r.Place > 0 && r.Place < own && !Good(r.Best)));
        }

        /// <summary>
        /// Ist <paramref name="time"/> wirklich die Bestzeit der Klasse? Der Platz darf dabei noch der alte sein (die Sim zieht ihn oft einen
        /// Takt später nach); dann müssen alle Wagen, die noch davor stehen, eine bekannte und langsamere Zeit haben.
        /// </summary>
        /// <param name="holder">Wer die Zeit gefahren hat; null = Rob.</param>
        /// <param name="previousBest">Bestzeit des Fahrers vor dieser Runde (≤ 0 = keine oder unbekannt).</param>
        internal static bool BestTime(GameStateData gs, OpponentData holder, float time, float previousBest)
        {
            if (gs == null || !Good(time)) return false;
            var rows = Rows(gs);
            var others = rows.Where(r => !ReferenceEquals(r.Car, holder)).ToList();
            if (others.Any(r => Good(r.Best) && r.Best < time - .001f)) return false;
            int place = holder == null ? gs.SessionData.ClassPosition : holder.ClassPosition;
            if (place <= 1 || others.All(r => r.Place <= 0)) return true;
            var ahead = others.Where(r => r.Place > 0 && r.Place < place).ToList();
            // Wer davor steht, muss auch schneller gewesen sein als die alte Zeit – sonst ist seine echte Bestzeit unbekannt.
            return ahead.Count >= place - 1 && ahead.All(r => Good(r.Best) && (!Good(previousBest) || r.Best <= previousBest + .01f)) && Ordered(others);
        }

        /// <summary>Der Nachbar in der Zeitenliste hat eine Zeit, die zu seinem Platz passt.</summary>
        internal static bool Neighbour(float own, float other, bool ahead) => ahead ? other <= own + .001f : other >= own - .001f;
    }
}
