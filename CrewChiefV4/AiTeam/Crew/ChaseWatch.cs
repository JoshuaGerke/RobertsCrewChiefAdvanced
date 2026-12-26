using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// 0.56 (RaceRoom Daytona 26.12.): Fünf Minuten jagte Rob den Führenden mit 3,4 bis 4,1 s Abstand und hörte davon unaufgefordert einen
    /// einzigen Abstand; danach führte er fünf Minuten mit einem Gegner im Heck, und Ben schwieg bis zu 80 s. Der Abstandstrend braucht vier
    /// Runden mit demselben Gegner, der Tempovergleich gültige Runden, der eingestellte Bericht kommt alle zwei Minuten.
    /// Hier verfolgt Ben beide Nachbarn laufend: Er meldet sich, wenn sich der Abstand gegenüber dem zuletzt gesagten wirklich verändert hat,
    /// wenn der Gegner plötzlich Zeit verliert, wenn Rob in Reichweite kommt, und etwa einmal je Runde mit einer Einordnung (Hochrechnung,
    /// nötiges Tempo, stärkster Sektor). Gemessen wird am selben Streckenpunkt, sonst pendelt der Abstand in jeder Kurve.
    /// </summary>
    internal enum ChaseKind { FrontIntro, FrontSwap, FrontCloser, FrontAway, FrontSlip, FrontRange, FrontStable, FrontDuel, RearCloser, RearHeld, RearFree }

    internal struct ChaseCar { public string Id, Name; public float Gap; public int Place, StrongSector; public bool Seen => Id != null && Gap > .04f; }

    /// <summary>Was die Verfolgung aus einem Telemetriebild braucht.</summary>
    internal struct ChaseView
    {
        public int SessionId, Place, LapsLeft;
        public double Progress, TrackLength, SilentSeconds;
        public bool LastLap, TalkedEnough;
        /// <summary>Örtliches Gelb. In Daytona stand es 45 % der Rennzeit: Die Abstände laufen weiter, nur der Aufruf zum Angriff wartet.</summary>
        public bool Yellow;
        /// <summary>Der Wagen zwei Plätze vor Rob: Tauschen die beiden vorn, ist das für Rob die Nachricht.</summary>
        public string SecondAheadId;
        public ChaseCar Front, Rear;
    }

    internal sealed class ChaseWatch
    {
        internal const string FrontTopic = "chase-front", RearTopic = "chase-rear";
        internal const float FrontWindow = 6f, RearWindow = 3f, Reach = 1f;
        internal static bool Topic(string topic) => topic == FrontTopic || topic == RearTopic;

        private struct Sample { public DateTime Utc; public double Progress; public float Gap; }
        private sealed class Side
        {
            public string Id, Name; public DateTime Since, CloseSince, SaidUtc, HeardUtc; public float Said = -1;
            /// <summary>„Du bist dran“ ist gesagt; gilt wieder, wenn der Abstand zwischendurch über 1,6 s war.</summary>
            public bool RangeSaid, Swapped;
            private readonly Dictionary<string, KeyValuePair<DateTime, float>> earlier = new Dictionary<string, KeyValuePair<DateTime, float>>();
            public readonly List<Sample> Samples = new List<Sample>();

            public void See(ChaseCar car, double progress, DateTime now) { lock (Samples) Add(car, progress, now); }

            /// <summary>Seit wann auf dieser Seite überhaupt gemessen wird, gleich welcher Gegner.</summary>
            public DateTime FirstUtc;

            private void Add(ChaseCar car, double progress, DateTime now)
            {
                if (FirstUtc == DateTime.MinValue) FirstUtc = now;
                if (car.Id != Id)
                {
                    // Zwei Wagen vor Rob tauschen im Kampf hin und her (Daytona 26.12., achtmal in vier Minuten): kein neuer Gegner.
                    if (Id != null && Said >= 0) earlier[Id] = new KeyValuePair<DateTime, float>(SaidUtc, Said);
                    Id = car.Id; Said = -1; SaidUtc = CloseSince = DateTime.MinValue; Since = now; Samples.Clear(); RangeSaid = Swapped = false;
                    if (earlier.TryGetValue(car.Id, out var known) && now - known.Key < TimeSpan.FromSeconds(90)) { SaidUtc = known.Key; Said = known.Value; }
                }
                Name = car.Name;
                if (Samples.Count > 0 && now - Samples[Samples.Count - 1].Utc > TimeSpan.FromSeconds(10)) Samples.Clear();
                if (Samples.Count == 0 || now - Samples[Samples.Count - 1].Utc >= TimeSpan.FromMilliseconds(450)) Samples.Add(new Sample { Utc = now, Progress = progress, Gap = car.Gap });
                if (Samples.Count > 600) Samples.RemoveRange(0, 100);
                if (car.Gap > Reach + .6f) RangeSaid = false;
                if (car.Gap > Reach + .2f) CloseSince = DateTime.MinValue; else if (CloseSince == DateTime.MinValue && car.Gap <= Reach) CloseSince = now;
            }

            /// <summary>Mittlerer Wert der drei Sekunden bis zu diesem Zeitpunkt; NaN ohne Messung.</summary>
            public float At(DateTime utc)
            {
                var near = Samples.Where(s => s.Utc <= utc && s.Utc > utc.AddSeconds(-3)).Select(s => s.Gap).OrderBy(g => g).ToList();
                return near.Count == 0 ? float.NaN : near[near.Count / 2];
            }

            /// <summary>Abstand am selben Streckenpunkt eine Runde früher; NaN, wenn der Gegner da noch ein anderer war.</summary>
            public float LapAgo(double progress, double length)
            {
                int i = Samples.FindIndex(s => s.Progress >= progress - length);
                return i <= 0 ? float.NaN : Samples[i].Gap;
            }
        }

        private readonly Side front = new Side(), rear = new Side();
        private int session = int.MinValue;
        private readonly Dictionary<ChaseKind, int> turns = new Dictionary<ChaseKind, int>();
        private DateTime lastCallUtc, lastSwapUtc, yellowSince;
        private ObservedRaceCall call;
        private Side calledSide;
        private ChaseKind calledKind;
        /// <summary>Welche Zusätze Rob schon gehört hat und wann; „Noch 6 Runden, du brauchst …“ kommt nicht zweimal kurz hintereinander.</summary>
        private readonly Dictionary<string, DateTime> extrasSaid = new Dictionary<string, DateTime>();
        private string calledExtra;

        internal void Reset() { session = int.MinValue; front.Id = rear.Id = null; front.Said = rear.Said = -1; front.HeardUtc = rear.HeardUtc = front.FirstUtc = rear.FirstUtc = DateTime.MinValue; lastCallUtc = lastSwapUtc = yellowSince = DateTime.MinValue; call = null; calledSide = null; calledExtra = null; extrasSaid.Clear(); }

        /// <summary>Ab so viel Veränderung lohnt eine neue Zahl: vorn mit Luft drei Zehntel, im direkten Kampf zwei.</summary>
        internal static float Step(float gap) => gap > 2 ? .3f : .2f;

        /// <summary>
        /// Ein Telemetriebild. <paramref name="pace"/>: Funkwunsch des Fahrers, 1 = normal, kleiner = häufiger. Liefert die Art der neuen
        /// Ansage (für die Nachprüfung mit echten Rennen) oder null.
        /// </summary>
        internal ChaseKind? Step(ChaseView v, DateTime now, double pace = 1)
        {
            if (v.SessionId != session) { Reset(); session = v.SessionId; }
            if (call != null)
            {
                if (call.DeliveryStartedUtc != DateTime.MinValue && !call.ConsumedOnly)
                {
                    NoteSaid(calledSide, call.SpokenGapS, call.DeliveryStartedUtc);
                    if (calledKind == ChaseKind.FrontRange || calledKind == ChaseKind.FrontDuel) calledSide.RangeSaid = true;
                    if (calledKind == ChaseKind.FrontSwap) lastSwapUtc = call.DeliveryStartedUtc;
                    calledSide.Swapped = false; // den Neuen vor ihm hat Rob jetzt gehört
                    if (calledExtra != null) extrasSaid[calledExtra] = call.DeliveryStartedUtc;
                }
                if (call.DeliveryStartedUtc != DateTime.MinValue || call.DeliveryFailed || now > call.ExpiresUtc || !call.IsReserved && (calledSide == front ? v.Front.Id : v.Rear.Id) != calledSide.Id) call = null;
            }
            // Fehlt nur die Messung, bleibt der Gegner derselbe; sonst stellt Ben ihn nach jeder Lücke neu vor.
            string was = front.Id; bool range = front.RangeSaid;
            if (v.Front.Seen) front.See(v.Front, v.Progress, now); else if (v.Front.Id == null || v.Front.Id != front.Id) front.Id = null;
            if (v.Rear.Seen) rear.See(v.Rear, v.Progress, now); else if (v.Rear.Id == null || v.Rear.Id != rear.Id) rear.Id = null;
            if (was != null && front.Id != null && front.Id != was && v.SecondAheadId == was) { front.Swapped = true; front.RangeSaid = range; }
            if (!v.Yellow) yellowSince = DateTime.MinValue; else if (yellowSince == DateTime.MinValue) yellowSince = now;
            // Die ersten Sekunden Gelb gehören der Gefahr.
            if (call != null || v.Yellow && now - yellowSince < TimeSpan.FromSeconds(5)) return null;
            foreach (var side in new[] { front, rear })
                if (side.Id != null && GapEcho.Shared.LastSaid(side.Name, now, out double said, out var at) && at > side.SaidUtc && at > side.Since) { side.Said = (float)said; side.SaidUtc = side.HeardUtc = at; }
            var ahead = Decide(front, true, v, now, pace); var behind = Decide(rear, false, v, now, pace);
            // Angriff vor Verteidigung, außer der Hintermann sitzt näher dran als das Ziel vorn.
            bool rearFirst = behind != null && (ahead == null || !Urgent(ahead.Value) && (v.LastLap || v.Rear.Gap < v.Front.Gap));
            var kind = rearFirst ? behind : ahead;
            if (kind == null) return null;
            Build(kind.Value, rearFirst ? rear : front, v, now);
            return kind;
        }

        /// <summary>Ruft Rob zum Angriff auf; das gibt es unter Gelb nicht.</summary>
        internal static bool Attack(ChaseKind kind) => Urgent(kind) || kind == ChaseKind.FrontDuel || kind == ChaseKind.FrontSwap;
        private static bool Urgent(ChaseKind kind) => kind == ChaseKind.FrontSlip || kind == ChaseKind.FrontRange;
        /// <summary>Einordnungen ohne Eile: Sie dürfen neu formuliert werden und kommen nur, wenn der Funk Luft hat.</summary>
        internal static bool CheckIn(ChaseKind kind) => kind == ChaseKind.FrontIntro || kind == ChaseKind.FrontSwap || kind == ChaseKind.FrontStable || kind == ChaseKind.FrontDuel || kind == ChaseKind.RearHeld;

        private ChaseKind? Decide(Side side, bool ahead, ChaseView v, DateTime now, double pace)
        {
            if (side.Id == null || now - side.Since < TimeSpan.FromSeconds(6)) return null;
            float gap = side.At(now), before = side.At(now.AddSeconds(-8));
            if (float.IsNaN(gap) || gap > (ahead ? FrontWindow : RearWindow)) return null;
            double quiet = side.Said < 0 ? double.MaxValue : (now - side.SaidUtc).TotalSeconds, unheard = (now - (side.HeardUtc > side.FirstUtc ? side.HeardUtc : side.FirstUtc)).TotalSeconds;
            // Zuletzt Gesagtes von vor Minuten taugt nicht mehr als Vergleich; dann zählt der Stand vor einer Minute.
            float reference = side.Said >= 0 && quiet < 150 ? side.Said : side.At(now.AddSeconds(-60));
            float change = float.IsNaN(reference) ? 0 : reference - gap; // positiv: Abstand schrumpft
            ChaseKind? kind = null;
            if (ahead)
            {
                // Ein halbe Sekunde in drei Sekunden ist kein Tempo, sondern ein Fehler des Gegners.
                if (!v.Yellow && quiet >= 8 && (before - gap >= Math.Max(.6f, gap * .15f) || side.At(now.AddSeconds(-3)) - gap >= .45f)) kind = ChaseKind.FrontSlip;
                else if (!v.Yellow && side.Swapped && gap <= 2.5f && now - lastSwapUtc >= TimeSpan.FromSeconds(75)) kind = ChaseKind.FrontSwap;
                else if (!v.Yellow && gap <= Reach && !side.RangeSaid && quiet >= 8) kind = ChaseKind.FrontRange;
                else if (side.Said < 0) kind = ChaseKind.FrontIntro;
                else if (change >= Step(gap) && quiet >= 18 * pace) kind = ChaseKind.FrontCloser;
                else if (-change >= Step(gap) && quiet >= 25 * pace) kind = ChaseKind.FrontAway;
                else if (quiet >= (gap <= Reach ? 40 : 55) * pace) kind = gap <= Reach && !v.Yellow ? ChaseKind.FrontDuel : ChaseKind.FrontStable;
            }
            else
            {
                bool held = side.CloseSince != DateTime.MinValue && now - side.CloseSince >= TimeSpan.FromSeconds(20);
                if (side.Said >= 0 && side.Said <= 1.2f && gap >= 1.3f && -change >= .4f && quiet >= 15) kind = ChaseKind.RearFree;
                else if (gap > .5f && change >= Step(gap) && quiet >= 18 * pace) kind = ChaseKind.RearCloser;
                else if (held && quiet >= 40 * pace) kind = ChaseKind.RearHeld;
            }
            if (kind == null) return null;
            // Letzte Runde: Vorn zählt nur noch, was erreichbar ist.
            if (ahead && v.LastLap && gap > 1.5f) return null;
            // Geht es nach vorn um Sieg oder Podest, hört Rob den Stand mindestens zweimal je Runde.
            bool checkIn = CheckIn(kind.Value), overdue = unheard >= (ahead && v.Front.Place <= 3 ? 55 : 75) * pace;
            // Der Sprechanteil bremst Einordnungen, aber nie minutenlang: Über eine Minute ohne Abstand zum Gegner gibt es nicht.
            if (checkIn && kind != ChaseKind.FrontSwap && v.TalkedEnough && !overdue) return null;
            if (v.SilentSeconds < (Urgent(kind.Value) ? 2 : checkIn && !overdue ? 7 : checkIn ? 3 : 4)) return null;
            return (now - lastCallUtc).TotalSeconds >= (Urgent(kind.Value) ? 7 : 14 * pace) ? kind : null;
        }

        private void NoteSaid(Side side, float gap, DateTime at)
        {
            if (gap >= 0 && at > side.SaidUtc) { side.Said = gap; side.SaidUtc = at; }
            if (at > side.HeardUtc) side.HeardUtc = at;
            if (at > lastCallUtc) lastCallUtc = at;
        }

        private void Build(ChaseKind kind, Side side, ChaseView v, DateTime now)
        {
            bool ahead = side == front; string id = side.Id, name = side.Name;
            // Je Art eigener Zähler: So kommt jede Fassung einmal dran, bevor sich eine wiederholt.
            int variant = turns.TryGetValue(kind, out var used) ? used + 1 : Math.Abs(v.SessionId % 7); turns[kind] = variant;
            float gap = side.At(now), reference = side.Said >= 0 && now - side.SaidUtc < TimeSpan.FromSeconds(150) ? side.Said : side.At(now.AddSeconds(-60));
            if (kind == ChaseKind.FrontSlip) { reference = side.At(now.AddSeconds(-8)); if (float.IsNaN(reference)) reference = side.At(now.AddSeconds(-3)); }
            calledKind = kind; bool yellow = v.Yellow; string extra = yellow ? Extra() : Extra(kind, v, gap, side.LapAgo(v.Progress, v.TrackLength) - gap, now);
            call = new ObservedRaceCall
            {
                Topic = ahead ? FrontTopic : RearTopic, Text = Text(kind, name, gap, reference, extra, variant, yellow), Member = TeamMember.Ben, Priority = 4, Position = v.Place,
                SessionId = v.SessionId, SessionType = SessionType.Race, DetectedUtc = now, ExpiresUtc = now.AddSeconds(25), FieldNamesAllowed = !string.IsNullOrEmpty(name),
                Evidence = kind + ";same_track_point_gap=" + F(gap) + ";reference=" + F(reference), Brief = !CheckIn(kind), SpokenGapS = gap,
                AdditionalValidity = live =>
                {
                    var car = RaceDataTools.Neighbour(live, ahead);
                    return car != null && !car.InPits && OpponentStopLog.Key(car) == id && !live.PitData.InPitlane && !(Attack(kind) && live.FlagData.isLocalYellow);
                },
                RefreshGapS = context => Gap(context, RaceDataTools.Neighbour(context?.GameState, ahead), ahead),
                RefreshText = context =>
                {
                    float fresh = Gap(context, RaceDataTools.Neighbour(context?.GameState, ahead), ahead);
                    return fresh < 0 || !StillTrue(kind, fresh, reference) ? null :
                        Text(kind, name, fresh, reference, extra, variant, context.GameState.FlagData.isLocalYellow);
                }
            };
            calledSide = side;
        }

        private static string F(float x) => x.ToString("0.00", CultureInfo.InvariantCulture);

        internal static bool StillTrue(ChaseKind kind, float gap, float reference)
        {
            switch (kind)
            {
                case ChaseKind.FrontCloser: case ChaseKind.FrontSlip: case ChaseKind.RearCloser: return reference - gap >= .15f;
                case ChaseKind.FrontAway: case ChaseKind.RearFree: return gap - reference >= .15f;
                case ChaseKind.FrontRange: case ChaseKind.FrontDuel: case ChaseKind.RearHeld: return gap <= Reach + .2f;
                case ChaseKind.FrontSwap: return gap <= 3;
                default: return gap <= FrontWindow + 1;
            }
        }

        /// <summary>Abstand am selben Streckenpunkt; nur ohne diese Messung der Wert der Sim. -1 = unbekannt.</summary>
        internal static float Gap(RaceDataContext context, OpponentData car, bool ahead)
        {
            if (context?.GameState == null || car == null) return -1;
            var measured = context.Tracks?.Gaps.Read(context.GameState, car, ahead, context.NowUtc);
            if (measured == null || !measured.IsRaceGap) measured = RaceDataTools.ReadGap(context, car, ahead);
            return measured != null && measured.IsRaceGap ? measured.Seconds : -1;
        }

        /// <summary>Was ein Renningenieur dazu sagt: worum es geht, Hochrechnung, nötiges Tempo, stärkster Sektor. Höchstens ein Zusatz.</summary>
        private string Extra() { calledExtra = null; return null; }
        private string Extra(ChaseKind kind, ChaseView v, float gap, float perLap, DateTime now)
        {
            bool ahead = kind < ChaseKind.RearCloser;
            calledExtra = null;
            // Jeder Zusatz merkt sich, wann Rob ihn zuletzt gehört hat.
            string Once(string key, double seconds, string text)
            {
                if (text == null || extrasSaid.TryGetValue(key, out var at) && (now - at).TotalSeconds < seconds) return null;
                calledExtra = key; return text;
            }
            if (v.LastLap)
                return kind == ChaseKind.FrontStable || kind == ChaseKind.FrontAway || kind == ChaseKind.RearFree ? null : Once(ahead ? "last-front" : "last-rear", 600, ahead ?
                    RadioLanguage.T("Letzte Runde, jetzt oder nie!", "Last lap, now or never!", "¡Última vuelta, ahora o nunca!") :
                    RadioLanguage.T("Letzte Runde, halt ihn hinter dir!", "Last lap, keep him behind!", "¡Última vuelta, mantenlo detrás!"));
            if (!CheckIn(kind) && kind != ChaseKind.FrontCloser) return null;
            if (kind != ChaseKind.FrontCloser)
            {
                string stake = Once("stake", 200, ahead ? v.Front.Place == 1 ? RadioLanguage.T("Da vorn geht es um den Sieg.", "That's the fight for the win.", "Ahí delante está la victoria.") :
                        v.Front.Place == 3 ? RadioLanguage.T("Das ist der Podestplatz.", "That's the podium spot.", "Ese es el podio.") : null :
                    v.Place == 1 ? RadioLanguage.T("Du führst dieses Rennen!", "You're leading this race!", "¡Vas líder de la carrera!") :
                        v.Place == 3 ? RadioLanguage.T("Das Podest gehört dir.", "That podium is yours.", "Ese podio es tuyo.") : null);
                if (stake != null) return stake;
            }
            if (!ahead || gap <= Reach) return null;
            if (!float.IsNaN(perLap) && perLap >= .1f)
            {
                int laps = (int)Math.Ceiling(gap / perLap);
                string soon = laps > 8 || v.LapsLeft >= 0 && laps >= v.LapsLeft ? null : Once("soon", 90, laps <= 1 ? RadioLanguage.T("Nächste Runde bist du dran.", "Next lap you're on him.", "La próxima vuelta lo tienes.") :
                        RadioLanguage.T("So bist du in etwa " + laps + " Runden dran.", "At this rate you're on him in about " + laps + " laps.", "A este ritmo lo tienes en unas " + laps + " vueltas."));
                if (soon != null) return soon;
            }
            if (v.LapsLeft >= 2 && v.LapsLeft <= 8)
            {
                double need = Math.Round((gap - .3) / v.LapsLeft, 1);
                string wanted = need < .2 || need > 1.2 ? null : Once("need", 150, RadioLanguage.T("Noch " + v.LapsLeft + " Runden, du brauchst " + GermanRadioText.Interval(need) + " pro Runde.",
                        v.LapsLeft + " laps left, you need " + GermanRadioText.Interval(need) + " a lap.", "Quedan " + v.LapsLeft + " vueltas, necesitas " + GermanRadioText.Interval(need) + " por vuelta."));
                if (wanted != null) return wanted;
            }
            return v.Front.StrongSector > 0 ? Once("sector", 200, RadioLanguage.T("Deine Stärke gegen ihn ist Sektor " + v.Front.StrongSector + ", hol es dir dort.",
                "You're strongest against him in sector " + v.Front.StrongSector + ", get it there.", "Tu punto fuerte contra él es el sector " + v.Front.StrongSector + ", búscalo ahí.")) : null;
        }

        internal static string Text(ChaseKind kind, string name, float gap, float reference, string extra, int variant, bool yellow = false)
        {
            bool ahead = kind < ChaseKind.RearCloser, named = !string.IsNullOrEmpty(name);
            string car = named ? name : ahead ? RadioLanguage.T("der Vordermann", "the car ahead", "el de delante") : RadioLanguage.T("der Hintermann", "the car behind", "el de detrás");
            string on = named ? name : ahead ? RadioLanguage.T("den Vordermann", car, car) : RadioLanguage.T("den Hintermann", car, car);
            string gained = GermanRadioText.Interval(Math.Max(.1, Math.Abs(reference - gap)));
            var lines = yellow ? Calm(kind) ?? Lines(kind) : Lines(kind);
            string line = lines[(variant & int.MaxValue) % lines.Length].Replace("{g}", GermanRadioText.Interval(gap)).Replace("{d}", gained).Replace("{n}", car).Replace("{a}", on);
            line = char.ToUpper(line[0], RadioLanguage.Culture) + line.Substring(1);
            for (int i = line.IndexOf(' '); !named && i > 0; i = line.IndexOf(' ', i + 1)) // „… Runde für Runde ran. der Vordermann“
                if (i + 1 < line.Length && ".!?".IndexOf(line[i - 1]) >= 0) line = line.Substring(0, i + 1) + char.ToUpper(line[i + 1], RadioLanguage.Culture) + line.Substring(i + 2);
            return extra == null || yellow ? line : line + " " + extra;
        }

        /// <summary>Unter Gelb nur der Stand, ohne „weiter pushen“.</summary>
        private static string[] Calm(ChaseKind kind)
        {
            switch (kind)
            {
                case ChaseKind.FrontCloser: return RadioLanguage.Pick(new[] { "{g} auf {a}, {d} näher.", "Unter Gelb {g} auf {a}.", "Nach vorn noch {g}, {n}. Sei bereit für Grün." },
                    new[] { "{g} to {a}, {d} closer.", "{g} to {a} under yellow." }, new[] { "{g} con {a}, {d} menos.", "{g} con {a} en amarilla." });
                case ChaseKind.FrontAway: return RadioLanguage.Pick(new[] { "{g} auf {a}, {d} mehr.", "{n} jetzt {g} vor dir. Ruhig, solange Gelb ist." },
                    new[] { "{g} to {a}, {d} more.", "{n} {g} ahead now. Stay calm while it's yellow." }, new[] { "{g} con {a}, {d} más.", "{n} ya a {g}. Tranquilo mientras haya amarilla." });
                case ChaseKind.FrontIntro: return RadioLanguage.Pick(new[] { "Vor dir jetzt {n}, {g}.", "Dein Vordermann ist {n}, {g}." },
                    new[] { "Ahead of you now {n}, {g}.", "The car in front is {n}, {g}." }, new[] { "Delante ahora {n}, {g}.", "El de delante es {n}, {g}." });
                case ChaseKind.FrontStable: return RadioLanguage.Pick(new[] { "Weiter {g} auf {a}.", "Nach vorn {g} auf {a}. Sei bereit, wenn es grün wird.", "{g} auf {a}, unverändert." },
                    new[] { "{n} ahead, {g}.", "{g} to {a}. Be ready for green." }, new[] { "Delante {n}, {g}.", "{g} con {a}. Listo para la verde." });
                case ChaseKind.RearCloser: return RadioLanguage.Pick(new[] { "Hinter dir {n}, {g}.", "{n} ist auf {g} heran.", "Nach hinten {g}, {n}." },
                    new[] { "{n} behind, {g}.", "{n} is up to {g}." }, new[] { "Detrás {n}, {g}.", "{n} ya a {g}." });
                case ChaseKind.RearHeld: return RadioLanguage.Pick(new[] { "{n} weiter {g} hinter dir.", "Nach hinten {g} auf {a}. Bleib auf deiner Linie.", "{n}, {g} hinter dir. Pass auf, wenn es grün wird." },
                    new[] { "{n} still {g} behind.", "{g} back to {a}. Stick to your line." }, new[] { "{n} sigue a {g} detrás.", "{g} por detrás con {a}. Mantén tu trazada." });
                default: return null;
            }
        }

        /// <summary>{n} Name (wer), {a} Name (auf wen), {g} Abstand, {d} Veränderung.</summary>
        private static string[] Lines(ChaseKind kind)
        {
            switch (kind)
            {
                case ChaseKind.FrontIntro: return RadioLanguage.Pick(
                    new[] { "Vor dir {n}, {g}. Den holen wir uns.", "{n} liegt {g} vor dir. Ab jetzt ist er dein Ziel.", "Blick nach vorn: {n}, {g}. Schritt für Schritt ran.", "Nächstes Ziel ist {n}, {g} voraus. Bleib flüssig, dann kommt er.", "{g} auf {a}. Der ist fällig, bleib dran." },
                    new[] { "{n} ahead, {g}. Let's go get him.", "{n} is {g} up the road. He's your target now.", "Eyes forward: {n}, {g}. Step by step.", "Next target is {n}, {g} ahead. Stay smooth and he'll come to you." },
                    new[] { "Delante {n}, {g}. Vamos a por él.", "{n} está a {g}. Ahora es tu objetivo.", "Mira adelante: {n}, {g}. Paso a paso.", "Siguiente objetivo {n}, a {g}. Fluido y caerá." });
                case ChaseKind.FrontSwap: return RadioLanguage.Pick(
                    new[] { "Die zwei vorn kämpfen! Jetzt {n} vor dir, {g}. Lauer auf den Fehler!", "Platztausch vor dir, {n} ist jetzt dein Ziel, {g}. Da geht was!", "Die beiden halten sich gegenseitig auf. {n} vor dir, {g}. Nutz das!", "{n} ist jetzt direkt vor dir, {g}. Die sind mit sich beschäftigt, das ist deine Chance!" },
                    new[] { "The two ahead are fighting! {n} in front of you now, {g}. Wait for the mistake!", "They've swapped ahead, {n} is your target now, {g}. There's a chance here!", "Those two are holding each other up. {n} ahead, {g}. Use it!", "{n} is right in front of you now, {g}. They're busy with each other, that's your chance!" },
                    new[] { "¡Los dos de delante se pelean! Ahora {n} delante, {g}. ¡Espera el error!", "Cambio delante, ahora tu objetivo es {n}, {g}. ¡Hay opción!", "Esos dos se frenan entre ellos. {n} delante, {g}. ¡Aprovéchalo!", "{n} está ahora justo delante, {g}. Están a lo suyo, ¡es tu ocasión!" });
                case ChaseKind.FrontCloser: return RadioLanguage.Pick(
                    new[] { "{g} auf {a}, {d} gewonnen. Weiter so!", "Du kommst näher: {g} auf {a}. Genau so.", "{n} kommt zurück zu dir, noch {g}. Dranbleiben!", "Das zahlt sich aus, {d} gutgemacht. Noch {g} auf {a}.", "Nur noch {g} auf {a}. Weiter pushen!", "{d} näher dran, jetzt {g}. Stark gefahren!", "Der Abstand schmilzt: {g} auf {a}.", "{n} wird größer, nur noch {g}. Bleib genau so drauf!" },
                    new[] { "{g} to {a}, {d} gained. Keep it up!", "You're closing: {g} to {a}. Just like that.", "{n} is coming back to you, {g} now. Stay on it!", "It's paying off, {d} gained. {g} to {a}.", "Only {g} to {a}. Keep pushing!", "The gap is melting: {g} to {a}." },
                    new[] { "{g} con {a}, {d} ganados. ¡Sigue así!", "Te acercas: {g} con {a}. Justo así.", "{n} vuelve hacia ti, ya a {g}. ¡Aprieta!", "Da resultado, {d} recortados. {g} con {a}.", "Solo {g} con {a}. ¡Sigue empujando!" });
                case ChaseKind.FrontAway: return RadioLanguage.Pick(
                    new[] { "{g} auf {a}, er hat {d} rausgefahren. Kopf runter, saubere Ausfahrten.", "{n} zieht etwas weg, jetzt {g}. Ruhig bleiben, finde deinen Rhythmus.", "Der Abstand wächst auf {g}. Kein Stress, jetzt eine saubere Runde.", "{d} verloren auf {a}, es sind {g}. Das holen wir zurück.", "{n} legt gerade zu, {g} vor dir. Lass dich nicht hetzen.", "{a} ist auf {g} weg. Sammeln, dann wieder ran.", "{g} jetzt nach vorn. Früher ans Gas, dann haben wir ihn wieder." },
                    new[] { "{g} to {a}, he's pulled {d}. Head down, clean exits.", "{n} is edging away, {g} now. Stay calm, find your rhythm.", "The gap grows to {g}. No stress, one clean lap now.", "{d} lost to {a}, it's {g}. We'll get it back.", "{g} ahead now. Get on the power earlier and we have him again." },
                    new[] { "{g} con {a}, ha sacado {d}. Cabeza fría, buenas salidas.", "{n} se va un poco, ya {g}. Tranquilo, busca tu ritmo.", "La diferencia sube a {g}. Sin agobios, una vuelta limpia.", "{d} perdidos con {a}, son {g}. Los recuperamos." });
                case ChaseKind.FrontSlip: return RadioLanguage.Pick(
                    new[] { "{n} verliert Zeit! Nur noch {g}, jetzt drauf!", "Auf einmal {d} näher! {g} auf {a}, das ist deine Chance!", "{d} auf einen Schlag! {n} ist nur noch {g} weg, pack ihn dir!", "Chance! {n} hat gerade {d} liegen lassen, noch {g}." },
                    new[] { "{n} is losing time! Only {g} now, go get him!", "Suddenly {d} closer! {g} to {a}, this is your chance!", "{d} in one go! {n} is only {g} away, get him!", "Chance! {n} just dropped {d}, {g} left." },
                    new[] { "¡{n} pierde tiempo! Solo {g}, ¡a por él!", "¡De golpe {d} más cerca! {g} con {a}, ¡es tu ocasión!", "¡{d} de una vez! {n} está a solo {g}, ¡a por él!", "¡Ocasión! {n} acaba de perder {d}, quedan {g}." });
                case ChaseKind.FrontRange: return RadioLanguage.Pick(
                    new[] { "Du bist dran! {g} auf {a}. Jetzt Druck machen!", "{g} auf {a}, du bist in Reichweite. Jede Ausfahrt zählt!", "{n} ist fällig, nur {g}. Leg ihn dir zurecht.", "{g}! {n} hat dich voll im Spiegel. Geduldig, dann zuschlagen." },
                    new[] { "You're on him! {g} to {a}. Put the pressure on!", "{g} to {a}, you're in range. Every exit counts!", "{n} is there for the taking, just {g}. Set him up.", "{g}! {n} can see you in his mirrors. Be patient, then strike." },
                    new[] { "¡Ya lo tienes! {g} con {a}. ¡Mete presión!", "{g} con {a}, estás a tiro. ¡Cada salida cuenta!", "{n} está a punto, solo {g}. Prepáralo.", "¡{g}! {n} te ve en los espejos. Paciencia y ataca." });
                case ChaseKind.FrontStable: return RadioLanguage.Pick(
                    new[] { "Weiter {g} auf {a}, ihr fahrt dasselbe Tempo.", "{g} auf {a}, unverändert. Ein Fehler von ihm reicht.", "{n} hält seine {g}, aber er kommt nicht weg von dir.", "Nach vorn {g} auf {a}, wie festgenagelt. Bleib geduldig.", "{g} nach vorn, {n} kommt nicht weg. Bleib dran.", "{n}, {g}. Der spürt dich. Runde für Runde sauber weiter.", "Stand nach vorn: {g} auf {a}. Finde das eine Zehntel." },
                    new[] { "Still {g} to {a}, you're matching pace.", "{g} to {a}, unchanged. One mistake from him is enough.", "{n} holds {g}, but he can't shake you.", "{g} to {a}, nailed in place. Stay patient.", "Gap ahead: {g} to {a}. Find that one tenth.", "{n}, {g}. He can feel you. Keep it clean, lap after lap." },
                    new[] { "Sigue a {g} con {a}, vais al mismo ritmo.", "{g} con {a}, igual. Un error suyo basta.", "{n} mantiene {g}, pero no se te escapa.", "{g} con {a}, clavado. Paciencia." });
                case ChaseKind.FrontDuel: return RadioLanguage.Pick(
                    new[] { "{g} auf {a}, du klebst an ihm. Er muss verteidigen, nicht du.", "Immer noch dran, {g}. {n} steht unter Druck.", "{n} wird dich nicht los, {g}. Such dir die Stelle und zieh durch.", "{g}, du sitzt {n} im Nacken. Jetzt clever bleiben." },
                    new[] { "{g} to {a}, you're glued to him. He has to defend, not you.", "Still there, {g}. {n} is under pressure.", "{n} can't shake you, {g}. Pick your spot and commit.", "{g}, you're all over {n}. Be smart now." },
                    new[] { "{g} con {a}, vas pegado. Él tiene que defender, no tú.", "Sigues ahí, {g}. {n} va presionado.", "{n} no se te quita, {g}. Elige el sitio y decídete.", "{g}, tienes a {n} encima. Ahora con cabeza." });
                case ChaseKind.RearCloser: return RadioLanguage.Pick(
                    new[] { "{n} kommt von hinten: {g}, {d} näher. Saubere Ausfahrten jetzt.", "Nach hinten aufpassen, {n} ist auf {g} dran. Dein Tempo, deine Linie.", "Hinten wird es enger: {n}, {g}. Keine Fehler, dann bleibt er da.", "{n} holt auf, noch {g}. Ruhig bleiben, wir behalten ihn im Blick.", "Von hinten {n}, jetzt {g}. Schau nach vorn, ich schau nach hinten.", "{n} macht Druck, {d} näher, {g}. Triff deine Scheitelpunkte.", "{g} noch auf {a}. Jetzt zählt jeder Bremspunkt." },
                    new[] { "{n} is closing from behind: {g}, {d} nearer. Clean exits now.", "Watch behind, {n} is within {g}. Your pace, your line.", "It's getting tighter behind: {n}, {g}. No mistakes and he stays there.", "{n} is catching, {g} now. Stay calm, we're watching him.", "{n} from behind, {g} now. You look ahead, I'll look back.", "{g} left to {a}. Every braking point counts now." },
                    new[] { "{n} se acerca por detrás: {g}, {d} menos. Salidas limpias ahora.", "Ojo atrás, {n} está a {g}. Tu ritmo, tu trazada.", "Se aprieta por detrás: {n}, {g}. Sin errores se queda ahí.", "{n} recorta, ya {g}. Tranquilo, lo vigilamos." });
                case ChaseKind.RearHeld: return RadioLanguage.Pick(
                    new[] { "{n} hängt {g} hinter dir und kommt nicht vorbei. Das machst du stark!", "Weiter Druck von hinten, {n} mit {g}. Innen zu, sauber raus.", "{g} nach hinten auf {a}. Er sucht die Lücke, gib ihm keine.", "Nerven behalten: {n} sitzt {g} hinter dir. Du machst das richtig gut.", "{n} drückt, {g}. Lass ihn zappeln, du bestimmst das Tempo.", "Immer noch {n}, {g}. An dir ist kein Vorbeikommen!", "{n} versucht alles, {g}. Bleib auf deiner Linie." },
                    new[] { "{n} is {g} behind and can't get by. Strong driving!", "Still pressure behind, {n} at {g}. Cover the inside, clean exits.", "{g} back to {a}. He's looking for a gap, give him none.", "Hold your nerve: {n} sits {g} behind. You're doing really well.", "Still {n}, {g}. There's no way past you!", "{n} is trying everything, {g}. Stick to your line." },
                    new[] { "{n} va a {g} detrás y no puede pasar. ¡Qué fuerte vas!", "Sigue la presión, {n} a {g}. Cierra el interior, sal limpio.", "{g} por detrás con {a}. Busca el hueco, no se lo des.", "Sangre fría: {n} va a {g}. Lo haces muy bien." });
                default: return RadioLanguage.Pick(
                    new[] { "Luft nach hinten! {g} auf {a}, du schüttelst ihn ab.", "{n} muss abreißen lassen, {g}. Stark, jetzt nachlegen.", "Das sitzt: {g} Luft auf {a}. Durchatmen und weiter.", "{g} Vorsprung auf {a}, du setzt dich ab. Weiter so!" },
                    new[] { "Breathing room behind! {g} to {a}, you're shaking him off.", "{n} is dropping back, {g}. Strong, now build on it.", "That worked: {g} clear of {a}. Breathe and keep going." },
                    new[] { "¡Aire por detrás! {g} con {a}, te lo quitas de encima.", "{n} se descuelga, {g}. Muy bien, ahora remata.", "Funciona: {g} de margen con {a}. Respira y sigue." });
            }
        }

        internal void Observe(GameStateData gs, RaceDataContext context, RaceSituation situation, RadioLoad load, bool names, double pace, DateTime now)
        {
            var s = gs?.SessionData;
            if (s == null || s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionPhase != SessionPhase.Green || gs.PitData.InPitlane || situation == null || !situation.Fresh(now) ||
                situation.Phase == RacePhase.PreStart || situation.Phase == RacePhase.Start || situation.Phase == RacePhase.Finished) return;
            double length = s.TrackDefinition?.trackLength ?? 0;
            if (!(length > 100)) return;
            ChaseCar Car(bool ahead)
            {
                var car = RaceDataTools.Neighbour(gs, ahead);
                if (car == null || car.InPits || car.isEnteringPits()) return default(ChaseCar);
                return new ChaseCar { Id = OpponentStopLog.Key(car), Name = names && car.CanUseName ? RadioPhraseCatalog.SafeRivalName(car.DriverRawName) : "",
                    Gap = Gap(context, car, ahead), Place = car.ClassPosition, StrongSector = ahead ? StrongSector(car.DriverRawName) : 0 };
            }
            var kind = Step(new ChaseView
            {
                SessionId = s.SessionId, Place = s.ClassPosition, SecondAheadId = SecondAhead(gs), LapsLeft = LapWatch.LapsLeft(s), LastLap = situation.Phase == RacePhase.LastLap, Yellow = gs.FlagData.isLocalYellow,
                Progress = s.CompletedLaps * length + gs.PositionAndMotionData.DistanceRoundTrack, TrackLength = length,
                SilentSeconds = load.SilentSeconds(now), TalkedEnough = pace >= 1 && load.TalkShare(now) >= RadioLoad.ShareLimit, Front = Car(true), Rear = Car(false)
            }, now, Pace(pace));
            if (kind != null) LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, call.Text, call.EventId);
        }

        /// <summary>Funkwunsch „Abstände häufiger“ (halbes Intervall) oder „seltener“ (doppeltes) als Tempo der Verfolgung.
        /// Ohne Einstellung schon etwas dichter: Rob hat seit November sechsmal mehr Abstände im Kampf verlangt.</summary>
        internal static double Pace(double intervalScale) => intervalScale < 1 ? .65 : intervalScale > 1 ? 1.8 : .85;

        private static readonly System.Text.RegularExpressions.Regex TrendAhead = new System.Text.RegularExpressions.Regex(
            @"\b(?:hole?|komme?|bin|fahre?|verliere?|mache?|gewinne?) ich\b.*\b(?:auf|naeher|ran|ein|schneller|langsamer|zeit|boden|gut)\b|\b(?:am i|are we) (?:catching|closing|gaining|losing|faster|slower)\b|\b(?:le |lo )?(?:recorto|estoy recortando|me acerco|pierdo tiempo)\b"),
            TrendRear = new System.Text.RegularExpressions.Regex(
            @"\b(?:holt|kommt) (?:er|der|die|jemand|mein hintermann|der hintermann|der hinter mir)\b.*\b(?:auf|naeher|ran)\b|\bwerde ich eingeholt\b|\b(?:ziehe?|fahre?|komme?) ich\b.*\b(?:weg|davon)\b|\b(?:is he|is the car behind) (?:catching|closing)\b|\bam i pulling away\b|\bse acerca\b|\bme escapo\b"),
            Rearward = new System.Text.RegularExpressions.Regex(@"\b(?:hintermann\w*|hinter mir|nach hinten|von hinten|behind|detras)\b"),
            NotATrend = new System.Text.RegularExpressions.Regex(@"\b(?:warum|wieso|weshalb|wo|wie (?:kann|hole?|mache?|fahre?) ich|kurve\w*|bremse?\w*|box\w*|reifen|sprit|bestzeit|qualifying|quali|why|where|how can|por que|donde)\b");

        /// <summary>„Hole ich auf zu dem Vordermann?“ (true) oder „Kommt der Hintermann näher?“ (false); null = andere Frage.</summary>
        internal static bool? AsksTrend(string question)
        {
            string q = DriverRadioPreferences.Normalize(question);
            if (q.Length == 0 || q.Length > 140 || NotATrend.IsMatch(q)) return null;
            if (TrendRear.IsMatch(q)) return false;
            return TrendAhead.IsMatch(q) ? !Rearward.IsMatch(q) : (bool?)null;
        }

        /// <summary>Stand jetzt in einem Satz; null ohne frische Messung.</summary>
        internal string Now(bool ahead, DateTime now)
        {
            var side = ahead ? front : rear;
            lock (side.Samples)
            {
                if (side.Id == null || side.Samples.Count == 0 || now - side.Samples[side.Samples.Count - 1].Utc > TimeSpan.FromSeconds(4)) return null;
                string g = GermanRadioText.Interval(side.At(side.Samples[side.Samples.Count - 1].Utc)), n = side.Name;
                return ahead ? RadioLanguage.T((string.IsNullOrEmpty(n) ? "Der Vordermann" : n) + " liegt " + g + " vor dir.", (string.IsNullOrEmpty(n) ? "The car ahead" : n) + " is " + g + " ahead.", (string.IsNullOrEmpty(n) ? "El de delante" : n) + " va " + g + " por delante.") :
                    RadioLanguage.T((string.IsNullOrEmpty(n) ? "Der Hintermann" : n) + " liegt " + g + " hinter dir.", (string.IsNullOrEmpty(n) ? "The car behind" : n) + " is " + g + " behind.", (string.IsNullOrEmpty(n) ? "El de detrás" : n) + " va " + g + " por detrás.");
            }
        }

        private static string SecondAhead(GameStateData gs)
        {
            int place = gs.SessionData.ClassPosition - 2;
            if (place < 1) return null;
            var car = gs.OpponentData.Values.FirstOrDefault(o => o != null && o.IsActive && !o.InPits && o.ClassPosition == place && CarData.IsCarClassEqual(o.CarClass, gs.carClass, false));
            return car == null ? null : OpponentStopLog.Key(car);
        }

        private static int StrongSector(string rawName)
        {
            var view = Field.FieldService.Fresh(2); var rival = view?.Player == null ? null : view.ByName(rawName);
            return rival == null ? 0 : BattleSectorWatch.DecisiveBestSector(new[] { view.Player.BestS1, view.Player.BestS2, view.Player.BestS3 },
                new[] { rival.BestS1, rival.BestS2, rival.BestS3 }, true, out _) + 1;
        }

        /// <summary>Für Tests: die Ansage, die gerade bereitliegt.</summary>
        internal ObservedRaceCall Pending => call;

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool enabled) =>
            call != null && !busy && enabled && call.IsValid(gs, now) && call.TryReserve(now) ? call : null;

        /// <summary>„Hole ich auf?“ – der gemessene Verlauf nach vorn oder hinten, auch mit ungültigen Runden. null ohne Messung.</summary>
        internal string Trend(bool ahead, DateTime now)
        {
            var side = ahead ? front : rear;
            lock (side.Samples) return Trend(side, ahead, now);
        }

        private static string Trend(Side side, bool ahead, DateTime now)
        {
            if (side.Id == null || side.Samples.Count < 4 || now - side.Samples[side.Samples.Count - 1].Utc > TimeSpan.FromSeconds(4)) return null;
            float gap = side.At(now); var last = side.Samples[side.Samples.Count - 1];
            double back = (last.Utc - side.Samples[0].Utc).TotalSeconds;
            if (float.IsNaN(gap) || back < 15) return null;
            back = Math.Min(back, 90);
            float then = side.At(last.Utc.AddSeconds(-back + 2));
            if (float.IsNaN(then)) return null;
            float change = then - gap; string g = GermanRadioText.Interval(gap), d = GermanRadioText.Interval(Math.Max(.1, Math.Abs(change)));
            string car = string.IsNullOrEmpty(side.Name) ? ahead ? RadioLanguage.T("den Vordermann", "the car ahead", "el de delante") : RadioLanguage.T("den Hintermann", "the car behind", "el de detrás") : side.Name;
            string since = back >= 55 ? RadioLanguage.T("in der letzten Minute", "over the last minute", "en el último minuto") : RadioLanguage.T("in den letzten Sekunden", "over the last few seconds", "en los últimos segundos");
            if (Math.Abs(change) < .15f)
                return ahead ? RadioLanguage.T("Im Moment nicht, aber du verlierst auch nichts: " + g + " auf " + car + ", seit einer Weile gleich.", "Not right now, but you're not losing either: " + g + " to " + car + ", steady for a while.", "Ahora mismo no, pero tampoco pierdes: " + g + " con " + car + ", estable desde hace rato.")
                    : RadioLanguage.T("Hinten bleibt es gleich: " + g + " auf " + car + ".", "Steady behind: " + g + " to " + car + ".", "Por detrás igual: " + g + " con " + car + ".");
            if (ahead) return change > 0 ?
                RadioLanguage.T("Ja, du holst auf: " + d + " " + since + ". Jetzt " + g + " auf " + car + ", weiter so!", "Yes, you're closing: " + d + " " + since + ". Now " + g + " to " + car + ", keep going!", "Sí, recortas: " + d + " " + since + ". Ahora " + g + " con " + car + ", ¡sigue!") :
                RadioLanguage.T("Gerade nicht, " + car + " hat " + since + " " + d + " rausgefahren. Es sind " + g + ", sauber bleiben.", "Not right now, " + car + " pulled " + d + " " + since + ". It's " + g + ", keep it clean.", "Ahora no, " + car + " ha sacado " + d + " " + since + ". Son " + g + ", sigue limpio.");
            return change > 0 ?
                RadioLanguage.T("Ja, von hinten wird es enger: " + d + " " + since + ". Es sind " + g + " auf " + car + ".", "Yes, it's tightening behind: " + d + " " + since + ". " + g + " to " + car + ".", "Sí, se acerca por detrás: " + d + " " + since + ". " + g + " con " + car + ".") :
                RadioLanguage.T("Nein, du ziehst weg: " + d + " " + since + ". Du hast " + g + " auf " + car + ".", "No, you're pulling away: " + d + " " + since + ". " + g + " to " + car + ".", "No, te escapas: " + d + " " + since + ". " + g + " con " + car + ".");
        }
    }
}
