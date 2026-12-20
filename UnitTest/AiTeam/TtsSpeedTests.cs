using System;
using CrewChiefV4.AiTeam;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    [TestFixture, Category("AiTeam")]
    public class TtsSpeedTests
    {
        private static byte[] Tone(int samples)
        {
            var pcm = new byte[samples * 2];
            for (int i = 0; i < samples; i++)
            {
                short v = (short)(8000 * Math.Sin(2 * Math.PI * 220 * i / 24000.0));
                pcm[i * 2] = (byte)(v & 0xFF);
                pcm[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
            }
            return pcm;
        }

        [Test]
        public void Speed_one_keeps_audio_and_cache_key_unchanged()
        {
            var pcm = Tone(24000);
            Assert.AreSame(pcm, AiAudio.TimeStretchPcm(pcm, 24000, 1.0));

            var s = new AiTeamSettings();
            Assert.AreEqual("", CrewSpeechPolicy.SpeedKey(s));
            StringAssert.DoesNotContain("speed=", CrewSpeechPolicy.CacheKey(s, TeamMember.Ben, "Box this lap."));
            s.TtsSpeed = 1.2;
            StringAssert.Contains("|speed=1.20", CrewSpeechPolicy.CacheKey(s, TeamMember.Ben, "Box this lap."));
        }

        [TestCase(1.5)]
        [TestCase(0.8)]
        public void Time_stretch_changes_length_by_the_speed_factor(double speed)
        {
            var pcm = Tone(48000);
            var stretched = AiAudio.TimeStretchPcm(pcm, 24000, speed);
            double expected = 48000 / speed;
            Assert.AreEqual(expected, stretched.Length / 2, expected * 0.05);
        }
    }
}
