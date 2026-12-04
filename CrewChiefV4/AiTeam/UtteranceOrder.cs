using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// RaceRoom Road America 02.12. (21:33:56): Robs Frage war erkannt, aber 0,3 s vorher hatte er die Sprechtaste noch einmal
    /// kurz gedrückt, ohne etwas zu sagen. Die leere zweite Aufnahme verdrängte die Frage – „Keine Antwort?“. Eine Frage fällt nur
    /// noch weg, wenn eine neuere Aufnahme wirklich Text hat; sind alle neueren leer, wird sie beantwortet.
    /// </summary>
    internal sealed class UtteranceOrder
    {
        private readonly object gate = new object();
        // null = noch offen, true = mit Text, false = leer oder gescheitert
        private readonly Dictionary<int, bool?> state = new Dictionary<int, bool?>();

        internal void Pressed(int sequence)
        {
            lock (gate)
            {
                state[sequence] = null;
                if (state.Count > 32)
                    foreach (int old in new List<int>(state.Keys)) if (old < sequence - 16) state.Remove(old);
            }
        }

        internal void Resolved(int sequence, bool hasText)
        {
            lock (gate) if (state.ContainsKey(sequence) && state[sequence] == null) state[sequence] = hasText;
        }

        /// <summary>true: eine neuere Aufnahme hat Text. false: alle neueren sind leer. null: eine neuere ist noch offen.</summary>
        internal bool? Superseded(int sequence)
        {
            lock (gate)
            {
                bool open = false;
                foreach (var kv in state)
                {
                    if (kv.Key <= sequence) continue;
                    if (kv.Value == true) return true;
                    if (kv.Value == null) open = true;
                }
                return open ? (bool?)null : false;
            }
        }

        /// <summary>Wartet höchstens <paramref name="wait"/> auf die neueren Aufnahmen; bleibt eine offen, gilt die Frage als ersetzt.</summary>
        internal async Task<bool> SupersededAsync(int sequence, TimeSpan wait)
        {
            DateTime until = DateTime.UtcNow + wait;
            while (true)
            {
                bool? newer = Superseded(sequence);
                if (newer.HasValue) return newer.Value;
                if (DateTime.UtcNow >= until) return true;
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }
}
