using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    public enum NativeTimingRelation { ClassAhead, ClassBehind, BehindOnTrack }
    public enum NativeTimingTrend { Close, Increasing, Decreasing, Steady }

    /// <summary>Value snapshot of an existing Timings decision, before a DELAYED sound callback is queued.
    /// NativeSeconds explains that decision; it is never evidence of a fresh official timing measurement.</summary>
    public sealed class NativeTimingFact
    {
        public const string Source = "Timings.native_gap_decision";
        public readonly string Key, Name, CarNumber, PlayerClass, OpponentClass, Track, Identity;
        public readonly int Session, PlayerLap, OpponentLap, SignedLapDelta, PlayerPosition, OpponentPosition, CostId;
        public readonly SessionType Type;
        public readonly DateTime Utc, SourceUtc, SessionStart;
        public readonly NativeTimingRelation Relation;
        public readonly NativeTimingTrend Trend;
        public readonly float NativeSeconds;
        public readonly bool PlayerInPits, OpponentInPits, OpponentEnteringPits, PlayerOnOutLap, OpponentOnOutLap;
        public readonly bool CanUseName;
        public string Topic { get { return Relation == NativeTimingRelation.ClassAhead ? "native-gap-front" :
            Relation == NativeTimingRelation.ClassBehind ? "native-gap-behind" : "native-gap-track"; } }

        private NativeTimingFact(GameStateData gs, string key, OpponentData op, NativeTimingRelation relation,
            NativeTimingTrend trend, float seconds, int lapDelta)
        {
            Key = key; Name = op.DriverRawName; CarNumber = op.CarNumber; CostId = op.CostId;
            CanUseName = op.CanUseName;
            Identity = RaceReader.Identity(key, op);
            PlayerClass = ClassId(gs.carClass); OpponentClass = ClassId(op.CarClass);
            Track = gs.SessionData.TrackDefinition == null ? gs.trackName : gs.SessionData.TrackDefinition.name;
            Session = gs.SessionData.SessionId; Type = gs.SessionData.SessionType; SessionStart = gs.SessionData.SessionStartTime;
            Utc = gs.Now; SourceUtc = gs.SourceTelemetryUtc == DateTime.MinValue ? gs.Now : gs.SourceTelemetryUtc;
            PlayerLap = gs.SessionData.CompletedLaps; OpponentLap = op.CompletedLaps;
            PlayerPosition = gs.SessionData.ClassPosition; OpponentPosition = op.ClassPosition;
            Relation = relation; Trend = trend; NativeSeconds = seconds; SignedLapDelta = lapDelta;
            PlayerInPits = gs.PitData.InPitlane; OpponentInPits = op.InPits; OpponentEnteringPits = op.isEnteringPits();
            PlayerOnOutLap = gs.PitData.OnOutLap; OpponentOnOutLap = op.isOnOutLap();
        }
        internal static string ClassId(CarData.CarClass carClass)
        { return carClass == null ? null : carClass.getClassIdentifier(); }
        public static NativeTimingFact Capture(GameStateData gs, string opponentKey, NativeTimingRelation relation,
            NativeTimingTrend trend, float nativeSeconds, int signedLapDelta)
        {
            OpponentData op;
            if (gs == null || opponentKey == null || !Enum.IsDefined(typeof(NativeTimingRelation), relation) ||
                !Enum.IsDefined(typeof(NativeTimingTrend), trend) || !gs.OpponentData.TryGetValue(opponentKey, out op) ||
                op == null || string.IsNullOrWhiteSpace(op.DriverRawName) || !op.IsActive ||
                float.IsNaN(nativeSeconds) || float.IsInfinity(nativeSeconds) || nativeSeconds <= .05f || nativeSeconds > 3600)
                return null;
            var fact = new NativeTimingFact(gs, opponentKey, op, relation, trend, nativeSeconds, signedLapDelta);
            return NativeTimingEvents.StillCurrent(fact, gs, gs.Now) ? fact : null;
        }
    }

    /// <summary>A bounded semantic handoff, not another gap/trend detector. Capture can run on the native event
    /// thread; Observe/Take/Reset have one telemetry-thread owner. No delayed callbacks or sound paths are used.</summary>
    public sealed class NativeTimingEvents
    {
        public const int MaximumIncoming = 32, MaximumPending = 16, MaximumSeen = 128;
        public static readonly TimeSpan MaximumAge = TimeSpan.FromSeconds(1);
        // LMU Bahrain 22.11.: Der Abstand nach hinten verfiel zweimal vor dem Abspielen. Die Zahl wird beim Sprechen ohnehin neu
        // gemessen (±0,5 s), deshalb darf die Entscheidung länger auf eine Lücke im Funk warten.
        public static readonly TimeSpan DecisionLifetime = TimeSpan.FromSeconds(14);
        private readonly ConcurrentQueue<NativeTimingFact> incoming = new ConcurrentQueue<NativeTimingFact>();
        private sealed class Entry
        {
            public NativeTimingFact Fact;
            public bool Names;
            public ObservedRaceCall Call;
            public float Seconds = float.NaN;
        }
        private readonly List<Entry> pending = new List<Entry>();
        private readonly Dictionary<string, DateTime> seen = new Dictionary<string, DateTime>();
        /// <summary>Zuletzt gesprochener gemessener Abstand je Gegner und Richtung.</summary>
        private readonly Dictionary<string, float> spoken = new Dictionary<string, float>();
        private static string SpokenKey(NativeTimingFact fact) => fact.Key + "#" + fact.Relation;
        private DateTime lastRadio = DateTime.MinValue;
        private readonly RadioVariantCursor[,] variants = CreateVariants();

        private static RadioVariantCursor[,] CreateVariants()
        {
            var cursors = new RadioVariantCursor[3, 4];
            for (int relation = 0; relation < 3; relation++)
                for (int trend = 0; trend < 4; trend++) cursors[relation, trend] = new RadioVariantCursor();
            return cursors;
        }
        public int IncomingCount { get { return incoming.Count; } }
        public int PendingCount { get { return pending.Count; } }

        public void Capture(NativeTimingFact fact)
        {
            if (fact == null) return;
            incoming.Enqueue(fact);
            NativeTimingFact unused;
            while (incoming.Count > MaximumIncoming) incoming.TryDequeue(out unused);
        }
        public void Reset()
        {
            NativeTimingFact unused;
            while (incoming.TryDequeue(out unused)) { }
            pending.Clear(); seen.Clear(); spoken.Clear(); lastRadio = DateTime.MinValue;
        }
        private static string SafeName(string name)
        // 0.53.4 (iRacing Oulton Park 13.12.): „Du kommst näher an Nozomu Totsugawa2 ran“ – dieselbe Bereinigung wie überall im Funk.
        { return RadioPhraseCatalog.SafeRivalName(name) ?? ""; }
        private static bool Fresh(DateTime source, DateTime now)
        { return source != DateTime.MinValue && now >= source && now - source <= MaximumAge; }

        public static bool StillCurrent(NativeTimingFact fact, GameStateData gs)
        { return gs != null && StillCurrent(fact, gs, gs.Now); }
        public static bool StillCurrent(NativeTimingFact fact, GameStateData gs, DateTime now)
        {
            if (fact == null || gs == null || now < fact.Utc || now - fact.Utc > DecisionLifetime ||
                !Fresh(fact.SourceUtc, fact.Utc) || !Fresh(gs.Now, now) ||
                !Fresh(gs.SourceTelemetryUtc == DateTime.MinValue ? gs.Now : gs.SourceTelemetryUtc, now)) return false;
            var s = gs.SessionData;
            if (s.SessionId != fact.Session || s.SessionType != fact.Type || s.SessionStartTime != fact.SessionStart ||
                s.SessionType != SessionType.Race || s.SessionPhase != SessionPhase.Green || s.IsNewSession ||
                GameStateData.onManualFormationLap || gs.PitData.InPitlane || gs.PitData.OnInLap ||
                Events.PitStops.isPittingThisLap || gs.PitData.OnOutLap != fact.PlayerOnOutLap ||
                gs.FlagData.currentLapIsFCY || gs.FlagData.isLocalYellow || s.Flag == FlagEnum.BLUE ||
                s.CompletedLaps != fact.PlayerLap || s.ClassPosition != fact.PlayerPosition ||
                fact.PlayerInPits || fact.OpponentInPits || fact.OpponentEnteringPits ||
                string.IsNullOrWhiteSpace(fact.PlayerClass) || string.IsNullOrWhiteSpace(fact.OpponentClass) ||
                NativeTimingFact.ClassId(gs.carClass) != fact.PlayerClass ||
                (s.TrackDefinition == null ? gs.trackName : s.TrackDefinition.name) != fact.Track) return false;
            OpponentData op;
            if (!gs.OpponentData.TryGetValue(fact.Key, out op) || op == null || !op.IsActive ||
                RaceReader.Identity(fact.Key, op) != fact.Identity ||
                op.ClassPosition != fact.OpponentPosition || op.CompletedLaps != fact.OpponentLap ||
                op.InPits || op.isEnteringPits() || op.isOnOutLap() != fact.OpponentOnOutLap ||
                NativeTimingFact.ClassId(op.CarClass) != fact.OpponentClass ||
                !CarData.IsCarClassEqual(gs.carClass, op.CarClass, false)) return false;
            if (fact.Relation == NativeTimingRelation.ClassAhead)
                return s.ClassPosition > 1 && s.OpponentKeyInFront == fact.Key && op.ClassPosition == s.ClassPosition - 1 &&
                    fact.SignedLapDelta == 0 && s.LapsDeltaFront == 0 && NativeGapUnchanged(fact, s.TimeDeltaFront);
            if (fact.Relation == NativeTimingRelation.ClassBehind)
                return s.OpponentKeyBehind == fact.Key && op.ClassPosition == s.ClassPosition + 1 &&
                    fact.SignedLapDelta == 0 && s.LapsDeltaBehind == 0 && NativeGapUnchanged(fact, s.TimeDeltaBehind);
            // This is a separate relation, never silently relabelled as the class rival behind.
            return s.TrackDefinition != null && fact.Key != s.OpponentKeyBehind &&
                fact.Key == gs.getOpponentKeyBehindOnTrack(false, gs.carClass);
        }
        private static bool NativeGapUnchanged(NativeTimingFact fact, float current)
        {
            // Revalidate the original decision, without constructing a second trend window.
            return !float.IsNaN(current) && !float.IsInfinity(current) && current > .05f &&
                Math.Abs(current - fact.NativeSeconds) <= .5f;
        }

        public void Observe(GameStateData gs, DateTime now, AiRaceMemory memory, bool names)
        {
            foreach (string id in seen.Where(p => now < p.Value || now - p.Value > TimeSpan.FromSeconds(30)).Select(p => p.Key).ToArray()) seen.Remove(id);
            NativeTimingFact fact;
            while (incoming.TryDequeue(out fact))
            {
                if (!StillCurrent(fact, gs, now)) continue;
                string id = fact.Topic + "|" + fact.Key + "|" + fact.Name + "|" + fact.Trend + "|" + fact.PlayerLap + "|" + fact.OpponentLap;
                if (seen.ContainsKey(id)) continue;
                if (seen.Count >= MaximumSeen) seen.Remove(seen.OrderBy(p => p.Value).First().Key);
                seen[id] = now;
                string observation = Text(fact, names, 0, new RaceGapMeasurement());
                if (memory != null && observation != null)
                    memory.AddObservation(observation, now, fact.Topic, fact.Key, NativeTimingFact.Source);
                // GetRelativeDelta has no exported passage timestamps/quality. Store its native observation,
                // but do not turn that track estimate into an official gap or a second traffic warning.
                if (fact.Relation == NativeTimingRelation.BehindOnTrack)
                {
                    LiveDiagnostics.Decision(fact.Topic, "stored", "native_track_gap_without_passage_provenance", fact.Key);
                    continue;
                }
                if (pending.Count >= MaximumPending) pending.RemoveAt(0);
                pending.RemoveAll(e => e.Fact.Topic == fact.Topic && e.Call == null);
                pending.Add(new Entry { Fact = fact, Names = names });
                LiveDiagnostics.Decision(fact.Topic, "detected", "native_semantic_handoff", fact.Key);
            }
        }

        /// <summary>
        /// Bens Bewertung zu einer wachsenden Lücke (Rob 23.11.: Crew Chief erkennt, die Crew bewertet). Liefert einen kurzen Satz,
        /// der an die Abstandsmeldung angehängt wird, oder null.
        /// </summary>
        internal Func<GameStateData, NativeTimingFact, bool, RaceStorylineWatch.StoryComment> Commentary;

        public ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool enabled, bool minimal)
        { return Take(new RaceDataContext { GameState = gs, NowUtc = now, LastTelemetryUtc = gs == null ? DateTime.MinValue :
            gs.SourceTelemetryUtc == DateTime.MinValue ? gs.Now : gs.SourceTelemetryUtc }, busy, enabled, minimal); }
        public ObservedRaceCall Take(RaceDataContext context, bool busy, bool enabled, bool minimal)
        {
            if (context == null) return null;
            GameStateData gs = context.GameState; DateTime now = context.NowUtc;
            foreach (Entry entry in pending.ToArray())
            {
                if (entry.Call != null && entry.Call.DeliveryStartedUtc != DateTime.MinValue)
                {
                    lastRadio = entry.Call.DeliveryStartedUtc;
                    if (!float.IsNaN(entry.Seconds)) spoken[SpokenKey(entry.Fact)] = entry.Seconds;
                    pending.Remove(entry);
                }
                else if (!StillCurrent(entry.Fact, gs, now) || entry.Call != null && !entry.Call.IsValid(gs, now)) pending.Remove(entry);
            }
            if (!enabled || minimal) { pending.Clear(); return null; }
            if (!Fresh(context.LastTelemetryUtc, now) || busy || AiRadioSchedule.BusyForRoutine(gs) ||
                now < lastRadio || now - lastRadio < TimeSpan.FromSeconds(8)) return null;
            if (pending.Any(e => e.Call != null && !e.Call.CanReserve(now))) return null;
            foreach (Entry entry in pending.ToArray())
            {
                if (entry.Call == null)
                {
                    NativeTimingFact fact = entry.Fact;
                    if (context.Tracks != null && (!gs.OpponentData.TryGetValue(fact.Key, out var opponent) ||
                        !context.Tracks.OpponentFresh(context, opponent))) { pending.Remove(entry); continue; }
                    RaceGapMeasurement measurement = ReadMeasurement(context, fact);
                    if (fact.Trend == NativeTimingTrend.Steady && !measurement.HasValue) { pending.Remove(entry); continue; }
                    // Bathurst 17.11.: „93,9 Sekunden zu cart3r“, „DaOlum ist dein nächstes Ziel, 51,1 Sekunden“ – weit weg ist
                    // kein Zweikampf und kein Ziel. Über 20 s schweigt die Abstandsmeldung.
                    if (measurement.HasValue && measurement.Seconds > AiRadioSchedule.MaxRelevantGap) { pending.Remove(entry); continue; }
                    var cursor = variants[(int)fact.Relation, (int)fact.Trend];
                    string group = null;
                    int index = -1;
                    float before = spoken.TryGetValue(SpokenKey(fact), out float last) ? last : float.NaN;
                    string text = Text(fact, entry.Names, cursor.Heard, measurement, RaceRadioLanguage.SeparateClass(gs.SessionData), name => {
                        group = name;
                        return index = cursor.Select(name, RadioPhraseCatalog.Current.Count(name));
                    }, before);
                    if (measurement.HasValue) entry.Seconds = measurement.Seconds;
                    if (text == null) { pending.Remove(entry); continue; }
                    RaceStorylineWatch.StoryComment comment = null;
                    if (fact.Trend == NativeTimingTrend.Increasing && Commentary != null) comment = Commentary(gs, fact, entry.Names);
                    if (comment != null && !string.IsNullOrWhiteSpace(comment.Text)) text = text.TrimEnd() + " " + comment.Text;
                    else comment = null;
                    TrackAwareness tracks = context.Tracks;
                    entry.Call = new ObservedRaceCall {
                        Topic = fact.Topic, Text = text, Evidence = NativeTimingFact.Source + ";opponent=" + fact.Key + ";relation=" + fact.Relation + ";trend=" + fact.Trend,
                        SessionId = fact.Session, SessionType = fact.Type, CompletedLaps = fact.PlayerLap,
                        Position = fact.PlayerPosition, Member = TeamMember.Ben, Priority = 3, VariantCursor = cursor,
                        FieldNamesAllowed = entry.Names && fact.CanUseName && SafeName(fact.Name).Length > 0,
                        DetectedUtc = fact.Utc, ExpiresUtc = fact.Utc.Add(DecisionLifetime),
                        ObservationKey = fact.Trend == NativeTimingTrend.Decreasing && fact.Relation != NativeTimingRelation.BehindOnTrack ?
                            GapTrendWatch.ClosingKey(fact.Session, fact.Relation == NativeTimingRelation.ClassAhead, fact.Name + "#" + fact.CarNumber) : null,
                        ObservationSource = "crewchief",
                        TimedValidity = (live, when) => StillCurrent(fact, live, when) && !AiRadioSchedule.BusyForRoutine(live) &&
                            MeasurementStillCurrent(fact, measurement, live, when, tracks)
                    };
                    if (group != null) entry.Call.BindVariant(cursor,group,index);
                    if (comment != null) entry.Call.PlaybackCompleted = comment.PlaybackCompleted;
                }
                if (entry.Call.IsValid(gs, now) && entry.Call.TryReserve(now)) return entry.Call;
            }
            return null;
        }
        private static RaceGapMeasurement ReadMeasurement(RaceDataContext context, NativeTimingFact fact)
        {
            OpponentData op;
            if (!StillCurrent(fact, context.GameState, context.NowUtc) || fact.Relation == NativeTimingRelation.BehindOnTrack ||
                !context.GameState.OpponentData.TryGetValue(fact.Key, out op)) return new RaceGapMeasurement();
            var value = RaceDataTools.ReadGap(context, op, fact.Relation == NativeTimingRelation.ClassAhead);
            bool official = value.Kind == RaceGapKind.SimulatorTiming;
            bool samePoint = value.Kind == RaceGapKind.InterpolatedTiming && context.Tracks != null && Fresh(value.MeasuredUtc, context.NowUtc);
            return (official || samePoint) && value.Seconds > .05f && value.Seconds <= 300 ? value : new RaceGapMeasurement();
        }
        private static bool MeasurementStillCurrent(NativeTimingFact fact, RaceGapMeasurement original, GameStateData gs, DateTime now, TrackAwareness tracks)
        {
            if (tracks != null && (!gs.OpponentData.TryGetValue(fact.Key, out var opponent) ||
                !tracks.OpponentFresh(new RaceDataContext { GameState=gs, NowUtc=now,
                    LastTelemetryUtc=gs.SourceTelemetryUtc == DateTime.MinValue ? gs.Now : gs.SourceTelemetryUtc }, opponent))) return false;
            if (!original.HasValue) return true; // Qualitative native trend does not claim a number.
            var live = ReadMeasurement(new RaceDataContext { GameState = gs, NowUtc = now, LastTelemetryUtc = gs.Now, Tracks = tracks }, fact);
            return live.HasValue && live.Kind == original.Kind && Math.Abs(live.Seconds - original.Seconds) <= .5f;
        }
        /// <summary>
        /// AMS2 Buenos Aires 04.12.: „3,1 Sekunden“, später „2,1 Sekunden, bleibt ähnlich“. Hat sich der eigene Messwert seit der letzten
        /// Ansage zum selben Gegner um mehr als 0,5 s bewegt, widerspricht „gleichbleibend“ dem Gehörten; dann nur die Zahl.
        /// </summary>
        internal static bool SteadyContradicted(NativeTimingTrend trend, RaceGapMeasurement measurement, float lastSpoken) =>
            trend == NativeTimingTrend.Steady && measurement != null && measurement.HasValue && !float.IsNaN(lastSpoken) && Math.Abs(measurement.Seconds - lastSpoken) > .5f;
        private static string Text(NativeTimingFact fact, bool names, int variant, RaceGapMeasurement measurement,
            bool separateClass = false, Func<string,int> selectVariant = null, float lastSpoken = float.NaN)
        {
            string name = names && fact.CanUseName ? SafeName(fact.Name) : "";
            bool ahead = fact.Relation == NativeTimingRelation.ClassAhead;
            string text;
            if (fact.Relation == NativeTimingRelation.BehindOnTrack)
                return "Nativ erkannter Abstand zum Wagen hinter uns auf der Strecke " +
                    (fact.Trend == NativeTimingTrend.Decreasing ? "wird kleiner" : fact.Trend == NativeTimingTrend.Increasing ? "wächst" :
                    fact.Trend == NativeTimingTrend.Close ? "bleibt klein" : "bleibt ähnlich") + ". Kein bestätigter Klassenabstand.";
            string interval = measurement.HasValue ? (measurement.IsEstimated ? RadioLanguage.T("ungefähr ", "about ", "unos ") : "") +
                RadioLanguage.Num(measurement.Seconds, "0.0") + RadioLanguage.T(" Sekunden", " seconds", " segundos") : null;
            bool gapDiffers = measurement.HasValue && fact.NativeSeconds > .05f &&
                Math.Abs(measurement.Seconds - fact.NativeSeconds) > Math.Max(.25f, measurement.Seconds * .20f) ||
                SteadyContradicted(fact.Trend, measurement, lastSpoken);
            string measuredGroup = ahead ? "gap-front-measured" : "gap-rear-measured";
            // The native trend may describe a different timing source. Never combine it with
            // a conflicting passage interval or call a distant class car "dicht dran".
            if (gapDiffers || fact.Trend == NativeTimingTrend.Close && measurement.HasValue && measurement.Seconds > 2)
                return interval == null ? null : RaceRadioLanguage.MeasuredGap(ahead, name, interval, separateClass,
                    name.Length > 0 && selectVariant != null ? selectVariant(measuredGroup) : variant);
            if (separateClass && interval != null)
            {
                string measured = RaceRadioLanguage.MeasuredGap(ahead, name, interval, true,
                    name.Length > 0 && selectVariant != null ? selectVariant(measuredGroup) : variant);
                return fact.Trend == NativeTimingTrend.Decreasing ? measured + (ahead ? RadioVariants.Pick("class-gap-front-closing", RadioLanguage.T(" Du holst auf.", " You're closing in.", " Estás recortando."), RadioLanguage.T(" Du kommst näher.", " You're getting closer.", " Te estás acercando."), RadioLanguage.T(" Es wird weniger.", " It's coming down.", " Va bajando."), RadioLanguage.T(" Du knabberst am Abstand.", " You're chipping away at it.", " Le vas comiendo distancia."), RadioLanguage.T(" Du rückst ran.", " You're reeling them in.", " Le estás dando caza."), RadioLanguage.T(" Die Lücke nach vorn geht zu.", " The gap ahead is closing.", " El hueco por delante se cierra.")) :
                        RadioVariants.Pick("class-gap-rear-closing", RadioLanguage.T(" Der Abstand schrumpft.", " The gap is shrinking.", " La distancia se reduce."), RadioLanguage.T(" Er kommt näher.", " They're getting closer.", " Se está acercando."), RadioLanguage.T(" Hinten wird es enger.", " It's getting tighter behind.", " Detrás se está cerrando."), RadioLanguage.T(" Das Polster wird kleiner.", " The cushion is getting smaller.", " El colchón se reduce."), RadioLanguage.T(" Hinten macht einer Druck.", " Someone is pushing behind.", " Detrás alguien aprieta."), RadioLanguage.T(" Er holt auf, bleib sauber.", " They're catching, stay clean.", " Te está alcanzando, sigue limpio."))) :
                    fact.Trend == NativeTimingTrend.Increasing ? measured + (ahead ? RadioVariants.Pick("class-gap-front-growing", RadioLanguage.T(" Die Lücke wächst.", " The gap is growing.", " El hueco crece."), RadioLanguage.T(" Er zieht weg.", " They're pulling away.", " Se está escapando."), RadioLanguage.T(" Vorne wird es mehr.", " It's opening up ahead.", " Delante se abre el hueco."), RadioLanguage.T(" Der Abstand nach vorn wird größer.", " The gap ahead is getting bigger.", " La distancia por delante aumenta."), RadioLanguage.T(" Er fährt dir gerade davon.", " They're getting away from you.", " Se te está yendo."), RadioLanguage.T(" Vorne geht es auseinander.", " It's stretching out ahead.", " Delante se está estirando.")) :
                        RadioVariants.Pick("class-gap-rear-growing", RadioLanguage.T(" Du setzt dich ab.", " You're pulling away.", " Te estás escapando."), RadioLanguage.T(" Das Polster wächst.", " The cushion is growing.", " El colchón crece."), RadioLanguage.T(" Du fährst ihm davon.", " You're driving away from them.", " Te vas alejando."), RadioLanguage.T(" Hinten wird es mehr Luft.", " More room behind now.", " Más aire por detrás."), RadioLanguage.T(" Du baust dein Polster aus.", " You're building your cushion.", " Estás ampliando tu colchón."), RadioLanguage.T(" Hinten fällt er zurück.", " They're dropping back behind.", " Detrás se va quedando."))) : measured;
            }
            if (separateClass) return null;
            string group = (ahead ? "gap-front-" : "gap-rear-") + fact.Trend.ToString().ToLowerInvariant();
            string subject = name.Length > 0 ? name : ahead ? RadioLanguage.T("Der Vordermann", "The car ahead", "Tu rival de delante") :
                RadioLanguage.T("Der Hintermann", "The car behind", "Tu rival de detrás");
            string dative = name.Length > 0 ? name : ahead ? RadioLanguage.T("dem Vordermann", "the car ahead", "tu rival de delante") :
                RadioLanguage.T("dem Hintermann", "the car behind", "tu rival de detrás");
            string target = name.Length > 0 ? name : ahead ? RadioLanguage.T("den Vordermann", "the car ahead", "tu rival de delante") :
                RadioLanguage.T("den Hintermann", "the car behind", "tu rival de detrás");
            text = RadioPhraseCatalog.Current.Format(group, selectVariant == null ? variant : selectVariant(group), subject, dative, target);
            if (text.Length > 0) text = char.ToUpper(text[0], RadioLanguage.Culture) + text.Substring(1);
            if (interval != null)
                text = (ahead ? RadioLanguage.T("Nach vorn ", "Gap ahead ", "Por delante ") : RadioLanguage.T("Nach hinten ", "Gap behind ", "Por detrás ")) + interval + ". " + text;
            return text;
        }
    }
}
