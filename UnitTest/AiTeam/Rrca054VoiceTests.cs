using System;
using CrewChiefV4.AiTeam;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// 0.54, Paket E: natürlichere Ersatzstimme. Beleg vom 21.12.2026: 278 von 357 Funksprüchen kamen mit der Windows-Stimme, weil das
    /// ElevenLabs-Guthaben leer war. Jetzt spricht zuerst die eingestellte OpenRouter-Stimme.
    /// </summary>
    [TestFixture, Category("AiTeam")]
    public class Rrca054VoiceTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 21, 19, 43, 0, DateTimeKind.Utc);

        [Test]
        public void German_radio_uses_the_configured_voice_of_each_member()
        {
            var s = new AiTeamSettings();
            foreach (TeamMember m in new[] { TeamMember.Ben, TeamMember.Mik, TeamMember.Sara })
                Assert.AreEqual(s.VoiceFor(m), CloudVoiceStandIn.VoiceFor(s.TtsModel, s.VoiceFor(m), m, "de"));
            Assert.AreNotEqual(s.VoiceBen, s.VoiceMik); Assert.AreNotEqual(s.VoiceMik, s.VoiceSara);
        }

        [Test]
        public void English_and_spanish_radio_never_get_a_german_voice()
        {
            var s = new AiTeamSettings();
            Assert.AreEqual("en-US-Ethan:MAI-Voice-2.1-Flash", CloudVoiceStandIn.VoiceFor(s.TtsModel, s.VoiceBen, TeamMember.Ben, "en"));
            Assert.AreEqual("en-US-Olivia:MAI-Voice-2.1-Flash", CloudVoiceStandIn.VoiceFor(s.TtsModel, s.VoiceSara, TeamMember.Sara, "en"));
            Assert.AreEqual("es-MX-Grant:MAI-Voice-2.1-Flash", CloudVoiceStandIn.VoiceFor(s.TtsModel, s.VoiceMik, TeamMember.Mik, "es"));
            Assert.IsNull(CloudVoiceStandIn.VoiceFor(s.TtsModel, s.VoiceBen, TeamMember.Ben, "fr"), "keine passende Stimme: Windows spricht");
            Assert.AreEqual("Kore", CloudVoiceStandIn.VoiceFor("google/gemini-3.8-flash-tts", "Kore", TeamMember.Ben, "en"), "mehrsprachige Stimme bleibt");
            Assert.IsNull(CloudVoiceStandIn.VoiceFor(s.TtsModel, "", TeamMember.Ben, "de"));
        }

        [Test]
        public void One_slow_answer_is_no_outage_but_two_in_a_row_are()
        {
            var c = new CloudVoiceStandIn();
            Assert.IsTrue(c.Ready(T));
            c.Failed(0, T); Assert.IsTrue(c.Ready(T));
            c.Worked(); c.Failed(0, T); Assert.IsTrue(c.Ready(T), "dazwischen hat sie geantwortet");
            c.Failed(0, T); Assert.IsFalse(c.Ready(T.AddSeconds(30))); Assert.IsTrue(c.Ready(T.AddSeconds(61)));
        }

        [TestCase(401)] [TestCase(402)] [TestCase(404)]
        public void A_rejected_request_hands_over_to_windows_for_ten_minutes(int status)
        {
            var c = new CloudVoiceStandIn();
            c.Failed(status, T);
            Assert.IsFalse(c.Ready(T.AddMinutes(9))); Assert.IsTrue(c.Ready(T.AddMinutes(10)));
            c.Failed(status, T.AddMinutes(10)); c.Reset(); Assert.IsTrue(c.Ready(T.AddMinutes(10)), "neue Einstellungen: sofort wieder versuchen");
        }

        [Test]
        public void Rob_never_waits_long_for_the_stand_in()
        {
            Assert.LessOrEqual(CloudVoiceStandIn.Timeout("Platz verloren, jetzt sieben.").TotalSeconds, 3);
            Assert.LessOrEqual(CloudVoiceStandIn.Timeout(new string('x', 2000)).TotalSeconds, 7);
        }

        [Test]
        public void Stand_in_audio_has_its_own_cache_key_and_status_text()
        {
            var s = new AiTeamSettings { ElevenLabsVoiceBen = "abc" };
            Assert.AreNotEqual(CrewSpeechPolicy.CacheKey(s, TeamMember.Ben, "Grün!"), CloudVoiceStandIn.CacheKey(s, s.VoiceBen, "Grün!"));
            Assert.AreNotEqual(CloudVoiceStandIn.CacheKey(s, s.VoiceMik, "Grün!"), CloudVoiceStandIn.CacheKey(s, s.VoiceBen, "Grün!"));
            StringAssert.Contains("OpenRouter", CrewVoiceOutage.StatusText("quota_exhausted", true, true));
            StringAssert.Contains("Windows-Stimme", CrewVoiceOutage.StatusText("quota_exhausted", true));
        }
    }
}
