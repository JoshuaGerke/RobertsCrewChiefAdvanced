using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Höchsttempo je eigener Runde mit Ort und Windschatten-Flag (0.50, Suzuka 06.12.: „234,1 km/h sind dein Sitzungshöchstwert;
    /// der Vergleich pro Runde fehlt“). Die Spitzenwerte 230–234 km/h waren Windschatten, in freier Fahrt lagen vor und nach dem
    /// Schaden gleich 225–226 km/h. Windschatten = ein Auto höchstens <see cref="DraftMetres"/> vor Rob im Moment der Spitze.
    /// </summary>
    internal sealed class LapTopSpeedLog
    {
        internal static readonly LapTopSpeedLog Shared = new LapTopSpeedLog();
        internal const float DraftMetres = 30f;
        internal const int MaxLaps = 200;

        internal sealed class Lap
        {
            public int Number;
            public float Kmh, AtM, GapAheadM = float.NaN;
            public bool Draft, InPit;
        }

        private readonly object gate = new object();
        private readonly List<Lap> laps = new List<Lap>();
        private int session = int.MinValue, currentLap = -1;
        private SessionType type = SessionType.Unavailable;
        private Lap running;

        internal void Reset()
        {
            lock (gate) { laps.Clear(); running = null; session = int.MinValue; currentLap = -1; type = SessionType.Unavailable; }
        }

        internal void Observe(GameStateData gs)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            float speed = gs.PositionAndMotionData.CarSpeed, dist = gs.PositionAndMotionData.DistanceRoundTrack;
            float track = s.TrackDefinition?.trackLength ?? 0;
            Observe(s.SessionId, s.SessionType, s.CompletedLaps, speed, dist, track,
                gs.PitData.InPitlane, () => GapAheadMetres(gs, dist, track));
        }

        /// <summary>Kern ohne Spielzustand (für Tests): Tempo in m/s, Abstand zum nächsten Auto vorn auf der Strecke in Metern.</summary>
        internal void Observe(int sessionId, SessionType sessionType, int completedLaps, float speedMs, float distance, float trackLength,
            bool inPit, Func<float> gapAhead)
        {
            lock (gate)
            {
                if (sessionId != session || sessionType != type) { laps.Clear(); running = null; session = sessionId; type = sessionType; currentLap = completedLaps; }
                if (completedLaps != currentLap)
                {
                    if (running != null && completedLaps == currentLap + 1 && running.Kmh > 30)
                    {
                        laps.Add(running);
                        if (laps.Count > MaxLaps) laps.RemoveAt(0);
                    }
                    running = null; currentLap = completedLaps;
                }
                if (float.IsNaN(speedMs) || speedMs <= 0 || speedMs > 150) return;
                float kmh = speedMs * 3.6f;
                if (running == null) running = new Lap { Number = completedLaps + 1 };
                if (inPit) running.InPit = true;
                if (kmh <= running.Kmh) return;
                running.Kmh = kmh; running.AtM = distance;
                float gap = gapAhead == null ? float.NaN : gapAhead();
                running.GapAheadM = gap;
                running.Draft = !float.IsNaN(gap) && gap > 0 && gap <= DraftMetres;
            }
        }

        private static float GapAheadMetres(GameStateData gs, float mine, float track)
        {
            if (gs.OpponentData == null || track <= 100) return float.NaN;
            float best = float.NaN;
            foreach (var op in gs.OpponentData.Values)
            {
                if (op == null || op.InPits || !op.IsActive) continue;
                float d = op.DistanceRoundTrack - mine;
                if (d < 0) d += track;
                if (d <= 0 || d > 300) continue;
                if (float.IsNaN(best) || d < best) best = d;
            }
            return best;
        }

        internal IList<Lap> Laps(int sessionId)
        {
            lock (gate) return sessionId == session ? laps.Select(l => new Lap { Number = l.Number, Kmh = l.Kmh, AtM = l.AtM, GapAheadM = l.GapAheadM, Draft = l.Draft, InPit = l.InPit }).ToList() : new List<Lap>();
        }

        internal int Session { get { lock (gate) return session; } }

        /// <summary>
        /// Arbeitsmappe 0.51, A1: Robs Sitzungshöchstwert nach Tacho (alle Runden einschließlich der laufenden), in km/h; NaN ohne
        /// Messung oder für eine andere Sitzung. Live-Vergleich, Sprachmodell und Bilanz nehmen für Rob diesen einen Wert.
        /// </summary>
        internal float SessionTopKmh(int sessionId)
        {
            lock (gate)
            {
                if (sessionId != session) return float.NaN;
                float top = float.NaN;
                foreach (var l in laps) if (l.Kmh > 30 && (float.IsNaN(top) || l.Kmh > top)) top = l.Kmh;
                if (running != null && running.Kmh > 30 && (float.IsNaN(top) || running.Kmh > top)) top = running.Kmh;
                return top;
            }
        }

        /// <summary>Für das Sprachmodell: je Runde Höchsttempo, Ort und Windschatten.</summary>
        internal JArray Facts(int sessionId)
        {
            return new JArray(Laps(sessionId).Select(l => new JObject
            {
                ["runde"] = l.Number, ["kmh"] = Math.Round(l.Kmh, 1), ["bei_m"] = Math.Round(l.AtM, 0),
                ["windschatten"] = l.Draft, ["abstand_vorn_m"] = float.IsNaN(l.GapAheadM) ? JValue.CreateNull() : (JToken)Math.Round(l.GapAheadM, 0),
                ["box"] = l.InPit
            }));
        }

        /// <summary>
        /// Kurzer Satz zum eigenen Tempo: letzte Runde in freier Fahrt und Bestwert im Windschatten. Null ohne gültige Runde.
        /// </summary>
        internal static string OwnSummary(IList<Lap> laps, int variant)
        {
            var valid = laps.Where(l => !l.InPit && l.Kmh > 60).ToList();
            if (valid.Count == 0) return null;
            var free = valid.Where(l => !l.Draft).ToList();
            var draft = valid.Where(l => l.Draft).ToList();
            string Kmh(float v) => RadioLanguage.Num(v, "0");
            if (free.Count == 0)
            {
                var top = valid.OrderByDescending(l => l.Kmh).First();
                return RadioVariants.At(variant,
                    RadioLanguage.T("Dein Höchsttempo: " + Kmh(top.Kmh) + " km/h in Runde " + top.Number + ", im Windschatten.",
                        "Your top speed: " + Kmh(top.Kmh) + " km/h on lap " + top.Number + ", in the tow.",
                        "Tu punta: " + Kmh(top.Kmh) + " km/h en la vuelta " + top.Number + ", en rebufo."),
                    RadioLanguage.T(Kmh(top.Kmh) + " km/h Spitze in Runde " + top.Number + ", das war mit Windschatten.",
                        Kmh(top.Kmh) + " km/h peak on lap " + top.Number + ", that was with a tow.",
                        Kmh(top.Kmh) + " km/h de punta en la vuelta " + top.Number + ", con rebufo."));
            }
            var lastFree = free.Last();
            var bestFree = free.OrderByDescending(l => l.Kmh).First();
            var bestDraft = draft.OrderByDescending(l => l.Kmh).FirstOrDefault();
            string freeText = Kmh(lastFree.Kmh), bestFreeText = Kmh(bestFree.Kmh);
            string draftPart = bestDraft != null && bestDraft.Kmh > lastFree.Kmh + 1
                ? RadioLanguage.T(", im Windschatten bis " + Kmh(bestDraft.Kmh), ", up to " + Kmh(bestDraft.Kmh) + " in the tow", ", hasta " + Kmh(bestDraft.Kmh) + " en rebufo")
                : "";
            string draftSentence = draftPart.Length == 0 ? "" : RadioLanguage.T(" Im Windschatten bis " + Kmh(bestDraft.Kmh) + ".", " In the tow up to " + Kmh(bestDraft.Kmh) + ".", " Con rebufo hasta " + Kmh(bestDraft.Kmh) + ".");
            bool steady = Math.Abs(bestFree.Kmh - lastFree.Kmh) < 2f;
            return RadioVariants.At(variant,
                RadioLanguage.T("In freier Fahrt zuletzt " + freeText + " km/h in Runde " + lastFree.Number + draftPart + ".",
                    "In free air last time " + freeText + " km/h on lap " + lastFree.Number + draftPart + ".",
                    "Sin rebufo, la última " + freeText + " km/h en la vuelta " + lastFree.Number + draftPart + "."),
                RadioLanguage.T("Dein Tempo ohne Windschatten: " + freeText + " km/h" + (steady ? ", konstant." : ", bester Wert " + bestFreeText + ".") + draftSentence,
                    "Your speed without a tow: " + freeText + " km/h" + (steady ? ", consistent." : ", best " + bestFreeText + ".") + draftSentence,
                    "Tu velocidad sin rebufo: " + freeText + " km/h" + (steady ? ", constante." : ", mejor " + bestFreeText + ".") + draftSentence),
                RadioLanguage.T("Runde " + lastFree.Number + ": " + freeText + " km/h ohne Windschatten" + draftPart + ".",
                    "Lap " + lastFree.Number + ": " + freeText + " km/h without a tow" + draftPart + ".",
                    "Vuelta " + lastFree.Number + ": " + freeText + " km/h sin rebufo" + draftPart + "."));
        }
    }
}
