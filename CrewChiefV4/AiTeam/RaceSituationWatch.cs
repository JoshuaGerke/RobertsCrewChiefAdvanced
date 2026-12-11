using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Event-driven observations; never reads optional reporting intervals.</summary>
    public sealed class RaceSituationWatch
    {
        private readonly Dictionary<string, DateTime> last = new Dictionary<string, DateTime>();
        private readonly Random random = new Random();
        private int session = int.MinValue, formationCount, previousVariant = -1;
        private DateTime nextFormation;
        private static readonly int R3eCarsOffset = Marshal.OffsetOf(typeof(CrewChiefV4.RaceRoom.RaceRoomData.RaceRoomShared), "NumCars").ToInt32();
        private static readonly int R3eDriverSize = Marshal.SizeOf(typeof(CrewChiefV4.RaceRoom.RaceRoomData.DriverData));
        // RaceRoom 3.6 start information (reserved slots in 3.5). Only trusted for 3.6+, a fresh
        // frame, the documented layout and an unambiguous current vehicle slot.
        internal static bool RaceRoomStart(GameStateData gs, DateTime now, out int mode, out int phase)
        {
            mode = phase = -1;
            var wrapper = gs?.rawGameData as CrewChiefV4.RaceRoom.R3ESharedMemoryReader.R3EStructWrapper;
            if (wrapper == null || wrapper.data.VersionMajor != 3 || wrapper.data.VersionMinor < 6) return false;
            var raw = wrapper.data;
            long source = wrapper.sourceSampleTicks>0 ? wrapper.sourceSampleTicks : wrapper.ticksWhenRead;
            if(now.Ticks<source || now.Ticks-source>TimeSpan.TicksPerSecond) return true;
            if (wrapper.ticksWhenRead <= 0 || now.Ticks < wrapper.ticksWhenRead ||
                now.Ticks - wrapper.ticksWhenRead > TimeSpan.TicksPerSecond || raw.GamePaused != 0 || raw.GameInReplay != 0 ||
                raw.AllDriversOffset != R3eCarsOffset || raw.DriverDataSize != R3eDriverSize) return true;
            int reportedMode = raw.StartMode;
            if (reportedMode >= 0 && reportedMode <= 2) mode = reportedMode;
            if (raw.VehicleInfo.SlotId < 0 || raw.NumCars < 1 || raw.DriverData == null || raw.NumCars > raw.DriverData.Length) return true;
            int matches = 0;
            for (int i = 0; i < raw.NumCars; i++)
                if (raw.DriverData[i].DriverInfo.SlotId == raw.VehicleInfo.SlotId)
                {
                    matches++;
                    int reportedPhase = raw.DriverData[i].StartPhase;
                    phase = reportedPhase >= 0 && reportedPhase <= 2 ? reportedPhase : -1;
                }
            if (matches != 1) phase = -1;
            return true;
        }

        internal static bool InFormation(GameStateData gs, DateTime now)
        {
            if (gs == null || gs.SessionData.SessionType != SessionType.Race) return false;
            int mode, phase;
            bool r3e = RaceRoomStart(gs, now, out mode, out phase);
            if (gs.SessionData.SessionPhase == SessionPhase.Formation) return !r3e || phase != 2;
            return gs.SessionData.SessionPhase == SessionPhase.Green && r3e &&
                (mode == 1 || mode == 2) && (phase == 0 || phase == 1);
        }
        // Own wording for confirmed phases; no coaching, forecasts or invented race facts.
        // Folgen auf „Rob, “ – deshalb klein, außer Substantiven (LMU 18.11.: „Rob, Ruhig durch die Formation“).
        private static string[] FormationPhrases => RadioLanguage.Pick("race_situation_watch.formation_phrases");
        // 0.47 (Rob 04.12., RaceRoom Silverstone): „Ben redet beim Rennstart zu viel.“ Bei Grün nur noch ein kurzer Startruf ohne
        // Namen und ohne Ratschlag; Begrüßung, Startplatz, Wetter, Distanz und Strategie kommen vorher.
        private static string[] StartPhrases => RadioLanguage.Pick("race_situation_watch.start_phrases");

        internal static bool AnswerMatchesStartPhase(GameStateData questionState, GameStateData current, DateTime now)
        {
            if (questionState?.SessionData.SessionType != SessionType.Race) return true;
            var phase = questionState.SessionData.SessionPhase;
            if (phase != SessionPhase.Gridwalk && phase != SessionPhase.Countdown && phase != SessionPhase.Formation &&
                !InFormation(questionState, questionState.Now)) return true;
            if (current?.SessionData.SessionType != SessionType.Race) return false;
            var currentPhase = current.SessionData.SessionPhase;
            return currentPhase == SessionPhase.Gridwalk || currentPhase == SessionPhase.Countdown ||
                currentPhase == SessionPhase.Formation || InFormation(current, now);
        }
        private static string RadioName(string name)
        {
            string clean = new string((name ?? "Rob").Where(c => char.IsLetter(c) || c == ' ' || c == '-').Take(30).ToArray()).Trim();
            return clean.Length == 0 ? "Rob" : clean;
        }
        public static IEnumerable<string> PreparedPhrases(string driverName)
        { return FormationPhrases.Select(p => RadioName(driverName) + ", " + p).Concat(StartPhrases); }
        public static bool IsPreparedPhrase(string text)
        { return text != null && (FormationPhrases.Any(p => text.EndsWith(", " + p, StringComparison.Ordinal)) || StartPhrases.Contains(text)); }
        /// <summary>Alle kurzen Startrufe der eingestellten Sprache.</summary>
        internal static IReadOnlyList<string> StartCalls => StartPhrases;
        public void Reset() { last.Clear(); session = int.MinValue; formationCount = 0; nextFormation = DateTime.MinValue; Interlocked.Exchange(ref crewChiefGreenTicks, 0); }

        /// <summary>
        /// 0.47 (Projektregel): Grün erkennt Crew Chief zuverlässig. Seine eigene Ansage „green green green“ wird gefiltert; hier merkt sich
        /// die Crew, dass Crew Chief Grün gemeldet hat, und spricht dazu ihren kurzen Startruf (auch beim manuellen Formationsstart,
        /// den der Phasenwechsel allein nicht zeigt). Ein Startruf je Start – nie Crew Chief und Crew zusammen.
        /// </summary>
        internal void NoteCrewChiefGreen(DateTime now) => Interlocked.Exchange(ref crewChiefGreenTicks, now.Ticks);
        private long crewChiefGreenTicks;
        /// <summary>So lange nach Crew Chiefs Grün darf der Startruf noch kommen.</summary>
        internal static readonly TimeSpan CrewChiefGreenWindow = TimeSpan.FromSeconds(3);
        /// <summary>Ein Startruf, der später käme, hilft nicht mehr: Rob sieht die Ampel selbst.</summary>
        internal static readonly TimeSpan StartCallLife = TimeSpan.FromSeconds(4);
        /// <summary>Höchstens so viele Formationsansagen je Start (Rob 04.12.: „Ben redet beim Start zu viel“).</summary>
        internal const int MaxFormationCalls = 1;
        private string FormationText(string name)
        {
            int index = random.Next(FormationPhrases.Length - (previousVariant >= 0 ? 1 : 0));
            if (previousVariant >= 0 && index >= previousVariant) index++;
            previousVariant = index;
            return RadioName(name) + ", " + FormationPhrases[index];
        }
        public List<ObservedRaceCall> Evaluate(GameStateData before, GameStateData gs, DateTime now, string driverName = "Rob")
        {
            var calls=new List<ObservedRaceCall>();
            if(gs==null || gs.SessionData.SessionType!=SessionType.Race) { Reset(); return calls; }
            if(session!=gs.SessionData.SessionId || gs.SessionData.IsNewSession && (before==null || !before.SessionData.IsNewSession))
            { Reset(); session=gs.SessionData.SessionId; }
            if(gs.PitData.InPitlane) return calls;
            if(InFormation(gs,now))
            {
                float speed=gs.PositionAndMotionData.CarSpeed;
                if(!float.IsNaN(speed) && !float.IsInfinity(speed) && speed>=0 && speed<80 && formationCount<MaxFormationCalls && now>=nextFormation)
                {
                    Add(calls,"formation",FormationText(driverName),gs,now,TeamMember.Ben,3,null);
                    formationCount++; nextFormation=now.AddSeconds(45+random.Next(-7,9));
                }
                if(gs.SessionData.SessionPhase==SessionPhase.Formation) return calls;
            }
            long ccTicks = Interlocked.Exchange(ref crewChiefGreenTicks, 0);
            bool crewChiefGreen = ccTicks > 0 && now.Ticks >= ccTicks && now.Ticks - ccTicks <= CrewChiefGreenWindow.Ticks &&
                gs.SessionData.SessionPhase==SessionPhase.Green && !gs.PitData.InPitlane;
            if(before==null || before.SessionData.SessionId!=gs.SessionData.SessionId || before.SessionData.SessionType!=SessionType.Race || gs.SessionData.SessionPhase!=SessionPhase.Green)
            {
                // RaceRoom gestaffelter Start: Crew Chiefs Grün gilt der ersten Gruppe; die eigene wartet noch.
                if (crewChiefGreen && !(RaceRoomStart(gs, now, out _, out int ownPhase) && ownPhase != 2)) StartCall(calls, gs, now, "crew_chief_green");
                return calls;
            }
            int mode, phase, previousMode, previousPhase;
            bool isR3e36 = RaceRoomStart(gs,now,out mode,out phase);
            bool hadR3e36 = RaceRoomStart(before,now,out previousMode,out previousPhase);
            bool globalStart = before.SessionData.SessionPhase==SessionPhase.Countdown || before.SessionData.SessionPhase==SessionPhase.Formation;
            bool ownGroupStart = isR3e36 && phase==2 && hadR3e36 && (previousPhase==0 || previousPhase==1);
            if ((!isR3e36 || phase==2) && (globalStart || ownGroupStart || crewChiefGreen))
            {
                var call=StartCall(calls,gs,now,globalStart || ownGroupStart ? null : "crew_chief_green");
                if(call!=null && isR3e36) {
                    call.Evidence="raceroom_3_6_own_start_group_green";
                    call.TimedValidity=(state,at)=>{
                        int liveMode, livePhase;
                        return RaceRoomStart(state,at,out liveMode,out livePhase) && livePhase==2;
                    };
                }
            }
            var e=gs.EngineData;var p=before.EngineData;
            if(e.EngineWaterTempWarning && !p.EngineWaterTempWarning)
                Add(calls,"engine-water",RadioVariants.Pick("engine-water",RadioLanguage.Get("race_situation_watch.water_temperature_too_high_keep_an"),
                    RadioLanguage.Get("race_situation_watch.water_is_getting_too_hot_get"),
                    RadioLanguage.Get("race_situation_watch.coolant_warning_find_some_clean_air"),
                    RadioLanguage.Get("race_situation_watch.water_temperature_warning_go_easy_on")),gs,now,TeamMember.Mik,7,s=>s.EngineData.EngineWaterTempWarning);
            if(e.EngineOilPressureWarning && !p.EngineOilPressureWarning)
                Add(calls,"engine-oil",RadioVariants.Pick("engine-oil",RadioLanguage.Get("race_situation_watch.oil_pressure_warning_look_after_the"),
                    RadioLanguage.Get("race_situation_watch.oil_pressure_dropping_lower_revs_shift"),
                    RadioLanguage.Get("race_situation_watch.oil_pressure_warning_take_load_off"),
                    RadioLanguage.Get("race_situation_watch.watch_the_oil_pressure_drive_gently")),gs,now,TeamMember.Mik,7,s=>s.EngineData.EngineOilPressureWarning);
            if(e.EngineFuelPressureWarning && !p.EngineFuelPressureWarning)
                Add(calls,"engine-fuel-pressure",RadioVariants.Pick("engine-fuel-pressure",RadioLanguage.Get("race_situation_watch.fuel_pressure_warning_check_the_gauge"),
                    RadioLanguage.Get("race_situation_watch.fuel_pressure_warning_tell_us_if"),
                    RadioLanguage.Get("race_situation_watch.careful_fuel_pressure_low_keep_an"),
                    RadioLanguage.Get("race_situation_watch.fuel_pressure_is_flagging_drive_smoothly")),gs,now,TeamMember.Mik,7,s=>s.EngineData.EngineFuelPressureWarning);
            if(!before.PitData.CarInFrontIsPitting && gs.PitData.CarInFrontIsPitting &&
                NativeFieldFact.Capture("car_in_front_is_pitting",null,gs)==null)
                Add(calls,"opponent-pit",RadioVariants.Pick("opponent-pit",RadioLanguage.Get("race_situation_watch.the_car_that_was_ahead_of"),
                    RadioLanguage.Get("race_situation_watch.the_car_ahead_is_turning_into"),
                    RadioLanguage.Get("race_situation_watch.the_car_ahead_is_pitting_clear"),
                    RadioLanguage.Get("race_situation_watch.the_car_ahead_is_boxing_push")),gs,now,TeamMember.Ben,3,null);
            return calls;
        }
        private ObservedRaceCall StartCall(List<ObservedRaceCall> calls, GameStateData gs, DateTime now, string evidence)
        {
            var call = Add(calls, "race-start", StartPhrases[random.Next(StartPhrases.Length)], gs, now, TeamMember.Ben, 6, null);
            if (call != null && evidence != null) call.Evidence = evidence;
            return call;
        }
        private ObservedRaceCall Add(List<ObservedRaceCall> calls,string topic,string text,GameStateData gs,DateTime now,TeamMember member,int priority,Func<GameStateData,bool> valid)
        {
            DateTime previous;if(last.TryGetValue(topic,out previous) && now-previous<TimeSpan.FromSeconds(20))return null;
            last[topic]=now;
            // LMU Sebring 23.11.: „Rob, grün“ verfiel nach 6 s, die Formationsmeldung nach 12 s, beide hinter Saras Startmeldungen.
            var call=new ObservedRaceCall { Topic=topic,Text=text,Evidence="mapped_state_transition",Member=member,Priority=priority,
                Position=-1,SessionId=gs.SessionData.SessionId,DetectedUtc=now,ExpiresUtc=topic=="race-start"?now+StartCallLife:now.AddSeconds(topic=="formation"?20:6),AdditionalValidity=valid };
            calls.Add(call);
            return call;
        }
    }
}
