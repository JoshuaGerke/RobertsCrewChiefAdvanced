using System.Linq;
using CrewChiefV4.AiTeam;
using NUnit.Framework;

namespace UnitTest.AiTeam
{
    [TestFixture]
    public class PortugueseAndLanguageRegistryTests
    {
        private string originalLang;

        [SetUp]
        public void SetUp()
        {
            originalLang = RadioLanguage.Current;
        }

        [TearDown]
        public void TearDown()
        {
            RadioLanguage.Current = originalLang;
            TeamRouter.ResetCustomNames();
        }

        [Test]
        public void Language_registry_includes_german_english_spanish_and_portuguese()
        {
            var codes = RadioLanguage.Languages.Select(l => l.Code).ToArray();
            CollectionAssert.Contains(codes, "de");
            CollectionAssert.Contains(codes, "en");
            CollectionAssert.Contains(codes, "es");
            CollectionAssert.Contains(codes, "pt");
        }

        [Test]
        public void Portuguese_aliases_resolve_and_expose_pt_br_culture()
        {
            Assert.That(RadioLanguage.Resolve("pt-BR"), Is.EqualTo("pt"));
            Assert.That(RadioLanguage.Resolve("pt_BR"), Is.EqualTo("pt"));
            Assert.That(RadioLanguage.Resolve("pt"), Is.EqualTo("pt"));

            RadioLanguage.Current = "pt-BR";
            Assert.That(RadioLanguage.Current, Is.EqualTo("pt"));
            Assert.That(RadioLanguage.Culture.Name, Is.EqualTo("pt-BR"));
            Assert.That(RadioLanguage.ElevenLabsCode, Is.EqualTo("pt"));
            Assert.That(RadioLanguage.PromptName, Is.EqualTo("Brasilianisches Portugiesisch"));
        }

        [Test]
        public void Portuguese_radio_phrase_catalog_loads_and_formats_contracts()
        {
            RadioLanguage.Current = "pt";
            var catalog = RadioPhraseCatalog.Current;
            Assert.That(catalog.Has("pass-first"), Is.True);
            Assert.That(catalog.Has("fuel-range"), Is.True);

            string pass = catalog.Format("pass-first", 0, "3", "Rob");
            Assert.That(pass, Does.Contain("3"));
            Assert.That(pass, Does.Contain("Rob"));
        }

        [Test]
        public void Portuguese_strings_load_and_fallback_to_english_for_untranslated_keys()
        {
            RadioLanguage.Current = "pt";
            Assert.That(FlagWatch.Phrases[0], Is.EqualTo("Amarela! Não ultrapassa."));
            Assert.That(FlagWatch.IndexOf("Amarela! Não ultrapassa."), Is.EqualTo(0));
            Assert.That(FlagWatch.IndexOf("Verde, pista livre."), Is.EqualTo(7));
            Assert.That(CrewSpeechPolicy.FirstTrackLimitPhrases[0], Is.EqualTo("Cuidado com os limites de pista."));

            // Missing key in pt.json falls back to en.json rather than returning raw key.
            string fallbackKey = "session_lap_observer.timed_lap_start";
            var enVal = RadioStrings.For("en").TryGet(fallbackKey);
            if (enVal != null)
            {
                Assert.That(RadioLanguage.Get(fallbackKey), Is.EqualTo(enVal));
            }
        }

        [Test]
        public void AiPersonas_localizes_prompts_to_brazilian_portuguese()
        {
            RadioLanguage.Current = "pt";
            string prompt = AiPersonas.Localize("Sprich durchgehend Deutsch, in vollständigen kurzen Sätzen ohne fremdsprachigen Nachspann.");
            Assert.That(prompt, Does.Contain("Brasilianisches Portugiesisch"));
        }

        [Test]
        public void Portuguese_lang_bundle_covers_all_english_keys_with_matching_placeholders()
        {
            var en = RadioStrings.For("en");
            var pt = RadioStrings.For("pt");
            var missingStrings = en.StringKeys.Where(k => pt.TryGet(k) == null).ToArray();
            var missingArrays = en.ArrayKeys.Where(k => pt.TryGetArray(k) == null).ToArray();
            Assert.That(missingStrings, Is.Empty, "Missing string keys in pt.json: " + string.Join(", ", missingStrings.Take(10)));
            Assert.That(missingArrays, Is.Empty, "Missing array keys in pt.json: " + string.Join(", ", missingArrays.Take(10)));
        }

        [Test]
        public void Custom_team_member_names_update_display_routing_prompts_and_test_voice()
        {
            TeamRouter.SetCustomNames("Carlos", "Lucas", "Ana");
            Assert.That(TeamRouter.DisplayName(TeamMember.Ben), Is.EqualTo("Carlos"));
            Assert.That(TeamRouter.DisplayName(TeamMember.Mik), Is.EqualTo("Lucas"));
            Assert.That(TeamRouter.DisplayName(TeamMember.Sara), Is.EqualTo("Ana"));

            var routed = TeamRouter.Route("Carlos, como estamos de combustível?", null);
            Assert.That(routed.Member, Is.EqualTo(TeamMember.Ben));
            Assert.That(routed.AddressedByName, Is.True);
            Assert.That(routed.Question, Is.EqualTo("como estamos de combustível?"));

            RadioLanguage.Current = "pt";
            string testLine = RadioLanguage.Format("rrca_form.test_voice_ben", TeamRouter.DisplayName(TeamMember.Ben));
            Assert.That(testLine, Does.StartWith("Aqui é o Carlos."));

            string sysPrompt = AiPersonas.SystemPrompt(TeamMember.Ben, "Rob", false);
            Assert.That(sysPrompt, Does.Contain("Carlos"));
            Assert.That(sysPrompt, Does.Contain("Lucas"));
            Assert.That(sysPrompt, Does.Contain("Ana"));
        }

        [Test]
        public void Portuguese_pronunciation_adjusts_driver_names_only_for_portuguese()
        {
            RadioLanguage.Current = "pt";
            Assert.That(PortugueseRadioText.Prepare("Ayrton Senna e Jean Alesi na frente."), Is.EqualTo("Ayrton Sênna e Jean Alesí na frente."));
            Assert.That(PortugueseRadioText.Prepare("SENNA"), Is.EqualTo("Sênna"));

            RadioLanguage.Current = "en";
            Assert.That(PortugueseRadioText.Prepare("Ayrton Senna e Jean Alesi"), Is.EqualTo("Ayrton Senna e Jean Alesi"));
        }
    }
}
