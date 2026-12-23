using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CrewChiefV4.AiTeam.Hazards;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    // A bounded, non-blocking hand-off BEFORE native voice suppression. No audio/network work here.
    public static class NativeTrafficBridge
    {
        public sealed class Detection
        {
            public int SessionId;
            public SessionType Type;
            public DateTime Utc;
            public bool Behind;
            public string[] Names;
        }
        private static readonly ConcurrentQueue<Detection> queue = new ConcurrentQueue<Detection>();
        public static volatile bool Enabled;
        public static void Publish(GameStateData gs, IEnumerable<string> names, bool behind)
        {
            if (!Enabled || gs == null || gs.SessionData.SessionType != SessionType.Race || names == null) return;
            var copy = names.Where(n=>!string.IsNullOrWhiteSpace(n) && n.Length<=128).Take(16).ToArray();
            if (copy.Length == 0) return;
            queue.Enqueue(new Detection { SessionId=gs.SessionData.SessionId, Type=gs.SessionData.SessionType,
                Utc=DateTime.UtcNow, Behind=behind, Names=copy });
            while (queue.Count > 32) { Detection unused; queue.TryDequeue(out unused); }
        }
        public static bool TryTake(out Detection detection) { return queue.TryDequeue(out detection); }
        public static void Clear() { Detection unused; while (queue.TryDequeue(out unused)) { } }
    }

    /// <summary>Local race traffic, independent of LLMs and optional reporting timers.
    /// Own previously observed speed at the SAME route section distinguishes slow cars from normal corner braking.
    /// Side/clear calls remain exclusively with the existing Sara spotter.</summary>
    public sealed class RaceTrafficWatch
    {
        private static readonly string[] StoppedPhrasesDe = {
            "Vorsicht, stehendes Fahrzeug voraus.", "Achtung, vor dir steht ein Wagen.", "Stehender Wagen voraus, bleib aufmerksam.",
            "Wagen steht auf der Strecke voraus. Weite Linie, Tempo raus.",
            "Vorsicht, liegengebliebenes Auto voraus.",
            "Achtung, da vorne steht einer. Rechtzeitig ausweichen."
        };
        private static readonly string[] StoppedPhrasesEn = {
            "Careful, stopped car ahead.", "Watch out, there's a car stopped ahead of you.", "Stationary car ahead, stay alert.",
            "Car stopped on track ahead. Go wide, ease off.",
            "Careful, stranded car ahead.",
            "Heads up, someone's stopped ahead. Move over in time."
        };
        private static readonly string[] StoppedPhrasesEs = {
            "Cuidado, vehículo parado delante.", "Atención, hay un coche parado delante de ti.", "Coche detenido delante, mantente atento.",
            "Coche parado en pista delante. Abre la trazada y afloja.",
            "Cuidado, coche averiado delante.",
            "Atención, hay uno parado delante. Esquiva a tiempo."
        };
        public static string[] StoppedPhrases => RadioLanguage.Pick(StoppedPhrasesDe, StoppedPhrasesEn, StoppedPhrasesEs);
        // Rennen 20.11. (Sebring): „Vor mir hat sich einer gedreht und ist stehen geblieben. Es kam gar nichts.“ Der Wagen fiel
        // in 4 s von 66 auf 13 m/s, 30–80 m vor Rob; die Prüfung „deutlich langsamer als hier üblich“ griff erst, als er schon vorbei war.
        private static readonly string[] SpinPhrasesDe = {
            "Achtung, Dreher vor dir!", "Vorsicht, vorne dreht sich einer!", "Achtung, das Auto vor dir hat sich gedreht!",
            "Dreher voraus, Augen auf!", "Vorsicht, da vorne ist einer abgeflogen!",
            "Dreher direkt vor dir, Vorsicht!",
            "Achtung, da steht einer quer!",
            "Vorsicht, Auto dreht sich, Platz lassen!"
        };
        private static readonly string[] SpinPhrasesEn = {
            "Careful, spin ahead!", "Watch out, car spinning in front!", "Heads up, the car ahead has spun!",
            "Spin ahead, eyes up!", "Careful, someone's gone off ahead!",
            "Spin right in front, careful!",
            "Watch it, car sideways ahead!",
            "Careful, car spinning, give it room!"
        };
        private static readonly string[] SpinPhrasesEs = {
            "¡Cuidado, trompo delante!", "¡Atención, un coche está trompeando delante!", "¡Ojo, el coche de delante ha hecho un trompo!",
            "¡Trompo delante, atento!", "¡Cuidado, alguien se ha salido delante!",
            "¡Trompo justo delante, cuidado!",
            "¡Ojo, coche cruzado delante!",
            "¡Cuidado, coche girando, déjale espacio!"
        };
        public static string[] SpinPhrases => RadioLanguage.Pick(SpinPhrasesDe, SpinPhrasesEn, SpinPhrasesEs);

        /// <summary>
        /// Plötzlicher Einbruch: in den letzten 3 s um mindestens 20 m/s auf höchstens 60 % gefallen und weniger als halb so schnell
        /// wie üblich an dieser Stelle (Robs eigenes Tempo dort oder das gelernte Feldtempo). Normales Anbremsen fällt so nicht auf.
        /// iRacing Navarra 28.11. (Rob: „Wo siehst du das, dass vorne sich einer dreht?“): In Runde 1 gab es noch keinen Vergleich,
        /// geprüft wurde gegen Robs aktuelles Tempo auf der Geraden. Drei Autos, die 150 m vor ihm gemeinsam in die Kurve bremsten
        /// (25 m/s, üblich 30), galten als Dreher. Ohne Vergleichstempo der Stelle gibt es keinen Dreher aus dem Tempo mehr.
        /// </summary>
        internal static bool SuddenSlowdown(IList<KeyValuePair<DateTime, float>> history, float speed, DateTime now, float? normalHere, float playerSpeed)
        {
            if (history == null || speed < 0 || speed > 30) return false;
            float peak = 0;
            foreach (var h in history)
                if (now - h.Key <= TimeSpan.FromSeconds(3) && now - h.Key >= TimeSpan.FromMilliseconds(300) && h.Value > peak) peak = h.Value;
            if (peak - speed < 20 || speed > peak * .6f) return false;
            return normalHere.HasValue && normalHere.Value >= 15 && speed < normalHere.Value * .5f;
        }

        private readonly Dictionary<string, List<KeyValuePair<DateTime, float>>> motion = new Dictionary<string, List<KeyValuePair<DateTime, float>>>();
        private readonly HashSet<string> spinning = new HashSet<string>();

        // AC 20.11.: Sara rief „Gelb im Sektor“, während Ben den Dreher von minmos sah – ohne Namen. Die zuletzt gemessene
        // Gefahr voraus (steht, dreht sich, bricht ein) wird hier für die Gelb-/Unfallansage bereitgehalten.
        private static readonly object hazardGate = new object();
        private static string hazardName;
        private static DateTime hazardUtc = DateTime.MinValue;
        private static int hazardSession = int.MinValue;

        internal static void NoteHazard(string name, int session, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            lock (hazardGate) { hazardName = name; hazardUtc = now; hazardSession = session; }
        }

        /// <summary>Name der zuletzt gemessenen Gefahr voraus, höchstens <paramref name="maxAge"/> alt; sonst null.</summary>
        internal static string RecentHazard(int session, DateTime now, TimeSpan maxAge)
        {
            lock (hazardGate)
                return hazardName != null && hazardSession == session && now >= hazardUtc && now - hazardUtc <= maxAge ? hazardName : null;
        }

        private static readonly object spokenGate = new object();
        private static readonly Dictionary<string, DateTime> spokenHazard = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, DateTime> spokenFlag = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Merkt, dass ein Fahrer gerade als Gefahr voraus (flag=false) bzw. mit Gelb/Unfall (flag=true) genannt wurde.</summary>
        internal static void NoteSpoken(string name, DateTime utc, bool flag)
        {
            if (string.IsNullOrWhiteSpace(name) || utc == DateTime.MinValue) return;
            lock (spokenGate)
            {
                var map = flag ? spokenFlag : spokenHazard;
                map[name] = utc;
                if (map.Count > 128) map.Clear();
            }
        }

        /// <summary>Wurde der Fahrer innerhalb von <paramref name="span"/> schon genannt – als Gelb/Unfall (flag) bzw. als Gefahr voraus?</summary>
        internal static bool SpokenRecently(string name, DateTime now, TimeSpan span, bool flag)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            lock (spokenGate)
                return (flag ? spokenFlag : spokenHazard).TryGetValue(name, out var at) && now >= at && now - at <= span;
        }

        internal static void ClearHazard() { lock (hazardGate) { hazardName = null; hazardUtc = DateTime.MinValue; hazardSession = int.MinValue; } }

        private void RecordMotion(TrackPositionSnapshot s, DateTime now)
        {
            foreach (var c in s.Cars)
            {
                if (c.Key == null || !c.SpeedMps.HasValue) continue;
                if (!motion.TryGetValue(c.Key, out var list)) motion[c.Key] = list = new List<KeyValuePair<DateTime, float>>();
                if (list.Count > 0 && now < list[list.Count - 1].Key) list.Clear();
                list.Add(new KeyValuePair<DateTime, float>(now, (float)c.SpeedMps.Value));
                list.RemoveAll(p => now - p.Key > TimeSpan.FromSeconds(4));
            }
            if (motion.Count > 256) motion.Clear();
        }

        /// <summary>Gelerntes Feldtempo an der Stelle des Wagens (Lagebild, 10-m-Abschnitte), sonst null.</summary>
        private static float? FieldExpected(TrackCarPosition c)
        {
            var seen = c?.NativeName == null ? null : Field.FieldService.Fresh(.5)?.ByName(c.NativeName);
            return seen != null && !float.IsNaN(seen.ExpectedSpeed) && seen.ExpectedSpeed >= 15 ? seen.ExpectedSpeed : (float?)null;
        }

        private float? NormalSpeedAt(TrackCarPosition c, GameStateData gs, DateTime now)
        {
            Reference normal;
            return c.LapDistanceM.HasValue && reference.TryGetValue((int)(c.LapDistanceM.Value / 100), out normal) &&
                normal.Lap < gs.SessionData.CompletedLaps && now >= normal.Utc && now - normal.Utc < TimeSpan.FromMinutes(10) ? normal.Speed : (float?)null;
        }
        private static readonly string[] SlowPhrasesDe = {
            "Achtung, sehr langsames Fahrzeug voraus.", "Vor dir fährt ein Wagen deutlich langsamer. Bleib aufmerksam.",
            "Vorsicht, langsamer Verkehr direkt voraus.", "Pass auf, der Wagen vor dir ist sehr langsam.",
            "Achtung voraus, du läufst auf einen sehr langsamen Wagen auf.",
            "Langsamer Wagen vorne, früh darauf einstellen.",
            "Achtung, da vorne schleicht einer.",
            "Vorsicht, Auto mit sehr wenig Tempo vor dir."
        };
        private static readonly string[] SlowPhrasesEn = {
            "Watch out, very slow car ahead.", "Car ahead is going much slower. Stay alert.",
            "Careful, slow traffic right ahead.",
            "Watch out, the car ahead is very slow.",
            "Heads up ahead, you're closing on a very slow car.",
            "Slow car up front, get ready early.",
            "Heads up, someone's crawling ahead.",
            "Careful, car with very little speed in front."
        };
        private static readonly string[] SlowPhrasesEs = {
            "Atención, vehículo muy lento delante.", "Delante va un coche mucho más lento. Mantente atento.",
            "Cuidado, tráfico lento justo delante.",
            "Ojo, el coche de delante va muy lento.",
            "Atención delante, te acercas a un coche muy lento.",
            "Coche lento delante, prepárate con tiempo.",
            "Atención, hay uno que va muy despacio delante.",
            "Cuidado, coche con muy poca velocidad delante."
        };
        public static string[] SlowPhrases => RadioLanguage.Pick(SlowPhrasesDe, SlowPhrasesEn, SlowPhrasesEs);
        private static readonly string[] RearPhrasesDe = {
            "Schnelleres Fahrzeug von hinten. Bleib berechenbar.", "Von hinten kommt schneller Verkehr. Behalte deine Linie bei.",
            "Ein schnellerer Wagen läuft von hinten auf. Bleib berechenbar.",
            "Schneller Verkehr kommt näher. Bleib auf einer berechenbaren Linie.",
            "Achte auf den Spiegel, ein schnellerer Wagen kommt von hinten.",
            "Von hinten kommt einer mit mehr Tempo. Ruhig auf deiner Linie bleiben."
        };
        private static readonly string[] RearPhrasesEn = {
            "Faster car from behind. Stay predictable.", "Fast traffic coming from behind. Hold your line.",
            "A faster car is closing from behind. Stay predictable.",
            "Fast traffic closing. Keep your line steady.",
            "Check your mirrors, quicker car coming from behind.",
            "Someone with more pace is coming. Stay calm on your line."
        };
        private static readonly string[] RearPhrasesEs = {
            "Coche más rápido por detrás. Sé predecible.", "Llega tráfico rápido por detrás. Mantén tu trazada.",
            "Un coche más rápido se acerca por detrás. Sé predecible.",
            "Tráfico rápido acercándose. Mantén una trazada predecible.",
            "Mira los espejos, viene un coche más rápido por detrás.",
            "Viene alguien con más ritmo. Tranquilo en tu trazada."
        };
        public static string[] RearPhrases => RadioLanguage.Pick(RearPhrasesDe, RearPhrasesEn, RearPhrasesEs);
        private static readonly string[] RearGroupPhrasesDe = {
            "Mehrere schnellere Fahrzeuge kommen von hinten. Bleib berechenbar.",
            "Schnellere Gruppe von hinten. Behalte deine Linie bei.",
            "Da kommt ein ganzer Pulk von hinten. Linie halten, sie suchen sich ihren Weg.",
            "Mehrere schnelle Autos im Spiegel. Berechenbar bleiben, nicht ausweichen.",
            "Schnellere Klasse kommt in der Gruppe. Ruhig weiterfahren, die gehen vorbei.",
            "Ein ganzer Zug schneller Autos von hinten. Berechenbar bleiben.",
            "Mehrere kommen von hinten. Linie halten, kein abruptes Bremsen.",
            "Gruppe im Spiegel. Lass sie in Ruhe vorbei."
        };
        private static readonly string[] RearGroupPhrasesEn = {
            "Several faster cars coming from behind. Stay predictable.",
            "Faster group from behind. Hold your line.",
            "A whole bunch coming from behind. Hold your line, they'll find a way.",
            "Several quick cars in the mirrors. Stay predictable, don't dodge.",
            "Faster class arriving as a group. Keep driving, they'll go by.",
            "A train of faster cars from behind. Stay predictable.",
            "Several coming from behind. Hold your line, no sudden braking.",
            "Group in the mirrors. Let them by calmly."
        };
        private static readonly string[] RearGroupPhrasesEs = {
            "Llegan varios coches más rápidos por detrás. Sé predecible.",
            "Grupo más rápido por detrás. Mantén tu trazada.",
            "Llega un grupo entero por detrás. Mantén la trazada, ellos buscarán hueco.",
            "Varios coches rápidos en los espejos. Sé predecible, no te apartes.",
            "La clase más rápida llega en grupo. Sigue rodando, ya pasarán.",
            "Un tren de coches más rápidos por detrás. Sé predecible.",
            "Vienen varios por detrás. Mantén la trazada, sin frenazos.",
            "Grupo en los espejos. Déjalos pasar con calma."
        };
        public static string[] RearGroupPhrases => RadioLanguage.Pick(RearGroupPhrasesDe, RearGroupPhrasesEn, RearGroupPhrasesEs);
        public static string DistancePhrase(int metres,bool stopped) => RadioLanguage.T(
            "Vorsicht, in etwa "+metres+" Metern "+(stopped?"steht ein Fahrzeug.":"ein sehr langsames Fahrzeug."),
            "Careful, "+(stopped?"stopped car":"very slow car")+" in about "+metres+" metres.",
            "Cuidado, a unos "+metres+" metros hay un coche "+(stopped?"parado.":"muy lento."));
        internal static string SectionPhrase(string section) => RadioLanguage.T(
            "Achtung, Gefahr voraus. Abschnitt " + section + ".",
            "Careful, hazard ahead. Section " + section + ".",
            "Cuidado, peligro delante. Tramo " + section + ".");

        internal static IEnumerable<string> SectionPhrases(TrackDefinition track, double startingDistance)
        {
            if (track?.trackLandmarks == null || track.trackLength < 100 || !RaceFactContext.Finite(track.trackLength) ||
                !TrackAwareness.ValidDistance(startingDistance, track.trackLength).HasValue) return Enumerable.Empty<string>();
            return track.trackLandmarks.Where(landmark => !landmark.isStraight && !string.IsNullOrWhiteSpace(landmark.landmarkNames?.FirstOrDefault()) &&
                    TrackAwareness.ValidDistance(landmark.distanceRoundLapStart, track.trackLength).HasValue)
                .OrderBy(landmark => (landmark.distanceRoundLapStart - startingDistance + track.trackLength) % track.trackLength)
                .Select(landmark => SectionPhrase(CornerCoach.FriendlyName(landmark.landmarkNames[0], 0)))
                .Distinct().Take(8);
        }

        public static string[] DistancePhrases => Enumerable.Range(1,12).SelectMany(i=>new[]{DistancePhrase(i*20,true),DistancePhrase(i*20,false)}).ToArray();
        public static IEnumerable<string> PreparedPhrases { get { return DistancePhrases.Concat(StoppedPhrases).Concat(SpinPhrases).Concat(SlowPhrases).Concat(RearPhrases).Concat(RearGroupPhrases).Concat(StillTherePhrases); } }
        internal static string ForecastMerge(RaceDataContext context, TrackPositionSnapshot map, double exit, double horizon, out int covered)
        {
            covered = 0;
            var state = context.GameState;
            double length = map.LengthM.GetValueOrDefault();
            if (!TrackAwareness.ValidDistance(exit, length).HasValue || !TrackAwareness.InRange(horizon, 0, 100).HasValue) return "unknown";
            int expected = 0;
            bool close = false, marginal = false, unresolvedPitTraffic = false;
            double allowance = 3 + horizon * .18;
            foreach (var car in map.Cars)
            {
                if (car.InPits) { unresolvedPitTraffic = true; continue; }
                expected++;
                if (!car.SpatiallyConsistent || !car.LapDistanceM.HasValue || car.OpponentSampleUtc == DateTime.MinValue ||
                    context.NowUtc < car.OpponentSampleUtc || context.NowUtc-car.OpponentSampleUtc > TimeSpan.FromSeconds(1) ||
                    !state.OpponentData.TryGetValue(car.Key, out var opponent) || opponent == null ||
                    RaceReader.Identity("", opponent) != car.NativeIdentity)
                    continue;
                var laps = opponent.OpponentLapData.Where(l => l.IsValid && !l.InLap && !l.OutLap &&
                    TrackAwareness.InRange(l.LapTime, 15, 3600).HasValue).Reverse().Take(2).ToArray();
                if (laps.Length != 2 || Math.Abs(laps[0].LapTime-laps[1].LapTime) > 5 || car.SpeedMps.GetValueOrDefault() < 10)
                    continue;
                double period = laps.Average(l => l.LapTime);
                var speed = TrackAwareness.InRange(length / period, 10, 120);
                if (!speed.HasValue || horizon > period) continue;
                covered++;
                double distance = (exit-car.LapDistanceM.Value+length)%length;
                double untilMerge = distance / speed.Value;
                double closest = Math.Min(Math.Abs(untilMerge-horizon), Math.Abs(untilMerge+period-horizon));
                close |= closest <= allowance;
                marginal |= closest <= allowance + 4;
            }
            // Incomplete coverage may confirm a traffic risk, but can never certify an empty gap.
            if (close) return "traffic";
            return expected > 0 && covered == expected && !marginal && !unresolvedPitTraffic &&
                state.SessionData.NumCarsOverall > 1 && map.Cars.Count >= state.SessionData.NumCarsOverall - 1 ? "clear" : "unknown";
        }

        private sealed class Reference { public float Speed; public int Lap; public DateTime Utc; }
        private sealed class Facts { public DateTime Utc; public int Epoch, Session; public TrackCarPosition[] Cars; }
        private Facts facts;
        private readonly Dictionary<int,Reference> reference = new Dictionary<int,Reference>();
        private readonly Dictionary<string,DateTime> reported = new Dictionary<string,DateTime>();
        private readonly Dictionary<string,DateTime> nativeRear = new Dictionary<string,DateTime>();
        // Rob 16.11.: Ein Auto, das dauerhaft an derselben Stelle steht, wird einmal gemeldet, dann einmal kurz erinnert, dann nicht mehr.
        // LMU 21.11.: Noah Froehlich stand minutenlang; nach der Erinnerung fuhr Rob in drei Runden ohne Hinweis vorbei.
        // Jetzt: erste Meldung, dann je Runde eine kurze Erinnerung beim Näherkommen.
        private sealed class Parked { public int Cell; public int Reports; public int Lap; }
        /// <summary>0 = schweigen, 1 = volle Meldung, 2 = kurze Erinnerung.</summary>
        internal static int ParkedCall(int reports, int reportedLap, int lap)
        { return reports <= 0 ? 1 : reports == 1 || lap > reportedLap ? 2 : 0; }

        /// <summary>
        /// LMU 21.11., 21:33:25: „Vorne dreht sich einer“ – Vadim Galygin drehte sich tatsächlich, aber 400 m voraus und war
        /// wieder unterwegs, als Rob ankam („Hier ist keiner, der sich gedreht hat“). Ein Dreher wird nur noch gemeldet, wenn
        /// er höchstens 250 m voraus liegt und das Lagebild ihn mindestens 0,3 s lang bestätigt. Weiter weg zählt der Wagen als
        /// langsam; steht er noch, wenn Rob näherkommt, meldet ihn die normale Abfang-Prüfung.
        /// </summary>
        /// <summary>
        /// Rob 28.11. (iRacing Navarra): „Max 200 Meter vor und hinter mir, mehr nicht. Dann aber Echtzeit: Dreher, langsame
        /// Fahrzeuge und Unfälle.“ Ersetzt P1.2 (3 bis 8 s voraus) und die Fernwarnung bis 1000 m.
        /// </summary>
        internal const double HazardReachM = 200;
        internal const double SpinReachM = HazardReachM;
        internal static readonly TimeSpan SpinConfirm = TimeSpan.FromMilliseconds(300);
        internal static bool SpinCallable(double gapM, DateTime firstSeen, DateTime now) =>
            gapM > 0 && gapM <= SpinReachM && firstSeen != DateTime.MinValue && now >= firstSeen && now - firstSeen >= SpinConfirm;
        /// <summary>Ab hier darf eine Gefahrmeldung eine Antwort an Rob abschneiden: Dreher in Reichweite, stehendes Auto nah.</summary>
        internal const double UrgentStoppedM = 150;
        internal static int HazardPriority(bool rear, bool classAhead, bool reminder, bool spin, bool stopped, double gapM) =>
            rear || classAhead ? 7 : reminder ? 6 : spin || stopped && gapM <= UrgentStoppedM ? CrewSpeechPolicy.InterruptAnswerPriority : 7;
        private readonly Dictionary<string,DateTime> spinFirst = new Dictionary<string,DateTime>();
        private readonly Dictionary<string,Parked> parked = new Dictionary<string,Parked>();
        private static readonly string[] StillThereDe = { "Der stehende Wagen ist noch an derselben Stelle.", "Das Auto steht immer noch da, gleiche Stelle.",
            "Der Wagen steht weiter dort. Gleiche Stelle wie eben.",
            "Unverändert: Das Auto steht noch auf der Strecke.",
            "Denk dran, der stehende Wagen ist noch da.",
            "Vorsicht, gleiche Stelle: Das Auto steht weiterhin.",
            "Der Wagen von vorhin steht immer noch dort."
        };
        private static readonly string[] StillThereEn = { "The stopped car is still in the same place.", "That car is still stopped, same spot.",
            "That car is still there. Same place as before.",
            "Unchanged: the car is still on track.",
            "Remember, the stopped car is still there.",
            "Careful, same spot: that car is still stopped.",
            "The car from before is still parked there."
        };
        private static readonly string[] StillThereEs = { "El coche parado sigue en el mismo sitio.", "Ese coche sigue parado, mismo lugar.",
            "Ese coche sigue ahí. En el mismo sitio.",
            "Sin cambios: el coche sigue en pista.",
            "Recuerda, el coche parado sigue ahí.",
            "Cuidado, mismo sitio: ese coche sigue parado.",
            "El coche de antes sigue parado allí."
        };
        public static string[] StillTherePhrases => RadioLanguage.Pick(StillThereDe, StillThereEn, StillThereEs);
        private TrackAwareness tracks;
        private ObservedRaceCall pending;
        private string pendingKey, track;
        private int session=int.MinValue, variant, epoch;
        private DateTime lastTick, lastRadio;
        // AC 21.11. (Monza): Auf dem Startplatz meldete AC schon „Green“, das Lagebild sah 25 stehende Autos, und Sara warnte
        // sechsmal in 20 s vor „stehenden Fahrzeugen“ – die Startaufstellung. Vor dem eigenen Losfahren in Runde 0 und in den
        // ersten Sekunden danach (Feld setzt sich gerade in Bewegung) gibt es deshalb keine Gefahr- und Verkehrsmeldung.
        internal const float LaunchSpeedMps = 8f;
        internal static readonly TimeSpan LaunchGrace = TimeSpan.FromSeconds(8);
        private DateTime launchUtc = DateTime.MinValue;
        private bool gridQuietLogged;

        /// <summary>Runde 0 und Rob ist noch nicht losgefahren (oder erst vor wenigen Sekunden): das Feld steht in der Aufstellung.</summary>
        internal static bool StartGridQuiet(int completedLaps, DateTime launchUtc, DateTime now) =>
            completedLaps <= 0 && (launchUtc == DateTime.MinValue || now < launchUtc || now - launchUtc < LaunchGrace);

        /// <summary>
        /// Rob 28.11.: Ein Startunfall ist nach 8 s zu spät gemeldet. Ab 2 s nach Robs Losfahren darf in der Startphase ein
        /// stehendes Auto bis 200 m voraus genannt werden (Abwürger, Startcrash); Langsamfahrt und Dreher erst nach der Schonzeit.
        /// </summary>
        internal static readonly TimeSpan StallGrace = TimeSpan.FromSeconds(2);
        internal static bool StallCallable(int completedLaps, DateTime launchUtc, DateTime now) =>
            completedLaps <= 0 && launchUtc != DateTime.MinValue && now >= launchUtc && now - launchUtc >= StallGrace;

        public void Reset()
        {
            reference.Clear(); reported.Clear(); nativeRear.Clear(); parked.Clear(); motion.Clear(); spinning.Clear(); spinFirst.Clear(); pending=null; tracks=null;
            launchUtc=DateTime.MinValue; gridQuietLogged=false;
            session=int.MinValue; track=null; lastTick=lastRadio=lastRear=lastRearGroup=DateTime.MinValue; epoch++;
            Volatile.Write(ref facts,null);
        }
        internal const double RearSameCarSeconds = 300, RearAnySeconds = 45;
        private DateTime lastRear = DateTime.MinValue, lastRearGroup = DateTime.MinValue;
        private bool pendingGroup, pendingOtherClass;
        private string pendingHazardName;

        public void Observe(TrackAwareness observer, GameStateData gs, DateTime now)
        {
            if (gs == null || observer == null || observer.Snapshot == null) return;
            var s=observer.Snapshot;
            if (session!=s.SessionId || track!=s.Track || now<lastTick ||
                lastTick!=DateTime.MinValue && now-lastTick>TimeSpan.FromSeconds(2))
            { Reset(); session=s.SessionId; track=s.Track; }
            tracks=observer; lastTick=now;
            if (pending!=null && pending.DeliveryStartedUtc!=DateTime.MinValue)
            {
                reported[pendingKey]=lastRadio=pending.DeliveryStartedUtc;
                if (pending.Topic=="race-traffic-rear") { lastRear=pending.DeliveryStartedUtc; if (pendingGroup) lastRearGroup=lastRear; }
                if (pendingOtherClass && pending.Topic=="race-traffic-rear") MulticlassTraffic.LastRearClassCallUtc=pending.DeliveryStartedUtc;
                if (pending.Topic=="race-hazard-ahead") NoteSpoken(pendingHazardName,pending.DeliveryStartedUtc,false);
                pending=null;
            }
            if (pending!=null && !pending.IsValid(gs,now)) pending=null;
            NativeTrafficBridge.Detection d;
            while (NativeTrafficBridge.TryTake(out d))
                if (d.SessionId==s.SessionId && d.Type==s.SessionType && d.Behind && now>=d.Utc && now-d.Utc<TimeSpan.FromSeconds(3))
                    foreach (string name in d.Names) nativeRear[name]=d.Utc;
            foreach (string name in nativeRear.Where(p=>now-p.Value>TimeSpan.FromSeconds(3)).Select(p=>p.Key).ToArray()) nativeRear.Remove(name);
            if (s.SessionType!=SessionType.Race || gs.SessionData.SessionPhase!=SessionPhase.Green ||
                gs.PitData.InPitlane || !s.PlayerSpeedMps.HasValue || now<s.Utc || now-s.Utc>TimeSpan.FromSeconds(1))
            { Volatile.Write(ref facts,null); return; }
            if (s.PlayerDistanceM.HasValue && s.PlayerSpeedMps>=5 && !gs.PenaltiesData.IsOffRacingSurface)
            {
                int cell=(int)(s.PlayerDistanceM.Value/100);
                Reference old;
                // Retain the last lap, not a same-tick reference which merely duplicates the player speed.
                // AMS2 Spa 23.11.: Gespeichert war das Tempo beim Einfahren in den 100-m-Abschnitt. In der Bremszone vor
                // La Source und der Bus-Stop-Schikane ist das der Höchstwert; die Führenden am Ende ihrer Bremsung lagen darunter
                // bei weniger als der Hälfte und galten jede Runde als „sehr langsam“. Maßstab ist jetzt das eigene Mindesttempo.
                if (!reference.TryGetValue(cell,out old) || old.Lap<gs.SessionData.CompletedLaps)
                    reference[cell]=new Reference {Speed=(float)s.PlayerSpeedMps.Value,Lap=gs.SessionData.CompletedLaps,Utc=now};
                else old.Speed=CellReference(old.Speed,(float)s.PlayerSpeedMps.Value);
                if (reference.Count>2000) reference.Clear();
            }
            RecordMotion(s, now);
            spinning.Clear();
            var candidates=s.Cars.Where(c=>!c.IsSafetyCar && Relevant(c,gs,s,now)).OrderBy(c=>c.RouteGapM>0?0:1)
                .ThenBy(c=>Math.Abs(c.RouteGapM.Value)/Math.Max(1,c.ClosingMps??1)).ToArray();
            candidates=ConfirmWithFieldPicture(candidates,s,now,gs);
            Volatile.Write(ref facts,new Facts {Utc=now,Epoch=epoch,Session=s.SessionId,Cars=candidates});
            if (launchUtc==DateTime.MinValue && gs.SessionData.CompletedLaps<=0 && s.PlayerSpeedMps>=LaunchSpeedMps) launchUtc=now;
            bool gridQuiet=StartGridQuiet(gs.SessionData.CompletedLaps,launchUtc,now);
            if (gridQuiet && !StallCallable(gs.SessionData.CompletedLaps,launchUtc,now))
            {
                if (!gridQuietLogged) { gridQuietLogged=true; LiveDiagnostics.Decision("race-hazard-ahead","suppressed","start_grid_before_launch"); }
                pending=null;
                return;
            }
            if (gridQuiet) candidates=candidates.Where(c=>c.RouteGapM>0 && c.RouteGapM<=HazardReachM && c.SpeedMps<=1).ToArray();
            var hazard=candidates.FirstOrDefault(c=>c.RouteGapM>0 && c.RouteGapM<=HazardReachM && !string.IsNullOrWhiteSpace(c.Name) &&
                (c.SpeedMps<=5 || spinning.Contains(c.Key) || CrewChiefSlow(c,gs) || FieldSlow(c,now)));
            if (hazard!=null)
            {
                NoteHazard(hazard.Name,s.SessionId,now);
                OpponentData hazardCar=null;
                if (hazard.Key!=null) gs.OpponentData.TryGetValue(hazard.Key,out hazardCar);
                RaceChronicle.Current.Add(gs,now,ChronicleKind.Hazard,hazardCar,hazard.Key,
                    hazard.SpeedMps<=1?"steht":spinning.Contains(hazard.Key)?"dreher":"langsam","streckenpositionen",DataOrigin.Measured,
                    subjectName:hazard.Name,dedupe:TimeSpan.FromSeconds(45));
            }
            if (pending!=null || now-lastRadio<TimeSpan.FromSeconds(3)) return;
            foreach (var car in candidates)
            {
                bool rear=car.RouteGapM<0, stopped=!rear && car.SpeedMps<=1, otherClass=MulticlassTraffic.OtherClass(car);
                bool spin=!rear && !stopped && spinning.Contains(car.Key);
                bool classAhead=!rear && !stopped && !spin && otherClass && !CrewChiefSlow(car,gs);
                // Rob 04.12. (0.46): „Lass mich warnen, wenn vorne etwas passiert, 200 Meter, und fertig. In allen Sims.“ Nichts mehr
                // von hinten, und auch klassenfremder Verkehr voraus erst ab 200 m.
                if (rear)
                {
                    FilterNote.Note("race-traffic-rear",FilterNote.AheadOnly,car.Key,now,"gap_m="+((int)car.RouteGapM.Value).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    continue;
                }
                if (car.RouteGapM>HazardReachM)
                {
                    // Funkbilanz 04.12.: sichtbar machen, was die 200-m-Regel weglässt (Gefahr, aber weiter weg).
                    if (stopped || spin || car.SpeedMps<=5 || CrewChiefSlow(car,gs) || FieldSlow(car,now))
                        FilterNote.Note("race-hazard-ahead",FilterNote.BeyondReach,car.Key,now,"gap_m="+((int)car.RouteGapM.Value).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    continue;
                }
                // 0.43 (A4, Mastercode OrdinaryTrafficAllowed): „Spotter aus“ schaltet gewöhnlichen Verkehr ab (von hinten, andere
                // Klasse voraus). Bestätigte Gefahren voraus (steht, dreht, Crew-Chief-Stillstand) kommen weiter.
                if ((rear || classAhead) && !RrcaRules.OrdinaryTrafficAllowed(SpotterOn(), true, true, false))
                {
                    if (!spotterOffLogged) { spotterOffLogged=true; LiveDiagnostics.Decision(rear?"race-traffic-rear":"race-class-ahead","suppressed","spotter_off;opponent="+car.Key); }
                    continue;
                }
                // AMS2 Spa 23.11.: JJ drehte sich vor Rob, eine Minute nach einer (falschen) „langsam“-Meldung über ihn – die
                // 60-s-Sperre je Auto schluckte den Dreher. Dreher und stehendes Auto haben jetzt eine eigene Sperre.
                string key=car.Id+"|"+(rear?"rear":stopped?"stopped":spin?"spin":"hazard"); DateTime previous;
                // Rob 17.11., Bathurst: ~25 Warnungen „schneller Verkehr von hinten“ beim Überrunden. Jetzt: dasselbe Auto
                // höchstens alle 5 Minuten, Verkehr von hinten insgesamt höchstens alle 45 s, und nichts, solange die blaue
                // Flagge weht – die sagt Sara bereits an.
                if (reported.TryGetValue(key,out previous) && now-previous<TimeSpan.FromSeconds(rear ? RearSameCarSeconds : 60)) continue;
                // Klassenfremder Verkehr wird auch bei blauer Flagge genannt (LMU 18.11.): Die Klasse ist die Information, die
                // Sara mit „Blaue Flagge“ nicht gibt; FlagWatch lässt ihre allgemeine Ansage dann weg.
                if (rear && (now-lastRear<TimeSpan.FromSeconds(RearAnySeconds) || gs.SessionData.Flag==FlagEnum.BLUE && !otherClass)) continue;
                var rearCars=candidates.Where(c=>c.RouteGapM<0).ToArray();
                bool group=rear && rearCars.Length>1;
                if (group && now-lastRearGroup<TimeSpan.FromSeconds(120)) continue;
                bool classGroup=group && rearCars.All(MulticlassTraffic.OtherClass);
                if (group && !classGroup) otherClass=false;
                string groupLabel=classGroup && rearCars.Select(c=>c.ClassLabel).Distinct().Count()==1 ? rearCars[0].ClassLabel : null;
                var phrases=rear?(group?RearGroupPhrases:RearPhrases):stopped?StoppedPhrases:spin?SpinPhrases:SlowPhrases;
                bool reminder=false;
                if (stopped && car.LapDistanceM.HasValue)
                {
                    int cell=(int)(car.LapDistanceM.Value/100), lap=gs.SessionData.CompletedLaps; Parked spot;
                    if (parked.TryGetValue(car.Key,out spot) && Math.Abs(spot.Cell-cell)<=1)
                    {
                        int call=ParkedCall(spot.Reports,spot.Lap,lap);
                        if (call==0) continue;              // in dieser Runde schon erinnert
                        reminder=call==2;                   // danach nur kurz
                        spot.Reports++; spot.Lap=lap;
                    }
                    else parked[car.Key]=new Parked{Cell=cell,Reports=1,Lap=lap};
                    if (reminder) phrases=StillTherePhrases;
                }
                else if (!rear && parked.ContainsKey(car.Key)) parked.Remove(car.Key); // fährt wieder
                // Rob 21.11.: Unfälle meldet nur Sara, und nur einmal – hat sie den Fahrer gerade mit Gelb/Unfall genannt, schweigt die Gefahrmeldung.
                if (!rear && !classAhead && SpokenRecently(car.Name,now,TimeSpan.FromSeconds(8),true)) continue;
                int id=car.Id, generation=epoch; string opponentKey=car.Key;
                pending=new ObservedRaceCall {
                    Topic=rear?"race-traffic-rear":classAhead?"race-class-ahead":"race-hazard-ahead",
                    Text=rear && otherClass ? (group ? MulticlassTraffic.RearGroup(groupLabel,variant++) : MulticlassTraffic.Rear(car.ClassLabel,variant++)) :
                        classAhead ? MulticlassTraffic.Ahead(car.ClassLabel,variant++) : RadioVariants.Cycle(null,ref variant,phrases),
                    Member=TeamMember.Ben, Priority=HazardPriority(rear,classAhead,reminder,spin,stopped,car.RouteGapM ?? double.MaxValue),
                    Position=-1, SessionId=s.SessionId, SessionType=s.SessionType,
                    DetectedUtc=now, ExpiresUtc=now.AddSeconds(3),
                    HazardIdentity=rear || classAhead ? null : car.NativeIdentity,
                    // 0.43 (A3): Jeder Wagen voraus hier hat RrcaRules.Classify bestanden; Verkehr von hinten und andere Klasse sind keine Gefahr.
                    Hazard=rear || classAhead ? Hazard.None : spin ? Hazard.CrossingPath : stopped ? Hazard.Stopped : Hazard.Obstruction,
                    Evidence="local_route_motion;opponent="+opponentKey+";source="+(NativeConfirmed(car,now)?"native_multiclass_and_positions":"measured_positions")+
                        ";gap_m="+(int)Math.Round(car.RouteGapM ?? 0)+FieldEvidence(car,now),
                    TimedValidity=(live,utc)=>generation==epoch && ValidNow(live,utc,opponentKey,id,stopped,group)
                };
                // Bei klassenfremdem Verkehr zuerst die Klasse (Rob 18.11.: „lass ihn durch, andere Klasse“), danach der Name
                // (AC 20.11.: „Der Name fehlte, welches Fahrzeug meinte die GT3-Meldung?“).
                if (!group && !reminder && !string.IsNullOrWhiteSpace(car.Name))
                    pending.OpponentNameClip = NameClipText(car.Name);
                // Dreher: sofort der kurze, vorbereitete Satz – keine Abstandsangabe, die erst gerechnet werden muss. Ein sich
                // drehendes Auto passt oft kurz nicht zur Strecke (Lage/Distanz uneinig); die Warnung gilt deshalb 2 s ab Erkennung.
                // S5 (iRacing Navarra 28.11.): Funkte Rob gerade, verfiel der Dreher nach 2 s. Steht oder schleicht der Wagen laut
                // Lagebild noch in 200 m vor Rob, gilt die Warnung bis 5 s und kommt direkt nach seinem Funkspruch.
                if (spin) { DateTime seenAt=now; string spunName=car.NativeName; pending.ExpiresUtc=now.AddSeconds(5); pending.TimedValidity=(live,utc)=>generation==epoch && utc>=seenAt &&
                    (utc-seenAt<=TimeSpan.FromSeconds(2) || utc-seenAt<=TimeSpan.FromSeconds(5) && StillHazardAhead(spunName)) &&
                    live.SessionData.SessionPhase==SessionPhase.Green && !live.PitData.InPitlane; }
                if(!rear && !reminder && !classAhead && !spin) pending.PreparedDetail=(live,at)=>generation==epoch?HazardDetail(live,at,opponentKey,id,stopped):null;
                // A4: Schaltet Rob den Spotter ab, während gewöhnlicher Verkehr schon eingeplant ist, verfällt die Meldung.
                if (rear || classAhead) { var inner=pending.TimedValidity; pending.TimedValidity=(live,utc)=>SpotterOn() && (inner==null || inner(live,utc)); }
                pendingKey=key; pendingGroup=group; pendingOtherClass=otherClass; pendingHazardName=rear || classAhead ? null : car.Name; LiveDiagnostics.Decision(pending.Topic,"detected",pending.Evidence,pending.Text,pending.EventId); break;
            }
            if (reported.Count>512) reported.Clear();
        }
        /// <summary>
        /// Monza 21.11.: In der Startrunde zehn „Dreher“, weil die Wagen vor der Schikane bremsten. Liegt ein frisches Lagebild
        /// direkt aus der Sim vor, entscheidet es: Ein Wagen voraus, der dort fährt, was das Feld an dieser Stelle fährt, ist
        /// keine Gefahr; Dreher, Stillstand und Langsamfahrt kommen aus dem Lagebild.
        /// </summary>
        private TrackCarPosition[] ConfirmWithFieldPicture(TrackCarPosition[] candidates,TrackPositionSnapshot s,DateTime now,GameStateData gs)
        {
            var view=Field.FieldService.Fresh(.5);
            if (view==null || view.Player==null) return candidates;
            var kept=new List<TrackCarPosition>(candidates.Length);
            foreach (var c in candidates)
            {
                bool rear=c.RouteGapM<0;
                var seen=rear || MulticlassTraffic.OtherClass(c) ? null : view.ByName(c.NativeName);
                if (seen==null) { kept.Add(c); continue; }
                switch (seen.Motion)
                {
                    case Field.CarMotion.Spun:
                        if (!spinFirst.ContainsKey(c.Key ?? "")) spinFirst[c.Key ?? ""]=now;
                        if (SpinCallable(c.RouteGapM ?? 0,spinFirst[c.Key ?? ""],now)) spinning.Add(c.Key); else spinning.Remove(c.Key);
                        kept.Add(c); break;
                    case Field.CarMotion.Stopped: case Field.CarMotion.Retired:
                        spinning.Remove(c.Key);
                        // 0.46: Ein stehender Wagen in der Boxengasse oder auf seinem Boxenplatz ist keine Gefahr auf der Strecke.
                        if (seen.InPitZone) { FilterNote.Note("race-hazard-ahead",FilterNote.PitZone,c.Key,now,"gap_m="+((int)Math.Round(c.RouteGapM ?? 0)).ToString(System.Globalization.CultureInfo.InvariantCulture)); break; }
                        kept.Add(c); break;
                    default:
                        spinning.Remove(c.Key); spinFirst.Remove(c.Key ?? "");
                        // 0.43 (A1): „Langsam“ ist, was Crew Chief dafür hält (stoppedInLandmark desselben Wagens). Das gilt auch, wenn
                        // unser eigener Tempovergleich den Wagen für normal oder nur „langsam“ hält; der war die Fehlerquelle (Imola 30.11.).
                        if (CrewChiefSlow(c,gs) && !seen.InPitZone) { kept.Add(c); break; }
                        // 0.46 (Rob 04.12.): Langsam ist auch, wer 1,5 s lang unter der Hälfte des Feldtempos dieser Stelle bleibt
                        // (Wiedergabe Imola 30.11.: keiner der 20 Bremsfehlalarme, Buenos Aires 04.12.: alle Unfälle früher erkannt).
                        if (Field.FieldPicture.SlowHazard(seen,view.Utc)) { kept.Add(c); break; }
                        if (seen.InPitZone && (seen.Motion==Field.CarMotion.Slow || CrewChiefSlow(c,gs)))
                            FilterNote.Note("race-hazard-ahead",FilterNote.PitZone,c.Key,now,"gap_m="+((int)Math.Round(c.RouteGapM ?? 0)).ToString(System.Globalization.CultureInfo.InvariantCulture));
                        if (!rejectedByField.TryGetValue(c.Key ?? "",out var last) || now-last>TimeSpan.FromSeconds(5))
                        {
                            rejectedByField[c.Key ?? ""]=now;
                            LiveDiagnostics.Decision("race-hazard-ahead","rejected","field_picture_"+seen.Motion.ToString().ToLowerInvariant()+";opponent="+c.Key);
                        }
                        break;
                }
            }
            // Was das Lagebild als Gefahr voraus sieht, aber die Bewegungsprüfung oben noch nicht erfasst hat, kommt dazu:
            // Dreher, bestätigter Stillstand (über frische Bilder, auch Kriechen bis 5 m/s) und seit 0.46 anhaltende Langsamfahrt.
            // Stillstand und Langsamfahrt in der Boxenzone nie (0.46).
            foreach (var seen in view.Cars.Where(x=>!x.IsPlayer && !x.InPit && x.GapM>=15 && x.GapM<=HazardReachM &&
                (x.Motion==Field.CarMotion.Spun || x.Motion==Field.CarMotion.Stopped && !x.InPitZone || Field.FieldPicture.SlowHazard(x,view.Utc))))
            {
                var c=s.Cars.FirstOrDefault(x=>x.NativeName==seen.Name && !x.IsSafetyCar && !x.InPits && x.RouteGapM.HasValue && x.RouteGapM>0 && x.SpeedMps.HasValue);
                if (c==null || kept.Contains(c) || MulticlassTraffic.OtherClass(c)) continue;
                if (seen.Motion==Field.CarMotion.Spun)
                {
                    if (!spinFirst.ContainsKey(c.Key ?? "")) spinFirst[c.Key ?? ""]=now;
                    if (SpinCallable(c.RouteGapM ?? 0,spinFirst[c.Key ?? ""],now)) spinning.Add(c.Key);
                }
                kept.Insert(0,c);
            }
            if (rejectedByField.Count>256) rejectedByField.Clear();
            if (spinFirst.Count>256) spinFirst.Clear();
            // 0.43 (A1): Jede Gefahr voraus geht durch RrcaRules.Classify. Verkehr von hinten und klassenfremder Verkehr voraus sind
            // keine Gefahr und bleiben (sie hängen am Spotter, siehe A4).
            var result=new List<TrackCarPosition>(kept.Count);
            foreach (var c in kept)
            {
                if (c.RouteGapM<0 || OrdinaryClassAhead(c,gs)) { result.Add(c); continue; }
                var seen=MulticlassTraffic.OtherClass(c) ? null : view.ByName(c.NativeName);
                var hazard=RrcaRules.Classify(HazardFacts(c,seen,gs,spinning.Contains(c.Key)));
                if (hazard!=Hazard.None) { result.Add(c); continue; }
                if (!rejectedByField.TryGetValue("classify|"+(c.Key ?? ""),out var last) || now-last>TimeSpan.FromSeconds(5))
                {
                    rejectedByField["classify|"+(c.Key ?? "")]=now;
                    LiveDiagnostics.Decision("race-hazard-ahead","rejected","classify_none;opponent="+c.Key+FieldEvidence(c,now));
                }
            }
            return result.ToArray();
        }

        /// <summary>Klassenfremder Wagen voraus ohne eigene Gefahr: gewöhnlicher Verkehr, keine Gefahrmeldung.</summary>
        private bool OrdinaryClassAhead(TrackCarPosition c,GameStateData gs) =>
            c.RouteGapM>0 && MulticlassTraffic.OtherClass(c) && !CrewChiefSlow(c,gs) && !spinning.Contains(c.Key) && !(c.SpeedMps<=1);

        /// <summary>
        /// Fakten für <see cref="RrcaRules.Classify"/> aus dem, was RRCA zu diesem Wagen wirklich gemessen hat.
        /// Stillstand: aus dem Lagebild (über frische Bilder bestätigt); ohne Lagebild für diesen Wagen wie bisher Crew Chiefs Tempo
        /// bis 5 m/s. Crew Chiefs <c>stoppedInLandmark</c> ist ein Hindernis. Der eigene Tempovergleich („langsam“) und eine räumliche
        /// Blockade liefern heute keinen Beleg und bleiben false.
        /// </summary>
        internal static TrafficFacts HazardFacts(TrackCarPosition c,Field.FieldCarView seen,GameStateData gs,bool spinningNow)
        {
            bool fieldStopped=seen!=null && (seen.Motion==Field.CarMotion.Stopped || seen.Motion==Field.CarMotion.Retired && c.SpeedMps<=5);
            // 0.46: In der Boxenzone (Boxengasse, Boxenplatz) zählt nur ein Dreher, nie Stillstand oder Langsamfahrt.
            bool pitZone=seen!=null && seen.InPitZone && !spinningNow;
            return new TrafficFacts {
                WarningsApplicable=true,
                TargetUsable=c!=null && !c.InPits && c.SpatiallyConsistent && (seen==null || !seen.InPit) && !pitZone,
                TargetRelevant=c!=null && c.RouteGapM.HasValue && c.RouteGapM>0 && c.RouteGapM<=HazardReachM,
                NativeStoppedOrCrawling=CrewChiefSlow(c,gs),
                StoppedAcrossFreshFrames=seen!=null ? fieldStopped : c!=null && c.SpeedMps<=5,
                CrossesRelevantPath=spinningNow,
                // 0.46: Langsamfahrt aus dem Lagebild: 1,5 s unter der Hälfte des Feldtempos dieser Session an genau dieser Stelle.
                SustainedLocalAnomaly=seen!=null && Field.FieldPicture.SlowHazard(seen,LatestUtc(seen)),
                // Räumlicher Befund, unabhängig vom Tempo: der Wagen liegt auf Robs Strecke voraus (Lage und Streckenmeter einig),
                // nicht in der Boxenzone.
                PathObstructed=c!=null && c.SpatiallyConsistent && c.RouteGapM>=15 && c.RouteGapM<=HazardReachM && !pitZone
            };
        }

        /// <summary>Zeitpunkt des Lagebilds, aus dem <paramref name="seen"/> stammt.</summary>
        private static DateTime LatestUtc(Field.FieldCarView seen) { var v=Field.FieldService.Fresh(.5); return v!=null ? v.Utc : seen.DataUtc; }

        /// <summary>0.46: Langsamfahrt laut Lagebild (anhaltend, unter halbem Feldtempo, nicht in der Boxenzone).</summary>
        private static bool FieldSlow(TrackCarPosition c,DateTime now)
        {
            if (c?.NativeName==null || MulticlassTraffic.OtherClass(c)) return false;
            var view=Field.FieldService.Fresh(.5);
            var seen=view?.ByName(c.NativeName);
            return seen!=null && Field.FieldPicture.SlowHazard(seen,view.Utc);
        }
        private readonly Dictionary<string,DateTime> rejectedByField=new Dictionary<string,DateTime>();

        /// <summary>Der Wagen dreht, steht oder kriecht laut frischem Lagebild noch bis 200 m vor Rob.</summary>
        private static bool StillHazardAhead(string nativeName)
        {
            var seen = nativeName == null ? null : Field.FieldService.Fresh(.5)?.ByName(nativeName);
            return seen != null && !seen.InPit && (seen.Motion == Field.CarMotion.Spun || seen.Motion == Field.CarMotion.Stopped && !seen.InPitZone) &&
                !float.IsNaN(seen.GapM) && seen.GapM > 15 && seen.GapM <= HazardReachM;
        }

        /// <summary>Was das Lagebild zum Wagen sagt (Bewegung, Tempo/Feldtempo, seit wann), damit der Log die Verzögerung zeigt.</summary>
        private static string FieldEvidence(TrackCarPosition car, DateTime now)
        {
            var seen = car?.NativeName == null ? null : Field.FieldService.Fresh(.5)?.ByName(car.NativeName);
            if (seen == null) return ";field=none";
            return ";field=" + seen.Motion.ToString().ToLowerInvariant() + (seen.OffTrack ? ";off_track" : "") +
                ";v=" + Math.Round(seen.Speed) + ";expected=" + (float.IsNaN(seen.ExpectedSpeed) ? "-" : Math.Round(seen.ExpectedSpeed).ToString()) +
                (seen.MotionSinceUtc == default(DateTime) || now < seen.MotionSinceUtc ? "" : ";since_ms=" + (int)(now - seen.MotionSinceUtc).TotalMilliseconds);
        }

        /// <summary>
        /// Name als eigener Clip hinter einer Gefahrenmeldung. 0.54: Am 21.12. hieß es zwölfmal „Das ist …“. Jeder Fahrer hat jetzt eine feste
        /// von sechs Fassungen – fest, weil der Clip vorbereitet im Speicher liegt und bei einer Gefahr nichts neu erzeugt werden darf.
        /// </summary>
        internal static string NameClipText(string name)
        {
            int pick = 0;
            if (!RadioVariants.Deterministic) foreach (char c in name ?? "") pick = (pick * 31 + c) & 0xFFFF;
            switch (pick % 6)
            {
                case 1: return RadioLanguage.T("Es ist ", "It's ", "Se trata de ") + name + ".";
                case 2: return RadioLanguage.T(name + " ist das.", name + ", that is.", name + " es.");
                case 3: return RadioLanguage.T("Fahrer ist ", "Driver is ", "El piloto es ") + name + ".";
                case 4: return RadioLanguage.T("Das Auto von " + name + ".", name + "'s car.", "El coche de " + name + ".");
                case 5: return RadioLanguage.T("Der Wagen von " + name + ".", "The car of " + name + ".", "Es el coche de " + name + ".");
                default: return RadioLanguage.T("Das ist ", "That's ", "Es ") + name + ".";
            }
        }

        private PreparedRadioDetail HazardDetail(GameStateData gs,DateTime now,string key,int id,bool stopped)
        {
            if(!ValidNow(gs,now,key,id,stopped,false))return null;
            var sample=Volatile.Read(ref facts);
            if(sample==null || now<sample.Utc || now-sample.Utc>TimeSpan.FromMilliseconds(500))return null;
            var car=sample.Cars.FirstOrDefault(c=>c.Id==id && c.Key==key);
            if (car == null || !car.RouteGapM.HasValue) return null;
            string section = TrackAwareness.ConfirmedSection(gs.SessionData.TrackDefinition, car.LapDistanceM);
            if (section != null)
                return new PreparedRadioDetail { Text = SectionPhrase(section), StillCurrent = (live, at) =>
                    ValidNow(live, at, key, id, stopped, false) &&
                    live.OpponentData.TryGetValue(key, out var opponent) &&
                    TrackAwareness.ConfirmedSection(live.SessionData.TrackDefinition, opponent.DistanceRoundTrack) == section };
            if (car.RouteGapM < 40 || car.RouteGapM > 240) return null;
            double measured=car.RouteGapM.Value;
            int rounded=(int)Math.Round(measured/20,MidpointRounding.AwayFromZero)*20;
            return new PreparedRadioDetail {Text=DistancePhrase(rounded,stopped),StillCurrent=(live,at)=>{
                if(!ValidNow(live,at,key,id,stopped,false))return false;
                var fresh=Volatile.Read(ref facts);
                if(fresh==null || at<fresh.Utc || at-fresh.Utc>TimeSpan.FromMilliseconds(500))return false;
                var same=fresh.Cars.FirstOrDefault(c=>c.Id==id && c.Key==key);
                return same!=null && same.RouteGapM.HasValue && Math.Abs(same.RouteGapM.Value-measured)<=15;
            }};
        }
        private bool NativeConfirmed(TrackCarPosition car,DateTime now)
        {
            DateTime utc;
            return (nativeRear.TryGetValue(car.Key,out utc) || car.NativeName!=null && nativeRear.TryGetValue(car.NativeName,out utc)) &&
                now>=utc && now-utc<TimeSpan.FromSeconds(3);
        }
        public Func<string,bool> CoveredAhead;
        /// <summary>0.43 (A4): Spotter an? Null = an. Gilt nur für gewöhnlichen Verkehr, nie für bestätigte Gefahren.</summary>
        public Func<bool> OrdinaryTrafficOn;
        private bool spotterOffLogged;
        private bool SpotterOn() => OrdinaryTrafficOn == null || OrdinaryTrafficOn();
        private bool Relevant(TrackCarPosition c,GameStateData gs,TrackPositionSnapshot s,DateTime now)
        {
            if (c.InPits || !c.SpatiallyConsistent || !c.RouteGapM.HasValue || !c.SpeedMps.HasValue ||
                !s.PlayerSpeedMps.HasValue || s.PlayerSpeedMps<5 || Math.Abs(c.RouteGapM.Value)<15) return false;
            bool rear=c.RouteGapM<0;
            if (!rear && (c.RouteGapM > 600 || CoveredAhead != null && CoveredAhead(c.Key))) return false;
            if (rear && NativeConfirmed(c,now) && c.SpeedMps>=s.PlayerSpeedMps+3 && Math.Abs(c.RouteGapM.Value)<=500) return true;
            // Dreher voraus (Rennen 20.11.): plötzlicher Einbruch zählt auch ohne Abfang-Zeitfenster, bis 400 m voraus.
            if (!rear && c.RouteGapM <= SpinReachM && c.SpeedMps < s.PlayerSpeedMps && motion.TryGetValue(c.Key ?? "", out var seen) &&
                SuddenSlowdown(seen, (float)c.SpeedMps.Value, now, NormalSpeedAt(c, gs, now) ?? FieldExpected(c), (float)s.PlayerSpeedMps.Value))
            { spinning.Add(c.Key); return true; }
            if (!c.ClosingMps.HasValue || !TrackSituationWatch.MotionPlausible(c,s.PlayerSpeedMps.Value,!rear)) return false;
            double closing=c.ClosingMps.Value;
            if (closing<(rear?3:8)) return false;
            double intercept=Math.Abs(c.RouteGapM.Value)/closing;
            if (intercept<.5 || intercept>(rear?10:7)) return false;
            if (rear) return c.ClassComparisonKnown && (!c.SameClass || c.LapOffset>0) && c.SpeedMps>s.PlayerSpeedMps*1.08;
            if (c.SpeedMps<=5) return true;
            if (CrewChiefSlow(c,gs)) return true;
            // Langsamere Klasse voraus, noch nicht überrundet (Überrundete meldet BackmarkerWatch).
            return MulticlassTraffic.OtherClass(c) && (c.LapOffset ?? 0) >= 0 && closing >= 4 && intercept <= 6 && c.SpeedMps < s.PlayerSpeedMps;
        }

        /// <summary>Vergleichstempo eines Abschnitts: das niedrigste eigene Tempo darin während derselben Runde.</summary>
        internal static float CellReference(float stored, float speed) => speed >= 0 && speed < stored ? speed : stored;

        /// <summary>
        /// Rob 23.11.: „Gut funktionierende Erkennungen von Crew Chief behalten, die KI kommentiert nur.“ Ein langsames Auto voraus
        /// ist, was Crew Chief selbst dafür hält: Es vergleicht in jeder Kurve das Tempo des Wagens mit dem Durchschnitt seiner
        /// Klasse an genau diesem Punkt und meldet ihn erst, wenn er dort deutlich zu langsam bleibt (OpponentData.stoppedInLandmark).
        /// Die frühere eigene Prüfung gegen Robs Tempo im 100-m-Abschnitt hielt normales Anbremsen für „sehr langsam“ (AMS2 Spa).
        /// </summary>
        internal static bool CrewChiefSlow(TrackCarPosition c, GameStateData gs) =>
            c?.Key != null && gs?.OpponentData != null && gs.OpponentData.TryGetValue(c.Key, out var op) && op != null &&
            !op.InPits && !string.IsNullOrEmpty(op.stoppedInLandmark);

        private bool ValidNow(GameStateData gs,DateTime now,string key,int id,bool stopped,bool group)
        {
            var s=tracks==null?null:tracks.Snapshot;
            var current=Volatile.Read(ref facts);
            if (gs==null || s==null || s.SessionId!=gs.SessionData.SessionId || s.SessionType!=SessionType.Race ||
                gs.SessionData.SessionType!=SessionType.Race || gs.SessionData.SessionPhase!=SessionPhase.Green ||
                gs.PitData.InPitlane || now<s.Utc || now-s.Utc>TimeSpan.FromSeconds(1) || current==null ||
                current.Epoch!=epoch || current.Session!=s.SessionId || now<current.Utc || now-current.Utc>TimeSpan.FromSeconds(1)) return false;
            var car=current.Cars.FirstOrDefault(c=>c.Id==id && c.Key==key);
            OpponentData live;
            return car!=null && gs.OpponentData.TryGetValue(key,out live) && live.IsActive && !live.InPits && RaceReader.Identity("",live)==car.NativeIdentity &&
                (!stopped || live.Speed<=1 && car.SpeedMps<=1) && (!group || current.Cars.Count(c=>c.RouteGapM<0)>1);
        }
        public ObservedRaceCall Take(GameStateData gs,DateTime now,bool busy,bool memberEnabled)
        {
            if (pending==null || busy || !memberEnabled || !pending.IsValid(gs,now)) return null;
            return pending.TryReserve(now)?pending:null;
        }
    }
}
