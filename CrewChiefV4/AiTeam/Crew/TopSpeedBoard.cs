using System;
using System.Collections.Generic;
using System.Linq;
using CrewChiefV4.AiTeam.Field;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Arbeitsmappe 0.51, A1 (iRacing Suzuka 07.12.): Rob hörte 245, 254 und in der Bilanz 277 km/h, der Tacho der Sim zeigte im
    /// ganzen Rennen höchstens 235,8 km/h. Topspeed-Watch und Bilanz nahmen Robs Wert aus dem Lagebild (Tempo aus der Änderung der
    /// Streckenposition), die Runden-Liste aus dem Tacho – zwei Quellen, zwei Zahlen. Jetzt gilt für Rob überall der Tacho
    /// (<see cref="LapTopSpeedLog"/>). Die Werte der Gegner kommen aus derselben Messart wie Robs Lagebild-Wert; sie werden nur
    /// genannt, wenn diese Messart bei Rob selbst stimmt (Robs Lagebild-Wert passt zu seinem Tacho). Kein festes Tempolimit.
    /// </summary>
    internal sealed class TopSpeedBoard
    {
        /// <summary>Erlaubte Abweichung zwischen Lagebild und Tacho bei Rob: 2 %, mindestens 4 km/h.</summary>
        internal const float TolerancePct = .02f, ToleranceKmh = 4f;

        internal sealed class Entry { public FieldCarView Car; public float Kmh; }

        /// <summary>Robs Höchsttempo in km/h (Tacho, wenn bekannt, sonst Lagebild); NaN ohne Messung.</summary>
        public float Mine = float.NaN;
        /// <summary>Robs Wert aus dem Lagebild (gleiche Messart wie die Gegner); NaN ohne Eintrag.</summary>
        public float FieldMine = float.NaN;
        /// <summary>Stammt <see cref="Mine"/> aus dem Tacho?</summary>
        public bool MineFromSpeedometer;
        /// <summary>Dürfen die Werte der Gegner genannt werden?</summary>
        public bool FieldTrusted;
        /// <summary>Rangliste (absteigend); Robs Eintrag trägt den Tachowert. Ohne <see cref="FieldTrusted"/> nur Rob.</summary>
        public List<Entry> Ranked = new List<Entry>();

        internal int Rank => Ranked.FindIndex(e => e.Car != null && e.Car.IsPlayer) + 1;

        /// <summary>Passt das Lagebild bei Rob zum Tacho?</summary>
        internal static bool Matches(float fieldKmh, float speedometerKmh) =>
            !float.IsNaN(fieldKmh) && !float.IsNaN(speedometerKmh) && speedometerKmh > 0 &&
            Math.Abs(fieldKmh - speedometerKmh) <= Math.Max(ToleranceKmh, speedometerKmh * TolerancePct);

        /// <summary>Robs Tachowert der laufenden Sitzung (NaN, wenn keiner gemessen ist).</summary>
        internal static float Speedometer() => LapTopSpeedLog.Shared.SessionTopKmh(LapTopSpeedLog.Shared.Session);

        /// <summary>
        /// Baut die Rangliste. <paramref name="speedometerKmh"/> ist Robs Tachowert (NaN = unbekannt, dann gilt das Lagebild wie bisher).
        /// <paramref name="include"/> wählt die Gegner (Klasse, ausgeschieden …).
        /// </summary>
        internal static TopSpeedBoard Build(FieldView v, float speedometerKmh, Func<FieldCarView, bool> include = null)
        {
            var b = new TopSpeedBoard();
            if (v == null || v.Cars == null) return b;
            var p = v.Player;
            b.FieldMine = p != null && !float.IsNaN(p.TopSpeed) ? p.TopSpeed * 3.6f : float.NaN;
            bool tacho = !float.IsNaN(speedometerKmh) && speedometerKmh > 0;
            b.Mine = tacho ? speedometerKmh : b.FieldMine;
            b.MineFromSpeedometer = tacho;
            b.FieldTrusted = !tacho || Matches(b.FieldMine, speedometerKmh);
            foreach (var c in v.Cars)
            {
                if (c == null) continue;
                if (c.IsPlayer)
                {
                    if (!float.IsNaN(b.Mine)) b.Ranked.Add(new Entry { Car = c, Kmh = b.Mine });
                    continue;
                }
                if (!b.FieldTrusted || float.IsNaN(c.TopSpeed) || include != null && !include(c)) continue;
                b.Ranked.Add(new Entry { Car = c, Kmh = c.TopSpeed * 3.6f });
            }
            b.Ranked = b.Ranked.OrderByDescending(e => e.Kmh).ToList();
            if (!b.FieldTrusted)
                LiveDiagnostics.Decision("field-topspeed", "suppressed", "field_speed_not_plausible;field_own_kmh=" +
                    (float.IsNaN(b.FieldMine) ? "na" : Math.Round(b.FieldMine).ToString(System.Globalization.CultureInfo.InvariantCulture)) +
                    ";speedometer_kmh=" + Math.Round(speedometerKmh).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return b;
        }
    }
}
