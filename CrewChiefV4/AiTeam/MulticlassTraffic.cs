using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Verkehr aus anderen Klassen im Multiclass-Rennen (LMU-Test 18.11.2026, Interlagos, GT3 gegen LMP2 und Hypercar).
    /// Rob: „Das hättest du erkennen sollen: Hinter dir kommt ein schnellerer Wagen einer anderen Klasse, lass ihn durch.“
    /// und „Rob, hinter dir kommt eine ganze Kolonne der LMP2-Fahrer. Lass sie vorbei.“ Die Klasse wird nur genannt,
    /// wenn das Spiel sie für beide Autos liefert und sie sich unterscheidet; sonst bleibt es beim allgemeinen Verkehrshinweis.
    /// </summary>
    internal static class MulticlassTraffic
    {
        /// <summary>Wann die Crew zuletzt klassenfremden Verkehr von hinten angesagt hat (für die blaue Flagge).</summary>
        internal static DateTime LastRearClassCallUtc = DateTime.MinValue;
        internal static readonly TimeSpan BlueCoveredFor = TimeSpan.FromSeconds(20);

        /// <summary>Sprechbarer Klassenname oder null, wenn die Klasse unbekannt ist.</summary>
        internal static string Label(CarData.CarClass c)
        {
            if (c == null) return null;
            switch (c.carClassEnum)
            {
                case CarData.CarClassEnum.HYPER_CAR:
                case CarData.CarClassEnum.HYPER_CAR_RACE: return "Hypercar";
                case CarData.CarClassEnum.LMP2: return "LMP2";
                case CarData.CarClassEnum.LMP3: return "LMP3";
                case CarData.CarClassEnum.GT3: return "GT3";
                case CarData.CarClassEnum.GTE: return "GTE";
            }
            string id = (c.getClassIdentifier() ?? "").ToUpperInvariant();
            if (id.Contains("HYPER")) return "Hypercar";
            if (id.Contains("LMP2")) return "LMP2";
            if (id.Contains("LMP3")) return "LMP3";
            if (id.Contains("GT3")) return "GT3";
            if (id.Contains("GTE")) return "GTE";
            return null;
        }

        internal static readonly string[] SpokenLabels = { null, "Hypercar", "LMP2", "LMP3", "GT3", "GTE" };

        /// <summary>Alle Sätze für die bekannten Klassen, vorab als Originalclip erzeugt (Verkehr von hinten braucht keine Wartezeit).</summary>
        internal static System.Collections.Generic.IEnumerable<string> PreparedPhrases
        {
            get
            {
                foreach (string label in SpokenLabels)
                    for (int v = 0; v < 5; v++) { yield return Rear(label, v); yield return RearGroup(label, v); yield return Ahead(label, v); }
            }
        }

        /// <summary>Andere Klasse, und beide Klassen sind bekannt.</summary>
        internal static bool OtherClass(TrackCarPosition car) => car != null && car.ClassComparisonKnown && !car.SameClass;

        private static string Pick(string[] options, int variant) => RadioVariants.At(variant, options);

        /// <summary>Ein schnelleres Auto einer anderen Klasse läuft von hinten auf.</summary>
        internal static string Rear(string label, int variant)
        {
            bool n = !string.IsNullOrEmpty(label);
            string template = Pick(RadioLanguage.Pick(n ? "multiclass_traffic.rear_named" : "multiclass_traffic.rear_generic"), variant);
            return n ? string.Format(RadioLanguage.Culture, template, label) : template;
        }

        /// <summary>Mehrere schnellere Autos einer anderen Klasse kommen als Gruppe.</summary>
        internal static string RearGroup(string label, int variant)
        {
            bool n = !string.IsNullOrEmpty(label);
            string template = Pick(RadioLanguage.Pick(n ? "multiclass_traffic.rear_group_named" : "multiclass_traffic.rear_group_generic"), variant);
            return n ? string.Format(RadioLanguage.Culture, template, label) : template;
        }

        /// <summary>Du läufst auf ein langsameres Auto einer anderen Klasse auf.</summary>
        internal static string Ahead(string label, int variant)
        {
            bool n = !string.IsNullOrEmpty(label);
            string template = Pick(RadioLanguage.Pick(n ? "multiclass_traffic.ahead_named" : "multiclass_traffic.ahead_generic"), variant);
            return n ? string.Format(RadioLanguage.Culture, template, label) : template;
        }
    }
}
