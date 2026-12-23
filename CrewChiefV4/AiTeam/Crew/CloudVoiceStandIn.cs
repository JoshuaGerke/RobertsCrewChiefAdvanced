using System;
using System.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// 0.54 (Mantorp und Daytona 21.12.2026): ElevenLabs-Guthaben leer, 278 von 357 Funksprüchen kamen mit der Windows-Stimme – für Ben, Mik und
    /// Sara dieselbe Frauenstimme. Jetzt spricht bei einem ElevenLabs-Ausfall zuerst die in den Einstellungen hinterlegte OpenRouter-Stimme
    /// (Standard: Microsoft MAI-Voice, je Rolle eine eigene deutsche Stimme) über den vorhandenen Schlüssel. Antwortet sie nicht rechtzeitig,
    /// spricht für diesen Satz die Windows-Stimme. Kein Funkspruch geht dabei verloren.
    /// </summary>
    internal sealed class CloudVoiceStandIn
    {
        /// <summary>Einmal zu langsam ist kein Ausfall; zweimal hintereinander schon.</summary>
        internal const int MaxSlowInARow = 2;
        internal static readonly TimeSpan SlowPause = TimeSpan.FromMinutes(1), RejectedPause = TimeSpan.FromMinutes(10);

        private readonly object gate = new object();
        private DateTime pausedUntil = DateTime.MinValue;
        private int slow;

        internal bool Ready(DateTime now) { lock (gate) return now >= pausedUntil; }
        internal void Worked() { lock (gate) slow = 0; }

        /// <summary>status = HTTP-Status der Ablehnung, 0 = Zeitüberschreitung oder Netz.</summary>
        internal void Failed(int status, DateTime now)
        {
            lock (gate)
            {
                // Guthaben leer, Schlüssel ungültig, Stimme oder Modell unbekannt: Sofortiges Wiederholen hilft nicht.
                if (status >= 400 && status < 500 && status != 408 && status != 429) { pausedUntil = now + RejectedPause; slow = 0; }
                else if (++slow >= MaxSlowInARow || status == 429) { pausedUntil = now + SlowPause; slow = 0; }
            }
        }

        internal void Reset() { lock (gate) { pausedUntil = DateTime.MinValue; slow = 0; } }

        /// <summary>So lange darf die Ersatzstimme brauchen: ein Zweikampf-Satz höchstens 3 s, ein langer Bericht etwas mehr.</summary>
        internal static TimeSpan Timeout(string text) => TimeSpan.FromSeconds(Math.Min(7, 2.5 + (text ?? "").Length / 80.0));

        // MAI-Voice trägt die Sprache im Namen („de-DE-Klaus:…“). Bei englischem oder spanischem Funk passt die deutsche Voreinstellung nicht.
        private static readonly string[] english = { "en-US-Ethan", "en-US-Grant", "en-US-Olivia" }, spanish = { "es-MX-Alejo", "es-MX-Grant", "es-MX-Valeria" },
            german = { "de-DE-Klaus", "de-DE-Grant", "de-DE-Mia" };

        /// <summary>Die eingestellte Stimme, wenn sie zur Funksprache passt, sonst die passende MAI-Stimme; null = keine passende Stimme.</summary>
        internal static string VoiceFor(string model, string configured, TeamMember member, string twoLetterLanguage)
        {
            string voice = (configured ?? "").Trim(), language = (twoLetterLanguage ?? "de").ToLowerInvariant();
            bool tagged = voice.Length > 6 && voice[2] == '-' && voice[5] == '-' && voice.Take(2).All(char.IsLower);
            if (voice.Length > 0 && (!tagged || voice.StartsWith(language + "-", StringComparison.Ordinal))) return voice;
            int suffix = voice.IndexOf(':');
            if (suffix < 0 || (model ?? "").IndexOf("mai-voice", StringComparison.OrdinalIgnoreCase) < 0) return null;
            var set = language == "de" ? german : language == "en" ? english : language == "es" ? spanish : null;
            return set == null ? null : set[member == TeamMember.Sara ? 2 : member == TeamMember.Mik ? 1 : 0] + voice.Substring(suffix);
        }

        /// <summary>Eigener Schlüssel im Zwischenspeicher: Ersatzaudio darf nie als ElevenLabs-Stimme wiederkommen.</summary>
        internal static string CacheKey(AiTeamSettings s, string voice, string text) =>
            "standin|" + s.TtsModel + "|" + voice + "|radio=" + s.RadioEffect + CrewSpeechPolicy.SpeedKey(s) + "|" + text;
    }
}
