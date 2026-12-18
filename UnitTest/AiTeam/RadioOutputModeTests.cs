using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using CrewChiefV4;
using CrewChiefV4.AiTeam;
using CrewChiefV4.Audio;
using CrewChiefV4.GameState;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    [TestFixture, Category("AiTeam"), NonParallelizable]
    public class RadioOutputModeTests
    {
        private RadioOutputMode savedMode;
        private string savedLanguage, modePath;
        private byte[] savedFile;
        private AiTeamService service;
        private bool savedEnabled;

        [SetUp]
        public void SetUp()
        {
            if (string.IsNullOrEmpty(DataFiles.IsolatedRoot)) Assert.Ignore("Set RCCA_DATA_ROOT to an isolated test directory.");
            if (CrewChiefV4.CrewChief.Debug == null) CrewChiefV4.CrewChief.Debug = new Debugging();
            DataFiles.MakeFolders();
            service = AiTeamService.Instance;
            savedEnabled = service.Settings.Enabled;
            service.Settings.Enabled = false; // Mode tests must never request TTS or play confirmations.
            savedMode = RadioOutput.Mode;
            savedLanguage = RadioLanguage.Current;
            modePath = Path.Combine(DataFiles.BaseFolder, "AiTeam", "radio-output-mode.json");
            Assert.That(Path.GetFullPath(modePath), Does.StartWith(Path.GetFullPath(DataFiles.IsolatedRoot) + Path.DirectorySeparatorChar));
            savedFile = File.Exists(modePath) ? File.ReadAllBytes(modePath) : null;
        }

        [TearDown]
        public void TearDown()
        {
            if (service == null) return;
            RadioOutput.Set(savedMode);
            RadioLanguage.Current = savedLanguage;
            if (savedFile == null) File.Delete(modePath); else File.WriteAllBytes(modePath, savedFile);
            service.Settings.Enabled = savedEnabled;
            typeof(AiTeamService).GetMethod("ConfigureNativeRadio", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(service, null);
        }

        [TestCase(RadioOutputMode.Normal, true, true)]
        [TestCase(RadioOutputMode.ClassicWithAiQuestions, false, true)]
        [TestCase(RadioOutputMode.QuestionsOnly, false, false)]
        public void Output_policy_always_retains_explicit_answers(RadioOutputMode mode, bool automaticAi, bool native)
        {
            RadioOutput.Set(mode);
            Assert.That(RadioOutput.AllowAi(false), Is.EqualTo(automaticAi));
            Assert.That(RadioOutput.AllowAi(true), Is.True);
            Assert.That(RadioOutput.AllowNative, Is.EqualTo(native));
        }

        [Test]
        public void Automatic_urgent_ai_is_not_mistaken_for_a_driver_answer()
        {
            var automatic = AiAudioStore.Put(SilentWav(), "automatic warning", driverReply: false);
            var answer = AiAudioStore.Put(SilentWav(), "driver answer", driverReply: true);
            try
            {
                RadioOutput.Set(RadioOutputMode.QuestionsOnly);
                Assert.That(Allows("COMPOUND_ai_team_reply_" + automatic), Is.False);
                Assert.That(Allows("COMPOUND_ai_team_reply_" + answer), Is.True);
                Assert.That(Allows("fuel/fuel_low"), Is.False);
                RadioOutput.Set(RadioOutputMode.ClassicWithAiQuestions);
                Assert.That(Allows("COMPOUND_ai_team_reply_" + automatic), Is.False);
                Assert.That(Allows("COMPOUND_ai_team_reply_" + answer), Is.True);
                Assert.That(Allows("fuel/fuel_low"), Is.True);
            }
            finally { AiAudioStore.Remove(automatic); AiAudioStore.Remove(answer); }
        }

        [Test]
        public void Only_an_actual_mode_change_invalidates_inflight_automatic_speech()
        {
            RadioOutput.Set(RadioOutputMode.Normal);
            int before = RadioOutput.Generation;
            RadioOutput.Set(RadioOutputMode.Normal);
            Assert.That(RadioOutput.Generation, Is.EqualTo(before));
            RadioOutput.Set(RadioOutputMode.QuestionsOnly);
            Assert.That(RadioOutput.Generation, Is.Not.EqualTo(before));
            Assert.Throws<ArgumentOutOfRangeException>(() => RadioOutput.Set((RadioOutputMode)99));
            Assert.That(RadioOutput.Mode, Is.EqualTo(RadioOutputMode.QuestionsOnly));
            RadioOutput.Cycle();
            Assert.That(RadioOutput.Mode, Is.EqualTo(RadioOutputMode.Normal));
        }

        [TestCase(RadioOutputMode.Normal)]
        [TestCase(RadioOutputMode.ClassicWithAiQuestions)]
        [TestCase(RadioOutputMode.QuestionsOnly)]
        public void Selection_is_saved_and_can_be_loaded(RadioOutputMode mode)
        {
            RadioOutput.Set((RadioOutputMode)(((int)mode + 1) % 3));
            RadioOutput.Set(mode);
            var load = typeof(RadioOutput).GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That((int)load.Invoke(null, null), Is.EqualTo((int)mode));
        }

        [TestCase("de", RadioOutputMode.Normal, "Normaler Funk.")]
        [TestCase("de", RadioOutputMode.ClassicWithAiQuestions, "Klassischer Funk. KI nur auf Nachfrage.")]
        [TestCase("de", RadioOutputMode.QuestionsOnly, "Nur Antworten auf Nachfrage.")]
        [TestCase("en", RadioOutputMode.Normal, "Normal radio.")]
        [TestCase("en", RadioOutputMode.ClassicWithAiQuestions, "Classic radio. AI only when asked.")]
        [TestCase("en", RadioOutputMode.QuestionsOnly, "Answers only when asked.")]
        [TestCase("es", RadioOutputMode.Normal, "Radio normal.")]
        [TestCase("es", RadioOutputMode.ClassicWithAiQuestions, "Radio clásico. IA solo si preguntas.")]
        [TestCase("es", RadioOutputMode.QuestionsOnly, "Solo respuestas cuando preguntes.")]
        public void Confirmation_follows_radio_language(string language, RadioOutputMode mode, string expected)
        {
            RadioLanguage.Current = language;
            Assert.That(RadioOutput.Confirmation(mode), Is.EqualTo(expected));
        }

        [Test]
        public void Three_quiet_laps_must_not_become_a_new_first_fuel_lap_when_radio_resumes()
        {
            RadioOutput.Set(RadioOutputMode.ClassicWithAiQuestions);
            var observer = new SessionLapObserver();
            var now = DateTime.UtcNow;
            observer.Observe(State(0), null, now, true);
            for (int lap = 1; lap <= 3; lap++)
            {
                var state = State(lap);
                observer.Observe(state, Lap(lap), now.AddSeconds(lap * 90), true);
                for (int i = 0; i < 50 && observer.Take(state, now.AddSeconds(lap * 90 + 5), false) != null; i++) { }
            }
            Assert.That((bool)typeof(SessionLapObserver).GetField("firstFuelOffered", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(observer), Is.True);
            RadioOutput.Set(RadioOutputMode.Normal);
            var fourth = State(4);
            observer.Observe(fourth, Lap(4), now.AddSeconds(360), true);
            for (int i = 0; i < 50; i++)
            {
                var call = observer.Take(fourth, now.AddSeconds(365), false);
                if (call == null) break;
                Assert.That(call.Topic, Is.Not.EqualTo("first-lap-fuel"));
            }
        }

        private static bool Allows(string name)
        {
            var message = (QueuedMessage)FormatterServices.GetUninitializedObject(typeof(QueuedMessage));
            message.messageName = name;
            return (bool)typeof(AudioPlayer).GetMethod("RadioAllows", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { message });
        }

        private static LapRecord Lap(int lap) => new LapRecord { LapNumber = lap, LapTime = 90, Valid = true, FuelUsed = 3 };
        private static GameStateData State(int lap)
        {
            var state = new GameStateData(1);
            state.SessionData.SessionId = 41;
            state.SessionData.SessionType = SessionType.Practice;
            state.SessionData.SessionPhase = SessionPhase.Green;
            state.SessionData.CompletedLaps = lap;
            state.SessionData.SessionRunningTime = lap * 90;
            state.SessionData.CurrentLapIsValid = true;
            state.carClass = new CarData.CarClass();
            state.PositionAndMotionData.CarSpeed = 40;
            state.FuelData.FuelUseActive = true;
            state.FuelData.FuelLeft = 50 - lap * 3;
            return state;
        }

        private static byte[] SilentWav()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(38);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
                writer.Write((short)1); writer.Write((short)1); writer.Write(24000); writer.Write(48000);
                writer.Write((short)2); writer.Write((short)16);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(2); writer.Write((short)0);
                return stream.ToArray();
            }
        }
    }
}
