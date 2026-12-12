using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Verbrauch aus Training und Quali derselben Strecke mit demselben Auto (Rob 20.11.2026: „Ihr müsst die durchschnittlichen
    /// Verbräuche aus Practice und Quali mit rübernehmen bis in die Rennen“). Gilt nur in dieser Programmsitzung; sobald im Rennen
    /// gemessen ist, zählt die Messung.
    /// </summary>
    internal static class FuelCarry
    {
        private static readonly object gate = new object();
        private static string key;
        /// <summary>
        /// Rob 21.11.2026: „wie hoch der Durchschnittsverbrauch war in der Practice und Quali zusammengerechnet“. Je Session
        /// (Art + Kennung) das Mittel aller gemessenen Runden; die Sessions werden nach Rundenzahl gewichtet zusammengerechnet.
        /// Schon eine Runde zählt – die Antwort sagt dann, dass es nur grob ist.
        /// </summary>
        private static readonly List<KeyValuePair<string, KeyValuePair<float, int>>> sessions = new List<KeyValuePair<string, KeyValuePair<float, int>>>();

        internal static string Key(GameStateData gs)
        {
            // Fahrzeugname zuerst: eine unbekannte Klasse bekommt je Sitzung eine neue Platzhalter-Kennung.
            string track = gs?.SessionData?.TrackDefinition?.name, car = !string.IsNullOrWhiteSpace(gs?.carName) ? gs.carName : gs?.carClass?.getClassIdentifier();
            return string.IsNullOrWhiteSpace(track) || string.IsNullOrWhiteSpace(car) ? null : track + "|" + car;
        }

        /// <summary>Nach jeder Runde außerhalb des Rennens: Mittel dieser Session (alle gemessenen Runden) merken.</summary>
        internal static void Remember(GameStateData gs, float average, int count)
        {
            if (gs == null || gs.SessionData.SessionType == SessionType.Race || count < 1 || !(average > .05f && average < 100)) return;
            string k = Key(gs);
            if (k == null) return;
            string session = gs.SessionData.SessionType + "#" + gs.SessionData.SessionId;
            lock (gate)
            {
                if (k != key) { key = k; sessions.Clear(); }
                sessions.RemoveAll(s => s.Key == session);
                sessions.Add(new KeyValuePair<string, KeyValuePair<float, int>>(session, new KeyValuePair<float, int>(average, count)));
                if (sessions.Count > 8) sessions.RemoveAt(0);
            }
        }

        /// <summary>Gewichtetes Mittel aller Sessions vor dem Rennen, -1 = keines.</summary>
        internal static float For(GameStateData gs)
        {
            string k = Key(gs);
            lock (gate)
            {
                if (k == null || k != key) return -1;
                int n = sessions.Sum(s => s.Value.Value);
                return n == 0 ? -1 : sessions.Sum(s => s.Value.Key * s.Value.Value) / n;
            }
        }

        internal static int Laps(GameStateData gs) { string k = Key(gs); lock (gate) return k != null && k == key ? sessions.Sum(s => s.Value.Value) : 0; }

        /// <summary>Mittel der früheren Sessions (ohne die laufende) und deren Runden; -1 = keines. Prüfliste 9 und RaceRoom 27.11.:
        /// Das Training maß 2,0 l über 4 Runden, die Quali begann trotzdem mit einer eigenen Hochrechnung.</summary>
        internal static float FromEarlierSessions(GameStateData gs, out int laps, out SessionType from)
        {
            laps = 0; from = SessionType.Unavailable;
            string k = Key(gs);
            if (gs == null || k == null) return -1;
            string current = gs.SessionData.SessionType + "#" + gs.SessionData.SessionId;
            lock (gate)
            {
                if (k != key) return -1;
                var earlier = sessions.Where(s => s.Key != current).ToList();
                laps = earlier.Sum(s => s.Value.Value);
                if (laps == 0) return -1;
                from = (SessionType)Enum.Parse(typeof(SessionType), earlier[earlier.Count - 1].Key.Substring(0, earlier[earlier.Count - 1].Key.IndexOf('#')));
                return earlier.Sum(s => s.Value.Key * s.Value.Value) / laps;
            }
        }

        /// <summary>Je Session: Art, Mittel, Runden – in zeitlicher Reihenfolge.</summary>
        internal static List<KeyValuePair<SessionType, KeyValuePair<float, int>>> Breakdown(GameStateData gs)
        {
            string k = Key(gs);
            lock (gate)
                return k == null || k != key ? new List<KeyValuePair<SessionType, KeyValuePair<float, int>>>() :
                    sessions.Select(s => new KeyValuePair<SessionType, KeyValuePair<float, int>>(
                        (SessionType)Enum.Parse(typeof(SessionType), s.Key.Substring(0, s.Key.IndexOf('#'))), s.Value)).ToList();
        }

        internal static void Reset() { lock (gate) { key = null; sessions.Clear(); } }
    }

    /// <summary>The same balance, reserve and evidence are supplied to automatic radio and the language model.</summary>
    public sealed class FuelEstimate
    {
        public float PerLap, LapsRemaining, AdditionalWithoutReserve, ReserveLitres;
        public bool EstimatedFromTime;
        public bool ProvisionalConsumption;
        public string Source;
        /// <summary>Restdistanz mit der besten Runde von heute gerechnet (vor der ersten Rennrunde), sonst NaN.</summary>
        public float ReferenceLap = float.NaN;

        /// <summary>Woher der Verbrauch pro Runde stammt.</summary>
        internal enum Basis { None, Measured, Projected, Carried }

        internal static float Consumption(AiRaceMemory memory, GameStateData state, out bool provisional, out int fullLaps) =>
            Consumption(memory, state, out provisional, out fullLaps, out _);

        /// <summary>Wie oben, dazu die Herkunft: volle Runden dieser Session, Hochrechnung der laufenden Runde oder Training/Quali.</summary>
        internal static float Consumption(AiRaceMemory memory, GameStateData state, out bool provisional, out int fullLaps, out Basis basis)
        {
            provisional = false;
            fullLaps = 0;
            basis = Basis.None;
            if (memory == null) return -1;
            // Verbrauch ausgeschaltet (AMS2 Spa 23.11.): auch keinen Verbrauch aus Training oder Quali mitnehmen.
            if (DataTruth.Current.State(SimChannel.Fuel) == ChannelState.Stale) return -1;
            float average = memory.AverageFuelPerLap(out fullLaps);
            if (fullLaps > 0) { basis = Basis.Measured; return average; }
            float estimate = memory.ProvisionalFuelPerLap(state, out float metres);
            // Rob 20.11.: Verbrauch aus Training und Quali ins Rennen mitnehmen, bis im Rennen selbst gemessen ist.
            float carried = FuelCarry.For(state);
            // RaceRoom 27.11.: Eine Hochrechnung über weniger als eine halbe Runde (1,1 statt 2,0 l) schlägt keinen gemessenen Wert.
            float length = state?.SessionData?.TrackDefinition?.trackLength ?? 0;
            bool shortProjection = length > 0 && metres < length * .5f;
            provisional = estimate > 0 && Finite(estimate) && !(carried > 0 && shortProjection);
            if (provisional) { basis = Basis.Projected; return estimate; }
            provisional = carried > 0;
            if (provisional) basis = Basis.Carried;
            return provisional ? carried : -1;
        }

        public static FuelEstimate From(RaceDataContext ctx, int minimumMeasuredLaps = 2)
        {
            if (ctx == null || ctx.GameState == null || ctx.Memory == null) return null;
            var gs=ctx.GameState; var s=gs.SessionData;
            if (!gs.FuelData.FuelUseActive || !Finite(gs.FuelData.FuelLeft) || gs.FuelData.FuelLeft < 0 || s.SessionType!=SessionType.Race) return null;
            // Verbrauch ausgeschaltet (Tank steht still): keine Reichweite und kein Boxenfenster aus Training oder Quali hochrechnen.
            if (DataTruth.Current.State(SimChannel.Fuel) == ChannelState.Stale) return null;
            float perLap = Consumption(ctx.Memory, gs, out bool provisional, out int sampleCount);
            if ((!provisional && sampleCount < minimumMeasuredLaps) || !Finite(perLap) || perLap <= 0) return null;

            float remaining, referenceLap = float.NaN;
            bool estimated = s.SessionHasFixedTime;
            if (estimated)
            {
                var times = ctx.Memory.GetLaps().Where(l => !l.InPitLap && Finite(l.LapTime) &&
                    l.LapTime > 10 && l.LapTime < 3600).Reverse().Take(3).ToArray();
                // P2.2 (LMU 25.11., iRacing MX-5 28.11.): vor der ersten Rennrunde „die Restdistanz ist noch offen“, obwohl die Quali-Zeit
                // bekannt war. Dann zählt Robs beste Runde von heute (2 % Rennzuschlag), in Formation die volle Renndauer.
                float timeLeft = Finite(s.SessionTimeRemaining) && s.SessionTimeRemaining > 0 ? s.SessionTimeRemaining :
                    (s.SessionPhase == SessionPhase.Formation || s.SessionPhase == SessionPhase.Countdown || s.SessionPhase == SessionPhase.Gridwalk) &&
                    Finite(s.SessionTotalRunTime) && s.SessionTotalRunTime > 0 ? s.SessionTotalRunTime : -1;
                float today = times.Length == 0 ? SessionLapObserver.TodayBest(gs) : -1;
                if (timeLeft <= 0 || times.Length == 0 && !(today > 10 && today < 3600)) return null;
                float lap = times.Length > 0 ? times.Average(l => l.LapTime) : today * 1.02f;
                remaining = timeLeft / lap + 1;
                if (times.Length == 0) referenceLap = today;
            }
            else
            {
                if (s.SessionLapsRemaining <= 0 || s.SessionLapsRemaining >= 1000) return null;
                remaining = s.SessionLapsRemaining;
                float trackLength = s.TrackDefinition?.trackLength ?? 0;
                float trackDistance = gs.PositionAndMotionData.DistanceRoundTrack;
                if (Finite(trackLength) && trackLength > 0 && Finite(trackDistance) &&
                    trackDistance >= 0 && trackDistance < trackLength &&
                    s.OverallPosition == 1 && s.SessionPhase == SessionPhase.Green && !gs.PitData.InPitlane)
                {
                    // The mapped lap count follows the overall leader. Only our own track
                    // progress can refine that count when we are that leader.
                    remaining -= trackDistance / trackLength;
                }
            }
            bool crew = !provisional && Finite(ctx.CrewChiefAdditionalFuelNeeded) && Math.Abs(ctx.CrewChiefAdditionalFuelNeeded)<1000;
            return new FuelEstimate { PerLap=perLap, LapsRemaining=remaining, EstimatedFromTime=estimated,
                ProvisionalConsumption=provisional, ReferenceLap=referenceLap,
                AdditionalWithoutReserve=crew?ctx.CrewChiefAdditionalFuelNeeded:remaining*perLap-gs.FuelData.FuelLeft,
                ReserveLitres=perLap*FuelWatch.SafetyMarginLaps,
                Source=provisional && !(ctx.Memory.ProvisionalFuelPerLap(gs) > 0) && FuelCarry.For(gs) == perLap ? "Verbrauch aus Training und Quali dieser Strecke, im Rennen noch nicht gemessen" :
                    provisional ? "Vorläufige Schätzung aus Tankdifferenz und gefahrener Strecke" :
                    crew ? "Crew-Chief-Bedarfsrechnung ohne Reserve" : "Gemessener Verbrauch; Restdistanz bei Zeitrennen geschätzt" };
        }
        private static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        /// <summary>Kurzes Urteil für den regelmäßigen Spritbericht. Die ausführliche Warnung mit Sparziel kommt von FuelWatch.</summary>
        public string Verdict()
        {
            if (!Finite(PerLap) || PerLap <= 0 || !Finite(AdditionalWithoutReserve)) return null;
            if (AdditionalWithoutReserve + ReserveLitres <= 0)
                return EstimatedFromTime ? RadioLanguage.Get("fuel_watch.at_the_current_pace_that_gets")
                    : RadioLanguage.Get("fuel_watch.that_gets_us_to_the_finish");
            if (AdditionalWithoutReserve <= 0)
                return RadioLanguage.Get("fuel_watch.it_s_going_to_be_tight");
            return RadioLanguage.Get("fuel_watch.that_won_t_get_us_to");
        }
    }
    /// <summary>
    /// Feste Sprit-Warnung für Mik, ohne KI: Reicht der Tank laut gemessenem Verbrauch nicht bis ins Ziel,
    /// meldet sich Mik sofort mit Fehlmenge und Sparziel pro Runde. Wiederholt sich nur, wenn es deutlich
    /// schlimmer wird oder alle 5 Runden, und meldet einmal, wenn es wieder reicht.
    /// </summary>
    public class FuelWatch
    {
        public const float SafetyMarginLaps = 0.3f;

        private bool warned;
        private bool lastWarningWasProvisional;
        private bool lastWarningWasDeficit;
        private float lastWarnedDeficit;
        private int lastWarnedLap = -100;
        // Bathurst 17.11.: „könnte reichen“ und 15 s später „könnte knapp werden“. Eine vorläufige Hochrechnung gibt es
        // nur einmal; danach meldet sich Mik erst wieder mit gemessenem Verbrauch.
        private bool provisionalSpoken;

        public void Reset()
        {
            warned = false; provisionalSpoken = false;
            lastWarningWasProvisional = false;
            lastWarningWasDeficit = false;
            lastWarnedDeficit = 0;
            lastWarnedLap = -100;
        }

        /// <summary>
        /// Regelmäßig bei frischer Telemetrie aufrufen. Liefert den Funkspruch oder null.
        /// lapsRemaining = noch zu fahrende Runden inkl. der aktuellen (bei Zeitrennen geschätzt).
        /// </summary>
        public string Evaluate(int completedLaps, float fuelLeft, float perLap, float lapsRemaining, bool refuellingAllowed, bool estimatedFromTime,
            float additionalWithoutReserve = float.MaxValue, bool provisionalConsumption = false) =>
            Evaluate(completedLaps, fuelLeft, perLap, lapsRemaining, refuellingAllowed, estimatedFromTime, out _,
                additionalWithoutReserve, provisionalConsumption);

        internal string Evaluate(int completedLaps, float fuelLeft, float perLap, float lapsRemaining, bool refuellingAllowed, bool estimatedFromTime,
            out float savingTarget, float additionalWithoutReserve = float.MaxValue, bool provisionalConsumption = false)
        {
            savingTarget = -1;
            if (fuelLeft < 0 || perLap <= 0 || lapsRemaining <= 0 ||
                float.IsNaN(fuelLeft) || float.IsInfinity(fuelLeft) ||
                float.IsNaN(perLap) || float.IsInfinity(perLap) ||
                float.IsNaN(lapsRemaining) || float.IsInfinity(lapsRemaining))
            {
                return null;
            }
            float bareDeficit = additionalWithoutReserve != float.MaxValue && !float.IsNaN(additionalWithoutReserve) && !float.IsInfinity(additionalWithoutReserve)
                ? additionalWithoutReserve : lapsRemaining * perLap - fuelLeft;
            float deficit = bareDeficit + SafetyMarginLaps * perLap;
            if (deficit <= 0)
            {
                if (warned)
                {
                    if (provisionalConsumption) return null;
                    warned = false;
                    return RadioVariants.Pick("fuel-ok-again",
                        RadioLanguage.Get("fuel_watch.fuel_is_good_to_the_finish"),
                        RadioLanguage.Get("fuel_watch.all_clear_on_fuel_we_make"),
                        RadioLanguage.Get("fuel_watch.fuel_numbers_add_up_again_drive"),
                        RadioLanguage.Get("fuel_watch.good_news_fuel_is_enough_again"));
                }
                return null;
            }
            if (provisionalConsumption && provisionalSpoken) return null;
            bool worse = deficit > lastWarnedDeficit + perLap * 0.5f;
            bool confirmed = lastWarningWasProvisional && !provisionalConsumption;
            bool newDeficit = bareDeficit > 0 && !lastWarningWasDeficit;
            if (warned && !worse && !confirmed && !newDeficit && completedLaps - lastWarnedLap < 5)
            {
                return null;
            }
            warned = true;
            lastWarningWasProvisional = provisionalConsumption;
            lastWarningWasDeficit = bareDeficit > 0;
            lastWarnedDeficit = deficit;
            lastWarnedLap = completedLaps;

            if (provisionalConsumption) provisionalSpoken = true;
            if (provisionalConsumption)
                return bareDeficit > 0
                    ? RadioVariants.Pick("fuel-provisional-short",
                        RadioLanguage.Get("fuel_watch.first_estimate_fuel_could_get_tight"),
                        RadioLanguage.Get("fuel_watch.provisionally_fuel_looks_tight_it_gets"),
                        RadioLanguage.Get("fuel_watch.rough_estimate_fuel_might_not_quite"),
                        RadioLanguage.Get("fuel_watch.still_an_estimate_but_fuel_looks"))
                    : RadioVariants.Pick("fuel-provisional-reserve",
                        RadioLanguage.Get("fuel_watch.first_estimate_fuel_might_be_enough"),
                        RadioLanguage.Get("fuel_watch.provisionally_it_s_enough_just_a"),
                        RadioLanguage.Get("fuel_watch.rough_estimate_it_s_enough_but"),
                        RadioLanguage.Get("fuel_watch.still_estimated_to_the_finish_yes"));

            if (bareDeficit <= 0)
                return RadioLanguage.Format("fuel_watch.on_paper_the_fuel_reaches_the", Litres(deficit));

            float savePerLap = deficit / Math.Max(1f, lapsRemaining);
            string text = RadioLanguage.Format(
                estimatedFromTime ? "fuel_watch.short_on_current_numbers" : "fuel_watch.short_to_finish",
                Litres(bareDeficit));
            // mehr als ~8 % sparen ist kaum realistisch, dann lieber stoppen
            if (savePerLap <= perLap * 0.08f)
            {
                savingTarget = perLap - savePerLap;
                text += RadioLanguage.Format("fuel_watch.we_need_to_save_around_per", Litres(savePerLap));
            }
            else if (refuellingAllowed)
            {
                text += estimatedFromTime
                    ? RadioLanguage.Get("fuel_watch.expect_a_fuel_stop_the_remaining")
                    : RadioLanguage.Get("fuel_watch.saving_alone_won_t_do_it");
            }
            else
            {
                text += RadioLanguage.Get("fuel_watch.refuelling_isn_t_allowed_the_saving");
            }
            return text;
        }

        internal static string Litres(float litres)
        {
            string unit = RadioLanguage.Get("fuel_watch.litres");
            return litres < 1 ? RadioLanguage.Num(litres, "0.00") + unit : RadioLanguage.Num(litres, litres < 10 ? "0.0" : "0") + unit;
        }
    }
}
