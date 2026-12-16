using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Funk aus der Fahrdynamik (Rob 17.11.2026): Was die schnelle Abtastung sieht, sagt die Crew so, wie ein
    /// Renningenieur es aus der Datenaufzeichnung sagen würde – nur wiederkehrende Muster (zwei von drei Runden, gleiche
    /// Stelle), nie jeder einzelne Ausrutscher. Ausnahme: ein starker Blockierer, der einen Bremsplatten verursachen kann,
    /// kommt gleich. Mik spricht über Bremsen und Traktion (Auto), Ben über Ausritte (Fahrlinie).
    /// </summary>
    internal sealed class DrivingDynamicsWatch
    {
        private readonly DrivingDynamicsAnalyzer analyzer;
        private readonly Random random;
        private ObservedRaceCall call;
        private int session = int.MinValue, variant, lastHeavyLap = -100, lastBigOffLap = -100;
        internal const int RepeatLaps = 6;
        private readonly System.Collections.Generic.Dictionary<string, int> spoken = new System.Collections.Generic.Dictionary<string, int>();

        internal DrivingDynamicsWatch(DrivingDynamicsAnalyzer analyzer, int? seed = null)
        {
            this.analyzer = analyzer;
            random = seed.HasValue ? new Random(seed.Value) : new Random();
            variant = random.Next(12);
        }

        internal void Observe(GameStateData gs, DateTime now, bool lapCompleted, string driver)
        {
            if (gs == null || analyzer == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { session = s.SessionId; call = null; lastHeavyLap = lastBigOffLap = -100; spoken.Clear(); }
            if (call != null && (call.DeliveryStartedUtc != DateTime.MinValue || !call.IsValid(gs, now))) call = null;
            if (call != null || s.SessionPhase != SessionPhase.Green || gs.PitData.InPitlane) return;

            var heavy = analyzer.TakeHeavy();
            if (heavy != null && s.SessionType == SessionType.Race)
                RaceChronicle.Current.Add(gs, now, ChronicleKind.OwnMistake, detail: "verbremser", source: "fahrdynamik", origin: DataOrigin.Measured,
                    value: heavy.Duration, dedupe: TimeSpan.FromSeconds(10));
            if (heavy != null && s.CompletedLaps - lastHeavyLap >= 3)
            {
                lastHeavyLap = s.CompletedLaps;
                Offer(gs, now, "insight-flatspot", TeamMember.Mik, FlatSpot(Wheel(heavy.Wheel), heavy.Corner, variant++), 4,
                    "wheel_locked_below_35_percent_for_at_least_0.3s");
                return;
            }
            var off = analyzer.TakeBigOff();
            if (off != null && s.SessionType == SessionType.Race)
                RaceChronicle.Current.Add(gs, now, ChronicleKind.OwnMistake, detail: "ausritt", source: "fahrdynamik", origin: DataOrigin.Measured,
                    value: off.Duration, dedupe: TimeSpan.FromSeconds(10));
            // RaceRoom meldet Dreck selbst (TyreGripWatch „tyre-dirt“) – dann nicht zusätzlich.
            if (off != null && (gs.TyreData.DirtPickupEmulationActive || now - TyreGripWatch.LastDirtCallUtc < TimeSpan.FromSeconds(90))) off = null;
            if (off != null && s.CompletedLaps - lastBigOffLap >= 2)
            {
                lastBigOffLap = s.CompletedLaps;
                Offer(gs, now, "insight-dirty-tyres", TeamMember.Mik, DirtyTyres(off.Wheels, variant++), 4, "three_or_more_wheels_off_track_for_at_least_0.6s");
                return;
            }
            if (!lapCompleted) return;
            var p = analyzer.FindPattern(s.CompletedLaps);
            if (p == null) return;
            // LMU 20.11.: „Hast du nur diesen Tipp? Die Ansage kenne ich mittlerweile.“ Dieselbe Stelle mit demselben Befund erst
            // nach sechs Runden wieder; dazwischen bleiben andere Stellen frei.
            string key = p.Kind + "|" + p.Phase + "|" + (string.IsNullOrWhiteSpace(p.Corner) ? ((int)Math.Round(p.Distance / 100f)).ToString() : p.Corner);
            if (spoken.TryGetValue(key, out int saidLap) && s.CompletedLaps - saidLap < RepeatLaps)
            {
                LiveDiagnostics.Decision("insight-" + p.Kind.ToString().ToLowerInvariant(), "suppressed", "same_place_and_finding_within_" + RepeatLaps + "_laps", key);
                return;
            }
            spoken[key] = s.CompletedLaps;
            string n = string.IsNullOrWhiteSpace(driver) ? null : driver;
            switch (p.Kind)
            {
                case DrivingDynamicsAnalyzer.Kind.OffTrack:
                    Offer(gs, now, "insight-offtrack", TeamMember.Ben, OffTrack(n, Place(p.Corner, p.Distance, 0), p.Laps, p.Wheels, variant++), 3, "two_or_more_wheels_off_same_place_in_two_of_three_laps");
                    break;
                case DrivingDynamicsAnalyzer.Kind.Understeer:
                case DrivingDynamicsAnalyzer.Kind.Oversteer:
                    Offer(gs, now, "insight-balance", TeamMember.Mik,
                        Balance(p.Kind == DrivingDynamicsAnalyzer.Kind.Oversteer, p.Phase, Place(p.Corner, p.Distance, p.Phase == 2 ? 2 : 0), p.Laps, variant++), 3,
                        (p.Kind == DrivingDynamicsAnalyzer.Kind.Oversteer ? "yaw_rate_exceeds_lateral_acceleration" : "less_curvature_per_steering_than_learned") + "_same_place_and_phase_in_two_of_three_laps");
                    break;
                case DrivingDynamicsAnalyzer.Kind.Wheelspin:
                    Offer(gs, now, "insight-wheelspin", TeamMember.Mik, Wheelspin(Place(p.Corner, p.Distance, 2), p.Wheel >= 2, p.Laps, variant++), 3, "wheelspin_on_exit_same_place_in_two_of_three_laps");
                    break;
                default:
                    Offer(gs, now, "insight-lockup", TeamMember.Mik, Lockup(Place(p.Corner, p.Distance, 1), Wheel(p.Wheel), p.Wheel >= 2, p.Laps, variant++), 3, "wheel_lockup_same_place_in_two_of_three_laps");
                    break;
            }
        }

        private void Offer(GameStateData gs, DateTime now, string topic, TeamMember member, string text, int priority, string evidence)
        {
            // Rob 18.11.: Läuft es gerade nicht, bleibt der Hinweis – aber aufbauend eingeleitet.
            var mind = RaceMind.Latest;
            if (DriverMood.IsCoaching(topic) && mind != null && mind.SessionId == gs.SessionData.SessionId && mind.Fresh(now) && mind.Mood == DriverMoodState.Frustration)
                text = DriverMood.Softener() + " " + text;
            call = new ObservedRaceCall
            {
                Topic = topic, Text = text, Evidence = evidence, Member = member, Priority = priority, Position = -1,
                SessionId = gs.SessionData.SessionId, SessionType = gs.SessionData.SessionType, DetectedUtc = now,
                ExpiresUtc = topic == "insight-dirty-tyres" ? now + DirtyTyresLifetime : now.AddSeconds(40),
                AdditionalValidity = live => !live.PitData.InPitlane && !live.FlagData.isLocalYellow
            };
            LiveDiagnostics.Decision(topic, "detected", evidence, text, call.EventId);
        }

        /// <summary>
        /// 0.53 (iRacing Donington 11.12., Training): „Alle vier Räder waren draußen … die nächsten zwei Kurven etwas vorsichtiger“
        /// kam 30 s nach dem Ausritt, ein erster Dreck-Hinweis gar nicht – beide warteten, bis die gezeitete Runde vorbei war. Nach
        /// einem Ausritt mit allen Rädern ist die Runde ohnehin hin; der Hinweis gilt für die nächsten Kurven und wartet nicht auf
        /// das Rundenende. Er lebt nur <see cref="DirtyTyresLifetime"/>, danach ist er überholt.
        /// </summary>
        internal bool UrgentTip => call != null && call.Topic == "insight-dirty-tyres";
        internal static readonly TimeSpan DirtyTyresLifetime = TimeSpan.FromSeconds(15);

        /// <summary>Wer die wartende Meldung spricht (für die Abfrage, ob dieses Crew-Mitglied aktiv ist).</summary>
        internal TeamMember PendingMember => call?.Member ?? TeamMember.Mik;

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy)
        {
            if (call != null && call.DeliveryStartedUtc == DateTime.MinValue && !call.IsValid(gs, now) && !call.ExpiryLogged)
            {
                call.ExpiryLogged = true;
                LiveDiagnostics.Decision(call.Topic, "suppressed", now > call.ExpiresUtc ? "expired" : "no_longer_valid", call.Evidence, call.EventId);
            }
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) return null;
            if (busy || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }

        // ---------- Sprache (DE/EN/ES, selbst formuliert) ----------

        internal static string Wheel(int wheel)
        {
            switch (wheel)
            {
                case 0: return RadioLanguage.Get("driving_dynamics_watch.front_left");
                case 1: return RadioLanguage.Get("driving_dynamics_watch.front_right");
                case 2: return RadioLanguage.Get("driving_dynamics_watch.rear_left");
                case 3: return RadioLanguage.Get("driving_dynamics_watch.rear_right");
                default: return RadioLanguage.Get("driving_dynamics_watch.a_wheel");
            }
        }

        /// <summary>
        /// Ortsangabe mit Präposition: 1 Anbremsen („vor Kurve 5“), 2 Ausgang („am Ausgang von Kurve 5“), 0 in der Kurve
        /// („in Kurve 5“); ohne Kurvendaten „bei etwa 1200 Metern“.
        /// </summary>
        internal static string Place(string corner, float distance, int mode)
        {
            if (string.IsNullOrWhiteSpace(corner))
            {
                string m = (Math.Round(distance / 50f) * 50).ToString("0", RadioLanguage.Culture);
                return RadioLanguage.Format("driving_dynamics_watch.at_about_metres", m);
            }
            return mode == 1 ? RadioLanguage.Format("driving_dynamics_watch.into", corner)
                : mode == 2 ? RadioLanguage.Format("driving_dynamics_watch.on_the_exit_of", corner)
                : RadioLanguage.Format("driving_dynamics_watch.at", corner);
        }

        private static string Laps(int laps) => laps >= 3
            ? RadioLanguage.Get("driving_dynamics_watch.on_each_of_the_last_three")
            : RadioLanguage.Get("driving_dynamics_watch.on_two_of_the_last_three");

        private static string Up(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        internal static string Lockup(string place, string wheel, bool rear, int laps, int variant)
        {
            string bias = rear
                ? RadioLanguage.Get("driving_dynamics_watch.if_it_stays_like_that_brake")
                : RadioLanguage.Get("driving_dynamics_watch.if_it_stays_like_that_brake_2");
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return RadioLanguage.Format("driving_dynamics_watch.braking_the_is_locking_ease_off", place, wheel, Laps(laps));
                case 1: return RadioLanguage.Format("driving_dynamics_watch.mik_here_wheel_stops_turning", Up(wheel), wheel, place, bias);
                case 3: return RadioLanguage.Format("driving_dynamics_watch.braking_zone_wheel_is_locking", place, Up(wheel), wheel, Laps(laps));
                default: return RadioLanguage.Format("driving_dynamics_watch.quick_note_wheel_keeps_locking", Up(place), place, wheel);
            }
        }

        internal static string Wheelspin(string place, bool rear, int laps, int variant)
        {
            string axle = rear ? RadioLanguage.Get("driving_dynamics_watch.the_rears") : RadioLanguage.Get("driving_dynamics_watch.the_fronts");
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return RadioLanguage.Format("driving_dynamics_watch.are_spinning_up_squeeze_the_throttle", Up(place), axle, Laps(laps));
                case 1: return RadioLanguage.Format("driving_dynamics_watch.too_much_wheelspin_feed_the_throttle", place);
                case 3: return RadioLanguage.Format("driving_dynamics_watch.you_re_losing_traction_are_spinning", Up(place), axle);
                default: return RadioLanguage.Format("driving_dynamics_watch.traction_is_the_issue_open_the", place);
            }
        }

        internal static string OffTrack(string driver, string place, int laps, int wheels, int variant)
        {
            string n = driver == null ? "" : driver + ", ";
            string w = wheels >= 4 ? RadioLanguage.Get("driving_dynamics_watch.with_all_four_wheels")
                : wheels == 3 ? RadioLanguage.Get("driving_dynamics_watch.with_three_wheels")
                : RadioLanguage.Get("driving_dynamics_watch.with_two_wheels");
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return Up(RadioLanguage.Format("driving_dynamics_watch.off_track_with_wheels", n, place, Laps(laps), w));
                case 1: return RadioLanguage.Format("driving_dynamics_watch.problem_spot_off_leave_half_a", place, Laps(laps));
                case 3: return Up(RadioLanguage.Format("driving_dynamics_watch.keep_running_too_wide", n, place, Laps(laps)));
                default: return RadioLanguage.Format("driving_dynamics_watch.running_wide_again_and_again_clean", place);
            }
        }

        /// <summary>Balance (Unter-/Übersteuern) je Kurvenphase: 1 Eingang, 0 Scheitel, 2 Ausgang.</summary>
        internal static string Balance(bool oversteer, int phase, string place, int laps, int variant)
        {
            int ph = phase == 1 ? 1 : phase == 2 ? 2 : 0;
            string obs, advice;
            if (!oversteer)
            {
                obs = ph == 1 ? RadioLanguage.Get("driving_dynamics_watch.the_car_pushes_on_turn_in")
                    : ph == 2 ? RadioLanguage.Get("driving_dynamics_watch.the_car_pushes_wide_on_the")
                    : RadioLanguage.Get("driving_dynamics_watch.the_car_understeers_at_the_apex");
                advice = ph == 1 ? RadioLanguage.Get("driving_dynamics_watch.release_the_brake_a_touch_earlier")
                    : ph == 2 ? RadioLanguage.Get("driving_dynamics_watch.open_the_steering_first_then_full")
                    : RadioLanguage.Get("driving_dynamics_watch.slightly_slower_in_earlier_back_on");
            }
            else
            {
                obs = ph == 1 ? RadioLanguage.Get("driving_dynamics_watch.the_rear_goes_light_under_braking")
                    : ph == 2 ? RadioLanguage.Get("driving_dynamics_watch.the_rear_steps_out_on_the")
                    : RadioLanguage.Get("driving_dynamics_watch.the_rear_steps_out_mid_corner");
                advice = ph == 1 ? (CarAids.BrakeBias == 0
                        ? RadioLanguage.Get("driving_dynamics_watch.if_it_stays_like_that_brake_3")
                        : RadioLanguage.Get("driving_dynamics_watch.if_it_stays_like_that_brake_4"))
                    : ph == 2 ? (CarAids.TractionControl == 0
                        ? RadioLanguage.Get("driving_dynamics_watch.smoother_on_the_throttle_open_the")
                        : RadioLanguage.Get("driving_dynamics_watch.smoother_on_the_throttle_or_traction"))
                    : RadioLanguage.Get("driving_dynamics_watch.calmer_turn_in_don_t_add");
            }
            switch (((variant % 5) + 5) % 5)
            {
                case 4: return RadioLanguage.Get("driving_dynamics_watch.one_more_thing") + Up(place) + " " + obs + ", " + Laps(laps) + ". " +
                    RadioLanguage.Get("driving_dynamics_watch.try_this") + advice;
                case 3: return RadioLanguage.Get("driving_dynamics_watch.mik_on_the_handling") + Up(place) + " " + obs + ". " + advice;
                case 0: return Up(place) + " " + obs + ", " + Laps(laps) + ". " + advice;
                case 1: return RadioLanguage.Get("driving_dynamics_watch.balance_check") + Up(place) + " " + obs + ". " + advice;
                default: return RadioLanguage.Get("ai_radio_schedule.from_the_data") + Up(place) + " " + obs +
                    RadioLanguage.Get("driving_dynamics_watch.we_re_seeing_that_regularly_now") + advice;
            }
        }

        internal static string DirtyTyres(int wheels, int variant)
        {
            bool all = wheels >= 4;
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return RadioLanguage.Get(all ? "driving_dynamics_watch.all_four_wheels_off_dirty" : "driving_dynamics_watch.big_trip_off_dirty");
                case 1: return RadioLanguage.Get("driving_dynamics_watch.clean_the_tyres_up_first_then");
                case 3: return RadioLanguage.Get("driving_dynamics_watch.trip_survived_tyres_are_still_dirty");
                default: return RadioLanguage.Get("driving_dynamics_watch.easy_that_only_costs_a_moment");
            }
        }

        internal static string FlatSpot(string wheel, string corner, int variant)
        {
            string at = string.IsNullOrWhiteSpace(corner) ? "" : RadioLanguage.Format("close_follow_watch.into", corner);
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return RadioLanguage.Format("driving_dynamics_watch.that_was_a_big_lock_up", wheel, at);
                case 1: return RadioLanguage.Format("driving_dynamics_watch.wheel_locked_long_time_flat_spot", Up(wheel), wheel, at);
                case 3: return RadioLanguage.Format("driving_dynamics_watch.that_lock_up_was_a_big", wheel, at);
                default: return RadioLanguage.Format("driving_dynamics_watch.heavy_lock_up_we_re_watching", wheel, at);
            }
        }
    }
}
