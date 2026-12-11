using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Haupt-Renningenieur liest das Feld (Rob 17.11.2026, Kern für AMS2, RaceRoom, LMU): Nach jeder Runde sucht Ben
    /// Erkenntnisse, die ein Mensch am Kommandostand sehen würde – nicht nur Abstände zum direkten Nachbarn.
    /// Grundsatz aus der Recherche: Lagebild → Urteil → Sprache. Mehrere Kandidaten werden bewertet, die spezifischste und
    /// wichtigste gewinnt; jede Art hat ihr eigenes Gedächtnis, damit nichts wiederholt wird. Nur gemessene Werte aus
    /// Crew Chiefs Zeitabständen und Rundenzeiten, die in allen drei Sims gleich gepflegt werden.
    ///
    /// Erkenntnisse:
    /// <list type="bullet">
    /// <item>Zweikampf vor dir: Die zwei Autos direkt vor Rob liegen höchstens eine Sekunde auseinander und Rob ist nah dran
    /// oder kommt näher – die beiden halten sich auf, das ist seine Chance.</item>
    /// <item>Schnellster im Feld: Robs letzte zwei Runden waren jeweils die schnellsten seiner Klasse.</item>
    /// <item>Freie Fahrt: vorn und hinten mindestens sechs Sekunden Luft, hinten wachsend – Gelegenheit, Reifen und Sprit zu schonen.</item>
    /// <item>Stopp-Bilanz: Autos vor Rob mit weniger Stopps oder Autos hinter ihm mit mehr Stopps. Ist der eigene Boxenverlust
    /// gemessen (<see cref="PitLossMeter"/>), sagt Ben, wer rechnerisch nach den Stopps vorn liegt – als Rechnung gekennzeichnet.</item>
    /// </list>
    /// </summary>
    internal sealed class RaceInsightWatch
    {
        internal const float BattleGap = 1.0f, ApproachGap = 5f, FreeAir = 6f;
        private readonly Random random;
        private int session = int.MinValue, lastInsightLap = -100, fastestStreak, lastFastestLap = -100, lastFreeAirLap = -100, lastTargetLap = -100, lastStopsLap = -100, spoken;
        private string lastStopsKey;
        private readonly Dictionary<string, int> lastBattleLap = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> lastVariant = new Dictionary<string, int>(StringComparer.Ordinal);
        private ObservedRaceCall call;
        /// <summary>Abstand zwischen zwei Gegnern; austauschbar für Tests.</summary>
        internal Func<OpponentData, OpponentData, float> Gap = GapBetween;
        /// <summary>Abstand zwischen Rob und einem Gegner derselben Runde; austauschbar für Tests.</summary>
        internal Func<GameStateData, OpponentData, float> GapToRob = GapToPlayer;

        internal RaceInsightWatch(int? seed = null) { random = seed.HasValue ? new Random(seed.Value) : new Random(); }

        internal void Reset()
        {
            session = int.MinValue; lastInsightLap = lastFastestLap = lastFreeAirLap = lastTargetLap = lastStopsLap = -100; fastestStreak = spoken = 0;
            lastStopsKey = null; lastBattleLap.Clear(); lastVariant.Clear(); call = null;
        }

        private int Variant(string group, int count)
        {
            int v = random.Next(count);
            if (count > 1 && lastVariant.TryGetValue(group, out int last) && v == last) v = (v + 1 + random.Next(count - 1)) % count;
            lastVariant[group] = v;
            return v;
        }

        private static bool SameClass(GameStateData gs, OpponentData o) =>
            o != null && (gs.carClass == null || o.CarClass == null || CarData.IsCarClassEqual(gs.carClass, o.CarClass, false));

        private static OpponentData AtClassPosition(GameStateData gs, int position) =>
            position < 1 ? null : gs.OpponentData.Values.FirstOrDefault(o => o != null && o.IsActive && o.ClassPosition == position && SameClass(gs, o));

        /// <summary>Abstand zwischen zwei Gegnern in Sekunden (gleiche Runde); -1 wenn nicht belegt.</summary>
        internal static float GapBetween(OpponentData front, OpponentData back)
        {
            try
            {
                if (front?.DeltaTime == null || back?.DeltaTime == null) return -1;
                var d = front.DeltaTime.GetAbsoluteTimeDeltaAllowingForLapDifferences(back.DeltaTime);
                return d.Item1 == 0 && d.Item2 > 0 && d.Item2 < 60 ? d.Item2 : -1;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>Abstand Rob ↔ Gegner in Sekunden (gleiche Runde, egal ob vor oder hinter Rob); -1 wenn nicht belegt.</summary>
        internal static float GapToPlayer(GameStateData gs, OpponentData o)
        {
            try
            {
                var me = gs?.SessionData.DeltaTime;
                if (me == null || o?.DeltaTime == null) return -1;
                bool ahead = o.ClassPosition > 0 && o.ClassPosition < gs.SessionData.ClassPosition;
                var d = ahead ? o.DeltaTime.GetAbsoluteTimeDeltaAllowingForLapDifferences(me) : me.GetAbsoluteTimeDeltaAllowingForLapDifferences(o.DeltaTime);
                return d.Item1 == 0 && d.Item2 > 0 && d.Item2 < 300 ? d.Item2 : -1;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>Gegner, deren Stopp-Bilanz von Robs abweicht: vor ihm mit weniger Stopps, hinter ihm mit mehr – nächstgelegene zuerst.</summary>
        internal List<KeyValuePair<OpponentData, float>> StopDifference(GameStateData gs, bool ahead, float pitLoss)
        {
            var s = gs.SessionData;
            int mine = gs.PitData.NumPitStops;
            float reach = pitLoss > 0 ? pitLoss + 10 : 30;
            return gs.OpponentData.Values
                .Where(o => o != null && o.IsActive && !o.InPits && SameClass(gs, o) && o.ClassPosition > 0 &&
                    (ahead ? o.ClassPosition < s.ClassPosition && o.NumPitStops < mine : o.ClassPosition > s.ClassPosition && o.NumPitStops > mine))
                .Select(o => new KeyValuePair<OpponentData, float>(o, GapToRob(gs, o)))
                .Where(p => p.Value > 0 && p.Value <= reach)
                .OrderBy(p => p.Value).Take(3).ToList();
        }

        private static string Name(OpponentData o, bool names) => names && o != null && o.CanUseName ? RadioPhraseCatalog.SafeRivalName(o.DriverRawName) : null;

        /// <summary>Nach jeder abgeschlossenen Rennrunde aufrufen.</summary>
        internal void Observe(GameStateData gs, RaceSituation mind, string driver, bool names, DateTime now, bool lapCompleted, float pitLoss = -1)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (call != null && (call.DeliveryStartedUtc != DateTime.MinValue || !call.IsValid(gs, now)))
            {
                if (call.DeliveryStartedUtc != DateTime.MinValue) spoken++;
                call = null;
            }
            if (!lapCompleted || s.SessionType != SessionType.Race || s.SessionPhase != SessionPhase.Green || gs.PitData.InPitlane) return;
            int lap = s.CompletedLaps;
            UpdateFastest(gs, lap);
            Publish(gs, s, lap, names, pitLoss);
            if (call != null || lap < 2 || lap - lastInsightLap < 2) return;
            string n = spoken % 2 == 0 ? driver : null;

            // 1. Zweikampf vor dir – am spezifischsten, darum zuerst.
            var a = AtClassPosition(gs, s.ClassPosition - 1);
            var b = AtClassPosition(gs, s.ClassPosition - 2);
            float toA = s.TimeDeltaFront;
            if (a != null && b != null && !a.InPits && !b.InPits && toA > 0 && toA <= ApproachGap)
            {
                float between = Gap(b, a);
                bool closing = mind != null && mind.FrontRate >= GapTrendWatch.MinRate;
                string key = (a.DriverRawName ?? "a") + "|" + (b.DriverRawName ?? "b");
                if (between > 0 && between <= BattleGap && (closing || toA <= 2f) &&
                    (!lastBattleLap.TryGetValue(key, out int last) || lap - last >= 5))
                {
                    lastBattleLap[key] = lap;
                    Offer(gs, now, lap, "insight-battle-ahead",
                        BattleAhead(n, Name(b, names), Name(a, names), between, toA, closing ? mind.FrontRate : 0, Variant("battle", 4)),
                        "two_cars_ahead_within_one_second_and_rob_close_or_closing", 4);
                    return;
                }
            }

            // 2. Podium oder Führung in Reichweite: der Vordermann liegt auf Platz 3 oder 1, höchstens drei Sekunden weg und Rob kommt näher.
            int target = s.ClassPosition - 1;
            if ((target == 3 || target == 1) && toA > 0 && toA <= 3f && (mind == null || mind.FrontRate >= GapTrendWatch.MinRate || toA <= 1.5f) &&
                lap - lastTargetLap >= 6)
            {
                lastTargetLap = lap;
                Offer(gs, now, lap, "insight-target", TargetText(n, target, toA, mind != null && mind.FrontRate >= GapTrendWatch.MinRate ? mind.FrontRate : 0, Variant("target", 3)),
                    "car_ahead_holds_podium_or_lead_within_three_seconds", 4);
                return;
            }

            // 3. Stopp-Bilanz: Wer vor Rob hat noch weniger gestoppt, wer hinter ihm schon öfter? Mit gemessenem Boxenverlust
            //    rechnet Ben aus, wie es nach den Stopps aussieht – ausdrücklich als Rechnung.
            if (StopsInsight(gs, now, lap, n, names, pitLoss)) return;

            // 4. Schnellster der Klasse zwei Runden in Folge.
            if (fastestStreak >= 2 && lap - lastFastestLap >= 8)
            {
                lastFastestLap = lap;
                Offer(gs, now, lap, "insight-fastest", Fastest(n, fastestStreak, Variant("fastest", 4)), "rob_last_laps_fastest_in_class", 3);
                return;
            }

            // 5. Freie Fahrt mitten im Rennen.
            float ahead = s.TimeDeltaFront, behind = s.TimeDeltaBehind;
            bool middle = mind == null || mind.Phase == RacePhase.Middle;
            bool pullingAway = mind == null || mind.RearRate <= 0;
            if (middle && lap - lastFreeAirLap >= 15 && (ahead <= 0 || ahead >= FreeAir) && behind >= FreeAir && pullingAway && s.ClassPosition > 0)
            {
                lastFreeAirLap = lap;
                Offer(gs, now, lap, "insight-free-air", FreeAirText(n, ahead, behind, Variant("free", 4)), "gaps_both_ways_at_least_six_seconds", 2);
            }
        }

        private static Newtonsoft.Json.Linq.JObject latest;
        private static int latestSession = int.MinValue;

        /// <summary>Feld-Erkenntnisse der letzten Runde für Sprachfragen („Wie läuft's?“); null ohne aktuelle Daten.</summary>
        internal static Newtonsoft.Json.Linq.JObject Latest(int sessionId) =>
            System.Threading.Volatile.Read(ref latestSession) == sessionId ? System.Threading.Volatile.Read(ref latest) : null;

        private bool StopsInsight(GameStateData gs, DateTime now, int lap, string n, bool names, float pitLoss)
        {
            if (lap < 3 || gs.PitData.OnOutLap || gs.PitData.OnInLap) return false;
            var ahead = StopDifference(gs, true, pitLoss);
            var behind = ahead.Count == 0 ? StopDifference(gs, false, pitLoss) : new List<KeyValuePair<OpponentData, float>>();
            var list = ahead.Count > 0 ? ahead : behind;
            if (list.Count == 0) return false;
            string key = (ahead.Count > 0 ? "a:" : "b:") + string.Join("|", list.Select(p => (p.Key.DriverRawName ?? "?") + "#" + p.Key.NumPitStops).OrderBy(x => x, StringComparer.Ordinal)) + "/" + gs.PitData.NumPitStops;
            if (key == lastStopsKey ? lap - lastStopsLap < 12 : lap - lastStopsLap < 4) return false;
            lastStopsKey = key; lastStopsLap = lap;
            var who = list.Select(p => Name(p.Key, names) ?? "P" + p.Key.ClassPosition).ToList();
            // Rechnerisch: Liegt der Abstand unter dem Boxenverlust, dreht sich die Reihenfolge nach dem fehlenden Stopp.
            var turned = pitLoss > 0 ? list.Where(p => p.Value < pitLoss - 1.5f).Select(p => Name(p.Key, names) ?? "P" + p.Key.ClassPosition).ToList() : null;
            int variant = Variant(ahead.Count > 0 ? "stops-ahead" : "stops-behind", 3);
            string text = ahead.Count > 0 ? StopsAheadText(n, who, turned, pitLoss, variant) : StopsBehindText(n, who, turned, pitLoss, variant);
            Offer(gs, now, lap, ahead.Count > 0 ? "insight-stops-ahead" : "insight-stops-behind", text,
                (ahead.Count > 0 ? "class_rivals_ahead_with_fewer_stops" : "class_rivals_behind_with_more_stops") + (pitLoss > 0 ? "_and_measured_pit_loss" : ""), 3);
            return true;
        }

        private void Publish(GameStateData gs, SessionData s, int lap, bool names, float pitLoss)
        {
            var o = new Newtonsoft.Json.Linq.JObject { ["runde"] = lap, ["schnellste_klassenrunden_in_folge"] = fastestStreak };
            var a = AtClassPosition(gs, s.ClassPosition - 1);
            var b = AtClassPosition(gs, s.ClassPosition - 2);
            if (a != null && b != null && !a.InPits && !b.InPits)
            {
                float between = Gap(b, a);
                if (between > 0)
                    o["zweikampf_vor_dir"] = new Newtonsoft.Json.Linq.JObject
                    {
                        ["vorne"] = Name(b, names) ?? "P" + b.ClassPosition, ["dahinter"] = Name(a, names) ?? "P" + a.ClassPosition,
                        ["abstand_zwischen_beiden_s"] = Math.Round(between, 2), ["dein_abstand_s"] = s.TimeDeltaFront > 0 ? (Newtonsoft.Json.Linq.JToken)Math.Round(s.TimeDeltaFront, 2) : null,
                        ["echter_zweikampf"] = between <= BattleGap
                    };
            }
            if ((s.ClassPosition - 1 == 3 || s.ClassPosition - 1 == 1) && s.TimeDeltaFront > 0)
                o[s.ClassPosition - 1 == 1 ? "abstand_zur_fuehrung_s" : "abstand_zum_podium_s"] = Math.Round(s.TimeDeltaFront, 2);
            o["freie_fahrt"] = (s.TimeDeltaFront <= 0 || s.TimeDeltaFront >= FreeAir) && s.TimeDeltaBehind >= FreeAir;
            o["eigene_stopps"] = gs.PitData.NumPitStops;
            if (pitLoss > 0) o["gemessener_boxenverlust_s"] = Math.Round(pitLoss, 1);
            Newtonsoft.Json.Linq.JArray Stops(List<KeyValuePair<OpponentData, float>> l) => new Newtonsoft.Json.Linq.JArray(l.Select(p => new Newtonsoft.Json.Linq.JObject
            {
                ["fahrer"] = Name(p.Key, names) ?? "P" + p.Key.ClassPosition, ["stopps"] = p.Key.NumPitStops, ["abstand_s"] = Math.Round(p.Value, 1),
                ["nach_stopp_rechnerisch_getauscht"] = pitLoss > 0 ? (Newtonsoft.Json.Linq.JToken)(p.Value < pitLoss - 1.5f) : null
            }));
            var fewer = StopDifference(gs, true, pitLoss); var more = StopDifference(gs, false, pitLoss);
            if (fewer.Count > 0) o["vor_dir_mit_weniger_stopps"] = Stops(fewer);
            if (more.Count > 0) o["hinter_dir_mit_mehr_stopps"] = Stops(more);
            o["hinweis"] = "Gemessene Abstände und Rundenzeiten der letzten Runde; ein Zweikampf gilt ab höchstens 1 s zwischen den beiden. " +
                "Getauscht nach Stopp ist eine Rechnung mit Robs gemessenem Boxenverlust inklusive Standzeit, keine Gewissheit.";
            System.Threading.Volatile.Write(ref latest, o);
            System.Threading.Volatile.Write(ref latestSession, s.SessionId);
        }

        private void UpdateFastest(GameStateData gs, int lap)
        {
            float mine = gs.SessionData.LapTimePrevious;
            if (!(mine > 1) || !gs.SessionData.PreviousLapWasValid) { fastestStreak = 0; return; }
            var rivals = gs.OpponentData.Values.Where(o => o != null && o.IsActive && SameClass(gs, o) && o.LastLapTime > 1 && o.LastLapTime < 3600 && o.LastLapValid).Select(o => o.LastLapTime).ToList();
            if (rivals.Count < 3) { fastestStreak = 0; return; } // allein auf der Strecke ist „Schnellster“ keine Aussage
            fastestStreak = mine < rivals.Min() ? fastestStreak + 1 : 0;
        }

        private void Offer(GameStateData gs, DateTime now, int lap, string topic, string text, string evidence, int priority)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            lastInsightLap = lap;
            call = new ObservedRaceCall
            {
                Topic = topic, Text = text.Trim(), Evidence = evidence, Member = TeamMember.Ben, Priority = priority, Position = -1,
                SessionId = gs.SessionData.SessionId, SessionType = gs.SessionData.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(35),
                AdditionalValidity = live => !live.PitData.InPitlane && !live.FlagData.isLocalYellow
            };
            LiveDiagnostics.Decision(topic, "detected", evidence, call.Text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) return null;
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }

        // ---------- Sprache (DE/EN/ES, selbst formuliert) ----------

        private static string Sec(float v) => GermanRadioText.Interval(v);

        internal static string BattleAhead(string driver, string first, string second, float between, float toSecond, float rate, int variant)
        {
            string n = string.IsNullOrWhiteSpace(driver) ? null : driver;
            string pair = first != null && second != null ? first + RadioLanguage.Get("top_speed_watch.and") + second
                : RadioLanguage.Get("race_insight_watch.the_two_cars");
            string Pair() => char.ToUpper(pair[0], RadioLanguage.Culture) + pair.Substring(1);
            string closing = rate > 0 ? RadioLanguage.Format("race_insight_watch.you_re_gaining_a_lap", GapTrendWatch.Rate(rate)) : "";
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return n != null
                    ? RadioLanguage.Format("race_insight_watch.battle_ahead_v0_named", n, pair, Sec(between), closing)
                    : RadioLanguage.Format("race_insight_watch.battle_ahead_v0_unnamed", pair, Pair(), Sec(between), closing);
                case 1: return RadioLanguage.Format("race_insight_watch.are_in_a_battle_apart_you", Pair(), Sec(between), Sec(toSecond), closing);
                case 2: return RadioLanguage.Format("race_insight_watch.there_s_a_fight_up_ahead", pair, Sec(between), closing);
                default: return RadioLanguage.Format("race_insight_watch.eyes_open_are_locked_together_if", (n != null ? ", " + n : ""), pair, closing);
            }
        }

        internal static string TargetText(string driver, int target, float gap, float rate, int variant)
        {
            string n = string.IsNullOrWhiteSpace(driver) ? null : driver;
            bool lead = target == 1;
            string what = lead ? RadioLanguage.Get("race_insight_watch.the_lead") : RadioLanguage.Get("race_insight_watch.the_podium");
            string What = char.ToUpper(what[0], RadioLanguage.Culture) + what.Substring(1);
            string closing = rate > 0 ? RadioLanguage.Format("race_insight_watch.and_you_re_gaining_a_lap", GapTrendWatch.Rate(rate)) : "";
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return RadioLanguage.Format("race_insight_watch.target_v0", What, Sec(gap), closing, n != null ? ", " + n : "");
                case 1: return RadioLanguage.Format(lead ? "race_insight_watch.target_v1_lead" : "race_insight_watch.target_v1_podium", n != null ? n + ", " : "", Sec(gap), closing);
                case 3: return RadioLanguage.Format(lead ? "race_insight_watch.target_v3_lead" : "race_insight_watch.target_v3_podium", n != null ? n + ", " : "", Sec(gap), closing);
                default: return RadioLanguage.Format("race_insight_watch.target_default", what, What, Sec(gap), closing);
            }
        }

        internal static string Fastest(string driver, int laps, int variant)
        {
            string n = string.IsNullOrWhiteSpace(driver) ? null : driver;
            string l = laps.ToString(RadioLanguage.Culture);
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return n != null
                    ? RadioLanguage.Format("race_insight_watch.fastest_v0_named", n, l)
                    : RadioLanguage.Format("race_insight_watch.fastest_v0_unnamed", l);
                case 1: return RadioLanguage.Format("race_insight_watch.nobody_in_your_class_is_quicker", l);
                case 2: return RadioLanguage.Format("race_insight_watch.best_pace_in_the_field_fastest", (n != null ? ", " + n : ""), l);
                default: return RadioLanguage.Format("race_insight_watch.the_pace_is_right_fastest_in", l);
            }
        }

        /// <summary>„A“, „A und B“, „A, B und C“ in der Funksprache.</summary>
        internal static string List(IList<string> names)
        {
            if (names == null || names.Count == 0) return "";
            if (names.Count == 1) return names[0];
            return string.Join(", ", names.Take(names.Count - 1)) + RadioLanguage.Get("top_speed_watch.and") + names[names.Count - 1];
        }

        internal static string StopsAheadText(string driver, IList<string> who, IList<string> turned, float pitLoss, int variant)
        {
            string n = string.IsNullOrWhiteSpace(driver) ? null : driver;
            bool many = who.Count > 1;
            string list = List(who), l = pitLoss > 0 ? Sec(pitLoss) : null;
            string calc = "";
            if (pitLoss > 0 && turned != null)
                calc = turned.Count == 0
                    ? RadioLanguage.Format("race_insight_watch.but_the_margin_is_bigger_than", l)
                    : RadioLanguage.Format("race_insight_watch.with_our_measured_pit_loss_of", l, List(turned));
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return RadioLanguage.Format(many ? "race_insight_watch.stops_ahead_v0_plural" : "race_insight_watch.stops_ahead_v0_single", n != null ? ", " + n : "", list, calc);
                case 1: return RadioLanguage.Format(many ? "race_insight_watch.stops_ahead_v1_plural" : "race_insight_watch.stops_ahead_v1_single", list, calc);
                case 3: return RadioLanguage.Format(many ? "race_insight_watch.stops_ahead_v3_plural" : "race_insight_watch.stops_ahead_v3_single", n != null ? ", " + n : "", list, calc);
                default: return RadioLanguage.Format("race_insight_watch.stop_count_you_ve_been_in", list, calc);
            }
        }

        internal static string StopsBehindText(string driver, IList<string> who, IList<string> turned, float pitLoss, int variant)
        {
            string n = string.IsNullOrWhiteSpace(driver) ? null : driver;
            bool many = who.Count > 1;
            string list = List(who), l = pitLoss > 0 ? Sec(pitLoss) : null;
            string calc = "";
            if (pitLoss > 0 && turned != null)
                calc = turned.Count == 0
                    ? RadioLanguage.Format("race_insight_watch.your_cushion_is_bigger_than_our", l)
                    : RadioLanguage.Format("race_insight_watch.with_about_of_pit_loss_would", l, List(turned));
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return RadioLanguage.Format(many ? "race_insight_watch.stops_behind_v0_plural" : "race_insight_watch.stops_behind_v0_single", n != null ? ", " + n : "", list, calc);
                case 1: return RadioLanguage.Format(many ? "race_insight_watch.stops_behind_v1_plural" : "race_insight_watch.stops_behind_v1_single", list, calc);
                case 3: return RadioLanguage.Format(many ? "race_insight_watch.stops_behind_v3_plural" : "race_insight_watch.stops_behind_v3_single", n != null ? ", " + n : "", list, calc);
                default: return RadioLanguage.Format(many ? "race_insight_watch.stops_behind_default_plural" : "race_insight_watch.stops_behind_default_single", list, calc);
            }
        }

        internal static string FreeAirText(string driver, float ahead, float behind, int variant)
        {
            string n = string.IsNullOrWhiteSpace(driver) ? null : driver;
            string front = ahead > 0 ? RadioLanguage.Format("race_insight_watch.ahead", Sec(ahead)) : "";
            string rear = RadioLanguage.Format("focus_brief_watch.behind", Sec(behind));
            string gaps = front + rear;
            string Gaps() => char.ToUpper(gaps[0], RadioLanguage.Culture) + gaps.Substring(1);
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return n != null
                    ? RadioLanguage.Format("race_insight_watch.free_air_v0_named", n, gaps)
                    : RadioLanguage.Format("race_insight_watch.free_air_v0_unnamed", gaps);
                case 1: return RadioLanguage.Format("race_insight_watch.clear_track_clean_laps_no_risks", Gaps());
                case 2: return RadioLanguage.Format("race_insight_watch.quiet_phase_use_it_to_settle", gaps);
                default: return RadioLanguage.Format("race_insight_watch.plenty_of_space_around_you_consistent", gaps);
            }
        }
    }
}
