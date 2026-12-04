using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Spottermodus Normal / Realistisch. Rob 04.12.2026 (RaceRoom, Sara blieb stumm): „Sie darf aber nicht stumm bleiben, dafür gibt
    /// es doch den Schalter Standard oder Realistisch.“ Der Schalter ändert nur Art und Umfang der Seitenansagen, er schaltet Sara
    /// nie ab. Aus geht der Spotter nur über die Einstellung „Spotter aktiv“ oder per Funk „Spotter aus“.
    /// Normal: „links“ / „rechts“, „noch da“ alle paar Sekunden, solange das Auto daneben bleibt, dann „frei“.
    /// Realistisch (Rundstrecke): knapp wie ein echter Spotter auf der Rundstrecke: „links“ / „rechts“ beim Überlappen und „frei“,
    /// ohne wiederholtes „noch da“. Auf Ovalen gilt in beiden Modi die volle Ovalansage.
    /// </summary>
    internal static class SpotterMode
    {
        /// <summary>
        /// Spotter beim Sitzungsstart: auf Ovalen immer an (wie bei Crew Chief), auf Rundstrecken so wie in den Einstellungen –
        /// unabhängig vom Spottermodus.
        /// </summary>
        internal static bool EnabledAtSessionStart(bool enabledInSettings, bool oval) => oval || enabledInSettings;

        /// <summary>„Noch da“ wiederholen, solange ein Auto neben Rob bleibt? Nicht im Modus Realistisch auf Rundstrecken.</summary>
        internal static bool RepeatStillThere(bool realistic, bool oval) => oval || !realistic;

        /// <summary>
        /// Umschalten im Cockpit (RRCA-Oberfläche). Gilt sofort; eine neue Wahl ersetzt ein früheres „Spotter ein/aus“ per Funk.
        /// Sara bleibt in beiden Modi an, sofern der Spotter in den Einstellungen aktiv ist.
        /// </summary>
        internal static void Switch(bool realistic)
        {
            GlobalBehaviourSettings.realisticMode = realistic;
            GlobalBehaviourSettings.driverSpotterChoice = null;
            GlobalBehaviourSettings.spotterEnabled = EnabledAtSessionStart(GlobalBehaviourSettings.spotterEnabledInitialState,
                GlobalBehaviourSettings.useOvalLogic);
            Console.WriteLine("RRCA Spotter: Spottermodus " + (realistic ? "Realistisch" : "Normal") + ", enabled=" +
                GlobalBehaviourSettings.spotterEnabled);
        }
    }
}
