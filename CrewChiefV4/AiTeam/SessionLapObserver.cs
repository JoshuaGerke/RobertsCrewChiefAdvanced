using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Bounded, local timed-lap and race personal-best observation. No network, audio or disk on the telemetry thread.</summary>
    public sealed class SessionLapObserver
    {
        private readonly NativeFieldEvents.RivalBestGate rivalBestGate = new NativeFieldEvents.RivalBestGate();
        private readonly List<ObservedRaceCall> pending = new List<ObservedRaceCall>();
        private int session = int.MinValue, lastLap = -1;
        private RadioVariantCursor improvements = new RadioVariantCursor(), rivalBests = new RadioVariantCursor();
        private readonly RadioVariantCursor firstValidVariants = new RadioVariantCursor();
        private readonly RadioVariantCursor nearBestVariants = new RadioVariantCursor();
        private readonly RadioVariantCursor sectorVariants = new RadioVariantCursor();
        private SessionType type = SessionType.Unavailable;
        private float personalBest = -1, classBest = -1;
        private DateTime lastRadio = DateTime.MinValue;
        // Zuletzt angesagte eigene Bestzeit dieser Sitzung (Rob 17.11., Bathurst): Der Allzeit-Rekord derselben Runde soll die
        // Zeit nicht ein zweites Mal vorlesen.
        private float announcedLapSeconds = -1;
        private DateTime announcedLapUtc = DateTime.MinValue;
        internal static readonly TimeSpan AnnouncedLapWindow = TimeSpan.FromSeconds(20);

        /// <summary>Wurde genau diese Rundenzeit gerade als eigene Bestzeit angesagt (oder steht sie zur Ansage an)?</summary>
        internal bool AnnouncedOwnLap(float seconds, DateTime now) =>
            Good(announcedLapSeconds) && Good(seconds) && Math.Abs(announcedLapSeconds - seconds) < .02f &&
            now >= announcedLapUtc && now - announcedLapUtc < AnnouncedLapWindow;
        internal static string TimedLapStartPhrase => RadioLanguage.Get("session_lap_observer.clock_s_running_first_timed_lap");
        internal static string TimedLapApproachPhrase => RadioLanguage.Get("session_lap_observer.your_first_flying_lap_is_coming");
        private bool firstTimedLapCalled, lastQualifyingLapOffered, firstFuelOffered, fuelBaselineReported, lastPracticeLapOffered;
        private int practiceLastVariant;

        /// <summary>Letzte Runde im Training – 5 Varianten je Sprache.</summary>
        internal static string PracticeLastLap(int variant)
        {
            string[] lines = RadioLanguage.Pick("session_lap_observer.last_lap_of_practice_the_clock");
            return lines[Math.Abs(variant) % lines.Length];
        }
        // Rob 17.11.: Im Quali/Training jede neue schnelle Runde nach einer Ausfahrt kurz anschieben und ab und zu sagen,
        // was auf die Bestzeit fehlt – leise, nicht zu oft.
        private int timedLapAttempts, lastGapLap = -100, gapVariant, startVariant;
        private DateTime lastGapUtc = DateTime.MinValue;
        private bool wasInPit, pendingQualiTarget;

        /// <summary>Ansage zum Start einer schnellen Runde; <paramref name="attempt"/> 0 = erste der Session.</summary>
        internal static string TimedLapStart(int attempt, string name, int variant)
        {
            string n = string.IsNullOrWhiteSpace(name) ? "" : name;
            string namePrefix = n.Length > 0 ? ", " + n : "";
            string[] pool = RadioLanguage.Pick(attempt <= 0
                ? "session_lap_observer.timed_lap_start_first"
                : "session_lap_observer.timed_lap_start_again");
            return pool[((variant % pool.Length) + pool.Length) % pool.Length].Replace("{0}", namePrefix);
        }

        /// <summary>Kurzer Zwischenstand zur Bestzeit der Klasse (Quali/Training).</summary>
        internal static string GapToBest(float gap, int position, string leader, int variant)
        {
            string g = RadioLanguage.Num(gap, gap < 1 ? "0.000" : "0.00");
            string p = position > 0 ? position.ToString(RadioLanguage.Culture) : null;
            string who = string.IsNullOrWhiteSpace(leader) ? null : leader;
            if (gap <= 0)
                return Of(variant, RadioLanguage.Get("session_lap_observer.you_ve_got_the_fastest_time"),
                    RadioLanguage.Get("session_lap_observer.top_of_the_timesheet_add_to"),
                    RadioLanguage.Get("session_lap_observer.fastest_time_is_yours_the_others"),
                    RadioLanguage.Get("session_lap_observer.p1_for_now_keep_it_clean"),
                    RadioLanguage.Get("session_lap_observer.top_of_the_timesheet_stay_on"),
                    RadioLanguage.Get("session_lap_observer.the_fastest_time_has_your_name"));
            return Of(variant,
                p != null ? RadioLanguage.Format("session_lap_observer.gap_to_best_pos", p, g)
                    : RadioLanguage.Format("session_lap_observer.gap_to_best_no_pos", g),
                who != null ? RadioLanguage.Format("session_lap_observer.seconds_to_top_leader", g, who)
                    : RadioLanguage.Format("session_lap_observer.seconds_to_top", g),
                RadioLanguage.Format("session_lap_observer.update_behind_the_best_there_s", (p != null ? "P" + p + ", " : ""), g),
                RadioLanguage.Format("session_lap_observer.best_time_is_seconds_away_chip", g),
                    RadioLanguage.Format("session_lap_observer.right_now_to_the_best_there", (p != null ? "P" + p + ", " : ""), g),
                    RadioLanguage.Format("session_lap_observer.you_re_off_the_best_closer", (p != null ? "P" + p + ". " : ""), g),
                    RadioLanguage.Format("session_lap_observer.it_s_to_the_best_time", g),
                    p != null ? RadioLanguage.Format("session_lap_observer.gap_to_top_pos", g, p) : RadioLanguage.Format("session_lap_observer.gap_to_top", g),
                who != null ? RadioLanguage.Format("session_lap_observer.has_best_build_calmly", who, g)
                    : RadioLanguage.Format("session_lap_observer.to_best_build_calmly", g));
        }

        private static string Of(int variant, params string[] options) => RadioVariants.At(variant, options);
        private readonly Random qualiLastVariation = new Random();
        private int lastSectorCallLap = -1, lastSectorCall = -1;
        private readonly float[] completedSectorBest = { -1, -1, -1 };
        private DateTime lastSectorBestCall;
        private readonly RadioVariantCursor sectorBestVariants = new RadioVariantCursor();
        private readonly RadioVariantCursor bestPaceVariants = new RadioVariantCursor();
        // Training/Qualifying (Rob 24.11., AMS2 Cascais): Die beim Einstieg mitgelieferte Bestmarke der Sim (Sektoren und Runde) ist
        // nur der Maßstab für „persönliche Bestzeit“; jede Verbesserung gegenüber dem, was das Team selbst gesehen hat, wird angesagt.
        private readonly float[] sectorSeed = { -1, -1, -1 };
        private bool sectorSeedOpen = true;
        private float observedBest = -1;
        // RaceRoom Salzburg 24.11. (Hotlap): Robs 1:29,508 zählte die Sim als Bestzeit, Crew Chief führte die Runde als ungültig;
        // keine Ansage. Eine Runde, die die Sim als Bestzeit der Klasse übernimmt und die kein Gegner hält, ist gültig.
        private LapRecord unconfirmedLap;
        private DateTime unconfirmedUtc = DateTime.MinValue;
        internal static readonly TimeSpan ConfirmWindow = TimeSpan.FromSeconds(5);
        private bool earlyFuelOffered;
        private int liveS1Lap = -1, sessionSectorCount;
        private bool liveS1Pb, liveS1Purple;
        private DateTime liveS1Utc = DateTime.MinValue;

        public void Reset()
        {
            pending.Clear(); session = int.MinValue; type = SessionType.Unavailable; personalBest = classBest = -1;
            lastLap = lastSectorCallLap = lastSectorCall = -1; improvements = new RadioVariantCursor(); rivalBests = new RadioVariantCursor();
            lastRadio = lastSectorBestCall = lastSectorTimeCall = announcedLapUtc = DateTime.MinValue; firstSectorTimeCalled = false; announcedLapSeconds = -1;
            firstTimedLapCalled = lastQualifyingLapOffered = firstFuelOffered = fuelBaselineReported = lastPracticeLapOffered = false;
            for (int i = 0; i < completedSectorBest.Length; i++) completedSectorBest[i] = sectorSeed[i] = -1;
            unconfirmedLap = null; unconfirmedUtc = DateTime.MinValue; earlyFuelOffered = false;
            sectorSeedOpen = true; observedBest = -1; liveS1Lap = -1; liveS1Pb = liveS1Purple = false; liveS1Utc = DateTime.MinValue; sessionSectorCount = 0;
            edgeLap = edgeSector = -1; edgeUtc = DateTime.MinValue; flyingLap = -1; hotLap = -1;
            timedLapAttempts = 0; lastGapLap = -100; lastGapUtc = DateTime.MinValue; wasInPit = false; lastInPitlaneUtc = DateTime.MinValue; pitExitLap = false; pendingQualiTarget = false; lastAnalysisLap = -100; lastAnalysisUtc = DateTime.MinValue; lastAttemptsAnnounced = -1; lastOutlapGapLap = -1;
        }

        /// <summary>
        /// 0.43 (A6, AMS2 Jerez 30.11., 19:12:44): Die Box liegt dort kurz vor der Ziellinie. Beim Verlassen der Boxengasse meldete
        /// AMS2 im selben Takt „neue Runde“ und „Outlap vorbei“; die Crew sagte „Die erste gezeitete Runde beginnt“, Rob: „das ist
        /// meine Outlap“. Eine Linienüberfahrt so kurz nach der Boxengasse beginnt keine gezeitete Runde. Die Grenze ist knapp
        /// (3 s), denn eine Linienüberfahrt 9 s nach einem Garagenbild ist schon eine fliegende Runde (WorkmapRegressionTests T05).
        /// </summary>
        internal static readonly TimeSpan PitExitLineGuard = TimeSpan.FromSeconds(3);
        private DateTime lastInPitlaneUtc = DateTime.MinValue;
        /// <summary>Die Linie wurde direkt an der Boxenausfahrt überfahren: Die laufende Runde ist noch die Outlap, auch wenn die Sim sie nicht mehr so nennt.</summary>
        private bool pitExitLap;

        public static bool Supported(SessionType t)
        { return t == SessionType.Practice || t == SessionType.LonePractice || t == SessionType.Qualify || t == SessionType.PrivateQualify || t == SessionType.HotLap; }

        public void Observe(GameStateData gs, LapRecord completed, DateTime now, bool names, GameStateData previous = null,
            bool sectorRadio = true, TrackAwareness tracks = null, string driverName = "Rob", AiRaceMemory fuelHistory = null)
        {
            if (gs == null) return;
            sectorDriverName = AiPersonas.CleanForRadio(driverName ?? "Rob", 30, false);
            var s = gs.SessionData;
            bool race = s.SessionType == SessionType.Race;
            if (!race && !Supported(s.SessionType)) { Reset(); return; }
            if (session != s.SessionId || type != s.SessionType)
            {
                Reset(); session = s.SessionId; type = s.SessionType;
                // Joining an existing session does not turn its historic best into a new event.
                personalBest = s.PlayerLapTimeSessionBest;
                classBest = FieldBest(gs);
                SeedSectors(gs);
                return;
            }
            // RaceRoom Road America 02.12. (Hotlap): Nach dem Neustart fiel der Rundenzähler 2 → 0. Alle an Rundennummern hängenden
            // Merker gehören zum alten Lauf; Bestzeit und Sektor-Bestmarken der Session bleiben.
            if (AiRaceMemory.LapCounterRestarted(previous, gs))
            {
                lastLap = lastSectorCallLap = lastSectorCall = liveS1Lap = edgeLap = edgeSector = flyingLap = hotLap = lastOutlapGapLap = -1;
                lastGapLap = lastAnalysisLap = -100;
            }
            bool green = s.SessionPhase == SessionPhase.Green;
            // Neue Ausfahrt im Quali/Training: die nächste schnelle Runde bekommt wieder eine Ansage.
            if (!race && gs.PitData.InPitlane && !wasInPit && firstTimedLapCalled) { firstTimedLapCalled = false; timedLapAttempts++; }
            wasInPit = gs.PitData.InPitlane;
            if (gs.PitData.InPitlane || previous != null && previous.PitData.InPitlane) lastInPitlaneUtc = now;
            bool leftPitLaneJustNow = lastInPitlaneUtc != DateTime.MinValue && now >= lastInPitlaneUtc && now - lastInPitlaneUtc < PitExitLineGuard;
            if (gs.PitData.InPitlane) pitExitLap = false;
            bool onOutLap = gs.PitData.OnOutLap || pitExitLap, wasOnOutLap = previous != null && (previous.PitData.OnOutLap || pitExitLap);
            if (!green && (race || s.SessionPhase != SessionPhase.Checkered && s.SessionPhase != SessionPhase.Finished))
            { pending.Clear(); return; }
            bool ownCall = false;
            // Some servers publish historical timing a few frames after joining. Seed it quietly
            // until the first locally completed lap; never seed from that lap's newly updated best.
            if(completed==null && lastLap<0 && Good(s.PlayerLapTimeSessionBest))
                personalBest=Good(personalBest)?Math.Min(personalBest,s.PlayerLapTimeSessionBest):s.PlayerLapTimeSessionBest;
            if (!race && completed != null && !completed.Valid && !completed.InPitLap && Good(completed.LapTime))
            { unconfirmedLap = completed; unconfirmedUtc = now; }
            if (!race && unconfirmedLap != null)
            {
                if (now < unconfirmedUtc || now - unconfirmedUtc > ConfirmWindow) unconfirmedLap = null;
                else if (SimCountsAsOwnBest(gs, unconfirmedLap.LapTime))
                {
                    LiveDiagnostics.Decision("own-lap", "cross_checked", "sim_counts_lap_as_own_class_best", LocalAnswers.LapTime(unconfirmedLap.LapTime));
                    completed = Confirmed(unconfirmedLap);
                    unconfirmedLap = null;
                    if (lastLap == completed.LapNumber) lastLap = -1;
                }
            }
            RememberTodayBest(gs, completed);
            OfferEarlyFuel(gs, now, race, green, fuelHistory);
            // Mitgelieferte Sektor-Bestmarken bis zum ersten selbst gesehenen Sektorwechsel (danach trägt Crew Chief eigene Zeiten ein).
            if (sectorSeedOpen && previous != null && previous.SessionData.SectorNumber != s.SectorNumber) sectorSeedOpen = false;
            if (sectorSeedOpen) SeedSectors(gs);
            var length = s.TrackDefinition == null ? 0 : s.TrackDefinition.trackLength;
            float step = previous == null ? float.NaN : s.SessionRunningTime - previous.SessionData.SessionRunningTime;
            float distance = gs.PositionAndMotionData.DistanceRoundTrack;
            float speed = gs.PositionAndMotionData.CarSpeed;
            if (QualifyingResultWatch.Supported(type) && green && !firstTimedLapCalled && previous != null &&
                previous.SessionData.SessionId == s.SessionId && previous.SessionData.SessionType == type &&
                s.CurrentLapIsValid && onOutLap && !gs.PitData.InPitlane && length > 100 &&
                distance > length * .8f && distance < length && speed > 15 && speed < 120 &&
                (length - distance) / speed >= 3 && (length - distance) / speed <= 7 &&
                step > 0 && step <= 1.5f && distance >= previous.PositionAndMotionData.DistanceRoundTrack &&
                distance - previous.PositionAndMotionData.DistanceRoundTrack <= 180 * step + 15)
            {
                firstTimedLapCalled = true;
                pendingQualiTarget = true;
                Add(gs, now, "timed-lap-approach", timedLapAttempts == 0 ? TimedLapApproachPhrase : TimedLapStart(timedLapAttempts, sectorDriverName, startVariant++),
                    "confirmed_qualifying_outlap_approaching_line", 4);
            }
            bool continuous = !float.IsNaN(step) && !float.IsInfinity(step) && step > 0 && step <= 1.5f && previous != null &&
                length - previous.PositionAndMotionData.DistanceRoundTrack + gs.PositionAndMotionData.DistanceRoundTrack <= 180 * step + 15;
            if (!race && green && !firstTimedLapCalled && continuous && previous != null && previous.SessionData.SessionId == s.SessionId &&
                previous.SessionData.SessionType == s.SessionType && wasOnOutLap && !gs.PitData.OnOutLap &&
                !gs.PitData.InPitlane && !leftPitLaneJustNow && s.IsNewLap && gs.SessionData.CurrentLapIsValid && length > 100 &&
                previous.PositionAndMotionData.DistanceRoundTrack > length * .8f &&
                gs.PositionAndMotionData.DistanceRoundTrack >= 0 && gs.PositionAndMotionData.DistanceRoundTrack < length * .2f)
            {
                firstTimedLapCalled = true;
                Add(gs, now, "timed-lap-start", TimedLapStart(timedLapAttempts, sectorDriverName, startVariant++),
                    "mapped_outlap_end_new_lap_and_start_finish_crossing", 3);
                OfferQualiTarget(gs, now, names);
                pendingQualiTarget = false;
            }
            // 0.43 (A6): Linie direkt an der Boxenausfahrt überfahren – die Runde bleibt die Outlap bis zur nächsten Linie.
            if (!race && s.IsNewLap && !gs.PitData.InPitlane && leftPitLaneJustNow) pitExitLap = true;
            else if (s.IsNewLap && !leftPitLaneJustNow) pitExitLap = false;
            ObserveOutlapGap(gs, tracks, now);
            // Nach der Ansage vor der Linie kommt die Zielzeit, sobald die schnelle Runde wirklich läuft.
            if (pendingQualiTarget && !race && green && s.IsNewLap && !gs.PitData.OnOutLap && !gs.PitData.InPitlane && s.CurrentLapIsValid)
            {
                pendingQualiTarget = false;
                OfferQualiTarget(gs, now, names);
            }
            if (gs.PitData.InPitlane) pendingQualiTarget = false;
            // Zeitqualifying: Wie viele schnelle Runden passen nach dieser noch in die Restzeit?
            int moreLaps = QualifyingResultWatch.Supported(type) && green && s.IsNewLap && !gs.PitData.InPitlane && s.CurrentLapIsValid
                ? AttemptsAfterThisLap(s.SessionHasFixedTime ? s.SessionTimeRemaining : -1, Good(s.PlayerLapTimeSessionBest) ? s.PlayerLapTimeSessionBest : s.LapTimePrevious) : -1;
            // Monza 21.11.: „Du hast mir wieder nicht gesagt, dass ich auf der letzten Runde bin.“ Alle Quali-Runden waren
            // gestrichen, die Restzeitprüfung lief nur auf gültigen Runden – die Ansage kam erst mit der Zielflagge. Das Lagebild
            // weiß an der Linie, ob die Uhr noch eine Runde zulässt, auch auf einer gestrichenen Runde.
            // AMS2 Buenos Aires 04.12.: AMS2s geschätzte Restrunden sprangen 3 → 1 → 2 → 1 bei 125 s Restzeit und 98-s-Runden;
            // „Letzte Runde“ kam, danach ging noch eine volle Runde. Im Zeitqualifying hat die Uhr das letzte Wort.
            bool fieldLast = green && s.IsNewLap && !gs.PitData.InPitlane && LapWatch.FieldLapsLeft(s) == 1 &&
                !ClockAllowsAnotherLap(s.SessionHasFixedTime, s.SessionTimeRemaining, s.PlayerLapTimeSessionBest, s.LapTimePrevious, s.PlayerClassSessionBestLapTime);
            // Arbeitsmappe 0.51, A2 (iRacing Suzuka 07.12.: „Rob, eine Runde noch“ direkt nach der zweiten und letzten Runde): Gibt die
            // Session eine Rundenzahl vor (Lone Qualify: SessionLaps 2) und ist sie gefahren, kommt keine Runde mehr. Ohne Vorgabe gilt die Uhr.
            bool lapLimitReached = LapLimitReached(s.SessionHasFixedTime, s.SessionNumberOfLaps, s.CompletedLaps);
            bool finalQualifyingLap = !lapLimitReached && QualifyingResultWatch.Supported(type) && previous?.SessionData.SessionId == session &&
                previous.SessionData.SessionPhase == SessionPhase.Green && (s.SessionPhase == SessionPhase.Checkered ||
                green && s.IsNewLap && s.SessionLapsRemaining == 1 && !s.SessionHasFixedTime || moreLaps == 0 && s.CompletedLaps > 0 || fieldLast);
            if (lapLimitReached) moreLaps = -1;
            if ((moreLaps == 1 || moreLaps == 2) && moreLaps != lastAttemptsAnnounced && !gs.PitData.OnOutLap && !pending.Any(c => c.Topic == "quali-target"))
            {
                lastAttemptsAnnounced = moreLaps;
                var attempts = Add(gs, now, "quali-attempts", AttemptsText(moreLaps, attemptsVariant++), "session_time_remaining_vs_own_lap_time_" + moreLaps + "_more", 3);
                attempts.AdditionalValidity = live => live.SessionData.CurrentLapIsValid && !live.PitData.InPitlane && !live.FlagData.isLocalYellow;
            }
            if (!lastQualifyingLapOffered && finalQualifyingLap && !gs.PitData.InPitlane && !gs.PitData.OnOutLap &&
                (s.CurrentLapIsValid || fieldLast) && gs.PositionAndMotionData.CarSpeed > 12 && s.CompletedLaps > 0)
            {
                lastQualifyingLapOffered = true;
                string name = AiPersonas.CleanForRadio(driverName ?? "Rob", 30, false);
                string[] push = RadioLanguage.Pick("session_lap_observer.last_flying_lap_get_everything_out");
                var last = Add(gs, now, "qualifying-last", RadioPhraseCatalog.Address(push[qualiLastVariation.Next(push.Length)], name),
                    "confirmed_final_qualifying_lap", 5);
                last.Member = TeamMember.Ben;
                last.AdditionalValidity = live => !live.PitData.OnOutLap && (live.SessionData.CurrentLapIsValid || fieldLast) &&
                    !live.FlagData.isLocalYellow && live.PositionAndMotionData.CarSpeed > 5;
            }
            // Training: Rob 21.11.: „dass die Practice in ein, zwei Minuten ausläuft – genau solche Infos solltest du mir sagen.“
            if (!lastPracticeLapOffered && fieldLast && (type == SessionType.Practice || type == SessionType.LonePractice) &&
                !gs.PitData.OnOutLap && gs.PositionAndMotionData.CarSpeed > 12 && s.CompletedLaps > 0)
            {
                lastPracticeLapOffered = true;
                var last = Add(gs, now, "practice-last", PracticeLastLap(practiceLastVariant++), "field_picture_clock_allows_no_further_lap", 5);
                last.Member = TeamMember.Ben;
                last.AdditionalValidity = live => !live.PitData.InPitlane && !live.FlagData.isLocalYellow && live.PositionAndMotionData.CarSpeed > 5;
            }
            if (completed != null && completed.LapNumber != lastLap)
            {
                lastLap = completed.LapNumber;
                // RaceRoom Salzburg 24.11. (Training): Die erste volle Runde war gestrichen und hatte keine Zeit; der Verbrauch (1,66 l)
                // war gemessen, kam aber erst auf Nachfrage. Für den Verbrauch zählt die volle Runde, nicht ihre Zeit.
                if (!firstFuelOffered && green && !completed.InPitLap && !gs.PitData.InPitlane &&
                    (Good(completed.LapTime) || Good(completed.ClockLapTime) || !race) && TrackAwareness.InRange(completed.FuelUsed, .05, 50).HasValue)
                {
                    firstFuelOffered = true;
                    pending.RemoveAll(c => c.Topic == "fuel-early");
                    string used = FuelWatch.Litres(completed.FuelUsed);
                    Add(gs, now, "first-lap-fuel", RadioVariants.Pick("first-lap-fuel",
                        RadioLanguage.Format("session_lap_observer.first_full_lap_used", used),
                        RadioLanguage.Format("session_lap_observer.first_measured_lap_of_fuel", used),
                        RadioLanguage.Format("session_lap_observer.fuel_on_the_first_full_lap", used),
                        RadioLanguage.Format("session_lap_observer.the_first_full_lap_took", used),
                        RadioLanguage.Format("session_lap_observer.first_full_lap_consumption", used),
                        RadioLanguage.Format("session_lap_observer.first_real_reading_for_one_lap", used)),
                        "measured_first_full_lap_fuel", 4);
                }
                if (race && green && !fuelBaselineReported && !completed.InPitLap && !gs.PitData.InPitlane &&
                    !pending.Any(call => call.Topic == "fuel-baseline" && call.IsValid(gs, now)) && fuelHistory != null)
                {
                    float fuelPerLap = fuelHistory.AverageFuelPerLap(out int samples, 3);
                    if (samples == 3 && TrackAwareness.InRange(fuelPerLap, .05, 50).HasValue)
                    {
                        string consumption = FuelWatch.Litres(fuelPerLap);
                        var call = Add(gs, now, "fuel-baseline",
                            RadioVariants.Pick("fuel-baseline",
                                RadioLanguage.Format("session_lap_observer.over_three_full_laps_you_re", consumption),
                                RadioLanguage.Format("session_lap_observer.consumption_is_set_per_lap_measured", consumption),
                                RadioLanguage.Format("session_lap_observer.three_clean_laps_averaging_per_lap", consumption),
                                RadioLanguage.Format("session_lap_observer.measured_average_after_three_laps_a", consumption),
                                    RadioLanguage.Format("session_lap_observer.after_three_laps_the_fuel_use", consumption),
                                    RadioLanguage.Format("session_lap_observer.three_laps_measured_you_re_using", consumption)),
                            "three_measured_full_laps", 4);
                        call.AdditionalValidity = live => live.FuelData.FuelUseActive && !live.FlagData.isLocalYellow;
                    }
                }
                float bestBefore = personalBest;
                if (completed.Valid && !completed.InPitLap && Good(completed.LapTime))
                {
                    float time = completed.LapTime;
                    bool first = !Good(personalBest), improved = !first && time < personalBest - .01f;
                    bool classRecord = ClassRecord(race, time, s.PlayerClassSessionBestLapTime, classBest);
                    if (AnnounceOwnLap(race, first, improved, classRecord, completed.LapNumber))
                    {
                        string formatted = LocalAnswers.LapTime(time);
                        string group = first ? "lap-first-valid" : "lap-best";
                        var variants = first ? firstValidVariants : improvements;
                        int heard = SelectVariant(group, variants);
                        // LMU Sebring 24.11.: Im Rennen hieß jede schnellere Runde „neue persönliche Bestzeit“, obwohl Robs Quali-Runde
                        // (2:04,297) schneller war. Im Rennen ist es die beste Rennrunde.
                        string text = (race ? RaceBestLine(formatted, heard) : RadioPhraseCatalog.Current.Format(group, heard, formatted)) +
                            (classRecord ? RadioVariants.Pick("class-best-suffix",
                                RadioLanguage.Get("session_lap_observer.that_s_the_class_best"),
                                RadioLanguage.Get("session_lap_observer.that_s_the_fastest_in_class"),
                                RadioLanguage.Get("session_lap_observer.quickest_in_class"),
                                RadioLanguage.Get("session_lap_observer.top_of_the_class"),
                                RadioLanguage.Get("session_lap_observer.class_best_lovely"),
                                RadioLanguage.Get("session_lap_observer.and_that_s_the_best_time")) :
                                first ? FirstLapComparison(gs, time, names, firstComparisonVariant++) : "");
                        // Rob 24.11.: Bei der neuen schnellsten Runde im Training/Qualifying kurzes Lob und Motivation.
                        if (!race && !first) text += " " + RadioVariants.Pick("lap-best-motivation", SessionBestPhrases.LapBestMotivation);
                        // The recorded lap remains true when standings or another driver's best changes.
                        // Fresh classification and gaps belong to the separate timing reports.
                        Add(gs, now, "own-lap", text, first ? "first_valid_lap" : "personal_best_improved", 5,
                            variants, group, heard);
                        ownCall = true;
                        announcedLapSeconds = time; announcedLapUtc = now;
                    }
                    else if (!race && Good(observedBest) && time < observedBest - .01f && time > personalBest + .01f)
                    {
                        // AMS2 Cascais 24.11.: Funk erst nach sechs Runden gestartet, die Sim lieferte 1:37,640 als Bestzeit mit. Die
                        // Steigerung von 1:38,863 über 1:38,241 auf 1:38,145 blieb stumm. Schneller als alles seit dem Einstieg ist
                        // eine Nachricht – ehrlich mit dem Rest auf die persönliche Bestzeit.
                        string text = RadioVariants.Pick("lap-improved", SessionBestPhrases.LapImproved(LocalAnswers.LapTime(time), Delta(time - personalBest)));
                        Add(gs, now, "own-lap", text, "valid_lap_faster_than_observed_best_above_seeded_personal_best", 5);
                        ownCall = true;
                        announcedLapSeconds = time; announcedLapUtc = now;
                    }
                    else if (!race && Good(personalBest) && time > personalBest + .01f && time - personalBest <= .30f)
                    {
                        string delta = RadioLanguage.Num(time - personalBest, "0.00");
                        int variant = SelectVariant("lap-near-best", nearBestVariants);
                        Add(gs, now, "near-best", RadioPhraseCatalog.Current.Format("lap-near-best", variant, delta),
                            "valid_lap_within_0.30s_of_recorded_personal_best", 3, nearBestVariants, "lap-near-best", variant);
                        ownCall = true;
                    }
                    personalBest = Good(personalBest) ? Math.Min(personalBest, time) : time;
                    if (!race) observedBest = Good(observedBest) ? Math.Min(observedBest, time) : time;
                }
                // LMU 21.11.: „Ich hab grad eine Runde gefahren, gar kein Kommentar dazu.“ Im Rennen kam nur die Bestzeit
                // eine Ansage; vier Runden (drei gestrichen) blieben stumm. Ab Runde 2 bekommt jede eigene Runde einen Satz.
                if (race && green && !ownCall && !completed.InPitLap && !gs.PitData.InPitlane && completed.LapNumber >= 2)
                {
                    string comment = RaceLapComment(completed.Valid, completed.LapTime, completed.ClockLapTime, bestBefore, raceLapVariant++);
                    if (comment != null)
                    {
                        Add(gs, now, "race-lap", comment, completed.Valid ? "completed_race_lap_vs_personal_best" : "completed_race_lap_not_counted", 4);
                        ownCall = true;
                    }
                }
            }
            // Schnellste Runde im Feld (bei mehreren Klassen: in Robs Klasse), in jeder Session.
            // Die erste Zeit einer Session ist kein Ereignis, erst jede Verbesserung danach.
            float nextBest = FieldBest(gs);
            // RaceRoom Salzburg 24.11. (Training): Rethemeiers 1:28,207 war die erste Zeit der Session und blieb still. Rob: „Da ist gerade
            // die erste schnelle Runde von jemandem reingekommen. Ihr solltet mir sowas melden.“ Auch die erste Zeit zählt, wenn sie
            // gerade gefahren wurde (letzte Runde = Bestzeit); beim Einstieg mitgelieferte Zeiten bleiben still.
            bool firstFieldTime = !Good(classBest) && Good(nextBest);
            if (!race && green && Good(nextBest) && (firstFieldTime || nextBest < classBest - .01f) && !ownCall)
            {
                // Nur eine gerade gefahrene Runde; nachgeladene alte Bestzeiten (Session-Beitritt) bleiben still.
                var rival = gs.OpponentData.Values.FirstOrDefault(o => SameClass(gs, o) && Good(o.CurrentBestLapTime) && Math.Abs(o.CurrentBestLapTime - nextBest) < .01f &&
                    (firstFieldTime ? Good(o.LastLapTime) && Math.Abs(o.LastLapTime - nextBest) < .01f : !Good(o.LastLapTime) || Math.Abs(o.LastLapTime - nextBest) < .01f));
                // 0.46: derselbe Halter erst wieder ab 0,3 s Verbesserung (Buenos Aires: monstrinho 1:35,017 → 1:34,979 angesagt).
                string smallGain = null;
                if (rival != null && !rivalBestGate.Worth(s.SessionId, "rival-best", rival.DriverRawName, nextBest, out smallGain))
                    LiveDiagnostics.Decision("rival-best", "stored", smallGain);
                else if (rival != null)
                {
                    string name = names ? new string((rival.DriverRawName ?? "").Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-').Take(50).ToArray()).Trim() : "";
                    float mine = Good(personalBest) && Good(s.PlayerLapTimeSessionBest) ? Math.Min(personalBest, s.PlayerLapTimeSessionBest) :
                        Good(personalBest) ? personalBest : s.PlayerLapTimeSessionBest;
                    // Hockenheim 25.11.: Im Training „zu deiner eigenen Bestzeit fehlen 1,8“ – verglichen mit der Trainingsrunde 1:45,578,
                    // obwohl die Hotlap von eben 1:44,047 war (richtig: 0,3). Außerhalb des Rennens zählt Robs beste Runde von heute.
                    float today = TodayBest(gs);
                    if (Good(today) && (!Good(mine) || s.SessionType != SessionType.Race && today < mine)) mine = today;
                    var rivalCall = Add(gs, now, "rival-best", FastestLapText(name, nextBest, mine, RaceRadioLanguage.SeparateClass(s), rivalBests.Heard),
                        firstFieldTime ? "first_field_time_just_driven" : "measured_field_best_and_identified_rival", 4, rivalBests);
                    // Ben sagt die Bestzeiten im Feld an; sie bleiben gültig, bis jemand schneller ist.
                    rivalCall.Member = TeamMember.Ben;
                    rivalCall.ExpiresUtc = now.AddSeconds(NativeFieldEvents.FastestLapSeconds);
                    float record = nextBest;
                    rivalCall.AdditionalValidity = live => !(FieldBest(live) < record - .01f);
                }
            }
            if (Good(nextBest)) classBest = nextBest;
            // Zwischenstand zur Bestzeit: nach einer sauberen Runde ohne eigene Ansage, höchstens alle drei Runden und 150 s.
            if (!race && green && !ownCall && completed != null && completed.Valid && !completed.InPitLap && Good(classBest) &&
                Good(s.PlayerLapTimeSessionBest) && s.CompletedLaps - lastGapLap >= 3 && now - lastGapUtc >= TimeSpan.FromSeconds(150) &&
                !pending.Any(c => c.IsValid(gs, now)))
            {
                lastGapLap = s.CompletedLaps; lastGapUtc = now;
                float gap = s.PlayerLapTimeSessionBest - classBest;
                var leader = gs.OpponentData.Values.FirstOrDefault(o => SameClass(gs, o) && Good(o.CurrentBestLapTime) && Math.Abs(o.CurrentBestLapTime - classBest) < .01f);
                string leaderName = names && leader != null ? new string((leader.DriverRawName ?? "").Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-').Take(50).ToArray()).Trim() : null;
                Add(gs, now, "quali-gap", GapToBest(Math.Max(0, gap), s.ClassPosition, leaderName, gapVariant++), "own_session_best_vs_class_best_after_clean_lap", 2);
            }
            // Wo liegt die Zeit? Nach jeder sauberen Quali-Runde (höchstens jede Minute), außer der Zwischenstand kam gerade.
            if (QualifyingResultWatch.Supported(type) && green && !s.SectorTimingEstimated && completed?.SectorTimes?.Length == 3 && completed.Valid &&
                !completed.InPitLap && Good(completed.LapTime) && lastGapLap != s.CompletedLaps && s.CompletedLaps != lastAnalysisLap &&
                now - lastAnalysisUtc >= TimeSpan.FromSeconds(60))
            {
                string analysis = LapAnalysis(completed.SectorTimes, FieldBestSectors(gs), analysisVariant++);
                if (analysis != null)
                {
                    lastAnalysisLap = s.CompletedLaps; lastAnalysisUtc = now;
                    var call = Add(gs, now, "quali-lap-analysis", analysis, "valid_lap_sectors_vs_class_opponent_best_lap_sectors", 2);
                    call.AdditionalValidity = live => !live.PitData.InPitlane && !live.FlagData.isLocalYellow;
                }
            }
            if (!s.SectorTimingEstimated && completed?.SectorTimes?.Length == 3 && completed.Valid && !completed.InPitLap && Good(completed.LapTime) &&
                completed.LapNumber == s.CompletedLaps && s.IsNewLap &&
                Math.Abs(completed.SectorTimes.Sum() - completed.LapTime) <= 1)
                ObserveCompletedSectorBest(gs, completed, now, green && sectorRadio && !ownCall);
            if (sectorRadio && green && !ownCall && !s.SectorTimingEstimated)
            {
                bool live = TryLiveSector(gs, previous, now, out var lap, out int sector);
                if (live && !race && (ObserveSessionSectorBest(gs, lap, sector, now) || ObservePersonalBestPace(gs, lap, sector, now))) return;
                if (live && race && (ObserveFlyingLap(gs, previous, lap, sector, now) || ObserveLivePersonalBest(gs, previous, lap, sector, now) ||
                    ObservePersonalBestPace(gs, lap, sector, now))) return;
                if (QualifyingResultWatch.Supported(type))
                    ObserveQualifyingSector(gs, previous, now, names, tracks);
                // Der Vergleich mit dem Führenden hat Vorrang; die eigene Sektorzeit nur, wenn sonst nichts ansteht.
                if (live && !pending.Any(c => c.Topic == "quali-sector" && c.DeliveryStartedUtc == DateTime.MinValue))
                    ObserveInterestingSector(gs, lap, sector, now);
            }
        }

        // Rob 17.11.: Die lila Runde in AMS2 blieb stumm. Bisher zählte nur genau der eine Takt, in dem die Sektornummer
        // wechselte – war dort irgendetwas noch nicht frisch (gleicher Datensatz, Sektorzeit noch nicht eingetragen), war
        // die Gelegenheit für die ganze Runde verloren, und niemand konnte sehen, warum. Jetzt merkt sich der Beobachter den
        // Sektorwechsel und versucht es bei vorübergehenden Gründen bis zu zwei Sekunden lang weiter; jeder Grund, aus dem
        // ein Sektor nicht ausgewertet wird, landet in der Live-Diagnose („sector-live“).
        private int edgeLap = -1, edgeSector = -1;
        private DateTime edgeUtc = DateTime.MinValue;
        internal static readonly TimeSpan SectorEdgeRetry = TimeSpan.FromSeconds(2);

        /// <summary>Vorübergehende Gründe: kann sich in den nächsten Takten von selbst erledigen.</summary>
        internal static bool RetryableSectorReason(string reason) =>
            reason == "stale_source" || reason == "duplicate_sample" || reason == "sector_time_missing";

        /// <summary>Erster Grund, der eine Live-Auswertung des gerade beendeten Sektors verhindert; null = auswertbar.</summary>
        internal static string LiveSectorBlocker(GameStateData state, GameStateData previous, DateTime now, int sector, out LapData lap)
        {
            var s = state.SessionData;
            var before = previous.SessionData;
            lap = null;
            if (before.SessionId != s.SessionId || before.SessionType != s.SessionType) return "session_changed";
            if (s.SessionPhase != SessionPhase.Green) return "not_green";
            if (s.IsNewLap) return "new_lap";
            if (s.SectorTimingEstimated || before.SectorTimingEstimated) return "sector_timing_estimated";
            if (!s.CurrentLapIsValid) return "lap_invalid";
            if (state.PitData.InPitlane || state.PitData.OnOutLap || state.PitData.OnInLap) return "pit_or_out_lap";
            if (state.FlagData.isLocalYellow) return "local_yellow";
            DateTime source = state.SourceTelemetryUtc == DateTime.MinValue ? state.Now : state.SourceTelemetryUtc;
            if (now < source || now - source > TimeSpan.FromSeconds(1)) return "stale_source";
            if (previous.SourceTelemetryUtc != DateTime.MinValue && source <= previous.SourceTelemetryUtc) return "duplicate_sample";
            lap = s.PlayerLapData.LastOrDefault();
            if (lap == null || lap.LapNumber != s.CompletedLaps + 1) return "lap_record_missing";
            if (!lap.IsValid || lap.InLap || lap.OutLap) return "lap_record_not_timed";
            if (lap.SectorTimes == null || lap.SectorTimes.Length <= sector || !GoodSector(lap.SectorTimes[sector])) return "sector_time_missing";
            return null;
        }

        private bool TryLiveSector(GameStateData state, GameStateData previous, DateTime now, out LapData lap, out int sector)
        {
            var s = state.SessionData;
            var before = previous?.SessionData;
            sector = s.SectorNumber - 2;
            lap = null;
            if (before == null || sector < 0 || sector > 1) return false;
            bool edge = before.SectorNumber + 1 == s.SectorNumber && before.CompletedLaps == s.CompletedLaps;
            if (edge) { edgeLap = s.CompletedLaps + 1; edgeSector = sector; edgeUtc = now; }
            else if (edgeLap != s.CompletedLaps + 1 || edgeSector != sector || now - edgeUtc > SectorEdgeRetry) return false;
            string reason = LiveSectorBlocker(state, previous, now, sector, out lap);
            if (reason == null) { edgeLap = -1; return true; }
            bool retry = RetryableSectorReason(reason) && now - edgeUtc < SectorEdgeRetry;
            if (!retry) edgeLap = -1;
            if (edge || !retry)
                LiveDiagnostics.Decision("sector-live", retry ? "waiting" : "rejected", "sector_" + (sector + 1) + ":" + reason);
            lap = null;
            return false;
        }

        private bool ObserveLivePersonalBest(GameStateData state, GameStateData previous, LapData lap, int sector, DateTime now)
        {
            string key = "timing.sector.personal." + (sector + 1);
            float time = lap.SectorTimes[sector];
            float prior = completedSectorBest[sector];
            if (GoodSector(prior) && prior - time < .04f)
            { LiveDiagnostics.Decision("sector-best", "skipped", "sector_" + (sector + 1) + ":not_faster_than_kept_best_by_0.04s"); return false; }
            string evidence;
            float gain;
            if (state.Measurements.TryGetValue(key, out var value) && previous.Measurements.TryGetValue(key, out var old) &&
                old.Value.HasValue && value.Value.HasValue)
            {
                if (value.StatusAt(now) != "gueltig" || old.StatusAt(now) != "gueltig" || value.SampleUtc <= old.SampleUtc ||
                    Math.Abs(value.Value.Value - time) > .035 || old.Value.Value - value.Value.Value < .04)
                { LiveDiagnostics.Decision("sector-best", "skipped", "sector_" + (sector + 1) + ":native_personal_best_unchanged"); return false; }
                evidence = "native_personal_sector_best_and_completed_current_split";
                gain = (float)(old.Value.Value - value.Value.Value);
            }
            else
            {
                float previousBest = sector == 0 ? previous.SessionData.PlayerBestSector1Time : previous.SessionData.PlayerBestSector2Time;
                float reference = GoodSector(prior) && GoodSector(previousBest) ? Math.Min(prior, previousBest) :
                    GoodSector(prior) ? prior : previousBest;
                if (!GoodSector(reference))
                { LiveDiagnostics.Decision("sector-best", "skipped", "sector_" + (sector + 1) + ":no_prior_personal_best"); return false; }
                if (reference - time < .04f)
                { LiveDiagnostics.Decision("sector-best", "skipped", "sector_" + (sector + 1) + ":not_faster_than_best_by_0.04s"); return false; }
                evidence = "mapped_valid_sector_and_prior_personal_best";
                gain = reference - time;
            }
            completedSectorBest[sector] = prior > 0 ? Math.Min(prior, time) : time;
            if (now - lastSectorBestCall < TimeSpan.FromSeconds(55))
            { LiveDiagnostics.Decision("sector-best", "skipped", "sector_" + (sector + 1) + ":cooldown_55s"); return false; }
            var call = OfferSectorBest(state, now, sector, time, evidence, true, gain);
            int currentSector = state.SessionData.SectorNumber;
            call.AdditionalValidity = live => live.SessionData.CurrentLapIsValid && !live.SessionData.SectorTimingEstimated &&
                live.SessionData.SectorNumber == currentSector &&
                !live.PitData.OnInLap && !live.PitData.OnOutLap && !live.FlagData.isLocalYellow;
            return true;
        }

        // Rob 16.11. (AMS2 live): Sektor 1 und 2 lila, keine Reaktion. Ursache: Nach der Meldung zu Sektor 1 sperrte die
        // 55-Sekunden-Pause jede weitere Sektormeldung; ohne frühere eigene Bestzeit (erste schnelle Runde) gab es gar nichts.
        // Jetzt merkt sich Mik Sektor 1 der laufenden Runde und meldet nach Sektor 2 beide zusammen – eigene Bestzeit oder
        // lila (schneller als alle Bestzeiten der Klasse) – mit „das könnte deine schnellste Runde werden“.
        private int flyingLap = -1, flyingCount, hotLap = -1;
        internal const float HotLapMargin = .25f;

        /// <summary>
        /// Läuft gerade eine schnelle Runde außerhalb des Rennens (Sektor 1 oder 2 auf Bestzeitkurs, Runde gültig, nicht in der
        /// Box)? Dann hält das KI-Team Routine- und Hintergrundmeldungen zurück – ein Renningenieur redet nicht in eine
        /// Pushrunde hinein. Die Meldung zu den Bestsektoren selbst und alle Sicherheitsmeldungen bleiben.
        /// </summary>
        internal bool HotLap(GameStateData gs)
        {
            var s = gs?.SessionData;
            return s != null && hotLap > 0 && hotLap == s.CompletedLaps + 1 && s.SessionType != SessionType.Race &&
                s.CurrentLapIsValid && !gs.PitData.InPitlane && s.SessionPhase == SessionPhase.Green;
        }

        /// <summary>
        /// LMU 18.11. (Quali): Die Ansage zur schnellen Runde verfiel, weil kurz vor der Linie eine Bestzeit-Info des Gegners
        /// und eine lange Antwort liefen. Letztes Viertel der Aufwärmrunde und die ersten 400 m danach: Platz für die Ansage.
        /// </summary>
        internal static bool FlyingLapWindow(GameStateData gs)
        {
            var s = gs?.SessionData;
            if (s == null || s.SessionType == SessionType.Race || !QualifyingResultWatch.Supported(s.SessionType) || s.SessionPhase != SessionPhase.Green ||
                gs.PitData.InPitlane || s.TrackDefinition == null || s.TrackDefinition.trackLength <= 100) return false;
            float length = s.TrackDefinition.trackLength, distance = gs.PositionAndMotionData.DistanceRoundTrack;
            return gs.PitData.OnOutLap ? distance > length * .75f && distance <= length : s.CurrentLapIsValid && distance >= 0 && distance < 400 && s.CompletedLaps >= 1 && s.LapTimeCurrent > 0 && s.LapTimeCurrent < 8;
        }

        /// <summary>Nur für Tests: markiert die laufende Runde als schnelle Runde.</summary>
        internal void MarkHotLapForTest(int lapNumber) { hotLap = lapNumber; }
        private bool flyingS1Own, flyingS1Purple;
        private readonly Random flyingRandom = new Random();
        private int flyingLastVariant = -1;

        private static float FieldBestSector(GameStateData gs, int sector)
        {
            float best = -1;
            foreach (var o in gs.OpponentData.Values)
            {
                if (o == null || !SameClass(gs, o)) continue;
                float t = sector == 0 ? o.bestSector1Time : sector == 1 ? o.bestSector2Time : o.bestSector3Time;
                if (GoodSector(t) && (best < 0 || t < best)) best = t;
            }
            return best;
        }

        /// <summary>Eigene Bestzeit (mit früherer Bestmarke) und lila (schneller als jede Bestzeit der Klasse) für einen gerade beendeten Sektor.</summary>
        internal static void RateSector(float time, float ownPrior, float fieldBest, out bool own, out bool purple)
        {
            own = GoodSector(ownPrior) && ownPrior - time >= .01f;
            purple = GoodSector(time) && GoodSector(fieldBest) && fieldBest - time >= .001f && (!GoodSector(ownPrior) || ownPrior - time >= .001f);
        }

        private bool ObserveFlyingLap(GameStateData state, GameStateData previous, LapData lap, int sector, DateTime now)
        {
            if (sector > 1) return false;
            float time = lap.SectorTimes[sector];
            float prior = sector == 0 ? previous.SessionData.PlayerBestSector1Time : previous.SessionData.PlayerBestSector2Time;
            float kept = completedSectorBest[sector];
            float own = GoodSector(prior) && GoodSector(kept) ? Math.Min(prior, kept) : GoodSector(prior) ? prior : kept;
            RateSector(time, own, FieldBestSector(state, sector), out bool ownBest, out bool purple);
            // Schnelle Runde (Rob 17.11.): Liegt der Sektor auf Bestzeitkurs oder höchstens 0,25 s darüber, ist die Runde
            // „heiß“ – dann schweigen Routine und Hintergrundmeldungen bis zum Rundenende.
            bool onPace = ownBest || purple || GoodSector(own) && GoodSector(time) && time - own <= HotLapMargin;
            if (onPace) hotLap = lap.LapNumber; else if (hotLap == lap.LapNumber) hotLap = -1;
            if (sector == 0)
            {
                flyingLap = lap.LapNumber; flyingS1Own = ownBest; flyingS1Purple = purple;
                return false; // Sektor 1 läuft wie bisher; die Sammelmeldung kommt nach Sektor 2
            }
            bool s1 = flyingLap == lap.LapNumber && (flyingS1Own || flyingS1Purple);
            if (!s1 || !(ownBest || purple))
                LiveDiagnostics.Decision("lap-on-pace", "skipped", "sector_1_best:" + s1 + ";sector_2_own:" + ownBest + ";sector_2_purple:" + purple);
            bool bothPurple = flyingS1Purple && purple;
            flyingLap = -1;
            if (!s1 || !(ownBest || purple)) return false;
            if (GoodSector(time)) completedSectorBest[sector] = GoodSector(kept) ? Math.Min(kept, time) : time;
            // Die noch nicht gesprochene Einzelmeldung zu Sektor 1 wird ersetzt; war sie schon zu hören, heißt es „auch Sektor 2“.
            bool s1Spoken = pending.All(c => c.Topic != "sector-best" || c.DeliveryStartedUtc != DateTime.MinValue) &&
                now - lastSectorBestCall < TimeSpan.FromSeconds(45);
            pending.RemoveAll(c => c.Topic == "sector-best" && c.DeliveryStartedUtc == DateTime.MinValue);
            double delta = PersonalBestSplitDelta(state, lap);
            int variant = flyingRandom.Next(6);
            if (variant == flyingLastVariant) variant = (variant + 1 + flyingRandom.Next(5)) % 6;
            flyingLastVariant = variant;
            string name = flyingCount++ % 2 == 0 ? sectorDriverName : null;
            string text = FlyingLapText(name, bothPurple, s1Spoken, delta, variant);
            var call = Add(state, now, "lap-on-pace", text, bothPurple ? "two_live_sectors_faster_than_class_best" : "two_live_sectors_personal_best", 4);
            call.Member = TeamMember.Mik;
            call.AdditionalValidity = live => live.SessionData.CurrentLapIsValid && !live.SessionData.SectorTimingEstimated && live.SessionData.SectorNumber == 3 &&
                !live.PitData.OnInLap && !live.FlagData.isLocalYellow;
            return true;
        }

        /// <summary>Mitgelieferte Sektor-Bestmarken übernehmen (Einstieg in eine laufende Session).</summary>
        private void SeedSectors(GameStateData gs)
        {
            var s = gs.SessionData;
            float[] values = { s.PlayerBestSector1Time, s.PlayerBestSector2Time, s.PlayerBestSector3Time };
            for (int i = 0; i < values.Length; i++)
                if (GoodSector(values[i])) sectorSeed[i] = GoodSector(sectorSeed[i]) ? Math.Min(sectorSeed[i], values[i]) : values[i];
        }

        /// <summary>
        /// Training/Qualifying, live nach Sektor 1 und 2 (Rob 24.11., AMS2 Cascais): Von 26 Prüfungen ging keine durch – der Vergleich
        /// lief gegen die beim Einstieg mitgelieferte Bestmarke der Sim und verlangte 0,04 s Gewinn. Die Ansage kam dann eine Runde später
        /// am Rundenende, lang und mit Zahlen. Jetzt zählt jede Verbesserung gegenüber dem, was das Team in dieser Session gesehen hat,
        /// sofort und kurz; „persönliche Bestzeit“ heißt es nur, wenn auch die mitgelieferte Marke fällt. Nach Sektor 1 und 2 auf Bestzeit:
        /// „das könnte deine schnellste Runde werden“.
        /// </summary>
        private bool ObserveSessionSectorBest(GameStateData state, LapData lap, int sector, DateTime now)
        {
            if (sector > 1) return false;
            float time = lap.SectorTimes[sector];
            float observed = completedSectorBest[sector], seed = sectorSeed[sector];
            float reference = GoodSector(observed) ? observed : seed;
            float own = GoodSector(observed) && GoodSector(seed) ? Math.Min(observed, seed) : GoodSector(observed) ? observed : seed;
            RateSector(time, own, FieldBestSector(state, sector), out _, out bool purple);
            bool pb = GoodSector(own) && own - time >= .001f;
            bool improved = GoodSector(reference) && reference - time >= .001f;
            // Schnelle Runde: Bestzeitkurs oder höchstens 0,25 s darüber – Routine und Hintergrund schweigen bis zum Rundenende.
            bool onPace = pb || improved || purple || GoodSector(own) && time - own <= HotLapMargin;
            if (onPace) hotLap = lap.LapNumber; else if (hotLap == lap.LapNumber) hotLap = -1;
            bool afterS1 = sector == 1 && liveS1Lap == lap.LapNumber;
            if (!(pb || improved || purple))
            {
                if (sector == 0) liveS1Lap = -1;
                LiveDiagnostics.Decision("sector-best", "skipped", "sector_" + (sector + 1) + (GoodSector(reference) ? ":not_faster_than_session_best" : ":no_reference_yet"));
                return false;
            }
            // Nur eine Verbesserung wird sofort zur neuen Marke; die erste Zeit setzt das Rundenende (gültige Runde).
            completedSectorBest[sector] = GoodSector(observed) ? Math.Min(observed, time) : time;
            bool s1Spoken = afterS1 && (pending.Any(c => c.Topic == "sector-best" && c.DeliveryStartedUtc != DateTime.MinValue) || lastSectorBestCall >= liveS1Utc);
            bool bothPb = afterS1 && pb && liveS1Pb;
            string text, evidence;
            if (afterS1 && s1Spoken)
            {
                text = RadioVariants.Pick(bothPb ? "sector2-after-best" : "sector2-after-improved",
                    bothPb ? SessionBestPhrases.SecondAfterFirstBest : SessionBestPhrases.SecondAfterFirstImproved);
                if (purple) text += " " + RadioVariants.Pick("sector-purple", SessionBestPhrases.PurpleSuffix);
                evidence = bothPb ? "live_sectors_1_and_2_personal_best" : "live_sectors_1_and_2_improved";
            }
            else if (bothPb)
            {
                // Sektor 1 war noch nicht zu hören: beide in einem Satz (die Einzelmeldung zu Sektor 1 wird unten ersetzt).
                int variant = flyingRandom.Next(6);
                if (variant == flyingLastVariant) variant = (variant + 1 + flyingRandom.Next(5)) % 6;
                flyingLastVariant = variant;
                text = FlyingLapText(null, liveS1Purple && purple, false, PersonalBestSplitDelta(state, lap), variant);
                evidence = "live_sectors_1_and_2_personal_best";
            }
            else
            {
                text = pb ? RadioVariants.Pick("sector-pb-" + sector, SessionBestPhrases.SectorPersonalBest(sector)) :
                    improved ? RadioVariants.Pick("sector-improved-" + sector, SessionBestPhrases.SectorImproved(sector)) : null;
                if (purple) text = (text == null ? "" : text + " ") + RadioVariants.Pick("sector-purple", SessionBestPhrases.PurpleSuffix);
                string gained = improved ? SessionBestPhrases.Gain(reference - time) : null;
                if (gained != null) text += " " + gained;
                evidence = pb ? "live_sector_personal_best" : improved ? "live_sector_faster_than_session_best" : "live_sector_faster_than_class_best";
            }
            if (sessionSectorCount++ % 2 == 0 && !string.IsNullOrWhiteSpace(sectorDriverName))
                text = RadioPhraseCatalog.Address(text, sectorDriverName);
            if (sector == 0) { liveS1Lap = lap.LapNumber; liveS1Pb = pb; liveS1Purple = purple; liveS1Utc = now; }
            else liveS1Lap = -1;
            var call = Add(state, now, "sector-best", text, evidence, 4);
            int currentSector = state.SessionData.SectorNumber;
            call.AdditionalValidity = live => live.SessionData.CurrentLapIsValid && !live.SessionData.SectorTimingEstimated &&
                live.SessionData.SectorNumber == currentSector && !live.PitData.OnInLap && !live.PitData.OnOutLap && !live.FlagData.isLocalYellow;
            return true;
        }

        /// <summary>Vorsprung der ersten beiden Sektoren auf die Splits der eigenen Bestzeitrunde; -1 wenn nicht belegt.</summary>
        private double PersonalBestSplitDelta(GameStateData state, LapData lap)
        {
            var s = state.SessionData;
            if (!Good(personalBest) || !GoodSector(lap.SectorTimes[0]) || !GoodSector(lap.SectorTimes[1])) return -1;
            var best = s.PlayerLapData.LastOrDefault(candidate => candidate != lap && candidate.IsValid && !candidate.InLap && !candidate.OutLap &&
                Math.Abs(candidate.LapTime - personalBest) < .01f && candidate.SectorTimes?.Length == 3 &&
                candidate.SectorTimes.All(GoodSector) && Math.Abs(candidate.SectorTimes.Sum() - candidate.LapTime) <= .10f);
            if (best == null) return -1;
            double d = best.SectorTimes[0] + best.SectorTimes[1] - lap.SectorTimes[0] - lap.SectorTimes[1];
            return d >= .05 && d <= 5 ? d : -1;
        }

        /// <summary>Sammelmeldung nach zwei Bestzeit-Sektoren – sechs Formulierungen, lila oder persönlich, mit Vorsprung, wenn belegt.</summary>
        internal static string FlyingLapText(string name, bool purple, bool sectorOneSpoken, double delta, int variant)
        {
            string n = string.IsNullOrWhiteSpace(name) ? null : name;
            int v = ((variant % 6) + 6) % 6;
            string text;
            string nameSuffix = n != null ? ", " + n : "";
            if (sectorOneSpoken)
                text = v % 2 == 0
                    // Rob 20.11.: „Bestzeit“ allein heißt Feldbestzeit; die eigene heißt „persönliche Bestzeit“.
                    ? RadioLanguage.Format(purple ? "session_lap_observer.sector2_also_purple" : "session_lap_observer.sector2_also_pb", nameSuffix)
                    : RadioLanguage.Format(purple ? "session_lap_observer.purple_again_finish_cleanly" : "session_lap_observer.another_best_sector_finish_cleanly", nameSuffix);
            else if (purple)
                text = v % 3 == 0
                    ? (n != null ? RadioLanguage.Format("session_lap_observer.purple_s1_s2_name", n) : RadioLanguage.Get("session_lap_observer.purple_s1_s2"))
                    : v % 3 == 1
                    ? RadioLanguage.Format("session_lap_observer.two_purple_sectors_now_just_a", nameSuffix)
                    : RadioLanguage.Format("session_lap_observer.sectors_1_and_2_are_the", nameSuffix);
            else
                text = v % 3 == 0
                    ? (n != null ? RadioLanguage.Format("session_lap_observer.pb_s1_s2_name", n) : RadioLanguage.Get("session_lap_observer.pb_s1_s2"))
                    : v % 3 == 1
                    ? RadioLanguage.Get("session_lap_observer.two_best_sectors_in_a_row")
                    : RadioLanguage.Format("session_lap_observer.strong_lap_so_far_sectors_1", nameSuffix);
            if (delta > 0)
            {
                string d = GermanRadioText.Interval(delta);
                text += " " + (v % 2 == 0
                    ? RadioLanguage.Format("session_lap_observer.you_re_up_on_your_best", d)
                    : RadioLanguage.Format("session_lap_observer.up_on_your_best", d));
            }
            return text;
        }

        private ObservedRaceCall OfferSectorBest(GameStateData state, DateTime now, int sector, float seconds, string evidence, bool lapStillRunning = false, float gain = 0)
        {
            var catalog = RadioPhraseCatalog.Current;
            int variant = SelectVariant("own-sector-best", sectorBestVariants);
            // Rob 14.11.: Zeiten mit drei Nachkommastellen.
            string time = seconds.ToString("0.000", RadioLanguage.Culture);
            string text = catalog.Format("own-sector-best", variant, (sector + 1).ToString(CultureInfo.InvariantCulture), time);
            // Rob 20.11. (LMU-Rennen): „Wenn ich mich im Sektor verbessert habe, musst du mir auch sagen, um wie viel.“
            // LMU Algarve 24.11.: „8,483 Sekunden Gewinn auf deine alte persönliche Bestmarke“ – die alte Marke war der Sektor aus der
            // stehenden Startrunde. Ein Gewinn über 1,5 s (bzw. 5 % des Sektors) ist kein Vergleich zweier fliegender Sektoren.
            string gained = PlausibleSectorGain(gain, seconds) ? SectorGainText(gain) : null;
            if (gained != null) text += " " + gained;
            // Rob 24.11.: „Die Sektorenbestzeiten werden nicht mal mit der Bestzeit verglichen.“ Im Rennen kommt dazu der Vergleich
            // mit demselben Sektor auf der schnellsten Runde der Klasse.
            if (state.SessionData.SessionType == SessionType.Race)
            {
                string classBest = ClassBestSectorText(state, sector, seconds, SendNames);
                if (classBest != null) text += " " + classBest;
            }
            sectorBestCount++;
            // Rob 16.11.: menschlich und persönlich – aber nicht jedes Mal, nur wenn es passt.
            if (sectorBestCount % 2 == 1 && !string.IsNullOrWhiteSpace(sectorDriverName))
                text = RadioPhraseCatalog.Address(text, sectorDriverName);
            if (lapStillRunning && SectorPushFits(state))
                text += " " + catalog.Format("own-sector-best-push", pushVariants.Select("own-sector-best-push", catalog.Count("own-sector-best-push")));
            return Add(state, now, "sector-best", text, evidence, 3, sectorBestVariants, "own-sector-best", variant);
        }

        private int sectorBestCount;
        private string sectorDriverName = "Rob";

        /// <summary>Gewinn aus zwei fliegenden Sektoren: höchstens 1,5 s bzw. 5 % des Sektors.</summary>
        internal static bool PlausibleSectorGain(float gain, float sectorSeconds) =>
            gain >= .01f && sectorSeconds > 0 && gain <= Math.Max(1.5f, sectorSeconds * .05f);

        /// <summary>Namen von Gegnern im Sektorvergleich nennen (Einstellung „Fahrernamen senden“).</summary>
        internal bool SendNames = true;

        /// <summary>
        /// Derselbe Sektor auf der schnellsten gültigen Runde der Klasse (nur Gegner mit gespeicherten Sektorzeiten): „Auf der
        /// schnellsten Runde der Klasse hatte Mendez hier 22,433. Dir fehlen 0,164.“ Null ohne belastbare Vergleichsrunde.
        /// </summary>
        internal static string ClassBestSectorText(GameStateData state, int sector, float own, bool names)
        {
            if (state?.OpponentData == null || sector < 0 || !(own > 0)) return null;
            OpponentData holder = null; LapData best = null;
            foreach (var o in state.OpponentData.Values)
            {
                if (o == null || o.OpponentLapData == null) continue;
                if (state.carClass != null && o.CarClass != null && !CarData.IsCarClassEqual(state.carClass, o.CarClass)) continue;
                foreach (var lap in o.OpponentLapData)
                {
                    if (lap == null || !lap.IsValid || lap.InLap || lap.OutLap || !Good(lap.LapTime) || lap.SectorTimes == null ||
                        sector >= lap.SectorTimes.Length || !TrackAwareness.InRange(lap.SectorTimes[sector], 1, 3600).HasValue) continue;
                    if (best == null || lap.LapTime < best.LapTime) { best = lap; holder = o; }
                }
            }
            if (best == null) return null;
            float reference = best.SectorTimes[sector];
            double delta = own - reference;
            if (Math.Abs(delta) > Math.Max(3, reference * .1)) return null;
            string name = names && holder.CanUseName ? RadioPhraseCatalog.SafeRivalName(holder.DriverRawName) : null;
            return ClassBestSectorPhrase(name, reference, delta);
        }

        internal static string ClassBestSectorPhrase(string name, float reference, double delta)
        {
            string r = RadioLanguage.Num(reference, "0.000"), d = RadioLanguage.Num(Math.Abs(delta), "0.000");
            bool named = !string.IsNullOrWhiteSpace(name);
            string who = named ? name : RadioLanguage.Get("session_lap_observer.the_class_fastest");
            if (Math.Abs(delta) < .0005)
                return RadioVariants.Pick("sector-class-equal",
                    RadioLanguage.Format("session_lap_observer.exactly_as_quick_as_on_the", who),
                    RadioLanguage.Format("session_lap_observer.level_with_on_their_best_lap", who),
                    RadioLanguage.Format("session_lap_observer.to_the_thousandth_like_on_the", who),
                    RadioLanguage.Format("session_lap_observer.that_s_exactly_s_time_on", who),
                    RadioLanguage.Format("session_lap_observer.dead_level_with_on_the_class", who),
                    RadioLanguage.Format("session_lap_observer.no_difference_to_on_the_class", who));
            if (delta < 0)
                return RadioVariants.Pick("sector-class-faster",
                    RadioLanguage.Format("session_lap_observer.quicker_than_on_the_fastest_lap", who, d),
                    RadioLanguage.Format("session_lap_observer.that_beats_on_the_class_best", who, d),
                    RadioLanguage.Format("session_lap_observer.here_you_re_quicker_than_on", d, who),
                    RadioLanguage.Format("session_lap_observer.class_best_beaten_here_ahead_of", d, who),
                    RadioLanguage.Format("session_lap_observer.better_than_on_the_fastest_lap", who, d),
                    RadioLanguage.Format("session_lap_observer.strong_quicker_than_on_the_class", d, who));
            return RadioVariants.Pick("sector-class-slower",
                RadioLanguage.Format("session_lap_observer.on_the_fastest_lap_of_the", who, r, d),
                RadioLanguage.Format("session_lap_observer.to_the_class_best_you_re", d, who, r),
                RadioLanguage.Format("session_lap_observer.compared_with_on_their_best_lap", who, d),
                RadioLanguage.Format("session_lap_observer.on_the_class_best_had_here", who, r, d),
                RadioLanguage.Format("session_lap_observer.still_behind_on_the_class_fastest", d, who),
                RadioLanguage.Format("session_lap_observer.was_quicker_here_on_the_class", who, d, r));
        }

        /// <summary>Gewinn gegenüber der bisherigen eigenen Sektorbestzeit, null ohne belegten Gewinn.</summary>
        internal static string SectorGainText(float gain)
        {
            if (!(gain >= .01f) || gain > 30) return null;
            string g = gain.ToString("0.000", RadioLanguage.Culture) + RadioLanguage.Get("active_race_observer.seconds");
            return RadioVariants.Pick("sector-gain",
                RadioLanguage.Format("session_lap_observer.quicker_than_your_previous_best", g),
                RadioLanguage.Format("session_lap_observer.that_s_gained_on_your_old", g),
                RadioLanguage.Format("session_lap_observer.improved_by", g),
                RadioLanguage.Format("session_lap_observer.better_than_before", g),
                RadioLanguage.Format("session_lap_observer.found_on_your_previous_best", g),
                RadioLanguage.Format("session_lap_observer.quicker_than_your_old_best", g),
                RadioLanguage.Format("session_lap_observer.you_found_there_very_good", g),
                RadioLanguage.Format("session_lap_observer.new_mark_better_than_before", g));
        }
        private readonly RadioVariantCursor pushVariants = new RadioVariantCursor();

        /// <summary>Ansporn nur, wenn die Runde noch läuft und gültig ist; im Rennen seltener und nie im engen Zweikampf.</summary>
        private bool SectorPushFits(GameStateData state)
        {
            var s = state.SessionData;
            if (!s.CurrentLapIsValid || state.PitData.OnInLap || state.FlagData.isLocalYellow) return false;
            if (s.SessionType != SessionType.Race) return sectorBestCount % 3 != 0;
            bool battle = Math.Abs(s.TimeDeltaFront) > 0 && Math.Abs(s.TimeDeltaFront) < 1f || Math.Abs(s.TimeDeltaBehind) > 0 && Math.Abs(s.TimeDeltaBehind) < 1f;
            return !battle && sectorBestCount % 3 == 1;
        }

        /// <summary>Größter Vorsprung auf die eigene Bestzeit nach zwei Sektoren, der im Rennen noch angesagt wird.</summary>
        internal const double MaxRacePaceDelta = 15;

        /// <summary>Hinweis „auf Bestzeitkurs“ im Rennen: Runde gültig, keine Gelbe Flagge, kein Zweikampf unter einer Sekunde.</summary>
        internal static bool RacePaceHintFits(GameStateData state)
        {
            var s = state?.SessionData;
            if (s == null || !s.CurrentLapIsValid || state.PitData.OnInLap || state.PitData.InPitlane || state.FlagData.isLocalYellow) return false;
            return !(Math.Abs(s.TimeDeltaFront) > 0 && Math.Abs(s.TimeDeltaFront) < 1f || Math.Abs(s.TimeDeltaBehind) > 0 && Math.Abs(s.TimeDeltaBehind) < 1f);
        }

        private bool ObservePersonalBestPace(GameStateData state, LapData lap, int sector, DateTime now)
        {
            // RaceRoom Monza 22.11. (Rob): „Du solltest ansagen, wenn ich meine besten Sektorzeiten fahre, dass ich auf meiner
            // schnellsten Runde sein könnte.“ In Runde 7 war Sektor 2 persönliche Bestzeit, die Runde wurde Bestzeit – Funk: nichts,
            // weil dieser Hinweis im Rennen abgeschaltet war. Jetzt auch im Rennen, nur nicht im engen Zweikampf.
            bool race = type == SessionType.Race;
            if (sector != 1 || !GoodSector(lap.SectorTimes[0]) || race && now - lastSectorBestCall < TimeSpan.FromSeconds(55)) return false;
            if (race && !RacePaceHintFits(state)) { LiveDiagnostics.Decision("own-best-pace", "skipped", "race_battle_or_invalid_lap"); return false; }
            var s = state.SessionData;
            float s1 = s.PlayerBestLapSector1Time, s2 = s.PlayerBestLapSector2Time, s3 = s.PlayerBestLapSector3Time;
            if (!Good(personalBest)) return false;
            if (!GoodSector(s1) || !GoodSector(s2) || !GoodSector(s3) || Math.Abs(s1 + s2 + s3 - personalBest) > .10f)
            {
                var best = s.PlayerLapData.LastOrDefault(candidate => candidate.IsValid && !candidate.InLap && !candidate.OutLap &&
                    Math.Abs(candidate.LapTime - personalBest) < .01f && candidate.SectorTimes?.Length == 3 &&
                    candidate.SectorTimes.All(GoodSector) && Math.Abs(candidate.SectorTimes.Sum() - candidate.LapTime) <= .10f);
                if (best == null) return false;
                s1 = best.SectorTimes[0];
                s2 = best.SectorTimes[1];
            }
            double delta = s1 + s2 - lap.SectorTimes[0] - lap.SectorTimes[1];
            // Im Rennen ist die erste Bestzeit oft die Startrunde aus dem Stand – dann liegt die schnelle Runde deutlich darunter.
            if (delta < .25 || delta > (race ? MaxRacePaceDelta : 3))
            { LiveDiagnostics.Decision("own-best-pace", "skipped", "delta_" + delta.ToString("0.00", CultureInfo.InvariantCulture)); return false; }
            var catalog = RadioPhraseCatalog.Current;
            int variant = SelectVariant("own-best-pace", bestPaceVariants);
            var call = Add(state, now, "own-best-pace", catalog.Format("own-best-pace", variant, GermanRadioText.Interval(delta)),
                "same_personal_best_lap_two_elapsed_splits", 3, bestPaceVariants, "own-best-pace", variant);
            call.AdditionalValidity = live => live.SessionData.CurrentLapIsValid && !live.SessionData.SectorTimingEstimated && live.SessionData.SectorNumber == 3 &&
                !live.PitData.OnInLap && !live.FlagData.isLocalYellow;
            return true;
        }

        private bool firstSectorTimeCalled;
        private DateTime lastSectorTimeCall;
        private int sectorTimeVariant;

        /// <summary>
        /// Rob 14.–16.11.: erste Sektorzeit zeitnah hören; sonst nur interessante Sektoren (knapp an der eigenen Bestmarke),
        /// selten und nie im Rennen. Bestsektoren selbst laufen über ObserveLivePersonalBest.
        /// </summary>
        private bool ObserveInterestingSector(GameStateData state, LapData lap, int sector, DateTime now)
        {
            if (type == SessionType.Race || now - lastSectorBestCall < TimeSpan.FromSeconds(55)) return false;
            var s = state.SessionData;
            float time = lap.SectorTimes[sector];
            float prior = completedSectorBest[sector];
            float native = sector == 0 ? s.PlayerBestSector1Time : s.PlayerBestSector2Time;
            float reference = GoodSector(prior) && GoodSector(native) ? Math.Min(prior, native) : GoodSector(prior) ? prior : native;
            string text;
            int v = sectorTimeVariant++;
            string t = time.ToString("0.000", RadioLanguage.Culture);
            if (!GoodSector(reference))
            {
                if (sector != 0 || firstSectorTimeCalled) return false;
                firstSectorTimeCalled = true;
                text = v % 2 == 0
                    ? RadioLanguage.Format("session_lap_observer.first_sector_seconds_that_s_our", t)
                    : RadioLanguage.Format("session_lap_observer.sector_one_in_we_compare_from", t);
            }
            else
            {
                double over = time - reference;
                // Rob 16.11. (Mosport): „0,000 Sekunden über deiner Bestmarke“ – gleiche Zeit ist keine Nachricht.
                if (over < .001 || over > .15 || now - lastSectorTimeCall < TimeSpan.FromMinutes(3)) return false;
                string d = over < .1 ? RadioLanguage.Num(over, "0.000") + RadioLanguage.Get("active_race_observer.seconds") : GermanRadioText.Interval(over);
                switch (v % 3)
                {
                    case 0: text = RadioLanguage.Format("session_lap_observer.sector_only_off_your_best_there", (sector + 1), d); break;
                    case 1: text = RadioLanguage.Format("session_lap_observer.close_in_sector_to_your_best", (sector + 1), d); break;
                    default: text = RadioLanguage.Format("session_lap_observer.sector_in_behind_your_best_nearly", (sector + 1), t, d); break;
                }
            }
            lastSectorTimeCall = now;
            var call = Add(state, now, "sector-time", text, GoodSector(reference) ? "valid_split_close_to_personal_best" : "first_valid_split_without_reference", 2);
            int currentSector = s.SectorNumber;
            call.AdditionalValidity = live => live.SessionData.CurrentLapIsValid && live.SessionData.SectorNumber == currentSector &&
                !live.PitData.OnInLap && !live.FlagData.isLocalYellow;
            return true;
        }

        private static bool GoodSector(float seconds) => seconds >= 1 && seconds < 3600;
        private static int SelectVariant(string group, RadioVariantCursor cursor) => cursor.Select(group, RadioPhraseCatalog.Current.Count(group));

        private void ObserveCompletedSectorBest(GameStateData state, LapRecord lap, DateTime now, bool announce)
        {
            bool race = type == SessionType.Race;
            int sector = -1;
            // Training/Qualifying: jede Verbesserung zählt (Sektor 1 und 2 kamen schon live, hier bleibt meist Sektor 3).
            float improvement = race ? .019f : .0009f;
            bool pb = false;
            for (int i = 0; i < completedSectorBest.Length; i++)
            {
                float measured = lap.SectorTimes[i], prior = completedSectorBest[i];
                if (!TrackAwareness.InRange(measured, 1, 3600).HasValue || measured > lap.LapTime) continue;
                float reference = race || prior > 0 ? prior : sectorSeed[i];
                if (reference > 0 && reference - measured > improvement)
                {
                    sector = i;
                    improvement = reference - measured;
                    pb = !GoodSector(sectorSeed[i]) || sectorSeed[i] - measured >= .001f;
                }
                if (prior <= 0 || measured < prior) completedSectorBest[i] = measured;
            }
            if (sector < 0 || !announce) return;
            if (race)
            {
                if (now - lastSectorBestCall < TimeSpan.FromSeconds(55)) return;
                OfferSectorBest(state, now, sector, lap.SectorTimes[sector], "valid_completed_player_lap_and_improved_recorded_sector", false, improvement);
                return;
            }
            string text = pb ? RadioVariants.Pick("sector-pb-" + sector, SessionBestPhrases.SectorPersonalBest(sector)) :
                RadioVariants.Pick("sector-improved-" + sector, SessionBestPhrases.SectorImproved(sector));
            string gained = SessionBestPhrases.Gain(improvement);
            if (gained != null) text += " " + gained;
            if (sessionSectorCount++ % 2 == 0 && !string.IsNullOrWhiteSpace(sectorDriverName))
                text = RadioPhraseCatalog.Address(text, sectorDriverName);
            var call = Add(state, now, "sector-best", text, pb ? "completed_lap_sector_personal_best" : "completed_lap_sector_faster_than_session_best", 4);
            call.AdditionalValidity = live => !live.PitData.InPitlane && !live.FlagData.isLocalYellow;
        }

        private void ObserveQualifyingSector(GameStateData state, GameStateData previous, DateTime now, bool names, TrackAwareness tracks)
        {
            var s = state.SessionData;
            int sector = s.SectorNumber - 2;
            if (previous == null || previous.SessionData.SessionId != session || previous.SessionData.SessionType != type ||
                previous.SessionData.SectorNumber != s.SectorNumber - 1 || sector < 0 || sector > 1 ||
                !s.CurrentLapIsValid || state.PitData.InPitlane || state.PitData.OnOutLap || state.PitData.OnInLap ||
                lastSectorCallLap == s.CompletedLaps && lastSectorCall == sector) return;
            var current = s.PlayerLapData.LastOrDefault();
            if (current == null || current.LapNumber != s.CompletedLaps + 1 || !current.IsValid ||
                current.SectorTimes == null || sector >= current.SectorTimes.Length) return;
            float own = current.SectorTimes[sector];
            if (!TrackAwareness.InRange(own, 1, 3600).HasValue) return;
            var leaders = state.OpponentData.Where(p => p.Value != null && p.Value.IsActive && p.Value.ClassPosition == 1 &&
                state.carClass != null && CarData.IsCarClassEqual(state.carClass, p.Value.CarClass)).Take(2).ToArray();
            if (leaders.Length != 1) { FieldSector(state, sector, own, now); return; }
            var leader = leaders[0];
            if (tracks != null && !tracks.OpponentFresh(new RaceDataContext { GameState = state, NowUtc = now,
                LastTelemetryUtc = state.SourceTelemetryUtc == DateTime.MinValue ? state.Now : state.SourceTelemetryUtc }, leader.Value)) { FieldSector(state, sector, own, now); return; }
            var best = leader.Value.OpponentLapData.LastOrDefault(lap => lap.IsValid && !lap.InLap && !lap.OutLap &&
                Good(lap.LapTime) && Math.Abs(lap.LapTime - leader.Value.CurrentBestLapTime) < .001f);
            if (best?.SectorTimes == null || sector >= best.SectorTimes.Length ||
                !TrackAwareness.InRange(best.SectorTimes[sector], 1, 3600).HasValue) { FieldSector(state, sector, own, now); return; }
            double delta = own - best.SectorTimes[sector];
            if (Math.Abs(delta) < .025 || Math.Abs(delta) > 15) return;

            string name = names && leader.Value.CanUseName ? RadioPhraseCatalog.SafeRivalName(leader.Value.DriverRawName) : "";
            string formatted = RadioLanguage.Num(Math.Abs(delta), "0.000");
            string reference = name.Length == 0 ? RadioLanguage.Get("session_lap_observer.the_class_leader_s_best_lap") :
                RadioLanguage.Format("session_lap_observer.on_their_best_lap", name);
            int variant = SelectVariant("quali-sector-comparison", sectorVariants);
            string text = RadioPhraseCatalog.Current.Format("quali-sector-comparison", variant, (sector + 1).ToString(CultureInfo.InvariantCulture),
                RadioLanguage.Num(own, "0.000"), formatted, delta < 0 ? RadioLanguage.Get("session_lap_observer.faster") : RadioLanguage.Get("session_lap_observer.slower"), reference);
            var call = Add(state, now, "quali-sector", text, "completed_sector_vs_verified_class_leader_best_lap", 4, sectorVariants,
                "quali-sector-comparison", variant);
            string identity = RaceReader.Identity(leader.Key, leader.Value);
            int observedSector = s.SectorNumber;
            float referenceLapTime = best.LapTime;
            call.FieldNamesAllowed = name.Length != 0;
            call.AdditionalValidity = live => live.SessionData.CurrentLapIsValid && live.SessionData.SectorNumber == observedSector &&
                live.OpponentData.TryGetValue(leader.Key, out var opponent) && opponent.IsActive && opponent.ClassPosition == 1 &&
                RaceReader.Identity(leader.Key, opponent) == identity && Math.Abs(opponent.CurrentBestLapTime - referenceLapTime) < .001f;
            if (tracks != null)
                call.TimedValidity = (live, at) => live.OpponentData.TryGetValue(leader.Key, out var opponent) &&
                    tracks.OpponentFresh(new RaceDataContext { GameState = live, NowUtc = at, LastTelemetryUtc = live.Now }, opponent);
            lastSectorCallLap = s.CompletedLaps;
            lastSectorCall = sector;
        }

        private int firstComparisonVariant;

        // ---------- Rob 18.11.: Qualifying professioneller – Zielzeit, Sektorvergleich, wo die Zeit liegt ----------

        /// <summary>Sektorzeiten der schnellsten Runde der Konkurrenz in Robs Klasse (Crew-Chief-Zeitnahme); null ohne Daten.</summary>
        internal static float[] FieldBestSectors(GameStateData gs)
        {
            var t = gs?.TimingData;
            if (t == null) return null;
            var v = new[] { t.getPlayerClassOpponentBestLapSector1Time(), t.getPlayerClassOpponentBestLapSector2Time(), t.getPlayerClassOpponentBestLapSector3Time() };
            return v.All(x => x >= 1 && x < 3600) ? v : null;
        }

        /// <summary>Ersatz, wenn der Klassenführende keine prüfbaren Sektorzeiten liefert: Vergleich mit der schnellsten Runde der Konkurrenz.</summary>
        private void FieldSector(GameStateData state, int sector, float own, DateTime now)
        {
            var s = state.SessionData;
            var field = FieldBestSectors(state);
            if (field == null) return;
            double delta = own - field[sector];
            if (Math.Abs(delta) < .025 || Math.Abs(delta) > 15) return;
            var call = Add(state, now, "quali-sector", SectorVsField(sector, delta, fieldSectorVariant++), "completed_sector_vs_class_opponent_best_lap_sector", 4);
            int observedSector = s.SectorNumber;
            call.AdditionalValidity = live => live.SessionData.CurrentLapIsValid && live.SessionData.SectorNumber == observedSector && !live.FlagData.isLocalYellow;
            lastSectorCallLap = s.CompletedLaps;
            lastSectorCall = sector;
        }
        private int fieldSectorVariant, targetVariant, analysisVariant, lastAnalysisLap = -100, attemptsVariant, lastAttemptsAnnounced = -1;

        private int lastOutlapGapLap = -1, outlapGapVariant;

        /// <summary>Freie Bahn für die schnelle Runde? Auf der Aufwärmrunde im Qualifying (60–92 % der Runde) einmal den Abstand
        /// zu den Autos vor und hinter Rob ansagen. Nur mit gemessenem Zeitabstand auf der Strecke (gleicher Streckenpunkt).</summary>
        private void ObserveOutlapGap(GameStateData gs, TrackAwareness tracks, DateTime now)
        {
            var s = gs.SessionData;
            if (!QualifyingResultWatch.Supported(type) || tracks == null || !gs.PitData.OnOutLap || gs.PitData.InPitlane ||
                s.SessionPhase != SessionPhase.Green || lastOutlapGapLap == s.CompletedLaps) return;
            var snap = tracks.Snapshot;
            if (snap == null || snap.SessionId != s.SessionId || now < snap.Utc || now - snap.Utc > TimeSpan.FromSeconds(1) || !(snap.LengthM > 0) || !snap.PlayerDistanceM.HasValue) return;
            double progress = snap.PlayerDistanceM.Value / snap.LengthM.Value;
            if (progress < .6 || progress > .92) return;
            TrackCarPosition ahead = null, behind = null;
            foreach (var c in snap.Cars)
            {
                if (c.InPits || !c.SpatiallyConsistent || !c.RouteGapM.HasValue || !c.TrackIntervalSeconds.HasValue) continue;
                if (c.RouteGapM > 0 && (ahead == null || c.RouteGapM < ahead.RouteGapM)) ahead = c;
                if (c.RouteGapM < 0 && (behind == null || c.RouteGapM > behind.RouteGapM)) behind = c;
            }
            string text = OutlapGapText(ahead == null ? -1 : Math.Abs(ahead.TrackIntervalSeconds.Value), ahead != null && !ahead.OnOutLap && !ahead.OnInLap,
                behind == null ? -1 : Math.Abs(behind.TrackIntervalSeconds.Value), behind != null && !behind.OnOutLap && !behind.OnInLap, outlapGapVariant++);
            lastOutlapGapLap = s.CompletedLaps;
            if (text == null) return;
            var call = Add(gs, now, "quali-outlap-gap", text, "outlap_track_interval_to_nearest_cars_ahead_and_behind", 3);
            call.AdditionalValidity = live => live.PitData.OnOutLap && !live.PitData.InPitlane && !live.FlagData.isLocalYellow;
        }

        /// <summary>Ansage zur Lücke vor der schnellen Runde; null, wenn nichts Belastbares zu sagen ist.</summary>
        internal static string OutlapGapText(double ahead, bool aheadFlying, double behind, bool behindFlying, int variant)
        {
            // LMU 18.11.: „schnelles Auto hinten, 0 Sekunden“ – unter einer Sekunde mit Zehntel.
            string a = ahead > 0 ? RadioLanguage.Num(ahead, ahead < 1 ? "0.0" : "0") : null, b = behind > 0 ? RadioLanguage.Num(behind, behind < 1 ? "0.0" : "0") : null;
            if (behind > 0 && behind < 4 && behindFlying)
                return Of(variant,
                    RadioLanguage.Format("session_lap_observer.car_behind_on_a_flying_lap", b),
                    RadioLanguage.Format("session_lap_observer.heads_up_fast_car_behind_seconds", b),
                    RadioLanguage.Format("session_lap_observer.seconds_behind_you_someone_on_a", b),
                    RadioLanguage.Format("session_lap_observer.fast_traffic_behind_seconds_give_him", b),
                    RadioLanguage.Format("session_lap_observer.quick_car_behind_seconds_give_him", b),
                    RadioLanguage.Format("session_lap_observer.someone_s_on_a_lap_behind", b),
                    RadioLanguage.Format("session_lap_observer.behind_you_seconds_he_s_chasing", b));
            if (ahead > 0 && ahead < 5)
                return aheadFlying ? Of(variant,
                    RadioLanguage.Format("session_lap_observer.only_seconds_to_the_car_ahead", a),
                    RadioLanguage.Format("session_lap_observer.seconds_to_the_car_ahead_that", a),
                    RadioLanguage.Format("session_lap_observer.too_close_seconds_drop_back_a", a),
                    RadioLanguage.Format("session_lap_observer.ahead_seconds_open_the_gap_to", a),
                    RadioLanguage.Format("session_lap_observer.just_seconds_to_the_car_ahead", a),
                    RadioLanguage.Format("session_lap_observer.seconds_ahead_that_s_too_close", a),
                    RadioLanguage.Format("session_lap_observer.car_ahead_on_a_flyer_seconds", a)) : Of(variant,
                    RadioLanguage.Format("session_lap_observer.car_ahead_on_his_out_lap", a),
                    RadioLanguage.Format("session_lap_observer.seconds_to_a_slow_car_ahead", a),
                    RadioLanguage.Format("session_lap_observer.someone_s_cruising_ahead_seconds_keep", a),
                    RadioLanguage.Format("session_lap_observer.traffic_ahead_seconds_ease_off_and", a),
                    RadioLanguage.Format("session_lap_observer.car_ahead_on_his_out_lap_2", a),
                    RadioLanguage.Format("session_lap_observer.seconds_to_a_slow_car_ahead_2", a),
                    RadioLanguage.Format("session_lap_observer.slow_traffic_ahead_seconds_drop_back", a));
            if ((ahead < 0 || ahead >= 8) && (behind < 0 || behind >= 6) && (ahead > 0 || behind > 0))
                return Of(variant,
                    a != null && b != null ? RadioLanguage.Format("session_lap_observer.good_gap_flying_lap_both", a, b)
                        : a != null ? RadioLanguage.Format("session_lap_observer.good_gap_flying_lap_ahead", a)
                        : RadioLanguage.Format("session_lap_observer.good_gap_flying_lap_behind", b),
                    RadioLanguage.Get("session_lap_observer.clear_track_ahead_get_tyres_and"),
                    a != null ? RadioLanguage.Format("session_lap_observer.gap_is_good_ahead", a)
                        : RadioLanguage.Get("session_lap_observer.gap_is_good"),
                    RadioLanguage.Get("session_lap_observer.room_ahead_and_behind_get_ready"),
                    RadioLanguage.Get("session_lap_observer.clean_gap_now_put_the_lap"),
                    RadioLanguage.Get("session_lap_observer.nobody_in_the_way_tyres_up"));
            return null;
        }

        /// <summary>Arbeitsmappe 0.51, A2: Rundenvorgabe der Session erreicht (nur bei Rundenlimit; ein Zeitqualifying zählt nach Uhr).</summary>
        internal static bool LapLimitReached(bool fixedTime, int sessionLaps, int completedLaps) =>
            !fixedTime && sessionLaps > 0 && completedLaps >= sessionLaps;

        /// <summary>
        /// Zeitsession: Lässt die Uhr nach der gerade begonnenen Runde noch eine weitere zu? Rundenzeit: eigene Bestzeit, sonst
        /// letzte Runde, sonst Klassenbestzeit. Ohne Uhr oder Rundenzeit false (dann entscheidet die Sim-Schätzung wie bisher).
        /// </summary>
        internal static bool ClockAllowsAnotherLap(bool fixedTime, float remaining, float ownBest, float lastLap, float classBest)
        {
            if (!fixedTime || float.IsNaN(remaining) || !(remaining > 0)) return false;
            float lap = Good(ownBest) ? ownBest : Good(lastLap) ? lastLap : Good(classBest) ? classBest : float.NaN;
            return !float.IsNaN(lap) && remaining > lap + 3;
        }

        /// <summary>Schnelle Runden, die nach der gerade begonnenen noch starten können; -1, wenn unsicher (Restzeit nah an einer
        /// Rundenzeit, ±3 s) oder ohne Messwerte. Eine Runde, die vor Ablauf beginnt, darf zu Ende gefahren werden.</summary>
        internal static int AttemptsAfterThisLap(float remaining, float lapTime)
        {
            if (!(remaining > 0) || !Good(lapTime)) return -1;
            double ratio = remaining / lapTime;
            double frac = ratio - Math.Floor(ratio);
            if (frac * lapTime < 3 || (1 - frac) * lapTime < 3) return -1;
            return (int)Math.Ceiling(ratio) - 1;
        }

        internal static string AttemptsText(int more, int variant)
        {
            if (more == 1)
                return Of(variant,
                    RadioLanguage.Get("session_lap_observer.after_this_lap_there_s_time"),
                    RadioLanguage.Get("session_lap_observer.two_attempts_left_this_one_and"),
                    RadioLanguage.Get("session_lap_observer.the_clock_gives_you_one_more"),
                    RadioLanguage.Get("session_lap_observer.one_more_chance_after_this_get"),
                    RadioLanguage.Get("session_lap_observer.one_more_go_after_this_so"),
                    RadioLanguage.Get("session_lap_observer.one_more_go_after_this_lap"));
            return Of(variant,
                RadioLanguage.Get("session_lap_observer.after_this_lap_there_s_time_2"),
                RadioLanguage.Get("session_lap_observer.three_laps_still_fit_in_this"),
                RadioLanguage.Get("session_lap_observer.time_for_this_one_and_two"),
                RadioLanguage.Get("session_lap_observer.two_chances_after_this_no_rush"),
                RadioLanguage.Get("session_lap_observer.remaining_time_covers_two_more_flying"),
                RadioLanguage.Get("session_lap_observer.two_laps_left_after_this_one"));
        }
        private DateTime lastAnalysisUtc = DateTime.MinValue;

        internal static string SectorVsField(int sector, double delta, int variant)
        {
            string n = (sector + 1).ToString(CultureInfo.InvariantCulture);
            string d = RadioLanguage.Num(Math.Abs(delta), "0.000");
            if (delta < 0)
                return Of(variant,
                    RadioLanguage.Format("session_lap_observer.sector_up_on_the_best_time", n, d),
                    RadioLanguage.Format("session_lap_observer.green_sector_minus_to_the_best", n, d),
                    RadioLanguage.Format("session_lap_observer.you_re_up_after_sector_don", d, n),
                    RadioLanguage.Format("session_lap_observer.sector_quicker_than_everyone_up_bring", n, d),
                    RadioLanguage.Format("session_lap_observer.minus_after_sector_that_s_pole", d, n),
                    RadioLanguage.Format("session_lap_observer.purple_in_sector_under_the_best", n, d));
            return Of(variant,
                RadioLanguage.Format("session_lap_observer.sector_plus_to_the_best_time", n, d),
                RadioLanguage.Format("session_lap_observer.after_sector_behind_the_best_time", n, d),
                RadioLanguage.Format("session_lap_observer.sector_costs_to_the_top_there", n, d),
                RadioLanguage.Format("session_lap_observer.plus_in_sector_stay_calm_the", d, n),
                RadioLanguage.Format("session_lap_observer.sector_shy_of_the_best_keep", n, d),
                RadioLanguage.Format("session_lap_observer.behind_the_best_after_sector_get", d, n),
                RadioLanguage.Format("session_lap_observer.down_after_sector_get_it_back", d, n));
        }

        /// <summary>Beste Rundenzeit der Klasse, die für einen Zielplatz reicht (nächste Stufe: P10, P5, P3, Pole).</summary>
        internal static int TargetPosition(int position) => position > 10 ? 10 : position > 5 ? 5 : position > 3 ? 3 : 1;

        /// <summary>Zielansage beim Start einer schnellen Runde im Qualifying: Bestzeit, eigener Stand, was es für den nächsten Schritt braucht.</summary>
        internal static string TargetText(float best, string bestName, int position, float mine, int targetPos, float targetTime, int variant)
        {
            if (!Good(best))
                return Of(variant,
                    RadioLanguage.Get("session_lap_observer.no_times_on_the_board_yet"),
                    RadioLanguage.Get("session_lap_observer.the_timesheet_is_empty_first_reference"),
                    RadioLanguage.Get("session_lap_observer.clear_timesheet_build_a_clean_lap"),
                    RadioLanguage.Get("session_lap_observer.nobody_s_set_a_time_yet"),
                    RadioLanguage.Get("session_lap_observer.empty_timesheet_the_first_time_is"),
                    RadioLanguage.Get("session_lap_observer.no_reference_yet_put_a_clean"));
            string b = LocalAnswers.LapTime(best);
            string who = string.IsNullOrWhiteSpace(bestName) ? "" : bestName;
            if (!Good(mine) || position <= 0)
                return Of(variant,
                    who.Length > 0 ? RadioLanguage.Format("session_lap_observer.best_time_ref_who", b, who) : RadioLanguage.Format("session_lap_observer.best_time_ref", b),
                    RadioLanguage.Format("session_lap_observer.reference_get_a_clean_time_on", b),
                    who.Length > 0 ? RadioLanguage.Format("session_lap_observer.top_time_build_who", b, who) : RadioLanguage.Format("session_lap_observer.top_time_build", b),
                    RadioLanguage.Format("session_lap_observer.benchmark_find_your_rhythm_then_attack", b),
                    who.Length > 0 ? RadioLanguage.Format("session_lap_observer.mark_is_who", b, who) : RadioLanguage.Format("session_lap_observer.mark_is", b),
                    RadioLanguage.Format("session_lap_observer.best_so_far_that_s_what", b),
                    who.Length > 0 ? RadioLanguage.Format("session_lap_observer.top_time_step_who", b, who) : RadioLanguage.Format("session_lap_observer.top_time_step", b));
            string p = position.ToString(RadioLanguage.Culture), m = LocalAnswers.LapTime(mine);
            if (position == 1)
                return Of(variant,
                    RadioLanguage.Format("session_lap_observer.you_re_on_pole_with_every", m),
                    RadioLanguage.Format("session_lap_observer.p1_with_extend_the_margin", m),
                    RadioLanguage.Format("session_lap_observer.pole_is_yours_now_add_a", m),
                    RadioLanguage.Format("session_lap_observer.top_with_the_others_are_still", m),
                    RadioLanguage.Format("session_lap_observer.pole_position_with_go_again_if", m),
                    RadioLanguage.Format("session_lap_observer.you_re_on_top_keep_them", m));
            string t = Good(targetTime) ? LocalAnswers.LapTime(targetTime) : null;
            string goal = targetPos == 1 ? RadioLanguage.Get("session_lap_observer.pole") : RadioLanguage.Format("session_lap_observer.p", targetPos);
            if (t == null)
                return Of(variant,
                    RadioLanguage.Format("session_lap_observer.you_re_p_with_best_time", p, m, b),
                    RadioLanguage.Format("session_lap_observer.p_right_now_top_time", p, m, b),
                    RadioLanguage.Format("session_lap_observer.is_the_mark_you_ve_got", b, m),
                    RadioLanguage.Format("session_lap_observer.p_at_the_moment_there_s", p, b),
                    RadioLanguage.Format("session_lap_observer.p_with_target_is_the", p, m, b),
                    RadioLanguage.Format("session_lap_observer.currently_p_your_time_best", p, m, b),
                    RadioLanguage.Format("session_lap_observer.with_you_re_p_the_top", m, p, b));
            return Of(variant,
                RadioLanguage.Format("session_lap_observer.you_re_p_with_for_you", p, m, goal, t, b),
                RadioLanguage.Format("session_lap_observer.target_that_s_currently_p", t, goal, p),
                RadioLanguage.Format("session_lap_observer.puts_you_on_you_ve_got", t, goal, m),
                RadioLanguage.Format("session_lap_observer.p_at_the_moment_is_a", p, goal.Substring(0, 1).ToUpper(RadioLanguage.Culture), goal.Substring(1), t),
                RadioLanguage.Format("session_lap_observer.this_lap_for_best_focus", t, goal, b),
                RadioLanguage.Format("session_lap_observer.for_you_need_right_now_p", goal, t, p, m),
                RadioLanguage.Format("session_lap_observer.the_target_for_is_best_is", goal, t, b));
        }

        /// <summary>Nach einer sauberen Quali-Runde: In welchem Sektor liegt die Zeit gegenüber der schnellsten Runde der Konkurrenz?</summary>
        internal static string LapAnalysis(float[] own, float[] field, int variant)
        {
            if (own == null || field == null || own.Length < 3 || field.Length < 3) return null;
            var d = Enumerable.Range(0, 3).Select(i => (double)own[i] - field[i]).ToArray();
            int worst = Array.IndexOf(d, d.Max()), best = Array.IndexOf(d, d.Min());
            string W = (worst + 1).ToString(CultureInfo.InvariantCulture), B = (best + 1).ToString(CultureInfo.InvariantCulture);
            string lose = RadioLanguage.Num(Math.Abs(d[worst]), "0.000"), gain = RadioLanguage.Num(Math.Abs(d[best]), "0.000");
            if (d.All(x => x <= 0))
                return Of(variant,
                    RadioLanguage.Get("session_lap_observer.quicker_than_the_field_in_all"),
                    RadioLanguage.Format("session_lap_observer.three_green_sectors_most_gained_in", B, gain),
                    RadioLanguage.Format("session_lap_observer.ahead_everywhere_sector_is_your_strength", B, gain),
                    RadioLanguage.Format("session_lap_observer.no_weakness_to_see_sector_especially", B),
                    RadioLanguage.Format("session_lap_observer.ahead_in_all_three_sectors_sector", B, gain),
                    RadioLanguage.Format("session_lap_observer.perfect_lap_fastest_everywhere_most_of", B));
            if (d[worst] < .025) return null;
            bool strong = d[best] < 0;
            return Of(variant,
                RadioLanguage.Format(strong ? "session_lap_observer.time_in_sector_strong" : "session_lap_observer.time_in_sector", W, lose, B),
                RadioLanguage.Format("session_lap_observer.sector_costs_the_most_that_s", W, lose),
                RadioLanguage.Format(strong ? "session_lap_observer.analysis_loss_strong" : "session_lap_observer.analysis_loss", W, lose, B),
                RadioLanguage.Format("session_lap_observer.biggest_deficit_in_sector_focus_on", W, lose),
                RadioLanguage.Format("session_lap_observer.sector_is_the_one_to_fix", W, lose),
                RadioLanguage.Format(strong ? "session_lap_observer.you_lose_sector_strong" : "session_lap_observer.you_lose_sector", W, lose, B),
                RadioLanguage.Format(strong ? "session_lap_observer.sector_down_strong" : "session_lap_observer.sector_down", W, lose, B));
        }

        /// <summary>Zeit der Konkurrenz auf einem Klassenplatz (Bestzeit), -1 ohne Daten.</summary>
        internal static float TimeAtPosition(GameStateData gs, int position)
        {
            var o = gs.OpponentData.Values.FirstOrDefault(x => SameClass(gs, x) && x.ClassPosition == position && Good(x.CurrentBestLapTime));
            return o == null ? -1 : o.CurrentBestLapTime;
        }

        private void OfferQualiTarget(GameStateData gs, DateTime now, bool names)
        {
            if (!QualifyingResultWatch.Supported(type)) return;
            var s = gs.SessionData;
            float best = FieldBest(gs), mine = s.PlayerLapTimeSessionBest;
            var holder = Good(best) ? gs.OpponentData.Values.Where(o => SameClass(gs, o) && Good(o.CurrentBestLapTime) && Math.Abs(o.CurrentBestLapTime - best) < .01f).Take(2).ToArray() : new OpponentData[0];
            string who = names && holder.Length == 1 && holder[0].CanUseName ? RadioPhraseCatalog.SafeRivalName(holder[0].DriverRawName) : "";
            int pos = s.ClassPosition, target = TargetPosition(pos);
            // 0.45 (Rob 02.12.): Steht nur Robs eigene Zeit auf der Liste, ist Platz 1 keine Pole, sondern ein Teilfeld. Unzureichend
            // belegt: keine Zielansage.
            if (Good(mine) && pos == 1 && !gs.OpponentData.Values.Any(o => o != null && SameClass(gs, o) && Good(o.CurrentBestLapTime)))
            { LiveDiagnostics.Decision("quali-target", "rejected", "partial_field_only_own_time"); return; }
            float targetTime = Good(mine) && pos > 1 ? TimeAtPosition(gs, target) : -1;
            if (Good(mine) && Good(best) && mine < best) best = mine; // Rob selbst hat die Bestzeit
            var call = Add(gs, now, "quali-target", TargetText(best, who, Good(mine) ? pos : 0, mine, target, targetTime, targetVariant++),
                "timed_lap_start_class_best_own_best_and_target_position_time", 3);
            call.AdditionalValidity = live => live.SessionData.CurrentLapIsValid && !live.PitData.InPitlane && !live.FlagData.isLocalYellow;
            call.FieldNamesAllowed = who.Length > 0;
        }

        /// <summary>
        /// Rob 16.11.: Nach der ersten gezeiteten Runde ein kurzer, natürlicher Vergleich mit der aktuellen Bestzeit der Klasse
        /// (mit Namen, wenn erlaubt und eindeutig). Ohne bekannte Bestzeit kein Satz.
        /// </summary>
        internal static string FirstLapComparison(GameStateData gs, float mine, bool names, int variant)
        {
            float best = FieldBest(gs);
            if (!Good(best) || !Good(mine) || mine <= best + .01f) return "";
            var holder = gs.OpponentData.Values.Where(o => SameClass(gs, o) && Good(o.CurrentBestLapTime) && Math.Abs(o.CurrentBestLapTime - best) < .01f).Take(2).ToArray();
            string who = names && holder.Length == 1 && holder[0].CanUseName ? RadioPhraseCatalog.SafeRivalName(holder[0].DriverRawName) : "";
            string gap = GermanRadioText.Interval(mine - best);
            string bestTime = LocalAnswers.LapTime(best);
            switch (((variant % 3) + 3) % 3)
            {
                case 0: return who.Length > 0
                    ? RadioLanguage.Format("session_lap_observer.has_the_best_with_you_re", who, bestTime, gap)
                    : RadioLanguage.Format("session_lap_observer.you_re_off_the_best_a", gap);
                case 1: return RadioLanguage.Format("session_lap_observer.that_s_behind_the_top_we", gap, (who.Length > 0 ? ", " + who : ""));
                default: return who.Length > 0
                    ? RadioLanguage.Format("session_lap_observer.benchmark_to_find_who", bestTime, gap, who)
                    : RadioLanguage.Format("session_lap_observer.benchmark_to_find", bestTime, gap);
            }
        }

        private static bool SameClass(GameStateData gs, OpponentData o) =>
            o != null && o.IsActive && gs.carClass != null && CarData.IsCarClassEqual(gs.carClass, o.CarClass);

        private static float FieldBest(GameStateData gs)
        {
            float best = gs.SessionData.PlayerClassSessionBestLapTime;
            foreach (var o in gs.OpponentData.Values)
                if (SameClass(gs, o) && Good(o.CurrentBestLapTime) && (!Good(best) || o.CurrentBestLapTime < best)) best = o.CurrentBestLapTime;
            return best;
        }

        internal static string FastestLapText(string name, float best, float mine, bool classOnly, int variant)
        {
            string who = string.IsNullOrEmpty(name) ? RadioLanguage.Get("native_field_events.a_rival") : name;
            return who + (classOnly
                ? RadioLanguage.Get("session_lap_observer.sets_the_fastest_lap_in_class")
                : RadioLanguage.Get("session_lap_observer.sets_the_fastest_lap")) + LocalAnswers.LapTime(best) + ". " +
                GapAndPush(best, mine, variant);
        }

        /// <summary>
        /// Eigene Bestzeit für den Vergleich mit der schnellsten Runde im Feld. LMU Sebring 24.11.: „Deine Beste heute 12,5 dahinter“ –
        /// im Rennen war nur die Startrunde gefahren. Die Startrunde ist kein Maßstab; im Rennen zählt die eigene Beste erst ab der
        /// zweiten Runde. Ohne Vergleichsrunde nennt Ben nur die Zeit des Gegners.
        /// </summary>
        internal static float ComparableOwnBest(GameStateData gs)
        {
            if (gs == null) return -1;
            var s = gs.SessionData;
            if (s.SessionType == SessionType.Race && s.CompletedLaps < 2) return -1;
            // iRacing Navarra 28.11. (N6): „Zu deiner eigenen Bestzeit fehlen 20,9“ – die beste Rennrunde war die Startrunde mit
            // Zwischenfall (2:01,865), heute ging 1:46,404. Mehr als 3 % über der Bestzeit von heute ist keine Referenz.
            if (s.SessionType == SessionType.Race && !RaceLapRepresentative(s.PlayerLapTimeSessionBest, TodayBest(gs))) return -1;
            return s.PlayerLapTimeSessionBest;
        }

        /// <summary>Die beste Rennrunde taugt als Bezug: höchstens 3 % langsamer als Robs Bestzeit von heute (ohne die: immer).</summary>
        internal static bool RaceLapRepresentative(float raceBest, float todayBest) =>
            !Good(todayBest) || !Good(raceBest) || raceBest <= todayBest * 1.03f;

        /// <summary>Die Sim übernimmt die Runde als Klassenbestzeit, und kein Gegner hält diese Zeit: Es ist Robs eigene Bestzeit.</summary>
        internal static bool SimCountsAsOwnBest(GameStateData gs, float lapTime)
        {
            if (gs == null || !Good(lapTime)) return false;
            var s = gs.SessionData;
            if (!Good(s.PlayerClassSessionBestLapTime) || Math.Abs(s.PlayerClassSessionBestLapTime - lapTime) >= .01f) return false;
            return !gs.OpponentData.Values.Any(o => o != null && Good(o.CurrentBestLapTime) && Math.Abs(o.CurrentBestLapTime - lapTime) < .01f);
        }

        private static LapRecord Confirmed(LapRecord lap) => new LapRecord
        {
            LapNumber = lap.LapNumber, LapTime = lap.LapTime, ClockLapTime = lap.ClockLapTime, Valid = true, Green = lap.Green,
            Position = lap.Position, FuelAtEnd = lap.FuelAtEnd, FuelUsed = lap.FuelUsed, TyreWear = lap.TyreWear, PeakTyreTemps = lap.PeakTyreTemps,
            SectorTimes = lap.SectorTimes, InPitLap = lap.InPitLap, RecordedUtc = lap.RecordedUtc
        };

        // Robs beste gültige Runde heute auf dieser Strecke mit diesem Auto, über alle Sessions (Hotlap, Training, Quali, Rennen).
        private static readonly object todayGate = new object();
        private static string todayKey;
        private static float todayBest = -1;

        private static string TodayKey(GameStateData gs)
        {
            var track = gs?.SessionData?.TrackDefinition?.name;
            // 0.43 (A2): auch das Auto gehört dazu; die Bestzeit von heute dient als Rundenzeit zu Rennbeginn (Mastercode: gleiche Kombination).
            return string.IsNullOrWhiteSpace(track) ? null : track + "|" + (gs.carName ?? "") + "|" + DateTime.UtcNow.ToLocalTime().Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        internal static void RememberTodayBest(GameStateData gs, LapRecord lap)
        {
            if (lap == null || !lap.Valid || lap.InPitLap || !Good(lap.LapTime)) return;
            string key = TodayKey(gs);
            if (key == null) return;
            lock (todayGate)
            {
                if (key != todayKey) { todayKey = key; todayBest = -1; }
                if (!Good(todayBest) || lap.LapTime < todayBest) todayBest = lap.LapTime;
            }
        }

        /// <summary>Robs beste gültige Runde heute auf dieser Strecke (auch aus Hotlap, Training oder Quali), -1 = keine.</summary>
        internal static float TodayBest(GameStateData gs)
        {
            string key = TodayKey(gs);
            lock (todayGate) return key != null && key == todayKey ? todayBest : -1;
        }

        internal static void ResetTodayBest() { lock (todayGate) { todayKey = null; todayBest = -1; } }

        /// <summary>
        /// RaceRoom Salzburg 24.11.: Gegner-Bestzeiten im Rennen kamen ohne Vergleich, weil Robs erste Rennrunden gestrichen waren.
        /// Rob: „Kommt eine Bestzeit von einem Fahrer, muss ich die hören und wissen im Vergleich zu mir.“ Verglichen wird mit der
        /// besten Rennrunde, sonst mit Robs Bestzeit von heute (Training, Quali), sonst mit seiner letzten Runde.
        /// </summary>
        internal static string GapToOwnAndPush(float best, GameStateData gs, int variant)
        {
            float mine = ComparableOwnBest(gs);
            float today = TodayBest(gs);
            // Arbeitsmappe 0.51, A4 (iRacing Suzuka 07.12.): 21:18:29 „deine Bestzeit 0,69 dahinter“ (Bestzeit von heute), 21:19:00
            // „deine Beste 2,8 dahinter“ (beste Rennrunde) – zwei Bezüge binnen 30 s. Es gilt immer die schnellere eigene Zeit von heute.
            if (Good(mine) && (!Good(today) || mine <= today + .01f)) return GapAndPush(best, mine, variant);
            string text = "";
            var s = gs?.SessionData;
            float last = s != null && (s.SessionType != SessionType.Race || s.CompletedLaps >= 2) ? s.LapTimePrevious : -1;
            if (Good(today) && today > best + .01f)
            {
                string gap = RadioLanguage.Num(today - best, today - best < 1 ? "0.00" : "0.0");
                text = RadioVariants.Pick("field-best-vs-today",
                    RadioLanguage.Format("session_lap_observer.your_best_today_is_slower", gap),
                    RadioLanguage.Format("session_lap_observer.that_s_quicker_than_your_best", gap),
                    RadioLanguage.Format("session_lap_observer.against_your_best_today_quicker", gap),
                    RadioLanguage.Format("session_lap_observer.your_quickest_lap_today_is_slower", gap),
                    RadioLanguage.Format("session_lap_observer.that_s_up_on_your_best", gap),
                    RadioLanguage.Format("session_lap_observer.your_best_lap_today_is_slower", gap));
            }
            else if (Good(last) && last > best + .01f)
            {
                string gap = RadioLanguage.Num(last - best, last - best < 1 ? "0.00" : "0.0");
                text = RadioVariants.Pick("field-best-vs-last",
                    RadioLanguage.Format("session_lap_observer.your_last_lap_was_slower", gap),
                    RadioLanguage.Format("session_lap_observer.that_s_up_on_your_last", gap),
                    RadioLanguage.Format("session_lap_observer.your_last_time_is_behind_that", gap),
                    RadioLanguage.Format("session_lap_observer.compared_with_your_last_lap_quicker", gap),
                    RadioLanguage.Format("session_lap_observer.you_re_off_that_with_your", gap),
                    RadioLanguage.Format("session_lap_observer.your_last_lap_is_behind_that", gap));
            }
            return text + GapAndPush(best, -1, variant);
        }

        /// <summary>
        /// RaceRoom Salzburg 24.11. (Rob: „so schnell wie möglich brauche ich meinen Verbrauch, wenigstens gut geschätzt“): Im Training
        /// kam der Verbrauch erst auf Nachfrage. Nach gut einem Sechstel Runde ohne Box sagt Mik eine erste Schätzung an.
        /// </summary>
        private void OfferEarlyFuel(GameStateData gs, DateTime now, bool race, bool green, AiRaceMemory fuelHistory)
        {
            if (race || !green || earlyFuelOffered || firstFuelOffered || fuelHistory == null || gs.PitData.InPitlane) return;
            // Prüfliste 9 (RaceRoom 27.11.): Gemessenes aus Training/Quali gilt vom Start weg, statt neu hochzurechnen.
            float carried = FuelCarry.FromEarlierSessions(gs, out int carriedLaps, out SessionType from);
            if (TrackAwareness.InRange(carried, .05, 50).HasValue && gs.FuelData.FuelUseActive)
            {
                earlyFuelOffered = true;
                var carry = Add(gs, now, "fuel-early", CarriedFuelText(FuelWatch.Litres(carried), carriedLaps, from), "measured_fuel_from_earlier_session_" + carriedLaps + "_laps", 4);
                carry.AdditionalValidity = live => live.FuelData.FuelUseActive && !live.PitData.InPitlane;
                return;
            }
            float length = gs.SessionData.TrackDefinition == null ? 0 : gs.SessionData.TrackDefinition.trackLength;
            float estimate = fuelHistory.ProvisionalFuelPerLap(gs, out float metres);
            // RaceRoom 27.11.: nach 537 m „1,1 Liter“ (echt 2,0), nach einem Start-Ziel-Stück „2,6“. Der Verbrauch ist über die Runde
            // ungleich verteilt; erst ab einer halben Runde ist die Hochrechnung brauchbar.
            if (!(length > 500) || metres < Math.Max(EarlyFuelMinimumMetres, length * EarlyFuelMinimumLapShare) || !TrackAwareness.InRange(estimate, .05, 50).HasValue) return;
            earlyFuelOffered = true;
            string used = FuelWatch.Litres(estimate);
            var call = Add(gs, now, "fuel-early", EarlyFuelText(used), "provisional_fuel_from_tank_and_distance_" + (int)metres + "m", 4);
            call.AdditionalValidity = live => live.FuelData.FuelUseActive && !live.PitData.InPitlane;
        }

        internal const float EarlyFuelMinimumMetres = 400, EarlyFuelMinimumLapShare = .5f;

        internal static string CarriedFuelText(string used, int laps, SessionType from)
        {
            string session = RadioLanguage.Get(from == SessionType.Qualify ? "session_lap_observer.from_qualifying" : "session_lap_observer.from_practice");
            string n = laps.ToString(RadioLanguage.Culture);
            return RadioVariants.Pick("fuel-carried",
                RadioLanguage.Format(laps == 1 ? "session_lap_observer.carried_fuel_1_single" : "session_lap_observer.carried_fuel_1_plural", session, used, n),
                RadioLanguage.Format("session_lap_observer.carried_fuel_2", session, used),
                RadioLanguage.Format("session_lap_observer.carried_fuel_3", session, used),
                RadioLanguage.Format("session_lap_observer.carried_fuel_4", session, used),
                RadioLanguage.Format(laps == 1 ? "session_lap_observer.carried_fuel_5_single" : "session_lap_observer.carried_fuel_5_plural", session, used, n),
                RadioLanguage.Format("session_lap_observer.carried_fuel_6", session, used));
        }

        internal static string EarlyFuelText(string used) => RadioVariants.Pick("fuel-early",
            RadioLanguage.Format("session_lap_observer.first_fuel_estimate_about_per_lap", used),
            RadioLanguage.Format("session_lap_observer.provisional_fuel_around_a_lap_from", used),
            RadioLanguage.Format("session_lap_observer.fuel_projection_roughly_per_lap_the", used),
            RadioLanguage.Format("session_lap_observer.estimate_s_in_about_of_fuel", used),
            RadioLanguage.Format("session_lap_observer.first_consumption_figure_roughly_per_lap", used),
                RadioLanguage.Format("session_lap_observer.rough_estimate_around_per_lap_exact", used));

        /// <summary>Eigener Rückstand auf die schnellste Runde (falls bekannt) und ein Ansporn.</summary>
        internal static string GapAndPush(float best, float mine, int variant)
        {
            string text = "";
            if (Good(mine) && mine > best + .01f)
            {
                string gap = RadioLanguage.Num(mine - best, mine - best < 1 ? "0.00" : "0.0");
                // Rob 23.11.: Bestzeiten im Feld immer gegen seine eigene beste Runde in diesem Rennen, nie zweimal gleich gesagt.
                text = RadioVariants.Pick("field-best-vs-own",
                    RadioLanguage.Format("session_lap_observer.you_re_seconds_off", gap),
                    RadioLanguage.Format("session_lap_observer.your_best_today_is_behind_that", gap),
                    RadioLanguage.Format("session_lap_observer.that_s_quicker_than_your_fastest", gap),
                    RadioLanguage.Format("session_lap_observer.compared_with_your_own_best_that", gap),
                    RadioLanguage.Format("session_lap_observer.your_quickest_lap_is_slower", gap),
                    RadioLanguage.Format("session_lap_observer.that_s_up_on_you", gap));
            }
            var push = MotivationPhrases;
            // Unabhängig vom Satzvarianten-Zähler weiterdrehen, damit der Ansporn nicht jedes Mal gleich klingt.
            int next = System.Threading.Interlocked.Increment(ref motivationCounter);
            return text + push[(int)((uint)(variant + next) % push.Length)];
        }

        private static int motivationCounter = -1;
        internal static string[] MotivationPhrases => RadioLanguage.Pick("session_lap_observer.motivation");

        /// <summary>
        /// Ist die eben gefahrene Runde die schnellste der Klasse? Entweder meldet die Sim sie selbst als Klassenbestzeit, oder
        /// (nur im Rennen) sie ist schneller als jede bisher gesehene Zeit im Feld.
        /// 0.43 Testfahrt AMS2 Watkins Glen 01.12.: Robs erste fliegende Runde 1:48,262 war schneller als Ilya Malyuevs 1:49,123; die
        /// Sim hatte ihre Klassenbestzeit im selben Takt noch nicht nachgezogen. Mik sagte nur „Runde in 1:48,262“, Rob: „Keine
        /// Mitteilung, dass ich die Bestzeit gefahren bin?“
        /// </summary>
        internal static bool ClassRecord(bool race, float time, float simClassBest, float fieldBestBefore) =>
            Good(simClassBest) && Math.Abs(time - simClassBest) < .01f && (!Good(fieldBestBefore) || time < fieldBestBefore - .01f) ||
            race && Good(fieldBestBefore) && time < fieldBestBefore - .01f;

        /// <summary>Training/Quali: erste gültige Zeit und jede Steigerung. Rennen: jede Steigerung, und die erste gezählte Runde
        /// (ab Runde 2, die Startrunde zählt nicht) nur, wenn sie gleich die schnellste der Klasse ist.</summary>
        internal static bool AnnounceOwnLap(bool race, bool first, bool improved, bool classRecord, int lapNumber) =>
            (!race && first) || improved || race && first && classRecord && lapNumber >= 2;

        private static bool Good(float t) { return !float.IsNaN(t) && !float.IsInfinity(t) && t > 10 && t < 3600; }

        private int raceLapVariant;

        /// <summary>Selbst gestoppte Zeit auf Zehntel, damit sie nicht genauer klingt, als sie ist („1:47,7“).</summary>
        internal static string ApproxLapTime(float seconds)
        {
            long tenths = (long)Math.Round(seconds * 10.0, MidpointRounding.AwayFromZero);
            long minutes = tenths / 600;
            decimal rest = (tenths % 600) / 10m;
            return minutes > 0 ? minutes + ":" + rest.ToString("00.0", RadioLanguage.Culture) : rest.ToString("0.0", RadioLanguage.Culture);
        }

        internal static string Delta(float seconds) =>
            RadioLanguage.Num(seconds, seconds < 1 ? "0.00" : "0.0") + RadioLanguage.Get("active_race_observer.seconds");

        /// <summary>Ein Satz zur gerade beendeten Rennrunde; null, wenn es nichts Ehrliches zu sagen gibt.</summary>
        internal static string RaceLapComment(bool valid, float lapTime, float clockTime, float bestBefore, int variant)
        {
            string[] set; string a = null, b = null;
            if (!valid)
            {
                if (Good(lapTime))
                {
                    a = LocalAnswers.LapTime(lapTime);
                    set = RadioLanguage.Pick("session_lap_observer.lap_deleted_the_doesn_t_count");
                }
                else if (Good(clockTime))
                {
                    a = ApproxLapTime(clockTime);
                    set = RadioLanguage.Pick("session_lap_observer.lap_deleted_our_clock_says_about");
                }
                else
                    set = RadioLanguage.Pick("session_lap_observer.lap_deleted_no_time_counted");
            }
            else
            {
                if (!Good(lapTime)) return null;
                a = LocalAnswers.LapTime(lapTime);
                float gap = Good(bestBefore) ? lapTime - bestBefore : float.NaN;
                if (float.IsNaN(gap))
                    set = RadioLanguage.Pick("session_lap_observer.lap_in");
                else if (gap <= .01f) return null; // Bestzeit oder gleich schnell: das übernimmt die Bestzeit-Ansage
                else
                {
                    b = Delta(gap);
                    set = gap <= .3f ? RadioLanguage.Pick("session_lap_observer.just_off_your_best") : RadioLanguage.Pick("session_lap_observer.off_your_best");
                }
            }
            string line = set[((variant % set.Length) + set.Length) % set.Length];
            return line.Replace("{0}", a ?? "").Replace("{1}", b ?? "");
        }
        /// <summary>Verbesserung im Rennen: beste Rennrunde, nicht „persönliche Bestzeit“ (die kann aus Training oder Quali stammen).</summary>
        internal static string RaceBestLine(string time, int variant)
        {
            string[] set = RadioLanguage.Pick("session_lap_observer.race_best_line");
            return set[((variant % set.Length) + set.Length) % set.Length].Replace("{0}", time);
        }

        private static bool IdentityMatches(string key, OpponentData before, OpponentData current) =>
            before != null && RaceReader.Identity(key, before) == RaceReader.Identity(key, current);
        private ObservedRaceCall Add(GameStateData gs, DateTime now, string topic, string text, string evidence, int priority,
            RadioVariantCursor cursor = null, string group = null, int variant = -1)
        {
            pending.RemoveAll(c => c.Topic == topic);
            var call = new ObservedRaceCall { Topic=topic, Text=text, Evidence=evidence, Priority=priority, Member=TeamMember.Mik,
                Position=-1, SessionId=session, SessionType=type, CompletedLaps=gs.SessionData.CompletedLaps,
                AllowLapFinish=topic == "own-lap" || topic == "near-best",
                DetectedUtc=now, ExpiresUtc=now.AddSeconds(topic.StartsWith("timed-lap-", StringComparison.Ordinal) ? 4 :
                    topic == "own-lap" ? 22 : topic == "race-lap" ? 20 : topic == "fuel-baseline" ? 180 : topic == "first-lap-fuel" || topic == "fuel-early" ? 30 :
                    topic == "qualifying-last" ? 7 : topic == "quali-target" ? 15 :
                    // Die Sektorbestzeit darf im Rennen auf eine Lücke im Funk warten (LMU Sebring 24.11.: dreimal nach 8 s verfallen).
                    topic == "sector-best" && type == SessionType.Race ? 20 : type == SessionType.Race ? 8 : 12) };
            if (group != null) call.BindVariant(cursor, group, variant);
            if (topic == "timed-lap-approach")
                call.AdditionalValidity = live => live.PitData.OnOutLap && live.SessionData.CurrentLapIsValid;
            pending.Add(call);
            LiveDiagnostics.Decision(topic,"detected",evidence,text,call.EventId);
            return call;
        }
        internal static readonly TimeSpan RivalBestSettle = TimeSpan.FromSeconds(5);

        public ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool routineBusy = false, bool ownLapOnly = false)
        {
            foreach (var delivered in pending.Where(c => c.DeliveryStartedUtc != DateTime.MinValue).ToArray())
            {
                if (delivered.DeliveryStartedUtc > lastRadio) lastRadio = delivered.DeliveryStartedUtc;
                if (delivered.Topic == "fuel-baseline") fuelBaselineReported = true;
                if ((delivered.Topic == "sector-best" || delivered.Topic == "own-best-pace" || delivered.Topic == "lap-on-pace") &&
                    delivered.DeliveryStartedUtc > lastSectorBestCall)
                    lastSectorBestCall = delivered.DeliveryStartedUtc;
                pending.Remove(delivered);
            }
            foreach (var expired in pending.Where(c => !c.IsValid(gs,now)).ToArray())
            {
                LiveDiagnostics.Decision(expired.Topic,"suppressed","expired_or_lap_changed",expired.Evidence,expired.EventId);
                pending.Remove(expired);
            }
            if (busy) return null;
            // RaceRoom Laguna 27.11.: zwei Feldbestzeiten in 4 s (Verfool, dann Kuck), beide gesagt. Eine Bestzeit wartet kurz;
            // kommt eine neuere, verfällt die alte, und nur die aktuelle wird gesagt.
            var call = pending.Where(c => c.CanReserve(now) && !(c.Topic == "rival-best" && now - c.DetectedUtc < RivalBestSettle) &&
                (c.Topic == "own-lap" || c.Topic == "qualifying-last" ||
                c.Topic == "first-lap-fuel" || c.Topic == "fuel-baseline" || c.Topic == "fuel-early" ||
                (c.Topic == "race-lap" || c.Topic == "rival-best") && now - lastRadio >= TimeSpan.FromSeconds(3) ||
                // Rob 24.11.: Sektor-Bestzeiten im Training/Qualifying kommen sofort, nicht erst nach acht Sekunden Funkstille.
                type != SessionType.Race && (c.Topic == "sector-best" || c.Topic == "own-best-pace") && now - lastRadio >= TimeSpan.FromSeconds(2) || !ownLapOnly &&
                (c.Topic == "near-best" || c.Topic == "lap-on-pace" || c.Topic == "quali-target" && now - lastRadio >= TimeSpan.FromSeconds(3) || !routineBusy && now - lastRadio >= TimeSpan.FromSeconds(8)))).OrderByDescending(c => c.Priority).FirstOrDefault();
            return call != null && call.TryReserve(now) ? call : null;
        }
    }

    /// <summary>
    /// Rob 24.11. (AMS2 Cascais, Training): „In der Quali und Practice immer eine kurze Ansage – Bestzeit im ersten Sektor, auch im
    /// zweiten, das könnte deine schnellste Runde werden. Bei der schnellsten Runde kurzes Lob und Motivation.“ Kurze Sätze, je fünf
    /// Formulierungen in DE/EN/ES. „Persönliche Bestzeit“ nur, wenn die Zeit auch die beim Einstieg mitgelieferte Bestmarke schlägt;
    /// sonst heißt es „verbessert“.
    /// </summary>
    internal static class SessionBestPhrases
    {
        private static string Ordinal(int sector) => sector == 0 ? RadioLanguage.Get("session_lap_observer.first") :
            sector == 1 ? RadioLanguage.Get("session_lap_observer.second") : RadioLanguage.Get("session_lap_observer.third");
        private static string Word(int sector) => sector == 0 ? RadioLanguage.Get("session_lap_observer.one") :
            sector == 1 ? RadioLanguage.Get("session_lap_observer.two") : RadioLanguage.Get("session_lap_observer.three");

        /// <summary>Persönliche Bestzeit in einem Sektor (kurz).</summary>
        internal static string[] SectorPersonalBest(int sector)
        {
            string o = Ordinal(sector), w = Word(sector);
            return Array.ConvertAll(RadioLanguage.Pick("session_lap_observer.sector_personal_best"),
                s => s.Replace("{0}", o).Replace("{1}", w));
        }

        /// <summary>Schneller als alles seit dem Einstieg, aber nicht unter der mitgelieferten Bestmarke.</summary>
        internal static string[] SectorImproved(int sector)
        {
            string o = Ordinal(sector), w = Word(sector);
            return Array.ConvertAll(RadioLanguage.Pick("session_lap_observer.sector_improved"),
                s => s.Replace("{0}", o).Replace("{1}", w));
        }

        /// <summary>Sektor 2 persönliche Bestzeit, nachdem Sektor 1 schon als persönliche Bestzeit zu hören war.</summary>
        internal static string[] SecondAfterFirstBest => RadioLanguage.Pick("session_lap_observer.personal_best_in_sector_two_as");

        /// <summary>Sektor 2 verbessert, nachdem Sektor 1 schon verbessert war (die mitgelieferte Bestmarke ist noch schneller).</summary>
        internal static string[] SecondAfterFirstImproved => RadioLanguage.Pick("session_lap_observer.sector_two_improved_as_well_this");

        /// <summary>Lila: schneller als jede Bestzeit der Klasse (Zusatz).</summary>
        internal static string[] PurpleSuffix => RadioLanguage.Pick("session_lap_observer.and_that_s_purple_quicker_than");

        /// <summary>Kurzer Gewinn gegenüber der bisherigen Marke, null ohne belegten Gewinn.</summary>
        internal static string Gain(float gain)
        {
            if (!(gain >= .01f) || gain > 30) return null;
            string g = gain.ToString("0.000", RadioLanguage.Culture);
            return RadioLanguage.Format("session_lap_observer.quicker", g);
        }

        /// <summary>Kurzes Lob und Motivation nach einer neuen persönlichen Bestzeit im Training oder Qualifying.</summary>
        internal static string[] LapBestMotivation => RadioLanguage.Pick("session_lap_observer.strong_driving_there_might_be_even");

        /// <summary>Schneller als alle Runden seit dem Einstieg, aber noch über der mitgelieferten persönlichen Bestzeit.</summary>
        internal static string[] LapImproved(string time, string gap) =>
            Array.ConvertAll(RadioLanguage.Pick("session_lap_observer.lap_improved"),
                s => s.Replace("{0}", time).Replace("{1}", gap));
    }
}
