using System.Threading;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Fertig gerenderte KI-Funksprüche, bis die Crew-Chief-Audioengine sie abspielt.
    /// Die QueuedMessage verweist nur über eine ID darauf (SoundCache.AI_AUDIO_IDENTIFIER + id).
    /// </summary>
    public static class AiAudioStore
    {
        private class Entry
        {
            public bool DriverReply;
            public byte[] Wav;
            public string Subtitle;
            public string EventId;
            public string Topic;
            public DateTime CreatedUtc;
            public long BusyAtPut;
            public Func<bool> IsValid;
            public Action Started;
            public Action BeforeStart;
            public Action<bool> Finished;
            public Action Discarded;
            public int State; // 0 pending, 1 starting, 2 started, 3 discarded
            /// <summary>Sara-Clip, der laufenden Funk von Ben und Mik mit niedrigerer Stufe ablösen darf.</summary>
            public bool Cuts;
            /// <summary>0.43 (A3): bestätigte Gefahr des Clips; nur sie darf eine geschützte Ansage abschneiden.</summary>
            public Hazards.Hazard Hazard;
            /// <summary>0.43 (A3): Länge, Startzeit und Rückmeldung, wie die Ansage wirklich ausgegeben wurde.</summary>
            public double LengthSeconds;
            public long StartedTicks;
            public Action<PlaybackOutcome> Outcome;
        }

        private static readonly ConcurrentDictionary<string, Entry> clips = new ConcurrentDictionary<string, Entry>();

        public static string Put(byte[] wav, string subtitle, Func<bool> isValid = null, Action started = null, Action discarded = null, Action<bool> finished = null, string eventId = null, string topic = null, bool cuts = false,
            Hazards.Hazard hazard = Hazards.Hazard.None, Action<PlaybackOutcome> outcome = null, bool driverReply = false)
        {
            if (wav == null || wav.Length == 0 || wav.Length > 16 * 1024 * 1024) throw new ArgumentException("Ungültiger Audioclip.");
            Cleanup();
            string id = Guid.NewGuid().ToString("N");
            clips[id] = new Entry { DriverReply = driverReply, Wav = wav, Subtitle = subtitle, EventId = eventId, Topic = topic, CreatedUtc = DateTime.UtcNow, BusyAtPut = DriverRadioGate.BusyTicks(DateTime.UtcNow), IsValid = isValid, Started = started, Discarded = discarded, Finished = finished, Cuts = cuts,
                Hazard = hazard, Outcome = outcome, LengthSeconds = RadioPlayback.WavSeconds(wav) };
            // Bound unplayed audio even if a backend rejects its queue entry without requesting it.
            foreach (var old in clips.OrderBy(kv => kv.Value.CreatedUtc).ToArray())
            {
                if (clips.Count <= 64 && clips.Values.Sum(e => (long)e.Wav.Length) <= 16L * 1024 * 1024) break;
                Remove(old.Key);
            }
            return id;
        }

        internal static string GetEventId(string id) => id != null && clips.TryGetValue(id, out var entry) ? entry.EventId : null;

        /// <summary>Gutschrift in Millisekunden für die Wartezeit, in der Rob funkte oder auf eine Antwort wartete (0 ohne KI-Clip).</summary>
        internal static long PauseCreditMs(string messageName)
        {
            return TryMessageId(messageName, false, out string id) && clips.TryGetValue(id, out var entry)
                ? (long)DriverRadioGate.Credit(entry.BusyAtPut, DateTime.UtcNow).TotalMilliseconds : 0;
        }

        internal static string GetTopic(string id) => id != null && clips.TryGetValue(id, out var entry) ? entry.Topic : null;

        /// <summary>Bestätigte Gefahr hinter einem Warteschlangen-Eintrag (None ohne KI-Clip).</summary>
        internal static Hazards.Hazard HazardOf(string messageName) =>
            TryMessageId(messageName, false, out string id) && clips.TryGetValue(id, out var entry) ? entry.Hazard : Hazards.Hazard.None;

        /// <summary>So lange gilt ein fertiger, noch nicht gestarteter Clip als „wartet“ (danach hängt er, statt zu warten).</summary>
        internal static readonly TimeSpan RoutineWaitWindow = TimeSpan.FromSeconds(20);

        /// <summary>
        /// Wartet schon eine fertige Stufe-2-Ansage (nicht Sara mit Vorrang) auf ihren Start? Nur mit laufender Audioengine;
        /// ohne Sim spielt der Funk direkt und es staut sich nichts.
        /// </summary>
        internal static bool RoutineWaiting(DateTime now)
        {
            var mw = MainWindow.instance;
            if (mw == null || mw.crewChief == null || !mw.crewChief.running) return false;
            return RoutineWaitingIn(clips.Values.Select(e => new KeyValuePair<bool, DateTime>(e.Cuts || System.Threading.Volatile.Read(ref e.State) != 0, e.CreatedUtc)), now);
        }

        /// <summary>Kern von <see cref="RoutineWaiting"/>: Key = startet schon oder hat Vorrang, Value = erstellt.</summary>
        internal static bool RoutineWaitingIn(IEnumerable<KeyValuePair<bool, DateTime>> entries, DateTime now) =>
            entries.Any(e => !e.Key && now >= e.Value && now - e.Value <= RoutineWaitWindow);

        /// <summary>Thema des KI-Clips hinter einem Warteschlangen-Eintrag (null ohne KI-Clip oder ohne Thema).</summary>
        internal static string TopicOf(string messageName) => TryMessageId(messageName, false, out string id) ? GetTopic(id) : null;

        /// <summary>
        /// LMU Algarve 24.11.: Saras „Vorsicht, in etwa 80 Metern ein sehr langsames Fahrzeug“ kam während des Funktons vor Bens
        /// 25 s langem Zwischenstand und verfiel dahinter. Ist dies ein noch nicht gestarteter Sara-Clip mit Vorrang, höchstens
        /// <paramref name="maxAge"/> alt (Null = beliebig alt)?
        /// </summary>
        internal static bool CutsCrew(string messageName, TimeSpan maxAge, DateTime now)
        {
            return TryMessageId(messageName, false, out string id) && clips.TryGetValue(id, out var entry) && entry.Cuts &&
                System.Threading.Volatile.Read(ref entry.State) == 0 && (maxAge <= TimeSpan.Zero || now - entry.CreatedUtc <= maxAge);
        }

        public static bool TryGet(string id, out byte[] wav, out string subtitle)
        {
            Entry e;
            if (id != null && clips.TryGetValue(id, out e))
            {
                bool valid;
                try { valid = e.IsValid == null || e.IsValid(); }
                catch (Exception) { valid = false; }
                if (valid)
                {
                    wav = e.Wav;
                    subtitle = e.Subtitle;
                    return true;
                }
                LiveDiagnostics.Audio("invalidated",id,"ai",e.Subtitle);
                Remove(id);
            }
            wav = null;
            subtitle = null;
            return false;
        }

        /// <summary>Atomically owns the transition from queued to submitted. The backend action starts audio;
        /// removing the queue entry concurrently cannot also mark this clip as discarded/retryable.</summary>
        public static bool TryStart(string id, Action startPlayback)
        {
            Entry entry;
            if (id == null || !clips.TryGetValue(id, out entry) ||
                System.Threading.Interlocked.CompareExchange(ref entry.State, 1, 0) != 0) return false;
            try
            {
                if (entry.IsValid != null && !entry.IsValid())
                {
                    System.Threading.Interlocked.Exchange(ref entry.State, 3);
                    InvokeOnce(ref entry.Discarded);
                    Report(entry, Hazards.AudioState.Discarded, 0);
                    Remove(id);
                    return false;
                }
                bool opensRadio = entry.BeforeStart != null;
                InvokeOnce(ref entry.BeforeStart);
                // Opening the channel can play a blocking start tone. Recheck after it,
                // immediately before submitting mutable racing facts to the audio driver.
                if (opensRadio && entry.IsValid != null && !entry.IsValid())
                {
                    System.Threading.Interlocked.Exchange(ref entry.State, 3);
                    InvokeOnce(ref entry.Discarded);
                    Report(entry, Hazards.AudioState.Discarded, 0);
                    Remove(id);
                    return false;
                }
                startPlayback();
                System.Threading.Interlocked.Exchange(ref entry.StartedTicks, DateTime.UtcNow.Ticks);
                System.Threading.Interlocked.Exchange(ref entry.State, 2);
                InvokeOnce(ref entry.Started);
                return true;
            }
            catch
            {
                System.Threading.Interlocked.Exchange(ref entry.State, 3);
                InvokeOnce(ref entry.Discarded);
                Report(entry, Hazards.AudioState.Discarded, 0);
                Remove(id);
                throw;
            }
        }

        public static void MarkStarted(string id) { TryStart(id, () => { }); }
        public static void MarkFinished(string id,bool interrupted)
        {
            Entry e;
            if(id==null || !clips.TryGetValue(id,out e) || (System.Threading.Volatile.Read(ref e.State)==0 || System.Threading.Volatile.Read(ref e.State)==3))return;
            var done=System.Threading.Interlocked.Exchange(ref e.Finished,null);
            try{if(done!=null)done(interrupted);}catch(Exception){}
            long startedTicks=System.Threading.Interlocked.Read(ref e.StartedTicks);
            double played=startedTicks>0?Math.Max(0,(DateTime.UtcNow.Ticks-startedTicks)/(double)TimeSpan.TicksPerSecond):0;
            Report(e,interrupted?Hazards.AudioState.Interrupted:Hazards.AudioState.Ended,
                interrupted?Math.Min(played,e.LengthSeconds>0?e.LengthSeconds:played):e.LengthSeconds);
        }

        /// <summary>Meldet einmal, wie der Clip ausgegeben wurde (beendet, unterbrochen, vor der Ausgabe verworfen).</summary>
        private static void Report(Entry e,Hazards.AudioState state,double played)
        {
            var report=System.Threading.Interlocked.Exchange(ref e.Outcome,null);
            try{if(report!=null)report(new PlaybackOutcome{State=state,PlayedSeconds=played,LengthSeconds=e.LengthSeconds});}catch(Exception){}
        }

        private static void InvokeOnce(ref Action callback)
        {
            var action = System.Threading.Interlocked.Exchange(ref callback, null);
            try { if (action != null) action(); } catch (Exception) { }
        }

        public static void Remove(string id)
        {
            Entry removed;
            if (id != null && clips.TryRemove(id, out removed) &&
                System.Threading.Interlocked.CompareExchange(ref removed.State, 3, 0) == 0)
            {
                InvokeOnce(ref removed.Discarded);
                Report(removed, Hazards.AudioState.Discarded, 0);
            }
        }

        public static void DiscardMessage(string messageName)
        {
            string id;
            if (TryMessageId(messageName, false, out id)) Remove(id);
        }

        // The radio channel opens only after the AI clip passes its backend-start validity check.
        // If a queued clip expires, no standalone beep/background is started for it.
        public static bool PrepareRadio(string messageName, Action openRadio)
        {
            string id; byte[] wav; string text; Entry entry;
            if(!TryMessageId(messageName,false,out id) || !TryGet(id,out wav,out text) || !clips.TryGetValue(id,out entry) ||
                System.Threading.Volatile.Read(ref entry.State)!=0) return false;
            System.Threading.Interlocked.Exchange(ref entry.BeforeStart,openRadio);
            return true;
        }

        internal static bool IsDriverReplyId(string id) => id != null && clips.TryGetValue(id, out var entry) && entry.DriverReply;

        internal static bool IsDriverReply(string messageName) => TryMessageId(messageName, false, out string id) &&
            clips.TryGetValue(id, out var entry) && entry.DriverReply;

        public static bool IsMessage(string messageName, bool replyOnly = false)
        {
            string id;
            return TryMessageId(messageName, replyOnly, out id);
        }

        private static bool TryMessageId(string name, bool replyOnly, out string id)
        {
            id = null;
            if (name == null) return false;
            // QueuedMessage adds this prefix when the AI clip is a message fragment.
            if (name.StartsWith("COMPOUND_", StringComparison.Ordinal)) name = name.Substring(9);
            const string reply = "ai_team_reply_", info = "ai_team_info_";
            string prefix = name.StartsWith(reply, StringComparison.Ordinal) ? reply :
                !replyOnly && name.StartsWith(info, StringComparison.Ordinal) ? info : null;
            Guid parsed;
            if (prefix == null || !Guid.TryParseExact(name.Substring(prefix.Length), "N", out parsed)) return false;
            id = parsed.ToString("N");
            return true;
        }

        public static int Count { get { Cleanup(); return clips.Count; } }

        // Nie abgespielte Clips (verworfen, Session-Ende) nach zwei Minuten freigeben
        private static void Cleanup()
        {
            DateTime limit = DateTime.UtcNow.AddMinutes(-2);
            foreach (var key in clips.Where(kv => kv.Value.CreatedUtc < limit).Select(kv => kv.Key).ToList())
            {
                Remove(key);
            }
        }
    }

    // Playback-only gain: no cache rewrites, network calls or locks on Sara's path.
    public static class CrewVoiceLevels
    {
        private static volatile float ben = 1, mik = 1, sara = 1;
        public static float Clamp(float value) { return float.IsNaN(value) || float.IsInfinity(value) ? 1 : Math.Max(0, Math.Min(1, value)); }
        public static float Get(string member) { return member == "ben" ? ben : member == "mik" ? mik : member == "sara" ? sara : 1; }
        public static void Set(string member, float value)
        { value = Clamp(value); if (member == "ben") ben = value; else if (member == "mik") mik = value; else if (member == "sara") sara = value; }
        public static void Load()
        {
            var user = UserSettings.GetUserSettings();
            foreach (var member in new[] { "ben", "mik", "sara" }) Set(member, user.getFloat("ai_team_volume_" + member));
        }
        public static float ForSound(bool spotter, string aiSubtitle)
        {
            if (spotter) return sara;
            if (aiSubtitle != null) {
                if (aiSubtitle.StartsWith("Ben: ", StringComparison.Ordinal)) return ben;
                if (aiSubtitle.StartsWith("Mik: ", StringComparison.Ordinal)) return mik;
                if (aiSubtitle.StartsWith("Sara: ", StringComparison.Ordinal)) return sara;
            }
            return 1;
        }
    }

    public static class AiAudio
    {
        public const int OpenAiPcmSampleRate = 24000;

        public static byte[] PcmToWav(byte[] pcm, int sampleRate, short channels = 1, short bitsPerSample = 16)
        {
            using (var ms = new MemoryStream(44 + pcm.Length))
            using (var w = new BinaryWriter(ms))
            {
                int byteRate = sampleRate * channels * bitsPerSample / 8;
                w.Write(new[] { 'R', 'I', 'F', 'F' });
                w.Write(36 + pcm.Length);
                w.Write(new[] { 'W', 'A', 'V', 'E' });
                w.Write(new[] { 'f', 'm', 't', ' ' });
                w.Write(16);
                w.Write((short)1);
                w.Write(channels);
                w.Write(sampleRate);
                w.Write(byteRate);
                w.Write((short)(channels * bitsPerSample / 8));
                w.Write(bitsPerSample);
                w.Write(new[] { 'd', 'a', 't', 'a' });
                w.Write(pcm.Length);
                w.Write(pcm);
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Schneidet Stille am Anfang und Ende ab (Schwelle etwa -34 dBFS, 20 ms Rand bleiben stehen).
        /// Für Spotteransagen wichtig: Die Warnung soll ohne Vorlauf beginnen.
        /// </summary>
        public static bool HasSpeechSignal(byte[] pcm16Mono)
        {
            if(pcm16Mono==null || pcm16Mono.Length<48 || pcm16Mono.Length%2!=0)return false;
            int audible=0;
            for(int i=0;i<pcm16Mono.Length;i+=2)
                if(Math.Abs((int)BitConverter.ToInt16(pcm16Mono,i))>16 && ++audible>=24)return true;
            return false;
        }

        public static byte[] TrimSilence(byte[] pcm16Mono, int sampleRate, short threshold = 650)
        {
            int count = pcm16Mono.Length / 2;
            int first = -1, last = -1;
            for (int i = 0; i < count; i++)
            {
                if (Math.Abs((int)BitConverter.ToInt16(pcm16Mono, i * 2)) > threshold)
                {
                    if (first < 0) first = i;
                    last = i;
                }
            }
            if (first < 0)
            {
                return pcm16Mono;
            }
            int margin = sampleRate / 50;
            first = Math.Max(0, first - margin);
            last = Math.Min(count - 1, last + margin);
            var result = new byte[(last - first + 1) * 2];
            Buffer.BlockCopy(pcm16Mono, first * 2, result, 0, result.Length);
            return result;
        }

        /// <summary>
        /// 0.54: Die OpenRouter-Stimme macht zwischen zwei Sätzen mal 0,4, mal 1,1 s Pause (gemessen 23.12.2026). Am Funk reichen 0,3 s; was
        /// länger still ist, wird in der Mitte gekürzt, auch am Anfang und am Ende. Gesprochenes bleibt unverändert.
        /// </summary>
        public static byte[] ShortenPauses(byte[] pcm16Mono, int sampleRate, double maxSeconds = .3, short threshold = 500)
        {
            if (pcm16Mono == null || pcm16Mono.Length < 4) return pcm16Mono;
            int count = pcm16Mono.Length / 2, keep = Math.Max(2, (int)(sampleRate * maxSeconds)), quiet = 0;
            using (var output = new MemoryStream(pcm16Mono.Length))
            {
                int written = 0; // bis hierhin übernommen
                for (int i = 0; i <= count; i++)
                {
                    bool silent = i < count && Math.Abs((int)BitConverter.ToInt16(pcm16Mono, i * 2)) <= threshold;
                    if (silent) { quiet++; continue; }
                    if (quiet > keep)
                    {
                        int start = i - quiet, head = start + keep / 2, tail = i - (keep - keep / 2);
                        output.Write(pcm16Mono, written * 2, (head - written) * 2);
                        written = tail;
                    }
                    quiet = 0;
                }
                if (written == 0) return pcm16Mono;
                output.Write(pcm16Mono, written * 2, (count - written) * 2);
                return output.ToArray();
            }
        }

        /// <summary>MP3 beliebiger Abtastrate → PCM 16 Bit mono mit der gewünschten Rate.</summary>
        public static byte[] Mp3ToPcm(byte[] mp3, int targetSampleRate)
        {
            using (var reader = new Mp3FileReader(new MemoryStream(mp3)))
            {
                ISampleProvider samples = reader.ToSampleProvider();
                if (samples.WaveFormat.Channels == 2)
                {
                    samples = new StereoToMonoSampleProvider(samples);
                }
                if (samples.WaveFormat.SampleRate != targetSampleRate)
                {
                    samples = new WdlResamplingSampleProvider(samples, targetSampleRate);
                }
                var pcm16 = new SampleToWaveProvider16(samples);
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[16384];
                    int read;
                    while ((read = pcm16.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                    }
                    return output.ToArray();
                }
            }
        }

        /// <summary>Pitch-preserving WSOLA time-stretch on 16-bit mono PCM.</summary>
        public static byte[] TimeStretchPcm(byte[] pcm16Mono, int sampleRate, double speed)
        {
            if (pcm16Mono == null || pcm16Mono.Length < 4 || Math.Abs(speed - 1.0) < 0.01 || speed < 0.5 || speed > 2.5)
                return pcm16Mono;
            int totalSamples = pcm16Mono.Length / 2;
            short[] src = new short[totalSamples];
            Buffer.BlockCopy(pcm16Mono, 0, src, 0, totalSamples * 2);

            int winLen = Math.Max(64, (sampleRate * 24 / 1000) & ~1); // ~24 ms even
            int ha = winLen / 2;                                      // synthesis hop (50% overlap)
            int search = Math.Max(16, sampleRate * 8 / 1000);         // +/- 8 ms correlation search
            if (totalSamples <= winLen + ha + search) return pcm16Mono;

            double[] hann = new double[winLen];
            for (int i = 0; i < winLen; i++)
                hann[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / winLen));

            int maxOut = (int)Math.Ceiling(totalSamples / speed) + winLen * 2;
            double[] outBuf = new double[maxOut];
            double[] normBuf = new double[maxOut];

            for (int i = 0; i < winLen; i++)
            {
                outBuf[i] += src[i] * hann[i];
                normBuf[i] += hann[i];
            }

            int inPos = 0;
            int outPos = 0;
            while (true)
            {
                int naturalIn = inPos + ha; // natürliche Fortsetzung des zuletzt gesetzten Stücks (WSOLA)
                int expectedIn = (int)Math.Round((outPos + ha) * speed);
                if (expectedIn + winLen >= totalSamples || outPos + ha + winLen >= maxOut)
                    break;

                int minOffset = Math.Max(0, expectedIn - search);
                int maxOffset = Math.Min(totalSamples - winLen - 1, expectedIn + search);
                int bestOffset = expectedIn;
                if (naturalIn + ha < totalSamples)
                {
                    double bestCorr = double.NegativeInfinity;
                    int cmpLen = ha;
                    for (int cand = minOffset; cand <= maxOffset; cand++)
                    {
                        double corr = 0;
                        double energy = 1e-6;
                        for (int k = 0; k < cmpLen; k++)
                        {
                            double a = src[naturalIn + k];
                            double b = src[cand + k];
                            corr += a * b;
                            energy += b * b;
                        }
                        double score = corr / Math.Sqrt(energy);
                        if (score > bestCorr)
                        {
                            bestCorr = score;
                            bestOffset = cand;
                        }
                    }
                }

                outPos += ha;
                inPos = bestOffset;
                for (int i = 0; i < winLen; i++)
                {
                    outBuf[outPos + i] += src[inPos + i] * hann[i];
                    normBuf[outPos + i] += hann[i];
                }
            }

            int outSamples = outPos + winLen;
            byte[] result = new byte[outSamples * 2];
            for (int i = 0; i < outSamples; i++)
            {
                double val = normBuf[i] > 1e-6 ? outBuf[i] / normBuf[i] : outBuf[i];
                int sample = (int)Math.Round(val);
                if (sample > short.MaxValue) sample = short.MaxValue;
                else if (sample < short.MinValue) sample = short.MinValue;
                result[i * 2] = (byte)(sample & 0xFF);
                result[i * 2 + 1] = (byte)((sample >> 8) & 0xFF);
            }
            return result;
        }

        private static readonly object directSync = new object();
        private static WaveOutEvent directOut;

        /// <summary>Voice test while the Crew Chief playback monitor is stopped.</summary>
        public static void PlayDirect(byte[] wav, int deviceNumber, TeamMember member = TeamMember.Ben)
        {
            lock (directSync)
            {
                directOut?.Stop();
                var input = new MemoryStream(wav);
                WaveFileReader reader = null;
                WaveOutEvent output = null;
                int closed = 0;
                Action release = () =>
                {
                    if (Interlocked.Exchange(ref closed, 1) != 0) return;
                    Interlocked.CompareExchange(ref directOut, null, output);
                    try { output?.Dispose(); }
                    finally { try { reader?.Dispose(); } finally { input.Dispose(); } }
                };
                try
                {
                    reader = new WaveFileReader(input);
                    output = new WaveOutEvent { DeviceNumber = deviceNumber };
                    string role = member.ToString().ToLowerInvariant();
                    float savedVolume = MainWindow.currentMessageVolume >= 0 ? MainWindow.currentMessageVolume :
                        UserSettings.GetUserSettings().getFloat("messages_volume");
                    var provider = new CrewChiefV4.Audio.RadioGainSampleProvider(reader.ToSampleProvider(), () =>
                        (MainWindow.currentMessageVolume >= 0 ? MainWindow.currentMessageVolume : savedVolume) * CrewVoiceLevels.Get(role));
                    output.PlaybackStopped += (s, e) => ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { release(); } catch (Exception error) { Log.Exception(error); }
                    });
                    output.Init(provider);
                    directOut = output;
                    output.Play();
                }
                catch
                {
                    release();
                    throw;
                }
            }
        }

        /// <summary>
        /// Funkgerät-Klang für 16-Bit-Mono-PCM: Bandpass 300–3400 Hz, leichte Sättigung, Pegel auf -1 dBFS.
        /// Damit passen Ben, Mik und Sara klanglich zu den Crew-Chief-Funksprüchen.
        /// </summary>
        public static byte[] ApplyRadioEffect(byte[] pcm16Mono, int sampleRate)
        {
            int count = pcm16Mono.Length / 2;
            if (count == 0)
            {
                return pcm16Mono;
            }
            var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                samples[i] = BitConverter.ToInt16(pcm16Mono, i * 2) / 32768f;
            }
            var highPass = BiQuadFilter.HighPassFilter(sampleRate, 300, 0.707f);
            var lowPass = BiQuadFilter.LowPassFilter(sampleRate, 3400, 0.707f);
            float peak = 0;
            for (int i = 0; i < count; i++)
            {
                float s = lowPass.Transform(highPass.Transform(samples[i]));
                s = (float)Math.Tanh(s * 1.8f);
                samples[i] = s;
                peak = Math.Max(peak, Math.Abs(s));
            }
            float gain = peak > 0.0001f ? 0.89f / peak : 1f;
            var output = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                int v = (int)Math.Round(samples[i] * gain * 32767f);
                short clamped = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, v));
                output[i * 2] = (byte)(clamped & 0xFF);
                output[i * 2 + 1] = (byte)((clamped >> 8) & 0xFF);
            }
            return output;
        }
    }

    /// <summary>
    /// Lokale Windows-Sprachausgabe (offline), nur bei ausdrücklich gewählter Windows-Quelle. Kein Cloud-Rückfall.
    /// Eigene Instanz, damit Crew Chiefs eigene TTS-Nutzung nicht gestört wird.
    /// </summary>
    public static class WindowsTts
    {
        private static readonly object sync = new object();
        private static SpeechSynthesizer synthesizer;

        public static string[] InstalledVoices()
        {
            lock (sync)
            {
                EnsureSynth();
                return synthesizer.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name + " (" + v.VoiceInfo.Culture + ")").ToArray();
            }
        }

        /// <summary>Ist eine Windows-Stimme in dieser Sprache installiert (z. B. „de“ → Microsoft Hedda)?</summary>
        public static bool HasVoiceFor(string twoLetterLanguage)
        {
            try
            {
                lock (sync)
                {
                    EnsureSynth();
                    return synthesizer.GetInstalledVoices().Any(v => v.Enabled &&
                        string.Equals(v.VoiceInfo.Culture.TwoLetterISOLanguageName, twoLetterLanguage, StringComparison.OrdinalIgnoreCase));
                }
            }
            catch (Exception) { return false; }
        }

        /// <summary>Rendert Text zu PCM 24 kHz/16 Bit/mono.</summary>
        public static byte[] Render(string text, string preferredVoice, TeamMember member, string language = "de")
        {
            lock (sync)
            {
                EnsureSynth();
                var voices = synthesizer.GetInstalledVoices().Where(v => v.Enabled).ToList();
                InstalledVoice voice = null;
                if (!string.IsNullOrWhiteSpace(preferredVoice))
                {
                    voice = voices.FirstOrDefault(v => v.VoiceInfo.Name.IndexOf(preferredVoice, StringComparison.OrdinalIgnoreCase) >= 0);
                }
                if (voice == null)
                {
                    var german = voices.Where(v => string.Equals(v.VoiceInfo.Culture.TwoLetterISOLanguageName, language ?? "de", StringComparison.OrdinalIgnoreCase)).ToList();
                    VoiceGender wanted = member == TeamMember.Sara ? VoiceGender.Female : VoiceGender.Male;
                    voice = german.FirstOrDefault(v => v.VoiceInfo.Gender == wanted) ?? german.FirstOrDefault() ?? voices.FirstOrDefault();
                }
                if (voice == null)
                {
                    throw new InvalidOperationException("Keine Windows-Stimme installiert.");
                }
                synthesizer.SelectVoice(voice.VoiceInfo.Name);
                // gleiche Stimme für mehrere Rollen? Dann wenigstens im Tempo unterscheiden
                synthesizer.Rate = member == TeamMember.Sara ? 2 : member == TeamMember.Mik ? 1 : 0;
                synthesizer.Volume = 100;
                using (var ms = new MemoryStream())
                {
                    synthesizer.SetOutputToAudioStream(ms, new SpeechAudioFormatInfo(AiAudio.OpenAiPcmSampleRate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
                    try
                    {
                        synthesizer.Speak(text);
                    }
                    finally
                    {
                        synthesizer.SetOutputToNull();
                    }
                    return ms.ToArray();
                }
            }
        }

        private static void EnsureSynth()
        {
            if (synthesizer == null)
            {
                synthesizer = new SpeechSynthesizer();
            }
        }
    }
}
