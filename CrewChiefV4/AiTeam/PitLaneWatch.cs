using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Measured speed reminders on pit approach, departure and overspeed.
    /// No guessed limits or assumed speed-marker coordinates.</summary>
    public sealed class PitLaneWatch
    {
        private static readonly string[] UnknownLimitPhrasesDe={
            "Achte auf das ausgeschilderte Boxenlimit.",
            "Denk ans Tempolimit in der Boxengasse.",
            "Boxenlimit beachten. Schau auf die Beschilderung.",
            "Box: Limiter rechtzeitig rein, auf die Linie achten.",
            "Gleich Boxengasse – Tempolimit nicht vergessen.",
            "Boxeneinfahrt: runterbremsen aufs Limit."
        };
        private static readonly string[] UnknownLimitPhrasesEn={
            "Watch the posted pit speed limit.",
            "Remember the speed limit in the pit lane.",
            "Mind the pit limit. Check the signs.",
            "Pit lane: limiter on in time, watch the line.",
            "Pit lane coming up – don't forget the speed limit.",
            "Pit entry: brake down to the limit."
        };
        private static readonly string[] UnknownLimitPhrasesEs={
            "Atento al límite de boxes señalizado.",
            "Recuerda el límite de velocidad en el pit lane.",
            "Respeta el límite de boxes. Mira la señalización.",
            "Boxes: limitador a tiempo, atento a la línea.",
            "Llega el pit lane, no olvides el límite de velocidad.",
            "Entrada a boxes: frena hasta el límite."
        };
        public static string[] UnknownLimitPhrases => RadioLanguage.Pick(UnknownLimitPhrasesDe,UnknownLimitPhrasesEn,UnknownLimitPhrasesEs);
        public static bool Known(float value)
        {return !float.IsNaN(value) && !float.IsInfinity(value) && value>0 && value<56;}
        public static IEnumerable<string> Phrases(float limit)
        {
            if(!Known(limit)) return UnknownLimitPhrases;
            string number=Math.Round(limit*3.6f).ToString(CultureInfo.InvariantCulture);
            return RadioLanguage.Pick(
                new[]{"Achte aufs Boxenlimit: "+number+" Kilometer pro Stunde.",
                    "Denk ans Tempo in der Box: "+number+" Kilometer pro Stunde.",
                    "Boxenlimit beachten: "+number+" Kilometer pro Stunde.",
                    "Gleich Boxengasse, Limiter auf "+number+" Kilometer pro Stunde.",
                    "In der Box gelten "+number+" Kilometer pro Stunde – Limiter rechtzeitig rein.",
                    "Box kommt, "+number+" Kilometer pro Stunde. Limiter nicht vergessen.",
                    "Limiter bereit? Boxengasse mit "+number+" Kilometer pro Stunde.",
                    "Boxenlimit "+number+" Kilometer pro Stunde. Rechtzeitig runterbremsen."},
                new[]{"Watch the pit limit: "+number+" kilometres per hour.",
                    "Mind your speed in the pits: "+number+" kilometres per hour.",
                    "Respect the pit limit: "+number+" kilometres per hour.",
                    "Pit lane coming up, limiter at "+number+" kilometres per hour.",
                    "It's "+number+" kilometres per hour in the pits – limiter on in time.",
                    "Pits coming, "+number+" kilometres per hour. Don't forget the limiter.",
                    "Limiter ready? Pit lane is "+number+" kilometres per hour.",
                    "Pit limit "+number+" kilometres per hour. Brake down in time."},
                new[]{"Atento al límite de boxes: "+number+" kilómetros por hora.",
                    "Ojo a la velocidad en boxes: "+number+" kilómetros por hora.",
                    "Respeta el límite de boxes: "+number+" kilómetros por hora.",
                    "Llega el pit lane, limitador a "+number+" kilómetros por hora.",
                    "En boxes son "+number+" kilómetros por hora, limitador a tiempo.",
                    "Llegan los boxes, "+number+" kilómetros por hora. No olvides el limitador.",
                    "¿Limitador listo? El pit lane va a "+number+" kilómetros por hora.",
                    "Límite de boxes "+number+" kilómetros por hora. Frena a tiempo."});
        }
        public static string[] SpeedPhrases(float limit)
        {
            if(!Known(limit)) return CrewSpeechPolicy.PitSpeedPhrases;
            string number=Math.Round(limit*3.6f).ToString(CultureInfo.InvariantCulture);
            return RadioLanguage.Pick(
                new[]{"Zu schnell für die Box. Hier gelten "+number+" Kilometer pro Stunde.",
                    "Tempo runter, Boxenlimit: "+number+" Kilometer pro Stunde.",
                    "Zu schnell in der Box! Limit "+number+" Kilometer pro Stunde.",
                    "Runter auf "+number+", sonst gibt's eine Strafe.",
                    "Limiter! In der Box sind nur "+number+" Kilometer pro Stunde erlaubt.",
                    "Zu viel Tempo, Box ist "+number+" Kilometer pro Stunde. Sofort runter."},
                new[]{"Too fast for the pit lane. The limit here is "+number+" kilometres per hour.",
                    "Slow down, pit limit: "+number+" kilometres per hour.",
                    "Too fast in the pits! Limit "+number+" kilometres per hour.",
                    "Down to "+number+", or it's a penalty.",
                    "Limiter! Only "+number+" kilometres per hour allowed in the pits.",
                    "Too much speed, pit lane is "+number+" kilometres per hour. Slow down now."},
                new[]{"Demasiado rápido para boxes. Aquí el límite es de "+number+" kilómetros por hora.",
                    "Baja la velocidad, límite de boxes: "+number+" kilómetros por hora.",
                    "¡Demasiado rápido en boxes! Límite de "+number+" kilómetros por hora.",
                    "Baja a "+number+", o habrá sanción.",
                    "¡Limitador! En boxes solo se permiten "+number+" kilómetros por hora.",
                    "Demasiada velocidad, en boxes son "+number+" kilómetros por hora. Frena ya."});
        }
        public static bool IsPreparedPhrase(string text)
        {
            if(UnknownLimitPhrases.Contains(text)) return true;
            if(text==null) return false;
            // The limit is the only number in these phrases (all languages); the exact match below decides.
            int number;
            if(!int.TryParse(new string(text.Where(char.IsDigit).ToArray()),out number) || number<1 || number>201) return false;
            return Phrases(number/3.6f).Concat(SpeedPhrases(number/3.6f)).Contains(text);
        }
        private int session=int.MinValue,variant,epoch;
        private SessionType type=SessionType.Unavailable;
        private string track;
        private float reportedLimit=-1,lastSpeed,lastSessionSeconds=float.NaN;
        private bool initialized,wasInPits,approachHandled,departureHandled,wasNewSession,lastPitRequest,limitCallBeforeLane,remindedThisVisit;
        private DateTime speedingSince=DateTime.MinValue,lastWarning=DateTime.MinValue,lastProgress=DateTime.MinValue,lastTick=DateTime.MinValue,lastReminder=DateTime.MinValue;
        private ObservedRaceCall limitCall,speedCall;
        /// <summary>Letzte Tempowarnung in der Boxengasse (iRacing Montreal 27.11.: danach Schwarz, „die Art meldet das Spiel nicht“).</summary>
        internal static DateTime LastSpeedWarningUtc=DateTime.MinValue;
        public void Reset()
        {epoch++;session=int.MinValue;type=SessionType.Unavailable;track=null;reportedLimit=-1;lastSpeed=0;initialized=wasInPits=approachHandled=departureHandled=wasNewSession=lastPitRequest=limitCallBeforeLane=remindedThisVisit=false;
            speedingSince=lastWarning=lastProgress=lastTick=lastReminder=DateTime.MinValue;lastSessionSeconds=float.NaN;limitCall=speedCall=null;}
        private static bool Speeding(GameStateData gs,float limit)
        {return gs!=null && gs.PitData.InPitlane && Known(gs.PitData.PitSpeedLimit) && Math.Abs(gs.PitData.PitSpeedLimit-limit)<.1f && gs.PositionAndMotionData.CarSpeed>limit+.5f && gs.PositionAndMotionData.CarSpeed<=180;}
        public static bool Approaching(GameStateData gs)
        {
            if(gs==null || gs.PitData.InPitlane || gs.PitData.JumpedToPits || (!TrackAwareness.InRange(gs.PositionAndMotionData.CarSpeed,2,180).HasValue)) return false;
            if(gs.PitData.IsApproachingPitlane) return true;
            if(!gs.PitData.HasRequestedPitStop && !gs.PitData.OnInLap) return false;
            var t=gs.SessionData.TrackDefinition;
            if(t==null || t.trackLength<100 || float.IsNaN(t.trackLength) || float.IsInfinity(t.trackLength)) return false;
            // The generic trackLength-300 classification anchor is NOT a pit-speed marker.
            double anchor=t.pitApproachPoint!=null && t.pitApproachPoint.Length>=3?t.pitApproachPoint[0]:t.iracingPitEntranceDistanceRoundTrack;
            var point=TrackAwareness.ValidDistance(anchor,t.trackLength);
            var own=TrackAwareness.ValidDistance(gs.PositionAndMotionData.DistanceRoundTrack,t.trackLength);
            if(!point.HasValue || !own.HasValue) return false;
            double ahead=(point.Value-own.Value+t.trackLength)%t.trackLength;
            double lead=Math.Max(80,Math.Min(650,gs.PositionAndMotionData.CarSpeed*8));
            return ahead<=lead;
        }
        public void Observe(GameStateData gs,DateTime now)
        {
            if(gs==null) return;
            var s=gs.SessionData;string currentTrack=s.TrackDefinition==null?gs.trackName:s.TrackDefinition.name;
            if(session!=s.SessionId || type!=s.SessionType || track!=currentTrack || s.IsNewSession && !wasNewSession || now<lastTick)
            {Reset();session=s.SessionId;type=s.SessionType;track=currentTrack;}
            if(float.IsNaN(lastSessionSeconds) || s.SessionRunningTime>lastSessionSeconds) lastProgress=now;
            lastSessionSeconds=s.SessionRunningTime;lastTick=now;wasNewSession=s.IsNewSession;
            if(limitCall!=null && limitCall.DeliveryStartedUtc!=DateTime.MinValue)
            {
                lastReminder=limitCall.DeliveryStartedUtc;
                // Rob 16.11.: Wer vor der Boxengasse schon erinnert wurde, braucht beim Einfahren keine zweite Ansage.
                if(limitCallBeforeLane) remindedThisVisit=true;
            }
            if(now-lastProgress>TimeSpan.FromSeconds(1.5)) {speedingSince=DateTime.MinValue;limitCall=speedCall=null;return;}
            bool inPits=gs.PitData.InPitlane,approach=Approaching(gs);
            float limit=gs.PitData.PitSpeedLimit,speed=gs.PositionAndMotionData.CarSpeed;
            if(gs.PitData.JumpedToPits)
            {
                limitCall=speedCall=null;speedingSince=DateTime.MinValue;
                wasInPits=inPits;lastSpeed=speed;initialized=true;return;
            }
            if(!inPits && !approach)
            {
                approachHandled=false;departureHandled=false;
                if(!gs.PitData.HasRequestedPitStop) {reportedLimit=-1;limitCall=null;remindedThisVisit=false;}
            }
            bool requestRaised=gs.PitData.HasRequestedPitStop && !lastPitRequest && !inPits && TrackAwareness.InRange(speed,2,180).HasValue;
            lastPitRequest=gs.PitData.HasRequestedPitStop;
            bool changedLimit=Known(limit) && Math.Abs(reportedLimit-limit)>.1f;
            if((requestRaised || gs.PitData.HasRequestedPitStop && changedLimit) && !inPits && !approach && TrackAwareness.InRange(speed,2,180).HasValue)
            {
                reportedLimit=Known(limit)?limit:-1;
                limitCall=Reminder(gs,now,limit,7,true,"pit_request_reminder;speed_marker_position_not_known",true);
            }
            if(approach && (!approachHandled || Known(limit) && Math.Abs(reportedLimit-limit)>.1f))
            {
                approachHandled=true;reportedLimit=Known(limit)?limit:-1;
                if(changedLimit || (limitCall==null || !limitCall.IsValid(gs,now)) &&
                    (lastReminder==DateTime.MinValue || now-lastReminder>=TimeSpan.FromSeconds(20)))
                    limitCall=Reminder(gs,now,limit,7,true,"confirmed_pit_approach_before_lane_entry",false,changedLimit);
            }
            if(inPits)
            {
                bool entered=initialized && !wasInPits;
                bool moving=speed>=2;
                bool leavingBox=moving && (!initialized || lastSpeed<2) && !departureHandled;
                bool recentlyReminded=lastReminder!=DateTime.MinValue && now-lastReminder<TimeSpan.FromSeconds(20);
                bool newLimit=Known(limit) && Math.Abs(reportedLimit-limit)>.1f;
                // Rob 28.11.: „Beim Joinen stehe ich in der Box – das Limit muss erst kommen, wenn ich aus meiner Box losfahre.“
                // Stehend in der Box wird nur das Limit gemerkt; angesagt wird beim Losfahren oder beim Einfahren von der Strecke.
                // Wer gerade zu schnell ist, hört die Tempowarnung statt einer zweiten Erinnerung.
                if(moving && !Speeding(gs,limit) && (leavingBox && limitCall==null && !recentlyReminded || entered && !recentlyReminded && !remindedThisVisit ||
                    newLimit && !leavingBox && !entered && !recentlyReminded))
                {
                    if(leavingBox) departureHandled=true;
                    limitCall=Reminder(gs,now,limit,7,false,leavingBox?"moving_from_pit_box":"measured_pit_lane_limit",false,newLimit || leavingBox);
                }
                if(Known(limit)) reportedLimit=limit;
                if(leavingBox) departureHandled=true;
            }
            if(!inPits) {speedingSince=DateTime.MinValue;speedCall=null;}
            else if(!Speeding(gs,limit)) {speedingSince=DateTime.MinValue;speedCall=null;}
            else
            {
                if(speedingSince==DateTime.MinValue) speedingSince=now;
                if(now-speedingSince>=TimeSpan.FromMilliseconds(200) && now-lastWarning>=TimeSpan.FromSeconds(15))
                {
                    lastWarning=now;LastSpeedWarningUtc=now;
                    speedCall=Call(gs,now,"pit-speed",RadioVariants.Cycle(null,ref variant,SpeedPhrases(limit)),7,
                        live=>Speeding(live,limit),"measured_pit_lane_limit_and_speed");
                }
            }
            wasInPits=inPits;lastSpeed=speed;initialized=true;
        }
        private static readonly string[] RequestConfirmDe={"Box, Box, Rob. Wir sind bereit.","Verstanden, wir erwarten dich in der Box.","Boxenstopp ist eingetragen.","Alles klar, die Crew steht bereit.",
            "Box ist bereit, komm rein.",
            "Verstanden, die Box ist vorbereitet."
        };
        private static readonly string[] RequestConfirmEn={"Box, box, Rob. We're ready.","Copy, we're expecting you in the pits.","Pit stop is booked.","All right, the crew is ready.",
            "Box is ready, come on in.",
            "Understood, the box is prepared."
        };
        private static readonly string[] RequestConfirmEs={"Box, box, Rob. Estamos listos.","Entendido, te esperamos en boxes.","La parada está anotada.","Vale, el equipo está listo.",
            "El box está listo, entra.",
            "Entendido, el box está preparado."
        };
        /// <summary>Kurze Bestätigung der Boxenanforderung (Rob 16.11.); sagt bewusst nicht „diese/nächste Runde“.</summary>
        public static string[] RequestConfirmations => RadioLanguage.Pick(RequestConfirmDe,RequestConfirmEn,RequestConfirmEs);
        private int confirmVariant;
        /// <summary>Bathurst 17.11.: achtmal Boxenlimit in einer Session. Nach einer gesprochenen Erinnerung höchstens eine weitere je 90 s.
        /// Ausnahmen: Bestätigung einer Boxenanforderung, ein neu gemeldetes Limit und das Losfahren nach dem Stopp.</summary>
        internal static readonly TimeSpan ReminderSpacing=TimeSpan.FromSeconds(90);
        public static bool ReminderThrottled(DateTime now,DateTime lastSpoken,bool exempt)
            => !exempt && lastSpoken!=DateTime.MinValue && now>=lastSpoken && now-lastSpoken<ReminderSpacing;
        private ObservedRaceCall Reminder(GameStateData gs,DateTime now,float limit,int priority,bool approach,string evidence,bool request=false,bool exempt=false)
        {
            if(ReminderThrottled(now,lastReminder,request || exempt)){LiveDiagnostics.Decision("pit-limit","suppressed","reminder_within_90s");return null;}
            var phrases=Phrases(limit).ToArray();
            string text=RadioVariants.Cycle(null,ref variant,phrases);
            if(request){var confirm=RequestConfirmations;text=RadioVariants.Cycle("pit-request",ref confirmVariant,confirm)+" "+text;}
            limitCallBeforeLane=!gs.PitData.InPitlane;
            return Call(gs,now,"pit-limit",text,priority,
                live=>(approach?Approaching(live) || request && live.PitData.HasRequestedPitStop && !live.PitData.InPitlane:live.PitData.InPitlane) &&
                    (Known(limit)?Known(live.PitData.PitSpeedLimit) && Math.Abs(live.PitData.PitSpeedLimit-limit)<.1f:!Known(live.PitData.PitSpeedLimit)),evidence);
        }
        private ObservedRaceCall Call(GameStateData gs,DateTime now,string topic,string text,int priority,Func<GameStateData,bool> valid,string evidence)
        {
            int callEpoch=epoch;
            var call = new ObservedRaceCall {Topic=topic,Text=text,Evidence=evidence,Member=TeamMember.Mik,Priority=priority,
                Position=-1,SessionId=gs.SessionData.SessionId,SessionType=gs.SessionData.SessionType,DetectedUtc=now,
                ExpiresUtc=now.AddSeconds(priority>=7?5:10),AllowPitlane=true,AdditionalValidity=valid,
                TimedValidity=(live,utc)=>callEpoch==System.Threading.Volatile.Read(ref epoch) && utc>=lastProgress && utc-lastProgress<=TimeSpan.FromSeconds(1.5)};
            LiveDiagnostics.Decision(topic,"detected",evidence,text,call.EventId);
            return call;
        }
        public ObservedRaceCall Take(GameStateData gs,DateTime now,bool busy,int minimumPriority=0)
        {
            if(speedCall!=null && (!speedCall.IsValid(gs,now) || speedCall.DeliveryStartedUtc!=DateTime.MinValue)) speedCall=null;
            if(limitCall!=null && (!limitCall.IsValid(gs,now) || limitCall.DeliveryStartedUtc!=DateTime.MinValue)) limitCall=null;
            if(busy) return null;
            var candidate=speedCall??limitCall;
            return candidate!=null && candidate.Priority>=minimumPriority && candidate.TryReserve(now)?candidate:null;
        }
    }
}
