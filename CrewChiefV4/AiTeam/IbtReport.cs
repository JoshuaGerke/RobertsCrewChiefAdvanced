using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Automatische Auswertung der iRacing-Telemetrie (.ibt, 60 Hz) nach jeder Session (0.50, Suzuka 06.12.: Die Rennanalyse mit
    /// Topspeed in freier Fahrt, Kontakten mit Ort und Abschnittszeiten entstand von Hand aus der .ibt-Datei). Sobald iRacing eine
    /// Datei geschlossen hat, schreibt RRCA einen Bericht nach Dokumente\RRCA\Telemetrie-Auswertung: je Runde Zeit, Sektoren,
    /// Höchsttempo mit Windschatten-Flag, Vorfälle mit Ort und Abstand zum Vordermann davor, Boxenbegrenzer auf der Strecke,
    /// dazu die Idealrunde aus den besten Sektoren. Nur Messwerte, nichts geschätzt.
    /// </summary>
    internal static class IbtReport
    {
        internal const int HeaderSize = 112, DiskHeaderSize = 32, VarHeaderSize = 144;
        internal const float DraftMetres = 30f;
        /// <summary>Nur Dateien der letzten Tage, höchstens so viele je Durchlauf (alte Bestände nicht auf einmal).</summary>
        internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
        private static long nextScanTicks;

        /// <summary>
        /// 0.52 (A7): Die Renn-IBT von Le Mans (09.12.) bekam keinen Bericht: iRacing schließt sie erst beim Verlassen der Session,
        /// danach lief kein Tick mehr. Jetzt auch beim Programmstart und alle zwei Minuten aus der Oberfläche, ohne laufendes Spiel.
        /// </summary>
        internal static void ScanIfDue(DateTime nowUtc)
        {
            long next = Interlocked.Read(ref nextScanTicks);
            if (nowUtc.Ticks < next) return;
            Interlocked.Exchange(ref nextScanTicks, nowUtc.AddMinutes(2).Ticks);
            ScanInBackground();
        }
        internal const int MaxPerScan = 3;
        private static int scanning;

        internal static string TelemetryFolder =>
            Environment.GetEnvironmentVariable("RCCA_IBT_FOLDER") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "iRacing", "telemetry");

        internal static string ReportFolder
        {
            get
            {
                string memory = DriverMemory.Folder;
                string root = string.IsNullOrEmpty(memory) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RRCA") : Path.GetDirectoryName(memory);
                return Path.Combine(root, "Telemetrie-Auswertung");
            }
        }

        /// <summary>Im Hintergrund nach neuen, geschlossenen .ibt-Dateien suchen und Berichte schreiben. Nie parallel.</summary>
        internal static void ScanInBackground()
        {
            if (Interlocked.CompareExchange(ref scanning, 1, 0) != 0) return;
            Task.Run(() =>
            {
                try { Scan(TelemetryFolder, ReportFolder, DateTime.UtcNow); }
                catch (Exception e) { LiveDiagnostics.Decision("ibt-report", "failed", e.GetType().Name); }
                finally { Interlocked.Exchange(ref scanning, 0); }
            });
        }

        internal static List<string> Scan(string telemetry, string reports, DateTime nowUtc)
        {
            var written = new List<string>();
            if (string.IsNullOrEmpty(telemetry) || !Directory.Exists(telemetry)) return written;
            var files = new DirectoryInfo(telemetry).GetFiles("*.ibt")
                .Where(f => nowUtc - f.LastWriteTimeUtc <= MaxAge && f.Length > HeaderSize + DiskHeaderSize)
                .OrderBy(f => f.LastWriteTimeUtc).ToList();
            foreach (var f in files)
            {
                if (written.Count >= MaxPerScan) break;
                string target = Path.Combine(reports, Path.GetFileNameWithoutExtension(f.Name) + ".md");
                if (File.Exists(target)) continue;
                string report;
                try
                {
                    // iRacing hält die laufende Datei zum Schreiben offen: dann schlägt das Öffnen ohne Schreibfreigabe fehl.
                    using (var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
                        report = Compose(Analyse(s), f.Name);
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                catch (Exception e) { report = null; LiveDiagnostics.Decision("ibt-report", "failed", f.Name + ";" + e.GetType().Name); }
                Directory.CreateDirectory(reports);
                // Auch ein leerer Bericht wird geschrieben, damit die Datei nicht bei jedem Durchlauf neu gelesen wird.
                File.WriteAllText(target, report ?? "# " + f.Name + "\n\nKeine auswertbaren Runden in dieser Datei.\n", new UTF8Encoding(false));
                written.Add(target);
                LiveDiagnostics.Decision("ibt-report", "written", target);
            }
            return written;
        }

        internal sealed class Incident { public int Lap, Points; public float AtM, GapAheadM = float.NaN; public double SessionTime; }

        internal sealed class LapData
        {
            public int Number;
            public double Start, End = double.NaN;
            public float TopKmh, TopAtM, TopGapAheadM = float.NaN;
            public bool TopDraft, Pit, Complete;
            public float LimiterS; public float LimiterAtM = float.NaN;
            public double[] SectorTimes;
            public float LapTime => double.IsNaN(End) ? float.NaN : (float)(End - Start);
        }

        internal sealed class SessionData
        {
            public int Number;
            public string Type = "Session";
            public readonly List<LapData> Laps = new List<LapData>();
            public readonly List<Incident> Incidents = new List<Incident>();
            public int StartIncidents = -1, EndIncidents = -1;
        }

        internal sealed class Analysis
        {
            public string Track, Car;
            public float TrackLengthM;
            /// <summary>0.52 (A7): Hat die IBT Positionen der anderen Autos? iRacing schreibt CarIdx-Felder nur in manche Dateien;
            /// ohne sie sind Windschatten und Abstand „unbekannt“, nicht „nein“.</summary>
            public bool HasField;
            public double[] SectorStarts = new double[0];
            public readonly List<SessionData> Sessions = new List<SessionData>();
        }

        private static int I(byte[] b, int o) => BitConverter.ToInt32(b, o);

        internal static Analysis Analyse(byte[] data) => data == null ? null : Analyse(new MemoryStream(data, false));

        private static bool ReadFully(Stream s, byte[] buffer, int count)
        {
            int read = 0;
            while (read < count) { int n = s.Read(buffer, read, count - read); if (n <= 0) return false; read += n; }
            return true;
        }

        private static bool ReadRest(Stream s, byte[] buffer, int from)
        {
            int read = from;
            while (read < buffer.Length) { int n = s.Read(buffer, read, buffer.Length - read); if (n <= 0) return false; read += n; }
            return true;
        }

        /// <summary>Liest die Datei der Reihe nach (auch eine Stunde Rennen passt so ohne alles in den Speicher zu laden).</summary>
        internal static Analysis Analyse(Stream stream)
        {
            var head = new byte[HeaderSize + DiskHeaderSize];
            if (stream == null || !ReadFully(stream, head, head.Length)) return null;
            int infoLen = I(head, 16), infoOffset = I(head, 20), numVars = I(head, 24), varHeaderOffset = I(head, 28), bufLen = I(head, 36);
            int bufOffset = I(head, 52);
            int records = I(head, HeaderSize + 28);
            if (numVars <= 0 || numVars > 4096 || varHeaderOffset < head.Length || bufLen <= 0 || bufLen > 1 << 20 ||
                bufOffset < head.Length || bufOffset > 64 << 20 || varHeaderOffset + (long)numVars * VarHeaderSize > bufOffset) return null;
            var front = new byte[bufOffset];
            Buffer.BlockCopy(head, 0, front, 0, head.Length);
            if (!ReadRest(stream, front, head.Length)) return null;
            var data = front;
            var block = new byte[numVars * VarHeaderSize];
            Buffer.BlockCopy(data, varHeaderOffset, block, 0, block.Length);
            var map = IRacingDynamicsSource.ParseVarHeaders(block, numVars);
            string yaml = infoOffset > 0 && infoLen > 0 && infoOffset + (long)infoLen <= data.Length ? Encoding.UTF8.GetString(data, infoOffset, infoLen) : "";
            var a = new Analysis
            {
                Track = YamlValue(yaml, "TrackDisplayName"),
                Car = DriverCar(yaml),
                TrackLengthM = ParseTrackLength(YamlValue(yaml, "TrackLength")),
                SectorStarts = Regex.Matches(yaml, @"SectorStartPct:\s*([0-9.]+)").Cast<Match>()
                    .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Where(p => p > 0 && p < 1).OrderBy(p => p).ToArray()
            };
            a.HasField = map.ContainsKey("CarIdxLapDistPct");
            var types = SessionTypes(yaml);
            if (records <= 0) records = int.MaxValue;
            var sample = new byte[bufLen];
            gaps.Clear(); recentMinGap = float.NaN;
            Sample prev = null;
            SessionData session = null; LapData lap = null;
            for (int r = 0; r < records; r++)
            {
                if (!ReadFully(stream, sample, bufLen)) break;
                var s = Read(map, sample);
                if (s == null) continue;
                if (session == null || s.SessionNum != session.Number)
                {
                    session = new SessionData { Number = s.SessionNum };
                    session.Type = types.TryGetValue(s.SessionNum, out var t) ? t : "Session " + s.SessionNum;
                    a.Sessions.Add(session); lap = null; prev = null;
                }
                if (!s.OnTrack) { prev = null; continue; }
                if (session.StartIncidents < 0 && s.Incidents >= 0) session.StartIncidents = s.Incidents;
                if (s.Incidents >= 0) session.EndIncidents = Math.Max(session.EndIncidents, s.Incidents);
                if (prev != null && s.LapPct < .1 && prev.LapPct > .9)
                {
                    // Linie überquert: Zeitpunkt zwischen den beiden Proben interpolieren.
                    double span = 1 - prev.LapPct + s.LapPct;
                    double at = span > 0 ? prev.Time + (s.Time - prev.Time) * (1 - prev.LapPct) / span : s.Time;
                    if (lap != null) { lap.End = at; lap.Complete = true; FinishSectors(lap, at, a.SectorStarts.Length); }
                    lap = new LapData { Number = s.Lap, Start = at, SectorTimes = Enumerable.Repeat(double.NaN, a.SectorStarts.Length + 1).ToArray() };
                    session.Laps.Add(lap);
                }
                if (lap == null && prev == null && s.LapPct < .05)
                {
                    lap = new LapData { Number = s.Lap, Start = s.Time, SectorTimes = Enumerable.Repeat(double.NaN, a.SectorStarts.Length + 1).ToArray() };
                    session.Laps.Add(lap);
                }
                if (lap != null)
                {
                    if (s.OnPitRoad) lap.Pit = true;
                    if (prev != null) Sectors(lap, prev, s, a.SectorStarts);
                    float kmh = s.Speed * 3.6f;
                    if (kmh > lap.TopKmh && kmh < 500)
                    {
                        lap.TopKmh = kmh; lap.TopAtM = s.LapDistM;
                        lap.TopGapAheadM = GapAhead(s, a.TrackLengthM);
                        lap.TopDraft = !float.IsNaN(lap.TopGapAheadM) && lap.TopGapAheadM <= DraftMetres;
                    }
                    if (s.LimiterOn && !s.OnPitRoad && kmh > 40 && prev != null)
                    {
                        if (float.IsNaN(lap.LimiterAtM)) lap.LimiterAtM = s.LapDistM;
                        lap.LimiterS += (float)(s.Time - prev.Time);
                    }
                }
                if (prev != null && s.Incidents > prev.Incidents && prev.Incidents >= 0)
                {
                    session.Incidents.Add(new Incident { Lap = lap?.Number ?? s.Lap, Points = s.Incidents - prev.Incidents, AtM = s.LapDistM, SessionTime = s.Time,
                        GapAheadM = recentMinGap });
                }
                // Kleinster Abstand zum Vordermann in den letzten 3 s (für die Kontakt-Auswertung).
                float g = GapAhead(s, a.TrackLengthM);
                gaps.Enqueue(Tuple.Create(s.Time, g));
                while (gaps.Count > 0 && s.Time - gaps.Peek().Item1 > 3) gaps.Dequeue();
                recentMinGap = gaps.Where(x => !float.IsNaN(x.Item2)).Select(x => x.Item2).DefaultIfEmpty(float.NaN).Min();
                prev = s;
            }
            gaps.Clear(); recentMinGap = float.NaN;
            foreach (var se in a.Sessions) se.Laps.RemoveAll(l => !l.Complete && l.TopKmh < 1);
            return a;
        }

        [ThreadStatic] private static Queue<Tuple<double, float>> gapsStore;
        private static Queue<Tuple<double, float>> gaps => gapsStore ?? (gapsStore = new Queue<Tuple<double, float>>());
        [ThreadStatic] private static float recentMinGap;

        private sealed class Sample
        {
            public int SessionNum, Lap, Incidents = -1, PlayerIdx = -1;
            public double Time;
            public float LapPct, LapDistM, Speed;
            public bool OnPitRoad, OnTrack, LimiterOn;
            public float[] CarPct; public int[] CarSurface;
        }

        private static Sample Read(Dictionary<string, IRacingDynamicsSource.Slot> map, byte[] b)
        {
            double V(string n) => IRacingDynamicsSource.Value(map, b, n);
            double time = V("SessionTime"), pct = V("LapDistPct");
            if (double.IsNaN(time) || double.IsNaN(pct)) return null;
            var s = new Sample
            {
                SessionNum = (int)Or(V("SessionNum"), 0), Lap = (int)Or(V("Lap"), 0), Time = time, LapPct = (float)pct,
                LapDistM = (float)Or(V("LapDist"), float.NaN), Speed = (float)Or(V("Speed"), 0),
                OnPitRoad = Or(V("OnPitRoad"), 0) > 0, OnTrack = Or(V("IsOnTrack"), 1) > 0,
                LimiterOn = ((int)Or(V("EngineWarnings"), 0) & 0x10) != 0,
                Incidents = (int)Or(V("PlayerCarMyIncidentCount"), Or(V("PlayerIncidents"), -1)),
                PlayerIdx = (int)Or(V("PlayerCarIdx"), -1)
            };
            s.CarPct = Array(map, b, "CarIdxLapDistPct", f: true).Select(x => (float)x).ToArray();
            s.CarSurface = Array(map, b, "CarIdxTrackSurface", f: false).Select(x => (int)x).ToArray();
            return s;
        }

        private static double Or(double v, double fallback) => double.IsNaN(v) ? fallback : v;

        private static double[] Array(Dictionary<string, IRacingDynamicsSource.Slot> map, byte[] b, string name, bool f)
        {
            if (!map.TryGetValue(name, out var slot) || slot.Count <= 0) return new double[0];
            int n = Math.Min(slot.Count, 128);
            var r = new double[n];
            for (int i = 0; i < n; i++)
            {
                int o = slot.Offset + i * 4;
                if (o + 4 > b.Length) { r[i] = double.NaN; continue; }
                r[i] = f ? BitConverter.ToSingle(b, o) : BitConverter.ToInt32(b, o);
            }
            return r;
        }

        private static float GapAhead(Sample s, float trackLength)
        {
            if (s.CarPct == null || s.PlayerIdx < 0 || s.PlayerIdx >= s.CarPct.Length || !(trackLength > 100)) return float.NaN;
            float mine = s.CarPct[s.PlayerIdx], best = float.NaN;
            for (int i = 0; i < s.CarPct.Length; i++)
            {
                if (i == s.PlayerIdx || s.CarPct[i] < 0 || i < s.CarSurface.Length && s.CarSurface[i] < 2) continue; // -1 nicht in der Welt, 0 neben der Strecke, 1 Boxenplatz
                float d = s.CarPct[i] - mine;
                if (d < 0) d += 1;
                float m = d * trackLength;
                if (m <= 0 || m > 300) continue;
                if (float.IsNaN(best) || m < best) best = m;
            }
            return best;
        }

        private static void Sectors(LapData lap, Sample prev, Sample s, double[] starts)
        {
            for (int i = 0; i < starts.Length; i++)
            {
                double p = starts[i];
                if (prev.LapPct < p && s.LapPct >= p && s.LapPct - prev.LapPct < .5)
                {
                    double at = prev.Time + (s.Time - prev.Time) * (p - prev.LapPct) / Math.Max(1e-6, s.LapPct - prev.LapPct);
                    lap.SectorTimes[i] = at; // vorerst Zeitpunkt; FinishSectors rechnet in Abschnittszeiten um
                }
            }
        }

        private static void FinishSectors(LapData lap, double end, int boundaries)
        {
            var stamps = new double[boundaries + 2];
            stamps[0] = lap.Start;
            for (int i = 0; i < boundaries; i++) stamps[i + 1] = lap.SectorTimes[i];
            stamps[boundaries + 1] = end;
            var result = new double[boundaries + 1];
            for (int i = 0; i <= boundaries; i++)
                result[i] = double.IsNaN(stamps[i]) || double.IsNaN(stamps[i + 1]) || stamps[i + 1] <= stamps[i] ? double.NaN : stamps[i + 1] - stamps[i];
            lap.SectorTimes = result;
        }

        internal static string YamlValue(string yaml, string key)
        {
            var m = Regex.Match(yaml ?? "", @"(?m)^\s*" + Regex.Escape(key) + @":\s*(.+?)\s*$");
            return m.Success ? m.Groups[1].Value.Trim().Trim('"') : null;
        }

        internal static float ParseTrackLength(string value)
        {
            if (string.IsNullOrEmpty(value)) return float.NaN;
            var m = Regex.Match(value, @"([0-9.]+)\s*(km|mi)?");
            if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return float.NaN;
            return (float)(m.Groups[2].Value == "mi" ? v * 1609.344 : v * 1000);
        }

        private static string DriverCar(string yaml)
        {
            var idx = YamlValue(yaml, "DriverCarIdx");
            if (idx != null)
            {
                var m = Regex.Match(yaml, @"CarIdx:\s*" + Regex.Escape(idx) + @"\s*\n(?:.*\n){0,12}?\s*CarScreenName:\s*(.+)");
                if (m.Success) return m.Groups[1].Value.Trim();
            }
            return YamlValue(yaml, "CarScreenName");
        }

        internal static Dictionary<int, string> SessionTypes(string yaml)
        {
            var r = new Dictionary<int, string>();
            foreach (Match m in Regex.Matches(yaml ?? "", @"SessionNum:\s*(\d+)\s*\n(?:.*\n){0,8}?\s*SessionType:\s*(.+)"))
                r[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = m.Groups[2].Value.Trim();
            return r;
        }

        private static string T(float s)
        {
            if (float.IsNaN(s) || s <= 0) return "–";
            int min = (int)(s / 60);
            return min.ToString(CultureInfo.InvariantCulture) + ":" + (s - min * 60).ToString("00.000", CultureInfo.GetCultureInfo("de-DE"));
        }

        private static string N(double v, string f) => double.IsNaN(v) ? "–" : v.ToString(f, CultureInfo.GetCultureInfo("de-DE"));

        internal static string Compose(Analysis a, string fileName)
        {
            if (a == null || a.Sessions.All(s => s.Laps.Count(l => l.Complete) == 0)) return null;
            var sb = new StringBuilder();
            sb.AppendLine("# Telemetrie-Auswertung: " + (a.Track ?? "Strecke") + (a.Car != null ? " · " + a.Car : ""));
            sb.AppendLine();
            sb.AppendLine("Quelle: `" + fileName + "` (iRacing, 60 Hz). Automatisch von RRCA erstellt, nur Messwerte.");
            if (!float.IsNaN(a.TrackLengthM)) sb.AppendLine("Streckenlänge: " + N(a.TrackLengthM, "0") + " m." + (a.HasField ? " Windschatten = Auto höchstens " + N(DraftMetres, "0") + " m vor dir im Moment des Höchsttempos." : ""));
            // iRacing Le Mans 09.12.: Die IBT enthielt keine CarIdx-Felder, der Bericht sagte trotzdem „Windschatten: nein“ und
            // „Höchsttempo in freier Fahrt“. Ohne Positionen der anderen ist das unbekannt.
            if (!a.HasField) sb.AppendLine("Diese Datei enthält keine Positionen der anderen Autos: Windschatten und Abstand zum Vordermann sind unbekannt.");
            foreach (var se in a.Sessions)
            {
                var laps = se.Laps.Where(l => l.Complete).ToList();
                if (laps.Count == 0) continue;
                sb.AppendLine();
                sb.AppendLine("## " + se.Type);
                sb.AppendLine();
                var clean = laps.Where(l => !l.Pit).ToList();
                var best = clean.OrderBy(l => l.LapTime).FirstOrDefault();
                if (best != null) sb.AppendLine("- Beste Runde: " + T(best.LapTime) + " (Runde " + best.Number + ")");
                int sectors = a.SectorStarts.Length + 1;
                if (sectors > 1 && clean.Count > 0)
                {
                    var bestSectors = Enumerable.Range(0, sectors).Select(i => clean.Select(l => l.SectorTimes.Length > i ? l.SectorTimes[i] : double.NaN)
                        .Where(x => !double.IsNaN(x)).DefaultIfEmpty(double.NaN).Min()).ToArray();
                    if (bestSectors.All(x => !double.IsNaN(x)))
                    {
                        float ideal = (float)bestSectors.Sum();
                        sb.AppendLine("- Idealrunde aus deinen besten Sektoren: " + T(ideal) + (best != null ? " (" + N(best.LapTime - ideal, "0.000") + " s Luft)" : ""));
                    }
                }
                var free = clean.Where(l => !l.TopDraft && l.TopKmh > 0).ToList();
                var draft = clean.Where(l => l.TopDraft).ToList();
                if (!a.HasField) { free = clean.Where(l => l.TopKmh > 0).ToList(); draft.Clear(); }
                if (free.Count > 0) sb.AppendLine((a.HasField ? "- Höchsttempo in freier Fahrt: " : "- Höchsttempo (Windschatten unbekannt): ") + N(free.Min(l => l.TopKmh), "0.0") + "–" + N(free.Max(l => l.TopKmh), "0.0") + " km/h");
                if (draft.Count > 0) sb.AppendLine("- Höchsttempo mit Windschatten: bis " + N(draft.Max(l => l.TopKmh), "0.0") + " km/h");
                if (se.StartIncidents >= 0 && se.EndIncidents >= se.StartIncidents) sb.AppendLine("- Vorfallpunkte in dieser Session: " + (se.EndIncidents - se.StartIncidents) + " (Stand am Ende " + se.EndIncidents + ")");
                float limiter = laps.Sum(l => l.LimiterS);
                if (limiter > 0.1f) sb.AppendLine("- Boxenbegrenzer auf der Strecke: " + N(limiter, "0.0") + " s – Tastenbelegung prüfen");
                sb.AppendLine();
                sb.Append("| Runde | Zeit | ");
                for (int i = 0; i < sectors && sectors > 1; i++) sb.Append("S" + (i + 1) + " | ");
                sb.AppendLine("Höchsttempo | bei m | Windschatten | Box | Begrenzer |");
                sb.Append("|---|---|");
                for (int i = 0; i < sectors && sectors > 1; i++) sb.Append("---|");
                sb.AppendLine("---|---|---|---|---|");
                foreach (var l in laps)
                {
                    sb.Append("| " + l.Number + " | " + T(l.LapTime) + " | ");
                    for (int i = 0; i < sectors && sectors > 1; i++) sb.Append(N(l.SectorTimes.Length > i ? l.SectorTimes[i] : double.NaN, "0.000") + " | ");
                    sb.AppendLine(N(l.TopKmh, "0.0") + " | " + N(l.TopAtM, "0") + " | " + (!a.HasField ? "unbekannt" : l.TopDraft ? "ja (" + N(l.TopGapAheadM, "0") + " m)" : "nein") + " | " +
                        (l.Pit ? "ja" : "") + " | " + (l.LimiterS > 0.1f ? N(l.LimiterS, "0.0") + " s bei " + N(l.LimiterAtM, "0") + " m" : "") + " |");
                }
                if (se.Incidents.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("### Vorfälle");
                    sb.AppendLine();
                    sb.AppendLine("| Runde | Punkte | bei m | kleinster Abstand zum Vordermann in den 3 s davor |");
                    sb.AppendLine("|---|---|---|---|");
                    foreach (var i in se.Incidents)
                        sb.AppendLine("| " + i.Lap + " | " + i.Points + "x | " + N(i.AtM, "0") + " | " + (!a.HasField ? "unbekannt" : float.IsNaN(i.GapAheadM) ? "–" : N(i.GapAheadM, "0") + " m") + " |");
                    int close = se.Incidents.Count(i => i.Points >= 2 && !float.IsNaN(i.GapAheadM) && i.GapAheadM < 12);
                    if (close > 0)
                        sb.AppendLine().AppendLine("Hinweis: " + close + " Kontakt" + (close == 1 ? "" : "e") + " nach dichter Fahrt (unter 12 m) hinter einem anderen Auto. In Bremszonen eine halbe Wagenlänge Luft lassen.");
                }
            }
            return sb.ToString();
        }
    }
}
