using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Pronunciation only for Portuguese (pt-BR) TTS. Evidence, logs, and cache keys keep the original spelling.
    /// </summary>
    public static class PortugueseRadioText
    {
        private static readonly KeyValuePair<Regex, string>[] DriverPronunciations =
        {
            Rule("Senna", "Sênna"),
            Rule("Alesi", "Alesí"),
        };

        private static KeyValuePair<Regex, string> Rule(string word, string spoken) =>
            new KeyValuePair<Regex, string>(
                new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(word) + @"(?![\p{L}\p{N}])",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
                spoken);

        public static string Prepare(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 8192 || !RadioLanguage.IsPortuguese)
                return text;
            foreach (var entry in DriverPronunciations)
            {
                text = entry.Key.Replace(text, entry.Value);
            }
            return text;
        }
    }
}
