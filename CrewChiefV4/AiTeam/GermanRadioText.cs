using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Pronunciation only. Evidence/logs keep the original numeric text and precision.
    /// Limit substitutions to explicit lap clocks and numbers with known units, never car/name digits.
    /// 0.56 (Daytona 26.12., Rob: „als hätte die KI ein Sprachproblem“): Rohe Ziffern verhaspelt das schnelle Stimmmodell. Von 3.575
    /// Funksprüchen im Dezember dauerten 26 % der Sätze mit roher Rundenzeit weit zu lang, mit ausgeschriebenen Zahlen 1 %. Rundenzeiten
    /// kommen jetzt kurz wie am Kommandostand („eins achtundvierzig Komma sieben“), und keine Zahl mit Komma geht mehr als Ziffer hinaus.</summary>
    public static class GermanRadioText
    {
        private static readonly string[] digits={"null","eins","zwei","drei","vier","fünf","sechs","sieben","acht","neun"};
        private static readonly string[] teens={"zehn","elf","zwölf","dreizehn","vierzehn","fünfzehn","sechzehn","siebzehn","achtzehn","neunzehn"};
        private static readonly string[] tens={"","","zwanzig","dreißig","vierzig","fünfzig","sechzig","siebzig","achtzig","neunzig"};
        private static readonly Regex clock=new Regex(@"(?<![\p{L}\p{N}:])(?<m>[0-5]?\d):(?<s>[0-5]\d)[,.](?<f>\d{1,3})(?![\p{L}\p{N}:]|,\d)",RegexOptions.CultureInvariant);
        private static readonly Regex measured=new Regex(@"(?<![\p{L}\p{N}.,])(?<n>-?\d{1,4})(?:,(?<f>\d{1,3}))?\s+(?<u>Sekunden?|Liter|Grad|Prozent|PSI|bar|km/h)\b",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);

        private static readonly Regex rank = new Regex(@"\b(?<word>Platz|Position) (?<n>[0-9]{1,3})\b", RegexOptions.CultureInvariant);
        private static readonly Regex longTenths = new Regex(@"(?<![\p{L}\p{N}.,-])(?<n>[1-9]\d{0,2}(?:[,.]\d{1,2})?|[a-zäöüß]+) Zehntel\b",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        // Quali 20.11. („Zeitansagen undeutlich“): Abstände wie „0,505 langsamer“ oder „plus 1,700“ ohne Einheit las die Stimme als
        // Tausenderzahl. Am Kommandostand werden sie in Zehnteln bzw. mit einer Nachkommastelle gesprochen.
        private static readonly Regex bareDecimal = new Regex(@"(?<![\p{L}\p{N}:.,#])(?<n>-?\d{1,3}),(?<f>\d{1,3})(?![\p{L}\p{N}]|,\d)(?<u>\s+(?:Runden?|Prozentpunkte?|Punkte?|Kilometer|Meter|Minuten?|Stunden?|g|G)\b)?", RegexOptions.CultureInvariant);
        private static readonly Regex times = new Regex(@"(?<![\p{L}\p{N}.,-])(?<n>\d{1,3})-?mal\b", RegexOptions.CultureInvariant);
        /// <summary>Zählbares: „1 Kontakt“ wird „ein Kontakt“, „noch 3 Runden“ „noch drei Runden“.</summary>
        private static readonly Regex counted = new Regex(@"(?<![\p{L}\p{N}.,:#-])(?:(?<p>[Mm]it|[Nn]ach|[Ii]n|[Vv]on|[Ss]eit|[Bb]ei|[Vv]or|[Aa]us|[Zz]u) )?(?<n>\d{1,4}) (?<u>(?<w>Runden?|Minuten?|Stunden?|Sekunden?|Strafen?|Kurven?)|(?<x>Pl(?:atz|ätzen?)|Stopps?|Fahrern?|Metern?|Kilometern?|Wagen|Kontakt(?:en?)?|Punkten?|Dreher|Tagen?|Liter)|(?<s>Autos?|Fahrzeugen?|Rennen|Überholmanövern?|Zehnteln?|Hundertsteln?|Prozent))\b", RegexOptions.CultureInvariant);
        /// <summary>Alle übrigen ganzen Zahlen, die sicher zu keinem Namen oder Auto gehören: am Satzanfang, nach Satzzeichen oder nach einem kleingeschriebenen Wort.</summary>
        private static readonly Regex plain = new Regex(@"(?<=^|[.,:;!?–] |(?<![\p{L}\p{N}])(?:\p{Ll}+|Rang|Top) )(?<n>\d{1,4})(?![\p{L}\p{N}#:-]|[.,]\d|\.\s+(?:\p{Ll}|Mal\b|Platz\b|Runde\b))", RegexOptions.CultureInvariant);
        private static readonly Regex sectorEnd = new Regex(@"(?<=\b(?:Sektor|Rang) )(?<n>\d{1,2})(?=\.\s)", RegexOptions.CultureInvariant);
        /// <summary>„Topspeed: Art Zei 276, Matheus Mendes 275 und …“: Hinter dem Namen steht hier ein Tempo.</summary>
        private static readonly Regex speeds = new Regex(@"(?<=\p{L} )(?<n>\d{2,3})(?=,| und |\.|$)", RegexOptions.CultureInvariant),
            speedTalk = new Regex(@"speed|[Tt]empo|Gerade|[Ss]chnell|pro Stunde", RegexOptions.CultureInvariant);
        private static readonly Regex minutes = new Regex(@"(?<![\d:])(?<m>\d{1,2}):(?<s>[0-5]\d) Minuten\b", RegexOptions.CultureInvariant);
        // „Auf Art Zei fehlen eine Sekunde“ (Daytona 26.12.).
        private static readonly Regex singular = new Regex(@"\bfehlen (?=(?:nur |noch |nur noch )?(?:eine (?:Sekunde|Runde)|ein (?:Zehntel|Hundertstel|Tausendstel|Liter))\b)", RegexOptions.CultureInvariant);
        private static readonly Regex oneSecond = new Regex(@"(?<=\b(?:[Mm]it|[Vv]on|[Nn]ach|[Bb]ei|[Ss]eit|[Vv]or|[Aa]us|[Zz]u) )eine Sekunde\b", RegexOptions.CultureInvariant);
        /// <summary>Ganze Zahl hinter einem Wort, das nie zu einem Namen gehört („Kurve 4“, „Platz 11 von 28“, „du 273“).</summary>
        private static readonly Regex after = new Regex(@"(?<=(?<![\p{L}\p{N}])(?:Runde|Kurve|Sektor|Startplatz|Klassenplatz|Gesamtplatz|Platz|Position|Startnummer|Nummer|Wert|Vorfallpunkte|Plus|Mit|Von|Noch|Wasser|Öl|du|mit|bei|etwa|rund|von|auf|noch|gesamt|vorne|hinten|bis|und|statt|aus|nur|minus|plus|knapp|unter|über) )(?<n>\d{1,4})(?![\p{L}\p{N}#-]|:\d|[.,]\d|\.\s+\p{Ll})", RegexOptions.CultureInvariant);
        private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

        /// <summary>Gesprochener Abstand: unter einer Sekunde in Zehnteln (sonst Hundertsteln), darüber mit einer Nachkommastelle.</summary>
        internal static string SpokenGap(int whole, string thousandths, bool unitFollows = false)
        {
            int milli = whole * 1000 + int.Parse(thousandths.PadRight(3, '0').Substring(0, 3), CultureInfo.InvariantCulture);
            if (milli < 950)
            {
                int tenth = (milli + 50) / 100;
                if (milli >= 95) return (tenth == 1 ? "ein" : Integer(tenth)) + " Zehntel";
                int hundredth = (milli + 5) / 10;
                return hundredth == 0 ? "null" : (hundredth == 1 ? "ein" : Integer(hundredth)) + " Hundertstel";
            }
            // Ab zehn Sekunden ist es eine Sektor- oder Rundenzeit: Zehntel abschneiden, wie sie auf dem Schirm steht.
            int rounded = whole >= 10 ? milli / 100 : (milli + 50) / 100;
            if (rounded == 10) return "eine Sekunde";
            return Integer(rounded / 10) + (rounded % 10 == 0 ? " Sekunden" : " Komma " + digits[rounded % 10] + (unitFollows ? " Sekunden" : ""));
        }

        /// <summary>Rundenzeit wie am Kommandostand: „eins achtundvierzig Komma sieben“, „zwei null drei Komma eins“.</summary>
        private static string LapClock(int minutes, int seconds, string fraction) =>
            minutes == 0 ? Integer(seconds) + " Komma " + digits[fraction[0] - '0'] + " Sekunden" :
                Integer(minutes) + " " + (seconds < 10 ? "null " : "") + Integer(seconds) + " Komma " + digits[fraction[0] - '0'];

        private static string One(Match m)
        {
            bool dative = m.Groups["p"].Success;
            if (m.Groups["w"].Success) return dative ? "einer" : "eine";
            return dative ? "einem" : m.Groups["x"].Success && m.Groups["u"].Value == "Platz" ? "einen" : "ein";
        }

        private static string Integer(int n)
        {
            if(n<0)return "minus "+Integer(-n);
            if(n<10)return digits[n];
            if(n<20)return teens[n-10];
            if(n<100)return (n%10==0?"":(n%10==1?"ein":digits[n%10])+"und")+tens[n/10];
            if(n<1000)return (n/100==1?"ein":Integer(n/100))+"hundert"+(n%100==0?"":Integer(n%100));
            return (n/1000==1?"ein":Integer(n/1000))+"tausend"+(n%1000==0?"":Integer(n%1000));
        }
        private static string Fraction(string value)
        { return " Komma "+string.Join(" ",Array.ConvertAll(value.ToCharArray(),c=>digits[c-'0'])); }

        internal static string Interval(double seconds)
        {
            double rounded = Math.Round(seconds, 1, MidpointRounding.AwayFromZero);
            if (rounded == 0 && seconds > 0) return RadioLanguage.T("unter einem Zehntel", "under a tenth", "menos de una décima");
            return rounded == 1 ? RadioLanguage.T("eine Sekunde", "one second", "un segundo") :
                RadioLanguage.Num(rounded, "0.0") + RadioLanguage.T(" Sekunden", " seconds", " segundos");
        }

        private static string NormalizeTenths(Match match)
        {
            string number = match.Groups["n"].Value;
            if (!decimal.TryParse(number.Replace('.', ','), NumberStyles.AllowDecimalPoint, German, out decimal value))
            {
                for (int i = 10; i < 100; i++)
                {
                    if (!string.Equals(Integer(i), number, StringComparison.OrdinalIgnoreCase)) continue;
                    value = i;
                    break;
                }
            }
            if (value < 10) return match.Value;
            return (value / 10).ToString("0.0", German) + " Sekunden";
        }

        private static string Decimal(string whole, string fraction)
        {
            bool minus = whole.StartsWith("-", StringComparison.Ordinal);
            return (minus ? "minus " : "") + Integer(int.Parse(minus ? whole.Substring(1) : whole, CultureInfo.InvariantCulture)) +
                (fraction.Trim('0').Length == 0 ? "" : Fraction(fraction.Length > 1 ? fraction.TrimEnd('0') : fraction));
        }

        public static string Prepare(string text, bool pitWall = false)
        {
            if(string.IsNullOrEmpty(text) || text.Length>8192 || !RadioLanguage.IsGerman)return text;
            if (pitWall) text = longTenths.Replace(text, NormalizeTenths);
            text = rank.Replace(text, m => m.Groups["word"].Value + " " + Integer(int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture)));
            text = minutes.Replace(text, m => (m.Groups["m"].Value == "1" ? "eine Minute" : Integer(int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture)) + " Minuten") +
                (m.Groups["s"].Value == "00" ? "" : " " + Integer(int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture))));
            string result = clock.Replace(text, m => LapClock(int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture), m.Groups["f"].Value));
            result = measured.Replace(result,m=> {
                string whole=m.Groups["n"].Value,unit=m.Groups["u"].Value,fraction=m.Groups["f"].Success?m.Groups["f"].Value:"0";
                bool negative=whole.StartsWith("-",StringComparison.Ordinal);
                if(pitWall && !negative && m.Groups["f"].Success && unit.StartsWith("Sekunde",StringComparison.OrdinalIgnoreCase))
                    return SpokenGap(int.Parse(whole,CultureInfo.InvariantCulture),fraction,true);
                if(unit.Equals("km/h",StringComparison.OrdinalIgnoreCase))unit="Kilometer pro Stunde";
                string value=Decimal(whole,fraction);
                if(value=="eins" && unit.StartsWith("Sekunde",StringComparison.OrdinalIgnoreCase))return "eine Sekunde";
                return (value=="eins"?"ein":value)+" "+unit;
            });
            result = bareDecimal.Replace(result, m => {
                string whole = m.Groups["n"].Value, unit = m.Groups["u"].Value;
                if (pitWall && unit.Length == 0 && !whole.StartsWith("-", StringComparison.Ordinal))
                    return SpokenGap(int.Parse(whole, CultureInfo.InvariantCulture), m.Groups["f"].Value);
                string value = Decimal(whole, m.Groups["f"].Value);
                return (value == "eins" && unit.TrimStart().StartsWith("Runde", StringComparison.Ordinal) ? "eine" : value) + unit;
            });
            result = times.Replace(result, m => m.Groups["n"].Value == "1" ? "einmal" : Integer(int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture)) + "mal");
            result = counted.Replace(result, m => (m.Groups["p"].Success ? m.Groups["p"].Value + " " : "") +
                (m.Groups["n"].Value == "1" ? One(m) : Integer(int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture))) + " " + m.Groups["u"].Value);
            MatchEvaluator whole1 = m => Integer(int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture));
            result = plain.Replace(sectorEnd.Replace(after.Replace(result, whole1), whole1), whole1);
            if (speedTalk.IsMatch(result)) result = speeds.Replace(result, whole1);
            return singular.Replace(oneSecond.Replace(result, "einer Sekunde"), "fehlt ");
        }
    }
}
