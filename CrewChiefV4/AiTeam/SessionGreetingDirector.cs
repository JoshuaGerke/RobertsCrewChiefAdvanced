using System;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Wählt einen von zwölf voneinander unterscheidbaren Gesprächseinstiegen für
    /// die bestehende KI-Begrüßung. Alle Fakten kommen separat aus dem GameState;
    /// die Sprachvarianten enthalten absichtlich keine Telemetriebehauptungen.
    /// Es werden weder Audio noch Cloud-Anfragen aus dieser Klasse ausgelöst.
    /// </summary>
    public sealed class SessionGreetingDirector
    {
        // Rob 17.11.2026: „So begrüßt keiner seinen Rennfahrer.“ Kein Wohlfühl-Text mehr, sondern wie am Kommandostand:
        // kurzer Funkcheck, dann Strecke, Session, Bedingungen, Feld und ein Satz, der anschiebt.
        private static string[] Openings => RadioLanguage.Pick("session_greeting_director.openings");

        /// <summary>Ein Satz, der anschiebt – passend zur Session, ohne Behauptungen über Daten.</summary>
        internal static string Motivation(SessionType type, int variant)
        {
            bool race = type == SessionType.Race, quali = type == SessionType.Qualify || type == SessionType.PrivateQualify;
            var pool = RadioLanguage.Pick(race ? "session_greeting_director.motivation_race"
                : quali ? "session_greeting_director.motivation_quali"
                : "session_greeting_director.motivation_practice");
            string line = pool[((variant % pool.Length) + pool.Length) % pool.Length];
            // AMS2 Buenos Aires 04.12.: „das Rennen ist lang“ vor einem 5-Runden-Rennen.
            if (race && !RaceRhythm.PlentyLeftNow && line == pool[4])
                line = RadioLanguage.Get("session_greeting_director.stay_calm_at_the_start_short");
            return line;
        }

        /// <summary>Feldgröße und – außerhalb des Rennens – wie viele gerade draußen sind; leer ohne Gegnerdaten.</summary>
        /// <summary>Feldgröße aus dem Lagebild direkt aus der Sim (größte gemeldete Zahl aus Fahrerliste und Platz), 0 = keines.</summary>
        internal static int NativeFieldSize()
        {
            var v = Field.FieldService.Fresh(2);
            return v == null ? 0 : Math.Max(v.NumCars, v.MaxPlace);
        }

        /// <summary>
        /// Monza 21.11.: „Startplatz 24 von 21“ – Crew Chief kannte 20 Gegner, im Feld standen 31 Autos. Die Sim selbst zählt:
        /// die größere der beiden Angaben gilt, und nie kleiner als der eigene Platz.
        /// </summary>
        internal static int FieldSize(GameStateData gs)
        {
            int mapped = gs?.OpponentData == null ? 1 : gs.OpponentData.Values.Count(o => o != null && o.IsActive) + 1;
            // iRacing 27.11.: Crew Chief meldet im Training Platz 1000 als Platzhalter – daraus wurden „1000 Autos im Feld“.
            int own = gs == null ? 0 : Math.Max(Plausible(gs.SessionData.ClassPosition), Plausible(gs.SessionData.OverallPosition));
            return Math.Max(Math.Max(mapped, NativeFieldSize()), own);
        }

        private static int Plausible(int position) => position > 0 && position < MaxPlausibleField ? position : 0;
        internal const int MaxPlausibleField = 200;

        internal static string FieldLine(GameStateData gs)
        {
            if (gs?.OpponentData == null) return "";
            var active = gs.OpponentData.Values.Where(o => o != null && o.IsActive).ToList();
            if (active.Count == 0 && NativeFieldSize() <= 1) return ""; // beim Laden fehlen Gegnerdaten oft noch – dann lieber nichts behaupten
            int cars = FieldSize(gs);
            // RaceRoom Laguna 27.11.: „2 Autos im Feld“ beim Laden, es waren 16. Ein so kleines Feld außerhalb des Rennens ist meist noch
            // nicht geladen – dann lieber nichts behaupten.
            if (cars <= 2 && gs.SessionData.SessionType != SessionType.Race) return "";
            string c = cars.ToString(RadioLanguage.Culture);
            if (gs.SessionData.SessionType == SessionType.Race)
                return gs.SessionData.ClassPosition > 0 ? "" : RadioLanguage.Format("session_greeting_director.cars_on_the_grid", c);
            int inPits = active.Count(o => o.InPits);
            // InPits setzen nicht alle Sims; ohne ein einziges Auto in der Box nennen wir nur die Feldgröße.
            if (inPits == 0) return RadioLanguage.Format("session_greeting_director.cars_in_the_session", c);
            // Monza 21.11.: „21 Autos im Feld, 0 davon gerade draußen“ – die Null klingt falsch. Dann: alle noch in der Box.
            if (inPits >= active.Count) return RadioLanguage.Format("session_greeting_director.cars_in_the_session_all_still", c);
            string o2 = (active.Count - inPits).ToString(RadioLanguage.Culture);
            return RadioLanguage.Format("session_greeting_director.cars_in_the_session_of_them", c, o2);
        }

        // Openings is now loaded from Lang/<code>.json via RadioLanguage.Pick("session_greeting_director.openings").

        private readonly Random random = new Random();
        private readonly System.Collections.Generic.Queue<int> variantBag = new System.Collections.Generic.Queue<int>();
        private int previousOpening = -1;
        public const int VariantCount = 12;

        private int NextVariant()
        {
            // Einmaliger Shuffle-Beutel: alle 12 Varianten bevor eine wiederholt wird.
            // Am Beutelübergang keine direkte Wiederholung.
            if (variantBag.Count == 0)
            {
                var indices = new int[Openings.Length];
                for (int i = 0; i < indices.Length; i++) indices[i] = i;
                for (int i = indices.Length - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    int temp = indices[i]; indices[i] = indices[j]; indices[j] = temp;
                }
                if (indices[0] == previousOpening)
                {
                    int swap = indices[0]; indices[0] = indices[1]; indices[1] = swap;
                }
                foreach (int index in indices) variantBag.Enqueue(index);
            }
            previousOpening = variantBag.Dequeue();
            return previousOpening;
        }

        /// <summary>Small, factual greeting independent of changing gaps, RPM, laps and cloud reasoning.</summary>
        public ObservedRaceCall CreateCall(RaceDataContext context, DateTime windowEnd, string driverName, TeamMember speaker, string bestLapLine = null)
        {
            var gs = context == null ? null : context.GameState;
            if (gs == null || context.TelemetryAgeSeconds < 0 || context.TelemetryAgeSeconds > 1 ||
                context.NowUtc > windowEnd || !SafeToGreet(gs.SessionData.SessionType, gs.SessionData.SessionPhase,
                    gs.PitData.InPitlane, gs.PositionAndMotionData.CarSpeed)) return null;
            if (gs.SessionData.SessionType == SessionType.Race && gs.SessionData.SessionPhase == SessionPhase.Countdown)
                return null;
            string track = gs.SessionData.TrackDefinition == null ? null : gs.SessionData.TrackDefinition.name;
            if (string.IsNullOrWhiteSpace(track)) return null;
            string trackForRadio = track.Split(':')[0].Replace('_', ' ').Trim();
            string name = string.IsNullOrWhiteSpace(driverName) ? "Rob" : driverName.Trim();
            string opening = Openings[NextVariant()].Replace("Rob", name).Replace("Ben", TeamRouter.DisplayName(speaker));
            var type = gs.SessionData.SessionType;
            bool race = type == SessionType.Race, qualifying = type == SessionType.Qualify || type == SessionType.PrivateQualify;
            // 0.47 (Rob 04.12., RaceRoom Silverstone): Vor dem Rennen bleibt oft nur die Startaufstellung. Dann zählt erst das Wichtige:
            // kurzer Gruß, Distanz, Startplatz, Wetter, Sprit-Strategie, ein Satz zum Start.
            if (race) opening = ShortOpening(opening, TeamRouter.DisplayName(speaker));
            // iRacing MX-5 28.11.: „Watkinsglen 2021 Fullnoloop“ ist der interne Name; das Lagebild kennt „Watkins Glen“.
            string display = Field.FieldService.Fresh(2)?.Track;
            string place = " " + SpokenTrack(!string.IsNullOrWhiteSpace(display) ? display : track) + ", " + RadioLanguage.Get(race ? "session_greeting_director.race" : qualifying ? "session_greeting_director.qualifying" : "session_greeting_director.practice") +
                (race ? RaceDistance(gs.SessionData) : "") + ". ";
            string weather = GreetingWeather(context);
            string field = FieldLine(gs);
            int grid = FieldSize(gs);
            string start = race && gs.SessionData.ClassPosition > 0 ? (RadioLanguage.IsGerman ? "Startplatz " + gs.SessionData.ClassPosition +
                (RaceRadioLanguage.SeparateClass(gs.SessionData) ? " in deiner Klasse. " : grid > 1 ? " von " + grid + ". " : ". ") :
                RadioLanguage.Get("session_greeting_director.starting") + RaceRadioLanguage.Rank(gs.SessionData, gs.SessionData.ClassPosition) +
                (!RaceRadioLanguage.SeparateClass(gs.SessionData) && grid > 1 ? RadioLanguage.Format("session_greeting_director.of_grid", grid) : "") + ". ") : "";
            string encouragement = Motivation(type, random.Next(8));
            string strategy = race ? FuelPlan(context) : "";
            return new ObservedRaceCall {
                Topic = "greeting", Text = race ? opening + place + start + weather + field + strategy + encouragement :
                    opening + place + weather + field + start + (string.IsNullOrWhiteSpace(bestLapLine) ? "" : bestLapLine.Trim() + " ") + encouragement,
                Evidence = "confirmed_track_and_session; weather_only_when_fresh", Member = speaker, Priority = 3,
                SessionId = gs.SessionData.SessionId, SessionType = type, Position = -1, AllowPitlane = true,
                DetectedUtc = context.NowUtc, ExpiresUtc = windowEnd,
                AdditionalValidity = live => live.SessionData.TrackDefinition != null && live.SessionData.TrackDefinition.name == track &&
                    (type != SessionType.Race || BeforeStart(live)) &&
                    (start.Length == 0 || live.SessionData.ClassPosition == gs.SessionData.ClassPosition) &&
                    (weather.Length == 0 || weather == GreetingWeather(new RaceDataContext { GameState = live, NowUtc = DateTime.UtcNow }))
            };
        }

        /// <summary>Nur der erste Satz der Begrüßung („Okay Rob, Ben hier.“) – vor dem Rennen zählt die Zeit bis Grün.</summary>
        internal static string ShortOpening(string opening, string speakerName = "Ben")
        {
            if (string.IsNullOrEmpty(opening)) return opening;
            // Bis zum Satz, in dem sich der Sprecher meldet („Willkommen zurück im Auto, Rob. Ben hier.“ bleibt ganz).
            for (int end = opening.IndexOf(". ", StringComparison.Ordinal); end > 0; end = opening.IndexOf(". ", end + 2, StringComparison.Ordinal))
                if (string.IsNullOrEmpty(speakerName) || opening.Substring(0, end).Contains(speakerName)) return opening.Substring(0, end + 1);
            return opening;
        }

        /// <summary>
        /// 0.47: Die Begrüßung vor dem Rennen gilt nur bis zum Start. Ampel läuft oder grün (außer Start aus der Boxengasse): sie entfällt,
        /// damit nichts in den Start hineinredet.
        /// </summary>
        internal static bool BeforeStart(GameStateData live)
        {
            var phase = live.SessionData.SessionPhase;
            if (phase == SessionPhase.Countdown) return false;
            if (phase == SessionPhase.Green) return live.PitData.InPitlane || RaceSituationWatch.InFormation(live, DateTime.UtcNow);
            return true;
        }

        /// <summary>Renndistanz für die Begrüßung: „ über 15 Minuten“ oder „ über 12 Runden“, leer wenn unbekannt.</summary>
        internal static string RaceDistance(SessionData s)
        {
            if (s == null) return "";
            if (s.SessionHasFixedTime && s.SessionTotalRunTime >= 60 && s.SessionTotalRunTime < 48 * 3600)
            {
                int minutes = (int)Math.Round(s.SessionTotalRunTime / 60.0);
                if (minutes >= 120 && minutes % 60 == 0)
                {
                    string h = (minutes / 60).ToString(RadioLanguage.Culture);
                    return RadioLanguage.Format("session_greeting_director.hours", h);
                }
                string m = minutes.ToString(RadioLanguage.Culture);
                return RadioLanguage.Format("session_greeting_director.minutes", m);
            }
            int laps = RaceRhythm.SessionLaps(s);
            if (laps <= 0) return "";
            string l = laps.ToString(RadioLanguage.Culture);
            return laps == 1 ? RadioLanguage.Get("session_greeting_director.one_lap") :
                RadioLanguage.Format("session_greeting_director.laps", l);
        }

        /// <summary>
        /// Sprit-Strategie vor dem Start, nur aus dem Verbrauch von Training und Quali dieser Strecke (Prüfliste 9). Ohne diese Daten
        /// sagt Ben nichts dazu – eine Hochrechnung aus dem Stand wäre geraten.
        /// </summary>
        internal static string FuelPlan(RaceDataContext context)
        {
            var gs = context?.GameState;
            if (gs == null || context.Memory == null || !(FuelCarry.For(gs) > 0)) return "";
            FuelEstimate e;
            try { e = FuelEstimate.From(context); } catch (Exception) { return ""; }
            if (e == null || !e.ProvisionalConsumption || e.PerLap != FuelCarry.For(gs)) return "";
            string lead = RadioLanguage.Get("session_greeting_director.fuel_from_practice");
            if (e.AdditionalWithoutReserve + e.ReserveLitres <= 0)
                return lead + RadioLanguage.Get("session_greeting_director.enough_to_the_finish");
            if (e.AdditionalWithoutReserve <= 0)
                return lead + RadioLanguage.Get("session_greeting_director.tight_little_reserve");
            return lead + (gs.PitData.IsRefuellingAllowed
                ? RadioLanguage.Get("session_greeting_director.not_enough_we_need_a_fuel")
                : RadioLanguage.Get("session_greeting_director.not_enough_we_have_to_save"));
        }

        private static readonly object weatherGate = new object();
        private static string lastWeatherTrack, lastWeatherText;
        private static DateTime lastWeatherUtc = DateTime.MinValue;
        /// <summary>So lange gilt das zuletzt gemessene Wetter derselben Strecke noch für die Begrüßung.</summary>
        internal static readonly TimeSpan WeatherCarryOver = TimeSpan.FromMinutes(20);

        private static string GreetingWeather(RaceDataContext context)
        {
            string track = context.GameState.SessionData.TrackDefinition?.name;
            string measured = MeasuredWeather(context);
            lock (weatherGate)
            {
                if (measured.Length > 0 && !string.IsNullOrEmpty(track))
                { lastWeatherTrack = track; lastWeatherText = measured; lastWeatherUtc = context.NowUtc; }
                // AMS2 Buenos Aires 04.12.: In der Quali kam das Wetter, im Rennen fehlte es, weil zum Rennstart noch kein frischer
                // Messwert da war. Dieselbe Strecke, vor höchstens 20 Minuten gemessen: der Wert gilt noch.
                if (measured.Length == 0 && track != null && track == lastWeatherTrack && lastWeatherText != null &&
                    context.NowUtc >= lastWeatherUtc && context.NowUtc - lastWeatherUtc <= WeatherCarryOver)
                    return lastWeatherText;
            }
            return measured;
        }

        internal static void ForgetWeather() { lock (weatherGate) { lastWeatherTrack = lastWeatherText = null; lastWeatherUtc = DateTime.MinValue; } }

        private static string MeasuredWeather(RaceDataContext context)
        {
            var c = context.GameState.Conditions.LatestConditions;
            if (c == null || !WeatherWatch.Fresh(context.NowUtc, c.Time)) return "";
            var parts = new System.Collections.Generic.List<string>();
            // Rob 17.11.: Luft und Strecke gehören zusammen in die Begrüßung, dazu Regen und Wind.
            if (TrackAwareness.InRange(c.AmbientTemperature, -30, 60).HasValue)
                parts.Add(RadioLanguage.Get("ai_radio_schedule.air") + Math.Round(c.AmbientTemperature).ToString(RadioLanguage.Culture) + RadioLanguage.Get("ai_radio_schedule.degrees_2"));
            if (TrackAwareness.InRange(c.TrackTemperature, -30, 85).HasValue)
                parts.Add(RadioLanguage.Get("ai_radio_schedule.track") + Math.Round(c.TrackTemperature).ToString(RadioLanguage.Culture) + RadioLanguage.Get("ai_radio_schedule.degrees_2"));
            if (c.RainDensity >= .01 && c.RainDensity <= 1) parts.Add(RadioLanguage.Get("ai_radio_schedule.rain_reported"));
            if (TrackAwareness.InRange(c.WindSpeed, .5, 150).HasValue)
                parts.Add(c.WindSpeed * 3.6 < 8 ? RadioLanguage.Get("session_greeting_director.hardly_any_wind") :
                    RadioLanguage.Get("session_greeting_director.wind") + Math.Round(c.WindSpeed * 3.6).ToString(RadioLanguage.Culture) +
                    RadioLanguage.Get("session_greeting_director.kilometres_per_hour"));
            // Zero rain does not establish sunshine, cloud cover or a dry track.
            if (parts.Count == 0) return "";
            string text = string.Join(", ", parts) + ". ";
            return char.ToUpperInvariant(text[0]) + text.Substring(1);
        }

        public static bool SafeToGreet(SessionType type, SessionPhase phase, bool inPitlane, float speedMetresPerSecond)
        {
            if (type == SessionType.Unavailable || phase == SessionPhase.Unavailable ||
                phase == SessionPhase.Checkered || phase == SessionPhase.Finished ||
                phase == SessionPhase.FullCourseYellow || float.IsNaN(speedMetresPerSecond) ||
                float.IsInfinity(speedMetresPerSecond) || speedMetresPerSecond < 0)
                return false;
            if (phase == SessionPhase.Garage || phase == SessionPhase.Gridwalk ||
                phase == SessionPhase.Countdown)
                return true;
            if (phase == SessionPhase.Formation)
                return speedMetresPerSecond < 2.0f; // nicht in die rollende Formation funken
            // Beim laufenden Rennen kein Begrüßungsfunkspruch nach dem Rennstart.
            // Training / Qualifying dürfen in der Box bzw. im Stand begrüßt werden.
            if (phase != SessionPhase.Green) return false;
            // Rennstart aus der Box: nur im Stand, innerhalb des kurzen Begrüßungsfensters
            // (Zeitfenster wird vom AiTeamService kontrolliert).
            if (type == SessionType.Race) return inPitlane && speedMetresPerSecond < 1.0f;
            return speedMetresPerSecond < 1.0f || inPitlane && speedMetresPerSecond <= 8.3f;
        }

        public string NextCue(SessionType type, SessionPhase phase, bool inPitlane, float speedMetresPerSecond)
        {
            // Vorhersagbare, testbare Variation ohne instabile Hashcodes oder Cloud-Abfragen.
            int next = NextVariant();
            string context = phase == SessionPhase.Garage ? "Garage" :
                phase == SessionPhase.Gridwalk || phase == SessionPhase.Countdown || phase == SessionPhase.Formation ? "Startaufstellung/Startvorbereitung" :
                inPitlane ? "Boxengasse" : "stehendes Fahrzeug, genauer Standort nicht bestätigt";
            string session = type == SessionType.Race ? "Rennen" :
                type == SessionType.Qualify || type == SessionType.PrivateQualify ? "Qualifikation" : "Training bzw. freie Fahrt";
            return "Begrüßungsvorlage (sinngemäß, natürlich umformulieren, nicht wörtlich ablesen): '" + Openings[next] +
                "'. Sicher erkannter Sessiontyp: " + session + ". Standortklassifikation: " + context +
                ". Verwende eine zeitneutrale Begrüßung, keine erfundene Tageszeit. Keine Behauptung über Wetter, Grip, Training oder Strategie ohne bestätigte Daten. " +
                "Ben begrüßt zuerst; Mik ergänzt nur bei einem Rennen und nur bei einem echten strategischen Befund. " +
                "Keine Grußwiederholung und keine Aufzählung aller Telemetriegrößen.";
        }

        /// <summary>Interne Streckennamen wie "Monza:Monza_2020" so, wie man sie spricht ("Monza").</summary>
        internal static string SpokenTrack(string track)
        {
            // iRacing 27.11.: der Name kam mit Anführungszeichen ("snetterton 300").
            string name = (RadioPhraseCatalog.RepairEncoding(track) ?? "").Split(':')[0].Trim().Trim('"', '\'').Trim();
            // AC 20.11.: „ks nurburgring“ – Kunos- und Mod-Kürzel vor dem Namen sind kein Streckenname.
            name = System.Text.RegularExpressions.Regex.Replace(name, @"^(?:ks|rt|acu|rss|vrc|rj|sx)_", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            name = name.Replace('_', ' ').Trim();
            if (name.Length > 0 && name == name.ToLowerInvariant())
            {
                var words = name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < words.Length; i++)
                {
                    string w = words[i];
                    words[i] = w == "nurburgring" ? "Nürburgring" : w == "nordschleife" ? "Nordschleife" :
                        char.ToUpperInvariant(w[0]) + w.Substring(1);
                }
                name = string.Join(" ", words);
            }
            return name.Length > 0 ? name : track;
        }
    }
}
