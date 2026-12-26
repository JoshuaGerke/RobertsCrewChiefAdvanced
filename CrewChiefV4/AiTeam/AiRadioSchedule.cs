using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    public sealed class RadioOption
    {
        public string Id, Label, Hint;
        public int DefaultSeconds, Minimum;
        public bool CanDisable = true;
        public string SettingKey { get { return "ai_team_radio_" + Id + "_seconds"; } }
    }

    /// <summary>Seconds, never Crew Chief's probabilistic frequency scale. Zero disables optional topics.</summary>
    public sealed class AiRadioPreferences
    {
        public static readonly RadioOption[] Options = {
            new RadioOption { Id="status", Label="Rennstatus: Position und Abstände", DefaultSeconds=120, Minimum=30, Hint="Aktueller Überblick; nur belegte Fortschritte und Pace." },
            new RadioOption { Id="weather", Label="Wetter, Luft- und Streckentemperatur", DefaultSeconds=300, Minimum=30, Hint="Nur verfügbare Messwerte; keine Wettervorhersage." },
            new RadioOption { Id="fuel", Label="Sprit und gemessene Reichweite", DefaultSeconds=240, Minimum=30, Hint="Reichweite erst mit sauber gemessenem Verbrauch." },
            new RadioOption { Id="tyres", Label="Reifenverschleiß", DefaultSeconds=240, Minimum=30, Hint="Eigene Reifen; keine erfundenen Gegnerwerte." },
            new RadioOption { Id="pace", Label="Eigene Rundenzeiten und Konstanz", DefaultSeconds=180, Minimum=30, Hint="Drei zusammenhängende gültige Runden ohne Box." },
            new RadioOption { Id="ahead", Label="Vordermann: Name und Abstand", DefaultSeconds=120, Minimum=30, Hint="Gegner der eigenen Klasse; Abstand muss bekannt sein." },
            new RadioOption { Id="behind", Label="Hintermann: Name und Abstand", DefaultSeconds=120, Minimum=30, Hint="Kein Ersatz für Saras unmittelbare Seitenwarnungen." },
            new RadioOption { Id="stint", Label="Stintentwicklung: Verbrauch und Reifen", DefaultSeconds=300, Minimum=30, Hint="Gemessene Entwicklung ohne erfundene Strategie." },
            new RadioOption { Id="vehicle", Label="Fahrzeugzustand: Schäden und Technik", DefaultSeconds=300, Minimum=30, Hint="Motor, Bremsen, Aufhängung, Getriebe, Aero und Reifen, soweit verfügbar." },
            new RadioOption { Id="progress", Label="Rennfortschritt und Restdistanz", DefaultSeconds=180, Minimum=30, Hint="Restzeit oder bestätigte Rundenzahl, passend zum Rennformat." },
        };
        private readonly Dictionary<string, int> seconds = new Dictionary<string, int>();
        private readonly Dictionary<string, int> minus = new Dictionary<string, int>();
        private readonly Dictionary<string, int> plus = new Dictionary<string, int>();
        public AiRadioPreferences() { foreach (var o in Options) { seconds[o.Id]=o.DefaultSeconds; minus[o.Id]=7; plus[o.Id]=8; } }
        /// <summary>
        /// Rob 23.11.: Im Cockpit nur noch An/Aus je Thema; wie oft ein Bericht kommt, bestimmt die Crew selbst (<see cref="AutoRadioPlan"/>).
        /// Die gespeicherten Sekunden zählen dann nur noch als „an“ (größer 0) oder „aus“ (0). Ohne Automatik (nur Tests) gelten sie direkt.
        /// </summary>
        public bool Automatic;
        public int Minus(string id) { return minus[id]; }
        public int Plus(string id) { return plus[id]; }
        public void SetTolerance(string id, int earlier, int later)
        {
            int bound=Math.Min(300,(seconds[id]>0?seconds[id]:120)/2);
            minus[id]=Math.Max(0,Math.Min(bound,earlier)); plus[id]=Math.Max(0,Math.Min(bound,later));
        }
        public int NextDelaySeconds(string id, Random random)
        {
            if(seconds[id]==0)return 0;
            int delay=seconds[id]+random.Next(-minus[id],plus[id]+1);
            return ApplyDriverScale(id,delay,DriverMemory.RoutineIntervalScale(id));
        }
        internal static int ApplyDriverScale(string id,int delay,double scale)
        {
            if(delay==0 || double.IsNaN(scale) || double.IsInfinity(scale) || scale<=0 || scale==1)return delay;
            return (int)Math.Max(Options.Single(o=>o.Id==id).Minimum,Math.Min(3600,Math.Round(delay*scale)));
        }
        public int this[string id] { get { return seconds[id]; } }
        public void Set(string id, int value)
        {
            var o = Options.Single(x => x.Id == id);
            seconds[id] = value == 0 && o.CanDisable ? 0 : Math.Max(o.Minimum, Math.Min(3600, value));
            SetTolerance(id, minus[id], plus[id]);
        }
        public static AiRadioPreferences Load()
        {
            var p = new AiRadioPreferences { Automatic = true };
            foreach (var o in Options)
                try {
                    var u=UserSettings.GetUserSettings(); p.Set(o.Id,u.getInt(o.SettingKey));
                    p.SetTolerance(o.Id,u.getInt(o.SettingKey+"_minus"),u.getInt(o.SettingKey+"_plus"));
                } catch (Exception) { }
            return p;
        }
        public void Save()
        {
            var user = UserSettings.GetUserSettings();
            foreach (var o in Options) {
                user.setProperty(o.SettingKey,this[o.Id]);user.setProperty(o.SettingKey+"_minus",Minus(o.Id));user.setProperty(o.SettingKey+"_plus",Plus(o.Id));
            }
            user.saveUserSettings();
        }
    }

    /// <summary>One bounded due-time entry per topic; generate from current data only when a channel slot is available.</summary>
    public sealed class AiRadioSchedule
    {
        private readonly Dictionary<string, DateTime> due = new Dictionary<string, DateTime>();
        public const int RoutineSeparationSeconds = 20, QuietAfterRadioSeconds = 8;
        private DateTime lastDeferral=DateTime.MinValue;
        private DateTime lastReport = DateTime.MinValue;
        private ObservedRaceCall outstanding,lastRoutine;
        /// <summary>Im selben Funkspruch mitgesagte, ebenfalls fällige Berichte desselben Sprechers (Thema, geplanter Zeitpunkt, Text).</summary>
        private readonly List<Tuple<string, DateTime, string, int>> outstandingBundle = new List<Tuple<string, DateTime, string, int>>();
        /// <summary>Höchstens so viele Berichte in einem Funkspruch und so lang darf er werden.</summary>
        internal const int MaxBundle = 3, MaxBundleChars = 170;
        /// <summary>0.54 (Mantorp 21.12.: ein Bericht dauerte 18,8 s): im engen Zweikampf nur der andere Gegner dazu, und das kurz.</summary>
        internal const int MaxFightBundleChars = 110;
        /// <summary>Ein Bericht, der in dieser Zeit ohnehin fällig wird, darf schon mitgesagt werden.</summary>
        internal const int BundleAheadSeconds = 20;
        private readonly RadioVariantCursor fuelVariants = new RadioVariantCursor();
        private readonly RadioVariantCursor aheadVariants = new RadioVariantCursor();
        private readonly RadioVariantCursor behindVariants = new RadioVariantCursor();
        private int tyreReports; // Rob 16.11.: Verschleißbericht technisch, menschlich und Achsvergleich im Wechsel
        /// <summary>
        /// Rob 16.11.: Verbrauch, Wetter, Streckentemperatur und Reifen kamen zusammen mehrmals pro Minute. Technische
        /// Routinemeldungen teilen sich deshalb ein gemeinsames Budget: nach einer technischen Meldung kommt die nächste
        /// eines anderen Themas frühestens nach 3–4 Minuten. Die eingestellten Abstände je Thema bleiben die Untergrenze;
        /// Warnungen (Sprit knapp, Reifen am Ende, Schaden) laufen über eigene Wächter und sind davon nicht betroffen. 0 schaltet ab.
        /// </summary>
        public int TechnicalSpacingSeconds = 180;
        private DateTime lastTechnicalUtc = DateTime.MinValue;
        private string lastTechnicalTopic;
        private int technicalGapSeconds;
        internal static bool IsTechnical(string topic) =>
            topic == "fuel" || topic == "weather" || topic == "tyres" || topic == "stint" || topic == "vehicle";
        internal bool TechnicalBudgetBlocks(string topic, DateTime now, AiRadioPreferences prefs = null) =>
            IsTechnical(topic) && lastTechnicalTopic != null && topic != lastTechnicalTopic &&
            now - lastTechnicalUtc < TimeSpan.FromSeconds(technicalGapSeconds) && !OverdueByItsInterval(topic, now, prefs);

        /// <summary>
        /// Abstand zwischen zwei Technikberichten: drei Viertel des kürzesten eingestellten Technik-Intervalls, mindestens 60 s,
        /// höchstens <see cref="TechnicalSpacingSeconds"/>. Mit den Standardwerten (4–5 Minuten) bleibt es bei 3–4 Minuten (Rob 16.11.);
        /// stellt Rob Sprit auf 2 Minuten (Monza 22.11.), sind es 90 s – sonst kam von fünf Technikthemen fast nichts.
        /// </summary>
        internal int TechnicalSpacingFor(AiRadioPreferences prefs)
        {
            if (TechnicalSpacingSeconds <= 0) return 0;
            int shortest = prefs == null ? 0 : AiRadioPreferences.Options.Where(o => IsTechnical(o.Id) && prefs[o.Id] > 0).Select(o => IntervalOf(prefs, o.Id)).DefaultIfEmpty(0).Min();
            if (shortest <= 0) return TechnicalSpacingSeconds;
            return Math.Max(Math.Min(60, TechnicalSpacingSeconds), Math.Min(TechnicalSpacingSeconds, (int)Math.Round(shortest * .75)));
        }

        /// <summary>
        /// Fairness: Ein Thema, das schon ein ganzes eigenes Intervall (mindestens 60 s) zu spät ist, wartet nicht länger auf das
        /// gemeinsame Technik-Budget. Monza 22.11.: Wetter 7, Stint 7 und Sprit 8½ Minuten zu spät, nie gesprochen.
        /// </summary>
        internal bool OverdueByItsInterval(string topic, DateTime now, AiRadioPreferences prefs) =>
            prefs != null && prefs[topic] > 0 && due.TryGetValue(topic, out var at) && now - at >= TimeSpan.FromSeconds(Math.Max(60, IntervalOf(prefs, topic)));

        /// <summary>Planmäßiger Abstand eines Themas ohne Streuung: automatisch nach Renndauer und Funkmenge, sonst wie eingestellt.</summary>
        internal int IntervalOf(AiRadioPreferences prefs, string topic)
        {
            if (prefs == null || prefs[topic] <= 0) return 0;
            return prefs.Automatic ? AutoRadioPlan.NominalSeconds(Span, topic, Amount) : prefs[topic];
        }

        /// <summary>
        /// Welcher fällige Bericht zuerst? Nicht der zuerst fällige, sondern der dringendste: Verspätung im Verhältnis zum eigenen
        /// Intervall, plus ein kleiner Vorrang für das, was im Rennen mehr zählt (Abstände, Stand, Fortschritt, Sprit vor Wetter).
        /// Ein 5-Minuten-Thema, das 5 Minuten zu spät ist, kommt so vor einem 2-Minuten-Thema, das 10 s zu spät ist.
        /// </summary>
        internal static double Urgency(string topic, double lateSeconds, int intervalSeconds)
        {
            double ratio = intervalSeconds > 0 ? Math.Max(0, lateSeconds) / intervalSeconds : 0;
            return ratio + RaceWeight(topic);
        }

        internal static double RaceWeight(string topic)
        {
            switch (topic)
            {
                case "ahead": case "behind": return .5;
                case "status": return .4;
                case "progress": case "fuel": return .3;
                case "tyres": case "pace": case "vehicle": return .2;
                case "stint": return .1;
                default: return 0;
            }
        }

        /// <summary>Rangfolge über alle Funksprüche; fällige Routine meldet sich hier an, damit andere ihr den Vortritt lassen.</summary>
        internal RadioArbiter Arbiter { get; } = new RadioArbiter();
        private bool interruptionHandled;
        /// <summary>
        /// LMU 21.11.: Von zehn fälligen Zwischenständen kam einer – jeder wartete im Zweikampf oder Verkehr, verfiel nach
        /// zehn Sekunden und wurde neu angesetzt. Rob: eingestellte Berichte kommen, nur eben in der nächsten ruhigen Lücke.
        /// Ab dieser Verspätung (der erste Stand nach dem Start sofort) wartet ein Bericht nicht mehr auf Zweikampf-Ruhe oder
        /// eine Hintergrund-Pause, sondern nur noch auf freien Funk, kein Bremsen und kein Gelb.
        /// </summary>
        internal const int GuaranteeLateSeconds = 30;
        private readonly Dictionary<string, DateTime> overdueSince = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private DateTime outstandingSince = DateTime.MinValue;
        private bool firstStatusPending;

        /// <summary>Abstand zum direkten Vorder- oder Hintermann: Robs eigener Kampf, im Zweikampf nicht zurückgehalten.</summary>
        internal static bool FightGap(string topic) => topic == "ahead" || topic == "behind";

        /// <summary>Abstand im Zweikampf: halbes Intervall, frühestens nach 30 s.</summary>
        internal static double BattleGapDelay(double delay) => delay <= 0 ? delay : Math.Max(30, delay / 2);

        internal bool Guaranteed(string topic, DateTime now) =>
            topic != null && overdueSince.TryGetValue(topic, out var since) && now >= since &&
            (now - since >= TimeSpan.FromSeconds(GuaranteeLateFor(topic)) || topic == "status" && firstStatusPending);

        /// <summary>
        /// Rob 23.11.: In spannenden Phasen (Zweikampf, letzte Runden) wartet die Technik, damit Platz für Zweikampf und Taktik
        /// bleibt – mit Automatik bis zu zwei Minuten, dann kommt sie trotzdem (gebündelt, wenn möglich). Sonst nach 30 s.
        /// </summary>
        internal const int TenseTechnicalGuaranteeSeconds = 120;
        /// <summary>Automatik: Mindestabstand zwischen zwei Technikberichten, neuer Versuch bei fehlendem Wert, Wetter-Erinnerung.</summary>
        internal const int AutomaticTechnicalSpacingSeconds = 60, EvidenceRetrySeconds = 60;
        internal static readonly TimeSpan WeatherReminder = TimeSpan.FromMinutes(15);
        private bool tenseHold;
        private int GuaranteeLateFor(string topic) => tenseHold && IsTechnical(topic) ? TenseTechnicalGuaranteeSeconds : GuaranteeLateSeconds;
        private readonly Dictionary<string,string> lastDeliveredText=new Dictionary<string,string>();
        private readonly Dictionary<string,DateTime> lastDeliveredUtc=new Dictionary<string,DateTime>();
        private string lastFuelMeasurement;
        private string outstandingFuelMeasurement;
        private readonly StintRadioMemory facts = new StintRadioMemory();
        private StintRadioMemory.Report outstandingFacts;
        public static bool OnConfirmedQualifyingPushLap(GameStateData gs)
        {
            return gs!=null && gs.SessionData.SessionType==SessionType.Qualify && gs.SessionData.CompletedLaps>0 &&
                !gs.PitData.OnOutLap && !gs.PitData.OnInLap && !gs.PitData.InPitlane &&
                !TrackAwareness.InRange(gs.PositionAndMotionData.CarSpeed,0,4.99).HasValue;
        }
        /// <summary>
        /// Was einen fertigen Routinebericht wirklich ungültig macht: Gelb und eine laufende Qualifying- oder Hotlap-Runde.
        /// Bremsen ist nur ein Grund zu warten (der Funk wartet ohnehin die Bremszone ab), kein Grund, den fertigen Bericht
        /// wegzuwerfen. (LMU 22.11.: Sprit 0 von 13, Reifen 1 von 9, Stint 0 von 7 Berichten im Rennen – sie wurden als
        /// zugesagte Berichte freigegeben und in derselben Sekunde im Zweikampf als „Hintergrundstatistik“ wieder verworfen;
        /// das behebt die Zustellung im Dienst, diese Regel verhindert dasselbe beim Bremsen.)
        /// </summary>
        public static bool InvalidatesRoutine(GameStateData gs)
        {return gs != null && gs.FlagData.isLocalYellow || OnConfirmedQualifyingPushLap(gs) || gs!=null && gs.SessionData.SessionType==SessionType.HotLap &&
            gs.SessionData.CurrentLapIsValid && !gs.PitData.OnOutLap && !gs.PitData.InPitlane;}
        /// <summary>
        /// LMU 22.11.: Ein Bericht lebte 6 s (Zwischenstand 10 s), der Rennkopf hält in 2-s-Schritten an, nach einem Sicherheitsfunk
        /// warten Daten 6 s – er verfiel fast immer, bevor er an der Reihe war. Jetzt darf er so lange auf die Lücke warten.
        /// </summary>
        internal const int RoutineLifetimeSeconds = 20, GuaranteedLifetimeSeconds = 30;
        public static bool BusyForRoutine(GameStateData gs)
        {return gs != null && gs.FlagData.isLocalYellow || OnConfirmedQualifyingPushLap(gs) || gs!=null && gs.SessionData.SessionType==SessionType.HotLap &&
            gs.SessionData.CurrentLapIsValid && !gs.PitData.OnOutLap && !gs.PitData.InPitlane || gs!=null && TrackAwareness.InRange(gs.ControlData.BrakePedal,.2,1).HasValue;}
        private bool UnchangedRoutine(string topic,string text,DateTime now)
        {
            if(topic=="status" || topic=="fuel" || topic=="progress") return false;
            string old;DateTime when;
            return lastDeliveredText.TryGetValue(topic,out old) && old==text && lastDeliveredUtc.TryGetValue(topic,out when) &&
                now>=when && now-when<TimeSpan.FromMinutes(10);
        }
        internal bool SameTimesheetAgain(string topic, string text, DateTime now) =>
            lastDeliveredText.TryGetValue(topic, out var old) && old == text && lastDeliveredUtc.TryGetValue(topic, out var when) &&
            now >= when && now - when < TimeSpan.FromMinutes(20);
        private WeatherReading lastWeather, outstandingWeather;
        private int progressReports, vehicleReports;
        // Rob 17.11.: jede Routine-Meldung mit 4–6 Formulierungen; Zähler je Thema ohne eigenen Katalog-Cursor.
        private readonly Dictionary<string, int> topicTurns = new Dictionary<string, int>(StringComparer.Ordinal);
        private int weatherVariant;
        private int session = int.MinValue;
        private readonly Random random;
        public AiRadioSchedule(int? seed=null) { random=seed.HasValue?new Random(seed.Value):new Random(); }

        /// <summary>Startphase des Rennens: keine Routine, bis sich das Feld beruhigt hat (siehe <see cref="RaceRhythm"/>).</summary>
        internal bool StartCalm;
        /// <summary>Rennlänge; verlängert oder verkürzt die eingestellten Abstände je Thema (nur ohne Automatik).</summary>
        internal RaceLength Length;
        /// <summary>Funkmenge; seit Rob 24.11. immer Normal (die Lage-Logik). Andere Werte nur noch in Tests des Funkplans.</summary>
        internal RadioAmount Amount = RadioAmount.Normal;
        /// <summary>Renndauer dieser Session, aus dem letzten Spielzustand.</summary>
        internal RaceSpan Span = RaceSpan.Practice;
        /// <summary>Anspannung 0–1: aus dem Rennkopf, sonst aus den Abständen nach vorn und hinten.</summary>
        internal double Tension = .45;

        private int Delay(AiRadioPreferences prefs, string topic)
        {
            if (prefs[topic] <= 0) return 0;
            if (!prefs.Automatic)
            {
                int delay = prefs.NextDelaySeconds(topic, random);
                return AiRadioPreferences.ApplyDriverScale(topic, delay, RaceRhythm.Scale(Length, topic));
            }
            int automatic = AutoRadioPlan.Seconds(Span, topic, Amount, Tension, random);
            return AiRadioPreferences.ApplyDriverScale(topic, automatic, DriverMemory.RoutineIntervalScale(topic));
        }

        /// <summary>Renndauer und Anspannung nachführen; die Anspannung bevorzugt den Rennkopf, wenn er frisch ist.</summary>
        private void ObserveRace(GameStateData gs, DateTime now)
        {
            Span = AutoRadioPlan.Span(gs);
            var mind = RaceMind.Latest;
            if (mind != null && mind.SessionId == gs.SessionData.SessionId && mind.Fresh(now)) { Tension = mind.Tension; return; }
            var s = gs.SessionData;
            float front = s.LapsDeltaFront == 0 ? s.TimeDeltaFront : -1, behind = s.LapsDeltaBehind == 0 ? s.TimeDeltaBehind : -1;
            Tension = gs.SessionData.SessionType == SessionType.Race
                ? RadioLoad.RawTension(front, behind, false, RaceAttention.Unknown, RacePhase.Middle, default(DriverMoodState)) : .2;
        }

        /// <summary>
        /// Nach der Startphase die fälligen Themen nacheinander einplanen statt alle auf einmal: Status zuerst, dann
        /// Vorder- und Hintermann, Rennfortschritt, Pace und zuletzt die technischen Themen.
        /// </summary>
        internal void StaggerAfterStart(DateTime settled, AiRadioPreferences prefs)
        {
            // Automatik (Rob 23.11.): Jedes eingeschaltete Thema kommt nach dem Start einmal, auch das Wetter im Sprint
            // („Wetter einmal am Start“); danach gilt der Abstand nach Renndauer und Spannung.
            string[] order = prefs.Automatic
                ? new[] { "status", "ahead", "behind", "weather", "progress", "pace", "fuel", "tyres", "vehicle", "stint" }
                : new[] { "status", "ahead", "behind", "progress", "pace", "fuel", "tyres", "vehicle", "stint", "weather" };
            DateTime slot = settled + RaceRhythm.FirstRoutineAfterSettle;
            foreach (string topic in order)
            {
                if (prefs[topic] == 0 || !due.TryGetValue(topic, out var at) || at > slot && !prefs.Automatic) continue;
                due[topic] = slot;
                slot += RaceRhythm.RoutineStep;
            }
            overdueSince.Clear();
            firstStatusPending = prefs["status"] > 0;
            LiveDiagnostics.Decision("routine", "staggered", "after_start_phase_" + Length.ToString().ToLowerInvariant());
        }
        internal static TeamMember MemberFor(string topic) =>
            topic == "weather" || topic == "tyres" || topic == "pace" || topic == "vehicle" ? TeamMember.Mik : TeamMember.Ben;
        public void Reset() { Arbiter.Reset(); facts.Clear(); outstandingFacts = null; due.Clear(); lastDeliveredText.Clear(); lastDeliveredUtc.Clear(); outstanding = lastRoutine = null; outstandingBundle.Clear(); lastFuelMeasurement = outstandingFuelMeasurement = null; interruptionHandled=false; lastReport = lastDeferral = lastTechnicalUtc = lastCalmPull = DateTime.MinValue; lastTechnicalTopic = null; technicalGapSeconds = 0; lastWeather = outstandingWeather = null; weatherVariant = 0; session = int.MinValue; lastFuelVerdict = null; overdueSince.Clear(); outstandingSince = DateTime.MinValue; firstStatusPending = false; }
        public void Observe(GameStateData gs, DateTime now, AiRadioPreferences prefs)
        {
            if (session != gs.SessionData.SessionId) { Reset(); session = gs.SessionData.SessionId; }
            ObserveRace(gs, now);
            foreach (var option in AiRadioPreferences.Options)
                if (!due.ContainsKey(option.Id)) due[option.Id] = now.AddSeconds(Delay(prefs, option.Id));
        }
        /// <summary>Ab diesem Anteil des Abstands darf ein Bericht in ein ruhiges Fenster vorgezogen werden.</summary>
        internal const double CalmPullShare = .6;
        /// <summary>Höchstens ein vorgezogener Bericht je so viele Sekunden.</summary>
        internal const int CalmPullSpacingSeconds = 25;
        private DateTime lastCalmPull = DateTime.MinValue;

        /// <summary>
        /// Rob 23.11.: „Halt zwischendurch die vorgegebenen regelmäßigen Funkberichte – sofern es aktuell nicht zu knapp ist, wenn
        /// Ruhe und Abstand da ist. Eine Logik und Erkenntnis einbauen!“ Im Pulk war ein Bericht oft genau dann fällig, wenn es eng
        /// wurde, und lief kurz danach in die nächste Kampfphase. Ist die Lage jetzt ruhig (Anspannung unter 0,3: mindestens etwa
        /// 2,5 s Luft nach vorn und hinten, kein Verkehr, kein Gelb), holt die Crew den Bericht vor, der seinem Termin am nächsten
        /// ist (mindestens 60 % seines Abstands vorbei) – ein Renningenieur nutzt die ruhige Runde, statt auf die Uhr zu warten.
        /// </summary>
        internal string PullIntoCalmWindow(GameStateData gs, DateTime now, AiRadioPreferences prefs)
        {
            if (gs == null || prefs == null || !prefs.Automatic || gs.SessionData.SessionType != SessionType.Race ||
                gs.SessionData.SessionPhase != SessionPhase.Green || gs.PitData.InPitlane || gs.FlagData.isLocalYellow || StartCalm ||
                Tension >= AutoRadioPlan.CalmBelow || Amount == RadioAmount.Quiet || outstanding != null ||
                now - lastCalmPull < TimeSpan.FromSeconds(CalmPullSpacingSeconds) ||
                due.Any(p => prefs[p.Key] > 0 && p.Value <= now)) return null;
            string best = null; double bestShare = 0;
            foreach (var p in due)
            {
                if (prefs[p.Key] <= 0 || p.Value <= now || TechnicalBudgetBlocks(p.Key, now, prefs)) continue;
                double interval = IntervalOf(prefs, p.Key);
                if (interval <= 0) continue;
                double share = 1 - (p.Value - now).TotalSeconds / interval;
                if (share >= CalmPullShare && share > bestShare) { best = p.Key; bestShare = share; }
            }
            if (best == null) return null;
            due[best] = now;
            lastCalmPull = now;
            LiveDiagnostics.Decision(best, "pulled_forward", "calm_window;tension=" + Math.Round(Tension, 2).ToString(System.Globalization.CultureInfo.InvariantCulture) +
                ";share=" + Math.Round(bestShare, 2).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return best;
        }

        /// <summary>Letzte Runde oder Zielflagge laut Rennkopf (frisch, gleiche Session).</summary>
        internal static bool LastLapQuiet(RaceSituation mind, GameStateData gs, DateTime now) =>
            mind != null && gs != null && mind.Fresh(now) && mind.SessionId == gs.SessionData.SessionId &&
            (mind.Phase == RacePhase.LastLap || mind.Phase == RacePhase.Finished);
        private readonly HashSet<string> lastLapQuiet = new HashSet<string>(StringComparer.Ordinal);
        private int lastLapQuietSession = int.MinValue, lastLapQuietLap = int.MinValue;
        private void QuietUntilNextLap(string topic, GameStateData gs)
        {
            if (gs == null) return;
            if (lastLapQuietSession != gs.SessionData.SessionId || lastLapQuietLap != gs.SessionData.CompletedLaps)
            { lastLapQuiet.Clear(); lastLapQuietSession = gs.SessionData.SessionId; lastLapQuietLap = gs.SessionData.CompletedLaps; }
            lastLapQuiet.Add(topic);
        }
        internal bool QuietThisLap(string topic, GameStateData gs) =>
            gs != null && lastLapQuietSession == gs.SessionData.SessionId && lastLapQuietLap == gs.SessionData.CompletedLaps && lastLapQuiet.Contains(topic);

        internal bool StatusIsOverdue(DateTime now, AiRadioPreferences prefs) => prefs["status"] > 0 &&
            (outstanding?.Topic == "status" || due.TryGetValue("status", out var next) && now - next >= TimeSpan.FromSeconds(20));
        public ObservedRaceCall Take(RaceDataContext ctx, AiRadioPreferences prefs, bool busy, Func<TeamMember,bool> memberEnabled = null, bool filterUnchanged = true,string busyReason = null)
        {
            var gs = ctx.GameState; DateTime now = ctx.NowUtc;
            if (gs != null) { RoutineLedger.Current.Session(gs.SessionData.SessionId, now); RoutineLedger.Current.Tick(now); }
            tenseHold = prefs.Automatic && gs != null && gs.SessionData.SessionType == SessionType.Race && RaceRadioDirector.SuppressBackgroundStatistics(ctx);
            if(lastRoutine!=null && lastRoutine.PlaybackInterrupted && !interruptionHandled)
            {
                due[lastRoutine.Topic]=now.AddSeconds(30);
                lastDeliveredText.Remove(lastRoutine.Topic);lastDeliveredUtc.Remove(lastRoutine.Topic);
                facts.Forget(lastRoutine.Topic);
                if (lastRoutine.Topic == "fuel") lastFuelMeasurement = null;
                interruptionHandled=true;
                LiveDiagnostics.Decision(lastRoutine.Topic,"deferred","routine_interrupted_recompose_after_30s");
            }
            if (outstanding != null)
            {
                if (outstanding.RaceStatus && outstanding.WasDeferred && !outstanding.IsReserved && !outstanding.DeliveryFailed &&
                    outstanding.DeliveryStartedUtc == DateTime.MinValue)
                    outstanding.RefreshBeforeSpeak(ctx);
                // LMU Sebring 24.11.: Reifen und Fahrzeugzustand galten als „mit dem Wetter gebündelt gesprochen“, der Wetterbericht
                // selbst wurde aber verworfen und nie abgespielt. Ein verworfener Bericht ist nicht gesprochen; seine Themen bleiben fällig.
                // RaceRoom Road America 02.12.: In der letzten Runde wurden status/ahead/behind/tyres/vehicle alle 5 s neu erkannt und
                // wieder verworfen (last_lap_only_essentials → requeued, ~40 Zeilen). In der letzten Runde und nach dem Ziel ruht das Thema.
                if (outstanding.DeliveryStartedUtc != DateTime.MinValue && outstanding.ConsumedOnly && LastLapQuiet(RaceMind.Latest, gs, now))
                {
                    LiveDiagnostics.Decision(outstanding.Topic, "suppressed", "last_lap_no_requeue", outstanding.Evidence);
                    due[outstanding.Topic] = now.AddSeconds(Delay(prefs, outstanding.Topic));
                    overdueSince.Remove(outstanding.Topic);
                    QuietUntilNextLap(outstanding.Topic, gs);
                    ReleaseBundle(outstanding, now);
                    outstanding = null;
                }
                else if (outstanding.DeliveryStartedUtc != DateTime.MinValue && outstanding.ConsumedOnly)
                {
                    LiveDiagnostics.Decision(outstanding.Topic, "requeued", "report_dropped_unspoken", outstanding.Evidence);
                    bool keep = prefs[outstanding.Topic] > 0 && outstandingSince != DateTime.MinValue;
                    due[outstanding.Topic] = now.AddSeconds(keep ? 5 : 30);
                    if (keep) overdueSince[outstanding.Topic] = outstandingSince; else overdueSince.Remove(outstanding.Topic);
                    ReleaseBundle(outstanding, now);
                    outstanding = null;
                }
                else if (outstanding.DeliveryStartedUtc != DateTime.MinValue)
                {
                    lastRoutine=outstanding;interruptionHandled=false;
                    RoutineLedger.Current.Spoken(outstanding.Topic,
                        overdueSince.TryGetValue(outstanding.Topic, out var plannedUtc) ? plannedUtc : outstandingSince, outstanding.DeliveryStartedUtc);
                    lastReport = outstanding.DeliveryStartedUtc;
                    lastDeliveredText[outstanding.Topic]=outstanding.Text;
                    lastDeliveredUtc[outstanding.Topic]=outstanding.DeliveryStartedUtc;
                    facts.Remember(outstanding.Topic, outstandingFacts, outstanding.DeliveryStartedUtc);
                    if (outstanding.Topic == "fuel") lastFuelMeasurement = outstandingFuelMeasurement;
                    if (outstanding.Topic == "weather" && outstandingWeather != null) lastWeather = outstandingWeather;
                    if (outstanding.Topic == "vehicle" && ctx.GameState != null && NumericDamageWatch.NothingNotable(ctx.GameState.CarDamageData) == false)
                        NoteDamageTold(IncidentWatch.DamageReport(ctx.GameState.CarDamageData, true, includeAdvice: false), outstanding.DeliveryStartedUtc);
                    if (IsTechnical(outstanding.Topic) && TechnicalSpacingSeconds > 0)
                    {
                        lastTechnicalUtc = outstanding.DeliveryStartedUtc; lastTechnicalTopic = outstanding.Topic;
                        // Automatik: Die Abstände je Thema sind schon lang; eine Minute zwischen zwei Technikberichten genügt gegen Häufung.
                        int spacing = prefs.Automatic ? AutomaticTechnicalSpacingSeconds : TechnicalSpacingFor(prefs);
                        technicalGapSeconds = spacing + random.Next(0, spacing / 3 + 1);
                    }
                    double next = Delay(prefs, outstanding.Topic);
                    if (FightGap(outstanding.Topic) && RaceRadioDirector.SuppressBackgroundStatistics(ctx)) next = BattleGapDelay(next);
                    due[outstanding.Topic] = lastReport.AddSeconds(next);
                    overdueSince.Remove(outstanding.Topic);
                    Arbiter.Done(outstanding.Topic);
                    if (outstanding.Topic == "status") firstStatusPending = false;
                    foreach (var b in outstandingBundle)
                    {
                        lastDeliveredText[b.Item1] = b.Item3; lastDeliveredUtc[b.Item1] = outstanding.DeliveryStartedUtc;
                        double bundledNext = Delay(prefs, b.Item1);
                        if (FightGap(b.Item1) && RaceRadioDirector.SuppressBackgroundStatistics(ctx)) bundledNext = BattleGapDelay(bundledNext);
                        due[b.Item1] = outstanding.DeliveryStartedUtc.AddSeconds(bundledNext);
                        overdueSince.Remove(b.Item1); Arbiter.Done(b.Item1);
                        if (b.Item1 == "status") firstStatusPending = false;
                        RoutineLedger.Current.Spoken(b.Item1, b.Item2, outstanding.DeliveryStartedUtc);
                        LiveDiagnostics.Decision(b.Item1, "delivered", "bundled_with_" + outstanding.Topic, b.Item3);
                    }
                    outstandingBundle.Clear();
                    outstanding = null;
                }
                else if (!outstanding.IsValid(gs, now) || prefs[outstanding.Topic] == 0 ||
                    (memberEnabled != null && !memberEnabled(outstanding.Member)))
                {
                    LiveDiagnostics.Decision(outstanding.Topic,"suppressed","report_expired_or_disabled",outstanding.Evidence);
                    // Mit frischen Zahlen neu ansetzen, ohne enge Schleife bei Sprachfehlern. Ein weiter eingestellter Bericht
                    // behält seine Verspätung und kommt dadurch spätestens als zugesagter Bericht.
                    bool keep = prefs[outstanding.Topic] > 0 && (memberEnabled == null || memberEnabled(outstanding.Member)) &&
                        outstandingSince != DateTime.MinValue;
                    // LMU 22.11.: Ein verfallener, weiter eingestellter Bericht kommt nach 5 s mit frischen Zahlen wieder (bisher 30 s –
                    // dazwischen lag oft die nächste Bremszone, und er verfiel erneut).
                    due[outstanding.Topic] = now.AddSeconds(outstanding.Topic == "status" || keep ? 5 : 30);
                    if (keep) overdueSince[outstanding.Topic] = outstandingSince; else overdueSince.Remove(outstanding.Topic);
                    foreach (var b in outstandingBundle) { due[b.Item1] = now.AddSeconds(5); overdueSince[b.Item1] = b.Item2; }
                    outstandingBundle.Clear();
                    outstanding = null;
                }
            }
            PullIntoCalmWindow(gs, now, prefs);
            foreach (var item in due.Where(p => prefs[p.Key] > 0 && p.Value <= now && !overdueSince.ContainsKey(p.Key)).ToArray())
            {
                overdueSince[item.Key] = item.Value;
                RoutineLedger.Current.Due(item.Key, IntervalOf(prefs, item.Key));
            }
            if (outstanding != null) outstanding.Guaranteed = Guaranteed(outstanding.Topic, now);
            bool race = gs?.SessionData.SessionType == SessionType.Race;
            bool statusOverdue = race && StatusIsOverdue(now, prefs);
            bool promised = race && (outstanding?.Guaranteed == true || outstanding == null && due.Any(p => prefs[p.Key] > 0 && p.Value <= now && Guaranteed(p.Key, now)));
            // Monza 22.11.: 8 s Funkstille gab es im Rennen nur 40 % der Zeit (Median zwischen zwei Funksprüchen 4,4 s). Wer schon
            // 20 s wartet, braucht nur noch eine kurze Lücke – die anderen lassen ihm ohnehin den Vortritt.
            bool claimed = race && due.Any(p => prefs[p.Key] > 0 && now - p.Value >= TimeSpan.FromSeconds(RadioArbiter.RoutineClaimSeconds));
            int quietSeconds = statusOverdue || promised || claimed ? 4 : QuietAfterRadioSeconds;
            bool recentRadio = ctx.Memory != null && ctx.Memory.HasRadioSince(TimeSpan.FromSeconds(quietSeconds), now);
            bool battleQuiet = RaceRadioDirector.SuppressBackgroundStatistics(ctx);
            // RaceRoom Monza 22.11.: Im Zweikampf und in den letzten Runden blieb auch der Abstand zum Vorder- und Hintermann
            // stumm (18 Berichte, 3 gespielt) – genau dann will Rob ihn hören. Er ist kein Hintergrund, sondern sein eigener Kampf.
            bool gapDue = race && due.Any(p => prefs[p.Key] > 0 && p.Value <= now && FightGap(p.Key));
            bool racingQuiet = !busy && !recentRadio && !promised && battleQuiet && !gapDue;
            // Rob 23.11.: Ein Bericht, der schon 20 s wartet, beansprucht den nächsten freien Moment – Kommentar, Lob und
            // Einordnungen lassen ihm den Vortritt (siehe RadioArbiter). Nur, wenn ihn allein der volle Funk aufhält, nicht Box,
            // Gelb, Start oder Zweikampf-Ruhe.
            if (gs != null && !StartCalm && gs.SessionData.SessionPhase == SessionPhase.Green && !gs.PitData.InPitlane && !gs.FlagData.isLocalYellow &&
                ctx.TelemetryAgeSeconds >= 0 && ctx.TelemetryAgeSeconds <= 1)
                foreach (var claim in due.Where(d => prefs[d.Key] > 0 && now - d.Value >= TimeSpan.FromSeconds(RadioArbiter.RoutineClaimSeconds)).ToArray())
                    if ((!battleQuiet || Guaranteed(claim.Key, now) || FightGap(claim.Key)) && !TechnicalBudgetBlocks(claim.Key, now, prefs) &&
                        (memberEnabled == null || memberEnabled(MemberFor(claim.Key))))
                        Arbiter.Note(claim.Key, RadioArbiter.Tier(claim.Key, 1), claim.Value, now);
            if (gs == null || busy || StartCalm || recentRadio || racingQuiet || BusyForRoutine(gs) || ctx.TelemetryAgeSeconds < 0 || ctx.TelemetryAgeSeconds > 1 ||
                (gs.SessionData.SessionType != SessionType.Race && !SessionLapObserver.Supported(gs.SessionData.SessionType)) || gs.SessionData.SessionPhase != SessionPhase.Green || gs.PitData.InPitlane ||
                now - lastReport < TimeSpan.FromSeconds(statusOverdue || promised ? 8 : RoutineSeparationSeconds))
            {
                if(due.Any(p=>prefs[p.Key]>0 && p.Value<=now) && now-lastDeferral>=TimeSpan.FromSeconds(15))
                {
                    string reason=busy?(busyReason??"channel_busy"):StartCalm?"race_start_phase":recentRadio?"recent_radio":racingQuiet?"close_battle_or_final_laps":gs!=null && gs.FlagData.isLocalYellow?"local_yellow":BusyForRoutine(gs)?"braking_or_qualifying_push":
                        ctx.TelemetryAgeSeconds<0 || ctx.TelemetryAgeSeconds>1?"telemetry_stale":"phase_pit_or_routine_spacing";
                    foreach(var item in due.Where(p=>prefs[p.Key]>0 && p.Value<=now))
                        LiveDiagnostics.Emit("routine.state",LiveDiagnostics.Data("topic",item.Key,"reason",reason,"due_utc",item.Value.ToString("o"),
                            "late_s",Math.Round((now-item.Value).TotalSeconds,3),"interval_s",IntervalOf(prefs,item.Key)));
                    LiveDiagnostics.Decision("routine","deferred",reason);
                    DriverMemory.RememberObservation("routine","deferred",reason,null,gs==null?int.MinValue:gs.SessionData.SessionId);
                    lastDeferral=now;
                }
                return null;
            }
            if (outstanding != null) return outstanding.TryReserve(now) ? outstanding : null;
            foreach (string topic in due.Where(kv => prefs[kv.Key] > 0 && kv.Value <= now && (!statusOverdue || kv.Key == "status") &&
                    (!battleQuiet || Guaranteed(kv.Key, now) || FightGap(kv.Key)))
                .OrderBy(kv => kv.Key == "status" && gs.SessionData.SessionType == SessionType.Race ? 0 : 1)
                .ThenByDescending(kv => Urgency(kv.Key, (now - kv.Value).TotalSeconds, IntervalOf(prefs, kv.Key)))
                .ThenBy(kv => kv.Value).Select(kv => kv.Key).ToArray())
            {
                // Technik-Budget: das Thema bleibt fällig und kommt, sobald die gemeinsame Pause vorbei ist.
                if (TechnicalBudgetBlocks(topic, now, prefs)) continue;
                if (QuietThisLap(topic, gs)) continue;
                bool promisedTopic = Guaranteed(topic, now);
                overdueSince.TryGetValue(topic, out var since);
                overdueSince.Remove(topic);
                double delay = Delay(prefs, topic);
                // Rob (Monza 22.11.): „Das muss häufiger kommen, wenn ich im Zweikampf bin.“ Im Zweikampf kommt der nächste
                // Abstandsbericht nach der halben Zeit, frühestens nach 30 s.
                if (battleQuiet && FightGap(topic)) delay = BattleGapDelay(delay);
                // Bathurst 17.11.: Restzeit im Training alle 3–4 Minuten ist zu oft. Außerhalb des Rennens höchstens alle 6 Minuten,
                // in den letzten 10 Minuten wieder im eingestellten Takt.
                var sd = ctx.GameState?.SessionData;
                if (topic == "progress" && sd != null && sd.SessionType != SessionType.Race &&
                    !(sd.SessionHasFixedTime && sd.SessionTimeRemaining > 0 && sd.SessionTimeRemaining < 600)) delay = Math.Max(delay, PracticeProgressSeconds);
                due[topic] = now.AddSeconds(delay);
                Arbiter.Done(topic); // kommt gleich als fertiger Bericht wieder (mit seiner Wartezeit) oder entfällt
                TeamMember member=MemberFor(topic);
                if (memberEnabled!=null && !memberEnabled(member)) continue;
                var cursor = topic == "fuel" ? fuelVariants : topic == "ahead" ? aheadVariants : topic == "behind" ? behindVariants : null;
                string gapGroup = topic == "ahead" ? "gap-front-measured" : topic == "behind" ? "gap-rear-measured" : null;
                int gapVariant = gapGroup == null ? 0 : cursor.Select(gapGroup, RadioPhraseCatalog.Current.Count(gapGroup));
                string variantGroup = topic == "fuel" ? FuelGroup(ctx) : gapGroup;
                int index = topic == "fuel" ? cursor.Select(variantGroup, RadioPhraseCatalog.Current.Count(variantGroup)) : topic == "tyres" ? tyreReports++ : topic == "progress" ? progressReports++ : topic == "vehicle" ? vehicleReports++ : gapGroup == null ? NextTurn(topic) : gapVariant;
                int composeVariant = gapGroup == null ? index : gapVariant * 2 + (cursor.Heard & 1);
                string text = Compose(topic, ctx, composeVariant, out var template);
                if (string.IsNullOrEmpty(text))
                {
                    LiveDiagnostics.Decision(topic, "suppressed", "insufficient_evidence");
                    // Automatik: Fehlt der Wert noch (z. B. erst drei saubere Runden), in einer Minute erneut versuchen statt ein ganzes Intervall später.
                    if (prefs.Automatic) due[topic] = now.AddSeconds(Math.Min(delay, EvidenceRetrySeconds));
                    continue;
                }
                if (topic == "fuel")
                {
                    // Bathurst 17.11.: „So reicht es nicht bis ins Ziel“ dreimal – das Urteil nur, wenn es sich geändert hat.
                    string verdict = FuelEstimate.From(ctx)?.Verdict();
                    if (verdict != null && verdict == lastFuelVerdict && text.Contains(" " + verdict)) text = text.Replace(" " + verdict, "");
                    else if (verdict != null) lastFuelVerdict = verdict;
                }
                // Wetter wie ein Ingenieur (Rob 17.11., Bathurst: zweimal „Luft 21,2 Grad, Strecke 25,4 Grad“ in sechs Minuten):
                // nur bei spürbarer Änderung erneut, und dann mit der Veränderung statt nackter Zahlen.
                if (topic == "weather")
                {
                    var reading = WeatherReading.From(gs);
                    // Aktiv meldet laut Cockpit auch unveränderte Werte im gewählten Intervall; nur Normal bündelt (AMS2 Spa 23.11.).
                    // Automatik: Unverändertes Wetter kommt in ruhigen Momenten höchstens alle 15 Minuten als Erinnerung.
                    bool weatherReminder = prefs.Automatic && (!lastDeliveredUtc.TryGetValue(topic, out var lastWeatherUtc) || now - lastWeatherUtc >= WeatherReminder);
                    if (filterUnchanged && !weatherReminder && reading != null && lastWeather != null && !reading.ChangedFrom(lastWeather))
                    {
                        LiveDiagnostics.Decision(topic, "suppressed", "weather_unchanged");
                        // Automatik: die Erinnerung nach 15 Minuten nicht um ein ganzes Intervall verpassen.
                        if (prefs.Automatic && lastDeliveredUtc.TryGetValue(topic, out var lastWeatherSaid) && lastWeatherSaid + WeatherReminder < due[topic])
                            due[topic] = lastWeatherSaid + WeatherReminder;
                        continue;
                    }
                    if (reading != null && lastWeather != null) text = reading.ChangeText(lastWeather, weatherVariant++) ?? text;
                    outstandingWeather = reading;
                }
                string fuelMeasurement = topic == "fuel" ? FuelMeasurementKey(ctx) : null;
                if (filterUnchanged && fuelMeasurement != null && fuelMeasurement == lastFuelMeasurement &&
                    lastDeliveredUtc.TryGetValue(topic, out var lastFuel) && now - lastFuel < TimeSpan.FromMinutes(10) &&
                    FuelUnchangedAcrossLaps(ctx))
                {
                    LiveDiagnostics.Decision(topic, "suppressed", "unchanged_fuel_measurement");
                    continue;
                }
                var measurement = StintRadioMemory.Capture(topic, ctx);
                // Rob 17.11. (Bathurst): „Rafa Rivera: 2:03,178 …“ kam zweimal, obwohl sich keine Zeit geändert hatte. Die
                // Zeitenliste außerhalb des Rennens ändert sich nur mit neuen Bestzeiten – gleicher Satz heißt gleiche Lage.
                bool timesheet = (topic == "ahead" || topic == "behind") && gs.SessionData.SessionType != SessionType.Race;
                if (timesheet && SameTimesheetAgain(topic, text, now))
                {
                    LiveDiagnostics.Decision(topic, "suppressed", "unchanged_timesheet");
                    continue;
                }
                // Automatik: Der Abstand nach Renndauer ist schon die Bündelung; ein unveränderter Bericht kommt in seinem Takt (Rob 23.11.:
                // „Auto in Ordnung“ und Stint fielen sonst jedes zweite Mal weg).
                if (filterUnchanged && !prefs.Automatic && !timesheet && (measurement != null ? facts.Unchanged(topic, measurement, now) : UnchangedRoutine(topic, text, now)))
                {
                    LiveDiagnostics.Decision(topic, "suppressed", "unchanged_routine_since_last_delivery");
                    continue;
                }
                string trend = facts.Trend(topic, measurement, now);
                if (trend != null) text += " " + trend;
                text = Bundle(topic, text, ctx, prefs, filterUnchanged, memberEnabled, now);
                var bundleParts = outstandingBundle.Where(b => b.Item4 >= 0).Select(b => new KeyValuePair<string, int>(b.Item1, b.Item4)).ToList();
                outstandingFacts = measurement;
                outstandingFuelMeasurement = fuelMeasurement;
                int overall = gs.SessionData.OverallPosition;
                bool raceStatus = topic == "status" && gs.SessionData.SessionType == SessionType.Race;
                // Daytona 26.12.: „claudio ciao liegt 1,8 Sekunden hinter dir“ hing an der Restzeit und kam 11 s nach der Messung; hinter Rob fuhr da ein anderer.
                bool inRace = gs.SessionData.SessionType == SessionType.Race;
                string bundledFront = inRace && outstandingBundle.Any(b => b.Item1 == "ahead" && b.Item4 >= 0) ? gs.SessionData.OpponentKeyInFront : null;
                string bundledRear = inRace && outstandingBundle.Any(b => b.Item1 == "behind" && b.Item4 >= 0) ? gs.SessionData.OpponentKeyBehind : null;
                bool overallSpoken = raceStatus && RaceRadioLanguage.SeparateClass(gs.SessionData) &&
                    overall > 0 && overall != gs.SessionData.ClassPosition;
                outstanding = new ObservedRaceCall { Topic=topic, Text=text, Evidence="configured_interval_current_measurements", Priority=raceStatus ? 3 : 1, VariantCursor=cursor,
                    ReferenceTemplate=template, RaceStatus=raceStatus, StatusVariant=composeVariant,
                    Member=topic == "weather" || topic == "tyres" || topic == "pace" || topic == "vehicle" ? TeamMember.Mik : TeamMember.Ben,
                    AdditionalValidity=live=>(raceStatus ? !live.FlagData.isLocalYellow : !InvalidatesRoutine(live)) &&
                        (bundledFront == null || live.SessionData.OpponentKeyInFront == bundledFront) &&
                        (bundledRear == null || live.SessionData.OpponentKeyBehind == bundledRear) &&
                        (!overallSpoken || live.SessionData.OverallPosition == overall),
                    Position=topic == "status" ? gs.SessionData.ClassPosition : -1,
                    SessionId=gs.SessionData.SessionId, SessionType=gs.SessionData.SessionType, DetectedUtc=now, ExpiresUtc=now.AddSeconds(promisedTopic ? GuaranteedLifetimeSeconds : RoutineLifetimeSeconds),
                    Guaranteed=promisedTopic, BundleParts=bundleParts.Count == 0 ? null : bundleParts };
                outstandingSince = since == default(DateTime) ? now : since;
                Arbiter.Note(topic, RadioArbiter.Tier(topic, 1), outstandingSince, now);
                if (gs.SessionData.SessionType == SessionType.Race && (topic == "ahead" || topic == "behind"))
                    outstanding.IncludeNeighbour(ctx, topic == "ahead", false);
                if (variantGroup != null && template != null) outstanding.BindVariant(cursor, variantGroup, index);
                LiveDiagnostics.Decision(topic,"detected",outstanding.Evidence,text,outstanding.EventId);
                return outstanding.TryReserve(now) ? outstanding : null;
            }
            return null;
        }
        public void NoteRadio(DateTime now) { lastReport = now; }

        private static string FuelMeasurementKey(RaceDataContext context)
        {
            float perLap = context.Memory?.AverageFuelPerLap() ?? -1;
            float litres = context.GameState.FuelData.FuelLeft;
            return Number(litres) + (Good(perLap, .1, 100) ? "|" + Number(litres / perLap) : "");
        }
        /// <summary>Kurze, abwechselnde Formulierung der geschätzten Hochrechnung; immer als Schätzung erkennbar.</summary>
        internal static string FuelEstimateLine(float perLap, float laps, int variant)
        {
            string l = Number(perLap), r = ((int)Math.Floor(laps)).ToString(RadioLanguage.Culture);
            return Of(variant,
                RadioLanguage.T("Grob geschätzt " + l + " Liter pro Runde, das wird mit jeder Kurve genauer.",
                    "Rough estimate " + l + " litres a lap, it sharpens every corner.", "Estimación aproximada: " + l + " litros por vuelta, se afina en cada curva."),
                RadioLanguage.T("Hochgerechnet etwa " + l + " Liter pro Runde, noch eine Schätzung.",
                    "Projected about " + l + " litres a lap, still an estimate.", "Proyectado unos " + l + " litros por vuelta, aún es una estimación."),
                RadioLanguage.T("Erste Schätzung: rund " + l + " Liter pro Runde, reicht damit für etwa " + r + " Runden.",
                    "First estimate: around " + l + " litres a lap, good for about " + r + " laps.", "Primera estimación: unos " + l + " litros por vuelta, da para unas " + r + " vueltas."),
                RadioLanguage.T("Nach den bisherigen Metern geschätzt " + l + " Liter pro Runde, gemessen ist es noch nicht.",
                    "Going by the distance so far, an estimated " + l + " litres a lap, not measured yet.", "Por los metros recorridos, estimados " + l + " litros por vuelta, aún sin medir."),
                RadioLanguage.T("Vorläufig etwa " + l + " Liter pro Runde. Die echte Messung kommt nach der ersten vollen Runde.",
                    "Provisionally about " + l + " litres a lap. The real figure comes after the first full lap.", "Provisionalmente unos " + l + " litros por vuelta. La medida real llega tras la primera vuelta completa."),
                RadioLanguage.T("Schätzwert: " + l + " Liter pro Runde, das wären rund " + r + " Runden. Noch nicht gemessen.",
                    "Estimate: " + l + " litres a lap, roughly " + r + " laps. Not measured yet.", "Estimación: " + l + " litros por vuelta, unas " + r + " vueltas. Aún sin medir."));
        }
        private static string FuelGroup(RaceDataContext ctx) =>
            Good(ctx.Memory?.AverageFuelPerLap() ?? -1, .1, 100) ? "fuel-range" : "fuel-tank";

        private static bool FuelUnchangedAcrossLaps(RaceDataContext context)
        {
            var laps = context.Memory?.GetLaps(3);
            float litres = context.GameState.FuelData.FuelLeft;
            return laps?.Count == 3 && laps[2].LapNumber == context.GameState.SessionData.CompletedLaps &&
                laps[0].LapNumber == laps[2].LapNumber - 2 &&
                laps.All(lap => lap.Valid && !lap.InPitLap && Math.Abs(lap.FuelAtEnd - litres) < .05f);
        }
        // Telemetry thread only, after a native report actually starts. Detection alone never postpones a routine.
        public void NoteRelatedReport(string topic,DateTime delivered,AiRadioPreferences prefs)
        {
            if(topic!="ahead" && topic!="behind" || prefs==null)return;
            due[topic]=delivered.AddSeconds(Delay(prefs,topic));
            lastReport=delivered;
            if(outstanding!=null && outstanding.Topic==topic && outstanding.DeliveryStartedUtc==DateTime.MinValue) {
                outstanding.ExpiresUtc=delivered.AddTicks(-1);outstanding=null;
            }
        }
        private static string Number(double n) { return n.ToString("0.0", RadioLanguage.Culture); }
        private string lastFuelVerdict;
        /// <summary>Über diesem Abstand (s) ist ein Gegner im Rennen weder Zweikampf noch Ziel – keine Abstandsmeldung.</summary>
        internal const float MaxRelevantGap = 20f;
        /// <summary>Restzeit außerhalb des Rennens höchstens so oft (Sekunden).</summary>
        internal const double PracticeProgressSeconds = 360;

        private int NextTurn(string topic) { topicTurns.TryGetValue(topic, out int n); topicTurns[topic] = n + 1; return n; }

        private static readonly object damageGate = new object();
        private static string damageTold; private static DateTime damageToldUtc = DateTime.MinValue;
        /// <summary>Schadensbefund (kurz, ohne Rat), der gerade gemeldet wurde.</summary>
        internal static void NoteDamageTold(string brief, DateTime now) { lock (damageGate) { damageTold = brief; damageToldUtc = now; } }
        internal static bool DamageRecentlyTold(string brief, DateTime now)
        {
            lock (damageGate) return brief != null && brief == damageTold && now >= damageToldUtc && now - damageToldUtc < TimeSpan.FromMinutes(10);
        }
        internal static void ResetDamageTold() { lock (damageGate) { damageTold = null; damageToldUtc = DateTime.MinValue; } }

        /// <summary>Wetter und Fahrzeugzustand haben nichts miteinander zu tun – sie werden nicht in einem Satz gebündelt.</summary>
        internal static bool BundleCompatible(string primary, string extra) =>
            !(primary == "weather" && extra == "vehicle" || primary == "vehicle" && extra == "weather");

        /// <summary>Wählt Formulierung Nummer <paramref name="variant"/> (zyklisch) aus mehreren gleichwertigen.</summary>
        internal static string Of(int variant, params string[] options) => RadioVariants.At(variant, options);

        /// <summary>0.49: Der Tank reicht mit gemessenem Verbrauch mehr als doppelt (plus zwei Runden) bis ins Ziel – Reichweite sagt dann nichts.</summary>
        internal static bool BothReachFinish(float fuelLaps, float energyLaps, FuelEstimate outlook) =>
            outlook != null && !outlook.ProvisionalConsumption && outlook.LapsRemaining > 0 && outlook.LapsRemaining < 1000 &&
            !float.IsNaN(fuelLaps) && fuelLaps >= outlook.LapsRemaining + 1 && !float.IsNaN(energyLaps) && energyLaps >= outlook.LapsRemaining + 1;

        internal static bool PlentyOfFuel(float rangeLaps, FuelEstimate outlook) =>
            outlook != null && !outlook.ProvisionalConsumption && outlook.LapsRemaining > 0 && outlook.LapsRemaining < 1000 &&
            !float.IsNaN(rangeLaps) && rangeLaps >= 2 * outlook.LapsRemaining + 2;

        /// <summary>
        /// 0.43 A7 (AMS2 Jerez 30.11., 19:21:11): „Aktuell Platz 1 in der Zeitenliste“ mit 1:48,020, obwohl Mik vorher SrAdolfos
        /// 1:47,595 genannt hatte. SrAdolfo hatte die Session um 19:18:07 verlassen. Der Platz bleibt der der Sim, der Abgang wird gesagt.
        /// </summary>
        internal static string WithDeparted(Field.FieldDeparted gone, bool names, string text)
        {
            if (gone == null || string.IsNullOrEmpty(text)) return text;
            string lap = LocalAnswers.LapTime(gone.BestLap);
            // 0.54 (Istanbul 21.12.): „meps war mit 1:28,620 schneller, ist aber nicht mehr in der Session“ kam fünfmal wörtlich gleich.
            if (!DepartedNews((gone.Name ?? "") + "|" + lap, PhraseMemory.Clock())) return text;
            string who = names && !string.IsNullOrWhiteSpace(gone.Name) ? RadioPhraseCatalog.SafeRivalName(gone.Name) : "";
            bool named = !string.IsNullOrWhiteSpace(who);
            if (!named) who = RadioLanguage.T("Ein Fahrer", "One driver", "Un piloto");
            return text + " " + RadioVariants.Pick("timesheet-departed",
                RadioLanguage.T(who + " war mit " + lap + " schneller, ist aber nicht mehr in der Session.", who + " was quicker with " + lap + " but has left the session.", who + " fue más rápido con " + lap + ", pero ya no está en la sesión."),
                RadioLanguage.T(who + " hatte " + lap + ", hat die Session aber verlassen.", who + " had " + lap + " but has left the session.", who + " tenía " + lap + ", pero ha dejado la sesión."),
                RadioLanguage.T(who + " mit " + lap + " war vor dir, ist aber schon gegangen.", who + " was ahead with " + lap + " but has already left.", who + " estaba delante con " + lap + ", pero ya se ha ido."),
                RadioLanguage.T("Die " + lap + " von " + (named ? who : "vorhin") + " zählt nicht mehr, der Fahrer ist weg.", "The " + lap + (named ? " by " + who : " from earlier") + " no longer counts, the driver has left.", "El " + lap + (named ? " de " + who : " de antes") + " ya no cuenta, el piloto se ha ido."),
                RadioLanguage.T(who + " lag mit " + lap + " vor dir, steht aber nicht mehr in der Liste.", who + " was ahead of you on " + lap + " but is off the list now.", who + " iba por delante con " + lap + ", pero ya no está en la lista."),
                RadioLanguage.T(who + " fuhr " + lap + ", fährt aber nicht mehr mit.", who + " did " + lap + " but isn't running any more.", who + " hizo " + lap + ", pero ya no participa."));
        }

        private static readonly object departedGate = new object();
        private static string departedKey; private static DateTime departedUtc = DateTime.MinValue;
        /// <summary>Den schnelleren Fahrer, der gegangen ist, einmal nennen, dann zwölf Minuten nicht mehr (45 s Spielraum fürs Auffrischen vor dem Sprechen).</summary>
        internal static bool DepartedNews(string key, DateTime now)
        {
            lock (departedGate)
            {
                bool same = key == departedKey && now >= departedUtc && now - departedUtc < TimeSpan.FromMinutes(12);
                if (!same) { departedKey = key; departedUtc = now; return true; }
                return now - departedUtc < TimeSpan.FromSeconds(45);
            }
        }

        private static string Capitalize(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }
        private static bool Good(double n, double min, double max) { return !double.IsNaN(n) && !double.IsInfinity(n) && n >= min && n <= max; }
        /// <summary>
        /// Routine-Technikcheck wie ein Ingenieur (Rob 17.11.: „zu viele technische Details“): Ist alles im grünen Bereich,
        /// genügt ein Satz ohne Zahlen. Nur was auffällt – Schaden ab 1 %, Wasser/Öl ab 90 % der Grenze des Fahrzeugs (darüber: „über der Grenze“,
        /// RaceRoom 20.11. sagte bei 115,9 zu 100 Grad noch „nah an der Grenze“),
        /// Bremsen über der Heiß-Schwelle – wird mit Wert genannt. Ohne beurteilbare Werte bleibt der bisherige Bericht.
        /// </summary>
        internal static string VehicleCheck(GameStateData gs, int variant)
        {
            var e = gs.EngineData; var t = gs.TyreData; var cls = gs.carClass;
            bool? clean = NumericDamageWatch.NothingNotable(gs.CarDamageData);
            // 0.53.2 (iRacing Donington 11.12.): Nach Einschlag und Meatball kam „Auto ist in Ordnung: kein nennenswerter Schaden“.
            // Solange die Rennleitung Reparatur verlangt oder Reparaturzeit offen ist, gibt es kein „alles in Ordnung“.
            if (clean == true && (gs.PenaltiesData != null && gs.PenaltiesData.HasMeatballFlag ||
                gs.CarDamageData != null && (gs.CarDamageData.RepairRequired == true || gs.CarDamageData.RepairSecondsRequired > 0))) clean = null;
            bool water = Good(e.EngineWaterTemp, 1, 200), oil = Good(e.EngineOilTemp, 1, 250);
            float waterLimit = cls != null ? cls.maxSafeWaterTemp : -1, oilLimit = cls != null ? cls.maxSafeOilTemp : -1;
            if (clean == null || !water && !oil || water && !(waterLimit > 0) || oil && !(oilLimit > 0)) return null;
            var issues = new List<string>();
            bool damageQuiet = false;
            if (clean == false)
            {
                string damage = IncidentWatch.DamageReport(gs.CarDamageData, true, includeAdvice: false);
                // 0.50 (iRacing Suzuka 06.12.): Derselbe Schadensbefund stand alle paar Sekunden wieder an, auch im Wetterbericht. Was Mik
                // gerade gemeldet hat, wiederholt der Technikcheck erst, wenn es sich ändert (spätestens nach zehn Minuten).
                if (!string.IsNullOrWhiteSpace(damage) && !DamageRecentlyTold(damage, DateTime.UtcNow)) issues.Add(damage.TrimEnd('.'));
                else if (!string.IsNullOrWhiteSpace(damage)) damageQuiet = true;
            }
            if (water && e.EngineWaterTemp >= .9f * waterLimit)
                issues.Add(e.EngineWaterTemp > waterLimit
                    ? RadioLanguage.T("Wasser " + Number(e.EngineWaterTemp) + " Grad, über der Grenze von " + Math.Round(waterLimit),
                        "water " + Number(e.EngineWaterTemp) + " degrees, above the " + Math.Round(waterLimit) + " limit",
                        "agua " + Number(e.EngineWaterTemp) + " grados, por encima del límite de " + Math.Round(waterLimit))
                    : RadioLanguage.T("Wasser " + Number(e.EngineWaterTemp) + " Grad, nah an der Grenze von " + Math.Round(waterLimit),
                        "water " + Number(e.EngineWaterTemp) + " degrees, close to the " + Math.Round(waterLimit) + " limit",
                        "agua " + Number(e.EngineWaterTemp) + " grados, cerca del límite de " + Math.Round(waterLimit)));
            if (oil && e.EngineOilTemp >= .9f * oilLimit)
                issues.Add(e.EngineOilTemp > oilLimit
                    ? RadioLanguage.T("Öl " + Number(e.EngineOilTemp) + " Grad, über der Grenze von " + Math.Round(oilLimit),
                        "oil " + Number(e.EngineOilTemp) + " degrees, above the " + Math.Round(oilLimit) + " limit",
                        "aceite " + Number(e.EngineOilTemp) + " grados, por encima del límite de " + Math.Round(oilLimit))
                    : RadioLanguage.T("Öl " + Number(e.EngineOilTemp) + " Grad, nah an der Grenze von " + Math.Round(oilLimit),
                        "oil " + Number(e.EngineOilTemp) + " degrees, close to the " + Math.Round(oilLimit) + " limit",
                        "aceite " + Number(e.EngineOilTemp) + " grados, cerca del límite de " + Math.Round(oilLimit)));
            float[] brakes = { t.LeftFrontBrakeTemp, t.RightFrontBrakeTemp, t.LeftRearBrakeTemp, t.RightRearBrakeTemp };
            float hot = cls != null ? cls.maxHotBrakeTemp : -1;
            bool brakesKnown = hot > 0 && brakes.All(b => Good(b, 1, 1500));
            if (brakesKnown && brakes.Max() > hot)
                issues.Add(RadioLanguage.T("Bremsen sehr heiß, bis " + Math.Round(brakes.Max()) + " Grad", "brakes very hot, up to " + Math.Round(brakes.Max()) + " degrees",
                    "frenos muy calientes, hasta " + Math.Round(brakes.Max()) + " grados"));
            if (issues.Count > 0) return Capitalize(string.Join(". ", issues.Select(Capitalize))) + ".";
            if (damageQuiet) return ""; // nichts Neues: kein Bericht (und kein „alles in Ordnung“ bei offenem Schaden)
            string what = brakesKnown ? RadioLanguage.T("Motor und Bremsen", "engine and brakes", "motor y frenos") : RadioLanguage.T("Motor", "engine", "motor");
            switch (((variant % 5) + 5) % 5)
            {
                case 3: return RadioLanguage.T("Alles stabil am Auto, keine Auffälligkeiten.", "All stable on the car, nothing unusual.", "Todo estable en el coche, nada raro.");
                case 4: return RadioLanguage.T("Kurzer Blick auf die Technik: nichts Auffälliges, alles im Rahmen.", "Quick look at the systems: nothing unusual, all within range.", "Vistazo técnico: nada fuera de lo normal, todo en rango.");
                case 1: return RadioLanguage.T("Technik-Check: alles im grünen Bereich.", "Tech check: everything in the green.", "Chequeo técnico: todo en verde.");
                case 2: return RadioLanguage.T("Vom Auto gibt's nichts zu melden: kein Schaden, Temperaturen passen.", "Nothing to report on the car: no damage, temperatures fine.", "Nada que reportar del coche: sin daños, temperaturas bien.");
                default: return RadioLanguage.T("Auto ist in Ordnung: kein nennenswerter Schaden, " + what + " im grünen Bereich.",
                    "Car is fine: no significant damage, " + what + " in the green.", "El coche está bien: sin daños relevantes, " + what + " en verde.");
            }
        }

        public static string VehicleReport(GameStateData gs, bool brief = false)
        {
            var parts=new List<string>();var d=gs.CarDamageData;
            string damage=IncidentWatch.DamageReport(d, brief, includeAdvice: !brief);if(!string.IsNullOrWhiteSpace(damage))parts.Add(damage);
            var e=gs.EngineData;
            bool water = Good(e.EngineWaterTemp,1,200), oil = Good(e.EngineOilTemp,1,250);
            if (brief && water && oil)
                parts.Add(RadioLanguage.T("Wasser ", "Water ", "Agua ") + Math.Round(e.EngineWaterTemp) + RadioLanguage.T(", Öl ", ", oil ", ", aceite ") + Math.Round(e.EngineOilTemp) + RadioLanguage.T(" Grad.", " degrees.", " grados."));
            else
            {
                if(water)parts.Add(RadioLanguage.T("Wasser ", "Water ", "Agua ")+Number(e.EngineWaterTemp)+RadioLanguage.T(" Grad.", " degrees.", " grados."));
                if(oil)parts.Add(RadioLanguage.T("Öl ", "Oil ", "Aceite ")+Number(e.EngineOilTemp)+RadioLanguage.T(" Grad.", " degrees.", " grados."));
            }
            var t=gs.TyreData;float[] brakes={t.LeftFrontBrakeTemp,t.RightFrontBrakeTemp,t.LeftRearBrakeTemp,t.RightRearBrakeTemp};
            if(brakes.All(b=>Good(b,1,1500)))parts.Add(brief ? RadioLanguage.T("Bremsen bis ", "Brakes up to ", "Frenos hasta ") + Math.Round(brakes.Max()) + RadioLanguage.T(" Grad.", " degrees.", " grados.") :
                RadioLanguage.T("Höchste Bremstemperatur ", "Peak brake temperature ", "Temperatura máxima de frenos ")+Number(brakes.Max())+RadioLanguage.T(" Grad.", " degrees.", " grados."));
            if(t.TyreWearActive && (!brief || parts.Count == 0)) { float[] wear={t.FrontLeftPercentWear,t.FrontRightPercentWear,t.RearLeftPercentWear,t.RearRightPercentWear};
                if(wear.All(w=>Good(w,0,100)))parts.Add(RadioLanguage.T("Höchster Reifenverschleiß ", "Highest tyre wear ", "Desgaste máximo de neumáticos ")+Number(wear.Max())+RadioLanguage.T(" Prozent.", " percent.", " por ciento.")); }
            return parts.Count>0?string.Join(" ",parts):null;
        }

        /// <summary>Einmalige Meldung, wenn die Sim Verbrauch oder Verschleiß nicht bewegt (z. B. serverseitig ausgeschaltet).</summary>
        internal static string FrozenNotice(SimChannel c, string litres)
        {
            if (c == SimChannel.Fuel)
                return RadioLanguage.T("Der Tank steht seit über einer Minute Fahrt bei " + litres + " Litern. Verbrauch ist hier offenbar aus, zum Sprit melde ich mich erst wieder, wenn er sich bewegt.",
                    "Fuel has been stuck at " + litres + " litres for over a minute of driving. Consumption seems to be off here, I'll only report fuel again once it moves.",
                    "El depósito lleva más de un minuto en " + litres + " litros. El consumo parece desactivado, no volveré a hablar de combustible hasta que se mueva.");
            // iRacing MX-5 28.11.: iRacing meldet Verschleiß nur beim Boxenstopp – „offenbar aus“ war falsch.
            if (Game.gameType == GameType.IRACING)
                // IR3: Auch die Temperaturen misst iRacing nur beim Halt; dort sagt Mik das Reifenbild.
                return RadioLanguage.T("iRacing misst Reifenverschleiß und Temperaturen erst beim Halt in der Box. Dann sage ich dir das Reifenbild, bis dahin gehe ich nach den Rundenzeiten.",
                    "iRacing only measures tyre wear and temperatures when you stop in the box. I'll give you the tyre picture then, until then I go by lap times.",
                    "iRacing solo mide el desgaste y las temperaturas al parar en boxes. Te daré el estado de los neumáticos entonces; hasta ahí me guío por los tiempos.");
            return RadioLanguage.T("Die Reifen zeigen keinen Verschleiß. Der ist hier offenbar aus, dazu melde ich mich erst wieder, wenn sich etwas tut.",
                "The tyres show no wear. It seems to be off here, I'll only report tyres again once something changes.",
                "Los neumáticos no muestran desgaste. Parece desactivado, no volveré a hablar de ellos hasta que cambie algo.");
        }

        /// <summary>
        /// Rob 23.11.: Mit zehn eingeschalteten Berichten (Status, Vorder- und Hintermann und Sprit alle 120 s usw.) wären rund
        /// 140 Funksprüche in 40 Minuten nötig gewesen – bei mindestens 20 s Abstand passen aber nur 120, dazu kam die Technikpause.
        /// Berichte fielen deshalb zwangsläufig aus. Wie eine echte Crew sagt jetzt ein Sprecher fällige Berichte in einem Funkspruch:
        /// „P3. Vorne Kozmy 1,8, hinten JJ 0,9. Nach dieser Runde noch 12.“ Nur derselbe Sprecher, höchstens drei, kurz genug.
        /// </summary>
        private string Bundle(string primary, string text, RaceDataContext ctx, AiRadioPreferences prefs, bool filterUnchanged,
            Func<TeamMember, bool> memberEnabled, DateTime now)
        {
            outstandingBundle.Clear();
            var gs = ctx.GameState;
            if (gs == null || gs.SessionData.SessionType != SessionType.Race || string.IsNullOrEmpty(text)) return text;
            var member = MemberFor(primary);
            bool closeFight = RadioVariants.Brief;
            int maxChars = closeFight ? MaxFightBundleChars : MaxBundleChars;
            var candidates = due.Where(p => p.Key != primary && (!closeFight || FightGap(p.Key)) && prefs[p.Key] > 0 && MemberFor(p.Key) == member && BundleCompatible(primary, p.Key) &&
                    p.Value <= now.AddSeconds(BundleAheadSeconds) && (memberEnabled == null || memberEnabled(member)) &&
                    // Normal bündelt unveränderte Technik und Wetter ohnehin; dort keine Technik zusätzlich mitsagen.
                    !(filterUnchanged && !prefs.Automatic && IsTechnical(p.Key)))
                // 0.54: Der Satz ist kurz, also kommt der eigene Zweikampf (Vorder-/Hintermann) zuerst hinein und nicht das, was am längsten wartet.
                .OrderBy(p => FightGap(p.Key) ? 0 : 1).ThenBy(p => p.Value).Select(p => p.Key).ToArray();
            foreach (string extra in candidates)
            {
                if (outstandingBundle.Count >= MaxBundle - 1) break;
                DateTime planned = overdueSince.TryGetValue(extra, out var since) ? since : due[extra];
                // Der Rennstatus nennt den Rennfortschritt oft schon mit: dann gilt er als gesagt, ohne Wiederholung.
                string said = Compose(extra, ctx, 0);
                if (!string.IsNullOrEmpty(said) && text.Contains(said))
                {
                    outstandingBundle.Add(Tuple.Create(extra, planned, said, -1));
                    due[extra] = now.AddSeconds(Math.Max(30, IntervalOf(prefs, extra) / 2)); overdueSince.Remove(extra);
                    continue;
                }
                int variant = NextTurn(extra);
                string part = Compose(extra, ctx, variant);
                if (string.IsNullOrEmpty(part) || text.Length + 1 + part.Length > maxChars) continue;
                outstandingBundle.Add(Tuple.Create(extra, planned, part, variant));
                // Bis zur Wiedergabe nicht erneut einplanen; kommt der Funkspruch nicht, ist der Bericht nach 5 s wieder dran.
                due[extra] = now.AddSeconds(Math.Max(30, IntervalOf(prefs, extra) / 2));
                overdueSince.Remove(extra);
                text += " " + part;
            }
            return text;
        }

        /// <summary>Für Tests: Themen, die im ausstehenden Funkspruch mitgesagt werden.</summary>
        internal IEnumerable<string> BundledTopics => outstandingBundle.Select(b => b.Item1).ToArray();

        /// <summary>Eines der zehn regelmäßigen Berichtsthemen (Rennstatus, Wetter, Sprit, …).</summary>
        internal static bool IsRoutineTopic(string topic) => topic != null && Array.Exists(AiRadioPreferences.Options, o => o.Id == topic);

        /// <summary>
        /// Rob 23.11. (RaceRoom Hockenheim): Der Rennstatus wurde verworfen, weil Ben eben den Platz gesagt hatte – der mitgebündelte
        /// Abstand zum Vordermann galt trotzdem als gesprochen und fiel stillschweigend weg. Wird ein Routinebericht verworfen,
        /// bleiben die mitgebündelten Themen fällig und kommen nach 5 s mit frischen Zahlen.
        /// </summary>
        internal void ReleaseBundle(ObservedRaceCall call, DateTime now)
        {
            if (call == null || !ReferenceEquals(call, outstanding) || outstandingBundle.Count == 0) return;
            foreach (var b in outstandingBundle)
            {
                due[b.Item1] = now.AddSeconds(5);
                overdueSince[b.Item1] = b.Item2;
                LiveDiagnostics.Decision(b.Item1, "requeued", "bundle_host_dropped:" + call.Topic, b.Item3);
            }
            outstandingBundle.Clear();
        }

        public static string Compose(string topic, RaceDataContext ctx, int variant = 0) => Compose(topic, ctx, variant, out _);

        private static string Compose(string topic, RaceDataContext ctx, int variant, out string template)
        {
            template = null;
            var gs = ctx.GameState;
            if (topic == "ahead" || topic == "behind")
            {
                bool ahead = topic == "ahead"; var op = RaceDataTools.Neighbour(gs, ahead);
                if (gs.SessionData.SessionType != SessionType.Race)
                {
                    if (op == null || !op.IsActive || ctx.Tracks != null && !ctx.Tracks.OpponentFresh(ctx, op) ||
                        !Good(op.CurrentBestLapTime,10,3600) || !Good(gs.SessionData.PlayerLapTimeSessionBest,10,3600)) return null;
                    // AMS2 Istanbul 21.12.: „Scar steht bei 1:46,674, 16,6 Sekunden schneller als du“ – die eigene Zeit war 1:30,041.
                    if (!TimesheetProof.Neighbour(gs.SessionData.PlayerLapTimeSessionBest, op.CurrentBestLapTime, ahead)) return null;
                    float difference = Math.Abs(op.CurrentBestLapTime-gs.SessionData.PlayerLapTimeSessionBest);
                    string qualifyingName = ctx.SendDriverNames && op.CanUseName ? RadioPhraseCatalog.SafeRivalName(op.DriverRawName) : "";
                    string lap = LocalAnswers.LapTime(op.CurrentBestLapTime), diff = Number(difference);
                    bool named = qualifyingName.Length > 0;
                    string who = named ? qualifyingName : (ahead ? RadioLanguage.T("Der Nächste vor dir", "The next car ahead", "El siguiente por delante") : RadioLanguage.T("Der Nächste hinter dir", "The next car behind", "El siguiente por detrás"));
                    return Of(variant / 2,
                        (!named ? RadioLanguage.T("In der Zeitenliste " + (ahead ? "vor" : "hinter") + " dir: ",
                            (ahead ? "Ahead of you" : "Behind you") + " on the timesheet: ",
                            (ahead ? "Por delante" : "Por detrás") + " en la tabla de tiempos: ") : qualifyingName + ": ") + lap +
                        RadioLanguage.T(". Die Bestzeiten liegen ", ". Best laps are ", ". Los mejores tiempos están a ") + diff +
                        RadioLanguage.T(" Sekunden auseinander.", " seconds apart.", " segundos."),
                        who + RadioLanguage.T(" steht bei " + lap + ", " + diff + " Sekunden " + (ahead ? "schneller" : "langsamer") + " als du.",
                            " is on " + lap + ", " + diff + " seconds " + (ahead ? "quicker" : "slower") + " than you.",
                            " marca " + lap + ", " + diff + " segundos más " + (ahead ? "rápido" : "lento") + " que tú."),
                        RadioLanguage.T("Zeitenliste: ", "Timesheet: ", "Tabla de tiempos: ") + who + RadioLanguage.T(" mit ", " with ", " con ") + lap +
                            RadioLanguage.T(", Abstand " + diff + " Sekunden.", ", gap " + diff + " seconds.", ", diferencia " + diff + " segundos."),
                        ahead ? RadioLanguage.T("Bis zum Nächsten vor dir in der Zeitenliste fehlen " + diff + " Sekunden" + (named ? ", " + qualifyingName : "") + " mit " + lap + ".",
                                "You're " + diff + " seconds off the next car up the timesheet" + (named ? ", " + qualifyingName : "") + " on " + lap + ".",
                                "Te faltan " + diff + " segundos para el siguiente en la tabla" + (named ? ", " + qualifyingName : "") + ", con " + lap + ".")
                              : RadioLanguage.T("Dein Polster nach hinten in der Zeitenliste: " + diff + " Sekunden" + (named ? " auf " + qualifyingName : "") + ", " + lap + ".",
                                "Your cushion behind on the timesheet: " + diff + " seconds" + (named ? " to " + qualifyingName : "") + ", " + lap + ".",
                                "Tu margen por detrás en la tabla: " + diff + " segundos" + (named ? " sobre " + qualifyingName : "") + ", " + lap + "."));
                }
                var measurement = RaceDataTools.ReadGap(ctx, op, ahead);
                float gap = measurement.Seconds;
                if (op == null || !op.IsActive || !measurement.IsRaceGap || !Good(gap, 0.05, MaxRelevantGap)) return null;
                string name = ctx.SendDriverNames && op.CanUseName ? RadioPhraseCatalog.SafeRivalName(op.DriverRawName) : "";
                string duration = (measurement.IsEstimated ? RadioLanguage.T("ungefähr ", "about ", "unos ") : "") + Number(gap) + RadioLanguage.T(" Sekunden", " seconds", " segundos");
                bool separate = RaceRadioLanguage.SeparateClass(gs.SessionData);
                // 0.50 (Suzuka 06.12.): Schlussrunde, 16 von 17 Vorfallpunkten – kein „nächstes Ziel“ mehr, sondern heimbringen.
                if (ahead && RaceGoal.BringHome(gs.SessionData, gap))
                    return RaceGoal.PlanAlreadyTold(gs.SessionData, name, gap) ? null : RaceGoal.AheadHome(gs.SessionData, name, duration, variant / 2);
                if (!string.IsNullOrWhiteSpace(name)) template = RadioPhraseCatalog.Current.ReferenceFor(
                    ahead ? "gap-front-measured" : "gap-rear-measured", variant / 2);
                return RaceRadioLanguage.MeasuredGap(ahead, name, duration, separate, variant / 2);
            }
            if (topic == "weather")
            {
                var c = gs.Conditions.LatestConditions; if (c == null) return null;
                var parts = new List<string>();
                if (Good(c.AmbientTemperature, -30, 60)) parts.Add(RadioLanguage.T("Luft ", "air ", "aire ") + Number(c.AmbientTemperature) + RadioLanguage.T(" Grad", " degrees", " grados"));
                if (Good(c.TrackTemperature, -30, 85)) parts.Add(RadioLanguage.T("Strecke ", "track ", "pista ") + Number(c.TrackTemperature) + RadioLanguage.T(" Grad", " degrees", " grados"));
                if (Good(c.RainDensity, .01, 1)) parts.Add(RadioLanguage.T("Regen wird gemeldet", "rain reported", "se informa de lluvia"));
                if (parts.Count == 0) return null;
                string w = string.Join(", ", parts);
                return Of(variant, Capitalize(w + "."), RadioLanguage.T("Wetter-Update: ", "Weather update: ", "Parte del tiempo: ") + w + ".",
                    RadioLanguage.T("Zu den Bedingungen: ", "Conditions: ", "Condiciones: ") + w + ".", RadioLanguage.T("Kurz zum Wetter – ", "Quick weather note – ", "Apunte del tiempo: ") + w + ".",
                    RadioLanguage.T("Bedingungen aktuell: ", "Current conditions: ", "Condiciones ahora: ") + w + ".",
                    RadioLanguage.T("Wetterlage: ", "Weather picture: ", "Situación meteorológica: ") + w + ".",
                    RadioLanguage.T("Info vom Wetterradar: ", "From the weather radar: ", "Del radar meteorológico: ") + w + ".",
                    RadioLanguage.T("Stand der Dinge draußen: ", "Out there right now: ", "Ahí fuera ahora mismo: ") + w + ".");
            }
            if (topic == "fuel")
            {
                if (!gs.FuelData.FuelUseActive || !Good(gs.FuelData.FuelLeft, .1, 1000)) return null;
                // AMS2 Spa 23.11.: Verbrauch serverseitig aus, der Tank stand bei 12,5 l. Einmal kurz sagen, danach nichts mehr zum Sprit.
                if (DataTruth.Current.State(SimChannel.Fuel) == ChannelState.Stale)
                    return DataTruth.Current.ClaimFrozenNotice(SimChannel.Fuel) ? FrozenNotice(SimChannel.Fuel, Number(gs.FuelData.FuelLeft)) : null;
                float perLap = ctx.Memory == null ? -1 : ctx.Memory.AverageFuelPerLap();
                string litres = Number(gs.FuelData.FuelLeft);
                var catalog = RadioPhraseCatalog.Current;
                if (!Good(perLap, .1, 100))
                {
                    template=catalog.ReferenceFor("fuel-tank",variant);
                    string tank = catalog.Format("fuel-tank", variant, litres);
                    // Noch keine volle gemessene Runde: ausdrücklich geschätzte Hochrechnung aus gefahrener Strecke (Rob 16.11.).
                    // RaceRoom 27.11.: Gemessenes aus Training/Quali vor einer Hochrechnung über weniger als eine halbe Runde.
                    var basis = FuelEstimate.Basis.None;
                    float estimate = ctx.Memory == null ? -1 : FuelEstimate.Consumption(ctx.Memory, gs, out bool _, out int _, out basis);
                    if (basis == FuelEstimate.Basis.Carried && Good(estimate, .1, 100))
                        return tank + RadioLanguage.T(" Aus Training und Quali gemessen: " + Number(estimate) + " Liter pro Runde, reicht für etwa " + ((int)Math.Floor(gs.FuelData.FuelLeft / estimate)) + " Runden.",
                            " Measured in practice and qualifying: " + Number(estimate) + " litres a lap, good for about " + ((int)Math.Floor(gs.FuelData.FuelLeft / estimate)) + " laps.",
                            " Medido en libres y clasificación: " + Number(estimate) + " litros por vuelta, da para unas " + ((int)Math.Floor(gs.FuelData.FuelLeft / estimate)) + " vueltas.");
                    return Good(estimate, .1, 100) && basis == FuelEstimate.Basis.Projected ? tank + " " + FuelEstimateLine(estimate, gs.FuelData.FuelLeft / estimate, variant) : tank;
                }
                // 0.49 (Rob 06.12., iRacing Road America, 15-Minuten-Rennen): „Noch 77,8 Liter, das reicht für etwa 78,2 Runden“ bei elf
                // Runden Renndistanz – im Sprint bringt die Reichweite nichts. Reicht der Tank mehr als doppelt bis ins Ziel, nur ein kurzer Satz.
                // Reichweite sonst in ganzen Runden (gesprochen „78 Runden“, nicht „78,2“).
                var outlook = FuelEstimate.From(ctx);
                float range = gs.FuelData.FuelLeft / perLap;
                if (PlentyOfFuel(range, outlook) && VirtualEnergyWatch.Current.Level < 0)
                    return Of(variant, RadioLanguage.T("Sprit ist kein Thema, das reicht locker bis ins Ziel.", "Fuel is no issue, plenty to the finish.", "El combustible no es problema, llegamos de sobra."),
                        RadioLanguage.T("Beim Sprit alles entspannt, reicht weit über das Rennende.", "Fuel is relaxed, well beyond the end of the race.", "Combustible tranquilo, sobra para el final."),
                        RadioLanguage.T("Sprit reicht dicke bis ins Ziel, voll fahren.", "Plenty of fuel to the flag, push.", "Combustible de sobra hasta meta, a fondo."),
                        RadioLanguage.T("Tank ist mehr als genug fürs Rennen, Sprit sparen ist kein Thema.", "More than enough fuel for the race, no saving needed.", "Hay combustible de sobra para la carrera, no hace falta ahorrar."));
                string laps = ((int)Math.Floor(range)).ToString(RadioLanguage.Culture);
                template=catalog.ReferenceFor("fuel-range",variant);
                string verdict = outlook?.Verdict();
                // LMU mit Energie-Limit: Energie gehört in dieselbe Meldung, inklusive was zuerst knapp wird.
                var energy = VirtualEnergyWatch.Current;
                // LMU Barcelona 20.12.: siebenmal „Hier ist der Sprit knapper als die Energie“, obwohl beides klar bis ins Ziel reichte.
                // Reichen Sprit und Energie mit einer Runde Luft, ist das die ganze Meldung.
                float energyLaps = energy.Level >= 0 && energy.PerLap > .05f ? energy.Level / energy.PerLap : float.NaN;
                if (energy.Level >= 0 && BothReachFinish(range, energyLaps, outlook))
                    return Of(variant, RadioLanguage.T("Sprit und Energie reichen bis ins Ziel, " + litres + " Liter und " + RadioLanguage.Num(energy.Level, "0") + " Prozent Energie.",
                            "Fuel and energy both make the finish, " + litres + " litres and " + RadioLanguage.Num(energy.Level, "0") + " percent energy.",
                            "Combustible y energía llegan a meta, " + litres + " litros y " + RadioLanguage.Num(energy.Level, "0") + " por ciento de energía."),
                        RadioLanguage.T("Sprit und Energie passen bis zur Flagge, kein Sparen nötig.", "Fuel and energy are fine to the flag, no saving needed.", "Combustible y energía bien hasta la bandera, sin ahorrar."),
                        RadioLanguage.T("Beim Sprit und bei der Energie alles im grünen Bereich bis ins Ziel.", "Fuel and energy all in the green to the finish.", "Combustible y energía en verde hasta meta."),
                        RadioLanguage.T("Energie " + RadioLanguage.Num(energy.Level, "0") + " Prozent, Sprit " + litres + " Liter – beides reicht bis ins Ziel.", "Energy " + RadioLanguage.Num(energy.Level, "0") + " percent, fuel " + litres + " litres – both last to the end.", "Energía " + RadioLanguage.Num(energy.Level, "0") + " por ciento, combustible " + litres + " litros: ambos llegan al final."));
                string energyLine = energy.Level >= 0 ? VirtualEnergyWatch.Report(energy.Level, energy.PerLap, gs.FuelData.FuelLeft / perLap, variant) : null;
                return catalog.Format("fuel-range", variant, litres, laps) + (verdict == null ? "" : " " + verdict) + (energyLine == null ? "" : " " + energyLine);
            }
            if (topic == "tyres")
            {
                var t = gs.TyreData; if (!t.TyreWearActive) return null;
                // Datenwahrheit: eingefrorene (z. B. erst nach dem Stopp aktualisierte) oder nicht gelieferte Werte nicht als aktuell melden.
                float[] wear = { t.FrontLeftPercentWear, t.FrontRightPercentWear, t.RearLeftPercentWear, t.RearRightPercentWear };
                if (!DataTruth.Current.MaySpeakAsCurrent(SimChannel.TyreWear))
                {
                    // Steht der Verschleiß praktisch bei null still, ist er ausgeschaltet (AMS2 Spa 23.11.): einmal sagen. Steht er bei
                    // einem echten Wert still (Sims, die erst beim Stopp aktualisieren), bleibt es beim Schweigen.
                    bool off = wear.All(w => !float.IsNaN(w) && w >= 0 && w < 1);
                    return off && DataTruth.Current.ClaimFrozenNotice(SimChannel.TyreWear) ? FrozenNotice(SimChannel.TyreWear, null) : null;
                }
                if (!wear.All(w => Good(w, 0, 100))) return null;
                // Rob 16.11.: abwechselnd technisch und menschlich, mit fundierter Hochrechnung (nur kalibrierte Simulationen).
                // Ohne messbaren Verschleiß (manche Sims melden dauerhaft 0) gibt es nichts zu berichten.
                float[] rate = null, cautious = null;
                if (ctx.Memory != null && ctx.Memory.WearRates(5, out var median, out var careful, out int samples) && samples >= 2) { rate = median; cautious = samples >= 3 ? careful : null; }
                return TyreWearAdvisor.Report(wear, rate ?? ctx.Memory?.AverageWearPerLap(3), cautious, TyreWearAdvisor.Calibrated(Game.gameType),
                    AiPersonas.CleanForRadio(ctx.DriverName ?? "", 30, false), variant);
            }
            if (topic == "pace")
            {
                var laps = ctx.Memory == null ? new LapRecord[0] : ctx.Memory.GetLaps(3).ToArray();
                // Bathurst 17.11.: „im Mittel 2:34,483 … innerhalb von 83,4 Sekunden“ – FCY- und Unfallrunden gehören nicht in
                // einen Tempo-Schnitt. Nur Runden, die zusammenpassen (höchstens 4 s Spanne) – eine FCY- oder Unfallrunde fällt so heraus.
                if (laps.Length < 3 || !laps.All(l => l.Valid && !l.InPitLap && Good(l.LapTime, 20, 1200)) ||
                    laps[1].LapNumber != laps[0].LapNumber + 1 || laps[2].LapNumber != laps[1].LapNumber + 1 ||
                    laps.Max(l => l.LapTime) - laps.Min(l => l.LapTime) > 4) return null;
                string avg = LocalAnswers.LapTime(laps.Average(l => l.LapTime)), spread = Number(laps.Max(l => l.LapTime) - laps.Min(l => l.LapTime));
                return Of(variant,
                    RadioLanguage.T("Die letzten drei sauberen Runden im Mittel ", "Last three clean laps average ", "Media de las últimas tres vueltas limpias: ") + avg +
                    RadioLanguage.T(". Die Runden liegen innerhalb von ", ". All within ", ". Todas dentro de ") + spread + RadioLanguage.T(" Sekunden.", " seconds.", " segundos."),
                    RadioLanguage.T("Dein Schnitt über drei saubere Runden: " + avg + ", Spanne " + spread + " Sekunden.", "Your average over three clean laps: " + avg + ", spread " + spread + " seconds.", "Tu media en tres vueltas limpias: " + avg + ", margen de " + spread + " segundos."),
                    RadioLanguage.T("Konstanz-Check: " + spread + " Sekunden zwischen schnellster und langsamster der letzten drei Runden, Schnitt " + avg + ".", "Consistency check: " + spread + " seconds between your fastest and slowest of the last three, average " + avg + ".", "Control de constancia: " + spread + " segundos entre la más rápida y la más lenta de las tres últimas, media " + avg + "."),
                    RadioLanguage.T("Rundenzeiten zuletzt im Mittel " + avg + ", alle drei innerhalb von " + spread + " Sekunden.", "Recent laps average " + avg + ", all three within " + spread + " seconds.", "Últimas vueltas de media " + avg + ", las tres dentro de " + spread + " segundos."),
                    RadioLanguage.T("Tempo-Check: " + avg + " im Schnitt der letzten drei Runden, Spanne " + spread + " Sekunden.", "Pace check: " + avg + " average over the last three, spread " + spread + " seconds.", "Ritmo: " + avg + " de media en las tres últimas, margen de " + spread + " segundos."),
                    RadioLanguage.T("Schöner Rhythmus. " + avg + " im Schnitt, nur " + spread + " Sekunden Streuung.", "Nice rhythm. " + avg + " average, only " + spread + " seconds of spread.", "Buen ritmo. " + avg + " de media, solo " + spread + " segundos de diferencia."),
                    RadioLanguage.T("Drei Runden am Stück sauber: Mittel " + avg + ", Spanne " + spread + ".", "Three clean in a row: average " + avg + ", spread " + spread + ".", "Tres limpias seguidas: media " + avg + ", margen " + spread + "."),
                    RadioLanguage.T("Zum Tempo: " + avg + " über die letzten drei, Unterschied " + spread + " Sekunden.", "On pace: " + avg + " over the last three, " + spread + " seconds between them.", "Sobre el ritmo: " + avg + " en las tres últimas, " + spread + " segundos entre ellas."));
            }
            if (topic == "status") {
                if (gs.SessionData.SessionType == SessionType.Race)
                {
                    var session = gs.SessionData;
                    if (session.ClassPosition <= 0) return null;
                    string rank = RaceRadioLanguage.Rank(session, session.ClassPosition);
                    if (RaceRadioLanguage.SeparateClass(session) && session.OverallPosition > 0 && session.OverallPosition != session.ClassPosition)
                        rank += RadioLanguage.T(", gesamt Platz " + session.OverallPosition, ", P" + session.OverallPosition + " overall", ", P" + session.OverallPosition + " en la general");
                    int start = RaceStartLatch.Position(session);
                    int change = start > 0 ? start - session.ClassPosition : 0;
                    if (change == 0) { string progress = Compose("progress", ctx); return string.IsNullOrEmpty(progress) ? rank + "." : rank + ". " + progress; }
                    int count = Math.Abs(change);
                    bool gained = change > 0;
                    return Of(variant,
                        rank + RadioLanguage.T(". Seit dem Start " + count + (count == 1 ? " Platz" : " Plätze") + (gained ? " gutgemacht." : " verloren."),
                            ". " + count + (count == 1 ? " place " : " places ") + (gained ? "gained" : "lost") + " since the start.",
                            ". " + count + (count == 1 ? " posición " : " posiciones ") + (gained ? (count == 1 ? "ganada" : "ganadas") : (count == 1 ? "perdida" : "perdidas")) + " desde la salida."),
                        RadioLanguage.T("Stand: " + rank + ", " + count + (count == 1 ? " Platz " : " Plätze ") + (gained ? "besser als am Start." : "hinter deinem Startplatz."),
                            "Status: " + rank + ", " + count + (count == 1 ? " place " : " places ") + (gained ? "up on the start." : "down on the start."),
                            "Situación: " + rank + ", " + count + (count == 1 ? " puesto " : " puestos ") + (gained ? "mejor que en la salida." : "por detrás de tu posición de salida.")),
                        RadioLanguage.T("Zwischenstand " + rank + ", " + count + (count == 1 ? " Platz" : " Plätze") + (gained ? " vor" : " hinter") + " deinem Startplatz.",
                            "Running order: " + rank + ". Versus the start " + (gained ? "plus " : "minus ") + count + ".",
                            "Clasificación: " + rank + ". Respecto a la salida, " + (gained ? "más " : "menos ") + count + "."),
                        rank + RadioLanguage.T(gained ? " – seit dem Start " + count + (count == 1 ? " Platz" : " Plätze") + " nach vorn gefahren." : " – seit dem Start " + count + (count == 1 ? " Platz" : " Plätze") + " abgegeben.",
                            gained ? " – you've moved up " + count + " since the start." : " – " + count + " given away since the start.",
                            gained ? ": has remontado " + count + " desde la salida." : ": has cedido " + count + " desde la salida."),
                        RadioLanguage.T("Du liegst " + rank + ". " + (gained ? "Gestartet bist du " + count + (count == 1 ? " Platz" : " Plätze") + " weiter hinten." : "Gestartet bist du " + count + (count == 1 ? " Platz" : " Plätze") + " weiter vorn."),
                            "You're running " + rank + ". " + (gained ? "You started " + count + " further back." : "You started " + count + " further up."),
                            "Vas " + rank + ". " + (gained ? "Saliste " + count + (count == 1 ? " puesto" : " puestos") + " más atrás." : "Saliste " + count + (count == 1 ? " puesto" : " puestos") + " más adelante.")),
                        rank + RadioLanguage.T(gained ? ". Bilanz seit dem Start: " + count + " nach vorn. Weiter so." : ". Bilanz seit dem Start: " + count + " verloren. " + (RaceRhythm.PlentyLeftNow ? "Ruhig bleiben, das Rennen ist lang." : "Jede Runde zählt, dranbleiben."),
                            gained ? ". Tally since the start: up " + count + ". Keep it going." : ". Tally since the start: down " + count + ". " + (RaceRhythm.PlentyLeftNow ? "Stay calm, long way to go." : "Every lap counts, stay on it."),
                            gained ? ". Balance desde la salida: " + count + " arriba. Sigue así." : ". Balance desde la salida: " + count + " abajo. " + (RaceRhythm.PlentyLeftNow ? "Calma, queda carrera." : "Cada vuelta cuenta, sigue ahí.")),
                        RadioLanguage.T("Positionscheck: " + rank + ", " + (gained ? count + " gewonnen" : count + " abgegeben") + " seit der Startampel.",
                            "Position check: " + rank + ", " + (gained ? count + " gained" : count + " dropped") + " since the lights.",
                            "Control de posición: " + rank + ", " + (gained ? count + " " + (count == 1 ? "ganada" : "ganadas") : count + " " + (count == 1 ? "perdida" : "perdidas")) + " desde el semáforo."),
                        RadioLanguage.T(gained ? "Gut gemacht: " + count + (count == 1 ? " Platz" : " Plätze") + " gewonnen, jetzt " + rank + "." : rank + " im Moment, " + count + " hinter dem Startplatz. Da geht noch was.",
                            gained ? "Good work: " + count + " gained, now " + rank + "." : rank + " for now, " + count + " behind where you started. There's more in it.",
                            gained ? "Bien hecho: " + count + " ganadas, ahora " + rank + "." : rank + " por ahora, " + count + " detrás de tu salida. Aún hay margen."));
                }
                var s=gs.SessionData;
                if (!Good(s.PlayerLapTimeSessionBest,10,3600)) return null;
                string best = LocalAnswers.LapTime(s.PlayerLapTimeSessionBest);
                // RaceRoom Laguna 27.11.: „Platz 1“ ohne Klasse, Rob sah Platz 2 gesamt; der Spielplatz blieb auch nach Albanesis
                // schnellerer Klassenzeit auf 1. Das Lagebild ordnet die Bestzeit selbst ein, im Mehrklassenfeld in der eigenen Klasse.
                int place = s.ClassPosition; bool inClass = RaceRadioLanguage.SeparateClass(s);
                var view = Field.FieldPicture.Shared.Current;
                Field.FieldDeparted gone = null;
                if (view?.Player != null && view.Fresh(DateTime.UtcNow, 3) && !float.IsNaN(view.Player.BestLap))
                {
                    var own = Field.FieldFacts.Timesheet(view, true);
                    if (own.Count > 0) { place = Field.FieldFacts.TrustedRank(own, view.Player.BestLap, place); inClass = Field.FieldFacts.Multiclass(view); }
                    gone = Field.FieldFacts.FasterDeparted(view, view.Player.BestLap);
                }
                // iRacing Navarra 28.11. (N1): „Bestzeit bisher 1:54,562, damit Platz 1000“ – der Platzhalter ohne Zeitenliste.
                bool pos = Field.FieldFacts.RealPlace(place); string p = place.ToString(RadioLanguage.Culture);
                string de = inClass ? "Klassenplatz " : "Platz ", tail = inClass ? RadioLanguage.T("", " in class", " en tu clase") : "";
                return WithDeparted(gone, ctx.SendDriverNames, Of(variant,
                    RadioLanguage.T("Deine bisherige Bestzeit: ", "Your best time so far: ", "Tu mejor tiempo hasta ahora: ") + best + "." +
                        (pos ? RadioLanguage.T(" Aktuell "+de+p+" in der Zeitenliste.", " Currently P"+p+tail+" on the timesheet.", " Ahora mismo P"+p+tail+" en la tabla de tiempos.") : ""),
                    RadioLanguage.T("Bestzeit bisher " + best + (pos ? ", damit " + de + p : "") + ".", "Best so far " + best + (pos ? ", that's P" + p + tail : "") + ".", "Mejor tiempo hasta ahora " + best + (pos ? ", eso es P" + p + tail : "") + "."),
                    pos ? RadioLanguage.T("Zeitenliste: " + de + p + " mit " + best + ".", "Timesheet: P" + p + tail + " with " + best + ".", "Tabla de tiempos: P" + p + tail + " con " + best + ".")
                        : RadioLanguage.T("Deine Marke: " + best + ".", "Your benchmark: " + best + ".", "Tu marca: " + best + "."),
                    RadioLanguage.T("Deine Marke steht bei " + best + (pos ? " – das ist " + de + p : "") + ".", "Your mark stands at " + best + (pos ? " – that's P" + p + tail : "") + ".", "Tu marca está en " + best + (pos ? ": eso es P" + p + tail : "") + "."),
                    RadioLanguage.T("Schnellste Runde von dir heute: " + best + (pos ? ", " + de + p : "") + ".", "Your quickest lap today: " + best + (pos ? ", P" + p + tail : "") + ".", "Tu vuelta más rápida hoy: " + best + (pos ? ", P" + p + tail : "") + "."),
                    RadioLanguage.T("Referenzzeit " + best + "." + (pos ? " Reicht im Moment für " + de + p + "." : ""), "Reference time " + best + "." + (pos ? " Good for P" + p + tail + " right now." : ""), "Tiempo de referencia " + best + "." + (pos ? " Ahora mismo vale P" + p + tail + "." : "")),
                    RadioLanguage.T((pos ? de + p + " mit deiner " : "Deine Bestzeit: ") + best + ".", (pos ? "P" + p + tail + " with your " : "Your best: ") + best + ".", (pos ? "P" + p + tail + " con tu " : "Tu mejor: ") + best + "."),
                    RadioLanguage.T("Kurz zur Zeitenliste: " + best + " ist deine Beste" + (pos ? ", " + de + p : "") + ".", "Quick timesheet note: " + best + " is your best" + (pos ? ", P" + p + tail : "") + ".", "Apunte de tiempos: " + best + " es tu mejor" + (pos ? ", P" + p + tail : "") + ".")));
            }
            if (topic == "vehicle") { string check = VehicleCheck(gs, variant); return check == "" ? null : check ?? VehicleReport(gs, brief: true); }
            if (topic == "progress") {
                var s=gs.SessionData;
                if(s.SessionHasFixedTime && Good(s.SessionTimeRemaining,60,200000)) {
                    // LMU 18.11.: „noch 29 Minuten“ bei 28:10 auf der Anzeige. Abrunden wie die Uhr im Spiel.
                    // iRacing Le Mans 09.12.: „noch 15/14/13/13/12 Minuten“ binnen drei Minuten aus Status, Bericht und Marke.
                    // Die Restzeit fällt höchstens etwa alle drei Minuten, egal aus welchem Weg.
                    DateTime clock = ctx.NowUtc != default(DateTime) ? ctx.NowUtc : DateTime.UtcNow;
                    if (!TimeLeftWatch.MentionAllowed(clock)) return null; // gezählt wird beim Abspielen (TimeLeftWatch.NoteSpoken)
                    double minutes=Math.Floor(s.SessionTimeRemaining/60);
                    string m=minutes+(minutes==1?" Minute":" Minuten"), me=minutes+(minutes==1?" minute":" minutes"), ms=minutes+(minutes==1?" minuto":" minutos");
                    // Funkfeuer 30.11.: „Noch etwa # Minuten auf der Uhr.“ fiel in den Logs 40-mal wörtlich gleich. Acht Fassungen, zufällig.
                    return Of(variant,
                        RadioLanguage.T("Noch etwa "+m+" auf der Uhr.", "About "+me+" left on the clock.", "Quedan unos "+ms+" en el reloj."),
                        RadioLanguage.T("Uhr läuft: noch "+m+".", "Clock check: "+me+" to go.", "Reloj: quedan "+ms+"."),
                        RadioLanguage.T("Noch "+m+" in dieser Sitzung.", me+" left in this session.", "Quedan "+ms+" en esta sesión."),
                        RadioLanguage.T("Restzeit: "+m+".", "Time remaining: "+me+".", "Tiempo restante: "+ms+"."),
                        RadioLanguage.T(m+" bleiben dir noch.", me+" still to use.", "Te quedan "+ms+"."),
                        RadioLanguage.T("Blick auf die Uhr: "+m+" noch.", "Eye on the clock: "+me+" left.", "Mirando el reloj: quedan "+ms+"."),
                        RadioLanguage.T("Es bleiben "+m+". Gut einteilen.", me+" remaining. Use them well.", "Quedan "+ms+". Aprovéchalos bien."),
                        RadioLanguage.T("Zeitcheck: noch "+m+" zu fahren.", "Time check: "+me+" still to run.", "Control de tiempo: quedan "+ms+" por rodar."));
                }
                if(!s.SessionHasFixedTime && s.SessionNumberOfLaps>0 && s.SessionLapsRemaining>0 && s.SessionLapsRemaining<10000)
                {
                    // AMS2 Spa 23.11.: Die Restrunden der Sim folgen dem Führenden und zählen die laufende Runde mal mit, mal nicht.
                    // Gesagt wird, was nach der laufenden Runde noch kommt – aus Robs eigenen Runden, gedeckelt durch die Sim (überrundet).
                    int n=Math.Min(s.SessionNumberOfLaps-Math.Max(0,s.CompletedLaps)-1, s.SessionLapsRemaining);
                    if(n<0) return null;
                    if(n==0) return Of(variant,
                        RadioLanguage.T("Das ist die letzte Runde.", "This is the last lap.", "Es la última vuelta."),
                        RadioLanguage.T("Letzte Runde läuft.", "Final lap running.", "Vuelta final en curso."),
                        RadioLanguage.T("Letzte Runde! Jetzt sauber nach Hause.", "Last lap! Bring it home clean.", "¡Última vuelta! Llévalo a casa limpio."),
                        RadioLanguage.T("Das ist sie, die letzte Runde.", "This is it, final lap.", "Ya está, última vuelta."),
                        RadioLanguage.T("Letzte Runde. Konzentriert bleiben bis zur Flagge.", "Final lap. Stay focused to the flag.", "Última vuelta. Concentrado hasta la bandera."),
                        RadioLanguage.T("Eine noch, die letzte. Gib alles, aber bleib auf der Strecke.", "One more, the last one. Give it everything, but keep it on the track.", "Una más, la última. Dalo todo, pero sin salirte."),
                        RadioLanguage.T("Letzte Runde läuft. Keine Fehler jetzt.", "Last lap underway. No mistakes now.", "Última vuelta en marcha. Sin errores ahora."),
                        RadioLanguage.T("Letzte Runde. Bring ihn heim.", "Last lap, bring it home.", "Última vuelta, tráelo a casa."));
                    bool one=n==1;
                    return Of(variant,
                        RadioLanguage.T("Nach dieser Runde noch "+n+".", "After this one, "+n+" more.", "Después de esta, "+(one?"queda 1.":"quedan "+n+".")),
                        RadioLanguage.T("Nach dieser noch "+n+(one?" Runde":" Runden")+" bis zur Flagge.", n+(one?" more lap":" more laps")+" after this one to the flag.", (one?"1 vuelta más":n+" vueltas más")+" después de esta hasta la bandera."),
                        RadioLanguage.T("Rundenstand: diese und noch "+n+".", "Lap count: this one and "+n+" more.", "Vueltas: esta y "+n+" más."),
                        RadioLanguage.T("Diese Runde, dann noch "+n+(one?" Runde":" Runden")+" zu fahren.", "This lap, then "+n+(one?" lap":" laps")+" still to run.", "Esta vuelta y luego "+(one?"queda 1":"quedan "+n)+" por rodar."),
                        RadioLanguage.T("Noch "+n+(one?" Runde":" Runden")+" nach dieser.", n+(one?" lap":" laps")+" left after this.", (one?"Queda 1 vuelta":"Quedan "+n+" vueltas")+" después de esta."),
                        RadioLanguage.T("Rundenzähler: nach dieser noch "+n+".", "Lap counter: "+n+" after this one.", "Contador: "+n+" después de esta."),
                        RadioLanguage.T("Diese hier und "+n+(one?" weitere":" weitere")+". Dranbleiben.", "This one and "+n+" more. Stay with it.", "Esta y "+n+" más. Sigue ahí."),
                        RadioLanguage.T("Zur Info: "+n+(one?" Runde":" Runden")+" kommen nach dieser noch.", "For info: "+n+(one?" lap":" laps")+" to come after this one.", "Para que lo sepas: "+(one?"queda 1 vuelta":"quedan "+n+" vueltas")+" tras esta."));
                }
                return null;
            }
            if(topic == "stint") {
                if(ctx.Memory==null)return null;
                float fuel=ctx.Memory.AverageFuelPerLap();var wear=ctx.Memory.AverageWearPerLap();var parts=new List<string>();
                if(Good(fuel,.1,100))parts.Add(RadioLanguage.T("Gemessener Verbrauch ", "Measured consumption ", "Consumo medido ")+Number(fuel)+RadioLanguage.T(" Liter pro Runde", " litres per lap", " litros por vuelta"));
                if(wear!=null && wear.Length==4 && wear.All(w=>Good(w,0,100)) && wear.Max()>=0.1)parts.Add(RadioLanguage.T("Der Reifen mit dem höchsten Verschleiß verliert ", "Most worn tyre loses ", "El neumático más gastado pierde ") + Number(wear.Max()) + RadioLanguage.T(" Prozentpunkte pro Runde", " percentage points per lap", " puntos porcentuales por vuelta"));
                if(parts.Count==0)return null;
                string joined=string.Join(". ",parts)+".";
                string lower=char.ToLower(joined[0], RadioLanguage.Culture)+joined.Substring(1);
                return Of(variant, joined, RadioLanguage.T("Stint-Zwischenstand: ","Stint update: ","Resumen del stint: ")+lower,
                    RadioLanguage.T("Aus dem Stint bisher: ","From the stint so far: ","Del stint hasta ahora: ")+lower,
                    RadioLanguage.T("Zahlen zum Stint – ","Stint numbers – ","Datos del stint: ")+lower,
                    RadioLanguage.T("Kurzer Stint-Check: ","Quick stint check: ","Repaso rápido del stint: ")+lower,
                    RadioLanguage.T("Aus den Daten: ","From the data: ","Según los datos: ")+lower,
                    RadioLanguage.T("Stint-Bilanz bis hier: ","Stint tally so far: ","Balance del stint hasta aquí: ")+lower,
                    RadioLanguage.T("Telemetrie zum Stint: ","Stint telemetry: ","Telemetría del stint: ")+lower);
            }
            return null;
        }
    }

    /// <summary>Wetterstand für die Routine: Luft, Strecke, Regen – und ob sich seit der letzten Meldung etwas getan hat.</summary>
    internal sealed class WeatherReading
    {
        internal float Air = float.NaN, Track = float.NaN; internal bool Rain;

        internal static WeatherReading From(GameStateData gs)
        {
            var c = gs?.Conditions?.LatestConditions; if (c == null) return null;
            var r = new WeatherReading();
            if (c.AmbientTemperature >= -30 && c.AmbientTemperature <= 60) r.Air = c.AmbientTemperature;
            if (c.TrackTemperature >= -30 && c.TrackTemperature <= 85) r.Track = c.TrackTemperature;
            r.Rain = c.RainDensity >= .01 && c.RainDensity <= 1;
            return float.IsNaN(r.Air) && float.IsNaN(r.Track) && !r.Rain ? null : r;
        }

        /// <summary>Spürbar: Strecke ±1,5 °C, Luft ±1 °C oder Regen beginnt/endet.</summary>
        internal bool ChangedFrom(WeatherReading old) =>
            old == null || Rain != old.Rain ||
            !float.IsNaN(Track) && !float.IsNaN(old.Track) && Math.Abs(Track - old.Track) >= 1.5f ||
            !float.IsNaN(Air) && !float.IsNaN(old.Air) && Math.Abs(Air - old.Air) >= 1f ||
            float.IsNaN(Track) != float.IsNaN(old.Track);

        private static string N(float v) => RadioLanguage.Num(v, "0.0");

        /// <summary>Meldung mit Richtung der Änderung; null wenn nichts Sinnvolles zu sagen ist.</summary>
        internal string ChangeText(WeatherReading old, int variant)
        {
            if (Rain != old.Rain)
                return Rain ? AiRadioSchedule.Of(variant, RadioLanguage.T("Es wird Regen gemeldet. Vorsicht, die Strecke verliert Grip.", "Rain is being reported. Careful, the track is losing grip.", "Se informa de lluvia. Cuidado, la pista pierde agarre."),
                        RadioLanguage.T("Regen kommt. Bremspunkte etwas früher, der Grip lässt nach.", "Rain's arriving. Brake a bit earlier, grip is dropping.", "Llega la lluvia. Frena algo antes, el agarre baja."),
                        RadioLanguage.T("Achtung, Regen gemeldet. Weiße Linien und Randsteine meiden.", "Heads up, rain reported. Stay off white lines and kerbs.", "Atención, lluvia. Evita líneas blancas y pianos."),
                        RadioLanguage.T("Es fängt an zu regnen. Ruhig bleiben, sanft mit den Pedalen.", "It's starting to rain. Stay calm, smooth on the pedals.", "Empieza a llover. Tranquilo, suave con los pedales."),
                        RadioLanguage.T("Regen gemeldet. Sanft lenken, sanft Gas geben.", "Rain reported. Gentle steering, gentle throttle.", "Lluvia. Suave con el volante y el gas."),
                        RadioLanguage.T("Die ersten Tropfen sind da. Die Strecke wird schnell rutschig.", "First drops are here. Track will get slippery fast.", "Caen las primeras gotas. La pista se pondrá resbaladiza pronto."),
                        RadioLanguage.T("Regen setzt ein. Mehr Abstand halten, die Bremswege werden länger.", "Rain setting in. Leave more room, braking distances get longer.", "Empieza la lluvia. Deja más espacio, las frenadas se alargan."),
                        RadioLanguage.T("Achtung, es regnet. Erst mal Gefühl für den Grip holen.", "Careful, it's raining. Feel out the grip first.", "Cuidado, llueve. Primero tantea el agarre."))
                    : AiRadioSchedule.Of(variant, RadioLanguage.T("Kein Regen mehr gemeldet. Die Strecke trocknet ab.", "No more rain reported. The track is drying.", "Ya no se informa de lluvia. La pista se está secando."),
                        RadioLanguage.T("Der Regen hat aufgehört. Die Ideallinie wird zuerst trocken.", "Rain has stopped. The racing line will dry first.", "Ha parado de llover. La trazada se secará primero."),
                        RadioLanguage.T("Kein Regen mehr. Grip kommt Runde für Runde zurück.", "No more rain. Grip will come back lap by lap.", "Ya no llueve. El agarre volverá vuelta a vuelta."),
                        RadioLanguage.T("Trocken von oben. Abseits der Linie bleibt es noch eine Weile rutschig.", "Dry from above now. Off-line stays slippery for a while.", "Ya no cae agua. Fuera de la trazada seguirá resbaladizo un rato."),
                        RadioLanguage.T("Regen vorbei. Die Linie wird schneller, Runde für Runde.", "Rain's over. The line gets quicker every lap.", "Se acabó la lluvia. La trazada irá más rápida cada vuelta."),
                        RadioLanguage.T("Es hat aufgehört zu regnen. Auf trockene Stellen achten.", "It's stopped raining. Look for the dry patches.", "Ha dejado de llover. Busca las zonas secas."),
                        RadioLanguage.T("Kein Regen mehr. Die Strecke kommt langsam zurück.", "Rain's gone. The track is slowly coming back.", "Sin lluvia ya. La pista vuelve poco a poco."),
                        RadioLanguage.T("Regen hat nachgelassen. Grip baut sich wieder auf, nicht zu früh übertreiben.", "Rain has eased. Grip is building, don't push too early.", "La lluvia ha cesado. El agarre vuelve, no te pases antes de tiempo."));
            if (float.IsNaN(Track) || float.IsNaN(old.Track)) return null;
            float d = Track - old.Track;
            if (Math.Abs(d) < 1.5f) return null;
            string delta = N(Math.Abs(d));
            bool warmer = d > 0;
            return AiRadioSchedule.Of(variant,
                RadioLanguage.T("Die Strecke ist " + delta + " Grad " + (warmer ? "wärmer" : "kühler") + " geworden, jetzt " + N(Track) + " Grad.",
                    "The track has got " + delta + " degrees " + (warmer ? "warmer" : "cooler") + ", now " + N(Track) + " degrees.",
                    "La pista está " + delta + " grados más " + (warmer ? "caliente" : "fría") + ", ahora " + N(Track) + " grados."),
                RadioLanguage.T("Streckentemperatur " + (warmer ? "steigt" : "fällt") + ": " + N(Track) + " Grad, " + delta + " " + (warmer ? "mehr" : "weniger") + " als vorhin.",
                    "Track temperature " + (warmer ? "rising" : "dropping") + ": " + N(Track) + " degrees, " + delta + " " + (warmer ? "more" : "less") + " than before.",
                    "Temperatura de pista " + (warmer ? "subiendo" : "bajando") + ": " + N(Track) + " grados, " + delta + " " + (warmer ? "más" : "menos") + " que antes."),
                RadioLanguage.T("Info zur Strecke: jetzt " + N(Track) + " Grad" + (float.IsNaN(Air) ? "" : ", Luft " + N(Air)) + ". " + (warmer ? "Die Reifen werden schneller warm." : "Die Reifen brauchen etwas länger auf Temperatur."),
                    "Track info: now " + N(Track) + " degrees" + (float.IsNaN(Air) ? "" : ", air " + N(Air)) + ". " + (warmer ? "Tyres will warm up quicker." : "Tyres need a little longer to come in."),
                    "Info de pista: ahora " + N(Track) + " grados" + (float.IsNaN(Air) ? "" : ", aire " + N(Air)) + ". " + (warmer ? "Los neumáticos se calentarán antes." : "Los neumáticos tardan algo más en coger temperatura.")),
                RadioLanguage.T("Asphalt jetzt " + N(Track) + " Grad, " + (warmer ? "plus " : "minus ") + delta + ". " + (warmer ? "Auf den Reifendruck achten." : "Die Reifen kühlen schneller ab."),
                    "Tarmac now " + N(Track) + " degrees, " + (warmer ? "up " : "down ") + delta + ". " + (warmer ? "Keep an eye on tyre pressures." : "Tyres will cool faster."),
                    "Asfalto ahora a " + N(Track) + " grados, " + (warmer ? "sube " : "baja ") + delta + ". " + (warmer ? "Ojo a las presiones." : "Los neumáticos se enfriarán antes.")),
                RadioLanguage.T("Temperatur-Update Strecke: " + N(Track) + " Grad, " + (warmer ? "wärmer" : "kühler") + " um " + delta + ".",
                    "Track temp update: " + N(Track) + " degrees, " + (warmer ? "warmer" : "cooler") + " by " + delta + ".",
                    "Actualización de temperatura de pista: " + N(Track) + " grados, " + delta + " más " + (warmer ? "caliente" : "fría") + "."),
                RadioLanguage.T("Asphalt " + (warmer ? "heizt sich auf" : "kühlt ab") + ", jetzt " + N(Track) + " Grad. " + (warmer ? "Hinten kann es etwas mehr rutschen." : "Bremsen und Reifen etwas sanfter."),
                    "Tarmac " + (warmer ? "heating up" : "cooling down") + ", now " + N(Track) + " degrees. " + (warmer ? "Rear may slide a bit more." : "Be a touch gentler on brakes and tyres."),
                    "El asfalto se " + (warmer ? "calienta" : "enfría") + ", ahora " + N(Track) + " grados. " + (warmer ? "Puede deslizar algo más atrás." : "Algo más suave con frenos y neumáticos.")),
                RadioLanguage.T((warmer ? "Es wird wärmer" : "Es kühlt ab") + " draußen: Strecke " + N(Track) + " Grad, " + delta + " Grad Unterschied.",
                    (warmer ? "It's warming up" : "It's cooling off") + " out there: track " + N(Track) + " degrees, " + delta + " degrees change.",
                    (warmer ? "Hace más calor" : "Refresca") + " ahí fuera: pista a " + N(Track) + " grados, " + delta + " grados de cambio."),
                RadioLanguage.T("Strecke jetzt " + N(Track) + " Grad. " + (warmer ? "Der Grip kann etwas nachlassen." : "Der Grip kann etwas zulegen, wenn die Reifen warm bleiben."),
                    "Track now " + N(Track) + " degrees. " + (warmer ? "Grip may fade a little." : "Grip may pick up if you keep the tyres warm."),
                    "Pista ahora a " + N(Track) + " grados. " + (warmer ? "El agarre puede caer un poco." : "El agarre puede mejorar si mantienes los neumáticos calientes.")));
        }
    }
}
