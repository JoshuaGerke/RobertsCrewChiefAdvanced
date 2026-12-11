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
        internal const int MaxBundle = 3, MaxBundleChars = 240;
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
                bool overallSpoken = raceStatus && RaceRadioLanguage.SeparateClass(gs.SessionData) &&
                    overall > 0 && overall != gs.SessionData.ClassPosition;
                outstanding = new ObservedRaceCall { Topic=topic, Text=text, Evidence="configured_interval_current_measurements", Priority=raceStatus ? 3 : 1, VariantCursor=cursor,
                    ReferenceTemplate=template, RaceStatus=raceStatus, StatusVariant=composeVariant,
                    Member=topic == "weather" || topic == "tyres" || topic == "pace" || topic == "vehicle" ? TeamMember.Mik : TeamMember.Ben,
                    AdditionalValidity=live=>(raceStatus ? !live.FlagData.isLocalYellow : !InvalidatesRoutine(live)) &&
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
                RadioLanguage.Format("ai_radio_schedule.rough_estimate_litres_a_lap_it", l),
                RadioLanguage.Format("ai_radio_schedule.projected_about_litres_a_lap_still", l),
                RadioLanguage.Format("ai_radio_schedule.first_estimate_around_litres_a_lap", l, r),
                RadioLanguage.Format("ai_radio_schedule.going_by_the_distance_so_far", l),
                RadioLanguage.Format("ai_radio_schedule.provisionally_about_litres_a_lap_the", l),
                RadioLanguage.Format("ai_radio_schedule.estimate_litres_a_lap_roughly_laps", l, r));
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
            string who = names && !string.IsNullOrWhiteSpace(gone.Name) ? RadioPhraseCatalog.SafeRivalName(gone.Name) : "";
            if (string.IsNullOrWhiteSpace(who))
                return text + " " + RadioLanguage.Format("ai_radio_schedule.a_driver_with_was_quicker_but", lap);
            return text + " " + RadioLanguage.Format("ai_radio_schedule.was_quicker_with_but_has_left", who, lap);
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
                    ? RadioLanguage.Format("ai_radio_schedule.water_degrees_above_the_limit", Number(e.EngineWaterTemp), Math.Round(waterLimit))
                    : RadioLanguage.Format("ai_radio_schedule.water_degrees_close_to_the_limit", Number(e.EngineWaterTemp), Math.Round(waterLimit)));
            if (oil && e.EngineOilTemp >= .9f * oilLimit)
                issues.Add(e.EngineOilTemp > oilLimit
                    ? RadioLanguage.Format("ai_radio_schedule.oil_degrees_above_the_limit", Number(e.EngineOilTemp), Math.Round(oilLimit))
                    : RadioLanguage.Format("ai_radio_schedule.oil_degrees_close_to_the_limit", Number(e.EngineOilTemp), Math.Round(oilLimit)));
            float[] brakes = { t.LeftFrontBrakeTemp, t.RightFrontBrakeTemp, t.LeftRearBrakeTemp, t.RightRearBrakeTemp };
            float hot = cls != null ? cls.maxHotBrakeTemp : -1;
            bool brakesKnown = hot > 0 && brakes.All(b => Good(b, 1, 1500));
            if (brakesKnown && brakes.Max() > hot)
                issues.Add(RadioLanguage.Format("ai_radio_schedule.brakes_very_hot_up_to_degrees", Math.Round(brakes.Max())));
            if (issues.Count > 0) return Capitalize(string.Join(". ", issues.Select(Capitalize))) + ".";
            if (damageQuiet) return ""; // nichts Neues: kein Bericht (und kein „alles in Ordnung“ bei offenem Schaden)
            string what = brakesKnown ? RadioLanguage.Get("ai_radio_schedule.engine_and_brakes") : RadioLanguage.Get("ai_radio_schedule.engine");
            switch (((variant % 5) + 5) % 5)
            {
                case 3: return RadioLanguage.Get("ai_radio_schedule.all_stable_on_the_car_nothing");
                case 4: return RadioLanguage.Get("ai_radio_schedule.quick_look_at_the_systems_nothing");
                case 1: return RadioLanguage.Get("ai_radio_schedule.tech_check_everything_in_the_green");
                case 2: return RadioLanguage.Get("ai_radio_schedule.nothing_to_report_on_the_car");
                default: return RadioLanguage.Format("ai_radio_schedule.car_is_fine_no_significant_damage", what);
            }
        }

        public static string VehicleReport(GameStateData gs, bool brief = false)
        {
            var parts=new List<string>();var d=gs.CarDamageData;
            string damage=IncidentWatch.DamageReport(d, brief, includeAdvice: !brief);if(!string.IsNullOrWhiteSpace(damage))parts.Add(damage);
            var e=gs.EngineData;
            bool water = Good(e.EngineWaterTemp,1,200), oil = Good(e.EngineOilTemp,1,250);
            if (brief && water && oil)
                parts.Add(RadioLanguage.Get("ai_radio_schedule.water") + Math.Round(e.EngineWaterTemp) + RadioLanguage.Get("ai_radio_schedule.oil") + Math.Round(e.EngineOilTemp) + RadioLanguage.Get("ai_radio_schedule.degrees"));
            else
            {
                if(water)parts.Add(RadioLanguage.Get("ai_radio_schedule.water")+Number(e.EngineWaterTemp)+RadioLanguage.Get("ai_radio_schedule.degrees"));
                if(oil)parts.Add(RadioLanguage.Get("ai_radio_schedule.oil_2")+Number(e.EngineOilTemp)+RadioLanguage.Get("ai_radio_schedule.degrees"));
            }
            var t=gs.TyreData;float[] brakes={t.LeftFrontBrakeTemp,t.RightFrontBrakeTemp,t.LeftRearBrakeTemp,t.RightRearBrakeTemp};
            if(brakes.All(b=>Good(b,1,1500)))parts.Add(brief ? RadioLanguage.Get("ai_radio_schedule.brakes_up_to") + Math.Round(brakes.Max()) + RadioLanguage.Get("ai_radio_schedule.degrees") :
                RadioLanguage.Get("ai_radio_schedule.peak_brake_temperature")+Number(brakes.Max())+RadioLanguage.Get("ai_radio_schedule.degrees"));
            if(t.TyreWearActive && (!brief || parts.Count == 0)) { float[] wear={t.FrontLeftPercentWear,t.FrontRightPercentWear,t.RearLeftPercentWear,t.RearRightPercentWear};
                if(wear.All(w=>Good(w,0,100)))parts.Add(RadioLanguage.Get("ai_radio_schedule.highest_tyre_wear")+Number(wear.Max())+RadioLanguage.Get("ai_radio_schedule.percent")); }
            return parts.Count>0?string.Join(" ",parts):null;
        }

        /// <summary>Einmalige Meldung, wenn die Sim Verbrauch oder Verschleiß nicht bewegt (z. B. serverseitig ausgeschaltet).</summary>
        internal static string FrozenNotice(SimChannel c, string litres)
        {
            if (c == SimChannel.Fuel)
                return RadioLanguage.Format("ai_radio_schedule.fuel_has_been_stuck_at_litres", litres);
            // iRacing MX-5 28.11.: iRacing meldet Verschleiß nur beim Boxenstopp – „offenbar aus“ war falsch.
            if (Game.gameType == GameType.IRACING)
                // IR3: Auch die Temperaturen misst iRacing nur beim Halt; dort sagt Mik das Reifenbild.
                return RadioLanguage.Get("ai_radio_schedule.iracing_only_measures_tyre_wear_and");
            return RadioLanguage.Get("ai_radio_schedule.the_tyres_show_no_wear_it");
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
            var candidates = due.Where(p => p.Key != primary && prefs[p.Key] > 0 && MemberFor(p.Key) == member && BundleCompatible(primary, p.Key) &&
                    p.Value <= now.AddSeconds(BundleAheadSeconds) && (memberEnabled == null || memberEnabled(member)) &&
                    // Normal bündelt unveränderte Technik und Wetter ohnehin; dort keine Technik zusätzlich mitsagen.
                    !(filterUnchanged && !prefs.Automatic && IsTechnical(p.Key)))
                .OrderBy(p => p.Value).Select(p => p.Key).ToArray();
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
                if (string.IsNullOrEmpty(part) || text.Length + 1 + part.Length > MaxBundleChars) continue;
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
                    float difference = Math.Abs(op.CurrentBestLapTime-gs.SessionData.PlayerLapTimeSessionBest);
                    string qualifyingName = ctx.SendDriverNames && op.CanUseName ? RadioPhraseCatalog.SafeRivalName(op.DriverRawName) : "";
                    string lap = LocalAnswers.LapTime(op.CurrentBestLapTime), diff = Number(difference);
                    bool named = qualifyingName.Length > 0;
                    string who = named ? qualifyingName : (ahead ? RadioLanguage.Get("ai_radio_schedule.the_next_car_ahead") : RadioLanguage.Get("ai_radio_schedule.the_next_car_behind"));
                    return Of(variant / 2,
                        (!named ? RadioLanguage.Get(ahead ? "ai_radio_schedule.timesheet_ahead_prefix" : "ai_radio_schedule.timesheet_behind_prefix") : qualifyingName + ": ") + lap +
                        RadioLanguage.Get("ai_radio_schedule.best_laps_are") + diff +
                        RadioLanguage.Get("ai_radio_schedule.seconds_apart"),
                        RadioLanguage.Format(ahead ? "ai_radio_schedule.timesheet_quicker_than_you" : "ai_radio_schedule.timesheet_slower_than_you", who, lap, diff),
                        RadioLanguage.Get("ai_radio_schedule.timesheet") + who + RadioLanguage.Get("ai_radio_schedule.with") + lap +
                            RadioLanguage.Format("ai_radio_schedule.gap_seconds", diff),
                        ahead ? RadioLanguage.Format("ai_radio_schedule.you_re_seconds_off_the_next", diff, (named ? ", " + qualifyingName : ""), lap)
                              : (named ? RadioLanguage.Format("ai_radio_schedule.cushion_behind_named", diff, qualifyingName, lap)
                                       : RadioLanguage.Format("ai_radio_schedule.cushion_behind_unnamed", diff, lap)));
                }
                var measurement = RaceDataTools.ReadGap(ctx, op, ahead);
                float gap = measurement.Seconds;
                if (op == null || !op.IsActive || !measurement.IsRaceGap || !Good(gap, 0.05, MaxRelevantGap)) return null;
                string name = ctx.SendDriverNames && op.CanUseName ? RadioPhraseCatalog.SafeRivalName(op.DriverRawName) : "";
                string duration = (measurement.IsEstimated ? RadioLanguage.Get("ai_radio_schedule.about") : "") + Number(gap) + RadioLanguage.Get("active_race_observer.seconds");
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
                if (Good(c.AmbientTemperature, -30, 60)) parts.Add(RadioLanguage.Get("ai_radio_schedule.air") + Number(c.AmbientTemperature) + RadioLanguage.Get("ai_radio_schedule.degrees_2"));
                if (Good(c.TrackTemperature, -30, 85)) parts.Add(RadioLanguage.Get("ai_radio_schedule.track") + Number(c.TrackTemperature) + RadioLanguage.Get("ai_radio_schedule.degrees_2"));
                if (Good(c.RainDensity, .01, 1)) parts.Add(RadioLanguage.Get("ai_radio_schedule.rain_reported"));
                if (parts.Count == 0) return null;
                string w = string.Join(", ", parts);
                return Of(variant, Capitalize(w + "."), RadioLanguage.Get("ai_radio_schedule.weather_update") + w + ".",
                    RadioLanguage.Get("ai_radio_schedule.conditions") + w + ".", RadioLanguage.Get("ai_radio_schedule.quick_weather_note") + w + ".",
                    RadioLanguage.Get("ai_radio_schedule.current_conditions") + w + ".",
                    RadioLanguage.Get("ai_radio_schedule.weather_picture") + w + ".",
                    RadioLanguage.Get("ai_radio_schedule.from_the_weather_radar") + w + ".",
                    RadioLanguage.Get("ai_radio_schedule.out_there_right_now") + w + ".");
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
                        return tank + RadioLanguage.Format("ai_radio_schedule.measured_in_practice_and_qualifying_litres", Number(estimate), ((int)Math.Floor(gs.FuelData.FuelLeft / estimate)));
                    return Good(estimate, .1, 100) && basis == FuelEstimate.Basis.Projected ? tank + " " + FuelEstimateLine(estimate, gs.FuelData.FuelLeft / estimate, variant) : tank;
                }
                // 0.49 (Rob 06.12., iRacing Road America, 15-Minuten-Rennen): „Noch 77,8 Liter, das reicht für etwa 78,2 Runden“ bei elf
                // Runden Renndistanz – im Sprint bringt die Reichweite nichts. Reicht der Tank mehr als doppelt bis ins Ziel, nur ein kurzer Satz.
                // Reichweite sonst in ganzen Runden (gesprochen „78 Runden“, nicht „78,2“).
                var outlook = FuelEstimate.From(ctx);
                float range = gs.FuelData.FuelLeft / perLap;
                if (PlentyOfFuel(range, outlook) && VirtualEnergyWatch.Current.Level < 0)
                    return Of(variant, RadioLanguage.Get("ai_radio_schedule.fuel_is_no_issue_plenty_to"),
                        RadioLanguage.Get("ai_radio_schedule.fuel_is_relaxed_well_beyond_the"),
                        RadioLanguage.Get("ai_radio_schedule.plenty_of_fuel_to_the_flag"),
                        RadioLanguage.Get("ai_radio_schedule.more_than_enough_fuel_for_the"));
                string laps = ((int)Math.Floor(range)).ToString(RadioLanguage.Culture);
                template=catalog.ReferenceFor("fuel-range",variant);
                string verdict = outlook?.Verdict();
                // LMU mit Energie-Limit: Energie gehört in dieselbe Meldung, inklusive was zuerst knapp wird.
                var energy = VirtualEnergyWatch.Current;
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
                    RadioLanguage.Get("ai_radio_schedule.last_three_clean_laps_average") + avg +
                    RadioLanguage.Get("ai_radio_schedule.all_within") + spread + RadioLanguage.Get("ai_radio_schedule.seconds"),
                    RadioLanguage.Format("ai_radio_schedule.your_average_over_three_clean_laps", avg, spread),
                    RadioLanguage.Format("ai_radio_schedule.consistency_check_seconds_between_your_fastest", spread, avg),
                    RadioLanguage.Format("ai_radio_schedule.recent_laps_average_all_three_within", avg, spread),
                    RadioLanguage.Format("ai_radio_schedule.pace_check_average_over_the_last", avg, spread),
                    RadioLanguage.Format("ai_radio_schedule.nice_rhythm_average_only_seconds_of", avg, spread),
                    RadioLanguage.Format("ai_radio_schedule.three_clean_in_a_row_average", avg, spread),
                    RadioLanguage.Format("ai_radio_schedule.on_pace_over_the_last_three", avg, spread));
            }
            if (topic == "status") {
                if (gs.SessionData.SessionType == SessionType.Race)
                {
                    var session = gs.SessionData;
                    if (session.ClassPosition <= 0) return null;
                    string rank = RaceRadioLanguage.Rank(session, session.ClassPosition);
                    if (RaceRadioLanguage.SeparateClass(session) && session.OverallPosition > 0 && session.OverallPosition != session.ClassPosition)
                        rank += RadioLanguage.Format("ai_radio_schedule.p_overall", session.OverallPosition);
                    int start = RaceStartLatch.Position(session);
                    int change = start > 0 ? start - session.ClassPosition : 0;
                    if (change == 0) { string progress = Compose("progress", ctx); return string.IsNullOrEmpty(progress) ? rank + "." : rank + ". " + progress; }
                    int count = Math.Abs(change);
                    bool gained = change > 0;
                    bool one = count == 1;
                    return Of(variant,
                        RadioLanguage.Format(gained ? (one ? "ai_radio_schedule.pos_since_start_gained_single" : "ai_radio_schedule.pos_since_start_gained_plural") : (one ? "ai_radio_schedule.pos_since_start_lost_single" : "ai_radio_schedule.pos_since_start_lost_plural"), rank, count),
                        RadioLanguage.Format(gained ? (one ? "ai_radio_schedule.pos_status_gained_single" : "ai_radio_schedule.pos_status_gained_plural") : (one ? "ai_radio_schedule.pos_status_lost_single" : "ai_radio_schedule.pos_status_lost_plural"), rank, count),
                        RadioLanguage.Format(gained ? "ai_radio_schedule.pos_running_order_gained" : "ai_radio_schedule.pos_running_order_lost", rank, count),
                        RadioLanguage.Format(gained ? (one ? "ai_radio_schedule.pos_moved_up_single" : "ai_radio_schedule.pos_moved_up_plural") : (one ? "ai_radio_schedule.pos_given_away_single" : "ai_radio_schedule.pos_given_away_plural"), rank, count),
                        RadioLanguage.Format(gained ? (one ? "ai_radio_schedule.pos_running_started_back_single" : "ai_radio_schedule.pos_running_started_back_plural") : (one ? "ai_radio_schedule.pos_running_started_up_single" : "ai_radio_schedule.pos_running_started_up_plural"), rank, count),
                        RadioLanguage.Format(gained ? "ai_radio_schedule.pos_tally_gained" : (RaceRhythm.PlentyLeftNow ? "ai_radio_schedule.pos_tally_lost_long" : "ai_radio_schedule.pos_tally_lost_short"), rank, count),
                        RadioLanguage.Format(gained ? (one ? "ai_radio_schedule.pos_check_gained_single" : "ai_radio_schedule.pos_check_gained_plural") : (one ? "ai_radio_schedule.pos_check_lost_single" : "ai_radio_schedule.pos_check_lost_plural"), rank, count),
                        RadioLanguage.Format(gained ? (one ? "ai_radio_schedule.good_work_gained_single" : "ai_radio_schedule.good_work_gained_plural") : "ai_radio_schedule.behind_where_started", count, rank));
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
                string rankLabel = pos ? RadioLanguage.Format(inClass ? "ai_radio_schedule.timesheet_rank_class" : "ai_radio_schedule.timesheet_rank_overall", p) : "";
                return WithDeparted(gone, ctx.SendDriverNames, Of(variant,
                    RadioLanguage.Get("ai_radio_schedule.your_best_time_so_far") + best + "." +
                        (pos ? RadioLanguage.Format("ai_radio_schedule.timesheet_currently_pos", rankLabel) : ""),
                    pos ? RadioLanguage.Format("ai_radio_schedule.best_so_far_pos", best, rankLabel) : RadioLanguage.Format("ai_radio_schedule.best_so_far_nopos", best),
                    pos ? RadioLanguage.Format("ai_radio_schedule.timesheet_pos_with_best", rankLabel, best)
                        : RadioLanguage.Format("ai_radio_schedule.your_benchmark", best),
                    pos ? RadioLanguage.Format("ai_radio_schedule.your_mark_stands_pos", best, rankLabel) : RadioLanguage.Format("ai_radio_schedule.your_mark_stands_nopos", best),
                    pos ? RadioLanguage.Format("ai_radio_schedule.quickest_lap_today_pos", best, rankLabel) : RadioLanguage.Format("ai_radio_schedule.quickest_lap_today_nopos", best),
                    pos ? RadioLanguage.Format("ai_radio_schedule.reference_time_pos", best, rankLabel) : RadioLanguage.Format("ai_radio_schedule.reference_time_nopos", best),
                    pos ? RadioLanguage.Format("ai_radio_schedule.pos_with_your_best", rankLabel, best) : RadioLanguage.Format("ai_radio_schedule.your_best_only", best),
                    pos ? RadioLanguage.Format("ai_radio_schedule.quick_timesheet_note_pos", best, rankLabel) : RadioLanguage.Format("ai_radio_schedule.quick_timesheet_note_nopos", best)));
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
                    bool oneMin=minutes==1;
                    string minStr=minutes.ToString(RadioLanguage.Culture);
                    // Funkfeuer 30.11.: „Noch etwa # Minuten auf der Uhr.“ fiel in den Logs 40-mal wörtlich gleich. Acht Fassungen, zufällig.
                    return Of(variant,
                        RadioLanguage.Format(oneMin ? "ai_radio_schedule.time_left_clock_single" : "ai_radio_schedule.time_left_clock_plural", minStr),
                        RadioLanguage.Format(oneMin ? "ai_radio_schedule.time_clock_check_single" : "ai_radio_schedule.time_clock_check_plural", minStr),
                        RadioLanguage.Format(oneMin ? "ai_radio_schedule.time_left_session_single" : "ai_radio_schedule.time_left_session_plural", minStr),
                        RadioLanguage.Format(oneMin ? "ai_radio_schedule.time_remaining_single" : "ai_radio_schedule.time_remaining_plural", minStr),
                        RadioLanguage.Format(oneMin ? "ai_radio_schedule.time_still_to_use_single" : "ai_radio_schedule.time_still_to_use_plural", minStr),
                        RadioLanguage.Format(oneMin ? "ai_radio_schedule.time_eye_on_clock_single" : "ai_radio_schedule.time_eye_on_clock_plural", minStr),
                        RadioLanguage.Format(oneMin ? "ai_radio_schedule.time_use_well_single" : "ai_radio_schedule.time_use_well_plural", minStr),
                        RadioLanguage.Format(oneMin ? "ai_radio_schedule.time_check_to_run_single" : "ai_radio_schedule.time_check_to_run_plural", minStr));
                }
                if(!s.SessionHasFixedTime && s.SessionNumberOfLaps>0 && s.SessionLapsRemaining>0 && s.SessionLapsRemaining<10000)
                {
                    // AMS2 Spa 23.11.: Die Restrunden der Sim folgen dem Führenden und zählen die laufende Runde mal mit, mal nicht.
                    // Gesagt wird, was nach der laufenden Runde noch kommt – aus Robs eigenen Runden, gedeckelt durch die Sim (überrundet).
                    int n=Math.Min(s.SessionNumberOfLaps-Math.Max(0,s.CompletedLaps)-1, s.SessionLapsRemaining);
                    if(n<0) return null;
                    if(n==0) return Of(variant,
                        RadioLanguage.Get("ai_radio_schedule.this_is_the_last_lap"),
                        RadioLanguage.Get("ai_radio_schedule.final_lap_running"),
                        RadioLanguage.Get("ai_radio_schedule.last_lap_bring_it_home_clean"),
                        RadioLanguage.Get("ai_radio_schedule.this_is_it_final_lap"),
                        RadioLanguage.Get("ai_radio_schedule.final_lap_stay_focused_to_the"),
                        RadioLanguage.Get("ai_radio_schedule.one_more_the_last_one_give"),
                        RadioLanguage.Get("ai_radio_schedule.last_lap_underway_no_mistakes_now"),
                        RadioLanguage.Get("ai_radio_schedule.last_lap_bring_it_home"));
                    bool one=n==1;
                    return Of(variant,
                        RadioLanguage.Format(one ? "ai_radio_schedule.laps_after_this_more_single" : "ai_radio_schedule.laps_after_this_more_plural", n),
                        RadioLanguage.Format(one ? "ai_radio_schedule.laps_after_this_flag_single" : "ai_radio_schedule.laps_after_this_flag_plural", n),
                        RadioLanguage.Format("ai_radio_schedule.lap_count_this_one_and_more", n),
                        RadioLanguage.Format(one ? "ai_radio_schedule.laps_this_then_to_run_single" : "ai_radio_schedule.laps_this_then_to_run_plural", n),
                        RadioLanguage.Format(one ? "ai_radio_schedule.laps_left_after_this_single" : "ai_radio_schedule.laps_left_after_this_plural", n),
                        RadioLanguage.Format("ai_radio_schedule.lap_counter_after_this_one", n),
                        RadioLanguage.Format(one ? "ai_radio_schedule.laps_this_one_and_more_stay_single" : "ai_radio_schedule.laps_this_one_and_more_stay_plural", n),
                        RadioLanguage.Format(one ? "ai_radio_schedule.laps_for_info_after_this_single" : "ai_radio_schedule.laps_for_info_after_this_plural", n));
                }
                return null;
            }
            if(topic == "stint") {
                if(ctx.Memory==null)return null;
                float fuel=ctx.Memory.AverageFuelPerLap();var wear=ctx.Memory.AverageWearPerLap();var parts=new List<string>();
                if(Good(fuel,.1,100))parts.Add(RadioLanguage.Get("ai_radio_schedule.measured_consumption")+Number(fuel)+RadioLanguage.Get("ai_radio_schedule.litres_per_lap"));
                if(wear!=null && wear.Length==4 && wear.All(w=>Good(w,0,100)) && wear.Max()>=0.1)parts.Add(RadioLanguage.Get("ai_radio_schedule.most_worn_tyre_loses") + Number(wear.Max()) + RadioLanguage.Get("ai_radio_schedule.percentage_points_per_lap"));
                if(parts.Count==0)return null;
                string joined=string.Join(". ",parts)+".";
                string lower=char.ToLower(joined[0], RadioLanguage.Culture)+joined.Substring(1);
                return Of(variant, joined, RadioLanguage.Get("ai_radio_schedule.stint_update")+lower,
                    RadioLanguage.Get("ai_radio_schedule.from_the_stint_so_far")+lower,
                    RadioLanguage.Get("ai_radio_schedule.stint_numbers")+lower,
                    RadioLanguage.Get("ai_radio_schedule.quick_stint_check")+lower,
                    RadioLanguage.Get("ai_radio_schedule.from_the_data")+lower,
                    RadioLanguage.Get("ai_radio_schedule.stint_tally_so_far")+lower,
                    RadioLanguage.Get("ai_radio_schedule.stint_telemetry")+lower);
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
                return Rain ? AiRadioSchedule.Of(variant, RadioLanguage.Get("ai_radio_schedule.rain_is_being_reported_careful_the"),
                        RadioLanguage.Get("ai_radio_schedule.rain_s_arriving_brake_a_bit"),
                        RadioLanguage.Get("ai_radio_schedule.heads_up_rain_reported_stay_off"),
                        RadioLanguage.Get("ai_radio_schedule.it_s_starting_to_rain_stay"),
                        RadioLanguage.Get("ai_radio_schedule.rain_reported_gentle_steering_gentle_throttle"),
                        RadioLanguage.Get("ai_radio_schedule.first_drops_are_here_track_will"),
                        RadioLanguage.Get("ai_radio_schedule.rain_setting_in_leave_more_room"),
                        RadioLanguage.Get("ai_radio_schedule.careful_it_s_raining_feel_out"))
                    : AiRadioSchedule.Of(variant, RadioLanguage.Get("ai_radio_schedule.no_more_rain_reported_the_track"),
                        RadioLanguage.Get("ai_radio_schedule.rain_has_stopped_the_racing_line"),
                        RadioLanguage.Get("ai_radio_schedule.no_more_rain_grip_will_come"),
                        RadioLanguage.Get("ai_radio_schedule.dry_from_above_now_off_line"),
                        RadioLanguage.Get("ai_radio_schedule.rain_s_over_the_line_gets"),
                        RadioLanguage.Get("ai_radio_schedule.it_s_stopped_raining_look_for"),
                        RadioLanguage.Get("ai_radio_schedule.rain_s_gone_the_track_is"),
                        RadioLanguage.Get("ai_radio_schedule.rain_has_eased_grip_is_building"));
            if (float.IsNaN(Track) || float.IsNaN(old.Track)) return null;
            float d = Track - old.Track;
            if (Math.Abs(d) < 1.5f) return null;
            string delta = N(Math.Abs(d));
            string track = N(Track);
            bool warmer = d > 0;
            return AiRadioSchedule.Of(variant,
                RadioLanguage.Format(warmer ? "ai_radio_schedule.weather_track_change_1_warmer" : "ai_radio_schedule.weather_track_change_1_cooler", delta, track),
                RadioLanguage.Format(warmer ? "ai_radio_schedule.weather_track_change_2_warmer" : "ai_radio_schedule.weather_track_change_2_cooler", track, delta),
                float.IsNaN(Air)
                    ? RadioLanguage.Format(warmer ? "ai_radio_schedule.weather_track_change_3_warmer_noair" : "ai_radio_schedule.weather_track_change_3_cooler_noair", track)
                    : RadioLanguage.Format(warmer ? "ai_radio_schedule.weather_track_change_3_warmer_air" : "ai_radio_schedule.weather_track_change_3_cooler_air", track, N(Air)),
                RadioLanguage.Format(warmer ? "ai_radio_schedule.weather_track_change_4_warmer" : "ai_radio_schedule.weather_track_change_4_cooler", track, delta),
                RadioLanguage.Format(warmer ? "ai_radio_schedule.weather_track_change_5_warmer" : "ai_radio_schedule.weather_track_change_5_cooler", track, delta),
                RadioLanguage.Format(warmer ? "ai_radio_schedule.weather_track_change_6_warmer" : "ai_radio_schedule.weather_track_change_6_cooler", track),
                RadioLanguage.Format(warmer ? "ai_radio_schedule.weather_track_change_7_warmer" : "ai_radio_schedule.weather_track_change_7_cooler", track, delta),
                RadioLanguage.Format(warmer ? "ai_radio_schedule.weather_track_change_8_warmer" : "ai_radio_schedule.weather_track_change_8_cooler", track));
        }
    }
}
