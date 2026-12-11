using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CrewChiefV4.GameState;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Eine Kurve aus den Crew-Chief-Streckendaten (TrackLandmark), Distanzen in Metern ab Start/Ziel.</summary>
    public class CornerDefinition
    {
        public string Name;
        public float Start;
        public float End;
    }

    /// <summary>Messwerte einer Kurve in einer Runde.</summary>
    public class CornerPass
    {
        public float BrakePointBeforeEntryM = float.NaN;  // positiv = so viele Meter vor Kurveneingang gebremst
        public float MinSpeedKmh = float.NaN;
        public float ExitSpeedKmh = float.NaN;
        public float FullThrottleAfterEntryM = float.NaN;
        public float TimeS = float.NaN;                    // von 100 m vor bis 100 m nach der Kurve
        internal bool FullWindow;
        public int MinGear;                                // kleinster Vorwärtsgang in der Kurve, 0 = unbekannt
        public bool Complete { get { return !float.IsNaN(TimeS) && !float.IsNaN(MinSpeedKmh); } }
    }

    public class CornerLap
    {
        public int LapNumber;
        public float LapTime;
        public bool Valid;
        internal bool Green;
        public Dictionary<int, CornerPass> Corners = new Dictionary<int, CornerPass>();
    }

    /// <summary>
    /// Kurven-Coaching für Ben. Zeichnet pro Runde und Kurve Bremspunkt, Scheiteltempo, Ausgangstempo,
    /// Vollgaspunkt und Kurvenzeit auf und vergleicht die letzte Runde mit der eigenen Bestrunde.
    /// Grundlage sind nur Crew-Chief-Telemetrie (Position, Tempo, Pedale) und die Crew-Chief-Kurvendaten.
    /// Auflösung: ein Messpunkt pro Telemetrie-Tick, also je nach Tempo etwa 3 bis 8 Meter.
    /// </summary>
    public class CornerCoach
    {
        public const float WindowBeforeM = 250;   // so weit vor der Kurve wird nach dem Bremspunkt gesucht
        public const float TimingMarginM = 100;   // Kurvenzeit von 100 m davor bis 100 m danach
        public const float BrakeThreshold = 0.3f;
        public const float FullThrottle = 0.95f;
        public const int MaxLaps = 30;

        private readonly object sync = new object();
        private List<CornerDefinition> corners = new List<CornerDefinition>();
        private float trackLength;
        private readonly List<CornerLap> laps = new List<CornerLap>();
        private CornerLap currentLap = new CornerLap();
        private readonly Dictionary<int, CornerTracker> trackers = new Dictionary<int, CornerTracker>();
        private readonly Dictionary<int, int> lastHintLap = new Dictionary<int, int>();
        private readonly RadioVariantCursor improvementVariants = new RadioVariantCursor();
        private int trackRevision, validFollowLaps, lastFollowLap;
        private CoachingHint deliveredHint;
        private int watchedCorner = -1;
        private DateTime lastImprovement;

        internal sealed class CoachingHint
        {
            public int Revision, Corner, AfterLap;
            public string Name, Evidence;
            public float SegmentAverage, LapAverage;
        }
        private bool pedalsSeen;

        private class CarCornerState
        {
            public float PrevDist = -1;
            public int ActiveCorner = -1;
            public float EntryTime = -1;
            public float EntrySpeedMps;
            public readonly Dictionary<int, List<float[]>> Passes = new Dictionary<int, List<float[]>>();
        }

        public sealed class OpponentCornerHit
        {
            public string Name;
            public float OwnTimeS, RivalTimeS, OwnEntryKmh, RivalEntryKmh, OwnExitKmh, RivalExitKmh;
        }

        private readonly Dictionary<string, CarCornerState> carCorners = new Dictionary<string, CarCornerState>();

        private class CornerTracker
        {
            public CornerPass Pass = new CornerPass();
            public float EnterTime = float.NaN;
            public bool Braking;
            public float PrevBrake = 1f;   // beim Eintritt ins Fenster als "schon gebremst" werten
            public bool ApexPassed;
            public float LastRel = float.NaN;
        }

        public bool HasCorners { get { lock (sync) { return corners.Count > 0; } } }
        public bool PedalDataAvailable { get { return pedalsSeen; } }

        internal bool RadioBrakingWindow(float distance, float speed)
        {
            if (!(speed >= 30 && speed <= 120) || !(distance >= 0)) return false;
            lock (sync)
            {
                if (!(distance < trackLength)) return false;
                var last = laps.LastOrDefault(lap => lap.Valid);
                for (int index = 0; index < corners.Count; index++)
                {
                    var corner = corners[index];
                    float brake = corner.Start;
                    if (last != null && last.Corners.TryGetValue(index, out var pass) &&
                        pass.BrakePointBeforeEntryM >= 0 && pass.BrakePointBeforeEntryM <= WindowBeforeM)
                        brake -= pass.BrakePointBeforeEntryM;
                    float toBrake = (brake - distance + trackLength) % trackLength;
                    float fromBrake = (distance - brake + trackLength) % trackLength;
                    if (toBrake <= speed * 3.2f || fromBrake < CornerLength(corner) + (corner.Start - brake)) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 0.50 (Suzuka 06.12.): Nächster gelernter Bremspunkt vor Rob, der in <paramref name="minS"/>..<paramref name="maxS"/>
        /// Sekunden erreicht ist, und nur, wenn dort deutlich verzögert wird (Scheiteltempo unter 80 % des jetzigen Tempos).
        /// Ohne gültige gemessene Runde gibt es keinen Bremspunkt (nichts raten).
        /// </summary>
        internal bool BrakePointAhead(float distance, float speed, float minS, float maxS, out string name, out float metres)
        {
            name = null; metres = float.NaN;
            if (!(speed > 15) || !(distance >= 0)) return false;
            lock (sync)
            {
                if (!(trackLength > 0) || !(distance < trackLength)) return false;
                var last = laps.LastOrDefault(lap => lap.Valid);
                if (last == null) return false;
                float best = float.MaxValue;
                for (int index = 0; index < corners.Count; index++)
                {
                    if (!last.Corners.TryGetValue(index, out var pass) || !(pass.BrakePointBeforeEntryM >= 0) ||
                        pass.BrakePointBeforeEntryM > WindowBeforeM || !(pass.MinSpeedKmh > 0) || pass.MinSpeedKmh > speed * 3.6f * .8f) continue;
                    float brake = corners[index].Start - pass.BrakePointBeforeEntryM;
                    float ahead = Wrap(brake - distance);
                    if (ahead < 0) ahead += trackLength;
                    if (ahead < speed * minS || ahead > speed * maxS || ahead >= best) continue;
                    best = ahead; name = corners[index].Name;
                }
                if (best == float.MaxValue) return false;
                metres = best;
                return true;
            }
        }

        /// <summary>
        /// Kurve zu einer Streckenposition für die Fahrdynamik (Rob 17.11.2026). <paramref name="mode"/> 1 = Anbremsen: die Kurve,
        /// auf die Rob zufährt (bis 150 m vor dem Eingang); 2 = Herausbeschleunigen: die Kurve, aus der er kommt (bis 120 m nach
        /// dem Ausgang); 0 = die Kurve, in der er gerade ist, sonst die nächste. null ohne Kurvendaten oder auf einer langen Geraden.
        /// </summary>
        internal string CornerNameAt(float distance, int mode = 0)
        {
            lock (sync)
            {
                if (corners.Count == 0 || !(trackLength > 0) || distance < 0) return null;
                string best = null; float bestScore = float.MaxValue;
                foreach (var c in corners)
                {
                    float rel = Wrap(distance - c.Start), length = CornerLength(c);
                    float score;
                    if (mode == 1) score = rel >= -150 && rel <= length ? (rel <= 0 ? -rel : 1000 + rel) : float.MaxValue;
                    else if (mode == 2) score = rel >= 0 && rel <= length + 120 ? (rel <= length ? 0 : rel - length) : float.MaxValue;
                    else score = rel >= 0 && rel <= length ? 0 : rel < 0 && rel >= -150 ? -rel : rel > length && rel <= length + 120 ? rel - length : float.MaxValue;
                    if (score < bestScore) { bestScore = score; best = c.Name; }
                }
                return best;
            }
        }

        /// <summary>
        /// Laufende Kurvenmessungen verwerfen, ohne Runden und Kurven zu löschen – beim Wechsel der Datenquelle (schnelle
        /// Abtastung an/aus), weil sich dann die Zeitbasis ändert.
        /// </summary>
        internal void ResetTrackers() { lock (sync) trackers.Clear(); }

        /// <summary>Strecke setzen (bei neuer Session). Gerade Abschnitte werden ignoriert.</summary>
        public void SetTrack(IEnumerable<CornerDefinition> definitions, float length)
        {
            lock (sync)
            {
                corners = (definitions ?? Enumerable.Empty<CornerDefinition>())
                    .Where(c => c.Start >= 0 && c.End >= 0 && c.Start != c.End && (c.End > c.Start || (length > 0 && c.Start < length && c.End < length)))
                    .OrderBy(c => c.Start)
                    .Select((c, idx) => new CornerDefinition { Name = FriendlyName(c.Name, idx), Start = c.Start, End = c.End })
                    .ToList();
                trackLength = length;
                laps.Clear();
                trackers.Clear();
                carCorners.Clear();
                lastHintLap.Clear();
                trackRevision++;
                deliveredHint = null;
                watchedCorner = -1;
                currentLap = new CornerLap();
                pedalsSeen = false;
            }
        }

        /// <summary>Ein Telemetrie-Tick. Pedale 0..1 (0..100 wird umgerechnet), Tempo in m/s, Zeit = Session-Laufzeit in s.</summary>
        public void Tick(float distanceRoundTrack, float speedMs, float throttle, float brake, float sessionTime, bool inPit, int gear = 0)
        {
            lock (sync)
            {
                if (corners.Count == 0 || trackLength <= 0 || inPit || distanceRoundTrack < 0)
                {
                    return;
                }
                if (throttle > 1.5f) throttle /= 100f;
                if (brake > 1.5f) brake /= 100f;
                if (throttle > 0.01f || brake > 0.01f)
                {
                    pedalsSeen = true;
                }
                float kmh = speedMs * 3.6f;
                for (int i = 0; i < corners.Count; i++)
                {
                    var c = corners[i];
                    float length = CornerLength(c);
                    float rel = Wrap(distanceRoundTrack - c.Start);
                    if (rel < -WindowBeforeM || rel > length + TimingMarginM + 50)
                    {
                        trackers.Remove(i);
                        continue;
                    }
                    CornerTracker t;
                    if (!trackers.TryGetValue(i, out t))
                    {
                        t = new CornerTracker();
                        trackers[i] = t;
                    }
                    // Sprung rückwärts (Dreher, Reset): Messung verwerfen
                    if (!float.IsNaN(t.LastRel) && rel < t.LastRel - 20)
                    {
                        t = new CornerTracker();
                        trackers[i] = t;
                    }
                    float priorRel = t.LastRel;
                    t.LastRel = rel;

                    if (float.IsNaN(t.EnterTime) && rel >= -TimingMarginM)
                    {
                        t.EnterTime = sessionTime;
                        t.Pass.FullWindow = !float.IsNaN(priorRel) && priorRel < -TimingMarginM;
                    }
                    // nur ein neuer Tritt zählt, nicht Restbremsung aus der Kurve davor
                    if (brake >= BrakeThreshold && t.PrevBrake < BrakeThreshold && !t.Braking && float.IsNaN(t.Pass.BrakePointBeforeEntryM) && rel <= length / 2)
                    {
                        t.Pass.BrakePointBeforeEntryM = -rel;
                        t.Braking = true;
                    }
                    t.PrevBrake = brake;
                    if (rel >= 0 && rel <= length)
                    {
                        if (gear > 0 && (t.Pass.MinGear == 0 || gear < t.Pass.MinGear))
                        {
                            t.Pass.MinGear = gear;
                        }
                        if (float.IsNaN(t.Pass.MinSpeedKmh) || kmh < t.Pass.MinSpeedKmh)
                        {
                            t.Pass.MinSpeedKmh = kmh;
                        }
                        else if (kmh > t.Pass.MinSpeedKmh + 3)
                        {
                            t.ApexPassed = true;
                        }
                    }
                    if (t.ApexPassed && float.IsNaN(t.Pass.FullThrottleAfterEntryM) && throttle >= FullThrottle)
                    {
                        t.Pass.FullThrottleAfterEntryM = rel;
                    }
                    if (float.IsNaN(t.Pass.ExitSpeedKmh) && rel >= length)
                    {
                        t.Pass.ExitSpeedKmh = kmh;
                    }
                    if (rel >= length + TimingMarginM && float.IsNaN(t.Pass.TimeS))
                    {
                        if (!float.IsNaN(t.EnterTime) && sessionTime > t.EnterTime)
                        {
                            t.Pass.TimeS = sessionTime - t.EnterTime;
                            currentLap.Corners[i] = t.Pass;
                        }
                        trackers.Remove(i);
                    }
                }
            }
        }

        /// <summary>Rundenende: Messungen dieser Runde ablegen.</summary>
        public void CompleteLap(int lapNumber, float lapTime, bool valid, bool green = true)
        {
            lock (sync)
            {
                currentLap.LapNumber = lapNumber;
                currentLap.LapTime = lapTime;
                currentLap.Valid = valid && lapTime > 0;
                currentLap.Green = green;
                if (currentLap.Corners.Count > 0)
                {
                    laps.Add(currentLap);
                    if (laps.Count > MaxLaps)
                    {
                        laps.RemoveAt(0);
                    }
                }
                currentLap = new CornerLap();
            }
        }

        /// <summary>Ergebnis für das Werkzeug get_corner_analysis: letzte gültige Runde gegen die Bestrunde.</summary>
        public JObject Analyse()
        {
            lock (sync)
            {
                var o = new JObject();
                if (corners.Count == 0)
                {
                    o["verfuegbar"] = false;
                    o["grund"] = "Für diese Strecke hat Crew Chief keine Kurvendaten (Track Landmarks).";
                    return o;
                }
                var valid = laps.Where(l => l.Valid).ToList();
                if (valid.Count < 2)
                {
                    o["verfuegbar"] = false;
                    o["grund"] = "Noch zu wenige gültige, vollständig gemessene Runden (mindestens 2 nötig, bisher " + valid.Count + ").";
                    return o;
                }
                var best = valid.OrderBy(l => l.LapTime).First();
                var last = valid.Last();
                o["vergleich"] = last == best
                    ? "Letzte Runde ist die Bestrunde – Vergleich mit der zweitbesten gültigen Runde"
                    : "Letzte gültige Runde " + last.LapNumber + " gegen Bestrunde " + best.LapNumber;
                if (last == best)
                {
                    best = valid.Where(l => l != last).OrderBy(l => l.LapTime).First();
                }
                o["bestrunde_s"] = Math.Round(best.LapTime, 3);
                o["letzte_runde_s"] = Math.Round(last.LapTime, 3);
                o["pedaldaten"] = pedalsSeen;
                o["aufloesung"] = "ein Messpunkt pro Telemetrie-Tick, Meterangaben auf etwa ±5 m genau";
                o["vorzeichen"] = "zeit_s positiv = letzte Runde langsamer; bremspunkt_m positiv = früher gebremst als in der Bestrunde";
                var list = new JArray();
                foreach (var pair in Compare(last, best).OrderByDescending(p => p.TimeLossS))
                {
                    var c = new JObject
                    {
                        ["kurve"] = pair.Name,
                        ["zeit_s"] = Math.Round(pair.TimeLossS, 2),
                    };
                    if (!float.IsNaN(pair.BrakeEarlierM)) c["bremspunkt_m"] = Math.Round(pair.BrakeEarlierM);
                    if (!float.IsNaN(pair.MinSpeedDeltaKmh)) c["scheitel_kmh"] = Math.Round(pair.MinSpeedDeltaKmh, 1);
                    if (!float.IsNaN(pair.ExitSpeedDeltaKmh)) c["ausgang_kmh"] = Math.Round(pair.ExitSpeedDeltaKmh, 1);
                    if (!float.IsNaN(pair.ThrottleLaterM)) c["vollgas_spaeter_m"] = Math.Round(pair.ThrottleLaterM);
                    if (pair.Gear > 0) c["gang"] = pair.Gear;
                    if (pair.Gear > 0 && pair.BestGear > 0 && pair.Gear != pair.BestGear) c["gang_bestrunde"] = pair.BestGear;
                    list.Add(c);
                }
                o["kurven"] = list;
                o["hinweis"] = "scheitel_kmh/ausgang_kmh negativ = langsamer als in der Bestrunde; vollgas_spaeter_m positiv = später voll aufs Gas; " +
                    "gang = kleinster Gang in der Kurve, gang_bestrunde nur wenn er in der Bestrunde anders war";
                return o;
            }
        }

        /// <summary>
        /// Für proaktive Hinweise: eine Kurve, in der die letzten zwei gültigen Runden jeweils deutlich Zeit gegenüber
        /// der Bestrunde verloren haben. Pro Kurve höchstens alle 5 Runden. null = nichts Auffälliges.
        /// </summary>
        public string FindConsistentLoss(float minLossS = 0.2f) => FindCoachingHint(minLossS)?.Evidence;

        internal CoachingHint FindCoachingHint(float minLossS = 0.2f)
        {
            lock (sync)
            {
                var valid = laps.Where(l => l.Valid && l.Green).ToList();
                if (valid.Count < 3)
                {
                    return null;
                }
                var best = valid.OrderBy(l => l.LapTime).First();
                var recent = valid.Skip(valid.Count - 2).ToList();
                if (recent.Contains(best))
                {
                    return null;
                }
                var first = Compare(recent[0], best).ToDictionary(p => p.Index);
                foreach (var p in Compare(recent[1], best).OrderByDescending(x => x.TimeLossS))
                {
                    CornerDelta earlier;
                    int lastHint;
                    if (p.TimeLossS < minLossS || !first.TryGetValue(p.Index, out earlier) || earlier.TimeLossS < minLossS)
                    {
                        continue;
                    }
                    if (lastHintLap.TryGetValue(p.Index, out lastHint) && recent[1].LapNumber - lastHint < 5)
                    {
                        continue;
                    }
                    var corner = corners[p.Index];
                    if (!recent.All(l => l.Corners[p.Index].FullWindow) ||
                        corner.End < corner.Start || corner.Start < TimingMarginM || corner.End + TimingMarginM >= trackLength) continue;
                    lastHintLap[p.Index] = recent[1].LapNumber;
                    var de = CultureInfo.GetCultureInfo("de-DE");
                    string text = p.Name + ": in den letzten zwei Runden jeweils " + earlier.TimeLossS.ToString("0.00", de) + " und " +
                        p.TimeLossS.ToString("0.00", de) + " Sekunden langsamer als in der Bestrunde";
                    if (!float.IsNaN(p.BrakeEarlierM) && Math.Abs(p.BrakeEarlierM) >= 8)
                    {
                        text += ", Bremspunkt " + Math.Abs(Math.Round(p.BrakeEarlierM)) + " m " + (p.BrakeEarlierM > 0 ? "früher" : "später");
                    }
                    if (!float.IsNaN(p.MinSpeedDeltaKmh) && Math.Abs(p.MinSpeedDeltaKmh) >= 3)
                    {
                        text += ", Scheiteltempo " + p.MinSpeedDeltaKmh.ToString("+0;-0", de) + " km/h";
                    }
                    if (!float.IsNaN(p.ExitSpeedDeltaKmh) && Math.Abs(p.ExitSpeedDeltaKmh) >= 3)
                    {
                        text += ", Ausgangstempo " + p.ExitSpeedDeltaKmh.ToString("+0;-0", de) + " km/h";
                    }
                    if (!float.IsNaN(p.ThrottleLaterM) && Math.Abs(p.ThrottleLaterM) >= 10)
                    {
                        text += ", Vollgas " + Math.Abs(Math.Round(p.ThrottleLaterM)) + " m " + (p.ThrottleLaterM > 0 ? "später" : "früher");
                    }
                    if (p.Gear > 0 && p.BestGear > 0 && p.Gear != p.BestGear)
                    {
                        text += ", im Scheitel " + p.Gear + ". Gang statt " + p.BestGear + ". Gang wie in der Bestrunde";
                    }
                    return new CoachingHint { Revision=trackRevision, Corner=p.Index, AfterLap=recent[1].LapNumber, Name=p.Name,
                        Evidence=text + ".", SegmentAverage=recent.Average(l=>l.Corners[p.Index].TimeS),
                        LapAverage=recent.Average(l=>l.LapTime) };
                }
                return null;
            }
        }

        internal void RememberDeliveredHint(CoachingHint hint)
        {
            lock (sync)
            {
                if (hint.Revision != trackRevision) return;
                deliveredHint = hint;
                validFollowLaps = 0;
                lastFollowLap = hint.AfterLap;
            }
        }

        internal ObservedRaceCall TakeImprovement(GameStateData current, LapRecord record, DateTime now)
        {
            lock (sync)
            {
                var hint = deliveredHint;
                var session = current.SessionData;
                int completed = session.CompletedLaps;
                if (hint == null || completed <= lastFollowLap || record == null ||
                    record.LapNumber != completed || !record.Valid || !record.Green || record.InPitLap) return null;
                lastFollowLap = completed;
                var lap = laps.LastOrDefault();
                validFollowLaps++;
                CornerPass pass = null;
                bool improved = lap != null && lap.LapNumber == completed && lap.Valid && lap.Green &&
                    lap.Corners.TryGetValue(hint.Corner, out pass) && pass.Complete && pass.FullWindow &&
                    pass.TimeS > 0 && hint.SegmentAverage - pass.TimeS >= .15f && lap.LapTime <= hint.LapAverage + .5f;
                if (validFollowLaps >= 3 || improved) deliveredHint = null;
                if (!improved || now - lastImprovement < TimeSpan.FromMinutes(10) || !CanFollow(current) || session.SectorNumber <= 0)
                    return null;
                lastImprovement = now;
                int sector = session.SectorNumber;
                const string group = "corner-improvement";
                var catalog = RadioPhraseCatalog.Current;
                int index = improvementVariants.Select(group, catalog.Count(group));
                string gain = GermanRadioText.Interval(hint.SegmentAverage - pass.TimeS);
                var call = new ObservedRaceCall { Topic=group, Text=catalog.Format(group,index,hint.Name,gain),
                    Evidence="same_corner_gain_vs_two_pre_hint_laps", Member=TeamMember.Mik, Priority=3, Position=-1,
                    SessionId=session.SessionId, SessionType=session.SessionType, CompletedLaps=completed,
                    DetectedUtc=now, ExpiresUtc=now.AddSeconds(10),
                    AdditionalValidity=live=>CanFollow(live) && live.SessionData.PreviousLapWasValid &&
                        live.SessionData.SectorNumber==sector && System.Threading.Volatile.Read(ref trackRevision)==hint.Revision };
                call.BindVariant(improvementVariants,group,index);
                return call;
            }
        }

        internal static bool CanFollow(GameStateData live) => live.SessionData.SessionPhase == SessionPhase.Green &&
            live.SessionData.CurrentLapIsValid && !live.FlagData.isLocalYellow && !live.PitData.InPitlane &&
            !live.PitData.OnInLap && !live.PitData.OnOutLap;

        private class CornerDelta
        {
            public int Index;
            public string Name;
            public float TimeLossS;
            public float BrakeEarlierM = float.NaN;
            public float MinSpeedDeltaKmh = float.NaN;
            public float ExitSpeedDeltaKmh = float.NaN;
            public float ThrottleLaterM = float.NaN;
            public int Gear;
            public int BestGear;
        }

        private IEnumerable<CornerDelta> Compare(CornerLap lap, CornerLap reference)
        {
            foreach (var pair in lap.Corners)
            {
                CornerPass refPass;
                if (!pair.Value.Complete || !reference.Corners.TryGetValue(pair.Key, out refPass) || !refPass.Complete)
                {
                    continue;
                }
                var p = pair.Value;
                yield return new CornerDelta
                {
                    Index = pair.Key,
                    Name = corners[pair.Key].Name,
                    TimeLossS = p.TimeS - refPass.TimeS,
                    BrakeEarlierM = p.BrakePointBeforeEntryM - refPass.BrakePointBeforeEntryM,
                    MinSpeedDeltaKmh = p.MinSpeedKmh - refPass.MinSpeedKmh,
                    ExitSpeedDeltaKmh = p.ExitSpeedKmh - refPass.ExitSpeedKmh,
                    ThrottleLaterM = p.FullThrottleAfterEntryM - refPass.FullThrottleAfterEntryM,
                    Gear = p.MinGear,
                    BestGear = refPass.MinGear,
                };
            }
        }

        private float Wrap(float delta)
        {
            if (delta > trackLength / 2) return delta - trackLength;
            if (delta < -trackLength / 2) return delta + trackLength;
            return delta;
        }

        private float CornerLength(CornerDefinition c)
        {
            return c.End >= c.Start ? c.End - c.Start : trackLength - c.Start + c.End;
        }

        private bool CrossedForward(float prevDist, float dist, float target, out float overshoot)
        {
            float relPrev = Wrap(prevDist - target);
            overshoot = Wrap(dist - target);
            return relPrev < 0 && overshoot >= 0 && overshoot < 25f;
        }

        private static readonly Regex turnPattern = new Regex(@"^(turn|t|corner|kurve|curva)[_ ]?(\d+)$", RegexOptions.IgnoreCase);

        /// <summary>Crew-Chief-Kurvennamen ("turn6", "la_source") funktauglich machen.</summary>
        public static string FriendlyName(string raw, int index)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return RadioLanguage.Get("corner_coach.turn") + (index + 1);
            }
            var m = turnPattern.Match(raw.Trim());
            if (m.Success)
            {
                return RadioLanguage.Get("corner_coach.turn") + int.Parse(m.Groups[2].Value);
            }
            var words = raw.Replace('_', ' ').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" ", words.Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
        }

        public string WatchCorner(string query, out List<string> available)
        {
            lock (sync)
            {
                available = corners.Select(c => c.Name).ToList();
                if (corners.Count == 0 || string.IsNullOrWhiteSpace(query)) return null;
                string q = query.Trim();
                int idx = corners.FindIndex(c => string.Equals(c.Name, q, StringComparison.OrdinalIgnoreCase));
                if (idx < 0)
                    idx = corners.FindIndex(c => c.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                if (idx < 0)
                {
                    var m = Regex.Match(q, @"\d+");
                    if (m.Success && int.TryParse(m.Value, out int num) && num >= 1)
                    {
                        idx = corners.FindIndex(c => Regex.IsMatch(c.Name, @"\b" + num + @"\b"));
                        if (idx < 0 && num <= corners.Count) idx = num - 1;
                    }
                }
                if (idx < 0) return null;
                watchedCorner = idx;
                return FriendlyName(corners[idx].Name, idx);
            }
        }

        public string TakeWatchedCornerCallout(float distanceRoundTrack, bool inPit)
        {
            lock (sync)
            {
                if (watchedCorner < 0 || watchedCorner >= corners.Count || inPit || !(trackLength > 0) || distanceRoundTrack < 0)
                    return null;
                var c = corners[watchedCorner];
                float length = c.End >= c.Start ? c.End - c.Start : trackLength - c.Start + c.End;
                float rel = Wrap(distanceRoundTrack - c.Start);
                if (rel >= -60f && rel <= length)
                {
                    int idx = watchedCorner;
                    watchedCorner = -1;
                    return FriendlyName(c.Name, idx);
                }
                return null;
            }
        }

        /// <summary>Erfasst Kurvenzeiten und Ein-/Ausgangstempo für Spieler und Gegner anhand der geladenen oder erkannten Kurven.</summary>
        public void SampleCarsForOpponentComparison(GameStateData gs)
        {
            if (gs == null || gs.SessionData.SessionRunningTime < 30) return;
            float time = gs.SessionData.SessionRunningTime;
            lock (sync)
            {
                if (corners.Count == 0 || !(trackLength > 0)) return;
                UpdateCarCorner("__player__", gs.PositionAndMotionData.DistanceRoundTrack, gs.PositionAndMotionData.CarSpeed, gs.PitData.InPitlane, time);
                if (gs.OpponentData == null) return;
                foreach (var pair in gs.OpponentData)
                {
                    var op = pair.Value;
                    if (op == null || !op.IsActive) continue;
                    UpdateCarCorner(pair.Key, op.DistanceRoundTrack, op.Speed, op.InPits, time);
                }
            }
        }

        private void UpdateCarCorner(string key, float dist, float speed, bool inPit, float time)
        {
            CarCornerState state;
            if (!carCorners.TryGetValue(key, out state))
            {
                state = new CarCornerState();
                carCorners[key] = state;
            }
            if (inPit || dist < 0 || dist > trackLength || speed <= 1f)
            {
                state.ActiveCorner = -1;
                state.PrevDist = dist;
                return;
            }
            if (state.PrevDist < 0 || Math.Abs(Wrap(dist - state.PrevDist)) > 250f)
            {
                state.ActiveCorner = -1;
                state.PrevDist = dist;
                return;
            }
            float step = Wrap(dist - state.PrevDist);
            if (state.ActiveCorner < 0)
            {
                if (step > 0)
                {
                    for (int i = 0; i < corners.Count; i++)
                    {
                        float overshoot;
                        if (CrossedForward(state.PrevDist, dist, corners[i].Start, out overshoot))
                        {
                            float error = speed < 120f ? overshoot / speed : 0f;
                            state.ActiveCorner = i;
                            state.EntryTime = time - error;
                            state.EntrySpeedMps = speed;
                            break;
                        }
                    }
                }
            }
            else
            {
                var c = corners[state.ActiveCorner];
                float overshoot;
                if (step > 0 && CrossedForward(state.PrevDist, dist, c.End, out overshoot))
                {
                    float error = speed < 120f ? overshoot / speed : 0f;
                    float duration = (time - error) - state.EntryTime;
                    if (duration > 0.2f && duration < 60f)
                    {
                        List<float[]> list;
                        if (!state.Passes.TryGetValue(state.ActiveCorner, out list))
                        {
                            list = new List<float[]>();
                            state.Passes[state.ActiveCorner] = list;
                        }
                        list.Insert(0, new float[] { duration, state.EntrySpeedMps, speed });
                        if (list.Count > 5) list.RemoveAt(list.Count - 1);
                    }
                    state.ActiveCorner = -1;
                }
                else
                {
                    float rel = Wrap(dist - c.Start);
                    if (rel < 0 || rel > CornerLength(c) + 25f)
                    {
                        state.ActiveCorner = -1;
                    }
                }
            }
            state.PrevDist = dist;
        }

        public bool TryGetOpponentComparison(string opponentKey, out OpponentCornerHit faster, out OpponentCornerHit slower)
        {
            faster = null;
            slower = null;
            if (string.IsNullOrEmpty(opponentKey)) return false;
            lock (sync)
            {
                CarCornerState own, rival;
                if (corners.Count == 0 || !carCorners.TryGetValue("__player__", out own) || !carCorners.TryGetValue(opponentKey, out rival))
                    return false;
                float bestFasterRel = 0.03f, bestSlowerRel = 0.03f;
                for (int i = 0; i < corners.Count; i++)
                {
                    List<float[]> ownPasses, rivalPasses;
                    if (!own.Passes.TryGetValue(i, out ownPasses) || ownPasses.Count < 2 ||
                        !rival.Passes.TryGetValue(i, out rivalPasses) || rivalPasses.Count < 2)
                        continue;
                    float[] ownBest = BestPass(ownPasses), rivalBest = BestPass(rivalPasses);
                    if (ownBest == null || rivalBest == null || ownBest[0] <= 0 || rivalBest[0] <= 0) continue;
                    float fasterRel = (rivalBest[0] - ownBest[0]) / ownBest[0];
                    if (fasterRel >= bestFasterRel)
                    {
                        bestFasterRel = fasterRel;
                        faster = MakeHit(corners[i].Name, ownBest, rivalBest);
                    }
                    float slowerRel = (ownBest[0] - rivalBest[0]) / ownBest[0];
                    if (slowerRel >= bestSlowerRel)
                    {
                        bestSlowerRel = slowerRel;
                        slower = MakeHit(corners[i].Name, ownBest, rivalBest);
                    }
                }
                return faster != null || slower != null;
            }
        }

        private static float[] BestPass(List<float[]> passes)
        {
            float[] best = null;
            foreach (var p in passes)
                if (best == null || p[0] < best[0]) best = p;
            return best;
        }

        private static OpponentCornerHit MakeHit(string name, float[] ownBest, float[] rivalBest)
        {
            return new OpponentCornerHit
            {
                Name = name,
                OwnTimeS = ownBest[0],
                RivalTimeS = rivalBest[0],
                OwnEntryKmh = ownBest[1] * 3.6f,
                RivalEntryKmh = rivalBest[1] * 3.6f,
                OwnExitKmh = ownBest[2] * 3.6f,
                RivalExitKmh = rivalBest[2] * 3.6f,
            };
        }
    }

    /// <summary>
    /// Für Strecken ohne hinterlegte Kurven (Crew-Chief-Landmarken): eine Runde Tempo mitschreiben und die Kurven
    /// als deutliche Tempo-Täler erkennen. Grob, aber genug für Bremspunkt, Kurventempo und Zeitvergleich.
    /// </summary>
    public class CornerDetector
    {
        public const float BinM = 10f;
        public const float MinDropKmh = 20f;
        public const float MinDropRatio = 0.12f;

        private float[] minSpeed;
        private float length;

        public void Reset(float trackLength)
        {
            length = trackLength;
            minSpeed = trackLength > 500 ? Enumerable.Repeat(float.NaN, (int)(trackLength / BinM) + 1).ToArray() : null;
        }

        public void Add(float distanceRoundTrack, float kmh)
        {
            if (minSpeed == null || distanceRoundTrack < 0 || distanceRoundTrack >= length)
            {
                return;
            }
            int i = (int)(distanceRoundTrack / BinM);
            if (float.IsNaN(minSpeed[i]) || kmh < minSpeed[i])
            {
                minSpeed[i] = kmh;
            }
        }

        /// <summary>Anteil der Strecke mit Messwerten (0..1).</summary>
        public float Coverage
        {
            get { return minSpeed == null ? 0 : minSpeed.Count(v => !float.IsNaN(v)) / (float)minSpeed.Length; }
        }

        public List<CornerDefinition> Detect()
        {
            var result = new List<CornerDefinition>();
            if (minSpeed == null || Coverage < 0.9f)
            {
                return result;
            }
            int n = minSpeed.Length;
            // Lücken mit dem letzten Wert füllen, dann über ±20 m glätten
            var raw = (float[])minSpeed.Clone();
            float last = raw.FirstOrDefault(x => !float.IsNaN(x));
            for (int i = 0; i < n; i++)
            {
                if (float.IsNaN(raw[i])) raw[i] = last; else last = raw[i];
            }
            var v = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sum = 0;
                for (int k = -2; k <= 2; k++) sum += raw[(i + k + n) % n];
                v[i] = sum / 5;
            }
            var apexes = new List<int>();
            for (int i = 0; i < n; i++)
            {
                bool lowest = true;
                float before = 0;
                for (int k = 1; k <= 40 && lowest; k++)  // 100 m Umgebung muss höher sein, 400 m davor das Maximum suchen
                {
                    if (k <= 10 && (v[(i + k) % n] < v[i] || v[(i - k + n) % n] < v[i])) lowest = false;
                    before = Math.Max(before, v[(i - k + n) % n]);
                }
                float drop = before - v[i];
                if (lowest && drop >= MinDropKmh && drop >= before * MinDropRatio)
                {
                    if (apexes.Count > 0 && i - apexes[apexes.Count - 1] < 15)
                    {
                        if (v[i] < v[apexes[apexes.Count - 1]]) apexes[apexes.Count - 1] = i;
                        continue;
                    }
                    apexes.Add(i);
                }
            }
            foreach (int a in apexes)
            {
                float start = (a - 5) * BinM, end = (a + 5) * BinM;
                if (start < 0 || end > length)
                {
                    continue; // Kurve direkt über Start/Ziel: auslassen statt falsch messen
                }
                result.Add(new CornerDefinition { Name = CornerCoach.FriendlyName(null, result.Count), Start = start, End = end });
            }
            return result;
        }
    }
}
