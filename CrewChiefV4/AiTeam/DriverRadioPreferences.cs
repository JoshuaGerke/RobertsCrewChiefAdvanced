using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>Explicit, reversible wishes for optional race radio.</summary>
    internal sealed class DriverRadioPreferences
    {
        private sealed class Values { public int Routine=1, Gaps=1, Density=1; public bool QualifyingSectors=true; public int RearTrafficSeconds=DefaultRearTrafficSeconds; }
        internal const int DefaultRearTrafficSeconds = 3;
        private Values values = new Values();
        private readonly string path;
        private readonly object sync = new object();
        private bool invalid;
        public DriverRadioPreferences(string folder)
        {
            path=Path.Combine(folder,"funkwuensche.json");
            if(!File.Exists(path))return;
            try {
                if(new FileInfo(path).Length>4096)throw new InvalidDataException();
                var json=JObject.Parse(File.ReadAllText(path,Encoding.UTF8));
                foreach(string field in new[]{"schema","routine","gaps"})
                    if(json[field]==null || json[field].Type!=JTokenType.Integer)throw new InvalidDataException();
                int routine=(int)json["routine"], gaps=(int)json["gaps"];
                int schema = (int)json["schema"];
                if (schema < 1 || schema > 4 || routine < 0 || routine > 2 || gaps < 0 || gaps > 2 ||
                    schema >= 2 && json["qualifying_sectors"]?.Type != JTokenType.Boolean ||
                    schema >= 3 && json["rear_traffic_seconds"]?.Type != JTokenType.Integer ||
                    schema == 4 && json["radio_density"]?.Type != JTokenType.Integer) throw new InvalidDataException();
                int rear = schema >= 3 ? (int)json["rear_traffic_seconds"] : DefaultRearTrafficSeconds;
                int density = schema == 4 ? (int)json["radio_density"] : 1;
                if (density < 0 || density > 2) throw new InvalidDataException();
                if (rear < 2 || rear > 6) throw new InvalidDataException();
                values=new Values {Routine=routine,Gaps=gaps,QualifyingSectors=schema==1 || (bool)json["qualifying_sectors"],
                    RearTrafficSeconds=rear,Density=density};
            } catch(Exception e) when(e is InvalidDataException || e is IOException || e is UnauthorizedAccessException || e is Newtonsoft.Json.JsonException || e is ArgumentException || e is FormatException || e is InvalidCastException || e is OverflowException) { invalid=true; }
        }
        private static double Scale(int level) => level==2?2:level==0?.75:1;
        /// <summary>Abstände „häufiger“ halbiert das Intervall (Rob, Monza 22.11.: ein Viertel kürzer war nicht spürbar).</summary>
        internal static double GapScale(int level) => level==2?2:level==0?.5:1;
        public double IntervalScale(string topic)
        {
            var current=Volatile.Read(ref values);
            // Rob 24.11.: Keine Funkstufen mehr. Ein früher gespeichertes „Routineberichte seltener“ dämpft nichts mehr; nur der
            // gezielte Wunsch „Abstände häufiger/seltener“ (Monza 22.11.) gilt weiter.
            return (topic=="ahead" || topic=="behind")?GapScale(current.Gaps):1;
        }
        private static string Label(int level) => level==2?"seltener":level==0?"häufiger":"normal";
        public bool QualifyingSectors => Volatile.Read(ref values).QualifyingSectors;
        public int RearTrafficSeconds => Volatile.Read(ref values).RearTrafficSeconds;
        /// <summary>Funkdichte im Rennen: 0 = mehr Infos, 1 = normal, 2 = weniger (steuert die Funklast für Daten).</summary>
        public int Density => Volatile.Read(ref values).Density;
        public string Describe()
        {
            var current=Volatile.Read(ref values);
            return invalid?"Funkwünsche-Datei nicht lesbar; Standardintervalle aktiv.":
                "Abstände "+Label(current.Gaps)+
                ". Sektorvergleiche im Quali "+(current.QualifyingSectors?"an.":"aus.") +
                " Schneller Verkehr von hinten ab etwa " + current.RearTrafficSeconds + " Sekunden.";
        }
        internal static string Normalize(string question) => Regex.Replace((question??"").ToLowerInvariant()
            .Replace("ä","ae").Replace("ö","oe").Replace("ü","ue").Replace("ß","ss").Replace("á","a").Trim().TrimEnd('.','!','?'),@"\s+"," ");
        internal static bool IsCommand(string question) => Parse(question).Success;
        private static readonly Regex Passing = new Regex(@"\b(?:nur|bloss|lediglich) (?:mal )?(?:jetzt|heute|gerade|hier|fuer (?:jetzt|heute|hier|diese[nrs]?)|in diese[mr])\b|\b(?:voruebergehend|temporaer|erst ?mal nur|(?:only|just) (?:for )?(?:now|today|this)|solo (?:por |para )?(?:ahora|hoy|est[ae]))\b", RegexOptions.CultureInvariant);
        /// <summary>„Ich meine nur jetzt hier für dieses Hotlapping“: gilt für den Moment und gehört nicht in die dauerhaften Notizen.</summary>
        internal static bool OnlyForNow(string question) => Passing.IsMatch(Normalize(question));
        private static Match Parse(string question)
        {
            var strict = Regex.Match(Normalize(question), CommandPattern);
            if (strict.Success) return strict;
            string loose = LooseGapWish(question);
            return loose == null ? strict : Regex.Match(loose, CommandPattern);
        }

        /// <summary>
        /// RaceRoom Monza 22.11. (Rob an Ben): „Das muss häufiger kommen, Ben. … wie die Abstände sind zum Hintermann, zum
        /// Vordermann. Das muss häufiger kommen.“ Ben antwortete „automatische Häufigkeit bleibt unverändert“ – erkannt wurde nur
        /// der feste Satz „Abstände häufiger“. Ein klarer Wunsch mit „Abstand“ und „häufiger/öfter“ (oder „seltener“) zählt jetzt
        /// auch frei formuliert. Fragen („Kommen die Abstände häufiger?“) ändern nichts.
        /// </summary>
        internal static string LooseGapWish(string question) => GapComplaint(question) ?? StatedGapWish(question);

        private const string Calls = @"(?:ansagen?|infos?|informationen|meldungen?|durchsagen?|abstaende|abstandsansagen|calls?|updates?|avisos?|datos)";
        private static readonly Regex GapSubject = new Regex(@"\b(?:abstand\w*|abstaende\w*|vordermann\w*|hintermann\w*|vor mir|hinter mir|nach vorne?|nach hinten|gaps?|car ahead|car behind|distancias?|de delante|de detras)\b");
        private static readonly Regex TooLittle = new Regex(@"\bzu wenige?\b(?: \w+)? " + Calls + @"\b|\bkomm\w*(?: \w+){0,3} zu wenig\b|\bmehr(?: \w+)? " + Calls + @"\b|\bbetteln\b|\b(?:laufend|staendig|regelmaessig\w*)\b|" +
            @"\bkomm\w*(?: \w+){0,3} (?:nichts|keine(?: \w+)? " + Calls + @")\b|\b(?:hoere?|bekomme?|kriege?) ich(?: \w+){0,3} (?:nichts|keine(?: \w+)? " + Calls + @")\b|\bsag(?:s?t)(?: \w+){0,3} (?:nichts|keine abstaende)\b|" +
            @"\b(?:too few|not enough|more|no) (?:gap )?" + Calls + @"\b|\b(?:muy pocos?|mas|ningun) " + Calls + @"\b");
        private static readonly Regex TooMuch = new Regex(@"\b(?:zu viele?|weniger|keine)(?: \w+)? " + Calls + @"\b(?:.*\bmehr\b)?|\b(?:too many|fewer|less) (?:gap )?" + Calls + @"\b|\b(?:demasiados?|menos) " + Calls + @"\b");

        /// <summary>
        /// 0.56 (RaceRoom Daytona 26.12.): „Es kommen mir zu wenig Ansagen von euch, was meinen Abstand zum Vordermann betrifft“ und „Wie lange soll
        /// ich noch darum betteln?“ – Ben sagte „notiert“, und nichts änderte sich. Wer sich über fehlende Abstände beklagt, will mehr davon.
        /// </summary>
        private static string GapComplaint(string question)
        {
            string n = Normalize(question);
            if (n.Length == 0 || n.Length > 400 || !GapSubject.IsMatch(n) || Regex.IsMatch(n, @"^(?:wie|was|wann|gibt|ist|sind|habt|hast|how|what|when|do|does|is|are|hay)\b")) return null;
            // "No more gap calls" asks for fewer; "I don't need more" asks for nothing. Both contain "more calls".
            if (Regex.IsMatch(n, @"\bno more (?:gap )?" + Calls + @"\b")) return "abstaende seltener";
            if (Regex.IsMatch(n, @"\b(?:(?:do not|don['’]?t) (?:need|want)|no (?:quiero|necesito))\b[^.!?]*\b(?:more|mas) (?:gap )?" + Calls + @"\b")) return null;
            if (TooLittle.IsMatch(n) && !Regex.IsMatch(n, @"\b(?:will|moechte|brauche?)\b[^.!?]*\bkeine\b|\bnicht\b[^.!?]*\bmehr " + Calls)) return "abstaende haeufiger";
            return !question.Trim().EndsWith("?") && TooMuch.IsMatch(n) && Regex.IsMatch(n, @"\b(?:zu viele?|weniger|bitte|will|moechte|brauche?|too many|fewer|less|demasiados?|menos)\b") ? "abstaende seltener" : null;
        }

        /// <summary>Will der Fahrer mehr Abstände? true = nach vorn, false = nach hinten, null = kein solcher Wunsch.</summary>
        internal static bool? WantsMoreGaps(string question)
        {
            var match = Parse(question);
            if (!match.Success || match.Groups["level"].Value != "haeufiger") return null;
            string n = Normalize(question);
            return Regex.IsMatch(n, @"\b(?:vordermann\w*|vor mir|nach vorne?|car ahead|de delante)\b") || !Regex.IsMatch(n, @"\b(?:hintermann\w*|hinter mir|nach hinten|car behind|de detras)\b");
        }

        private static string StatedGapWish(string question)
        {
            string raw = (question ?? "").Trim();
            if (raw.Length == 0 || raw.Length > 400 || raw.EndsWith("?")) return null;
            string n = Normalize(raw);
            if (Regex.IsMatch(n, @"^(wie|was|warum|wieso|wann|kommen|kommt|gibt|ist|sind|kannst|koenntest|how|what|why|when|do|does|are|is)\b")) return null;
            if (!Regex.IsMatch(n, @"\b(abstand|abstaende|abstaenden|gaps?|gap calls|distancias?)\b")) return null;
            // „nicht häufiger“ und Bedingungen („nur wenn ich führe“) bleiben mehrdeutig – außer Robs Fall „wenn ich im Zweikampf bin“.
            if (Regex.IsMatch(n, @"\b(nicht|kein|keine|nie|not|no|never)\b")) return null;
            if (Regex.IsMatch(n, @"\b(wenn|nur|aber|ausser|when|only|but|unless)\b") && !Regex.IsMatch(n, @"\b(zweikampf\w*|duell\w*|battle\w*)\b")) return null;
            bool more = Regex.IsMatch(n, @"\b(haeufiger|oefter|oefters|more often|mas a menudo|mas seguido)\b");
            bool less = Regex.IsMatch(n, @"\b(seltener|less often|menos a menudo)\b");
            if (more == less) return null;
            return more ? "abstaende haeufiger" : "abstaende seltener";
        }

        private static int replies;
        private static string GapReply(int level, int before, bool complaint)
        {
            if (level == 2) return RadioLanguage.T("Gespeichert. Abstände kommen ab sofort seltener.", "Saved. Gaps come less often from now on.", "Guardado. Desde ahora menos avisos de distancia.");
            if (level == 1) return RadioLanguage.T("Gespeichert. Abstände kommen wieder normal.", "Saved. Gaps are back to normal.", "Guardado. Las distancias vuelven a lo normal.");
            if (!complaint) return RadioLanguage.T("Gespeichert. Abstände kommen ab sofort häufiger.", "Saved. Gaps come more often from now on.", "Guardado. Desde ahora más avisos de distancia.");
            if (before == 0) return RadioLanguage.T("Du hast recht, das war zu wenig. Mehr Abstände sind schon eingestellt.", "You're right, that wasn't enough. More gaps are already set.", "Tienes razón, fue poco. Ya está puesto dar más distancias.");
            return AiRadioSchedule.Of(replies++,
                RadioLanguage.T("Stimmt, das war zu wenig. Gespeichert: Du bekommst die Abstände ab sofort öfter.", "Fair point, that wasn't enough. Saved: you'll get the gaps more often from now on.", "Cierto, fue poco. Guardado: desde ahora te doy las distancias más a menudo."),
                RadioLanguage.T("Verstanden, du brauchst mehr davon. Gespeichert, Abstände kommen ab jetzt häufiger.", "Understood, you need more of that. Saved, gaps come more often from now.", "Entendido, necesitas más. Guardado, desde ahora más distancias."),
                RadioLanguage.T("Recht hast du. Gespeichert, ab jetzt hörst du öfter, was sich tut.", "You're right. Saved, from now on you'll hear more of what's happening.", "Tienes razón. Guardado, desde ahora te cuento más."));
        }

        private const string CommandPattern =
            @"^(?:(?:bitte|ab jetzt|kuenftig|merke dir[:,]?) )*(?:(?:(?:melde(?: mir)?|ich moechte) )?(?<topic>abstandsmeldungen|abstandsberichte|abstaende) (?:bitte )?(?<level>seltener|haeufiger|normal)(?: hoeren)?|(?:sektorvergleiche|sektoransagen) im qual(?:i|ifying) (?<sectors>an|aus)|ich moechte im qual(?:i|ifying) (?:(?<no>keine) )?(?:sektorvergleiche|sektoransagen) hoeren|(?:schneller verkehr von hinten|schnellere (?:autos|gegner) von hinten) (?:bitte )?(?:erst )?bei (?<rear>[2-6]|zwei|drei|vier|fuenf|sechs) sekunden|(?<reset>funkwuensche zuruecksetzen)|(?<query>welche funkwuensche sind gespeichert|funkwuensche anzeigen))$";
        public bool TryCommand(string question,out string reply)
        {
            reply=null; var match=Parse(question); if(!match.Success)return false;
            lock(sync) {
                if(match.Groups["query"].Success) { reply=Describe(); return true; }
                if(invalid && !match.Groups["reset"].Success) { reply="Die Funkwünsche-Datei ist nicht lesbar. Ich habe nichts verändert. Zum Wiederherstellen: Funkwünsche zurücksetzen."; return true; }
                var old=Volatile.Read(ref values);
                var next=new Values {Routine=old.Routine,Gaps=old.Gaps,QualifyingSectors=old.QualifyingSectors,RearTrafficSeconds=old.RearTrafficSeconds,Density=old.Density};
                bool rearPreference = match.Groups["rear"].Success;
                bool sectorPreference = !rearPreference && !match.Groups["topic"].Success && !match.Groups["reset"].Success;
                if(match.Groups["reset"].Success)next=new Values();
                else if(rearPreference)
                {
                    string value = match.Groups["rear"].Value;
                    next.RearTrafficSeconds = int.TryParse(value, out int seconds) ? seconds :
                        2 + Array.IndexOf(new[] { "zwei", "drei", "vier", "fuenf", "sechs" }, value);
                }
                else if(sectorPreference)next.QualifyingSectors=!match.Groups["no"].Success && match.Groups["sectors"].Value!="aus";
                else {
                    string level=match.Groups["level"].Value;
                    int value=level=="seltener"?2:level=="haeufiger"?0:1;
                    next.Gaps=value;
                }
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                    File.WriteAllText(temporary,new JObject { ["schema"]=4,["routine"]=next.Routine,["gaps"]=next.Gaps,
                        ["qualifying_sectors"]=next.QualifyingSectors,["rear_traffic_seconds"]=next.RearTrafficSeconds,["radio_density"]=next.Density }.ToString(),new UTF8Encoding(false));
                    if(File.Exists(path)) {
                        if(invalid)File.Copy(path,path+".corrupt."+Guid.NewGuid().ToString("N")+".bak");
                        if(!File.Exists(path+".initial.bak"))File.Copy(path,path+".initial.bak");
                        File.Replace(temporary,path,null);
                    } else File.Move(temporary,path);
                    Volatile.Write(ref values,next);
                    invalid=false;
                    reply=rearPreference ? "Gespeichert. Schnelleren Verkehr von hinten melde ich bei etwa " +
                        next.RearTrafficSeconds + " Sekunden oder näher." : sectorPreference?"Gespeichert. Sektorvergleiche im Quali "+(next.QualifyingSectors?"an.":"aus."):
                        match.Groups["topic"].Success ? GapReply(next.Gaps, old.Gaps, !Regex.IsMatch(Normalize(question), CommandPattern)) : "Gespeichert. "+Describe();
                } catch(Exception e) when(e is IOException || e is UnauthorizedAccessException) { reply="Ich konnte den Funkwunsch nicht speichern. Die bisherigen Intervalle bleiben aktiv."; }
                return true;
            }
        }
    }
}
