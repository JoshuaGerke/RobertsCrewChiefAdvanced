using System;
using System.Collections.Generic;
using System.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// 0.54: Reifen- und Bremstemperaturen, die Crew Chief erkennt und Mik spricht. Am 21.12.2026 kamen 19 Ansagen aus sechs festen Sätzen
    /// („Bremsen noch kalt.“ siebenmal). Jeder Zustand hat jetzt acht Fassungen je Sprache, kurze und solche mit einem kurzen Rat.
    /// </summary>
    internal static class TemperaturePhrases
    {
        private struct Part
        {
            /// <summary>Ohne Artikel („Vorderreifen“) und mit Artikel im Nominativ („die Vorderreifen“).</summary>
            internal string Bare, The;
            internal bool Plural, All;
        }

        private static Part P(string de, string deThe, string en, string enThe, string es, string esThe, bool plural = true, bool all = false) => new Part
        { Bare = RadioLanguage.T(de, en, es), The = RadioLanguage.T(deThe, enThe, esThe), Plural = plural, All = all };

        /// <summary>Ordnername ohne „tyre_monitor/“ → Zustand (cold-tyres …) und betroffenes Teil; false = keine Temperaturmeldung.</summary>
        private static bool Read(string folder, out string state, out Part part)
        {
            state = null; part = default(Part);
            switch (folder)
            {
                case "cold_tyres_all_round": state = "cold-tyres"; part = AllTyres; return true;
                case "cold_front_tyres": state = "cold-tyres"; part = FrontTyres; return true;
                case "cold_rear_tyres": state = "cold-tyres"; part = RearTyres; return true;
                case "cold_left_tyres": state = "cold-tyres"; part = LeftTyres; return true;
                case "cold_right_tyres": state = "cold-tyres"; part = RightTyres; return true;
                case "hot_tyres_all_round": state = "hot-tyres"; part = AllTyres; return true;
                case "hot_front_tyres": state = "hot-tyres"; part = FrontTyres; return true;
                case "hot_rear_tyres": state = "hot-tyres"; part = RearTyres; return true;
                case "hot_left_tyres": state = "hot-tyres"; part = LeftTyres; return true;
                case "hot_right_tyres": state = "hot-tyres"; part = RightTyres; return true;
                case "hot_left_front_tyre": state = "hot-tyres"; part = P("Reifen vorne links", "der Reifen vorne links", "front left", "the front left", "delantero izquierdo", "el delantero izquierdo", false); return true;
                case "hot_right_front_tyre": state = "hot-tyres"; part = P("Reifen vorne rechts", "der Reifen vorne rechts", "front right", "the front right", "delantero derecho", "el delantero derecho", false); return true;
                case "hot_left_rear_tyre": state = "hot-tyres"; part = P("Reifen hinten links", "der Reifen hinten links", "rear left", "the rear left", "trasero izquierdo", "el trasero izquierdo", false); return true;
                case "hot_right_rear_tyre": state = "hot-tyres"; part = P("Reifen hinten rechts", "der Reifen hinten rechts", "rear right", "the rear right", "trasero derecho", "el trasero derecho", false); return true;
                case "good_tyre_temps": state = "good-tyres"; part = AllTyres; return true;
                case "cold_brakes_all_round": state = "cold-brakes"; part = AllBrakes; return true;
                case "cold_front_brakes": state = "cold-brakes"; part = FrontBrakes; return true;
                case "cold_rear_brakes": state = "cold-brakes"; part = RearBrakes; return true;
                case "hot_brakes_all_round": state = "hot-brakes"; part = AllBrakes; return true;
                case "hot_front_brakes": state = "hot-brakes"; part = FrontBrakes; return true;
                case "hot_rear_brakes": state = "hot-brakes"; part = RearBrakes; return true;
                case "cooking_brakes_all_round": state = "cooking-brakes"; part = AllBrakes; return true;
                case "good_brake_temps": state = "good-brakes"; part = AllBrakes; return true;
                default: return false;
            }
        }

        private static Part AllTyres => P("Reifen rundum", "alle vier Reifen", "tyres all round", "all four tyres", "neumáticos", "los cuatro neumáticos", all: true);
        private static Part FrontTyres => P("Vorderreifen", "die Vorderreifen", "front tyres", "the front tyres", "delanteros", "los delanteros");
        private static Part RearTyres => P("Hinterreifen", "die Hinterreifen", "rear tyres", "the rear tyres", "traseros", "los traseros");
        private static Part LeftTyres => P("linke Reifen", "die linken Reifen", "left tyres", "the left tyres", "neumáticos izquierdos", "los neumáticos izquierdos");
        private static Part RightTyres => P("rechte Reifen", "die rechten Reifen", "right tyres", "the right tyres", "neumáticos derechos", "los neumáticos derechos");
        private static Part AllBrakes => P("Bremsen", "die Bremsen", "brakes", "the brakes", "frenos", "los frenos", all: true);
        private static Part FrontBrakes => P("Vorderbremsen", "die Vorderbremsen", "front brakes", "the front brakes", "frenos delanteros", "los frenos delanteros");
        private static Part RearBrakes => P("Hinterbremsen", "die Hinterbremsen", "rear brakes", "the rear brakes", "frenos traseros", "los frenos traseros");

        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        /// <summary>Alle Fassungen für einen Crew-Chief-Ordner (ohne „tyre_monitor/“); null = keine Temperaturmeldung.</summary>
        internal static string[] Options(string folder)
        {
            if (!Read(folder, out string state, out Part p)) return null;
            string B = Cap(p.Bare), t = p.The, T = Cap(p.The);
            string be = RadioLanguage.T(p.Plural ? "sind" : "ist", p.Plural ? "are" : "is", p.Plural ? "están" : "está");
            string cold = p.Plural ? "fríos" : "frío", hot = p.Plural ? "calientes" : "caliente";
            switch (state)
            {
                case "cold-tyres":
                    return RadioLanguage.Pick(new[] {
                        B + " noch kalt" + (p.All ? ", erst aufwärmen." : "."),
                        T + " " + be + " noch nicht auf Temperatur.",
                        "Noch wenig Grip, " + t + " " + be + " kalt.",
                        "Gib den Reifen noch ein paar Kurven, " + t + " " + be + " zu kalt.",
                        T + " kommen erst langsam, sanft anbremsen.",
                        "Vorsicht beim Einlenken, " + t + " " + be + " noch kühl.",
                        "Noch keine volle Attacke, " + t + " " + be + " zu kühl.",
                        T + " liegen unter dem Fenster, noch nicht voll angreifen."
                    }, new[] {
                        B + " still cold" + (p.All ? ", warm them up first." : "."),
                        T + " " + be + " not up to temperature yet.",
                        "Not much grip yet, " + t + " " + be + " cold.",
                        "Give the tyres a few more corners, " + t + " " + be + " too cold.",
                        T + " " + be + " coming in slowly, brake gently.",
                        "Careful on turn-in, " + t + " " + be + " still cool.",
                        "Still missing temperature: " + t + ".",
                        T + " " + be + " below the window, don't push flat out yet."
                    }, new[] {
                        B + " aún " + cold + (p.All ? ", caliéntalos primero." : "."),
                        T + " aún no " + be + " en temperatura.",
                        "Poco agarre todavía, " + t + " " + be + " " + cold + ".",
                        "Dales unas curvas más, " + t + " " + be + " demasiado " + cold + ".",
                        T + " van entrando poco a poco, frena suave.",
                        "Cuidado al girar, " + t + " aún " + be + " " + cold + ".",
                        "Falta temperatura: " + t + ".",
                        T + " " + be + " por debajo de la ventana, no ataques a tope aún."
                    });
                case "hot-tyres":
                    return RadioLanguage.Pick(new[] {
                        B + " zu heiß" + (p.All ? ", etwas schonen." : "."),
                        T + " " + be + " über dem Fenster.",
                        "Nimm etwas Druck raus, " + t + " " + be + " zu heiß.",
                        "Weniger rutschen: " + t + " " + be + " überhitzt.",
                        "Eine ruhigere Runde hilft, " + t + " " + be + " zu warm.",
                        T + " " + (p.Plural ? "bauen" : "baut") + " Grip ab, zu viel Hitze.",
                        "Sauberer aus den Kurven, " + t + " " + be + " am Limit.",
                        "Zu viel Temperatur: " + t + "."
                    }, new[] {
                        B + " too hot" + (p.All ? ", ease off a bit." : "."),
                        T + " " + be + " above the window.",
                        "Take some load off, " + t + " " + be + " too hot.",
                        "Less sliding: " + t + " " + be + " overheated.",
                        "A calmer lap would help, " + t + " " + be + " too warm.",
                        T + " " + be + " losing grip, too much heat.",
                        "Cleaner exits please, " + t + " " + be + " on the limit.",
                        "Too much temperature: " + t + "."
                    }, new[] {
                        B + " demasiado " + hot + (p.All ? ", cuídalos un poco." : "."),
                        T + " " + be + " por encima de la ventana.",
                        "Quítale carga, " + t + " " + be + " demasiado " + hot + ".",
                        "Desliza menos: " + t + " " + be + " sobrecalentado" + (p.Plural ? "s." : "."),
                        "Una vuelta más tranquila ayuda, " + t + " " + be + " muy " + hot + ".",
                        T + " " + (p.Plural ? "pierden" : "pierde") + " agarre, demasiado calor.",
                        "Sal más limpio de las curvas, " + t + " " + be + " al límite.",
                        "Demasiada temperatura: " + t + "."
                    });
                case "good-tyres":
                    return RadioLanguage.Pick(new[] {
                        "Reifen im Fenster.", "Die Reifen sind jetzt da, du kannst pushen.", "Reifentemperatur passt.", "Alle vier Reifen arbeiten, volle Attacke.",
                        "Reifen sind warm, jetzt zählt es.", "Gute Temperatur in den Reifen.", "Der Grip ist da, die Reifen liegen im Fenster.", "Reifen perfekt temperiert."
                    }, new[] {
                        "Tyres in the window.", "The tyres are there now, you can push.", "Tyre temperature is good.", "All four tyres are working, go for it.",
                        "Tyres are warm, now it counts.", "Good temperature in the tyres.", "The grip is there, tyres are in the window.", "Tyres are spot on."
                    }, new[] {
                        "Neumáticos en ventana.", "Los neumáticos ya están, puedes apretar.", "La temperatura de los neumáticos es buena.", "Los cuatro neumáticos trabajan, a por todas.",
                        "Neumáticos calientes, ahora cuenta.", "Buena temperatura en los neumáticos.", "Ya hay agarre, neumáticos en ventana.", "Neumáticos en su punto."
                    });
                case "cold-brakes":
                    return RadioLanguage.Pick(new[] {
                        B + " noch kalt.",
                        T + " " + be + " noch nicht auf Temperatur, früher bremsen.",
                        "Brems etwas früher, " + t + " " + be + " kalt.",
                        "Noch kein voller Biss, " + t + " brauchen Wärme.",
                        T + " " + be + " kühl, einmal kräftig anbremsen.",
                        "Vorsicht am Bremspunkt, " + t + " " + be + " noch kalt.",
                        "Bremspunkt etwas nach vorn, " + t + " " + be + " noch kühl.",
                        "Bremsweg wird länger, " + t + " " + be + " kalt."
                    }, new[] {
                        B + " still cold.",
                        T + " " + be + " not up to temperature yet, brake earlier.",
                        "Brake a touch earlier, " + t + " " + be + " cold.",
                        "No full bite yet, " + t + " need heat.",
                        T + " " + be + " cool, give them one firm stop.",
                        "Careful at the braking point, " + t + " " + be + " still cold.",
                        "Still missing temperature: " + t + ".",
                        "Longer stopping distance, " + t + " " + be + " cold."
                    }, new[] {
                        B + " aún fríos.",
                        T + " aún no están en temperatura, frena antes.",
                        "Frena un poco antes, " + t + " están fríos.",
                        "Aún no muerden del todo, " + t + " necesitan calor.",
                        T + " están fríos, dales una frenada fuerte.",
                        "Cuidado en la frenada, " + t + " siguen fríos.",
                        "Falta temperatura: " + t + ".",
                        "La frenada se alarga, " + t + " están fríos."
                    });
                case "hot-brakes":
                    return RadioLanguage.Pick(new[] {
                        B + (p.All ? " rundum heiß." : " heiß."),
                        T + " werden heiß, etwas früher lupfen.",
                        "Gib " + (p.All ? "den Bremsen" : p.Bare == "Vorderbremsen" ? "den Vorderbremsen" : "den Hinterbremsen") + " Luft, sie sind heiß.",
                        "Behalt " + t + " im Auge, die Temperatur steigt.",
                        "Raus aus dem Windschatten, wenn es geht, " + t + " brauchen Luft.",
                        T + " " + be + " über dem Fenster.",
                        "Kürzer und härter bremsen, " + t + " " + be + " heiß.",
                        "Viel Hitze: " + t + "."
                    }, new[] {
                        B + (p.All ? " hot all round." : " hot."),
                        T + " are getting hot, lift a bit earlier.",
                        "Give " + t + " some air, they're hot.",
                        "Keep an eye on " + t + ", the temperature is climbing.",
                        "Pull out of the slipstream if you can, " + t + " need air.",
                        T + " " + be + " above the window.",
                        "Brake shorter and harder, " + t + " " + be + " hot.",
                        "A lot of heat: " + t + "."
                    }, new[] {
                        B + " calientes.",
                        T + " se calientan, levanta un poco antes.",
                        "Dales aire a " + t + ", están calientes.",
                        "Vigila " + t + ", sube la temperatura.",
                        "Sal del rebufo si puedes, " + t + " necesitan aire.",
                        T + " están por encima de la ventana.",
                        "Frena más corto y fuerte, " + t + " están calientes.",
                        "Mucho calor: " + t + "."
                    });
                case "cooking-brakes":
                    return RadioLanguage.Pick(new[] {
                        "Bremsen überhitzen, früher lupfen.", "Die Bremsen kochen, gib ihnen Luft.", "Viel zu heiße Bremsen, bitte früher vom Gas.",
                        "Bremsen am Limit, ein paar Kurven schonen.", "Achtung, die Bremsen überhitzen. Früher und sanfter bremsen.", "Bremsen glühen, der Bremsweg wird länger.",
                        "Lass die Bremsen abkühlen, sonst lassen sie nach.", "Die Bremsen brauchen eine Pause, roll früher aus."
                    }, new[] {
                        "Brakes overheating, lift earlier.", "The brakes are cooking, give them air.", "Brakes far too hot, please come off the throttle earlier.",
                        "Brakes on the limit, look after them for a few corners.", "Careful, the brakes are overheating. Brake earlier and softer.", "Brakes are glowing, stopping distance is growing.",
                        "Let the brakes cool or they'll fade.", "The brakes need a break, coast in earlier."
                    }, new[] {
                        "Frenos sobrecalentados, levanta antes.", "Los frenos están ardiendo, dales aire.", "Frenos demasiado calientes, levanta antes por favor.",
                        "Frenos al límite, cuídalos unas curvas.", "Atención, los frenos se sobrecalientan. Frena antes y más suave.", "Frenos al rojo, la frenada se alarga.",
                        "Deja enfriar los frenos o perderán fuerza.", "Los frenos necesitan un respiro, levanta antes."
                    });
                default: // good-brakes
                    return RadioLanguage.Pick(new[] {
                        "Bremsen im Fenster.", "Bremsentemperatur passt.", "Die Bremsen sind da, du kannst spät bremsen.", "Bremsen arbeiten gut.",
                        "Gute Temperatur in den Bremsen.", "Volle Bremskraft, die Bremsen sind warm.", "Bremsen perfekt temperiert.", "Auf die Bremsen ist jetzt Verlass."
                    }, new[] {
                        "Brakes in the window.", "Brake temperature is good.", "The brakes are there, you can brake late.", "Brakes are working well.",
                        "Good temperature in the brakes.", "Full stopping power, the brakes are warm.", "Brakes are spot on.", "You can rely on the brakes now."
                    }, new[] {
                        "Frenos en ventana.", "La temperatura de los frenos es buena.", "Los frenos ya están, puedes frenar tarde.", "Los frenos trabajan bien.",
                        "Buena temperatura en los frenos.", "Frenada completa, los frenos están calientes.", "Frenos en su punto.", "Ya puedes confiar en los frenos."
                    });
            }
        }

        /// <summary>Meldung aus höchstens zwei Zuständen; key sagt, ob es dieselbe Lage ist wie zuletzt. Null ohne Temperaturordner.</summary>
        internal static string Line(IEnumerable<string> folders, out string key)
        {
            var codes = (folders ?? new string[0]).Select(f => (f ?? "").Replace('\\', '/').Trim('/'))
                .Where(f => f.StartsWith("tyre_monitor/", StringComparison.Ordinal)).Select(f => f.Substring(13))
                .Where(f => Read(f, out _, out _)).Distinct(StringComparer.Ordinal).Take(2).ToArray();
            key = codes.Length == 0 ? null : string.Join("+", codes);
            return codes.Length == 0 ? null : string.Join(" ", codes.Select(c => RadioVariants.Pick("temps-" + c, Options(c))));
        }

        /// <summary>Hitze ist eine Warnung und darf schneller wiederkommen als „noch kalt“ oder „im Fenster“.</summary>
        internal static TimeSpan RepeatAfter(string key) =>
            key != null && (key.Contains("hot") || key.Contains("cooking")) ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(5);
    }
}
