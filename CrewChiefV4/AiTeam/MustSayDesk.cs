using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.AiTeam.Hazards;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Pflichtansagen nach Rang: Das Höchste kommt zuerst.</summary>
    internal enum Duty { None = 0, OwnLap, FieldPit, FieldOut, OwnPlace, LapsLeft, RaceControl, OwnEnd, Start }

    /// <summary>
    /// 0.55: die eine Stelle für alles, was Rob hören muss. Bis 0.54.4 lief eine Meldung einmal durch etwa zwanzig Prüfungen, und wer sie verwarf,
    /// wusste nicht, dass Rob sie nie gehört hat (47 Rennen seit 18.11.: 41 % der Platzwechsel kamen nie an). Hier bleibt eine Pflichtansage stehen,
    /// bis Rob sie gehört hat (zu Ende oder zu 70 % gespielt) oder bis sie nicht mehr stimmt. Funk belegt, Auto daneben oder abgeschnitten heißt
    /// warten, nicht verwerfen. Was überholt ist, entfällt; nachgereicht wird nur, was jetzt noch stimmt, und dann kurz.
    /// </summary>
    internal sealed class MustSayDesk
    {
        /// <summary>So alt darf der ausführliche Satz beim Losfunken höchstens sein, danach kommt die Kurzform.</summary>
        internal static readonly TimeSpan RichFor = TimeSpan.FromSeconds(6);
        /// <summary>So lange hält eine wartende Pflichtansage nachrangigen Funk zurück.</summary>
        internal static readonly TimeSpan FirstFor = TimeSpan.FromSeconds(8);
        /// <summary>So lange nach dem Abbruch darf eine Pflichtansage noch einmal kommen, solange sie stimmt.</summary>
        internal static readonly TimeSpan RepeatLife = TimeSpan.FromSeconds(20);
        internal static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1.5), RetryAfter = TimeSpan.FromMilliseconds(400);
        internal const int MaxRepeats = 3;

        private readonly object gate = new object();
        private readonly List<ObservedRaceCall> waiting = new List<ObservedRaceCall>();
        private DateTime lastStarted = DateTime.MinValue;

        /// <summary>Hat Rob diesen Platz seit der angegebenen Zeit schon gehört, egal von wem?</summary>
        internal Func<int, DateTime, bool> PlaceHeardSince;
        /// <summary>Die Ansage läuft am Funk (vom Telemetrie-Thread gemeldet).</summary>
        internal Action<ObservedRaceCall> Started;

        internal static Duty Rank(string topic)
        {
            switch (topic)
            {
                case "race-start": return Duty.Start;
                case "race-retired": case "race-disqualified": return Duty.OwnEnd;
                case "warning-penalty": case "warning-flag-5": case "warning-flag-6": case "warning-flag-7": return Duty.RaceControl;
                case "race-end": return Duty.LapsLeft;
                case "position": case "position-loss": return Duty.OwnPlace;
                case "field-retired": case "field-left": case "field-dq": return Duty.FieldOut;
                case "field-pit": case "field-pit-exit": return Duty.FieldPit;
                case "own-lap": return Duty.OwnLap;
                default: return (topic ?? "").StartsWith("warning-rc-pen", StringComparison.Ordinal) ? Duty.RaceControl : Duty.None;
            }
        }

        /// <summary>
        /// Gelten für diese Ansage nur noch Wahrheit, Spotter, Gefahr und Rob selbst (nicht Gedächtnis, Rennkopf, Rangfolge, Kostenbremse)?
        /// Start, Flaggen und Strafen haben eigene schnelle Wege und kommen erst nach einem Abbruch hierher.
        /// </summary>
        internal static bool MustSay(ObservedRaceCall call) => call != null && call.SessionType == SessionType.Race &&
            (call.Repeats > 0 || MustSay(call.Topic));
        internal static bool MustSay(string topic)
        {
            var duty = Rank(topic);
            return duty == Duty.OwnEnd || duty == Duty.LapsLeft || duty == Duty.OwnPlace || duty == Duty.FieldOut || duty == Duty.FieldPit;
        }

        /// <summary>Funkregie für Pflichtansagen: In der Startphase wartet, was nicht zum Nötigsten gehört, statt zu entfallen.</summary>
        internal static RadioVerdict Decide(ObservedRaceCall call, RadioSituation situation, out string reason)
        {
            if (Rank(call.Topic) == Duty.OwnEnd) situation.StartPhase = false;
            var verdict = RadioDirectorPolicy.Decide(call.Topic, situation, out reason);
            return verdict == RadioVerdict.Drop && !situation.PlayerOut && MustSay(call) ? RadioVerdict.Hold : verdict;
        }

        /// <summary>Neue Pflichtansage. Ein neuer Platz ersetzt den alten, eine neue Restrunde die vorige.</summary>
        internal void Offer(ObservedRaceCall call, DateTime now)
        {
            if (call == null) return;
            var duty = Rank(call.Topic);
            lock (gate)
            {
                if (waiting.Contains(call)) return;
                if (duty == Duty.OwnPlace || duty == Duty.LapsLeft) RemoveWhere(c => Rank(c.Topic) == duty, "superseded_by:" + call.EventId);
                call.WaitsSinceUtc = now;
                waiting.Add(call);
            }
        }

        /// <summary>Rob kennt den Platz oder fährt nicht mehr um ihn: wartende Platzmeldungen entfallen.</summary>
        internal void DropPlace(string reason) { lock (gate) RemoveWhere(c => Rank(c.Topic) == Duty.OwnPlace, reason); }

        internal bool PlaceWaiting(GameStateData gs, DateTime now)
        {
            lock (gate) return waiting.Any(c => c.StatedPosition > 0 && c.DeliveryStartedUtc == DateTime.MinValue && c.IsValid(gs, now));
        }

        internal bool Any(Func<ObservedRaceCall, bool> match) { lock (gate) return waiting.Any(match); }
        internal int Count { get { lock (gate) return waiting.Count; } }

        /// <summary>
        /// Eine Pflichtansage wartet und stimmt noch: Nachrangiges fängt jetzt nicht an. Gefahren, Pflichtmeldungen, der Zweikampf selbst, Start,
        /// Startfazit und Ziel warten nicht.
        /// </summary>
        internal bool GoesFirst(string topic, GameStateData gs, DateTime now)
        {
            var rank = RadioDirectorPolicy.Classify(topic);
            if (Rank(topic) != Duty.None || ActiveRaceObserver.FightFirst(topic) || RadioPlayback.Protected(topic) || topic == "start-verdict" ||
                rank == RadioRank.Safety || rank == RadioRank.Mandatory) return false;
            lock (gate) return waiting.Any(c => c.DeliveryStartedUtc == DateTime.MinValue && now - c.WaitsSinceUtc <= FirstFor && c.IsValid(gs, now));
        }

        /// <param name="blocked">Auto daneben oder eine Ansage wird gerade erzeugt: warten.</param>
        /// <param name="driverAsks">Rob fragt gerade: Nur sein eigenes Ende, Strafen und die letzten Runden gehen dazwischen.</param>
        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool blocked, bool driverAsks = false)
        {
            lock (gate)
            {
                foreach (var call in waiting.ToArray())
                {
                    if (call.DeliveryStartedUtc != DateTime.MinValue)
                    {
                        if (!call.ConsumedOnly && call.DeliveryStartedUtc > lastStarted) lastStarted = call.DeliveryStartedUtc;
                        waiting.Remove(call);
                        Started?.Invoke(call);
                    }
                    // 0.56 (Daytona 26.12.): Platz 2 kam 11 s spät – örtliches Gelb nahm dem Satz das Lob („abgehakt“) und damit gleich die ganze
                    // Ansage. Der Platz stimmt weiter: Er bleibt, nur ohne Wertung.
                    else if (!call.IsValid(gs, now) && Rank(call.Topic) == Duty.OwnPlace && call.IsValid(gs, now, true))
                    {
                        if (!call.IsReserved && call.PlaceOnly(gs))
                            LiveDiagnostics.Decision(call.Topic, "shortened", "manoeuvre_not_confirmed_place_stands", call.Text, call.EventId);
                    }
                    else if (!call.IsValid(gs, now))
                        RemoveWhere(c => ReferenceEquals(c, call), now > call.ExpiresUtc ? "expired" : call.DeliveryFailed ? "delivery_attempts_exhausted" :
                            call.Position > 0 && gs?.SessionData.ClassPosition != call.Position ? "position_changed" : "race_facts_changed");
                    else if (!call.IsReserved && Rank(call.Topic) == Duty.OwnPlace && PlaceHeardSince?.Invoke(call.StatedPosition, call.DetectedUtc) == true)
                        RemoveWhere(c => ReferenceEquals(c, call), "place_already_heard");
                }
                if (blocked || now - lastStarted < Spacing) return null;
                foreach (var call in waiting.OrderByDescending(c => Rank(c.Topic)).ThenBy(c => c.DetectedUtc))
                {
                    if (!call.CanReserve(now) || driverAsks && Rank(call.Topic) < Duty.LapsLeft) continue;
                    if (now - call.DetectedUtc > RichFor) call.UseShort(gs);
                    if (!call.TryReserve(now)) continue;
                    LiveDiagnostics.Decision(call.Topic, "selected", "must_say;" + call.Evidence, call.Text, call.EventId);
                    return call;
                }
                return null;
            }
        }

        /// <summary>
        /// Wie die Ansage wirklich zu hören war (vom Audio-Thread). Abgeschnitten heißt nicht gesagt: Sie kommt gleich noch einmal, wo es geht in
        /// der Kurzform, höchstens <see cref="MaxRepeats"/>-mal und nur, solange sie stimmt.
        /// </summary>
        internal void Outcome(ObservedRaceCall call, PlaybackOutcome outcome, DateTime now)
        {
            if (call == null || outcome.State != AudioState.Interrupted || outcome.Heard || call.Repeats >= MaxRepeats) return;
            var duty = Rank(call.Topic);
            if (duty == Duty.None) return;
            // RaceRoom Silverstone 04.12.: „Grün, los geht's!“ kam 4 s nach dem Start. Ein Startruf kommt nur kurz nach Grün wieder.
            var until = duty == Duty.Start ? call.DetectedUtc + RaceSituationWatch.StartCallLife : now + RepeatLife;
            if (now > until) return;
            var again = call.Again(until, RadioPlayback.ShortForm(call.Topic, call.LapsRemaining), outcome.PlayedSeconds);
            lock (gate)
            {
                if (duty == Duty.OwnPlace && waiting.Any(c => Rank(c.Topic) == Duty.OwnPlace && !ReferenceEquals(c, call))) return; // schon ein neuerer Platz
                again.WaitsSinceUtc = now;
                waiting.Add(again);
            }
            LiveDiagnostics.Decision(again.Topic, "detected", again.Evidence, again.Text, again.EventId);
        }

        /// <summary>
        /// Neue Session oder Zeitsprung. Nur das eigene Ende bleibt stehen: RaceRoom Zandvoort 25.12. wechselte 0,1 s nach Robs Aufgabe die Session,
        /// und „du hast aufgegeben, die richtige Entscheidung“ kam nie.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
            {
                waiting.RemoveAll(c => Rank(c.Topic) != Duty.OwnEnd || c.DeliveryStartedUtc != DateTime.MinValue);
                foreach (var c in waiting) c.SurvivesSession = true;
                lastStarted = DateTime.MinValue;
            }
        }

        private void RemoveWhere(Func<ObservedRaceCall, bool> match, string reason)
        {
            foreach (var call in waiting.Where(match).ToArray())
            {
                if (call.DeliveryStartedUtc == DateTime.MinValue) LiveDiagnostics.Decision(call.Topic, "suppressed", reason, call.Evidence, call.EventId);
                waiting.Remove(call);
            }
        }
    }
}
