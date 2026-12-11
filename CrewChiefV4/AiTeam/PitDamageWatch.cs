using System;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Schwerer Schaden, Boxenbesuch und Aufgabe (LMU-Test 18.11.2026, Interlagos).
    /// Rob: „Ihr müsst doch sehen, dass ich mein Rad verloren habe. Ich muss ganz dringend an die Box, nicht nur vielleicht.“
    /// „Kurz vor der Boxeneinfahrt muss was kommen: halt durch, gleich bist du in der Box, wir reparieren das.“
    /// „Kommentar zur Reparatur: das dauert, entscheide selbst, ob du noch rausfährst.“ „Analysier, wo ich rauskomme, gib mir
    /// Infos und Motivation.“ „Ich habe aufgegeben – da hättet ihr ein paar gute Worte finden können.“
    /// Alles aus gemessenen Daten: Rad nicht mehr am Auto, Reifen schlagartig auf 100 % Verschleiß, Schadensstufe des Spiels,
    /// Standzeit in der Box, Fahrzeuge auf der Strecke nach dem Stopp, Ausfallstatus des Spiels.
    /// </summary>
    internal sealed class PitDamageWatch
    {
        internal const double ReminderSeconds = 40, RepairFirstSeconds = 30, RepairSecondSeconds = 90;
        private int session = int.MinValue, lostCorner = -1, reminders, variant;
        private bool lostWheel, severe, urgentSpoken, arrivalSpoken, repairFirst, repairSecond, retiredSpoken, wasInPit, wasDnf, wasCrewReady, pitDamaged, repairTimeSpoken, tyreReportSpoken, penaltyVisit;
        private PitTyreReport.Reading tyresAtEntry;
        private DateTime lastUrgentUtc = DateTime.MinValue, stoppedSinceUtc = DateTime.MinValue, exitUtc = DateTime.MinValue, lastWearUtc = DateTime.MinValue;
        private float[] lastWear;
        private ObservedRaceCall call;
        private DateTime urgentStartedUtc = DateTime.MinValue, damageReportStartedUtc = DateTime.MinValue;
        /// <summary>LMU 21.11.: „Box, Box! Das Rad hinten rechts ist weg“ und vier Sekunden später „Rad hinten rechts ist ab, …
        /// Komm sofort an die Box“. Innerhalb dieses Fensters wird daraus eine Meldung.</summary>
        internal static readonly TimeSpan CombinedDamageWindow = TimeSpan.FromSeconds(30);

        /// <summary>Die Schadensbewertung kommt: ein noch nicht gesprochener dringender Boxenruf geht in ihr auf.</summary>
        internal bool AbsorbUrgent(DateTime now)
        {
            if (call == null || call.Topic != "pit-urgent-damage" || call.DeliveryStartedUtc != DateTime.MinValue) return false;
            LiveDiagnostics.Decision(call.Topic, "suppressed", "combined_into_damage_assessment", call.Text, call.EventId);
            call.ExpiresUtc = now.AddTicks(-1);
            call = null;
            return true;
        }

        /// <summary>Rad und Box wurden gerade dringend durchgesagt; die Bewertung ergänzt nur noch den Rest.</summary>
        internal bool UrgentJustSpoken(DateTime now) =>
            urgentStartedUtc != DateTime.MinValue && now >= urgentStartedUtc && now - urgentStartedUtc < CombinedDamageWindow;

        /// <summary>Die Schadensbewertung mit Rad und Box läuft gerade; der erste dringende Boxenruf entfällt dann.</summary>
        internal void NoteDamageReportStarted(DateTime now) => damageReportStartedUtc = now;

        internal void Reset()
        {
            session = int.MinValue; lostCorner = -1; reminders = 0; lostWheel = severe = urgentSpoken = arrivalSpoken = repairFirst = repairSecond = false;
            retiredSpoken = wasInPit = wasDnf = wasCrewReady = pitDamaged = repairTimeSpoken = tyreReportSpoken = false; tyresAtEntry = null;
            lastServiceError = impactLap = -1; impactReference = float.NaN; hadImpactDamage = lossSpoken = false; cleanLaps.Clear(); afterLaps.Clear();
            cleanTops.Clear(); afterTops.Clear(); lapTop = 0;
            lastUrgentUtc = stoppedSinceUtc = exitUtc = lastWearUtc = urgentStartedUtc = damageReportStartedUtc = DateTime.MinValue; lastWear = null; call = null;
        }

        /// <summary>Stopp angemeldet und im letzten Viertel der Runde: Das Auto fährt gleich in die Box.</summary>
        internal static bool HeadingToPits(GameStateData gs)
        {
            float length = gs?.SessionData.TrackDefinition?.trackLength ?? 0;
            return gs != null && gs.PitData.HasRequestedPitStop && !gs.PitData.InPitlane && length > 100 &&
                gs.PositionAndMotionData.DistanceRoundTrack > length * .75f;
        }

        internal static string Corner(int i)
        {
            switch (i)
            {
                case 0: return RadioLanguage.Get("driving_dynamics_watch.front_left");
                case 1: return RadioLanguage.Get("driving_dynamics_watch.front_right");
                case 2: return RadioLanguage.Get("driving_dynamics_watch.rear_left");
                default: return RadioLanguage.Get("driving_dynamics_watch.rear_right");
            }
        }

        /// <summary>Ecke mit verlorenem Rad oder schlagartig zerstörtem Reifen; -1 ohne solchen Befund.</summary>
        internal static int LostCorner(GameStateData gs, float[] previousWear, double secondsSincePrevious, out bool wheelGone)
        {
            wheelGone = false;
            var t = gs.TyreData;
            bool[] attached = { t.LeftFrontAttached, t.RightFrontAttached, t.LeftRearAttached, t.RightRearAttached };
            for (int i = 0; i < 4; i++) if (!attached[i]) { wheelGone = true; return i; }
            if (!t.TyreWearActive || previousWear == null || secondsSincePrevious <= 0 || secondsSincePrevious > 3) return -1;
            float[] wear = Wear(gs);
            for (int i = 0; i < 4; i++)
                if (previousWear[i] >= 0 && previousWear[i] < 60 && wear[i] >= 95) return i; // von normal auf voll verschlissen in Sekunden
            return -1;
        }

        internal static float[] Wear(GameStateData gs)
        {
            var t = gs.TyreData;
            return new[] { t.FrontLeftPercentWear, t.FrontRightPercentWear, t.RearLeftPercentWear, t.RearRightPercentWear };
        }

        internal static bool Destroyed(CarDamageData d) =>
            d != null && (d.OverallAeroDamage == DamageLevel.DESTROYED ||
                d.SuspensionDamageStatus != null && d.SuspensionDamageStatus.hasValueAtLevel(DamageLevel.DESTROYED));

        internal static bool Major(CarDamageData d) =>
            d != null && (d.RepairRequired == true || d.OverallAeroDamage == DamageLevel.MAJOR || d.OverallEngineDamage == DamageLevel.MAJOR || d.OverallEngineDamage == DamageLevel.DESTROYED ||
                d.SuspensionDamageStatus != null && d.SuspensionDamageStatus.hasValueAtLevel(DamageLevel.MAJOR));

        private static string Who(string name, string fallback = "") => string.IsNullOrEmpty(name) ? fallback : name + ", ";
        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        private static string Pick(string[] options, int variant) => RadioVariants.At(variant, options);

        internal static string Urgent(string name, int corner, bool wheelGone, int variant)
        {
            string c = corner >= 0 ? Corner(corner) : null, n = Who(name);
            string what = c == null
                ? RadioLanguage.Get("pit_damage_watch.urgent_what_car")
                : wheelGone
                    ? RadioLanguage.Format("pit_damage_watch.urgent_what_wheel", c)
                    : RadioLanguage.Format("pit_damage_watch.urgent_what_tyre", c);
            return Pick(new[]
            {
                RadioLanguage.Format("pit_damage_watch.urgent_0", Cap(n + what)),
                RadioLanguage.Format("pit_damage_watch.urgent_1", Cap(what)),
                RadioLanguage.Format("pit_damage_watch.urgent_2", Cap(n + what)),
                RadioLanguage.Format("pit_damage_watch.urgent_3", what),
                RadioLanguage.Format("pit_damage_watch.urgent_4", Cap(n + what)),
                RadioLanguage.Format("pit_damage_watch.urgent_5", Cap(what)),
            }, variant);
        }

        internal static string Reminder(string name, int variant) => Pick(new[]
        {
            string.IsNullOrEmpty(name)
                ? RadioLanguage.Get("pit_damage_watch.reminder_box_no_name")
                : RadioLanguage.Format("pit_damage_watch.reminder_box_named", name),
            RadioLanguage.Get("pit_damage_watch.keep_heading_for_the_pits_calm"),
            RadioLanguage.Get("pit_damage_watch.no_more_pushing_just_get_it"),
            RadioLanguage.Get("pit_damage_watch.crew_is_waiting_box_this_lap"),
            RadioLanguage.Get("pit_damage_watch.come_in_the_car_needs_repairing"),
            RadioLanguage.Get("pit_damage_watch.box_this_lap_off_the_racing"),
        }, variant);

        internal static string Arrival(string name, int variant) => Pick(new[]
        {
            string.IsNullOrEmpty(name)
                ? RadioLanguage.Get("pit_damage_watch.arrival_hang_in_there_no_name")
                : RadioLanguage.Format("pit_damage_watch.arrival_hang_in_there_named", Cap(name)),
            RadioLanguage.Get("pit_damage_watch.nearly_there_limiter_on_the_guys"),
            RadioLanguage.Get("pit_damage_watch.well_done_getting_it_here_into"),
            RadioLanguage.Get("pit_damage_watch.almost_there_calmly_to_the_box"),
            RadioLanguage.Get("pit_damage_watch.pit_entry_very_good_take_a"),
            RadioLanguage.Get("pit_damage_watch.nearly_there_don_t_forget_the"),
        }, variant);

        internal static string RepairWait(int seconds, bool second, int variant)
        {
            string s = seconds.ToString(RadioLanguage.Culture);
            return second ? Pick(new[]
            {
                RadioLanguage.Format("pit_damage_watch.you_ve_been_stationary_for_seconds", s),
                RadioLanguage.Format("pit_damage_watch.seconds_stationary_the_front_is_gone", s),
                    RadioLanguage.Format("pit_damage_watch.long_repair_seconds_already_we_carry", s),
                    RadioLanguage.Format("pit_damage_watch.seconds_the_result_is_tough_but", s),
                    RadioLanguage.Format("pit_damage_watch.already_seconds_in_the_pits_if", s),
                    RadioLanguage.Format("pit_damage_watch.this_takes_time_seconds_so_far", s),
            }, variant) : Pick(new[]
            {
                RadioLanguage.Format("pit_damage_watch.repair_in_progress_you_ve_been", s),
                RadioLanguage.Format("pit_damage_watch.seconds_in_the_box_the_guys", s),
                RadioLanguage.Format("pit_damage_watch.not_done_yet_seconds_so_far", s),
                    RadioLanguage.Format("pit_damage_watch.still_working_seconds_so_far_hands", s),
                    RadioLanguage.Format("pit_damage_watch.seconds_of_repair_stay_calm_the", s),
                    RadioLanguage.Format("pit_damage_watch.repair_running_seconds_first_gear_in", s),
            }, variant);
        }

        /// <summary>Verkehr beim Wiedereinsetzen; Sekunden &lt;= 0 heißt kein Auto in Reichweite.</summary>
        internal static string Rejoin(string name, int classPosition, double aheadS, string aheadClass, double behindS, string behindClass, int variant)
        {
            string pos = classPosition > 0 ? RadioLanguage.Format("pit_damage_watch.p_in_class", classPosition) : "";
            string traffic;
            if (behindS > 0 && behindS < 3)
                traffic = behindClass != null
                    ? RadioLanguage.Format("pit_damage_watch.rejoin_behind_class", behindClass, RadioLanguage.Num(behindS, "0.0"))
                    : RadioLanguage.Format("pit_damage_watch.rejoin_behind_car", RadioLanguage.Num(behindS, "0.0"));
            else if (aheadS > 0 && aheadS < 5)
                traffic = aheadClass != null
                    ? RadioLanguage.Format("pit_damage_watch.rejoin_ahead_class", aheadClass, RadioLanguage.Num(aheadS, "0.0"))
                    : RadioLanguage.Format("pit_damage_watch.rejoin_ahead_car", RadioLanguage.Num(aheadS, "0.0"));
            else
                traffic = RadioLanguage.Get("pit_damage_watch.clear_track_around_you");
            string push = Pick(new[]
            {
                RadioLanguage.Get("pit_damage_watch.get_the_tyres_up_to_temperature"),
                RadioLanguage.Get("pit_damage_watch.new_stint_new_chance_drive_clean"),
                RadioLanguage.Get("pit_damage_watch.head_up_the_car_is_whole"),
                RadioLanguage.Get("pit_damage_watch.ease_into_the_rhythm_the_quick"),
                RadioLanguage.Get("pit_damage_watch.we_re_back_in_the_race"),
                RadioLanguage.Get("pit_damage_watch.first_settle_in_cleanly_then_we"),
            }, variant);
            return Cap(Who(name) + RadioLanguage.Get("pit_damage_watch.you_re_out")) + pos + traffic + push;
        }

        internal static string Retired(string name, int variant)
        {
            string n = string.IsNullOrEmpty(name) ? "" : name + ", ";
            return Pick(new[]
            {
                Cap(RadioLanguage.Format("pit_damage_watch.retired_0", n)),
                Cap(RadioLanguage.Format("pit_damage_watch.retired_1", n)),
                Cap(RadioLanguage.Format("pit_damage_watch.retired_2", n)),
                Cap(RadioLanguage.Format("pit_damage_watch.retired_3", n)),
                Cap(RadioLanguage.Format("pit_damage_watch.retired_4", n)),
                Cap(RadioLanguage.Format("pit_damage_watch.retired_5", n)),
            }, variant);
        }

        internal static string CrewReady(int variant) => Pick(new[]
        {
            RadioLanguage.Get("pit_damage_watch.crew_is_ready_you_can_come"),
            RadioLanguage.Get("pit_damage_watch.the_guys_are_ready_for_the"),
            RadioLanguage.Get("pit_damage_watch.pit_crew_ready_come_in_when"),
            RadioLanguage.Get("pit_damage_watch.stop_is_prepared_the_crew_is"),
            RadioLanguage.Get("pit_damage_watch.all_prepared_the_box_is_clear"),
            RadioLanguage.Get("pit_damage_watch.we_re_ready_come_in"),
        }, variant);

        internal void Observe(GameStateData gs, TrackAwareness tracks, string name, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (call != null && call.Topic == "pit-urgent-damage" && call.DeliveryStartedUtc != DateTime.MinValue) urgentStartedUtc = call.DeliveryStartedUtc;
            if (call != null && (call.DeliveryStartedUtc != DateTime.MinValue || now > call.ExpiresUtc)) call = null;
            bool inPit = gs.PitData.InPitlane, green = s.SessionPhase == SessionPhase.Green || s.SessionPhase == SessionPhase.FullCourseYellow;
            bool race = s.SessionType == SessionType.Race;

            // 1. Rad verloren, Reifen zerstört oder Schaden „zerstört“: dringend an die Box.
            int corner = LostCorner(gs, lastWear, lastWearUtc == DateTime.MinValue ? -1 : (now - lastWearUtc).TotalSeconds, out bool gone);
            if (gs.TyreData.TyreWearActive) { lastWear = Wear(gs); lastWearUtc = now; }
            if (corner >= 0 && !inPit) { if (lostCorner < 0 || gone && !lostWheel) { lostCorner = corner; lostWheel = gone; urgentSpoken = false; reminders = 0; } }
            bool destroyed = Destroyed(gs.CarDamageData);
            if (!severe && (lostCorner >= 0 || destroyed) && !inPit && green) { severe = true; urgentSpoken = false; }
            if (Major(gs.CarDamageData) || severe) pitDamaged = true;

            // 2. Boxengasse: Zuspruch beim Hineinfahren, Standzeit-Kommentar, danach Wiedereinsetzen.
            if (inPit && !wasInPit)
            {
                // 0.48 (LMU Paul Ricard 05.12.): Zur Durchfahrtsstrafe kam „Wir sind bereit, wir richten das“ – bei einer Strafe wird
                // nichts repariert. Durchfahrt und Stop-and-Go bekommen keinen Reparatur-Zuspruch und keinen Standzeit-Kommentar.
                penaltyVisit = gs.PenaltiesData.HasDriveThrough || gs.PenaltiesData.HasStopAndGo;
                if (pitDamaged && !arrivalSpoken && race && !s.IsDNF && !penaltyVisit && !PitStopTimer.RaceOver(s)) Offer(gs, now, "pit-arrival-support", Arrival(name, variant++), "pit_lane_entered_with_confirmed_serious_damage", TeamMember.Mik, 6, 10);
                tyresAtEntry = PitTyreReport.Applies() ? PitTyreReport.Read(gs) : null;
                // IR3.4 (Rob 28.11.): Beim Einfahren im Rennen bestätigt Mik den eingestellten Service (iRacing).
                string plan = race && call == null && PitTyreReport.Applies() && !gs.PenaltiesData.HasDriveThrough ? ServicePlan(gs.PitData.SimPitServiceFlags, gs.PitData.SimPitServiceFuel, variant++) : null;
                if (plan != null) Offer(gs, now, "pit-service-plan", plan, "sim_pit_service_flags_" + gs.PitData.SimPitServiceFlags, TeamMember.Mik, 4, 12, allowInPit: true);
                arrivalSpoken = true; severe = false; lostCorner = -1; lostWheel = false; reminders = 0;
            }
            if (inPit && gs.PositionAndMotionData.CarSpeed < .5f)
            {
                if (stoppedSinceUtc == DateTime.MinValue) stoppedSinceUtc = now;
                // iRacing nennt beim Stopp die Reparaturzeit (Pflicht und optional); einmal pro Stopp, in jeder Sitzungsart.
                string repairTime = repairTimeSpoken || call != null ? null : RepairPicture.PitTime(gs.CarDamageData);
                if (repairTime != null)
                { repairTimeSpoken = true; Offer(gs, now, "pit-repair-time", repairTime, "sim_reports_repair_time_in_pit_stall", TeamMember.Mik, 5, 15, allowInPit: true); }
                double stood = (now - stoppedSinceUtc).TotalSeconds;
                // IR3 (Rob 28.11.): iRacing misst die Reifen beim Halt in der Box. Hat sich das Bild seit der Einfahrt geändert,
                // sagt Mik es einmal pro Halt kurz an.
                if (!tyreReportSpoken && call == null && stood >= 1.5 && PitTyreReport.Applies())
                {
                    var reading = PitTyreReport.Read(gs);
                    if (reading != null && PitTyreReport.Changed(tyresAtEntry, reading))
                    {
                        tyreReportSpoken = true; tyresAtEntry = reading;
                        PitTyreReport.NoteReading(now);
                        string tyres = PitTyreReport.Compose(reading, variant++);
                        if (tyres != null) Offer(gs, now, "pit-tyre-report", tyres, "iracing_tyre_values_measured_in_pit_stall", TeamMember.Mik, 4, 25, allowInPit: true);
                    }
                }
                // 0.53.3 (iRacing Summit Point 12.12.): Nach „Das können wir hier nicht reparieren“ (iRacing-Status 105) kam
                // „Kopf hoch, das Auto wird wieder fahrbar“. Ohne mögliche Reparatur kein Warten auf die Reparatur.
                bool canRepair = lastServiceError != 105;
                if (canRepair && race && pitDamaged && !penaltyVisit && !s.IsDNF && !repairFirst && stood >= RepairFirstSeconds)
                { repairFirst = true; Offer(gs, now, "pit-repair-wait", RepairWait((int)stood, false, variant++), "measured_standstill_in_pit_with_damage", TeamMember.Ben, 4, 15); }
                else if (canRepair && race && pitDamaged && !penaltyVisit && !s.IsDNF && !repairSecond && stood >= RepairSecondSeconds)
                { repairSecond = true; Offer(gs, now, "pit-repair-wait", RepairWait((int)stood, true, variant++), "measured_standstill_in_pit_with_damage", TeamMember.Ben, 4, 15); }
            }
            else if (!inPit) stoppedSinceUtc = DateTime.MinValue;
            if (!inPit && wasInPit)
            {
                // LMU Sebring 23.11.: Die Startaufstellung verließ die Boxengasse in der Formationsphase; bei Grün kam „Rob, du bist
                // raus“ statt des Startspruchs. Nur eine Boxenausfahrt im laufenden Rennen ist ein Wiedereinsetzen.
                exitUtc = race && green && s.CompletedLaps >= 1 ? now : DateTime.MinValue;
                pitDamaged = Major(gs.CarDamageData); arrivalSpoken = repairFirst = repairSecond = repairTimeSpoken = tyreReportSpoken = false;
                ImpactRepaired(gs);
            }
            wasInPit = inPit;
            if (race && green && !inPit && !s.IsDNF && exitUtc != DateTime.MinValue && (now - exitUtc).TotalSeconds >= 3 && call == null)
            {
                exitUtc = DateTime.MinValue;
                Nearest(tracks, gs, out double ahead, out string aheadClass, out double behind, out string behindClass);
                Offer(gs, now, "pit-rejoin", Rejoin(name, s.ClassPosition, ahead, aheadClass, behind, behindClass, variant++), "pit_exit_measured_track_positions", TeamMember.Ben, 4, 12);
                return;
            }

            // 3. Dringender Boxenruf und Erinnerungen, bis das Auto in der Gasse ist.
            if (severe && !inPit && green && call == null && !urgentSpoken && damageReportStartedUtc != DateTime.MinValue &&
                now >= damageReportStartedUtc && now - damageReportStartedUtc < CombinedDamageWindow)
            {
                LiveDiagnostics.Decision("pit-urgent-damage", "suppressed", "damage_assessment_already_said_box", null);
                urgentSpoken = true; lastUrgentUtc = now;
            }
            if (severe && !inPit && green && call == null && (!urgentSpoken || reminders < 2 && (now - lastUrgentUtc).TotalSeconds >= ReminderSeconds))
            {
                string text = !urgentSpoken ? Urgent(name, lostCorner, lostWheel, variant++) : Reminder(name, variant++);
                Offer(gs, now, "pit-urgent-damage", text, lostWheel ? "wheel_detached" : lostCorner >= 0 ? "tyre_wear_jumped_to_100_percent" : "damage_level_destroyed",
                    TeamMember.Mik, 8, 12);
                if (urgentSpoken) reminders++;
                urgentSpoken = true; lastUrgentUtc = now;
            }

            // 4. Boxencrew bereit (Spielmeldung).
            if (gs.PitData.IsPitCrewReady && !wasCrewReady && !inPit && call == null)
                Offer(gs, now, "pit-crew-ready", CrewReady(variant++), "game_message_crew_ready_for_pitstop", TeamMember.Mik, 5, 10);
            wasCrewReady = gs.PitData.IsPitCrewReady;

            // 6. IR2 (Rob 28.11.): Boxenservice-Fehler der Sim (iRacing: zu weit vorn/hinten/links/rechts, schräg) sofort sagen.
            int service = gs.PitData.SimPitServiceStatus;
            if (inPit && service >= 100 && service <= 105 && service != lastServiceError && call == null)
            {
                lastServiceError = service;
                Offer(gs, now, "pit-service-status", ServiceError(service, variant++), "sim_pit_service_status_" + service, TeamMember.Mik, 6, 10, allowInPit: true);
            }
            else if (service < 100 && service != 0) lastServiceError = -1;
            else if (!inPit) lastServiceError = -1;

            // 7. IR2 (Rob 28.11., Simulator Controller „Impact“): Zeitverlust nach einem Treffer aus den Rundenzeiten davor und danach,
            //    mit der Frage, ob sich die Reparatur bis zum Ende lohnt.
            ObserveImpactLoss(gs, now, inPit, race, green);

            // 5. Aufgabe: ein paar gute Worte.
            if (race && s.IsDNF && !wasDnf && !retiredSpoken)
            {
                retiredSpoken = true;
                call = null;
                Offer(gs, now, "race-retired", Retired(name, variant++), "game_reports_dnf", TeamMember.Ben, 6, 20, allowInPit: true);
            }
            wasDnf = s.IsDNF;
        }

        private int lastServiceError = -1;
        private readonly System.Collections.Generic.List<float> cleanLaps = new System.Collections.Generic.List<float>(), afterLaps = new System.Collections.Generic.List<float>();
        private readonly System.Collections.Generic.List<float> cleanTops = new System.Collections.Generic.List<float>(), afterTops = new System.Collections.Generic.List<float>();
        private float lapTop;
        private int impactLap = -1;
        private float impactReference = float.NaN;
        private bool hadImpactDamage, lossSpoken;

        /// <summary>„Service: vier neue Reifen, 25 Liter, Fast Repair.“ null ohne eingestellten Service.</summary>
        internal static string ServicePlan(int flags, float fuel, int variant)
        {
            if (flags <= 0) return null;
            var parts = new System.Collections.Generic.List<string>();
            int tyres = (flags & 1) + (flags >> 1 & 1) + (flags >> 2 & 1) + (flags >> 3 & 1);
            if (tyres == 4) parts.Add(RadioLanguage.Get("pit_damage_watch.four_new_tyres"));
            else if ((flags & 3) == 3 && tyres == 2) parts.Add(RadioLanguage.Get("pit_damage_watch.two_new_fronts"));
            else if ((flags & 12) == 12 && tyres == 2) parts.Add(RadioLanguage.Get("pit_damage_watch.two_new_rears"));
            else if ((flags & 5) == 5 && tyres == 2) parts.Add(RadioLanguage.Get("pit_damage_watch.two_new_lefts"));
            else if ((flags & 10) == 10 && tyres == 2) parts.Add(RadioLanguage.Get("pit_damage_watch.two_new_rights"));
            else if (tyres > 0) parts.Add(tyres == 1 ? RadioLanguage.Get("pit_damage_watch.one_new_tyre") :
                tyres.ToString(RadioLanguage.Culture) + RadioLanguage.Get("pit_damage_watch.new_tyres"));
            else parts.Add(RadioLanguage.Get("pit_damage_watch.no_tyres"));
            if ((flags & 0x10) != 0 && fuel >= .5f) parts.Add(((int)Math.Round(fuel)).ToString(RadioLanguage.Culture) + RadioLanguage.Get("fuel_watch.litres"));
            else parts.Add(RadioLanguage.Get("pit_damage_watch.no_fuel"));
            if ((flags & 0x40) != 0) parts.Add(RadioLanguage.Get("pit_damage_watch.fast_repair"));
            string list = string.Join(", ", parts);
            return RadioVariants.At(variant,
                RadioLanguage.Format("pit_damage_watch.service_set", list),
                RadioLanguage.Format("pit_damage_watch.box_is_ready", list),
                RadioLanguage.Format("pit_damage_watch.we_re_doing", list),
                RadioLanguage.Format("pit_damage_watch.stop_set", list),
                RadioLanguage.Format("pit_damage_watch.the_pit_stop_plan", list),
                RadioLanguage.Format("pit_damage_watch.confirmed_we_re_doing", list));
        }

        internal static string ServiceError(int status, int variant)
        {
            switch (status)
            {
                case 100: return RadioVariants.At(variant, RadioLanguage.Get("pit_damage_watch.too_far_left_the_crew_can"),
                    RadioLanguage.Get("pit_damage_watch.you_re_too_far_left_in"),
                RadioLanguage.Get("pit_damage_watch.too_far_left_the_crew_can_2"),
                RadioLanguage.Get("pit_damage_watch.missed_the_box_you_re_off"),
                RadioLanguage.Get("pit_damage_watch.too_far_left_the_crew_can_3"),
                RadioLanguage.Get("pit_damage_watch.off_to_the_left_the_guys"));
                case 101: return RadioVariants.At(variant, RadioLanguage.Get("pit_damage_watch.too_far_right_the_crew_can"),
                    RadioLanguage.Get("pit_damage_watch.you_re_too_far_right_in"),
                RadioLanguage.Get("pit_damage_watch.too_far_right_the_crew_can_2"),
                RadioLanguage.Get("pit_damage_watch.missed_the_box_you_re_off_2"),
                RadioLanguage.Get("pit_damage_watch.too_far_right_the_crew_can_3"),
                RadioLanguage.Get("pit_damage_watch.off_to_the_right_the_guys"));
                case 102: return RadioVariants.At(variant, RadioLanguage.Get("pit_damage_watch.too_far_forward_the_crew_can"),
                    RadioLanguage.Get("pit_damage_watch.you_ve_rolled_past_the_marks"),
                RadioLanguage.Get("pit_damage_watch.rolled_too_far_the_crew_can"),
                RadioLanguage.Get("pit_damage_watch.past_the_marks_that_won_t"),
                RadioLanguage.Get("pit_damage_watch.too_far_forward_the_guys_can"),
                RadioLanguage.Get("pit_damage_watch.you_re_beyond_the_marks_the"));
                case 103: return RadioVariants.At(variant, RadioLanguage.Get("pit_damage_watch.too_far_back_the_crew_can"),
                    RadioLanguage.Get("pit_damage_watch.you_ve_stopped_short_too_far"),
                RadioLanguage.Get("pit_damage_watch.stopped_too_early_the_crew_can"),
                RadioLanguage.Get("pit_damage_watch.stopped_short_of_the_marks_that"),
                RadioLanguage.Get("pit_damage_watch.too_far_back_the_guys_can"),
                RadioLanguage.Get("pit_damage_watch.you_re_short_of_the_box"));
                case 104: return RadioLanguage.Get("pit_damage_watch.the_car_is_at_an_angle");
                default: return RadioLanguage.Get("pit_damage_watch.the_crew_says_we_can_t");
            }
        }

        /// <summary>Ein Treffer, der das Tempo kosten kann: iRacing-Reparaturbedarf, sonst Aero/Motor/Getriebe ab „leicht“.</summary>
        internal static bool ImpactDamage(CarDamageData d) =>
            d != null && (RepairPicture.Applies(d) ? d.RepairRequired == true || d.RepairOptional == true :
                d.OverallAeroDamage >= DamageLevel.MINOR && d.OverallAeroDamage != DamageLevel.UNKNOWN ||
                d.OverallEngineDamage >= DamageLevel.MINOR || d.OverallTransmissionDamage >= DamageLevel.MINOR);

        /// <summary>Restrunden: Rundenrennen aus der Rundenzahl, Zeitrennen aus Restzeit durch Rundenzeit; sonst -1.</summary>
        internal static int LapsLeft(SessionData s, float lapTime)
        {
            if (!s.SessionHasFixedTime && s.SessionNumberOfLaps > 0) return Math.Max(0, s.SessionNumberOfLaps - s.CompletedLaps);
            if (s.SessionTimeRemaining > 0 && lapTime > 10) return (int)Math.Floor(s.SessionTimeRemaining / lapTime);
            return -1;
        }

        /// <summary>
        /// „Seit dem Treffer verlierst du etwa 0,8 s pro Runde.“ Mit Reparaturzeit und Restrunden: lohnt die Reparatur (draußen
        /// mehr als Reparatur plus etwa 25 s Boxengasse), lohnt nicht (draußen weniger als die Reparatur) oder nur bei ohnehin fälligem Stopp.
        /// </summary>
        internal static string ImpactLossText(float loss, CarDamageData d, int lapsLeft, int variant, float topLossKmh = float.NaN)
        {
            string text = ImpactLossCore(loss, d, lapsLeft, variant);
            // IR2.4: Fehlt auf der Geraden deutlich Tempo, sagt Mik das dazu (Aero oder Motor).
            if (text != null && loss >= .3f && !float.IsNaN(topLossKmh) && topLossKmh >= 6)
            {
                string kmh = ((int)Math.Round(topLossKmh)).ToString(RadioLanguage.Culture);
                text += RadioLanguage.Format("pit_damage_watch.you_re_about_km_h_down", kmh);
            }
            return text;
        }

        private static string ImpactLossCore(float loss, CarDamageData d, int lapsLeft, int variant)
        {
            if (float.IsNaN(loss)) return null;
            if (loss < .3f)
                return RadioVariants.At(variant,
                    RadioLanguage.Get("pit_damage_watch.the_hit_barely_costs_time_your"),
                    RadioLanguage.Get("pit_damage_watch.good_news_no_measurably_slower_laps"),
                    RadioLanguage.Get("pit_damage_watch.the_damage_barely_costs_anything_the"),
                    RadioLanguage.Get("pit_damage_watch.no_time_lost_since_the_contact"),
                    RadioLanguage.Get("pit_damage_watch.the_hit_hasn_t_slowed_you"),
                    RadioLanguage.Get("pit_damage_watch.lap_times_as_before_the_damage"));
            string perLap = RadioLanguage.Num(loss, "0.0");
            string text = RadioVariants.At(variant,
                RadioLanguage.Format("pit_damage_watch.since_the_hit_you_re_losing", perLap),
                RadioLanguage.Format("pit_damage_watch.the_damage_is_costing_you_around", perLap),
                RadioLanguage.Format("pit_damage_watch.the_hit_is_costing_about_seconds", perLap),
                RadioLanguage.Format("pit_damage_watch.about_seconds_a_lap_slower_since", perLap),
                RadioLanguage.Format("pit_damage_watch.damage_around_seconds_lost_per_lap", perLap),
                RadioLanguage.Format("pit_damage_watch.you_re_losing_roughly_seconds_a", perLap));
            if (d == null || lapsLeft <= 0) return text;
            int outside = (int)Math.Round(loss * lapsLeft);
            if (d.RepairRequired == true && d.RepairSecondsRequired > 0)
                return text + RadioLanguage.Format("pit_damage_watch.the_mandatory_repair_takes_seconds_it", (int)Math.Round(d.RepairSecondsRequired));
            if (d.RepairOptional != true || !(d.RepairSecondsOptional > 0)) return text;
            int repair = (int)Math.Round(d.RepairSecondsOptional);
            string laps = lapsLeft.ToString(RadioLanguage.Culture);
            if (outside < repair)
                return text + RadioLanguage.Format("pit_damage_watch.repair_seconds_over_laps_you_only", repair, laps, outside);
            if (outside > repair + 25)
                return text + RadioLanguage.Format("pit_damage_watch.repair_seconds_over_laps_you_d", repair, laps, outside);
            return text + RadioLanguage.Format("pit_damage_watch.repair_seconds_about_out_there_only", repair, outside);
        }

        private int lapStartIncidents = -1;
        private bool limiterOnTrackThisLap;

        private void ObserveImpactLoss(GameStateData gs, DateTime now, bool inPit, bool race, bool green)
        {
            var s = gs.SessionData;
            if (!race || s.IsDNF || s.IsDisqualified) return;
            bool damaged = ImpactDamage(gs.CarDamageData);
            if (damaged && !hadImpactDamage && impactLap < 0 && green)
            {
                impactLap = s.CompletedLaps; afterLaps.Clear(); lossSpoken = false;
                impactReference = cleanLaps.Count == 0 ? float.NaN : cleanLaps.Skip(Math.Max(0, cleanLaps.Count - 2)).Average();
                LiveDiagnostics.Decision("damage-time-loss", "armed", "impact_at_lap_" + impactLap + ";reference_s=" + (float.IsNaN(impactReference) ? "-" : impactReference.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)));
            }
            hadImpactDamage = damaged;
            if (!inPit && green && gs.PositionAndMotionData.CarSpeed > lapTop) lapTop = gs.PositionAndMotionData.CarSpeed;
            int incidentsNow = s.CurrentIncidentCount >= 0 && s.CurrentIncidentCount < 10000 ? s.CurrentIncidentCount : -1;
            if (gs.PitData.limiterStatus == PitData.LimiterStatus.ACTIVE && !inPit && !gs.PitData.InPitlane) limiterOnTrackThisLap = true;
            if (s.IsNewLap)
            {
                float t = s.LapTimePrevious, top = lapTop; lapTop = 0;
                // 0.50 (iRacing Suzuka 06.12.): Runde 6 mit 4x-Kontakt und 0,6 s Begrenzer galt als „sauber“; daraus wurden „0,8 s Verlust pro
                // Runde“ (echt: 0,13 s). Sauber heißt jetzt auch: keine neuen Vorfallpunkte und kein Begrenzer auf der Strecke.
                bool noIncidents = incidentsNow < 0 || lapStartIncidents < 0 || incidentsNow == lapStartIncidents;
                bool clean = s.PreviousLapWasValid && t > 10 && t < 3600 && !inPit && !gs.PitData.OnInLap && !gs.PitData.OnOutLap && green &&
                    noIncidents && !limiterOnTrackThisLap;
                lapStartIncidents = incidentsNow; limiterOnTrackThisLap = false;
                if (impactLap < 0) { if (clean) { cleanLaps.Add(t); cleanTops.Add(top); if (cleanLaps.Count > 4) { cleanLaps.RemoveAt(0); cleanTops.RemoveAt(0); } } }
                else if (clean && s.CompletedLaps > impactLap + 1) { afterLaps.Add(t); afterTops.Add(top); }
            }
            if (impactLap >= 0 && !lossSpoken && afterLaps.Count >= 2 && !float.IsNaN(impactReference) && call == null && !inPit && green)
            {
                lossSpoken = true;
                float after = afterLaps.Skip(afterLaps.Count - 2).Average(), loss = after - impactReference;
                // IR2.4: Topspeed vor und nach dem Treffer (Mittel der letzten zwei sauberen Runden), in km/h.
                float topLoss = cleanTops.Count >= 1 && afterTops.Count >= 2 && cleanTops.All(v => v > 10) && afterTops.All(v => v > 10)
                    ? (cleanTops.Skip(Math.Max(0, cleanTops.Count - 2)).Average() - afterTops.Skip(afterTops.Count - 2).Average()) * 3.6f : float.NaN;
                string text = ImpactLossText(loss, gs.CarDamageData, LapsLeft(s, after), variant++, topLoss);
                if (text != null) Offer(gs, now, "damage-time-loss", text, "measured_lap_times_before_and_after_impact;loss_s=" + loss.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), TeamMember.Mik, 4, 20);
            }
        }

        /// <summary>Nach der Boxenausfahrt: Wurde repariert, beginnt die Messung neu.</summary>
        private void ImpactRepaired(GameStateData gs)
        {
            if (ImpactDamage(gs.CarDamageData)) return;
            impactLap = -1; afterLaps.Clear(); afterTops.Clear(); lossSpoken = false; hadImpactDamage = false;
        }

        private static void Nearest(TrackAwareness tracks, GameStateData gs, out double ahead, out string aheadClass, out double behind, out string behindClass)
        {
            ahead = behind = -1; aheadClass = behindClass = null;
            var snap = tracks?.Snapshot;
            if (snap == null || snap.SessionId != gs.SessionData.SessionId) return;
            var cars = snap.Cars.Where(c => !c.InPits && c.SpatiallyConsistent && c.RouteGapM.HasValue && c.TrackIntervalSeconds.HasValue).ToArray();
            var a = cars.Where(c => c.RouteGapM > 0).OrderBy(c => c.RouteGapM).FirstOrDefault();
            var b = cars.Where(c => c.RouteGapM < 0).OrderByDescending(c => c.RouteGapM).FirstOrDefault();
            if (a != null) { ahead = Math.Abs(a.TrackIntervalSeconds.Value); aheadClass = MulticlassTraffic.OtherClass(a) ? a.ClassLabel : null; }
            if (b != null) { behind = Math.Abs(b.TrackIntervalSeconds.Value); behindClass = MulticlassTraffic.OtherClass(b) ? b.ClassLabel : null; }
        }

        private void Offer(GameStateData gs, DateTime now, string topic, string text, string evidence, TeamMember member, int priority, int seconds, bool allowInPit = false)
        {
            bool pitTopic = topic == "pit-arrival-support" || topic == "pit-repair-wait" || topic == "pit-repair-time" || allowInPit;
            call = new ObservedRaceCall
            {
                Topic = topic, Text = text, Evidence = evidence, Member = member, Priority = priority, Position = -1,
                SessionId = gs.SessionData.SessionId, SessionType = gs.SessionData.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(seconds),
                AllowPitlane = pitTopic,
                AdditionalValidity = live => pitTopic ? (topic != "pit-repair-wait" || live.PitData.InPitlane) : !live.PitData.InPitlane
            };
            LiveDiagnostics.Decision(topic, "detected", evidence, text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, Func<TeamMember, bool> enabled)
        {
            if (call != null && call.Topic == "pit-urgent-damage" && call.DeliveryStartedUtc != DateTime.MinValue) urgentStartedUtc = call.DeliveryStartedUtc;
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (call == null || busy || !enabled(call.Member)) return null;
            return call.TryReserve(now) ? call : null;
        }
    }

    /// <summary>
    /// Schadensbild für Simulationen ohne Bauteilwerte (iRacing, Rob 27.11.: „er erkennt meinen Schaden nicht im Detail“).
    /// Belegt sind Pflicht- und optionale Reparatur, die Art des Vorfalls, die Wucht (Beschleunigung) und in der Box die
    /// Reparaturzeit. Bauteile werden nicht erfunden.
    /// </summary>
    internal static class RepairPicture
    {
        /// <summary>irsdk_IncidentFlags, untere 8 Bit.</summary>
        internal static string IncidentKind(int flags)
        {
            switch (flags & 0xFF)
            {
                case 1: return "control";
                case 2: case 3: return "offtrack";
                case 4: case 5: case 6: return "wall";
                case 7: case 8: return "car";
                default: return null;
            }
        }

        internal static int KindRank(string kind) => kind == "car" ? 4 : kind == "wall" ? 3 : kind == "control" ? 2 : kind == "offtrack" ? 1 : 0;

        internal static bool Applies(CarDamageData d) => d != null && d.RepairRequired.HasValue;

        internal static string Duration(float seconds)
        {
            int s = (int)Math.Round(seconds);
            if (s < 60) return s.ToString(RadioLanguage.Culture) + RadioLanguage.Get("active_race_observer.seconds");
            return (s / 60).ToString(RadioLanguage.Culture) + ":" + (s % 60).ToString("00", RadioLanguage.Culture) + RadioLanguage.Get("local_answers.minutes");
        }

        /// <summary>Wucht und Art in Worten, null ohne belastbaren Wert.</summary>
        internal static string Impact(CarDamageData d)
        {
            if (d == null || d.ImpactPeakG < 4) return null;
            int g = (int)Math.Round(d.ImpactPeakG);
            string where = d.ImpactKind == "wall" ? RadioLanguage.Get("pit_damage_watch.into_the_barrier")
                : d.ImpactKind == "car" ? RadioLanguage.Get("pit_damage_watch.with_another_car") : "";
            // 0.50 (iRacing Suzuka 06.12.): „Leichter Einschlag, rund 6 g“ mit Pflichtreparatur – 6 g ist ein deutlicher Treffer.
            string how = g >= 40 ? RadioLanguage.Get("pit_damage_watch.very_heavy_impact")
                : g >= 15 ? RadioLanguage.Get("pit_damage_watch.heavy_impact")
                : g >= 6 ? RadioLanguage.Get("pit_damage_watch.solid_hit")
                : RadioLanguage.Get("pit_damage_watch.light_contact");
            return how + where + RadioLanguage.Get("pit_damage_watch.around") + g + " g";
        }

        /// <summary>Gesprochener Befund. Ohne Reparaturzeit, damit derselbe Schaden denselben Satz ergibt.</summary>
        internal static string Report(CarDamageData d, bool brief, bool includeAdvice, out bool serious)
        {
            serious = d.RepairRequired == true;
            var parts = new System.Collections.Generic.List<string>();
            string impact = Impact(d);
            if (impact != null) parts.Add(impact + ".");
            // 0.50 (iRacing Suzuka 06.12.): „So ist das Auto nicht rennfähig. Komm an die Box“ – danach fuhr Rob 2:03,742, 0,13 s über
            // seiner Bestzeit. Die Pflichtreparatur sagt nur, was beim nächsten Stopp gemacht wird; ob das Auto langsamer ist, misst die
            // Rundenzeit. Die Box empfiehlt die Meatball-Flagge (Rennleitung) oder der gemessene Zeitverlust, nicht dieser Befund.
            if (d.RepairRequired == true && d.RepairOptional == true)
                parts.Add(RadioLanguage.Get("pit_damage_watch.mandatory_repair_pending_plus_optional_repairs"));
            else if (d.RepairRequired == true)
                parts.Add(RadioLanguage.Get("pit_damage_watch.mandatory_repair_pending"));
            else if (d.RepairOptional == true)
                parts.Add(RadioLanguage.Get("pit_damage_watch.only_optional_repairs_reported_the_car"));
            else
                return brief ? RadioLanguage.Get("pit_damage_watch.no_repairs_reported")
                    : RadioLanguage.Get("pit_damage_watch.iracing_reports_no_repairs_needed_if");
            if (serious && d.FastRepairsLeft > 0)
                parts.Add(d.FastRepairsLeft == 1 ? RadioLanguage.Get("pit_damage_watch.one_fast_repair_left")
                    : RadioLanguage.Format("pit_damage_watch.fast_repairs_left", d.FastRepairsLeft));
            if (!brief) parts.Add(RadioLanguage.Get("pit_damage_watch.iracing_doesn_t_report_individual_parts"));
            // 0.53.3 (iRacing Summit Point 12.12.): Mik sagte „Fährt sich das Auto normal, bleib draußen“, vier Sekunden nachdem Ben
            // „Meatball für uns, ab in die Box“ gesagt hatte. Mit Reparaturflagge gibt es nur eine Ansage: rein.
            if (serious && includeAdvice && d.RepairFlag) parts.Add(RadioLanguage.T("Die Reparaturflagge ist draußen: diese Runde rein.",
                "The repair flag is out: box this lap.", "Bandera de reparación: entra esta vuelta."));
            else if (serious && includeAdvice) parts.Add(d.ImpactPeakG >= 40
                ? RadioLanguage.Get("pit_damage_watch.if_anything_feels_odd_after_that")
                : RadioLanguage.Get("pit_damage_watch.if_the_car_feels_normal_stay"));
            return string.Join(" ", parts);
        }

        /// <summary>Reparaturzeit beim Stopp, null ohne aktive Reparatur.</summary>
        internal static string PitTime(CarDamageData d)
        {
            if (d == null || d.RepairSecondsRequired <= 0 && d.RepairSecondsOptional <= 0) return null;
            string req = d.RepairSecondsRequired > 0 ? Duration(d.RepairSecondsRequired) + RadioLanguage.Get("pit_damage_watch.mandatory") : null;
            string opt = d.RepairSecondsOptional > 0 ? Duration(d.RepairSecondsOptional) + RadioLanguage.Get("pit_damage_watch.optional") : null;
            string what = req != null && opt != null ? req + RadioLanguage.Get("session_debrief.plus") + opt : req ?? opt;
            return RadioLanguage.Get("pit_damage_watch.repair") + what + "." + (opt == null ? "" :
                RadioLanguage.Get("pit_damage_watch.you_can_skip_the_optional_part"));
        }
    }
}
