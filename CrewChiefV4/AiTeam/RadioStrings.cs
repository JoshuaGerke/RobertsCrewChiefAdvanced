using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Keyed string and phrase-array catalog loaded from Lang/&lt;code&gt;.json (embedded resource or disk override).
    /// Falls back to the registry's fallback language (e.g. "en") and default language ("de") for missing keys.
    /// </summary>
    public sealed class RadioStrings
    {
        private const int MaxFileBytes = 512 * 1024;
        private static readonly ConcurrentDictionary<string, RadioStrings> Cache =
            new ConcurrentDictionary<string, RadioStrings>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, string> strings;
        private readonly Dictionary<string, string[]> arrays;

        private RadioStrings(Dictionary<string, string> strings, Dictionary<string, string[]> arrays)
        {
            this.strings = strings;
            this.arrays = arrays;
        }

        public static RadioStrings For(string language)
        {
            string code = string.IsNullOrWhiteSpace(language) ? RadioLanguage.DefaultCode : language.Trim().ToLowerInvariant();
            return Cache.GetOrAdd(code, Load);
        }

        public static void Reload() => Cache.Clear();

        public string TryGet(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            return strings.TryGetValue(key, out string value) ? value : null;
        }

        public string[] TryGetArray(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            return arrays.TryGetValue(key, out string[] value) ? value : null;
        }

        internal IEnumerable<string> StringKeys => strings.Keys;
        internal IEnumerable<string> ArrayKeys => arrays.Keys;

        public static string Get(string key)
        {
            foreach (string code in FallbackChain(RadioLanguage.Current))
            {
                string value = For(code).TryGet(key);
                if (value != null) return value;
            }
            return key ?? "";
        }

        public static string Format(string key, params object[] args)
        {
            string template = Get(key);
            if (args == null || args.Length == 0) return template;
            return string.Format(RadioLanguage.Culture, template, args);
        }

        public static string[] Pick(string key)
        {
            foreach (string code in FallbackChain(RadioLanguage.Current))
            {
                string[] value = For(code).TryGetArray(key);
                if (value != null && value.Length > 0) return value;
            }
            return new[] { key ?? "" };
        }

        private static IEnumerable<string> FallbackChain(string current)
        {
            if (!string.IsNullOrEmpty(current)) yield return current;
            string fallback = RadioLanguage.FallbackCode;
            if (!string.IsNullOrEmpty(fallback) && !string.Equals(fallback, current, StringComparison.OrdinalIgnoreCase))
                yield return fallback;
            string def = RadioLanguage.DefaultCode;
            if (!string.IsNullOrEmpty(def) &&
                !string.Equals(def, current, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(def, fallback, StringComparison.OrdinalIgnoreCase))
                yield return def;
        }

        private static RadioStrings Load(string code)
        {
            var strings = new Dictionary<string, string>(StringComparer.Ordinal);
            var arrays = new Dictionary<string, string[]>(StringComparer.Ordinal);

            try
            {
                using (var stream = typeof(RadioStrings).Assembly.GetManifestResourceStream("RRCA.Lang." + code + ".json"))
                {
                    if (stream != null)
                        using (var reader = new StreamReader(stream))
                            Merge(reader, strings, arrays);
                }
            }
            catch (Exception) { }

            try
            {
                string diskPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Lang", code + ".json");
                if (DataFiles.IsolatedRoot == null && File.Exists(diskPath))
                {
                    using (var file = new FileStream(diskPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (file.Length <= MaxFileBytes)
                            using (var reader = new StreamReader(file))
                                Merge(reader, strings, arrays);
                    }
                }
            }
            catch (Exception) { }

            return new RadioStrings(strings, arrays);
        }

        private static void Merge(TextReader reader, Dictionary<string, string> strings, Dictionary<string, string[]> arrays)
        {
            using (var json = new JsonTextReader(reader) { MaxDepth = 8, DateParseHandling = DateParseHandling.None })
            {
                var data = JObject.Load(json);
                var entries = data["strings"] as JObject ?? data;
                foreach (var prop in entries.Properties())
                {
                    if (prop.Name == "version" || prop.Name == "language") continue;
                    if (prop.Value.Type == JTokenType.String)
                    {
                        strings[prop.Name] = (string)prop.Value;
                    }
                    else if (prop.Value is JArray arr)
                    {
                        var items = arr.Where(t => t.Type == JTokenType.String).Select(t => (string)t).ToArray();
                        if (items.Length > 0) arrays[prop.Name] = items;
                    }
                }
            }
        }
    }
}
