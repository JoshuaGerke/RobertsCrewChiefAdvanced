using System;
using System.IO;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    public enum RadioOutputMode { Normal = 0, ClassicWithAiQuestions = 1, QuestionsOnly = 2 }

    /// <summary>Output policy only: telemetry and the driver's question button remain active in every mode.</summary>
    public static class RadioOutput
    {
        private static readonly object sync = new object();
        private static int mode = Load();
        private static int generation;
        public static event Action Changed;
        public static RadioOutputMode Mode => (RadioOutputMode)Volatile.Read(ref mode);
        public static int Generation => Volatile.Read(ref generation);
        public static bool AutomaticAi => Mode == RadioOutputMode.Normal;
        public static bool AllowAi(bool driverReply) => driverReply || AutomaticAi;
        public static bool AllowNative => Mode != RadioOutputMode.QuestionsOnly;
        public static string Description => Mode == RadioOutputMode.Normal ? "Normaler Funk" :
            Mode == RadioOutputMode.ClassicWithAiQuestions ? "Klassischer Crew Chief + KI nur auf Nachfrage" : "Nur Antworten auf Nachfrage";
        public static string Confirmation(RadioOutputMode value) => value == RadioOutputMode.Normal
            ? RadioLanguage.T("Normaler Funk.", "Normal radio.", "Radio normal.")
            : value == RadioOutputMode.ClassicWithAiQuestions
                ? RadioLanguage.T("Klassischer Funk. KI nur auf Nachfrage.", "Classic radio. AI only when asked.", "Radio clásico. IA solo si preguntas.")
                : RadioLanguage.T("Nur Antworten auf Nachfrage.", "Answers only when asked.", "Solo respuestas cuando preguntes.");
        private static string FilePath => Path.Combine(DataFiles.BaseFolder, "AiTeam", "radio-output-mode.json");

        private static int Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return 0;
                int value = (int)JObject.Parse(File.ReadAllText(FilePath))["mode"];
                return value >= 0 && value <= 2 ? value : 0;
            }
            catch (Exception e) { Console.WriteLine("[KI-Team] Funkmodus nicht geladen: " + e.Message); return 0; }
        }

        public static void Cycle() => Set((RadioOutputMode)(((int)Mode + 1) % 3));
        public static void Set(RadioOutputMode value)
        {
            if (!Enum.IsDefined(typeof(RadioOutputMode), value)) throw new ArgumentOutOfRangeException(nameof(value));
            lock (sync)
            {
                if (Mode == value) return;
                Volatile.Write(ref mode, (int)value);
                Interlocked.Increment(ref generation);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.WriteAllText(FilePath, new JObject { ["mode"] = (int)value }.ToString());
                }
                catch (Exception e) { Console.WriteLine("[KI-Team] Funkmodus gilt nur bis zum Neustart: " + e.Message); }
            }
            Console.WriteLine("[KI-Team] Funkmodus: " + Description);
            Changed?.Invoke();
        }
    }
}
