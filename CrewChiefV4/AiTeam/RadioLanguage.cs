using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    public sealed class LanguageInfo
    {
        public string Code { get; }
        public string[] Aliases { get; }
        public string CultureName { get; }
        public string DisplayName { get; }
        public string PromptName { get; }
        public string PromptAdjective { get; }
        public string PromptNumbers { get; }
        public string ElevenLabsCode { get; }
        public string SpeechCode { get; }
        public string[] LowerableStarts { get; }
        public CultureInfo Culture => CultureInfo.GetCultureInfo(CultureName);

        public LanguageInfo(string code, string[] aliases, string cultureName, string displayName,
            string promptName, string promptAdjective, string promptNumbers,
            string elevenLabsCode, string speechCode, string[] lowerableStarts)
        {
            Code = code;
            Aliases = aliases ?? Array.Empty<string>();
            CultureName = cultureName;
            DisplayName = displayName;
            PromptName = promptName;
            PromptAdjective = promptAdjective;
            PromptNumbers = promptNumbers ?? "";
            ElevenLabsCode = elevenLabsCode ?? code;
            SpeechCode = speechCode ?? code;
            LowerableStarts = lowerableStarts ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// Language registry and active radio language state loaded from languages.json.
    /// Defaults to German ("de") when no profile setting is loaded.
    /// </summary>
    public static class RadioLanguage
    {
        public const string German = "de", English = "en", Spanish = "es", Portuguese = "pt";
        public const string Auto = "auto";

        private static readonly LanguageRegistry Registry = LanguageRegistry.Load();
        private static string current = Registry.DefaultCode;

        public static string DefaultCode => Registry.DefaultCode;
        public static string FallbackCode => Registry.FallbackCode;
        public static IReadOnlyList<LanguageInfo> Languages => Registry.Languages;
        public static LanguageInfo Find(string code) => Registry.Find(code);
        public static LanguageInfo CurrentInfo => Registry.Find(Current) ?? Registry.Default;

        /// <summary>Aktuelle Funksprache (z. B. "de", "en", "es", "pt").</summary>
        public static string Current
        {
            get { return Volatile.Read(ref current); }
            set { Volatile.Write(ref current, Normalize(value)); }
        }

        public static bool IsGerman => Current == German;
        public static bool IsPortuguese => Current == Portuguese;

        /// <summary>"auto" oder leer übernimmt die Windows-Sprache; nicht unterstützte Sprachen fallen auf Fallback ("en") zurück.</summary>
        public static string Resolve(string setting)
        {
            string value = (setting ?? "").Trim().ToLowerInvariant();
            if (value.Length > 0 && value != Auto)
            {
                var exact = Registry.Match(value);
                if (exact != null) return exact.Code;
            }
            return Normalize(WindowsLanguageTag());
        }

        /// <summary>Anzeigesprache von Windows. Crew Chief setzt die Thread-UICulture beim Start auf
        /// InvariantCulture ("iv"), deshalb taugt CurrentUICulture dafür nicht (0.51: "auto" wurde Englisch).</summary>
        public static string WindowsLanguage()
        {
            string tag = WindowsLanguageTag();
            int dash = tag.IndexOf('-');
            return dash > 0 ? tag.Substring(0, dash) : tag;
        }

        private static string WindowsLanguageTag()
        {
            try
            {
                int lcid = GetUserDefaultUILanguage();
                if (lcid > 0)
                {
                    var ci = new CultureInfo(lcid);
                    if (IsReal(ci.TwoLetterISOLanguageName)) return ci.Name;
                }
            }
            catch (Exception) { }
            foreach (var c in new[] { CultureInfo.InstalledUICulture, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture })
                if (c != null && IsReal(c.TwoLetterISOLanguageName)) return c.Name;
            return DefaultCode;
        }

        private static bool IsReal(string twoLetter) => !string.IsNullOrEmpty(twoLetter) && twoLetter != "iv";

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern ushort GetUserDefaultUILanguage();

        private static string Normalize(string value)
        {
            var matched = Registry.Match(value);
            return matched != null ? matched.Code : Registry.FallbackCode;
        }

        /// <summary>Keyed string lookup from Lang/&lt;code&gt;.json with fallback.</summary>
        public static string Get(string key) => RadioStrings.Get(key);

        /// <summary>Keyed formatted string lookup from Lang/&lt;code&gt;.json with fallback.</summary>
        public static string Format(string key, params object[] args) => RadioStrings.Format(key, args);

        /// <summary>Keyed phrase-array lookup from Lang/&lt;code&gt;.json with fallback.</summary>
        public static string[] Pick(string key) => RadioStrings.Pick(key);

        /// <summary>Legacy 3-language inline helper (kept for compatibility during extraction).</summary>
        public static string T(string de, string en, string es)
        {
            string lang = Current;
            return lang == English ? en : lang == Spanish ? es : lang == German ? de : en;
        }

        /// <summary>Legacy 3-language inline variant helper (kept for compatibility during extraction).</summary>
        public static T Pick<T>(T de, T en, T es)
        {
            string lang = Current;
            return lang == English ? en : lang == Spanish ? es : lang == German ? de : en;
        }

        /// <summary>Zahlenformat der Funksprache.</summary>
        public static CultureInfo Culture => CurrentInfo.Culture;

        public static string Num(double value, string format) => value.ToString(format, Culture);
        public static string Num(float value, string format) => value.ToString(format, Culture);

        /// <summary>Sprachcode für die Spracherkennung.</summary>
        public static string SpeechCode => CurrentInfo.SpeechCode;

        /// <summary>Sprachcode für ElevenLabs.</summary>
        public static string ElevenLabsCode => CurrentInfo.ElevenLabsCode;

        /// <summary>Name der Funksprache für Anweisungen an das Sprachmodell.</summary>
        public static string PromptName => CurrentInfo.PromptName;

        private sealed class LanguageRegistry
        {
            public readonly string DefaultCode;
            public readonly string FallbackCode;
            public readonly IReadOnlyList<LanguageInfo> Languages;
            public readonly LanguageInfo Default;
            private readonly Dictionary<string, LanguageInfo> byCode;
            private readonly Dictionary<string, LanguageInfo> byAlias;

            private LanguageRegistry(string defaultCode, string fallbackCode, List<LanguageInfo> languages)
            {
                DefaultCode = defaultCode;
                FallbackCode = fallbackCode;
                Languages = languages.AsReadOnly();
                byCode = new Dictionary<string, LanguageInfo>(StringComparer.OrdinalIgnoreCase);
                byAlias = new Dictionary<string, LanguageInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (var lang in languages)
                {
                    byCode[lang.Code] = lang;
                    foreach (var alias in lang.Aliases) byAlias[alias] = lang;
                }
                Default = Find(defaultCode) ?? languages[0];
            }

            public LanguageInfo Find(string code) =>
                !string.IsNullOrEmpty(code) && byCode.TryGetValue(code, out var info) ? info : null;

            public LanguageInfo Match(string value)
            {
                string v = (value ?? "").Trim().ToLowerInvariant();
                if (v.Length == 0) return null;
                if (byCode.TryGetValue(v, out var exact)) return exact;
                if (byAlias.TryGetValue(v, out var aliased)) return aliased;
                int dash = v.IndexOf('-');
                if (dash > 0 && byCode.TryGetValue(v.Substring(0, dash), out var prefix)) return prefix;
                int under = v.IndexOf('_');
                if (under > 0 && byCode.TryGetValue(v.Substring(0, under), out var underPrefix)) return underPrefix;
                return null;
            }

            public static LanguageRegistry Load()
            {
                string json = ReadJson();
                var root = JObject.Parse(json);
                string def = (string)root["default"] ?? German;
                string fb = (string)root["fallback"] ?? English;
                var list = new List<LanguageInfo>();
                foreach (JObject item in (JArray)root["languages"])
                {
                    list.Add(new LanguageInfo(
                        (string)item["code"],
                        item["aliases"]?.Select(t => (string)t).ToArray(),
                        (string)item["culture"],
                        (string)item["displayName"],
                        (string)item["promptName"],
                        (string)item["promptAdjective"],
                        (string)item["promptNumbers"],
                        (string)item["elevenLabsCode"],
                        (string)item["speechCode"],
                        item["lowerableStarts"]?.Select(t => (string)t).ToArray()
                    ));
                }
                return new LanguageRegistry(def, fb, list);
            }

            private static string ReadJson()
            {
                try
                {
                    string disk = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "languages.json");
                    if (DataFiles.IsolatedRoot == null && File.Exists(disk))
                        return File.ReadAllText(disk);
                }
                catch (Exception) { }
                using (var stream = typeof(RadioLanguage).Assembly.GetManifestResourceStream("RRCA.languages.json"))
                using (var reader = new StreamReader(stream))
                    return reader.ReadToEnd();
            }
        }
    }
}
