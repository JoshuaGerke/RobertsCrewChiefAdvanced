using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Endspurt-Briefing (Masterplan Schritt 2, Rob 21.11.2026: „Holst du ihn bis zur Flagge ein?“). Einmal je Rennen, wenn
    /// noch drei bis vier Runden zu fahren sind, ordnet Ben vorn und hinten zusammen ein: Reicht das gemessene Tempo, um den
    /// Vordermann bis zur Flagge zu erreichen? Kommt der Hintermann vorher heran? Grundlage sind nur die vom Rennkopf gemessenen
    /// Abstände und Tempounterschiede je Runde (<see cref="RaceSituation"/>); fehlt eine Messung, sagt Ben dazu nichts. Kennt die
    /// Rennchronik den Hintermann aus einem Duell, kommt der Rückbezug dazu.
    /// </summary>
    internal sealed class EndgameBriefWatch
    {
        private int session = int.MinValue, variant;
        private bool done, earlyLogged;
        private ObservedRaceCall call;

        internal void Reset() { session = int.MinValue; done = false; earlyLogged = false; call = null; }

        /// <summary>frontName/rearName nur übergeben, wenn Namen erlaubt sind.</summary>
        internal void Observe(GameStateData gs, RaceSituation x, string frontName, string rearName, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (done || s.SessionPhase != SessionPhase.Green || gs.PitData.InPitlane || s.CompletedLaps < 2) return;
            int left = LapWatch.LapsLeft(s);
            if (left < 3 || left > 4) return;
            // 0.43 A7 (AMS2 Jerez 30.11.): „Endspurt“ kam nach Runde 2 von 6. Das Briefing gehört ins letzte Drittel des Rennens
            // (aufgerundet: bei 10 Runden ab vier verbleibenden, bei 6 Runden gar nicht, denn dort sagt Ben die Restrunden ohnehin an).
            if (!InFinalThird(s.CompletedLaps, left))
            {
                if (!earlyLogged) LiveDiagnostics.Decision("endgame-brief", "suppressed", "not_final_third;laps_left=" + left + ";completed=" + s.CompletedLaps);
                earlyLogged = true;
                return;
            }
            if (x == null || x.SessionId != s.SessionId || !x.Fresh(now)) return;
            done = true;
            string rearStory = rearName != null ? RaceStory.Approaching(s.OpponentKeyBehind, now, variant) : "";
            // 0.50 (Suzuka 06.12.): Ab 80 % des Vorfalllimits kein Angriff mehr – vorn nur der Abstand, dazu „heimbringen“.
            string homeLine = RaceGoal.IncidentsCritical(s) ? RaceGoal.IncidentHomeLine(s, variant) : null;
            string text = Compose(x, left, s.ClassPosition, frontName, rearName, rearStory, variant++, homeLine);
            if (text == null) { LiveDiagnostics.Decision("endgame-brief", "suppressed", "no_measured_gap_or_trend"); return; }
            int position = s.ClassPosition;
            call = new ObservedRaceCall
            {
                Topic = "endgame-brief", Text = text, Evidence = "race_mind_gaps_and_rates_with_laps_left_" + left, Member = TeamMember.Ben, Priority = 5,
                Position = position, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(25),
                AdditionalValidity = live => !live.PitData.InPitlane && live.SessionData.ClassPosition == position
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        /// <summary>Liegen die verbleibenden Runden im letzten Drittel (aufgerundet) des ganzen Rennens?</summary>
        internal static bool InFinalThird(int completedLaps, int lapsLeft)
        {
            int total = Math.Max(0, completedLaps) + lapsLeft;
            return lapsLeft > 0 && lapsLeft * 3 < total + 3;
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }

        private static string Pick(int variant, params string[] options) => RadioVariants.At(variant, options);
        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        /// <summary>
        /// Satz aus gemessenen Werten: Einleitung, Lage vorn, Lage hinten. Null, wenn weder vorn noch hinten ein Abstand gemessen ist.
        /// Zum Aufholen bleiben <paramref name="lapsLeft"/> − 1 volle Runden (die laufende zählt nicht ganz).
        /// </summary>
        internal static string Compose(RaceSituation x, int lapsLeft, int position, string frontName, string rearName, string rearStory, int variant, string homeLine = null)
        {
            int avail = Math.Max(1, lapsLeft - 1);
            string front = position > 1 && x.GapAhead > 0 ? (homeLine != null ? FrontNeutral(x, frontName, variant) : Front(x, avail, frontName, variant)) : null;
            string rear = x.GapBehind > 0 ? Rear(x, avail, rearName, variant) : null;
            if (front == null && rear == null) return null;
            string intro = Pick(variant,
                RadioLanguage.T("Endspurt, noch " + lapsLeft + " Runden.", "Final push, " + lapsLeft + " laps to go.", "Recta final, quedan " + lapsLeft + " vueltas."),
                RadioLanguage.T("Noch " + lapsLeft + " Runden, so sieht es aus.", "Still " + lapsLeft + " laps to go, here's the picture.", "Quedan " + lapsLeft + " vueltas, así está la cosa."),
                RadioLanguage.T("Schlussphase, " + lapsLeft + " Runden.", "Closing stages, " + lapsLeft + " laps.", "Fase final, " + lapsLeft + " vueltas."),
                RadioLanguage.T("Bis zur Flagge noch " + lapsLeft + " Runden.", "Flag in " + lapsLeft + " laps.", "Bandera en " + lapsLeft + " vueltas."),
                RadioLanguage.T("Die letzten " + lapsLeft + " Runden.", "The last " + lapsLeft + " laps.", "Las últimas " + lapsLeft + " vueltas."),
                RadioLanguage.T("Noch " + lapsLeft + " Runden. Jetzt zählt jede Kurve.", lapsLeft + " laps left. Every corner counts now.", "Quedan " + lapsLeft + " vueltas. Ahora cuenta cada curva."),
                RadioLanguage.T("Letzte " + lapsLeft + " Runden. Konzentration hoch!", "Last " + lapsLeft + " laps. Full focus!", "Últimas " + lapsLeft + " vueltas. ¡Máxima concentración!"),
                RadioLanguage.T(lapsLeft + " Runden bis zur Zielflagge, auf geht's.", lapsLeft + " laps to the chequered flag, let's go.", lapsLeft + " vueltas hasta la bandera a cuadros, vamos."));
            if (position == 1) intro += " " + RadioLanguage.T("Du führst.", "You're leading.", "Vas líder.");
            string text = intro + (front == null ? "" : " " + front) + (rear == null ? "" : " " + rear);
            if (rear != null && !string.IsNullOrEmpty(rearStory)) text += " " + rearStory;
            if (homeLine != null) text += " " + homeLine;
            return text;
        }

        /// <summary>Nur der Abstand nach vorn, ohne Angriffsaufruf (Heimbring-Modus).</summary>
        private static string FrontNeutral(RaceSituation x, string name, int variant)
        {
            string who = string.IsNullOrWhiteSpace(name) ? RadioLanguage.T("der Vordermann", "the car ahead", "el de delante") : name;
            string gap = GermanRadioText.Interval(x.GapAhead);
            return Pick(variant,
                RadioLanguage.T("Vorn " + who + ", " + gap + ".", "Ahead " + who + ", " + gap + ".", "Delante " + who + ", a " + gap + "."),
                RadioLanguage.T(Cap(who) + " liegt " + gap + " vorn.", Cap(who) + " is " + gap + " ahead.", Cap(who) + " va a " + gap + "."),
                RadioLanguage.T("Nach vorn " + gap + " auf " + who + ".", gap + " to " + who + ".", gap + " hasta " + who + "."));
        }

        private static string Front(RaceSituation x, int avail, string name, int variant)
        {
            string who = string.IsNullOrWhiteSpace(name) ? RadioLanguage.T("der Vordermann", "the car ahead", "el de delante") : name;
            string gap = GermanRadioText.Interval(x.GapAhead);
            if (x.FrontRate >= GapTrendWatch.MinRate && x.FrontLapsToCatch > 0)
            {
                string rate = GapTrendWatch.Rate(x.FrontRate);
                if (x.FrontLapsToCatch <= avail)
                {
                    string laps = x.FrontLapsToCatch == 1 ? RadioLanguage.T("einer Runde", "one lap", "una vuelta") :
                        RadioLanguage.T("etwa " + x.FrontLapsToCatch + " Runden", "about " + x.FrontLapsToCatch + " laps", "unas " + x.FrontLapsToCatch + " vueltas");
                    return Pick(variant,
                        RadioLanguage.T("Vorn " + who + ", " + gap + ". Du holst " + rate + " pro Runde, das reicht: In " + laps + " bist du dran.",
                            "Ahead " + who + ", " + gap + ". You're gaining " + rate + " a lap, that's enough: on him in " + laps + ".",
                            "Delante " + who + ", a " + gap + ". Recortas " + rate + " por vuelta, alcanza: en " + laps + " lo tienes."),
                        RadioLanguage.T(Cap(who) + " liegt " + gap + " vorn, du bist " + rate + " pro Runde schneller. Bis zur Flagge kommst du ran.",
                            Cap(who) + " is " + gap + " ahead, you're " + rate + " a lap quicker. You'll get there before the flag.",
                            Cap(who) + " va a " + gap + ", eres " + rate + " por vuelta más rápido. Llegas antes de la bandera."),
                        RadioLanguage.T("Auf " + who + " fehlen " + gap + ", bei " + rate + " pro Runde reicht das. Angriff vorbereiten.",
                            gap + " to " + who + ", at " + rate + " a lap that's enough. Get the attack ready.",
                            "Te faltan " + gap + " hasta " + who + ", a " + rate + " por vuelta basta. Prepara el ataque."),
                        RadioLanguage.T(Cap(who) + " ist fällig: " + gap + " Abstand, " + rate + " pro Runde für dich, in " + laps + " an seiner Stoßstange.",
                            Cap(who) + " is there for the taking: " + gap + ", " + rate + " a lap to you, on his bumper in " + laps + ".",
                            Cap(who) + " está a tiro: " + gap + ", " + rate + " por vuelta a tu favor, en su parachoques en " + laps + "."),
                        RadioLanguage.T("Vorn geht was: " + who + " bei " + gap + ", du holst " + rate + " pro Runde.",
                            "There's something ahead: " + who + " at " + gap + ", you're taking " + rate + " a lap.",
                            "Delante hay opción: " + who + " a " + gap + ", le sacas " + rate + " por vuelta."),
                            RadioLanguage.T("Das geht auf: " + gap + " auf " + who + ", du holst " + rate + " pro Runde. In " + laps + " bist du da.", "This works out: " + gap + " to " + who + ", you're gaining " + rate + " a lap. On him in " + laps + ".", "Sale la cuenta: " + gap + " a " + who + ", recortas " + rate + " por vuelta. En " + laps + " lo tienes."),
                            RadioLanguage.T("Jagd läuft! " + Cap(who) + " " + gap + " vorn, " + rate + " pro Runde für dich.", "The hunt is on! " + Cap(who) + " " + gap + " ahead, " + rate + " a lap for you.", "¡A por él! " + Cap(who) + " a " + gap + ", " + rate + " por vuelta a tu favor."),
                            RadioLanguage.T(Cap(who) + " kommt in Reichweite: " + gap + ", du bist " + rate + " pro Runde schneller. Hol ihn dir!", Cap(who) + " is coming into range: " + gap + ", you're " + rate + " a lap quicker. Go get him!", Cap(who) + " se pone a tiro: " + gap + ", eres " + rate + " por vuelta más rápido. ¡Ve a por él!"));
                }
                float needed = (x.GapAhead - GapTrendWatch.CatchMargin) / avail;
                string need = GapTrendWatch.Rate(needed);
                return Pick(variant,
                    RadioLanguage.T("Vorn " + who + ", " + gap + ". Mit " + rate + " pro Runde reicht es knapp nicht, du bräuchtest " + need + ".",
                        "Ahead " + who + ", " + gap + ". At " + rate + " a lap it's just short, you'd need " + need + ".",
                        "Delante " + who + ", a " + gap + ". A " + rate + " por vuelta no llega, necesitarías " + need + "."),
                    RadioLanguage.T(Cap(who) + " ist " + gap + " vorn. Du holst " + rate + " pro Runde, für den Angriff bräuchtest du " + need + ".",
                        Cap(who) + " is " + gap + " ahead. You're gaining " + rate + " a lap, to attack you'd need " + need + ".",
                        Cap(who) + " va a " + gap + ". Recortas " + rate + " por vuelta, para atacar necesitarías " + need + "."),
                    RadioLanguage.T("Auf " + who + " fehlen " + gap + ". So wird es eng, " + need + " pro Runde müssten es sein.",
                        gap + " to " + who + ". It's tight, it would take " + need + " a lap.",
                        "Te faltan " + gap + " hasta " + who + ". Va justo, harían falta " + need + " por vuelta."),
                    RadioLanguage.T(Cap(who) + " bei " + gap + ": Du kommst näher, aber bis zur Flagge reicht " + rate + " pro Runde nicht.",
                        Cap(who) + " at " + gap + ": you're closing, but " + rate + " a lap won't do it by the flag.",
                        Cap(who) + " a " + gap + ": te acercas, pero " + rate + " por vuelta no basta antes de la bandera."),
                    RadioLanguage.T("Vorn " + who + ", " + gap + ". Du bist schneller, nur nicht genug: " + need + " pro Runde wären nötig.",
                        "Ahead " + who + ", " + gap + ". You're quicker, just not enough: " + need + " a lap would be needed.",
                        "Delante " + who + ", a " + gap + ". Eres más rápido, pero no basta: harían falta " + need + " por vuelta."),
                        RadioLanguage.T("Knapp: " + gap + " auf " + who + ". Mit " + need + " pro Runde wäre es drin, du holst " + rate + ".", "Close: " + gap + " to " + who + ". With " + need + " a lap it's on, you're gaining " + rate + ".", "Justo: " + gap + " a " + who + ". Con " + need + " por vuelta se podría, recortas " + rate + "."),
                        RadioLanguage.T(Cap(who) + " ist " + gap + " weg. Noch ein bisschen mehr, " + need + " pro Runde, dann klappt es.", Cap(who) + " is " + gap + " away. A bit more, " + need + " a lap, and it happens.", Cap(who) + " está a " + gap + ". Un poco más, " + need + " por vuelta, y lo tienes."),
                        RadioLanguage.T("Auf " + who + " wird es eng: " + gap + ", du brauchst " + need + " pro Runde. Alles reinwerfen!", "Tight on " + who + ": " + gap + ", you need " + need + " a lap. Throw everything at it!", "Justo con " + who + ": " + gap + ", necesitas " + need + " por vuelta. ¡Dalo todo!"));
            }
            if (x.FrontRate <= -GapTrendWatch.MinRate)
                return Pick(variant,
                    RadioLanguage.T(Cap(who) + " zieht weg, " + gap + " vorn.", Cap(who) + " is pulling away, " + gap + " ahead.", Cap(who) + " se escapa, a " + gap + "."),
                    RadioLanguage.T("Vorn " + who + " mit " + gap + ", er ist gerade schneller.", "Ahead " + who + " at " + gap + ", he's quicker right now.", "Delante " + who + " a " + gap + ", ahora va más rápido."),
                    RadioLanguage.T("Nach vorn " + gap + " auf " + who + ", der Abstand wächst.", gap + " to " + who + ", the gap is growing.", gap + " hasta " + who + ", la diferencia crece."),
                    RadioLanguage.T(Cap(who) + " ist " + gap + " vorn und legt zu.", Cap(who) + " is " + gap + " ahead and stretching it.", Cap(who) + " va a " + gap + " y amplía."),
                    RadioLanguage.T("Vorn wird es schwer, " + who + " " + gap + " und schneller.", "Tough at the front, " + who + " " + gap + " and quicker.", "Difícil delante, " + who + " a " + gap + " y más rápido."),
                    RadioLanguage.T(Cap(who) + " " + gap + " voraus und davon. Wir schauen nach hinten.", Cap(who) + " " + gap + " up the road and gone. We look behind.", Cap(who) + " a " + gap + " y escapándose. Miramos atrás."),
                    RadioLanguage.T("Nach vorn " + gap + " auf " + who + ", das wächst gerade.", "Forward " + gap + " to " + who + ", that's growing right now.", "Hacia delante " + gap + " a " + who + ", eso está creciendo."),
                    RadioLanguage.T(Cap(who) + " hat gerade mehr Tempo, " + gap + ". Sauber weiterfahren.", Cap(who) + " has more pace right now, " + gap + ". Keep driving clean.", Cap(who) + " tiene ahora más ritmo, " + gap + ". Sigue limpio."));
            if (x.GapAhead <= 1.2f)
                return Pick(variant,
                    RadioLanguage.T(Cap(who) + " ist in Reichweite, " + gap + ". Deine Chance kommt.", Cap(who) + " is in range, " + gap + ". Your chance is coming.", Cap(who) + " está a tiro, " + gap + ". Tu ocasión llegará."),
                    RadioLanguage.T("Vorn " + who + ", nur " + gap + ". Druck machen, er muss fehlerfrei bleiben.", "Ahead " + who + ", just " + gap + ". Keep the pressure on, he has to stay perfect.", "Delante " + who + ", solo " + gap + ". Presiona, no puede fallar."),
                    RadioLanguage.T(gap + " auf " + who + ". Ein Fehler von ihm reicht.", gap + " to " + who + ". One mistake from him is enough.", gap + " hasta " + who + ". Le basta un error."),
                    RadioLanguage.T(Cap(who) + " direkt vor dir, " + gap + ". Bleib dran.", Cap(who) + " right in front, " + gap + ". Stay with him.", Cap(who) + " justo delante, " + gap + ". No lo sueltes."),
                    RadioLanguage.T("Nur " + gap + " auf " + who + "! Bleib in seinem Windschatten.", "Only " + gap + " to " + who + "! Stay in the tow.", "¡Solo " + gap + " a " + who + "! Quédate en su rebufo."),
                    RadioLanguage.T(Cap(who) + " " + gap + " vor dir. Zeig dich in jeder Bremszone.", Cap(who) + " " + gap + " ahead. Show your nose in every braking zone.", Cap(who) + " a " + gap + ". Asoma el morro en cada frenada."),
                    RadioLanguage.T(gap + " zu " + who + ". Geduld, die Lücke kommt.", gap + " to " + who + ". Patience, the gap will come.", gap + " a " + who + ". Paciencia, el hueco llegará."),
                    RadioLanguage.T("Dran an " + who + ", " + gap + ". Mach Druck, Fehler kommen unter Druck.", "On " + who + ", " + gap + ". Pressure him, mistakes come under pressure.", "Pegado a " + who + ", " + gap + ". Presiona, los errores llegan bajo presión."));
            return Pick(variant,
                RadioLanguage.T("Vorn " + who + " bei " + gap + ", das bleibt ungefähr so.", "Ahead " + who + " at " + gap + ", that's about stable.", "Delante " + who + " a " + gap + ", más o menos estable."),
                RadioLanguage.T("Auf " + who + " fehlen " + gap + ", gleiches Tempo.", gap + " to " + who + ", same pace.", "Te faltan " + gap + " hasta " + who + ", mismo ritmo."),
                RadioLanguage.T(Cap(who) + " liegt " + gap + " vorn, stabil.", Cap(who) + " is " + gap + " ahead, steady.", Cap(who) + " va a " + gap + ", estable."),
                RadioLanguage.T("Nach vorn " + gap + " auf " + who + ", keine Bewegung.", gap + " to " + who + ", no movement.", gap + " hasta " + who + ", sin cambios."),
                RadioLanguage.T("Abstand zu " + who + " stabil, " + gap + ".", "Gap to " + who + " stable, " + gap + ".", "Distancia a " + who + " estable, " + gap + "."),
                RadioLanguage.T(Cap(who) + " " + gap + " vorn, ihr fahrt das gleiche Tempo.", Cap(who) + " " + gap + " ahead, you're on the same pace.", Cap(who) + " a " + gap + ", lleváis el mismo ritmo."));
        }

        private static string Rear(RaceSituation x, int avail, string name, int variant)
        {
            string who = string.IsNullOrWhiteSpace(name) ? RadioLanguage.T("der Hintermann", "the car behind", "el de detrás") : name;
            string gap = GermanRadioText.Interval(x.GapBehind);
            if (x.RearRate >= GapTrendWatch.MinRate && x.RearLapsToCatch > 0)
            {
                string rate = GapTrendWatch.Rate(x.RearRate);
                if (x.RearLapsToCatch <= avail)
                    return Pick(variant,
                        RadioLanguage.T("Hinten " + who + ", " + gap + ", er kommt " + rate + " pro Runde näher. Er wird vor der Flagge dran sein, verteidigen.",
                            "Behind, " + who + ", " + gap + ", closing " + rate + " a lap. He'll be on you before the flag, defend.",
                            "Detrás " + who + ", a " + gap + ", se acerca " + rate + " por vuelta. Te alcanzará antes de la bandera, defiende."),
                        RadioLanguage.T(Cap(who) + " holt " + rate + " pro Runde, " + gap + " hinter dir. Linie sauber, keine Lücke lassen.",
                            Cap(who) + " is taking " + rate + " a lap, " + gap + " behind. Clean lines, leave no gap.",
                            Cap(who) + " recorta " + rate + " por vuelta, a " + gap + ". Trazada limpia, sin huecos."),
                        RadioLanguage.T("Von hinten kommt " + who + ", " + gap + ", " + rate + " pro Runde schneller. Bremspunkte sauber treffen.",
                            who + " is coming from behind, " + gap + ", " + rate + " a lap quicker. Hit your braking points.",
                            "Por detrás viene " + who + ", a " + gap + ", " + rate + " por vuelta más rápido. Clava las frenadas."),
                        RadioLanguage.T(Cap(who) + " schließt auf, " + gap + ". Das wird ein Kampf bis zur Linie.",
                            Cap(who) + " is closing, " + gap + ". This will be a fight to the line.",
                            Cap(who) + " se acerca, a " + gap + ". Será una pelea hasta la línea."),
                        RadioLanguage.T("Hinten wird es eng: " + who + " bei " + gap + ", " + rate + " pro Runde. Ruhig verteidigen.",
                            "It's getting tight behind: " + who + " at " + gap + ", " + rate + " a lap. Defend calmly.",
                            "Detrás se complica: " + who + " a " + gap + ", " + rate + " por vuelta. Defiende con calma."),
                            RadioLanguage.T("Achtung hinten: " + who + " " + gap + ", " + rate + " pro Runde schneller. Mach die Tür zu.", "Watch behind: " + who + " " + gap + ", " + rate + " a lap quicker. Close the door.", "Ojo detrás: " + who + " a " + gap + ", " + rate + " por vuelta más rápido. Cierra la puerta."),
                            RadioLanguage.T(Cap(who) + " kommt, " + gap + ". Ruhig bleiben, die Innenseite gehört dir.", Cap(who) + " is coming, " + gap + ". Stay calm, the inside is yours.", Cap(who) + " viene, a " + gap + ". Tranquilo, el interior es tuyo."),
                            RadioLanguage.T("Er kommt, " + who + " bei " + gap + ". Keine Geschenke, sauber verteidigen.", "He's coming, " + who + " at " + gap + ". No gifts, defend clean.", "Viene, " + who + " a " + gap + ". Sin regalos, defiende limpio."));
                return Pick(variant,
                    RadioLanguage.T("Hinten " + who + " kommt " + rate + " pro Runde näher, " + gap + ". Bis zur Flagge reicht es ihm nicht.",
                        "Behind, " + who + " is closing " + rate + " a lap, " + gap + ". It won't be enough for him by the flag.",
                        "Detrás " + who + " se acerca " + rate + " por vuelta, a " + gap + ". No le llega antes de la bandera."),
                    RadioLanguage.T(Cap(who) + " ist " + gap + " zurück und etwas schneller, das hält.",
                        Cap(who) + " is " + gap + " back and a little quicker, it'll hold.",
                        Cap(who) + " está a " + gap + " y algo más rápido, aguanta."),
                    RadioLanguage.T("Von hinten " + who + ", " + gap + ". Er holt auf, aber dein Polster reicht.",
                        "From behind " + who + ", " + gap + ". He's gaining, but your cushion is enough.",
                        "Por detrás " + who + ", a " + gap + ". Recorta, pero tu colchón basta."),
                    RadioLanguage.T(Cap(who) + " bei " + gap + ", " + rate + " pro Runde. Fehlerfrei fahren, dann kommt er nicht ran.",
                        Cap(who) + " at " + gap + ", " + rate + " a lap. Stay clean and he won't get there.",
                        Cap(who) + " a " + gap + ", " + rate + " por vuelta. Sin errores no llega."),
                    RadioLanguage.T("Hinten " + gap + " auf " + who + ". Er wird nicht rechtzeitig dran sein.",
                        gap + " back to " + who + ". He won't get there in time.",
                        gap + " sobre " + who + ". No llegará a tiempo."),
                        RadioLanguage.T(Cap(who) + " holt " + rate + " pro Runde, aber " + gap + " Polster tragen dich ins Ziel.", Cap(who) + " gains " + rate + " a lap, but " + gap + " of cushion gets you home.", Cap(who) + " recorta " + rate + " por vuelta, pero " + gap + " de colchón te llevan a meta."),
                        RadioLanguage.T("Hinten " + who + ", " + gap + ". Ruhig bleiben, das reicht bis zur Flagge.", "Behind, " + who + ", " + gap + ". Stay calm, that's enough to the flag.", "Detrás " + who + ", a " + gap + ". Tranquilo, llega hasta la bandera."),
                        RadioLanguage.T("Polster nach hinten: " + gap + " auf " + who + ". Fehlerfrei heimbringen.", "Cushion behind: " + gap + " to " + who + ". Bring it home without mistakes.", "Colchón detrás: " + gap + " a " + who + ". Llévalo a casa sin errores."));
            }
            if (x.GapBehind <= 1.2f)
                return Pick(variant,
                    RadioLanguage.T(Cap(who) + " sitzt dir mit " + gap + " im Nacken.", Cap(who) + " is right on your tail at " + gap + ".", Cap(who) + " te pisa los talones a " + gap + "."),
                    RadioLanguage.T("Hinten " + who + ", " + gap + ". Keine Fehler jetzt.", "Behind " + who + ", " + gap + ". No mistakes now.", "Detrás " + who + ", a " + gap + ". Nada de errores ahora."),
                    RadioLanguage.T(Cap(who) + " " + gap + " hinter dir, Spiegel im Blick.", Cap(who) + " " + gap + " behind, eyes in the mirrors.", Cap(who) + " a " + gap + ", ojo a los retrovisores."),
                    RadioLanguage.T("Nur " + gap + " auf " + who + ". Bremspunkte sauber.", "Just " + gap + " to " + who + ". Clean braking.", "Solo " + gap + " sobre " + who + ". Frenadas limpias."),
                    RadioLanguage.T(Cap(who) + " klebt hinten dran, " + gap + ". Konzentration!", Cap(who) + " is glued to you, " + gap + ". Focus!", Cap(who) + " va pegado, " + gap + ". ¡Concentración!"),
                    RadioLanguage.T("Nur " + gap + " Luft auf " + who + ". Saubere Linie, keine Lücke.", "Only " + gap + " to " + who + ". Clean line, no gap.", "Solo " + gap + " sobre " + who + ". Trazada limpia, sin huecos."),
                    RadioLanguage.T("Druck von hinten, " + who + " bei " + gap + ". Du hast die Position, halt sie.", "Pressure from behind, " + who + " at " + gap + ". You've got the position, hold it.", "Presión detrás, " + who + " a " + gap + ". Tienes la posición, mantenla."),
                    RadioLanguage.T(Cap(who) + " " + gap + " hinter dir. Innen zumachen, Ausgang sauber.", Cap(who) + " " + gap + " behind. Cover the inside, clean exit.", Cap(who) + " a " + gap + " detrás. Cubre el interior, salida limpia."));
            return Pick(variant,
                RadioLanguage.T("Hinten hast du " + gap + " Luft.", "You've got " + gap + " behind.", "Detrás tienes " + gap + " de margen."),
                RadioLanguage.T("Nach hinten " + gap + ", das reicht.", gap + " back, that's enough.", gap + " por detrás, basta."),
                RadioLanguage.T(Cap(who) + " ist " + gap + " zurück, ruhig nach Hause bringen.", Cap(who) + " is " + gap + " back, bring it home calmly.", Cap(who) + " está a " + gap + ", llévalo a casa con calma."),
                RadioLanguage.T("Hinten " + gap + " Polster.", "A " + gap + " cushion behind.", "Detrás " + gap + " de colchón."),
                RadioLanguage.T(gap + " Luft nach hinten, alles im Griff.", gap + " behind, all under control.", gap + " de margen detrás, todo controlado."),
                RadioLanguage.T("Hinten ist Ruhe, " + gap + " Vorsprung.", "Quiet behind, " + gap + " of a lead.", "Tranquilo detrás, " + gap + " de ventaja."),
                RadioLanguage.T("Nach hinten " + gap + ". Sauber nach Hause.", gap + " behind. Bring it home clean.", gap + " detrás. Llévalo limpio a casa."),
                RadioLanguage.T(Cap(who) + " liegt " + gap + " zurück. Kein Stress.", Cap(who) + " is " + gap + " back. No stress.", Cap(who) + " está a " + gap + ". Sin estrés."));
        }
    }
}
