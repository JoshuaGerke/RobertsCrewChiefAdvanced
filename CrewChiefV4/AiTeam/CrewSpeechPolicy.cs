using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CrewChiefV4.AiTeam
{
    /// <summary>At most one regular and one urgent render. Urgent rendering never waits for a normal cloud request.
    /// This is preparation only; the existing audio queue still gives Sara exclusive safety priority.</summary>
    public sealed class RadioRenderGate
    {
        private int regular,urgent,preparedRoutine,result;
        public bool PreparedRoutineBusy => Volatile.Read(ref preparedRoutine) != 0;
        public bool TryHoldRoutine() => Interlocked.CompareExchange(ref preparedRoutine, 1, 0) == 0;
        public void ReleaseRoutine() => Interlocked.Exchange(ref preparedRoutine, 0);
        public bool Busy {get{return Volatile.Read(ref regular)!=0 || Volatile.Read(ref urgent)!=0;}}
        public bool ResultBusy => Volatile.Read(ref result) != 0;
        public bool TryEnterResult() => !UrgentBusy && Interlocked.CompareExchange(ref result, 1, 0) == 0;
        public void ExitResult() => Interlocked.Exchange(ref result, 0);
        public bool UrgentBusy {get{return Volatile.Read(ref urgent)!=0;}}
        public bool TryEnter(bool urgentCall)
        {
            if(urgentCall) return Interlocked.CompareExchange(ref urgent,1,0)==0;
            if(UrgentBusy || Interlocked.CompareExchange(ref regular,1,0)!=0) return false;
            if(UrgentBusy) {Interlocked.Exchange(ref regular,0);return false;}
            return true;
        }
        public void Exit(bool urgentCall)
        {if(urgentCall)Interlocked.Exchange(ref urgent,0);else Interlocked.Exchange(ref regular,0);}
        public static bool IsUrgentPit(ObservedRaceCall call)
        {return call!=null && call.Priority>=7 && (call.Topic=="pit-limit" || call.Topic=="pit-speed");}
    }

    /// <summary>One voice identity throughout local and cloud radio; never silently substitute a provider.</summary>
    public static class CrewSpeechPolicy
    {
        /// <summary>
        /// N12 (iRacing Navarra 28.11.): Nach der eigenen Disqualifikation im Rennen spricht die Crew nur noch die Meldung selbst,
        /// die Bilanz und Boxen-/Sicherheitshinweise – keine Plätze, Vorfallpunkte oder Zuspruch mehr.
        /// </summary>
        internal static bool AllowedAfterDisqualification(string topic, CrewChiefV4.GameState.GameStateData gs)
        {
            if (gs == null || gs.SessionData.SessionType != CrewChiefV4.GameState.SessionType.Race || !gs.SessionData.IsDisqualified) return true;
            string t = topic ?? "";
            return t == "race-disqualified" || t == "race-summary" || t == "session-debrief" || t == "pit-finish" ||
                t.StartsWith("race-hazard", StringComparison.Ordinal) || t == "warning-incident-behind" || t.StartsWith("pit-limit", StringComparison.Ordinal);
        }

        public static string[] FirstTrackLimitPhrases => RadioLanguage.Pick("crew_speech_policy.first_track_limit_phrases");
        public static string[] RepeatedTrackLimitPhrases => RadioLanguage.Pick("crew_speech_policy.repeated_track_limit_phrases");
        public static string[] FirstInvalidLapPhrases => RadioLanguage.Pick("crew_speech_policy.first_invalid_lap_phrases");
        public static string[] RepeatedInvalidLapPhrases => RadioLanguage.Pick("crew_speech_policy.repeated_invalid_lap_phrases");
        /// <summary>Zusatz, wenn eine Tracklimit-Meldung die Runde ungültig macht.</summary>
        public static string LapInvalidSuffix => RadioLanguage.Get("crew_speech_policy.this_lap_is_invalid");
        // Both forms are prepared before driving; a track-limit warning alone does not prove lap invalidity.
        public static string[] TrackLimitPhrases => FirstTrackLimitPhrases.Concat(RepeatedTrackLimitPhrases)
            .Concat(FirstTrackLimitPhrases.Concat(RepeatedTrackLimitPhrases).Select(p => p + LapInvalidSuffix))
            .Concat(FirstInvalidLapPhrases).Concat(RepeatedInvalidLapPhrases).ToArray();
        public static string[] FinishPhrases => RadioLanguage.Pick("crew_speech_policy.finish_phrases");

        public static string[] RainStartPhrases => RadioLanguage.Pick("crew_speech_policy.rain_start_phrases");
        public static string[] RainStopPhrases => RadioLanguage.Pick("crew_speech_policy.rain_stop_phrases");
        public static string[] WetterPhrases => RadioLanguage.Pick("crew_speech_policy.wetter_phrases");
        public static string[] DrierPhrases => RadioLanguage.Pick("crew_speech_policy.drier_phrases");
        public static string[] PitSpeedPhrases => RadioLanguage.Pick("crew_speech_policy.pit_speed_phrases");
        public static string[] WeatherPhrases => PitSpeedPhrases.Concat(RainStartPhrases).Concat(RainStopPhrases).Concat(WetterPhrases).Concat(DrierPhrases).ToArray();

        public static string[] ContactPhrases => RadioLanguage.Pick("crew_speech_policy.contact_phrases");
        // Nur bei belegtem Kontakt mit starkem Tempoverlust oder schwerem Schaden, danach kommt der Schadensbericht.
        public static string[] HeavyContactPhrases => RadioLanguage.Pick("crew_speech_policy.heavy_contact_phrases");
        public static string[] StoppedPhrases => RadioLanguage.Pick("crew_speech_policy.stopped_phrases");
        public static string[] OffTrackPhrases => RadioLanguage.Pick("crew_speech_policy.off_track_phrases");
        public static string[] DamageDetectedPhrases => RadioLanguage.Pick("crew_speech_policy.damage_detected_phrases");
        public static string RainTrackHint => RadioLanguage.Get("crew_speech_policy.it_s_raining_right_now_careful");
        public static string WetTrackHint => RadioLanguage.Get("crew_speech_policy.the_track_is_wet_careful_on");
        public static string[] IncidentPhrases => ContactPhrases.Concat(HeavyContactPhrases).Concat(DamageDetectedPhrases).Concat(StoppedPhrases).Concat(OffTrackPhrases)
            .Concat(OffTrackPhrases.Select(p => p + WetTrackHint)).Concat(OffTrackPhrases.Select(p => p + RainTrackHint)).ToArray();

        /// <summary>Rob 17.11.2026: Nur Sara als Spotterin darf eine laufende Crew-Ansage unterbrechen; Ben und Mik warten.</summary>
        internal static bool MayInterruptCrew(TeamMember speaker) => speaker == TeamMember.Sara;

        /// <summary>Gefahr auf der Strecke: Unfall, stehendes oder langsames Auto vor dir.</summary>
        internal static bool IsHazardTopic(string topic) =>
            topic == "race-hazard-ahead" || topic == "traffic-catching" ||
            (topic ?? "").StartsWith("warning-native-incident-", StringComparison.Ordinal);

        /// <summary>Rob 18.11.2026: Gefahrenwarnungen spricht Sara, damit sie eine laufende Ansage unterbrechen darf.
        /// Spottet Sara gerade nicht (aus, oder „Spotter aus“ per Funk), bleibt die Warnung bei Ben – ohne Unterbrechung.</summary>
        internal static TeamMember HazardSpeaker(string topic, TeamMember planned, bool saraSpotting) =>
            planned == TeamMember.Ben && saraSpotting && IsHazardTopic(topic) ? TeamMember.Sara : planned;

        /// <summary>Alle vorbereiteten Gefahrensätze, die Sara statt Ben sprechen kann.</summary>
        internal static IEnumerable<string> HazardPhrases =>
            RaceTrafficWatch.PreparedPhrases.Concat(NativeIncidentWatch.Phrases)
                .Concat(TrackSituationWatch.CatchingPhrases).Concat(TrackSituationWatch.StoppedPhrases);

        public static bool CanInterruptForHazard(bool currentIsAi, bool currentIsSpotter, bool currentIsBleep, int currentPriority, int incomingPriority)
        { return currentIsAi && !currentIsSpotter && !currentIsBleep && incomingPriority >= 7 && currentPriority < incomingPriority; }

        /// <summary>Stufe, ab der eine Gefahr eine Antwort an Rob abschneiden darf (dringende Gefahr, Flagge, Schaden mit „Box“).</summary>
        internal const int InterruptAnswerPriority = 8;

        /// <summary>
        /// LMU 21.11.: Sara schnitt viermal Antworten an Rob ab, darunter mit „Der stehende Wagen ist noch da“ und einem langsamen
        /// Auto 200 m voraus. Eine Antwort auf Robs Frage (Clip ohne Thema) weicht nur noch einer dringenden Gefahr ab Stufe 8.
        /// </summary>
        internal static bool CanInterruptForHazard(bool currentIsAi, bool currentIsSpotter, bool currentIsBleep, int currentPriority,
            int incomingPriority, string currentTopic)
        {
            bool answer = currentIsAi && string.IsNullOrEmpty(currentTopic);
            return CanInterruptForHazard(currentIsAi, currentIsSpotter, currentIsBleep, currentPriority, incomingPriority) &&
                (!answer || incomingPriority >= InterruptAnswerPriority);
        }

        /// <summary>0.43 (A3): Nur ein stehender Wagen, ein Dreher über die Linie oder ein Hindernis gilt als bestätigte Gefahr.</summary>
        internal static bool ConfirmedHazard(Hazards.Hazard hazard) =>
            hazard == Hazards.Hazard.Stopped || hazard == Hazards.Hazard.CrossingPath || hazard == Hazards.Hazard.Obstruction;

        /// <summary>Letzte Runde, Rennstart oder Antwort auf Robs Frage (KI-Clip ohne Thema).</summary>
        internal static bool ProtectedCall(bool currentIsAi, string currentTopic) =>
            currentIsAi && string.IsNullOrEmpty(currentTopic) || RadioPlayback.Protected(currentTopic);

        /// <summary>
        /// 0.43 (A3, Imola 30.11., 19:47:54): Saras Fehlalarm „langsamer Verkehr“ (Stufe 7) schnitt „Rob, letzte Runde!“ nach
        /// 0,08 s ab. Eine geschützte Ansage (<see cref="ProtectedCall"/>) darf nur eine bestätigte Gefahr abschneiden.
        /// </summary>
        internal static bool CanInterruptForHazard(bool currentIsAi, bool currentIsSpotter, bool currentIsBleep, int currentPriority,
            int incomingPriority, string currentTopic, Hazards.Hazard confirmed) =>
            CanInterruptForHazard(currentIsAi, currentIsSpotter, currentIsBleep, currentPriority, incomingPriority, currentTopic) &&
            (!ProtectedCall(currentIsAi, currentTopic) || ConfirmedHazard(confirmed));

        /// <summary>Ab dieser Stufe hat eine Meldung von Sara Vorrang vor laufendem Funk von Ben und Mik.</summary>
        internal const int SaraPrecedencePriority = 5;

        /// <summary>
        /// Rob 24.11. (LMU Algarve): „Sara war fast stumm, Ben und Mik haben sie überchattet, dabei sollte Sara mit ihren Meldungen
        /// immer Vorrang haben.“ Ihre Warnung wartete hinter Bens 25 s langem Zwischenstand und verfiel. Eine Sara-Meldung ab Stufe 5
        /// löst jeden laufenden Funk von Ben und Mik mit niedrigerer Stufe ab (sinnvolle Meldungen werden später nachgereicht).
        /// Antworten auf Robs Fragen (Clip ohne Thema) weichen nur einer dringenden Gefahr ab Stufe 8; Spotter und Funkton laufen zu Ende.
        /// </summary>
        /// <param name="incoming">0.43 (A3): bestätigte Gefahr des neuen Clips. Letzte Runde, Start und Antworten weichen nur einer solchen.</param>
        internal static bool CanSaraCut(bool currentIsAi, bool currentIsSpotter, bool currentIsBleep, int currentPriority, string currentTopic,
            int incomingPriority, Hazards.Hazard incoming = Hazards.Hazard.None)
        {
            if (!currentIsAi || currentIsSpotter || currentIsBleep || incomingPriority < SaraPrecedencePriority || currentPriority >= incomingPriority)
                return false;
            if (ProtectedCall(currentIsAi, currentTopic) && !ConfirmedHazard(incoming)) return false;
            return !string.IsNullOrEmpty(currentTopic) || incomingPriority >= InterruptAnswerPriority;
        }

        /// <summary>
        /// 0.47 (RaceRoom Silverstone 04.12.): Bens Begrüßung lief 12,5 s und endete 1,7 s nach Grün; der Startruf kam zu spät.
        /// Bei Grün löst der kurze Startruf laufendes Vorstart-Gerede (Begrüßung, Formation, Routine bis Stufe 3) ab.
        /// </summary>
        internal static bool StartCutsPreStartTalk(string topic) => topic == "race-start";

        internal static bool CanInterruptForResult(bool currentIsAi, bool currentIsSpotter, bool currentIsBleep,
            int currentPriority, string currentTopic = null, string nextTopic = null)
        {
            return currentIsAi && !currentIsSpotter && !currentIsBleep &&
                // Quali 20.11.: Die neue Bestzeit kam 9 s nach der Ziellinie, weil eine Routinemeldung lief. Die eigene Rundenzeit
                // darf jede laufende Routinemeldung bis Stufe 4 ablösen; Antworten auf Robs Fragen (ohne Thema) laufen zu Ende.
                (currentPriority < 4 || nextTopic == "own-lap" && currentPriority == 4 && !string.IsNullOrEmpty(currentTopic));
        }

        internal static DateTime EngineerPlaybackDeadline(DateTime deadline, DateTime queued, bool safetyRadio, bool engineerCritical)
        {
            DateTime spare = queued.AddMilliseconds(500);
            return safetyRadio && engineerCritical && spare < deadline ? spare : deadline;
        }

        public static bool HasSpokenText(string text)
        { return text != null && text.Any(char.IsLetterOrDigit); }

        public static string VoiceIdentity(AiTeamSettings s, TeamMember member)
        {
            string voice = s.TtsProvider == AiTtsProvider.ELEVENLABS ? s.ElevenLabsModel + "|" + s.ElevenLabsVoiceFor(member)
                : s.TtsProvider == AiTtsProvider.WINDOWS ? s.WindowsVoiceFor(member) : s.TtsModel + "|" + s.VoiceFor(member);
            return s.TtsProvider + "|" + voice + "|radio=" + s.RadioEffect;
        }

        public static string CacheKey(AiTeamSettings s, TeamMember member, string text)
        { return VoiceIdentity(s, member) + "|" + text; }

        public static bool IsPreparedPhrase(TeamMember member, string text)
        {
            return member == TeamMember.Sara && (FlagWatch.AllPhrases.Contains(text) || text.Length <= 60 || HazardPhrases.Contains(text)) ||
                member == TeamMember.Mik && (LiveWarningDispatcher.MikPhrases.Contains(text) || ThermalWatch.PreparedPhrases.Contains(text) || TrackLimitPhrases.Contains(text) || IncidentPhrases.Contains(text) || WeatherPhrases.Contains(text) || PitLaneWatch.IsPreparedPhrase(text)) || member == TeamMember.Mik && (FinishPhrases.Contains(text) || text == RaceRadioLanguage.DisqualificationCall || text == SessionLapObserver.TimedLapStartPhrase || text == SessionLapObserver.TimedLapApproachPhrase) ||
                member == TeamMember.Ben && (TrackSituationWatch.ClosingAheadPhrases.Contains(text) || text == IncidentWatch.DamagePitAdvicePhrase ||
                    TrackSituationWatch.CatchingPhrases.Contains(text) || TrackSituationWatch.StoppedPhrases.Contains(text) ||
                    TrackSituationWatch.ApproachingPhrases.Contains(text) || RaceSituationWatch.IsPreparedPhrase(text) ||
                    RaceTrafficWatch.PreparedPhrases.Contains(text) || NativeIncidentWatch.Phrases.Contains(text) || MulticlassTraffic.PreparedPhrases.Contains(text));
        }

        public static bool CacheOnly(bool automatic, int priority, TeamMember member)
        { return automatic && (priority >= 8 && member == TeamMember.Sara || priority >= 7 && member == TeamMember.Ben); }

        // End-to-end lifetime includes synthesis and the audio queue, not only time after enqueue.
        public static int LifetimeSeconds(bool automatic, int priority)
        { return automatic ? (priority >= 8 ? 2 : priority >= 6 ? 6 : 10) : 20; }
    }
}
