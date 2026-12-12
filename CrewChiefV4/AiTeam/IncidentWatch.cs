using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CrewChiefV4.Events;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Reaktion des Teams auf Zwischenfälle, ohne KI und deshalb sofort:
    /// Kontakt (Mik meldet sich, wenige Sekunden später Schadensbild aus der Telemetrie),
    /// Dreher/Stillstand (Hinweis auf den Verkehr), neue Strafe (Ben), ungültige Runde (Mik).
    /// Liest nur den GameState, Texte enthalten nur Werte aus der Telemetrie.
    /// </summary>
    /// <summary>Lage nach einem Zwischenfall, sobald der Wagen wieder fährt. Grundlage für Bens Bewertung.</summary>
    public class DamageAssessment
    {
        public int PositionBefore;
        public int PositionNow;
        public bool Serious;
        /// <summary>Lokaler Bericht ohne KI (Ersatz, wenn die KI nicht erreichbar ist).</summary>
        public string LocalReport;
    }

    public class IncidentWatch
    {
        public static readonly TimeSpan DamageCheckDelay = TimeSpan.FromSeconds(4);
        public static readonly TimeSpan DamageCheckMaxDelay = TimeSpan.FromSeconds(25);

        private DateTime lastContactUtc = DateTime.MinValue;
        private DateTime pendingDamageCheckUtc = DateTime.MinValue;
        private DateTime lastFastUtc = DateTime.MinValue;
        private DateTime lastStopUtc = DateTime.MinValue;
        /// <summary>Wann Mik zuletzt nach einem Stillstand nachgefragt hat (RaceRoom 27.11.: Mik und Ben reagierten auf denselben Dreher).</summary>
        internal static DateTime LastStopCheckUtc = DateTime.MinValue;
        /// <summary>iRacing Snetterton 27.11.: eine eingerollte schwarze Flagge für 0,5 s wurde zu „Slow-down-Strafe“ und sofort
        /// „Strafe abgesessen“. Ein Slow-down zählt erst, wenn er 2 s ansteht.</summary>
        internal static readonly TimeSpan SlowDownConfirm = TimeSpan.FromSeconds(2);
        private DateTime slowDownSinceUtc = DateTime.MinValue;
        private bool slowDownAnnounced;
        /// <summary>Allgemeine Strafe („Art unbekannt“) zuletzt gesagt; die Schwarze Flagge der Rennleitung ist dasselbe Ereignis.</summary>
        internal static DateTime LastGenericPenaltyUtc = DateTime.MinValue;
        private int lastInvalidLap = -1;
        private int lastReportedCutWarnings = -1;
        private readonly RaceRadioLanguage language = new RaceRadioLanguage();
        // Compatibility name: speed loss alone proves a strong slowdown, not an actual spin.
        public int Spins { get; private set; }
        public int TrackLimitWarnings { get; private set; }
        public int InvalidLaps { get; private set; }
        public int Penalties { get; private set; }
        private string penaltyCall;

        /// <summary>Neue Strafe als Pflichtmeldung, einmal abholbar; null = keine.</summary>
        internal string TakePenaltyCall() { string c = penaltyCall; penaltyCall = null; return c; }
        public int OffTracks { get; private set; }
        private DateTime offTrackSinceUtc = DateTime.MinValue;
        private bool offTrackCounted;
        private DateTime lastOffTrackCallUtc = DateTime.MinValue;
        /// <summary>
        /// AMS2 Buenos Aires 04.12.: AMS2 und RaceRoom melden den Untergrund nicht an Crew Chief. Die schnelle Fahrdynamik sieht die
        /// Räder trotzdem; mindestens drei Räder draußen gelten dann ebenfalls als Ausritt (Tests ersetzen die Quelle).
        /// </summary>
        internal Func<DateTime, bool> DynamicsOffTrack = now => DynamicsSampler.Analyzer.OffTrackNow(now);
        private int positionBeforeIncident;
        private DamageAssessment assessment;
        // AMS2 meldet gelegentlich kurz Platz 1 (Spieler taucht als Gegner auf) → Median statt Einzelwert
        private readonly List<KeyValuePair<DateTime, int>> recentPositions = new List<KeyValuePair<DateTime, int>>();

        public void Reset()
        {
            lastContactUtc = pendingDamageCheckUtc = lastFastUtc = lastStopUtc = lastCheckUtc = LastStopCheckUtc = slowDownSinceUtc = LastGenericPenaltyUtc = DateTime.MinValue;
            slowDownAnnounced = false;
            lastInvalidLap = -1;
            lastReportedCutWarnings = -1;
            TrackLimitWarnings = Spins = InvalidLaps = Penalties = OffTracks = 0;
            offTrackSinceUtc = lastOffTrackCallUtc = DateTime.MinValue;
            offTrackCounted = false;
            positionBeforeIncident = 0;
            assessment = null;
            recentPositions.Clear();
        }

        private int StablePosition(int fallback)
        {
            if (recentPositions.Count == 0)
            {
                return fallback;
            }
            var sorted = recentPositions.Select(p => p.Value).OrderBy(p => p).ToList();
            return sorted[sorted.Count / 2];
        }

        /// <summary>Fällige Schadensbewertung (einmalig abholen), sonst null.</summary>
        public DamageAssessment TakeDamageAssessment()
        {
            var a = assessment;
            assessment = null;
            return a;
        }

        /// <summary>Ein Telemetrie-Tick. Liefert die fälligen Funksprüche (meist keinen).</summary>
        /// <summary>Strafart mit Grund, so wie das Spiel sie meldet.</summary>
        /// <summary>Offene Strafen in derselben Sitzung weniger geworden (abgesessen bzw. von der Rennleitung erledigt).</summary>
        internal static bool PenaltyServed(PenatiesData before, PenatiesData now, GameStateData current, GameStateData previous) =>
            before != null && now != null && current != null && previous != null &&
            current.SessionData.SessionId == previous.SessionData.SessionId && current.SessionData.SessionType == previous.SessionData.SessionType &&
            before.NumOutstandingPenalties > 0 && now.NumOutstandingPenalties >= 0 && now.NumOutstandingPenalties < before.NumOutstandingPenalties &&
            (current.SessionData.SessionPhase == SessionPhase.Green || current.SessionData.SessionPhase == SessionPhase.FullCourseYellow) &&
            // 0.52 (iRacing Le Mans 09.12.): Beim Wechsel Training → Quali sprang die Phase „Beendet → Grün“, die Strafe verschwand mit der
            // alten Session, und Ben sagte „Strafe abgesessen“. Abgesessen wird nur auf der Strecke, nicht durch einen Sessionwechsel.
            (previous.SessionData.SessionPhase == SessionPhase.Green || previous.SessionData.SessionPhase == SessionPhase.FullCourseYellow);

        internal static string ServedText(int stillOpen)
        {
            string text = RadioVariants.Pick("incident-penalty-served",
                RadioLanguage.Get("incident_watch.penalty_served_that_s_done"),
                RadioLanguage.Get("incident_watch.good_the_penalty_s_done_back"),
                RadioLanguage.Get("incident_watch.race_control_shows_the_penalty_as"),
                RadioLanguage.Get("incident_watch.penalty_cleared_focus_back_on_driving"),
                RadioLanguage.Get("incident_watch.penalty_done_time_to_attack_again"),
                RadioLanguage.Get("incident_watch.that_was_the_penalty_done_with"));
            if (stillOpen > 0)
                text += " " + (stillOpen == 1 ? RadioLanguage.Get("incident_watch.one_is_still_open")
                    : RadioLanguage.Format("incident_watch.still_open", stillOpen));
            return text;
        }

        internal static string DetailedPenalty(PenatiesData.DetailedPenaltyType type, PenatiesData.DetailedPenaltyCause cause)
        {
            string what;
            switch (type)
            {
                case PenatiesData.DetailedPenaltyType.STOP_AND_GO: what = RadioLanguage.Get("incident_watch.a_stop_and_go_penalty"); break;
                case PenatiesData.DetailedPenaltyType.DRIVE_THROUGH: what = RadioLanguage.Get("incident_watch.a_drive_through_penalty"); break;
                case PenatiesData.DetailedPenaltyType.TEN_SECONDS: what = RadioLanguage.Get("incident_watch.a_ten_second_penalty"); break;
                default: what = RadioLanguage.Get("incident_watch.a_penalty"); break;
            }
            string why;
            switch (cause)
            {
                case PenatiesData.DetailedPenaltyCause.SPEEDING_IN_PITLANE: why = RadioLanguage.Get("incident_watch.for_speeding_in_the_pit_lane"); break;
                case PenatiesData.DetailedPenaltyCause.FALSE_START: why = RadioLanguage.Get("incident_watch.for_a_false_start"); break;
                case PenatiesData.DetailedPenaltyCause.CUT_TRACK: why = RadioLanguage.Get("incident_watch.for_cutting_the_track"); break;
                case PenatiesData.DetailedPenaltyCause.EXITING_PITS_UNDER_RED: why = RadioLanguage.Get("incident_watch.for_leaving_the_pits_on_red"); break;
                case PenatiesData.DetailedPenaltyCause.ILLEGAL_PASS_ROLLING_BEFORE_GREEN:
                case PenatiesData.DetailedPenaltyCause.ILLEGAL_PASS_FCY_BEFORE_GREEN: why = RadioLanguage.Get("incident_watch.for_passing_before_green"); break;
                case PenatiesData.DetailedPenaltyCause.IGNORED_BLUE_FLAG: why = RadioLanguage.Get("incident_watch.for_ignoring_blue_flags"); break;
                default: why = ""; break;
            }
            return what + why;
        }

        private bool lastNativeInvalid;
        private static int adviceVariant;
        /// <summary>Letzter Kontakt/Schadensanstieg mit eigenem Schadensbericht (die Zahlenmeldung schweigt dann).</summary>
        internal static DateTime LastDamageEventUtc = DateTime.MinValue;
        /// <summary>
        /// LMU 21.11.: Ein Abflug mit Einschlag brachte in zwei Sekunden „Du bist von der Strecke“, „Puh, das hat gekracht“ und
        /// „Alles gut bei dir?“. Pro Zwischenfall fragt Mik einmal nach; nur ein harter Einschlag darf eine frühere,
        /// leichtere Nachfrage noch ablösen.
        /// </summary>
        internal static readonly TimeSpan OneCheckPerIncident = TimeSpan.FromSeconds(12);
        private DateTime lastCheckUtc = DateTime.MinValue;
        internal bool RecentCheck(DateTime now) => lastCheckUtc != DateTime.MinValue && now >= lastCheckUtc && now - lastCheckUtc < OneCheckPerIncident;

        /// <summary>Ist die laufende Runde gestrichen? In LMU nach dem nativen Wert, sonst nach Crew Chiefs Rundengültigkeit.</summary>
        internal static bool CurrentLapInvalid(GameStateData gs, DateTime nowUtc)
        {
            var native = LMUNativeSnapshot.Fresh(nowUtc);
            return native != null ? native.LapInvalidated : gs != null && !gs.SessionData.CurrentLapIsValid;
        }

        public List<KeyValuePair<TeamMember, string>> Evaluate(GameStateData previous, GameStateData current, DateTime nowUtc, bool minimalMode)
        {
            var result = new List<KeyValuePair<TeamMember, string>>();
            if (previous == null || current == null || current.SessionData.SessionPhase != SessionPhase.Green ||
                current.SessionData.IsNewSession || previous.SessionData.SessionId != current.SessionData.SessionId ||
                previous.SessionData.SessionType != current.SessionData.SessionType)
            {
                return result;
            }
            bool inPit = current.PitData.InPitlane || previous.PitData.InPitlane;
            float kmh = current.PositionAndMotionData.CarSpeed * 3.6f;
            if (previous.SessionData.ClassPosition > 0)
            {
                recentPositions.Add(new KeyValuePair<DateTime, int>(nowUtc, previous.SessionData.ClassPosition));
            }
            recentPositions.RemoveAll(x => nowUtc - x.Key > TimeSpan.FromSeconds(15));

            // 1. Kontakt: Einschlagzeitpunkt hat sich geändert (AMS2, iRacing, rFactor 2 …) oder – für Spiele ohne
            //    Einschlagzeitpunkt wie RaceRoom und Assetto Corsa – ein Schadenswert ist gestiegen
            float impact = current.CarDamageData.LastImpactTime;
            bool impactChanged = impact > 0 && impact != previous.CarDamageData.LastImpactTime;
            bool heavyContact = impactChanged && (previous.PositionAndMotionData.CarSpeed * 3.6f - kmh > 40 || IsSerious(current.CarDamageData));
            if ((impactChanged || DamageIncreased(previous.CarDamageData, current.CarDamageData)) && !inPit)
            {
                if ((impactChanged || !IsSerious(current.CarDamageData)) && nowUtc - lastContactUtc > TimeSpan.FromSeconds(15) &&
                    (heavyContact || !RecentCheck(nowUtc)))
                {
                    result.Add(Say(TeamMember.Mik, impactChanged ? language.Contact(heavyContact) : language.DamageChanged()));
                    lastCheckUtc = nowUtc;
                }
                if (positionBeforeIncident <= 0)
                {
                    positionBeforeIncident = StablePosition(previous.SessionData.ClassPosition);
                }
                lastContactUtc = nowUtc;
                LastDamageEventUtc = nowUtc;
                if (current.SessionData.SessionType == SessionType.Race)
                    RaceChronicle.Current.Add(current, nowUtc, ChronicleKind.Contact, detail: impactChanged ? (heavyContact ? "einschlag_schwer" : "einschlag") : "schaden_gestiegen",
                        source: "schadensdaten", origin: DataOrigin.SimulatorReportedEvent, dedupe: TimeSpan.FromSeconds(15));
                Interlocked.Increment(ref adviceVariant);
                pendingDamageCheckUtc = nowUtc + DamageCheckDelay;
                // Preserve Joshua's driver check before the damage report after a proven heavy impact.
                // A serious damage change without an impact signal is reported immediately, without inventing a collision.
                if (IsSerious(current.CarDamageData) && !heavyContact)
                {
                    assessment = new DamageAssessment { PositionBefore=positionBeforeIncident,
                        PositionNow=current.SessionData.ClassPosition, Serious=true, LocalReport=DamageReport(current.CarDamageData) };
                    pendingDamageCheckUtc = DateTime.MinValue;
                    positionBeforeIncident = 0;
                }
            }
            // Bericht erst, wenn der Wagen wieder auf Tempo ist (dann stehen Schaden und Position fest), spätestens nach 25 s
            if (pendingDamageCheckUtc != DateTime.MinValue && nowUtc >= pendingDamageCheckUtc &&
                (IsSerious(current.CarDamageData) || kmh > 50 || nowUtc - lastContactUtc > DamageCheckMaxDelay))
            {
                pendingDamageCheckUtc = DateTime.MinValue;
                string report = DamageReport(current.CarDamageData);
                if (report != null)
                {
                    int before = positionBeforeIncident, nowPos = current.SessionData.ClassPosition;
                    if (before > 0 && nowPos > before)
                    {
                        report = RadioVariants.Pick("incident-dropped",
                            RadioLanguage.Format("incident_watch.you_ve_dropped_from_p_to", before, nowPos),
                            RadioLanguage.Format("incident_watch.that_cost_us_places_p_down", before, nowPos),
                            RadioLanguage.Format("incident_watch.we_re_p_now_we_were", nowPos, before),
                            RadioLanguage.Format("incident_watch.p_is_gone_you_re_p", before, nowPos),
                                RadioLanguage.Format("incident_watch.down_from_p_to_p_we", before, nowPos),
                                RadioLanguage.Format("incident_watch.now_p_was_p_settle_back", nowPos, before)) + report;
                    }
                    assessment = new DamageAssessment
                    {
                        PositionBefore = before, PositionNow = nowPos, Serious = IsSerious(current.CarDamageData), LocalReport = report,
                    };
                }
                positionBeforeIncident = 0;
            }

            // 2. Starker Geschwindigkeitsabfall: Ursache (Dreher, Bremsen, Kontakt) ist damit noch nicht belegt.
            if (kmh > 70)
            {
                lastFastUtc = nowUtc;
            }
            else if (kmh < 10 && !inPit && nowUtc - lastFastUtc < TimeSpan.FromSeconds(4) && nowUtc - lastStopUtc > TimeSpan.FromSeconds(30))
            {
                lastStopUtc = nowUtc;
                Spins++;
                string text = language.Stopped();
                float behind = current.SessionData.TimeDeltaBehind;
                if (current.SessionData.SessionType == SessionType.Race && behind >= 0.1f && behind < 15)
                {
                    string gap = SaraLocal.Seconds(behind);
                    text += RadioVariants.Pick("incident-stopped-gap",
                        RadioLanguage.Format("incident_watch.the_next_car_was_last_about", gap),
                        RadioLanguage.Format("incident_watch.about_to_the_car_behind_last", gap),
                        RadioLanguage.Format("incident_watch.the_car_behind_was_last_around", gap),
                        RadioLanguage.Format("incident_watch.last_gap_to_the_next_car", gap),
                            RadioLanguage.Format("incident_watch.last_gap_behind_was_around", gap),
                            RadioLanguage.Format("incident_watch.the_next_car_was_last_about_2", gap));
                }
                if (!RecentCheck(nowUtc)) { result.Add(Say(TeamMember.Mik, text)); lastCheckUtc = nowUtc; LastStopCheckUtc = nowUtc; }
            }

            // Ausritt: nur Spiele, die den Untergrund melden (RaceRoom z. B. nicht). Kurz übers Gras zählt nicht.
            bool offSurface = current.PenaltiesData.IsOffRacingSurface || DynamicsOffTrack != null && DynamicsOffTrack(nowUtc);
            if (offSurface && !inPit)
            {
                if (offTrackSinceUtc == DateTime.MinValue) offTrackSinceUtc = nowUtc;
                if (!offTrackCounted && nowUtc - offTrackSinceUtc > TimeSpan.FromSeconds(2))
                {
                    offTrackCounted = true;
                    OffTracks++;
                    if (!minimalMode && nowUtc - lastOffTrackCallUtc > TimeSpan.FromSeconds(20))
                    {
                        lastOffTrackCallUtc = nowUtc;
                        var conditions = current.Conditions != null ? current.Conditions.LatestConditions : null;
                        bool fresh = conditions != null && current.Now >= conditions.Time && current.Now-conditions.Time <= TimeSpan.FromSeconds(30);
                        bool wet = fresh && (conditions.TrackWetness >= ConditionsMonitor.TrackWetness.VeryLightlyWet && conditions.TrackWetness <= ConditionsMonitor.TrackWetness.ExtremelyWet ||
                            conditions.TrackStatus == ConditionsMonitor.TrackStatus.DAMP || conditions.TrackStatus == ConditionsMonitor.TrackStatus.WET ||
                            conditions.TrackStatus == ConditionsMonitor.TrackStatus.FLOODED);
                        string text = language.OffTrack(wet);
                        if (!wet && fresh && conditions.RainDensity > 0 && conditions.RainDensity <= 1) text += CrewSpeechPolicy.RainTrackHint;
                        if (!RecentCheck(nowUtc)) { result.Add(Say(TeamMember.Mik, text)); lastCheckUtc = nowUtc; }
                    }
                }
            }
            else
            {
                offTrackSinceUtc = DateTime.MinValue;
                offTrackCounted = false;
            }

            // 3. Neue Strafe
            var p = current.PenaltiesData;
            var pp = previous.PenaltiesData;
            string penalty = null, slowDownHint = "";
            bool slowDownRising = p.HasSlowDown && !pp.HasSlowDown;
            if (slowDownRising) slowDownSinceUtc = nowUtc;
            bool slowDownDue = p.HasSlowDown && !slowDownAnnounced && slowDownSinceUtc != DateTime.MinValue && nowUtc - slowDownSinceUtc >= SlowDownConfirm;
            bool nativeBlack = nowUtc >= NativeRaceControl.LastBlackUtc && nowUtc - NativeRaceControl.LastBlackUtc < TimeSpan.FromSeconds(15);
            if (p.HasDriveThrough && !pp.HasDriveThrough) penalty = RadioLanguage.Get("incident_watch.a_drive_through_penalty");
            else if (p.HasStopAndGo && !pp.HasStopAndGo) penalty = RadioLanguage.Get("incident_watch.a_stop_and_go_penalty");
            else if (p.HasTimeDeduction && !pp.HasTimeDeduction) penalty = RadioLanguage.Get("incident_watch.a_time_penalty");
            // 0.52 (iRacing Montreal 08.12.): „Wir haben eine Slow-down-Strafe; reduziere das Tempo entsprechend der Spielanzeige bekommen.“
            // Die Anweisung steckte im Strafnamen und landete mitten im Satz. Name und Anweisung sind jetzt getrennt.
            else if (slowDownDue) { slowDownAnnounced = true; penalty = RadioLanguage.Get("incident_watch.a_slow_down_penalty");
                slowDownHint = RadioVariants.Pick("incident-penalty-slowdown",
                    RadioLanguage.Get("incident_watch.lift_until_the_game_clears_it"),
                    RadioLanguage.Get("incident_watch.slow_down_the_display_tells_you"),
                    RadioLanguage.Get("incident_watch.ease_off_until_it_s_gone")); }
            // LMU 18.11. (Quali): Stop-and-go wurde nicht erkannt. LMU meldet Strafen als Spielmeldung, die Crew Chief in
            // Strafart und Grund übersetzt; die Anzahl offener Strafen bleibt dabei teils unverändert.
            else if (p.PenaltyType != pp.PenaltyType && p.PenaltyType != PenatiesData.DetailedPenaltyType.NONE) penalty = DetailedPenalty(p.PenaltyType, p.PenaltyCause);
            else if (p.NumOutstandingPenalties > pp.NumOutstandingPenalties && !slowDownRising)
            {
                // iRacing Montreal 27.11.: „Schwarz, diese Runde an die Box“ und gleich danach „eine Strafe, die Art meldet das Spiel nicht“.
                if (nativeBlack) LiveDiagnostics.Decision("incident-penalty", "suppressed", "same_black_flag_as_race_control", null);
                else { penalty = RadioLanguage.Get("incident_watch.a_penalty"); LastGenericPenaltyUtc = nowUtc; }
            }
            if (penalty != null)
            {
                Penalties++;
                LiveDiagnostics.Decision("incident-penalty", "detected", "type=" + p.PenaltyType + ";cause=" + p.PenaltyCause + ";open=" + p.NumOutstandingPenalties, penalty);
                if (current.SessionData.SessionType == SessionType.Race)
                    RaceChronicle.Current.Add(current, nowUtc, ChronicleKind.Penalty, detail: "typ=" + p.PenaltyType + ";grund=" + p.PenaltyCause,
                        source: "strafdaten", dedupe: TimeSpan.FromSeconds(30));
                bool serve = p.HasDriveThrough || p.HasStopAndGo || p.PenaltyType == PenatiesData.DetailedPenaltyType.STOP_AND_GO ||
                    p.PenaltyType == PenatiesData.DetailedPenaltyType.DRIVE_THROUGH;
                string got = RadioVariants.Pick("incident-penalty",
                    RadioLanguage.Format("incident_watch.we_ve_got", penalty),
                    RadioLanguage.Format("incident_watch.race_control_has_given_us", penalty),
                    RadioLanguage.Format("incident_watch.bad_news_for_us", penalty),
                    RadioLanguage.Format("incident_watch.it_s_official", penalty),
                    RadioLanguage.Format("incident_watch.heads_up_you_ve_been_given", penalty));
                string serveText = !serve ? "" : RadioVariants.Pick("incident-penalty-serve",
                    RadioLanguage.Get("incident_watch.it_has_to_be_served_in"),
                    RadioLanguage.Get("incident_watch.we_ll_serve_it_in_the"),
                    RadioLanguage.Get("incident_watch.it_means_a_trip_through_the"),
                    RadioLanguage.Get("incident_watch.we_have_to_take_it_in"),
                    RadioLanguage.Get("incident_watch.we_have_to_go_through_the"),
                    RadioLanguage.Get("incident_watch.we_ll_take_it_in_the"));
                // LMU 20.11.: Die Art kam nicht an („eine Strafe für uns“). Ehrlich sagen, wo Rob sie sieht.
                string unknownType = p.NumOutstandingPenalties > pp.NumOutstandingPenalties && !serve && !p.HasTimeDeduction && !p.HasSlowDown &&
                    p.PenaltyType == PenatiesData.DetailedPenaltyType.NONE
                    ? RadioLanguage.Get("incident_watch.the_game_doesn_t_say_which") : "";
                // Strafen sind Pflicht (Masterprompt Kap. 10): nicht nach 6 s verwerfen, sondern über die Warnungen, bis gesagt.
                penaltyCall = got + slowDownHint + serveText + unknownType;
                result.Add(Say(TeamMember.Ben, penaltyCall));
            }
            else if (PenaltyServed(pp, p, current, previous) && !(nowUtc >= NativeRaceControl.LastServedUtc && nowUtc - NativeRaceControl.LastServedUtc < TimeSpan.FromSeconds(30)) &&
                // Kurze Verwarnung ohne Ansage ist auch nichts „Abgesessenes“.
                !(pp.HasSlowDown && !p.HasSlowDown && !slowDownAnnounced) &&
                // 0.52 (iRacing Montreal 08.12., Training): sechsmal „Slow-down“ und gleich danach „Strafe erledigt“. Außerhalb des Rennens
                // ist eine abgefahrene Slow-down keine Meldung wert; im Rennen bleibt die Bestätigung.
                !(pp.HasSlowDown && !p.HasSlowDown && current.SessionData.SessionType != SessionType.Race))
            {
                NativeRaceControl.LastServedUtc = nowUtc;
                // Rob 20.11.: „Ihr müsst auch erkennen, wenn ich sie abgesessen habe.“
                LiveDiagnostics.Decision("incident-penalty-served", "detected", "open=" + pp.NumOutstandingPenalties + "->" + p.NumOutstandingPenalties, null);
                if (current.SessionData.SessionType == SessionType.Race)
                    RaceChronicle.Current.Add(current, nowUtc, ChronicleKind.PenaltyServed, source: "strafdaten", dedupe: TimeSpan.FromSeconds(30));
                result.Add(Say(TeamMember.Ben, ServedText(p.NumOutstandingPenalties)));
            }
            if (!p.HasSlowDown) { slowDownSinceUtc = DateTime.MinValue; slowDownAnnounced = false; }

            // 4. An invalid lap does not prove why it was invalidated. Only a mapped cut-warning
            // increase supports a track-limit comment; a warning need not invalidate the lap.
            int lap = current.SessionData.CompletedLaps;
            // LMU 20.11.: „Diese Runde ist nicht ungültig“ – LMU sagt nativ, ob die laufende Runde wirklich gestrichen ist.
            var native = LMUNativeSnapshot.Fresh(nowUtc);
            bool nowInvalid = native != null ? native.LapInvalidated : !current.SessionData.CurrentLapIsValid;
            bool wasInvalid = native != null ? lastNativeInvalid && !current.SessionData.IsNewLap : !previous.SessionData.CurrentLapIsValid;
            if (native != null) lastNativeInvalid = native.LapInvalidated;
            bool invalidated = !wasInvalid && nowInvalid && !inPit &&
                !current.PitData.OnOutLap && !previous.PitData.OnOutLap && !current.SessionData.IsNewLap && lap != lastInvalidLap;
            if (invalidated)
            {
                lastInvalidLap = lap;
                InvalidLaps++;
            }
            if (p.CutTrackWarnings < pp.CutTrackWarnings) lastReportedCutWarnings = -1;
            bool limitWarning = !inPit && pp.CutTrackWarnings >= 0 && p.CutTrackWarnings > pp.CutTrackWarnings &&
                p.CutTrackWarnings != lastReportedCutWarnings;
            if (limitWarning)
            {
                lastReportedCutWarnings = p.CutTrackWarnings;
                TrackLimitWarnings++;
            }
            // LMU liefert die Tracklimit-Punkte nativ; dann meldet Mik den Punktestand (LMUTrackLimitPoints) statt der Zählung.
            // LMU Sebring 23.11. (Rennen): Cut-Warnungen 1 → 2 → 3, kein Kommentar. LMU meldete Schritte je Punkt, zählte aber
            // keine Schritte (mTrackLimitsSteps blieb 0) – dann sagt auch die Punktewache nichts. Nur wenn LMU wirklich zählt,
            // übernimmt sie; sonst meldet Mik die Warnung aus der Zählung.
            if (limitWarning && native != null && native.StepsPerPoint > 0 && native.TrackLimitsSteps > 0) limitWarning = false;
            if (!minimalMode && (limitWarning || invalidated))
            {
                string text = limitWarning ? language.TrackLimit(TrackLimitWarnings > 1, invalidated)
                    : language.InvalidLap(InvalidLaps > 1);
                result.Add(Say(TeamMember.Mik, text));
            }
            return result;
        }

        /// <summary>Kurze Bilanz erfasster Ungültigkeiten, Cut-Warnungen, Verzögerungen und Strafen. Startet mit Leerzeichen.</summary>
        public string FinishSummary(int recordedInvalidLaps = -1)
        {
            var parts = new List<string>();
            int invalid = recordedInvalidLaps >= 0 ? recordedInvalidLaps : InvalidLaps;
            if (invalid > 0) parts.Add(Count(invalid, "incident_watch.invalid_lap_single", "incident_watch.invalid_lap_plural"));
            if (TrackLimitWarnings > 0) parts.Add(Count(TrackLimitWarnings, "incident_watch.track_limit_single", "incident_watch.track_limit_plural"));
            if (OffTracks > 0) parts.Add(Count(OffTracks, "incident_watch.off_track_single", "incident_watch.off_track_plural"));
            if (Spins > 0) parts.Add(Count(Spins, "incident_watch.spin_single", "incident_watch.spin_plural"));
            if (Penalties > 0) parts.Add(Count(Penalties, "incident_watch.penalty_single", "incident_watch.penalty_plural"));
            if (parts.Count == 0)
            {
                // Absence of an observed warning does not prove a penalty/incident-free race.
                return string.Empty;
            }
            string list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + RadioLanguage.Get("top_speed_watch.and") + parts[parts.Count - 1];
            return RadioLanguage.Get("incident_watch.summary") + list + "." + (InvalidLaps + OffTracks + Spins + Penalties >= 4
                ? RadioLanguage.Get("incident_watch.there_s_still_plenty_to_gain") : "");
        }

        private static string Count(int n, string oneKey, string manyKey)
        {
            return n == 1 ? RadioLanguage.Get(oneKey) : RadioLanguage.Format(manyKey, n);
        }

        /// <summary>Schadensbild in Worten, null wenn die Simulation keinen Schaden meldet bzw. kein Schadensmodell aktiv ist.</summary>
        public static string DamageReport(CarDamageData d, bool brief = false, bool includeAdvice = true, bool wheelsAlreadySaid = false)
        {
            // Im kurzen Routinebericht nur Werte ab 1 Prozent; die ausführliche Auskunft nennt weiter alles ab 0,05.
            var numeric = brief ? NumericDamageWatch.Report(d, 1f) : NumericDamageWatch.Report(d);
            if (!d.DamageEnabled) return numeric;
            // iRacing: keine Bauteile, aber Reparaturbedarf, Art und Wucht (Rob 27.11.).
            if (RepairPicture.Applies(d)) return RepairPicture.Report(d, brief, includeAdvice, out _);
            var parts = new List<string>();
            if (numeric != null) parts.Add(numeric.TrimEnd('.'));
            bool serious = false;
            bool wheelGone = AddWheels(wheelsAlreadySaid ? new List<string>() : parts, d, ref serious);
            Add(parts, RadioLanguage.Get("incident_watch.aero"), d.OverallAeroDamage, d.AeroDamagePercent, ref serious);
            AddBody(parts, d);
            Add(parts, RadioLanguage.Get("incident_watch.engine"), d.OverallEngineDamage, d.EngineDamagePercent, ref serious);
            Add(parts, RadioLanguage.Get("incident_watch.gearbox"), d.OverallTransmissionDamage, d.TransmissionDamagePercent, ref serious);
            // rF2/LMU leiten die Aufhängung nur aus verlorenen Rädern ab – dann ist das Rad schon genannt.
            string where = wheelGone ? null : SpokenCorner(d.SuspensionDamageStatus, DamageLevel.DESTROYED) ?? SpokenCorner(d.SuspensionDamageStatus, DamageLevel.MAJOR);
            if (where != null)
            {
                parts.Add(RadioLanguage.Format("incident_watch.suspension_heavily_damaged", where));
                serious = true;
            }
            else if (!wheelGone && (where = SpokenCorner(d.SuspensionDamageStatus, DamageLevel.MINOR)) != null)
            {
                parts.Add(RadioLanguage.Format("incident_watch.suspension_lightly_damaged", where));
            }
            where = SpokenCorner(d.BrakeDamageStatus, DamageLevel.DESTROYED) ?? SpokenCorner(d.BrakeDamageStatus, DamageLevel.MAJOR);
            if (where != null)
            {
                parts.Add(RadioLanguage.Format("incident_watch.brake_heavily_damaged", where));
                serious = true;
            }
            else if ((where = SpokenCorner(d.BrakeDamageStatus, DamageLevel.MINOR)) != null)
                parts.Add(RadioLanguage.Format("incident_watch.brake_lightly_damaged", where));
            // LMU 21.11.: Rad und Box hat der dringende Boxenruf gerade gesagt; die Bewertung ergänzt nur, was dazukommt.
            if (wheelsAlreadySaid && parts.Count == 0) return null;
            if (wheelsAlreadySaid)
            {
                string extra = string.Join(", ", parts) + ".";
                return RadioLanguage.Get("incident_watch.also") + extra;
            }
            if (parts.Count == 0)
            {
                if(d.OverallAeroDamage==DamageLevel.UNKNOWN || d.OverallEngineDamage==DamageLevel.UNKNOWN || d.OverallTransmissionDamage==DamageLevel.UNKNOWN)
                    // Rob 16.11.: „fehlen Messwerte“ half nicht weiter. Gemeldetes sagen, Fehlendes ehrlich und mit Handlungshinweis.
                    return d.OverallAeroDamage == DamageLevel.NONE || d.OverallEngineDamage == DamageLevel.NONE || d.OverallTransmissionDamage == DamageLevel.NONE
                        ? RadioLanguage.Get("incident_watch.the_game_reports_no_damage_as")
                        // LMU 18.11.: „liefert das Spiel hier nicht“ war falsch – die Werte kamen kurz danach. Nur sagen, was gerade fehlt.
                        : RadioLanguage.Get("incident_watch.no_damage_values_from_the_game");
                return brief ? RadioLanguage.Get("incident_watch.aero_engine_and_gearbox_reported_clear") :
                    RadioLanguage.Get("incident_watch.no_significant_damage_reported_to_aero");
            }
            string text = string.Join(", ", parts) + ".";
            text = char.ToUpper(text[0], RadioLanguage.Culture) + text.Substring(1);
            // LMU 18.11.: Rob verlor ein Rad und hörte „wenn sich das Auto komisch anfühlt“. Schwerer Schaden heißt Box, nicht vielleicht.
            if (!serious || !includeAdvice) return text;
            bool destroyed = PitDamageWatch.Destroyed(d) || d.OverallEngineDamage == DamageLevel.DESTROYED || wheelGone;
            // Rob 20.11.: nicht jedes Mal wortgleich. Die Formulierung wechselt mit jedem neuen Schadensereignis, bleibt aber für
            // dasselbe Ereignis gleich (die Gültigkeitsprüfung vergleicht den Text).
            int v = (int)((uint)Volatile.Read(ref adviceVariant) % 6);
            string[] urgent = {
                RadioLanguage.Get("incident_watch.box_now"),
                RadioLanguage.Get("incident_watch.box_now_we_ll_fix_it"),
                RadioLanguage.Get("incident_watch.box_now_we_can_t_carry"),
                RadioLanguage.Get("incident_watch.box_now_the_crew_is_ready"),
                RadioLanguage.Get("incident_watch.box_now_you_can_t_race"),
                RadioLanguage.Get("incident_watch.box_now_we_ll_take_care") };
            string[] soon = {
                RadioLanguage.Get("incident_watch.box_as_soon_as_you_can"),
                RadioLanguage.Get("incident_watch.box_when_it_s_safe_otherwise"),
                RadioLanguage.Get("incident_watch.box_when_it_suits_we_ll"),
                RadioLanguage.Get("incident_watch.box_at_the_next_chance_the"),
                RadioLanguage.Get("incident_watch.box_when_the_chance_comes_we"),
                RadioLanguage.Get("incident_watch.plan_your_way_in_and_box") };
            return text + (destroyed ? urgent[v] : soon[v]);
        }

        internal static string PitAdviceAfterDamage(GameStateData state)
        {
            if (state == null || state.SessionData.SessionType != SessionType.Race || state.SessionData.SessionPhase != SessionPhase.Green ||
                state.FlagData.isLocalYellow || state.PitData.InPitlane || state.PitData.PitWindow != PitWindow.Open ||
                state.PitData.HasRequestedPitStop || !state.CarDamageData.DamageEnabled) return null;
            return IsSerious(state.CarDamageData) ? DamagePitAdvicePhrase : null;
        }

        internal const string DamagePitAdvicePhrase = "Box diese Runde. Wir prüfen den Schaden.";

        public static bool DamageIncreased(CarDamageData before, CarDamageData now)
        {
            if (!now.DamageEnabled)
            {
                return false;
            }
            return Increased(before.OverallAeroDamage, now.OverallAeroDamage) || Increased(before.OverallEngineDamage, now.OverallEngineDamage) ||
                Increased(before.OverallTransmissionDamage, now.OverallTransmissionDamage) ||
                CornerDamageIncreased(before.SuspensionDamageStatus, now.SuspensionDamageStatus) ||
                CornerDamageIncreased(before.BrakeDamageStatus, now.BrakeDamageStatus) || BodyDamageIncreased(before, now);
        }

        private static bool CornerDamageIncreased(CornerData before, CornerData now)
        {
            for (int corner = 0; corner < 4; corner++)
                if (Increased(CornerLevel(before, corner), CornerLevel(now, corner))) return true;
            return false;
        }

        private static DamageLevel CornerLevel(CornerData data, int corner)
        {
            if (data == null) return DamageLevel.UNKNOWN;
            DamageLevel result = DamageLevel.UNKNOWN;
            foreach (var entry in data.cornersForEachStatus)
            {
                if (!(entry.Key is DamageLevel)) continue;
                int mask;
                switch (entry.Value)
                {
                    case CornerData.Corners.FRONT_LEFT: mask = 1; break;
                    case CornerData.Corners.FRONT_RIGHT: mask = 2; break;
                    case CornerData.Corners.REAR_LEFT: mask = 4; break;
                    case CornerData.Corners.REAR_RIGHT: mask = 8; break;
                    case CornerData.Corners.FRONTS: mask = 3; break;
                    case CornerData.Corners.REARS: mask = 12; break;
                    case CornerData.Corners.LEFTS: mask = 5; break;
                    case CornerData.Corners.RIGHTS: mask = 10; break;
                    case CornerData.Corners.ALL: mask = 15; break;
                    default: mask = 0; break;
                }
                if ((mask & (1 << corner)) != 0 && (DamageLevel)entry.Key > result) result = (DamageLevel)entry.Key;
            }
            return result;
        }

        // UNKNOWN (0) → bekannter Wert ist kein Schaden, sondern nur der erste gültige Messwert
        private static bool Increased(DamageLevel before, DamageLevel now)
        {
            return before != DamageLevel.UNKNOWN && now > before && now >= DamageLevel.MINOR;
        }

        private static void Add(List<string> parts, string name, DamageLevel level, float percent, ref bool serious)
        {
            string p = percent >= 1 ? " (" + Math.Round(percent) + RadioLanguage.Get("incident_watch.percent") : "";
            switch (level)
            {
                case DamageLevel.MINOR: parts.Add(RadioLanguage.Format("incident_watch.lightly_damaged", name) + p); break;
                case DamageLevel.MAJOR: parts.Add(RadioLanguage.Format("incident_watch.heavily_damaged", name) + p); serious = true; break;
                case DamageLevel.DESTROYED: parts.Add(RadioLanguage.Format("incident_watch.destroyed", name) + p); serious = true; break;
            }
        }

        public static bool IsSerious(CarDamageData d)
        {
            return d.RepairRequired == true ||
                d.OverallAeroDamage >= DamageLevel.MAJOR || d.OverallEngineDamage >= DamageLevel.MAJOR || d.OverallTransmissionDamage >= DamageLevel.MAJOR ||
                CornerText(d.SuspensionDamageStatus, DamageLevel.MAJOR) != null || CornerText(d.SuspensionDamageStatus, DamageLevel.DESTROYED) != null ||
                CornerText(d.BrakeDamageStatus, DamageLevel.MAJOR) != null || CornerText(d.BrakeDamageStatus, DamageLevel.DESTROYED) != null;
        }

        /// <summary>Welche Ecke(n) diesen Schadensgrad haben, auf Deutsch ("vorne links", "hinten"), null wenn keine.</summary>
        public static string CornerText(CornerData corners, DamageLevel level)
        {
            if (corners == null)
            {
                return null;
            }
            switch (corners.getCornersForStatus(level))
            {
                case CornerData.Corners.FRONT_LEFT: return "vorne links";
                case CornerData.Corners.FRONT_RIGHT: return "vorne rechts";
                case CornerData.Corners.REAR_LEFT: return "hinten links";
                case CornerData.Corners.REAR_RIGHT: return "hinten rechts";
                case CornerData.Corners.FRONTS: return "vorne";
                case CornerData.Corners.REARS: return "hinten";
                case CornerData.Corners.LEFTS: return "links";
                case CornerData.Corners.RIGHTS: return "rechts";
                case CornerData.Corners.ALL: return "rundum";
                default: return null;
            }
        }

        // CornerText bleibt deutsch (Daten für das Sprachmodell); gesprochen wird diese Fassung.
        private static string WheelName(int corner)
        {
            switch (corner)
            {
                case 0: return RadioLanguage.Get("driving_dynamics_watch.front_left");
                case 1: return RadioLanguage.Get("driving_dynamics_watch.front_right");
                case 2: return RadioLanguage.Get("driving_dynamics_watch.rear_left");
                default: return RadioLanguage.Get("driving_dynamics_watch.rear_right");
            }
        }

        /// <summary>Verlorene und platte Räder (rF2/LMU). true, wenn ein Rad fehlt.</summary>
        internal static bool AddWheels(List<string> parts, CarDamageData d, ref bool serious)
        {
            bool gone = false;
            for (int i = 0; i < 4; i++)
            {
                if (d.WheelDetached != null && d.WheelDetached.Length == 4 && d.WheelDetached[i])
                {
                    parts.Add(RadioLanguage.Format("incident_watch.the_wheel_is_gone", WheelName(i)));
                    gone = serious = true;
                }
                else if (d.WheelFlat != null && d.WheelFlat.Length == 4 && d.WheelFlat[i])
                {
                    parts.Add(RadioLanguage.Format("incident_watch.flat_tyre", WheelName(i)));
                    serious = true;
                }
            }
            return gone;
        }

        /// <summary>Dellen und abgerissene Teile in Worten (Stellen nur gezählt; ihre Lage am Auto ist nicht bestätigt).</summary>
        internal static void AddBody(List<string> parts, CarDamageData d)
        {
            if (d.PartsDetached == true)
                parts.Add(RadioLanguage.Get("incident_watch.parts_have_come_off"));
            if (d.DentSeverity == null || d.DentSeverity.Length != 8) return;
            int dented = d.DentSeverity.Count(v => v > 0), heavy = d.DentSeverity.Count(v => v >= 2);
            if (dented == 0) return;
            string where = dented == 1 ? RadioLanguage.Get("incident_watch.one_of_8_spots_dented")
                : dented + RadioLanguage.Get("incident_watch.of_8_spots_dented");
            if (heavy == dented) where += dented == 1 ? RadioLanguage.Get("incident_watch.badly") : RadioLanguage.Get("incident_watch.all_badly");
            else if (heavy > 0) where += heavy == 1 ? RadioLanguage.Get("incident_watch.one_badly") : ", " + heavy + RadioLanguage.Get("incident_watch.badly_2");
            parts.Add(where);
        }

        /// <summary>Mehr Dellen, neu abgerissene Teile oder ein neues Radproblem seit dem letzten Bild.</summary>
        internal static bool BodyDamageIncreased(CarDamageData before, CarDamageData now)
        {
            if (before == null || now == null) return false;
            if (before.PartsDetached == false && now.PartsDetached == true) return true;
            if (before.DentSeverity != null && now.DentSeverity != null && before.DentSeverity.Length == 8 && now.DentSeverity.Length == 8 &&
                now.DentSeverity.Sum() >= before.DentSeverity.Sum() + 2) return true;
            for (int i = 0; i < 4; i++)
            {
                if (before.WheelDetached != null && now.WheelDetached != null && before.WheelDetached.Length == 4 && now.WheelDetached.Length == 4 &&
                    !before.WheelDetached[i] && now.WheelDetached[i]) return true;
                if (before.WheelFlat != null && now.WheelFlat != null && before.WheelFlat.Length == 4 && now.WheelFlat.Length == 4 &&
                    !before.WheelFlat[i] && now.WheelFlat[i]) return true;
            }
            return false;
        }

        private static string SpokenCorner(CornerData corners, DamageLevel level)
        {
            if (corners == null || RadioLanguage.IsGerman)
            {
                return CornerText(corners, level);
            }
            switch (corners.getCornersForStatus(level))
            {
                case CornerData.Corners.FRONT_LEFT: return RadioLanguage.Get("incident_watch.front_left");
                case CornerData.Corners.FRONT_RIGHT: return RadioLanguage.Get("incident_watch.front_right");
                case CornerData.Corners.REAR_LEFT: return RadioLanguage.Get("incident_watch.rear_left");
                case CornerData.Corners.REAR_RIGHT: return RadioLanguage.Get("incident_watch.rear_right");
                case CornerData.Corners.FRONTS: return RadioLanguage.Get("incident_watch.at_the_front");
                case CornerData.Corners.REARS: return RadioLanguage.Get("incident_watch.at_the_rear");
                case CornerData.Corners.LEFTS: return RadioLanguage.Get("incident_watch.on_the_left");
                case CornerData.Corners.RIGHTS: return RadioLanguage.Get("incident_watch.on_the_right");
                case CornerData.Corners.ALL: return RadioLanguage.Get("incident_watch.all_round");
                default: return null;
            }
        }

        private static KeyValuePair<TeamMember, string> Say(TeamMember member, string text)
        {
            return new KeyValuePair<TeamMember, string>(member, text);
        }
    }
}
