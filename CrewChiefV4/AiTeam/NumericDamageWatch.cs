using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Accumulates material changes below the legacy damage-level thresholds.
    /// A published damage percentage is not a percentage loss of braking force or grip.</summary>
    public sealed class NumericDamageWatch
    {
        private static readonly string[] Names={"Aero","Motor","Getriebe","Bremse vorne links","Bremse vorne rechts","Bremse hinten links","Bremse hinten rechts",
            "Aufhängung vorne links","Aufhängung vorne rechts","Aufhängung hinten links","Aufhängung hinten rechts"};
        private static readonly string[] NamesEn={"Aero","Engine","Gearbox","Front-left brake","Front-right brake","Rear-left brake","Rear-right brake",
            "Front-left suspension","Front-right suspension","Rear-left suspension","Rear-right suspension"};
        private static readonly string[] NamesEs={"de la aerodinámica","del motor","de la caja de cambios","del freno delantero izquierdo","del freno delantero derecho","del freno trasero izquierdo","del freno trasero derecho",
            "de la suspensión delantera izquierda","de la suspensión delantera derecha","de la suspensión trasera izquierda","de la suspensión trasera derecha"};
        private readonly float[] baseline=Enumerable.Repeat(-1f,11).ToArray();
        // Bathurst 17.11.: Bremsschaden kroch durch Verschleiß 1 → 2 → 5 Prozent und wurde jedes Mal als Warnung gemeldet.
        // Bei Bremsen wird nur ein Sprung gemeldet (≥ 0,5 Punkte von einem Takt zum nächsten); schleichender Verschleiß verschiebt die Basis still.
        private readonly float[] previousTick=Enumerable.Repeat(-1f,11).ToArray();
        private readonly bool[] jumped=new bool[11];
        internal const float JumpPerTick=.5f;
        internal static bool IsBrake(int i)=>i>=3 && i<=6;
        /// <summary>
        /// 0.54 (AMS2 21.12.): „Motor-Schadenswert … Prozent“ kam 13-mal in 38 Minuten. Der Wert stieg gleichmäßig um einen Punkt alle drei
        /// Minuten, die Schadensstufe blieb auf „keine“: Verschleiß. Schleichender Anstieg wird nur noch an diesen Marken gemeldet; ein Sprung
        /// oder ein Punkt in unter einer Minute bleibt eine Warnung.
        /// </summary>
        internal static readonly float[] EngineMarks={10,20,30,40,50,60,70,80,90};
        internal static readonly TimeSpan EngineFastRise=TimeSpan.FromSeconds(60);
        private DateTime engineMinuteUtc=DateTime.MinValue;
        private float engineMinuteValue=-1;
        internal static bool CrossesEngineMark(float from,float to)=>EngineMarks.Any(m=>from<m && to>=m);
        private int session=int.MinValue;
        private SessionType type;
        public void Reset(){for(int i=0;i<baseline.Length;i++){baseline[i]=-1;previousTick[i]=-1;jumped[i]=false;}engineMinuteUtc=DateTime.MinValue;engineMinuteValue=-1;session=int.MinValue;}
        private static bool Good(float n){return !float.IsNaN(n) && !float.IsInfinity(n) && n>=0 && n<=100;}
        private static float At(float[] a,int i){return a!=null && i<a.Length?a[i]:-1;}
        private static float[] Values(CarDamageData d)
        {return new[]{d.AeroDamagePercent,d.EngineDamagePercent,d.TransmissionDamagePercent,
            At(d.BrakeDamagePercent,0),At(d.BrakeDamagePercent,1),At(d.BrakeDamagePercent,2),At(d.BrakeDamagePercent,3),
            At(d.SuspensionDamagePercent,0),At(d.SuspensionDamagePercent,1),At(d.SuspensionDamagePercent,2),At(d.SuspensionDamagePercent,3)};}
        private static string Part(int i,float value)
        {
            string n=RadioLanguage.Num(value,"0.0");
            return RadioLanguage.T(Names[i]+"-Schadenswert "+n+" Prozent",NamesEn[i]+" damage value "+n+" percent","Valor de daño "+NamesEs[i]+" "+n+" por ciento");
        }
        private static readonly string[] At3De={"an der Aero","am Motor","am Getriebe","an der Bremse vorne links","an der Bremse vorne rechts","an der Bremse hinten links","an der Bremse hinten rechts",
            "an der Aufhängung vorne links","an der Aufhängung vorne rechts","an der Aufhängung hinten links","an der Aufhängung hinten rechts"};
        private static readonly string[] OnEn={"aero","engine","gearbox","front-left brake","front-right brake","rear-left brake","rear-right brake",
            "front-left suspension","front-right suspension","rear-left suspension","rear-right suspension"};
        private static readonly string[] OnEs={"en la aerodinámica","en el motor","en la caja de cambios","en el freno delantero izquierdo","en el freno delantero derecho","en el freno trasero izquierdo","en el freno trasero derecho",
            "en la suspensión delantera izquierda","en la suspensión delantera derecha","en la suspensión trasera izquierda","en la suspensión trasera derecha"};
        /// <summary>Meldung für ein einzelnes Bauteil, sechs Fassungen.</summary>
        internal static string Single(int i,float value)
        {
            string n=RadioLanguage.Num(value,"0.0"),de=At3De[i],en=OnEn[i],es=OnEs[i];
            return RadioVariants.Pick("numeric-damage",Part(i,value)+".",
                RadioLanguage.T("Mehr Schaden "+de+", jetzt "+n+" Prozent.","More "+en+" damage, now "+n+" percent.","Más daño "+es+", ahora "+n+" por ciento."),
                RadioLanguage.T("Wir sehen "+n+" Prozent Schaden "+de+".","We're seeing "+n+" percent "+en+" damage.","Vemos un "+n+" por ciento de daño "+es+"."),
                RadioLanguage.T("Der Schaden "+de+" liegt bei "+n+" Prozent.","The "+en+" damage is at "+n+" percent.","El daño "+es+" está en el "+n+" por ciento."),
                RadioLanguage.T(n+" Prozent Schaden "+de+", behalte es im Gefühl.",n+" percent "+en+" damage, keep a feel for it.",n+" por ciento de daño "+es+", tenlo en cuenta."),
                RadioLanguage.T("Achtung, Schaden "+de+": "+n+" Prozent.","Careful, "+en+" damage: "+n+" percent.","Atención, daño "+es+": "+n+" por ciento."));
        }
        public static string Report(CarDamageData d) => Report(d, .05f);

        /// <summary>
        /// Gibt es nennenswerten Schaden (ab 1 %)? true = nichts Nennenswertes, false = Schaden, null = nicht beurteilbar.
        /// Mit Prozentwerten entscheiden diese; sonst die Stufen für Aero, Motor und Getriebe.
        /// </summary>
        internal static bool? NothingNotable(CarDamageData d)
        {
            if (d == null || !d.DamageEnabled) return null;
            if (RepairPicture.Applies(d)) return d.RepairRequired != true && d.RepairOptional != true;
            var known = Values(d).Where(Good).ToArray();
            if (known.Length > 0) return known.All(v => v < 1f);
            var levels = new[] { d.OverallAeroDamage, d.OverallEngineDamage, d.OverallTransmissionDamage };
            if (levels.Any(l => l == DamageLevel.UNKNOWN)) return null;
            return levels.All(l => l <= DamageLevel.TRIVIAL);
        }

        /// <summary>
        /// Rob 16.11., Bathurst: Der Routinebericht las „Motor 0,1, Bremse vorne links 0,3 …“ – lauter Kleinstwerte. Mit einer
        /// Mindestschwelle werden nur nennenswerte Werte genannt; bleibt alles darunter, genügt ein Satz.
        /// </summary>
        public static string Report(CarDamageData d, float minimum)
        {
            var values=Values(d);var parts=new List<string>();bool trace=false;
            for(int i=0;i<values.Length;i++)
            {
                if(!Good(values[i]) || values[i]<.05f)continue;
                if(values[i]>=minimum)parts.Add(Part(i,values[i]));else trace=true;
            }
            if(parts.Count>0)return string.Join(", ",parts)+".";
            return trace && minimum>.05f ? RadioLanguage.T("Nur kleine Gebrauchsspuren, kein nennenswerter Schaden.","Only minor wear, no significant damage.","Solo desgaste menor, sin daños relevantes.") : null;
        }
        public void Observe(GameStateData gs,DateTime now,LiveWarningDispatcher output)
        {
            if(gs==null)return;
            if(session!=gs.SessionData.SessionId || type!=gs.SessionData.SessionType || gs.SessionData.IsNewSession)
            {Reset();session=gs.SessionData.SessionId;type=gs.SessionData.SessionType;}
            if(gs.SourceTelemetryUtc!=DateTime.MinValue && (now<gs.SourceTelemetryUtc || now-gs.SourceTelemetryUtc>TimeSpan.FromSeconds(1)))return;
            var values=Values(gs.CarDamageData);
            var changed=new List<int>();
            for(int i=0;i<values.Length;i++)
            {
                if(!Good(values[i])){baseline[i]=-1;previousTick[i]=-1;jumped[i]=false;continue;}
                if(Good(previousTick[i]) && values[i]-previousTick[i]>=JumpPerTick)jumped[i]=true;
                previousTick[i]=values[i];
                // Initial availability, repairs and a garage state establish a new baseline, not an incident.
                if(!Good(baseline[i]) || values[i]<baseline[i] || gs.PitData.InPitlane || gs.SessionData.SessionPhase!=SessionPhase.Green)
                {baseline[i]=values[i];jumped[i]=false;if(i==1){engineMinuteUtc=now;engineMinuteValue=values[i];}continue;}
                if(values[i]-baseline[i]>=.9999f)
                {
                    // Bremsen (Index 3–6) verschleißen schleichend; dort zählt nur ein Sprung. Aero, Motor, Getriebe und Aufhängung
                    // sammeln kleine Treffer weiterhin auf.
                    bool engineWear=i==1 && !jumped[i] && values[i]-engineMinuteValue<.9999f && !CrossesEngineMark(baseline[i],values[i]);
                    if(engineWear){baseline[i]=values[i];LiveDiagnostics.Decision("warning-numeric-damage","stored","creeping_engine_wear",RadioLanguage.Num(values[i],"0.0"));}
                    else if(jumped[i] || !IsBrake(i))changed.Add(i);
                    else baseline[i]=values[i]; // schleichender Bremsverschleiß, kein Vorfall
                }
            }
            if(Good(values[1]) && (now<engineMinuteUtc || now-engineMinuteUtc>=EngineFastRise)){engineMinuteUtc=now;engineMinuteValue=values[1];}
            if(changed.Count==0)return;
            var snapshot=(float[])values.Clone();var indices=changed.ToArray();
            // RaceRoom 20.11.: „Aero-Schadenswert 6,1 Prozent.“ und gleich danach derselbe Wert im Schadensbericht. Gehört der Anstieg
            // zu einem Kontakt, den IncidentWatch gerade meldet, sagt der Bericht die Zahlen – hier nur die Basis nachziehen.
            if(now>=IncidentWatch.LastDamageEventUtc && now-IncidentWatch.LastDamageEventUtc<=TimeSpan.FromSeconds(10))
            {Array.Copy(snapshot,baseline,baseline.Length);foreach(int i in indices)jumped[i]=false;
             LiveDiagnostics.Decision("warning-numeric-damage","suppressed","covered_by_incident_damage_report","components="+string.Join(",",indices));return;}
            string report=indices.Length==1 ? Single(indices[0],snapshot[indices[0]]) : string.Join(", ",indices.Take(3).Select(i=>Part(i,snapshot[i])))+".";
            if(indices.Length>3)report+=RadioLanguage.T(" Weitere Komponenten melden ebenfalls mehr Schaden."," Other components are reporting more damage too."," Otros componentes también marcan más daño.");
            output.Offer("warning-numeric-damage",report,TeamMember.Mik,7,gs,now,
                live=>!live.PitData.InPitlane && indices.All(i=>Good(Values(live.CarDamageData)[i]) && Math.Abs(Values(live.CarDamageData)[i]-snapshot[i])<=.1f),
                "numeric_damage_increase_at_least_1_percentage_point;not_force_loss",-1,
                (live,utc)=>live.SourceTelemetryUtc==DateTime.MinValue || utc>=live.SourceTelemetryUtc && utc-live.SourceTelemetryUtc<=TimeSpan.FromSeconds(1),
                delivered=>{Array.Copy(snapshot,baseline,baseline.Length);foreach(int i in indices)jumped[i]=false;});
        }
    }
}
