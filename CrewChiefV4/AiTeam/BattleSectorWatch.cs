using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Angriffs- und Verteidigungspunkt im Zweikampf (Rob 18.11.2026: „das Renngeschehen kommentieren, mich pushen“).
    /// Wie ein Renningenieur vergleicht Ben die Sektorzeiten der letzten drei sauberen Runden mit dem direkten Gegner:
    /// Ist Rob gegen den Vordermann (bis 2,5 s) in einem Sektor klar schneller, sagt er, wo der Angriff liegt. Ist der
    /// Hintermann (bis 1,5 s) in einem Sektor klar schneller, sagt er, wo verteidigt werden muss. Nur gemessene Sektorzeiten
    /// beider Fahrer, mindestens 0,15 s Unterschied im Schnitt und in mindestens zwei von drei Runden in dieselbe Richtung.
    /// Je Gegner höchstens alle vier Runden, nicht in der letzten Runde.
    /// </summary>
    internal sealed class BattleSectorWatch
    {
        internal const float MinDelta = .15f, FrontWindow = 2.5f, RearWindow = 1.5f;
        private int session = int.MinValue, lastLap = -1, lastCallLap = -100, variant;
        private readonly Dictionary<string, int> saidLap = new Dictionary<string, int>();
        private ObservedRaceCall call;

        internal void Reset() { session = int.MinValue; lastLap = -1; lastCallLap = -100; saidLap.Clear(); call = null; }

        /// <summary>Sektor (0–2) mit dem größten Vorteil des Fahrers (ahead) bzw. des Gegners (!ahead) und dessen Betrag; -1 ohne klares Bild.</summary>
        internal static int DecisiveSector(IList<float[]> own, IList<float[]> rival, bool attack, out float delta)
        {
            delta = 0;
            if (own == null || rival == null || own.Count < 3 || rival.Count < 3) return -1;
            int best = -1;
            for (int k = 0; k < 3; k++)
            {
                double rivalAvg = rival.Average(l => l[k]);
                double d = own.Average(l => l[k]) - rivalAvg;        // negativ: Rob schneller
                double edge = attack ? -d : d;                         // Vorteil der Seite, die zählt
                int agree = own.Count(l => attack ? l[k] < rivalAvg : l[k] > rivalAvg);
                if (edge >= MinDelta && agree >= 2 && edge > delta) { delta = (float)edge; best = k; }
            }
            return best;
        }

        internal void Observe(GameStateData gs, RaceMind mind, AiRaceMemory memory, bool names, DateTime now)
        {
            if (gs == null || mind == null || memory == null) return;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (s.SessionPhase != SessionPhase.Green || mind.SampledLap == lastLap || mind.SampledLap < 2) return;
            lastLap = mind.SampledLap;
            if (call != null || s.CompletedLaps - lastCallLap < 2 || LapWatch.LapsLeft(s) == 1 || gs.PitData.InPitlane) return;
            var own = memory.GetLaps().Where(l => l.Valid && !l.InPitLap && l.SectorTimes != null && l.SectorTimes.Length == 3 &&
                l.SectorTimes.All(v => v > 1 && v < 3600)).Reverse().Take(3).Select(l => l.SectorTimes).ToList();
            // RaceRoom Hockenheim 23.11. (15 Minuten, ungültige Runden nach Tracklimits): drei saubere Runden kamen nie zusammen,
            // der Sektorvergleich zum Vordermann blieb stumm. Rob: „Sektorenvergleiche zum Vordermann.“ Ohne drei saubere Runden
            // vergleicht Ben die besten Sektorzeiten dieser Session aus dem Lagebild (beide Fahrer gemessen).
            if (own.Count < 3)
            {
                var view = Field.FieldService.Fresh(2);
                call = DecideBest(gs, view, mind.Front, true, names, now) ?? DecideBest(gs, view, mind.Rear, false, names, now);
            }
            else call = Decide(gs, mind.Front, true, own, names, now) ?? Decide(gs, mind.Rear, false, own, names, now);
            if (call != null) { lastCallLap = s.CompletedLaps; LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, call.Text, call.EventId); }
        }

        private ObservedRaceCall Decide(GameStateData gs, GapHistory history, bool ahead, List<float[]> own, bool names, DateTime now)
        {
            var s = gs.SessionData;
            if (history?.Id == null || history.Gaps.Count == 0) return null;
            if (ahead && s.ClassPosition <= 1) return null;
            var op = RaceDataTools.Neighbour(gs, ahead);
            if (op == null || op.InPits || OpponentStopLog.Key(op) != history.Id) return null;
            float gap = history.Gaps[history.Gaps.Count - 1];
            if (!(gap > 0) || gap > (ahead ? FrontWindow : RearWindow)) return null;
            if (saidLap.TryGetValue(history.Id, out int said) && s.CompletedLaps - said < 4) return null;
            var rival = (op.OpponentLapData ?? new List<LapData>()).Where(l => l.IsValid && !l.InLap && !l.OutLap && !l.hasMissingSectors &&
                l.SectorTimes != null && l.SectorTimes.Length == 3 && l.SectorTimes.All(v => v > 1 && v < 3600)).Reverse().Take(3).Select(l => l.SectorTimes).ToList();
            int sector = DecisiveSector(own, rival, ahead, out float delta);
            if (sector < 0) return null;
            saidLap[history.Id] = s.CompletedLaps;
            string name = names && op.CanUseName ? RadioPhraseCatalog.SafeRivalName(op.DriverRawName) : "";
            string text = ahead ? AttackText(name, sector + 1, delta, variant++) : DefendText(name, sector + 1, delta, variant++);
            string id = history.Id;
            return new ObservedRaceCall
            {
                Topic = "battle-sector", Text = text, Member = TeamMember.Ben, Priority = 3, Position = s.ClassPosition,
                SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(15),
                FieldNamesAllowed = name.Length > 0,
                Evidence = (ahead ? "attack" : "defend") + "_sector_" + (sector + 1) + "_avg_three_clean_laps_both_drivers_delta_" + delta.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                AdditionalValidity = live =>
                {
                    var next = RaceDataTools.Neighbour(live, ahead);
                    return next != null && !next.InPits && OpponentStopLog.Key(next) == id && !live.PitData.InPitlane && !live.FlagData.isLocalYellow;
                }
            };
        }

        /// <summary>Sektor (0–2) mit dem größten Vorteil aus den besten Sektorzeiten; -1 ohne klares Bild.</summary>
        internal static int DecisiveBestSector(float[] own, float[] rival, bool attack, out float delta)
        {
            delta = 0;
            if (own == null || rival == null || own.Length != 3 || rival.Length != 3) return -1;
            int best = -1;
            for (int k = 0; k < 3; k++)
            {
                if (!(own[k] > 1 && own[k] < 3600) || !(rival[k] > 1 && rival[k] < 3600)) return -1;
                float d = own[k] - rival[k];
                float edge = attack ? -d : d;
                if (edge >= MinDelta && edge < 5 && edge > delta) { delta = edge; best = k; }
            }
            return best;
        }

        private ObservedRaceCall DecideBest(GameStateData gs, Field.FieldView view, GapHistory history, bool ahead, bool names, DateTime now)
        {
            var s = gs.SessionData;
            if (view?.Player == null || history?.Id == null || history.Gaps.Count == 0) return null;
            if (ahead && s.ClassPosition <= 1) return null;
            var op = RaceDataTools.Neighbour(gs, ahead);
            if (op == null || op.InPits || OpponentStopLog.Key(op) != history.Id) return null;
            float gap = history.Gaps[history.Gaps.Count - 1];
            if (!(gap > 0) || gap > (ahead ? FrontWindow : RearWindow)) return null;
            if (saidLap.TryGetValue(history.Id, out int said) && s.CompletedLaps - said < 3) return null;
            var seen = view.ByName(op.DriverRawName);
            if (seen == null) return null;
            int sector = DecisiveBestSector(new[] { view.Player.BestS1, view.Player.BestS2, view.Player.BestS3 },
                new[] { seen.BestS1, seen.BestS2, seen.BestS3 }, ahead, out float delta);
            if (sector < 0) return null;
            saidLap[history.Id] = s.CompletedLaps;
            string name = names && op.CanUseName ? RadioPhraseCatalog.SafeRivalName(op.DriverRawName) : "";
            string text = ahead ? AttackText(name, sector + 1, delta, variant++) : DefendText(name, sector + 1, delta, variant++);
            string id = history.Id;
            return new ObservedRaceCall
            {
                Topic = "battle-sector", Text = text, Member = TeamMember.Ben, Priority = 3, Position = s.ClassPosition,
                SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(15),
                FieldNamesAllowed = name.Length > 0,
                Evidence = (ahead ? "attack" : "defend") + "_sector_" + (sector + 1) + "_session_best_sectors_both_drivers_delta_" + delta.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                AdditionalValidity = live =>
                {
                    var next = RaceDataTools.Neighbour(live, ahead);
                    return next != null && !next.InPits && OpponentStopLog.Key(next) == id && !live.PitData.InPitlane && !live.FlagData.isLocalYellow;
                }
            };
        }

        internal static string AttackText(string name, int sector, float delta, int variant)
        {
            string r = GapTrendWatch.Rate(delta), n = sector.ToString(RadioLanguage.Culture);
            string who = name.Length > 0 ? name : RadioLanguage.Get("backmarker_watch.the_car_ahead");
            string Who = name.Length > 0 ? name : RadioLanguage.Get("battle_sector_watch.the_car_ahead");
            switch (((variant % 5) + 5) % 5)
            {
                case 0: return RadioLanguage.Format("battle_sector_watch.attack_sector", n, r, who);
                case 1: return RadioLanguage.Format("battle_sector_watch.loses_to_you_in_sector_put", Who, r, n);
                case 2: return RadioLanguage.Format("battle_sector_watch.your_attack_point_is_sector_you", n, r);
                case 3: return RadioLanguage.Format("battle_sector_watch.sector_is_yours_quicker_set_up", n, r);
                default: return RadioLanguage.Format("battle_sector_watch.info_advantage_in_sector_over_stay", r, n, who);
            }
        }

        internal static string DefendText(string name, int sector, float delta, int variant)
        {
            string r = GapTrendWatch.Rate(delta), n = sector.ToString(RadioLanguage.Culture);
            string Who = name.Length > 0 ? name : RadioLanguage.Get("battle_sector_watch.the_car_behind");
            switch (((variant % 5) + 5) % 5)
            {
                case 0: return RadioLanguage.Format("battle_sector_watch.is_quicker_in_sector_keep_your", Who, r, n);
                case 1: return RadioLanguage.Format("battle_sector_watch.watch_sector_gains_there_good_exits", n, Lower(Who), r);
                case 2: return RadioLanguage.Format("battle_sector_watch.sector_is_where_you_defend_he", n, r);
                case 3: return RadioLanguage.Format("battle_sector_watch.closes_in_sector_a_lap_cover", Who, n, r);
                default: return RadioLanguage.Format("battle_sector_watch.info_behind_sector_is_his_strength", n, r);
            }
        }

        private static string Lower(string who) => who.Length > 0 && (who.StartsWith("Der ") || who.StartsWith("The ") || who.StartsWith("El ")) ? char.ToLower(who[0]) + who.Substring(1) : who;

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
