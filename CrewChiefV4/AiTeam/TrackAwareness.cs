using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using CrewChiefV4.GameState;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Copied values only: publishing a snapshot never shares mutable GameState/coordinate arrays.</summary>
    public sealed class TrackCarPosition
    {
        public readonly int Id, OverallPosition, ClassPosition;
        public readonly string Key, Name;
        /// <summary>Safety Car / Pace Car der Sim (Bathurst 17.11.: „Überrundeter … das ist Safety Car KI“) – kein Gegner.</summary>
        internal bool IsSafetyCar => IsSafetyCarName(NativeName);
        internal static bool IsSafetyCarName(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            return n.Contains("safety car") || n.Contains("safetycar") || n.Contains("pace car") || n.Contains("medical car");
        }
        internal readonly string NativeName, NativeNumber;
        /// <summary>Sprechbarer Klassenname des Autos (LMP2, GT3, Hypercar …) oder null.</summary>
        internal readonly string ClassLabel;
        internal readonly string NativeIdentity;
        internal readonly int NativeCarId;
        public readonly bool InPits, SameClass, ClassComparisonKnown, SpatiallyConsistent, OnInLap, OnOutLap, LapContextKnown;
        public readonly double? X, Z, LapDistanceM, RouteGapM, WorldDistanceM, SpeedMps, ClosingMps;
        public readonly int? LapOffset;
        public readonly double? TrackIntervalSeconds;
        internal readonly DateTime OpponentSampleUtc;
        internal TrackCarPosition(int id, string key, OpponentData car, GameStateData own, double? x, double? z,
            double? distance, double? gap, double? worldDistance, double? closing, int? lapOffset, bool consistent,
            DateTime opponentSampleUtc = default(DateTime), double? trackIntervalSeconds = null)
        {
            Id=id; Key=key; NativeName=car.DriverRawName; NativeNumber=car.CarNumber; NativeCarId=car.CostId; Name=car.CanUseName ? RadioPhraseCatalog.SafeRivalName(car.DriverRawName) : null;
            NativeIdentity=RaceReader.Identity("",car);
            OverallPosition=car.OverallPosition; ClassPosition=car.ClassPosition; InPits=car.InPits;
            LapContextKnown=car.getCurrentLapData()!=null; OnInLap=car.isEnteringPits(); OnOutLap=car.isOnOutLap();
            ClassComparisonKnown=own.carClass!=null && own.carClass.carClassEnum!=CarData.CarClassEnum.UNKNOWN_RACE &&
                own.carClass.carClassEnum!=CarData.CarClassEnum.USER_CREATED && car.CarClass.carClassEnum!=CarData.CarClassEnum.UNKNOWN_RACE &&
                car.CarClass.carClassEnum!=CarData.CarClassEnum.USER_CREATED;
            SameClass=ClassComparisonKnown && CarData.IsCarClassEqual(own.carClass,car.CarClass,false);
            ClassLabel=MulticlassTraffic.Label(car.CarClass);
            X=x; Z=z; LapDistanceM=distance; RouteGapM=gap; WorldDistanceM=worldDistance;
            SpeedMps=TrackAwareness.InRange(car.Speed,0,180); ClosingMps=closing; LapOffset=lapOffset;
            SpatiallyConsistent=consistent;
            OpponentSampleUtc = opponentSampleUtc;
            TrackIntervalSeconds = trackIntervalSeconds;
        }
    }

    public sealed class TrackPositionSnapshot
    {
        public readonly DateTime Utc, SourceUtc;
        public readonly int SessionId, MappedCars;
        public readonly SessionType SessionType;
        public readonly string Track, CurrentSection, NextSection;
        public readonly double? LengthM, PlayerX, PlayerZ, PlayerDistanceM, PlayerSpeedMps, ToNextSectionM;
        public readonly bool PlayerInPits, IsNewSession;
        public readonly ReadOnlyCollection<TrackCarPosition> Cars;
        internal TrackPositionSnapshot(GameStateData state, DateTime utc, List<TrackCarPosition> cars)
        {
            Utc=utc; SourceUtc=state.SourceTelemetryUtc==DateTime.MinValue?state.Now:state.SourceTelemetryUtc;
            SessionId=state.SessionData.SessionId; SessionType=state.SessionData.SessionType;
            IsNewSession=state.SessionData.IsNewSession;
            var track=state.SessionData.TrackDefinition;
            Track=track==null ? state.trackName : track.name;
            LengthM=track==null ? null : TrackAwareness.InRange(track.trackLength,100,100000);
            PlayerDistanceM=TrackAwareness.ValidDistance(state.PositionAndMotionData.DistanceRoundTrack,LengthM);
            PlayerSpeedMps=TrackAwareness.InRange(state.PositionAndMotionData.CarSpeed,0,180);
            PlayerInPits=state.PitData.InPitlane;
            double? x,z; TrackAwareness.Horizontal(state.PositionAndMotionData.WorldPosition,out x,out z); PlayerX=x; PlayerZ=z;
            Cars=cars.AsReadOnly(); MappedCars=state.OpponentData.Count;
            double best=double.MaxValue;
            if(LengthM.HasValue && PlayerDistanceM.HasValue && track.trackLandmarks!=null)
                foreach(var section in track.trackLandmarks.Take(512))
                {
                    if(section.isStraight || section.landmarkNames==null || section.landmarkNames.Count==0 ||
                        string.IsNullOrWhiteSpace(section.landmarkNames[0])) continue;
                    var start=TrackAwareness.ValidDistance(section.distanceRoundLapStart,LengthM);
                    var end=TrackAwareness.ValidDistance(section.distanceRoundLapEnd,LengthM);
                    if(!start.HasValue || !end.HasValue || start==end) continue;
                    string name=CornerCoach.FriendlyName(section.landmarkNames[0],0);
                    bool inside=start<end ? PlayerDistanceM>=start && PlayerDistanceM<end : PlayerDistanceM>=start || PlayerDistanceM<end;
                    if(inside) CurrentSection=name;
                    double ahead=(start.Value-PlayerDistanceM.Value+LengthM.Value)%LengthM.Value;
                    if(ahead<best) {best=ahead;NextSection=name;ToNextSectionM=ahead;}
                }
        }
        public bool IsCurrent(RaceDataContext context)
        {
            if(context==null || context.GameState==null || context.NowUtc<Utc || (context.NowUtc-Utc).TotalSeconds>1 ||
                SourceUtc==DateTime.MinValue || context.NowUtc<SourceUtc || context.NowUtc-SourceUtc>TimeSpan.FromSeconds(1) ||
                context.TelemetryAgeSeconds<0 || context.TelemetryAgeSeconds>1) return false;
            var s=context.GameState.SessionData;
            string track=s.TrackDefinition==null ? context.GameState.trackName : s.TrackDefinition.name;
            double? length=s.TrackDefinition==null ? null : TrackAwareness.InRange(s.TrackDefinition.trackLength,100,100000);
            return s.SessionId==SessionId && s.SessionType==SessionType && track==Track && length==LengthM;
        }
    }

    /// <summary>20 Hz maximum, bounded history, no I/O/JSON/network on the observation path.
    /// Route distance and horizontal world distance are distinct measurements, never timing gaps.</summary>
    public sealed class TrackAwareness
    {
        public const int MaxCars=256, MaxSamples=42;

        internal static string ConfirmedSection(TrackDefinition track, double? routePosition)
        {
            double? length = track == null ? null : InRange(track.trackLength, 100, 100000);
            if (!length.HasValue || !routePosition.HasValue || !ValidDistance(routePosition.Value, length).HasValue ||
                track.trackLandmarks == null) return null;
            string found = null;
            foreach (var section in track.trackLandmarks)
            {
                string raw = section?.landmarkNames?.FirstOrDefault();
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var start = ValidDistance(section.distanceRoundLapStart, length);
                var end = ValidDistance(section.distanceRoundLapEnd, length);
                if (!start.HasValue || !end.HasValue || start == end) continue;
                bool inside = start < end ? routePosition >= start && routePosition < end :
                    routePosition >= start || routePosition < end;
                if (!inside) continue;
                if (found != null && found != raw) return null;
                found = raw;
            }
            return found == null ? null : CornerCoach.FriendlyName(found, 0);
        }
        private struct Sample { public DateTime Utc; public double Gap; }
        private static readonly TimeSpan PositionSamplePeriod = TimeSpan.FromMilliseconds(50);
        private static readonly TimeSpan FastPositionSamplePeriod = TimeSpan.FromMilliseconds(15);
        // Track the leading car's actual passage through the following car's current position.
        // This measures a spatially relative interval, independently of classification and lap times.
        private sealed class PassageHistory
        {
            private readonly double[] distance = new double[64];
            private readonly DateTime[] stamp = new DateTime[64];
            private int next, count;

            public void Clear() { next = count = 0; }

            public void Observe(double? position, DateTime utc, double? length, bool usable)
            {
                if (!usable || !position.HasValue || !length.HasValue) { Clear(); return; }
                int last = (next + stamp.Length - 1) % stamp.Length;
                if (count > 0)
                {
                    double dt = (utc - stamp[last]).TotalSeconds;
                    if (dt >= 0 && dt < .15) return;
                    double movement = Wrap(position.Value - distance[last], length.Value);
                    if (dt < 0 || dt > .75 || movement < .2 || movement > dt * 180 + 3) Clear();
                }
                stamp[next] = utc;
                distance[next] = position.Value;
                next = (next + 1) % stamp.Length;
                count = Math.Min(count + 1, stamp.Length);
            }

            public double? Interval(double target, double gap, double length, DateTime utc)
            {
                if (count < 3 || gap < 3 || gap > 600) return null;
                int newer = (next + stamp.Length - 1) % stamp.Length;
                if (utc < stamp[newer] || utc - stamp[newer] > TimeSpan.FromSeconds(.35)) return null;
                double newerOffset = Wrap(distance[newer] - target, length);
                if (newerOffset < 0) return null;
                for (int i = 1; i < count; i++)
                {
                    int older = (newer + stamp.Length - 1) % stamp.Length;
                    double olderOffset = Wrap(distance[older] - target, length);
                    if (utc - stamp[older] > TimeSpan.FromSeconds(10) || olderOffset > newerOffset) break;
                    if (olderOffset <= 0 && newerOffset > olderOffset)
                    {
                        double fraction = -olderOffset / (newerOffset - olderOffset);
                        double seconds = (utc - stamp[older]).TotalSeconds -
                            fraction * (stamp[newer] - stamp[older]).TotalSeconds;
                        return InRange(seconds, .05, 10);
                    }
                    newer = older;
                    newerOffset = olderOffset;
                }
                return null;
            }
        }

        private sealed class History
        {
            public int Id; public string Identity; public double? LastDistance;
            public double? X, Z, RouteDistance;
            public int Lap, Sector;
            public DateTime OpponentSampleUtc;
            public Sample LastSample;
            public double? ClosingSpeed;
            public readonly Queue<Sample> Samples=new Queue<Sample>();
            public readonly PassageHistory Passages=new PassageHistory();
        }
        private readonly Dictionary<string,History> history=new Dictionary<string,History>();
        private readonly PassageHistory playerPassages = new PassageHistory();
        private TrackPositionSnapshot latest;
        private int nextId;
        public TrackPositionSnapshot Snapshot { get { return Volatile.Read(ref latest); } }
        public RaceGapTracker Gaps { get; private set; } = new RaceGapTracker();
        public void Reset() { history.Clear(); playerPassages.Clear(); Gaps.Reset(); nextId=0; Volatile.Write(ref latest,null); }

        internal bool OpponentFresh(RaceDataContext context, OpponentData opponent)
        {
            var snapshot = Snapshot;
            if (snapshot == null || !snapshot.IsCurrent(context) || opponent == null || !opponent.IsActive) return false;
            var identity = RaceReader.Identity("", opponent);
            var data = snapshot.Cars.FirstOrDefault(car => car.NativeIdentity == identity &&
                context.GameState.OpponentData.TryGetValue(car.Key, out var mapped) && ReferenceEquals(mapped, opponent));
            return data != null && data.OpponentSampleUtc != default(DateTime) &&
                context.NowUtc >= data.OpponentSampleUtc && context.NowUtc - data.OpponentSampleUtc <= TimeSpan.FromSeconds(1);
        }

        public bool Observe(GameStateData state, DateTime now, bool fast = false)
        {
            if(state==null) {Reset();return false;}
            // Re-reading the same source frame must not manufacture new motion evidence.
            if(state.SourceTelemetryUtc!=DateTime.MinValue &&
                (now<state.SourceTelemetryUtc || now-state.SourceTelemetryUtc>TimeSpan.FromSeconds(1)))
            { Reset(); return false; }
            var prior=Snapshot; var session=state.SessionData;
            string track=session.TrackDefinition==null ? state.trackName : session.TrackDefinition.name;
            var currentLength=session.TrackDefinition==null ? null : InRange(session.TrackDefinition.trackLength,100,100000);
            if(prior!=null && (prior.SessionId!=session.SessionId || prior.SessionType!=session.SessionType || prior.Track!=track ||
                prior.LengthM!=currentLength || (session.IsNewSession && !prior.IsNewSession) || now<prior.Utc)) Reset();
            prior=Snapshot;
            if(prior!=null && state.SourceTelemetryUtc!=DateTime.MinValue && state.SourceTelemetryUtc<=prior.SourceUtc)return false;
            var period = fast && state.SourceTelemetryUtc != DateTime.MinValue ? FastPositionSamplePeriod : PositionSamplePeriod;
            if (prior != null && now - prior.Utc < period) return false;
            if(prior!=null && now-prior.Utc>TimeSpan.FromSeconds(1)) { history.Clear(); playerPassages.Clear(); }
            Gaps.Observe(state,now);
            var length=session.TrackDefinition==null ? null : InRange(session.TrackDefinition.trackLength,100,100000);
            var ownDistance=ValidDistance(state.PositionAndMotionData.DistanceRoundTrack,length);
            double? ownX,ownZ;Horizontal(state.PositionAndMotionData.WorldPosition,out ownX,out ownZ);
            bool ownJump=prior!=null && prior.PlayerDistanceM.HasValue && ownDistance.HasValue && length.HasValue &&
                Math.Abs(Wrap(ownDistance.Value-prior.PlayerDistanceM.Value,length.Value))>180*(now-prior.Utc).TotalSeconds+15;
            if(ownJump) { history.Clear(); playerPassages.Clear(); }
            bool spatialIntervals = session.SessionType == SessionType.Practice || session.SessionType == SessionType.LonePractice ||
                session.SessionType == SessionType.Qualify || session.SessionType == SessionType.PrivateQualify || session.SessionType == SessionType.HotLap;
            DateTime sampledUtc = state.SourceTelemetryUtc == DateTime.MinValue ? now : state.SourceTelemetryUtc;
            playerPassages.Observe(ownDistance, sampledUtc, length, spatialIntervals && !state.PitData.InPitlane &&
                !state.PitData.IsInGarage && state.PositionAndMotionData.CarSpeed > 5);
            var cars=new List<TrackCarPosition>();var retained=new HashSet<string>();
            var active=state.OpponentData.Where(p=>p.Value!=null && p.Value.IsActive).Take(MaxCars).ToList();
            var parkedOffTrack=ParkedOffTrack(active);
            foreach(var pair in active)
            {
                var car=pair.Value; if(car==null || !car.IsActive)continue;
                // 0.49: Wagen ohne Platz auf der Strecke (Garage, abgeschleppt, getrennt) haben keine Position und sind nie eine Gefahr.
                if(parkedOffTrack.Contains(pair.Key))continue;
                retained.Add(pair.Key);
                var distance=ValidDistance(car.DistanceRoundTrack,length);
                double? gap=distance.HasValue && ownDistance.HasValue ? (double?)Wrap(distance.Value-ownDistance.Value,length.Value) : null;
                double? x,z;Horizontal(car.WorldPosition,out x,out z);
                double? worldDistance=x.HasValue && ownX.HasValue && !(x==0 && z==0 && ownX==0 && ownZ==0)
                    ? (double?)Math.Sqrt(Math.Pow(x.Value-ownX.Value,2)+Math.Pow(z.Value-ownZ.Value,2)) : null;
                bool consistent=gap.HasValue && (!worldDistance.HasValue || worldDistance<=Math.Abs(gap.Value)+20);
                string identity=RaceReader.Identity("",car);
                History h;
                if(!history.TryGetValue(pair.Key,out h) || h.Identity!=identity)
                    history[pair.Key]=h=new History{Id=++nextId,Identity=identity};
                // Native per-car packet time takes precedence, including for stationary cars.
                bool hasNativePositionClock = car.NativePositionUtc != DateTime.MinValue;
                bool freshPosition = !hasNativePositionClock || now >= car.NativePositionUtc &&
                    now - car.NativePositionUtc <= TimeSpan.FromSeconds(1);
                if ((distance.HasValue || x.HasValue) && (hasNativePositionClock ||
                    h.OpponentSampleUtc == DateTime.MinValue || Changed(h.RouteDistance, distance) ||
                    Changed(h.X, x) || Changed(h.Z, z) || h.Lap != car.CompletedLaps || h.Sector != car.CurrentSectorNumber))
                {
                    h.OpponentSampleUtc = hasNativePositionClock ? car.NativePositionUtc : sampledUtc;
                    h.RouteDistance = distance; h.X = x; h.Z = z;
                    h.Lap = car.CompletedLaps; h.Sector = car.CurrentSectorNumber;
                }
                consistent &= freshPosition;
                if (gap.HasValue && consistent && !car.InPits && !state.PitData.InPitlane && !ownJump)
                {
                    var previous = h.LastSample;
                    var separation = sampledUtc - previous.Utc;
                    double seconds = separation.TotalSeconds;
                    bool jumped = h.LastDistance.HasValue && distance.HasValue && length.HasValue &&
                        Math.Abs(Wrap(distance.Value - h.LastDistance.Value, length.Value)) > 180 * seconds + 15;
                    if (h.Samples.Count > 0 && (seconds < 0 || seconds > .75 || jumped ||
                        Math.Sign(gap.Value) != Math.Sign(previous.Gap) || Math.Abs(gap.Value - previous.Gap) > 180 * seconds + 15))
                    {
                        h.Samples.Clear();
                        h.ClosingSpeed = null;
                    }
                    // Current positions can advance at native rate while expensive trend fits keep a stable window.
                    if (h.Samples.Count == 0 || separation >= PositionSamplePeriod)
                    {
                        h.LastSample = new Sample { Utc = sampledUtc, Gap = gap.Value };
                        h.LastDistance = distance;
                        h.Samples.Enqueue(h.LastSample);
                        while (h.Samples.Count > MaxSamples ||
                            h.Samples.Count > 1 && sampledUtc - h.Samples.Peek().Utc > TimeSpan.FromSeconds(3))
                            h.Samples.Dequeue();
                        h.ClosingSpeed = FitClosingSpeed(h.Samples, sampledUtc, gap.Value);
                    }
                }
                else
                {
                    h.Samples.Clear();
                    h.ClosingSpeed = null;
                    h.LastDistance = null;
                }

                int? lapOffset=null;
                if(gap.HasValue && session.CompletedLaps>=0 && car.CompletedLaps>=0 && session.SessionType==SessionType.Race)
                    lapOffset=(int)Math.Round(((car.CompletedLaps-session.CompletedLaps)*length.Value+distance.Value-ownDistance.Value-gap.Value)/length.Value);
                double? interval = null;
                if (spatialIntervals)
                {
                    h.Passages.Observe(distance, sampledUtc, length, !car.InPits && car.Speed > 5);
                    if (!state.PitData.InPitlane && !car.InPits && consistent && gap.HasValue &&
                        sampledUtc - h.OpponentSampleUtc <= TimeSpan.FromSeconds(.35))
                        interval = gap > 0 ? h.Passages.Interval(ownDistance.Value, gap.Value, length.Value, sampledUtc)
                            : playerPassages.Interval(distance.Value, -gap.Value, length.Value, sampledUtc);
                }
                cars.Add(new TrackCarPosition(h.Id,pair.Key,car,state,x,z,distance,gap,worldDistance,h.ClosingSpeed,lapOffset,consistent,h.OpponentSampleUtc,interval));
            }
            foreach(string key in history.Keys.Where(k=>!retained.Contains(k)).ToArray())history.Remove(key);
            Volatile.Write(ref latest,new TrackPositionSnapshot(state,now,cars));
            return true;
        }

        /// <summary>
        /// 0.49 (iRacing Road America 06.12., Rob: „Jedes Mal an Start/Ziel meldet Sara ein langsames Auto“): Zwei Wagen, die schon in der
        /// Garage waren, meldete iRacing „nicht in der Welt“. Crew Chief setzte ihre Streckenposition auf 0 m und das Tempo auf 0 – für
        /// die Crew standen sie jede Runde genau auf der Ziellinie (Kostas Doulakis, Adam Urbanski; 10 Warnungen im Rennen). Kein Platz
        /// auf der Strecke haben, in allen Sims:
        /// - der Wagen ist laut Sim nicht in der Welt (iRacing),
        /// - Position genau 0 m bei Tempo 0 ohne Weltposition (Ersatzwert eines Adapters, kein echtes Auto steht auf 0,000 m),
        /// - zwei oder mehr stehende Wagen auf demselben Fleck (RaceRoom stapelt Garagenwagen; auf der Strecke ist das unmöglich).
        /// </summary>
        internal static HashSet<string> ParkedOffTrack(IList<KeyValuePair<string,OpponentData>> cars)
        {
            var result=new HashSet<string>();
            if(cars==null)return result;
            var standing=new List<KeyValuePair<string,OpponentData>>();
            foreach(var pair in cars)
            {
                var c=pair.Value; if(c==null)continue;
                double? x,z;Horizontal(c.WorldPosition,out x,out z);
                bool noWorld=!x.HasValue || x==0 && z==0;
                if(c.NotInWorld || noWorld && c.DistanceRoundTrack==0 && c.Speed==0) { result.Add(pair.Key); continue; }
                if(!c.InPits && c.Speed>=0 && c.Speed<.05f && !noWorld) standing.Add(pair);
            }
            for(int i=0;i<standing.Count;i++)
                for(int j=i+1;j<standing.Count;j++)
                {
                    double? ax,az,bx,bz;Horizontal(standing[i].Value.WorldPosition,out ax,out az);Horizontal(standing[j].Value.WorldPosition,out bx,out bz);
                    if(Math.Sqrt(Math.Pow(ax.Value-bx.Value,2)+Math.Pow(az.Value-bz.Value,2))<1.0)
                    { result.Add(standing[i].Key); result.Add(standing[j].Key); }
                }
            return result;
        }

        private static bool Changed(double? before, double? after) => before.HasValue && after.HasValue &&
            Math.Abs(before.Value - after.Value) >= .05;

        private static double? VerifiedSpeed(TrackCarPosition car,double? ownSpeed)
        {
            bool checkedMotion=car.ClosingMps.HasValue && ownSpeed.HasValue;
            if(checkedMotion && !TrackSituationWatch.MotionPlausible(car,ownSpeed.Value,car.RouteGapM>0)) return null;
            // Zero may be an adapter default. Claim a stopped car only with corroborating route motion.
            return car.SpeedMps==0 && !checkedMotion?null:car.SpeedMps;
        }

        private static double? FitClosingSpeed(Queue<Sample> samples, DateTime now, double gap)
        {
            var first = samples.Peek();
            if (samples.Count < 4 || now - first.Utc < TimeSpan.FromSeconds(1.5) || Math.Sign(first.Gap) != Math.Sign(gap))
                return null;
            double meanTime = samples.Average(sample => (sample.Utc - first.Utc).TotalSeconds);
            double meanGap = samples.Average(sample => Math.Abs(sample.Gap));
            double covariance = 0, variance = 0;
            foreach (var sample in samples)
            {
                double t = (sample.Utc - first.Utc).TotalSeconds - meanTime;
                covariance += t * (Math.Abs(sample.Gap) - meanGap);
                variance += t * t;
            }
            double slope = covariance / variance;
            double residual = Math.Sqrt(samples.Average(sample => Math.Pow(Math.Abs(sample.Gap) - meanGap -
                slope * ((sample.Utc - first.Utc).TotalSeconds - meanTime), 2)));
            return Math.Abs(slope) <= 90 && residual <= 3 ? (double?)-slope : null;
        }

        internal static double? InRange(double n,double min,double max)
        { return double.IsNaN(n)||double.IsInfinity(n)||n<min||n>max ? null : (double?)n; }
        internal static double? ValidDistance(double distance,double? length)
        { return !length.HasValue ? null : InRange(distance,0,length.Value); }
        internal static double Wrap(double delta,double length)
        { if(delta>length/2)delta-=length;else if(delta< -length/2)delta+=length;return delta; }
        internal static void Horizontal(float[] point,out double? x,out double? z)
        {
            x=z=null; if(point==null || (point.Length!=2 && point.Length!=3))return;
            var px=InRange(point[0],-1000000,1000000);var pz=InRange(point[point.Length==3 ? 2 : 1],-1000000,1000000);
            if(px.HasValue && pz.HasValue){x=px;z=pz;}
        }

        public static JObject Player(GameStateData state)
        {
            if(state==null)return new JObject{["verfuegbar"]=false};
            var s=new TrackPositionSnapshot(state,DateTime.MinValue,new List<TrackCarPosition>());
            return Player(s,state.PitData.OnOutLap);
        }
        public static JObject OpponentPosition(GameStateData own,OpponentData car)
        {
            var track=own.SessionData.TrackDefinition;
            double? length=track==null ? null : InRange(track.trackLength,100,100000);
            double? distance=ValidDistance(car.DistanceRoundTrack,length);
            double? x,z;Horizontal(car.WorldPosition,out x,out z);
            return new JObject {
                ["meter_ab_start_ziel"]=Number(distance),["welt_x_m"]=Number(x),["welt_z_m"]=Number(z),
                ["quelle"]="Spieladapter, Momentaufnahme in Metern; keine Zeitabstands- oder Freigabemessung"
            };
        }
        private static JToken Number(double? value,int digits=1) {return value.HasValue ? (JToken)Math.Round(value.Value,digits) : JValue.CreateNull();}
        private static JObject Player(TrackPositionSnapshot s,bool outLap)
        {
            return new JObject {
                ["verfuegbar"]=s.PlayerDistanceM.HasValue || s.PlayerX.HasValue,
                ["quelle"]="gemappte Spielposition; Snapshot, keine Vorhersage",
                ["einheit"]="Meter",["achsen"]="Weltebene X/Z; kein Links-/Rechtsnachweis",
                ["streckenlaenge_m"]=Number(s.LengthM),["meter_ab_start_ziel"]=Number(s.PlayerDistanceM),
                ["meter_bis_start_ziel"]=Number(s.LengthM.HasValue && s.PlayerDistanceM.HasValue ? s.LengthM-s.PlayerDistanceM : null),
                ["rundenanteil"]=Number(s.LengthM.HasValue && s.PlayerDistanceM.HasValue ? s.PlayerDistanceM/s.LengthM : null,4),
                ["welt_x_m"]=Number(s.PlayerX),["welt_z_m"]=Number(s.PlayerZ),["outlap"]=outLap,
                ["abschnitt"]=s.CurrentSection,["naechster_abschnitt"]=s.NextSection,["bis_naechster_abschnitt_m"]=Number(s.ToNextSectionM)
            };
        }
        public static JObject Read(RaceDataContext context)
        {
            var s=context==null || context.Tracks==null ? null : context.Tracks.Snapshot;
            if(s==null || !s.IsCurrent(context))return new JObject{["verfuegbar"]=false,["grund"]="Keine frische räumliche Beobachtung; keine freie Strecke behaupten."};
            var ordered=s.Cars.OrderBy(c=>c.RouteGapM.HasValue && c.SpatiallyConsistent ? Math.Abs(c.RouteGapM.Value) : double.MaxValue).Take(12);
            return new JObject {
                ["verfuegbar"]=true,["snapshot_utc"]=s.Utc.ToString("o"),["datenalter_s"]=Math.Round((context.NowUtc-s.Utc).TotalSeconds,3),
                ["quelle"]="Crew-Chief-GameState / "+context.GameName,["eigene_position"]=Player(s,context.GameState.PitData.OnOutLap),
                ["erfasste_gegner"]=s.MappedCars,["beobachtete_gegner"]=s.Cars.Count,["ausgabe_begrenzt_auf"]=12,
                ["hinweis"]="Physische Streckenlage enthält auch andere Klassen und Überrundungen. Positiver Streckenversatz bedeutet voraus, negativer dahinter (kürzester Rundenteil). Meterabstand entlang der Runde ist kein Zeitabstand, kein Beweis für ein Überholmanöver und keine Freigabe. Roh-Nullwerte ohne Bewegungsabgleich belegen keinen stehenden Wagen; widersprüchliches Tempo bleibt ungeklärt. Die ausdrücklich geschätzte Auflaufzeit entsteht aus Meterabstand und gemessener Annäherung; sie ist keine offizielle Zeitlücke. Weltpositionen belegen weder Grip noch Gegnerreifen oder Kurvenvorteile.",
                ["fahrzeuge"]=new JArray(ordered.Select(c=>new JObject {
                    ["id"]=c.Id,["name"]=context.SendDriverNames ? c.Name : null,["position_gesamt"]=c.OverallPosition>0 ? (JToken)c.OverallPosition : null,
                    ["position_klasse"]=c.ClassPosition>0 ? (JToken)c.ClassPosition : null,
                    ["gleiche_klasse"]=c.ClassComparisonKnown ? (JToken)c.SameClass : null,["in_boxengasse"]=c.InPits,
                    ["welt_x_m"]=Number(c.X),["welt_z_m"]=Number(c.Z),["meter_ab_start_ziel"]=Number(c.LapDistanceM),
                    ["versatz_entlang_strecke_m"]=Number(c.SpatiallyConsistent ? c.RouteGapM : null),["luftlinie_horizontal_m"]=Number(c.WorldDistanceM),
                    ["relativer_zeitabstand_ungefaehr_s"]=Number(c.TrackIntervalSeconds),
                    ["relative_zeit_quelle"]=c.TrackIntervalSeconds.HasValue ? "interpolierte Passage am gleichen Streckenpunkt; keine offizielle Wertung" : null,
                    ["rundenversatz"]=c.LapOffset.HasValue ? (JToken)c.LapOffset.Value : null,
                    ["tempo_roh_m_s"]=Number(c.SpeedMps),
                    ["tempo_m_s"]=Number(VerifiedSpeed(c,s.PlayerSpeedMps)),
                    ["tempo_zu_positionen_plausibel"]=c.ClosingMps.HasValue && s.PlayerSpeedMps.HasValue
                        ? (JToken)TrackSituationWatch.MotionPlausible(c,s.PlayerSpeedMps.Value,c.RouteGapM>0):null,
                    ["annaeherung_m_s"]=Number(c.ClosingMps),["positionsdaten_konsistent"]=c.SpatiallyConsistent,
                    ["auf_einlaufrunde"]=c.LapContextKnown?(JToken)c.OnInLap:null,["auf_auslaufrunde"]=c.LapContextKnown?(JToken)c.OnOutLap:null,
                    ["geschaetzte_auflaufzeit_s"]=c.SpatiallyConsistent && c.RouteGapM.HasValue && c.ClosingMps>0
                        ? Number(Math.Abs(c.RouteGapM.Value)/c.ClosingMps.Value):null
                }))
            };
        }
    }
}
