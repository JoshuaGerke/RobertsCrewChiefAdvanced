using System;
using CrewChiefV4.GameState;
using System.Text.RegularExpressions;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Rob 24.11.: Die Funkstufen (Ruhig, Normal, Mehr, Viel mehr) sind entfernt. „Das bringt ihn nur durcheinander“: Die Crew funkt
    /// immer nach ihrer eigenen Lage-Logik (Renndauer, Spannung, Zweikampf, Ereignisse). Die alten Befehle werden noch erkannt,
    /// damit die Crew ehrlich sagt, dass sich nichts ändert, statt dass das Sprachmodell eine Umstellung bestätigt.
    /// Fragen („Gibt es mehr Infos?“) zählen nicht.
    /// </summary>
    internal static class RadioAmountCommand
    {
        private const string Lead = @"^(?:(?:ben|mik|crew|team|jungs|leute|guys|chicos|equipo|ok|okay|so|jetzt|ab jetzt|bitte|please|por favor|ich moechte|ich will|ich haette gerne?|i want|i.?d like|quiero)[, ]+)*";
        private const string Tail = @"(?:[, ]+(?:bitte|please|por favor|danke|thanks|gracias|jetzt|now|ahora|ab jetzt|from now on))*$";

        private static readonly Regex MuchMore = new Regex(Lead +
            @"(?:viel mehr (?:infos?|informationen|funk|daten)|noch (?:viel )?mehr (?:infos?|informationen|funk)|alle infos|alle informationen|" +
            @"volle (?:infos?|informationen)(?:,? (?:insbesondere|vor allem|besonders) [a-z ]+)?|wieder (?:volle|alle) (?:infos?|informationen)|volles programm|wieder alles|alles wieder|" +
            @"full (?:info|information|radio)|all (?:the )?information|everything|" +
            @"toda la (?:info|informacion)|informacion completa|todo|" +
            @"(?:much|lots|a lot) more (?:info|information|radio|data)|all the info|" +
            @"mucha mas (?:info|informacion)|muchas mas infos?|mucho mas (?:radio|datos|info))" + Tail);
        private static readonly Regex More = new Regex(Lead +
            @"(?:mehr (?:infos?|informationen|funk|daten)|gib mir mehr infos?|more (?:info|information|radio|data)|give me more info|" +
            @"mas (?:info|infos|informacion|radio|datos)|dame mas info)" + Tail);
        private static readonly Regex Quiet = new Regex(Lead +
            @"(?:ruhe|ruhig|funkruhe|seid (?:mal )?ruhig|sei (?:mal )?ruhig|" +
            @"quiet|be quiet|keep quiet|radio silence|" +
            @"silencio|callaos|calla)" + Tail);
        /// <summary>LMU Sebring 23.11.: „Weniger Infos bitte“ aus „Viel mehr Infos“ schaltete ganz auf Ruhig. „Weniger“ ist eine Stufe weniger.</summary>
        private static readonly Regex Less = new Regex(Lead +
            @"(?:weniger (?:infos?|informationen|funk|daten)|etwas weniger|less (?:info|information|radio|data)|a bit less|" +
            @"menos (?:info|infos|informacion|radio|datos))" + Tail);
        /// <summary>Der frühere Funkwunsch „Routineberichte seltener/häufiger/normal“ war ebenfalls eine Funkstufe.</summary>
        private static readonly Regex Routine = new Regex(Lead +
            @"(?:(?:melde(?: mir)? )?(?:routinefunk|routineberichte|routine) (?:bitte )?(?:seltener|haeufiger|oefter|normal)(?: hoeren)?|" +
            @"(?:mehr|weniger) routine(?:funk|berichte)?|(?:more|less|fewer) routine (?:reports|calls)|(?:mas|menos) informes de rutina)" + Tail);
        private static readonly Regex Normal = new Regex(Lead +
            @"(?:(?:funk|infos?|funkmenge|radio) (?:wieder )?normal|(?:funk|infos?|informationen|ansagen) wieder (?:an|ein)|wieder (?:infos?|informationen|ansagen|funk)|" +
            @"(?:radio|info) back on|(?:wieder )?normal(?:er)? funk|zurueck auf normal|wieder normal|normal|" +
            @"(?:radio|info) (?:back )?(?:to )?normal|back to normal|normal radio|" +
            @"radio normal|vuelve a normal|otra vez normal|volvemos a lo normal)" + Tail);

        /// <summary>Ein alter Funkstufen-Befehl („Ruhe bitte“, „mehr Infos“, „viel mehr Infos“, „weniger Infos“, „Funk normal“).</summary>
        internal static bool IsAmountWish(string text)
        {
            string raw = (text ?? "").Trim();
            if (raw.Length == 0 || raw.Length > 80 || raw.EndsWith("?")) return false;
            string n = DriverRadioPreferences.Normalize(raw).Replace("é", "e").Replace("í", "i").Replace("ó", "o").Replace("ú", "u").Replace("ñ", "n");
            n = Regex.Replace(n, @"[!.,;:]+", ",").Trim(',', ' ');
            n = Regex.Replace(n, @"\s*,\s*", ", ");
            return MuchMore.IsMatch(n) || More.IsMatch(n) || Quiet.IsMatch(n) || Less.IsMatch(n) || Normal.IsMatch(n) || Routine.IsMatch(n);
        }

        /// <summary>Kurze, ehrliche Antwort: Es gibt keine Stufen mehr, die Crew entscheidet nach Lage. Vier Formulierungen.</summary>
        internal static string NoLevelsReply(int variant) => AiRadioSchedule.Of(variant,
            RadioLanguage.Get("radio_amount_command.copy_we_always_call_it_as"),
            RadioLanguage.Get("radio_amount_command.got_it_there_s_no_radio"),
            RadioLanguage.Get("radio_amount_command.okay_you_get_everything_important_the"),
            RadioLanguage.Get("radio_amount_command.copy_ahead_behind_and_anything_that"));
    }
    /// <summary>
    /// Rob 23.11.: „Spotter aus“ / „Spotter ein“. Abgeschaltet werden nur die Nahbereichsansagen (links, rechts, Auto daneben,
    /// frei). Gelb, Unfälle, langsame oder stehende Autos, Safety Car und FCY bleiben immer an – sie laufen nicht über den
    /// Spotter, sondern über die Rennleitung und Saras Gefahrenmeldungen. Gilt bis „Spotter ein“ oder zum nächsten Start.
    /// </summary>
    internal static class SpotterCommand
    {
        private static readonly Regex Off = new Regex(@"^(?:(?:sara|ok|okay|bitte|please|por favor)[, ]+)*(?:spotter (?:aus|ausschalten|off|apagado|desactivado|desligado|desativado|fuera)|" +
            @"(?:schalte?|mach) (?:den )?spotter aus|kein spotter|no spotter|turn (?:the )?spotter off|switch (?:the )?spotter off|" +
            @"(?:desactiva|apaga|quita) (?:el )?spotter|sin spotter|(?:desliga|desligar|desativa|desativar) (?:o )?spotter|sem spotter)(?:[, ]+(?:bitte|please|por favor|danke|thanks|gracias|obrigado))*$");
        private static readonly Regex On = new Regex(@"^(?:(?:sara|ok|okay|bitte|please|por favor)[, ]+)*(?:spotter (?:ein|an|einschalten|on|encendido|activo|activado|ligado|ativado)|" +
            @"(?:schalte?|mach) (?:den )?spotter (?:ein|an)|spotter wieder (?:ein|an)|turn (?:the )?spotter (?:back )?on|switch (?:the )?spotter (?:back )?on|spotter back on|" +
            @"(?:activa|enciende|pon) (?:el )?spotter|(?:liga|ligar|ativa|ativar) (?:o )?spotter)(?:[, ]+(?:bitte|please|por favor|danke|thanks|gracias|obrigado))*$");

        /// <summary>
        /// Wirkt sofort und bleibt bis zum Neustart von Crew Chief, auch beim Wechsel Training → Qualifying → Rennen und im
        /// Spottermodus Realistisch. Der Spielzyklus startet oder stoppt den Spotter beim nächsten Takt.
        /// </summary>
        internal static void Apply(bool on)
        {
            GlobalBehaviourSettings.driverSpotterChoice = on;
            GlobalBehaviourSettings.spotterEnabled = on;
            Console.WriteLine("RRCA Spotter: per Funk " + (on ? "eingeschaltet" : "ausgeschaltet"));
        }

        /// <summary>
        /// Rob 01.12. (Watkins Glen): „Einzig und allein die Spotter-Funktion sollte ausgehen!“ „Spotter aus“ schaltet nur links,
        /// rechts, Auto daneben und frei ab. Verkehrsmeldungen (schneller Wagen von hinten, andere Klasse, Überrundungen), Gefahren,
        /// Gelb, Safety Car und alle Rennereignisse laufen unverändert weiter (ersetzt die 0.43-A4-Regel, die auch Verkehr abschaltete).
        /// </summary>
        internal static bool OrdinaryTrafficOn() => true;

        /// <summary>true = Spotter ein, false = aus, null = kein Spotterbefehl.</summary>
        internal static bool? Parse(string text)
        {
            string raw = (text ?? "").Trim();
            if (raw.Length == 0 || raw.Length > 60 || raw.EndsWith("?")) return null;
            string n = DriverRadioPreferences.Normalize(raw).Replace("é", "e").Replace("í", "i").Replace("ó", "o");
            n = Regex.Replace(n, @"[!.,;:]+", ",").Trim(',', ' ');
            n = Regex.Replace(n, @"\s*,\s*", ", ");
            if (Off.IsMatch(n)) return false;
            if (On.IsMatch(n)) return true;
            return null;
        }

        /// <summary>Kurze Bestätigung, fünf Formulierungen je Richtung.</summary>
        internal static string Reply(bool on, int variant) => on
            ? AiRadioSchedule.Of(variant,
                RadioLanguage.Get("radio_amount_command.spotter_back_on_i_ll_call"),
                RadioLanguage.Get("radio_amount_command.copy_i_m_spotting_again"),
                RadioLanguage.Get("radio_amount_command.okay_spotter_on_i_ve_got"),
                RadioLanguage.Get("radio_amount_command.got_it_left_right_and_clear"),
                RadioLanguage.Get("radio_amount_command.spotter_running_again_i_m_with"))
            : AiRadioSchedule.Of(variant,
                RadioLanguage.Get("radio_amount_command.spotter_off_i_ll_still_call"),
                RadioLanguage.Get("radio_amount_command.copy_no_more_left_and_right"),
                RadioLanguage.Get("radio_amount_command.okay_left_and_right_are_off"),
                RadioLanguage.Get("radio_amount_command.got_it_i_ll_stay_off"),
                RadioLanguage.Get("radio_amount_command.spotter_off_i_m_still_here"));
    }
}
