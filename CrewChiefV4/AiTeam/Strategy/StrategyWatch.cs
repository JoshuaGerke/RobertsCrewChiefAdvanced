using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.GameState;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam.Strategy
{
    /// <summary>
    /// Strategie im Funk (Testkanal B): An jeder Ziellinie im Rennen rechnet die Crew das Strategiebild neu. Gesprochen wird nur,
    /// wenn sich die Lage ändert, nicht jede Runde:
    ///  - Ben: der Plan steht oder kippt (durchfahren, Energie sparen, Reifen schonen, ein Stopp mit Fenster, zwei Stopps,
    ///    Pflichtstopp), das Boxenfenster öffnet sich, und die letzte Runde im Fenster, wenn Sprit oder Energie hart begrenzen.
    ///  - Mik: das eigene Tempo baut über mehrere saubere Runden messbar ab.
    /// Ein Plan muss zwei Linien in Folge gleich bleiben, bevor Ben ihn sagt, damit eine Verkehrsrunde ihn nicht kippen lässt.
    /// Der reine Spritmangel bleibt bei der festen Sprit-Warnung; hier kommt er nur im Plan mit Fenster vor.
    /// </summary>
    internal sealed class StrategyWatch
    {
        private static readonly object latestGate = new object();
        private static StrategyPicture latest;
        private static int latestSession = int.MinValue;
        private static DateTime latestUtc = DateTime.MinValue;

        private int session = int.MinValue, lastCallLap = -100, lastFadeLap = -100, stopsAtOpen = -1, lastWindowLastSpoken = -1, stableCount;
        private string spokenPlan, candidatePlan;
        private ObservedRaceCall call;
        private Action commit;

        internal DateTime LastPaceFadeUtc { get; private set; } = DateTime.MinValue;

        internal void Reset()
        {
            session = int.MinValue; lastCallLap = lastFadeLap = -100; stopsAtOpen = lastWindowLastSpoken = -1; stableCount = 0;
            spokenPlan = candidatePlan = null; call = null; commit = null; LastPaceFadeUtc = DateTime.MinValue;
        }

        internal static void Publish(StrategyPicture p, int sessionId, DateTime now)
        {
            lock (latestGate) { latest = p; latestSession = sessionId; latestUtc = now; }
        }

        internal static void ClearLatest() { lock (latestGate) { latest = null; latestSession = int.MinValue; } }

        /// <summary>Das zuletzt gerechnete Strategiebild dieser Session als Werkzeugantwort, höchstens 5 Minuten alt.</summary>
        internal static JObject Latest(int sessionId, DateTime now)
        {
            lock (latestGate)
            {
                if (latest == null || latestSession != sessionId || now < latestUtc || now - latestUtc > TimeSpan.FromMinutes(5)) return null;
                var o = latest.ToJson();
                o["gerechnet_vor_s"] = Math.Round((now - latestUtc).TotalSeconds, 0);
                return o;
            }
        }

        // ---------- Eingaben aus der laufenden Session ----------

        internal static StrategyInput FromContext(RaceDataContext ctx)
        {
            var gs = ctx?.GameState;
            if (gs == null) return null;
            var s = gs.SessionData;
            var i = new StrategyInput { Lap = s.CompletedLaps, RefuelAllowed = gs.PitData.IsRefuellingAllowed, StopsMade = gs.PitData.NumPitStops,
                MandatoryStopPending = gs.PitData.HasMandatoryPitStop && !gs.PitData.MandatoryPitStopCompleted };
            var estimate = FuelEstimate.From(ctx);
            if (estimate != null)
            {
                i.LapsToGo = estimate.LapsRemaining;
                i.LapsToGoEstimated = estimate.EstimatedFromTime;
                i.FuelPerLap = estimate.PerLap;
                i.FuelProvisional = estimate.ProvisionalConsumption;
            }
            else
            {
                int left = LapWatch.LapsLeft(s);
                if (left > 0) { i.LapsToGo = left; i.LapsToGoEstimated = s.SessionHasFixedTime; }
            }
            if (gs.FuelData.FuelUseActive)
            {
                i.FuelLeft = gs.FuelData.FuelLeft;
                i.FuelCapacity = gs.FuelData.FuelCapacity;
            }
            var laps = ctx.Memory?.GetLaps() ?? new List<LapRecord>();
            var fuel = laps.Where(l => !l.InPitLap && l.Valid && l.FuelUsed > 0 && l.FuelUsed < 1000).Reverse().Take(5).Select(l => (double)l.FuelUsed).ToList();
            if (fuel.Count >= 2) i.FuelPerLapMeasured = StrategyPicture.Median(fuel);

            var energy = VirtualEnergyWatch.Current;
            if (energy != null && energy.Level >= 0 && energy.PerLap > 0) { i.EnergyLeft = energy.Level; i.EnergyPerLap = energy.PerLap; }

            var t = gs.TyreData;
            if (t.TyreWearActive && DataTruth.Current.MaySpeakAsCurrent(SimChannel.TyreWear) && ctx.Memory != null)
            {
                i.Wear = new[] { t.FrontLeftPercentWear, t.FrontRightPercentWear, t.RearLeftPercentWear, t.RearRightPercentWear };
                i.WearPerLap = ctx.Memory.WearRates(5, out var median, out _, out int samples) && samples >= 2 ? median : ctx.Memory.AverageWearPerLap(3);
                i.WearCalibrated = TyreWearAdvisor.Calibrated(Game.gameType);
            }
            i.StintLaps = StintLaps(laps);
            if (ctx.PitLossSeconds > 0) i.PitLoss = ctx.PitLossSeconds;
            return i;
        }

        /// <summary>Saubere Runden seit dem letzten Boxenbesuch, ohne die erste Rennrunde.</summary>
        internal static List<KeyValuePair<int, double>> StintLaps(IList<LapRecord> laps)
        {
            var result = new List<KeyValuePair<int, double>>();
            if (laps == null) return result;
            for (int k = laps.Count - 1; k >= 0 && result.Count < 12; k--)
            {
                var l = laps[k];
                if (l.InPitLap) break;
                if (!l.Valid || l.LapNumber <= 1 || l.LapTime < 10 || l.LapTime > 3600) continue;
                result.Add(new KeyValuePair<int, double>(l.LapNumber, l.LapTime));
            }
            result.Reverse();
            return result;
        }

        // ---------- Beobachten und Funk ----------

        internal void Observe(RaceDataContext ctx, bool lapCompleted, DateTime now)
        {
            var gs = ctx?.GameState;
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (!lapCompleted || s.SessionType != SessionType.Race || s.SessionPhase != SessionPhase.Green) return;
            StrategyPicture p;
            try { p = StrategyPicture.Compute(FromContext(ctx)); }
            catch (Exception e) { LiveDiagnostics.Decision("strategy-picture", "error", e.GetType().Name); return; }
            Publish(p, s.SessionId, now);
            if (LiveDiagnostics.Enabled)
                LiveDiagnostics.Emit("strategy.picture", LiveDiagnostics.Data("lap", p.Lap, "plan", p.Plan, "reason", p.PlanReason, "limit", p.Limit,
                    "range_laps", Round(p.RangeLaps), "laps_to_go", Round(p.LapsToGo), "fuel_checked", p.FuelChecked,
                    "window_first", p.WindowFirstLap, "window_last", p.WindowLastLap, "pace_trend", p.PaceTrend, "pace_slope", Round(p.PaceSlope)));
            if (gs.PitData.InPitlane || s.CompletedLaps < 2) return;
            if (!(p.LapsToGo > 1.5)) return; // letzte Runde: nichts mehr zu planen

            if (p.Plan == candidatePlan) stableCount++; else { candidatePlan = p.Plan; stableCount = 1; }
            int stops = gs.PitData.NumPitStops;
            if (stopsAtOpen >= 0 && stops != stopsAtOpen) { stopsAtOpen = -1; lastWindowLastSpoken = -1; }

            string topic = null, text = null, evidence = null;
            TeamMember member = TeamMember.Ben;
            int priority = 4;
            Action onSpoken = null;
            bool stopPlan = p.Plan == "ein_stopp" || p.Plan == "zwei_stopps" || p.Plan == "pflichtstopp";

            if (stopPlan && p.HardLimit && p.WindowLastLap == p.Lap + 1 && lastWindowLastSpoken != p.WindowLastLap)
            {
                topic = "strategy-window-last"; priority = 6;
                text = StrategyRadio.WindowLast(p);
                evidence = "measured_range_ends_this_lap;limit=" + p.Limit;
                int last = p.WindowLastLap;
                onSpoken = () => { lastWindowLastSpoken = last; };
            }
            else if ((p.Plan == "ein_stopp" || p.Plan == "pflichtstopp") && p.WindowKnown && p.WindowFirstLap <= p.Lap + 1 && p.WindowLastLap > p.Lap + 1 &&
                stopsAtOpen < 0 && s.CompletedLaps - lastCallLap >= 1)
            {
                topic = "strategy-window-open";
                text = StrategyRadio.WindowOpen(p);
                evidence = "one_stop_reaches_finish_from_now;window=" + p.WindowFirstLap + "-" + p.WindowLastLap;
                onSpoken = () => { stopsAtOpen = stops; spokenPlan = p.Plan; };
            }
            else if (stableCount >= 2 && p.Plan != spokenPlan && WorthSaying(p, spokenPlan) && s.CompletedLaps - lastCallLap >= 2)
            {
                topic = "strategy-plan";
                text = StrategyRadio.Plan(p, spokenPlan);
                evidence = "plan_stable_two_lines;plan=" + p.Plan + ";limit=" + p.Limit;
                string plan = p.Plan;
                onSpoken = () => { spokenPlan = plan; };
            }
            else if (p.PaceTrend == "baut_ab" && p.PaceLaps >= 5 && s.CompletedLaps - lastFadeLap >= 6 && s.CompletedLaps - lastCallLap >= 1)
            {
                topic = "strategy-pace-fade"; member = TeamMember.Mik; priority = 3;
                text = StrategyRadio.PaceFade(p);
                evidence = "theil_sen_slope_clean_stint_laps;slope=" + Round(p.PaceSlope) + ";laps=" + p.PaceLaps;
                onSpoken = () => { lastFadeLap = s.CompletedLaps; LastPaceFadeUtc = DateTime.UtcNow; };
            }
            if (topic == null || text == null) return;
            int lap = s.CompletedLaps;
            var spoken = onSpoken;
            commit = () => { lastCallLap = lap; spoken?.Invoke(); };
            call = new ObservedRaceCall
            {
                Topic = topic, Text = text, Evidence = evidence, Member = member, Priority = priority, Position = -1,
                SessionId = s.SessionId, SessionType = s.SessionType, CompletedLaps = lap, DetectedUtc = now, ExpiresUtc = now.AddSeconds(40),
                AdditionalValidity = live => !live.PitData.InPitlane
            };
            LiveDiagnostics.Decision(topic, "detected", evidence, text, call.EventId);
        }

        /// <summary>Ein neuer Plan ist nur dann eine Meldung wert, wenn er etwas zu tun oder eine Entwarnung bedeutet.</summary>
        internal static bool WorthSaying(StrategyPicture p, string previous)
        {
            switch (p.Plan)
            {
                case "ein_stopp": return p.WindowKnown || p.WindowLastLap > 0;
                case "zwei_stopps": return p.WindowLastLap > 0;
                case "pflichtstopp": return p.WindowLastLap > 0;
                case "sparen": return p.PlanReason == "energie" && !double.IsNaN(p.EnergyTargetPerLap); // reiner Spritmangel: feste Sprit-Warnung
                case "reifen_schonen": return !double.IsNaN(p.TyreLaps);
                case "durchfahren":
                    // Entwarnung nach einem Stopp-Plan, sonst nur bei knapper Reserve.
                    return previous != null && previous != "durchfahren" || !double.IsNaN(p.Margin) && p.Margin < 3;
                default: return false;
            }
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled, bool mikEnabled)
        {
            if (call != null && call.DeliveryStartedUtc != DateTime.MinValue)
            {
                commit?.Invoke();
                commit = null;
                call = null;
                return null;
            }
            if (call != null && !call.IsValid(gs, now)) { call = null; commit = null; }
            if (busy || call == null) return null;
            if (call.Member == TeamMember.Mik ? !mikEnabled : !benEnabled) return null;
            return call.TryReserve(now) ? call : null;
        }

        private static double Round(double v) => double.IsNaN(v) || double.IsInfinity(v) ? double.NaN : Math.Round(v, 3);
    }

    /// <summary>Die Sätze zum Strategiebild, je Anlass mindestens vier Formulierungen in Deutsch, Englisch und Spanisch.</summary>
    internal static class StrategyRadio
    {
        private static string Laps(double v) => RadioLanguage.Num(Math.Max(0, v), v < 10 ? "0.0" : "0");

        private static string LimitName(string limit) =>
            limit == "energie" ? RadioLanguage.Get("strategy_watch.the_energy")
            : limit == "reifen" ? RadioLanguage.Get("strategy_watch.the_tyres")
            : RadioLanguage.Get("strategy_watch.the_fuel");

        /// <summary>„begrenzt durch …“: im Deutschen mit Akkusativ.</summary>
        private static string LimitBy(string limit) =>
            limit == "energie" ? RadioLanguage.Get("strategy_watch.the_energy")
            : limit == "reifen" ? RadioLanguage.Get("strategy_watch.the_tyres")
            : RadioLanguage.Get("strategy_watch.the_fuel_2");

        private static string LimitNameCap(string limit)
        {
            string s = LimitName(limit);
            return char.ToUpper(s[0]) + s.Substring(1);
        }

        private static string Corner(int i) => i < 0 || i > 3 ? RadioLanguage.Get("strategy_watch.one_tyre") : RadioLanguage.Pick("strategy_watch.corners")[i];

        internal static string Plan(StrategyPicture p, string previous)
        {
            switch (p.Plan)
            {
                case "durchfahren":
                {
                    string m = Laps(p.Margin);
                    if (previous != null && previous != "durchfahren")
                        return RadioVariants.Pick("strategy-plan-clear",
                            RadioLanguage.Format("strategy_watch.strategy_all_clear_we_now_make", m),
                            RadioLanguage.Format("strategy_watch.new_picture_no_stop_needed_any", m),
                            RadioLanguage.Format("strategy_watch.good_news_we_run_to_the", m),
                            RadioLanguage.Format("strategy_watch.the_numbers_have_turned_we_can", m),
                                RadioLanguage.Format("strategy_watch.no_stop_needed_anymore_we_ll", m),
                                RadioLanguage.Format("strategy_watch.running_to_the_end_is_on", m));
                    return RadioVariants.Pick("strategy-plan-through",
                        RadioLanguage.Format("strategy_watch.strategy_we_make_the_finish_without", m),
                        RadioLanguage.Format("strategy_watch.no_stop_needed_lasts_margin_about", LimitNameCap(p.Limit), m),
                        RadioLanguage.Format("strategy_watch.we_run_to_the_end_the", m),
                        RadioLanguage.Format("strategy_watch.plan_is_set_no_stop_about", m),
                            RadioLanguage.Format("strategy_watch.no_stop_works_but_it_s", m),
                            RadioLanguage.Format("strategy_watch.we_run_to_the_end_laps", m));
                }
                case "sparen":
                {
                    string target = RadioLanguage.Num(p.EnergyTargetPerLap, "0.0"), save = RadioLanguage.Num(Math.Max(0, p.EnergySavePerLap), "0.0");
                    return RadioVariants.Pick("strategy-plan-energy-save",
                        RadioLanguage.Format("strategy_watch.energy_is_getting_tight_target_is", target, save),
                        RadioLanguage.Format("strategy_watch.save_energy_to_the_finish_we", target),
                        RadioLanguage.Format("strategy_watch.energy_is_the_limit_if_you", save),
                        RadioLanguage.Format("strategy_watch.strategy_no_stop_with_energy_saving", target),
                            RadioLanguage.Format("strategy_watch.energy_is_the_limit_we_need", target, save),
                            RadioLanguage.Format("strategy_watch.save_a_bit_of_energy_target", target));
                }
                case "reifen_schonen":
                {
                    string corner = Corner(p.TyreCorner), tyre = RadioLanguage.Num(p.TyreLaps, "0"), toGo = RadioLanguage.Num(Math.Floor(p.LapsToGo), "0");
                    return RadioVariants.Pick("strategy-plan-tyres",
                        RadioLanguage.Format("strategy_watch.fuel_is_fine_but_the_tyres", corner, tyre, toGo),
                        RadioLanguage.Format("strategy_watch.look_after_the_tyres_has_around", corner, tyre, toGo),
                        RadioLanguage.Format("strategy_watch.no_stop_only_works_if_you", corner, tyre),
                        RadioLanguage.Format("strategy_watch.strategy_no_stop_but_manage_the", corner, tyre, toGo),
                            RadioLanguage.Format("strategy_watch.the_tyres_decide_today_has_about", corner, tyre, toGo),
                            RadioLanguage.Format("strategy_watch.look_after_around_laps_left_at", corner, tyre, toGo));
                }
                case "ein_stopp":
                case "pflichtstopp":
                {
                    string a = p.WindowFirstLap.ToString(), b = p.WindowLastLap.ToString(), limit = LimitName(p.PlanReason ?? p.Limit), by = LimitBy(p.PlanReason ?? p.Limit);
                    if (p.Plan == "pflichtstopp")
                        return RadioVariants.Pick("strategy-plan-mandatory",
                            RadioLanguage.Format("strategy_watch.the_mandatory_stop_is_still_to", b),
                            RadioLanguage.Format("strategy_watch.remember_the_mandatory_stop_the_window", b),
                            RadioLanguage.Format("strategy_watch.mandatory_stop_open_we_can_take", b),
                            RadioLanguage.Format("strategy_watch.strategy_mandatory_stop_lap_at_the", b),
                                RadioLanguage.Format("strategy_watch.don_t_forget_the_mandatory_stop", b),
                                RadioLanguage.Format("strategy_watch.we_still_have_the_mandatory_stop", b));
                    if (p.WindowFirstLap == p.WindowLastLap)
                        return RadioVariants.Pick("strategy-plan-stop-fixed",
                            RadioLanguage.Format("strategy_watch.strategy_one_stop_at_the_end", b, limit),
                            RadioLanguage.Format("strategy_watch.one_stop_exactly_at_the_end", b),
                            RadioLanguage.Format("strategy_watch.the_stop_has_to_be_at", b),
                            RadioLanguage.Format("strategy_watch.plan_box_end_of_lap_limited", b, by, limit),
                                RadioLanguage.Format("strategy_watch.one_stop_end_of_lap_earlier", b),
                                RadioLanguage.Format("strategy_watch.box_exactly_at_the_end_of", b));
                    return RadioVariants.Pick("strategy-plan-stop",
                        RadioLanguage.Format("strategy_watch.strategy_one_stop_window_limited", a, b, by, limit),
                        RadioLanguage.Format("strategy_watch.we_re_planning_one_stop_somewhere", a, b),
                        RadioLanguage.Format("strategy_watch.without_a_stop_won_t_last", limit, a, b),
                        RadioLanguage.Format("strategy_watch.plan_one_pit_stop_end_of", a, b),
                            RadioLanguage.Format("strategy_watch.one_stop_does_it_window_between", a, b),
                            RadioLanguage.Format("strategy_watch.pit_window_lap_to_we_ll", a, b));
                }
                case "zwei_stopps":
                {
                    string b = p.WindowLastLap.ToString();
                    return RadioVariants.Pick("strategy-plan-two",
                        RadioLanguage.Format("strategy_watch.one_stop_won_t_get_us", b),
                        RadioLanguage.Format("strategy_watch.strategy_two_stops_first_stop_by", b),
                        RadioLanguage.Format("strategy_watch.one_tank_won_t_reach_the", b),
                        RadioLanguage.Format("strategy_watch.the_numbers_say_two_stops_the", b),
                            RadioLanguage.Format("strategy_watch.two_stops_needed_the_first_by", b),
                            RadioLanguage.Format("strategy_watch.we_have_to_pit_twice_first", b));
                }
                default: return null;
            }
        }

        internal static string WindowOpen(StrategyPicture p)
        {
            string b = p.WindowLastLap.ToString();
            return RadioVariants.Pick("strategy-window-open",
                RadioLanguage.Format("strategy_watch.the_pit_window_is_open_from", b),
                RadioLanguage.Format("strategy_watch.window_open_we_ll_pick_the", b),
                RadioLanguage.Format("strategy_watch.we_re_in_the_pit_window", b),
                RadioLanguage.Format("strategy_watch.pit_window_is_open_one_stop", b),
                    RadioLanguage.Format("strategy_watch.we_re_in_the_window_one", b),
                    RadioLanguage.Format("strategy_watch.window_s_open_box_any_time", b));
        }

        internal static string WindowLast(StrategyPicture p)
        {
            string b = p.WindowLastLap.ToString(), limit = LimitName(p.Limit);
            return RadioVariants.Pick("strategy-window-last",
                RadioLanguage.Format("strategy_watch.this_is_the_last_lap_in", b, limit),
                RadioLanguage.Format("strategy_watch.box_end_of_this_lap_limit", limit, LimitNameCap(p.Limit)),
                RadioLanguage.Format("strategy_watch.this_lap_then_in_lap_is", b, limit),
                RadioLanguage.Format("strategy_watch.last_chance_pit_at_the_end", b),
                    RadioLanguage.Format("strategy_watch.now_or_never_box_at_the", b),
                    RadioLanguage.Format("strategy_watch.in_this_lap_won_t_give", limit));
        }

        internal static string PaceFade(StrategyPicture p)
        {
            double tenths = Math.Round(Math.Abs(p.PaceSlope) * 10);
            string amount = tenths >= 1
                ? (tenths == 1 ? RadioLanguage.Get("strategy_watch.a_tenth") : RadioLanguage.Format("strategy_watch.tenths_plural", RadioLanguage.Num(tenths, "0")))
                : RadioLanguage.Get("strategy_watch.just_under_a_tenth");
            string n = p.PaceLaps.ToString();
            return RadioVariants.Pick("strategy-pace-fade",
                RadioLanguage.Format("strategy_watch.your_lap_times_have_been_dropping", n, amount),
                RadioLanguage.Format("strategy_watch.pace_info_over_the_last_laps", n, amount),
                RadioLanguage.Format("strategy_watch.times_are_creeping_up_per_lap", amount, n),
                RadioLanguage.Format("strategy_watch.stint_measurement_about_slower_per_lap", amount, n),
                    RadioLanguage.Format("strategy_watch.for_laps_the_times_have_been", n, amount),
                    RadioLanguage.Format("strategy_watch.pace_is_fading_a_lap_over", amount, n));
        }
    }
}
