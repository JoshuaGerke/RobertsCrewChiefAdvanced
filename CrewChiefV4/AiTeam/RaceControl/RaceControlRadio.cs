using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Was aus einer Rennleitungs-Meldung gesagt wird: Pflichtmeldungen (Strafe, Disqualifikation, Startvergehen, Box zu/offen,
    /// Abkürzen mit Frist) mit hoher Priorität, Hintergrund (Vorfallart, Grund für Gelb, Fast Repair) nur in Chronik und Lagebild.
    /// Eigene Formulierungen in DE/EN/ES; die zuletzt gehörte wird gemieden.
    /// </summary>
    internal static class RaceControlRadio
    {
        internal sealed class Line
        {
            public string Topic, Text;
            public TeamMember Member;
            public int Priority;
            public double ValidSeconds = 15;
        }

        private static string T(string de, string en, string es) => RadioLanguage.T(de, en, es);
        private static string N(double v) => Math.Abs(v - Math.Round(v)) < .05
            ? ((int)Math.Round(v)).ToString(RadioLanguage.Culture) : RadioLanguage.Num(v, "0.0");

        private static Line L(string topic, TeamMember member, int priority, double valid, params string[] options) =>
            new Line { Topic = "warning-rc-" + topic, Member = member, Priority = priority, ValidSeconds = valid, Text = RadioVariants.Pick("rc2-" + topic, options) };

        /// <summary>Funkzeile oder null (nur Chronik und Lagebild).</summary>
        internal static Line Call(RaceControlEvent e, GameStateData gs)
        {
            if (e == null) return null;
            switch (e.Code)
            {
                case "dq":
                    return L("dq", TeamMember.Ben, 9, 30,
                        T("Die Rennleitung hat uns disqualifiziert. Bring das Auto ruhig an die Box.", "Race control has disqualified us. Bring the car back to the pits calmly.", "Dirección de carrera nos ha descalificado. Lleva el coche a boxes con calma."),
                        T("Disqualifikation gemeldet. Das Rennen ist für uns vorbei, sicher reinkommen.", "Disqualification confirmed. Our race is over, come in safely.", "Descalificación confirmada. Se acabó la carrera, entra con seguridad."),
                        T("Schlechte Nachricht: Wir sind disqualifiziert. Langsam an die Box.", "Bad news: we're disqualified. Slowly back to the pits.", "Mala noticia: estamos descalificados. Despacio a boxes."),
                        T("Wir sind raus, Disqualifikation. Kein Risiko mehr, ab an die Box.", "We're out, disqualified. No more risks, into the pits.", "Estamos fuera, descalificados. Sin riesgos, a boxes."),
                        T("Disqualifiziert. Kein Risiko mehr, ruhig zurück an die Box.", "Disqualified. No more risk, bring it calmly back to the pits.", "Descalificados. Sin riesgos, vuelve a boxes con calma."),
                        T("Das war's für heute, Disqualifikation. Auto sicher abstellen.", "That's it for today, disqualification. Park the car safely.", "Se acabó por hoy, descalificación. Deja el coche con seguridad."));
                case "start-jump":
                    return L("start-offence", TeamMember.Ben, 9, 20,
                        T("Frühstart registriert. Die Strafe kommt, sobald unsere Gruppe grün hat.", "Jump start recorded. The penalty comes once our group goes green.", "Salida anticipada registrada. La sanción llega cuando nuestro grupo tenga verde."),
                        T("Achtung, die Rennleitung hat einen Frühstart notiert. Rechne mit einer Strafe.", "Careful, race control has noted a jump start. Expect a penalty.", "Atención, dirección de carrera ha anotado salida anticipada. Cuenta con sanción."),
                        T("Das war zu früh. Frühstart gemeldet, die Strafe folgt.", "That was too early. Jump start reported, penalty to follow.", "Fue demasiado pronto. Salida anticipada, habrá sanción."),
                        T("Frühstart laut Rennleitung. Konzentrier dich aufs Rennen, die Strafe nehmen wir mit.", "Race control says jump start. Focus on the race, we'll take the penalty.", "Dirección de carrera dice salida anticipada. Céntrate en la carrera, cumpliremos la sanción."),
                        T("Frühstart notiert. Abhaken, wir fahren unser Rennen.", "Jump start noted. Let it go, we race our race.", "Salida anticipada anotada. Olvídalo, hacemos nuestra carrera."),
                        T("Die Rennleitung hat den Start gesehen, Frühstart. Strafe kommt, Kopf bleibt vorn.", "Race control saw the start, jump start. Penalty's coming, head stays forward.", "Dirección de carrera vio la salida, salida anticipada. Llega sanción, cabeza adelante."));
                case "start-side":
                    return L("start-offence", TeamMember.Ben, 9, 20,
                        T("Falsche Seite in der Formation. Sofort zurück auf deine Seite, die Rennleitung hat es notiert.", "Wrong side in the formation. Back to your side now, race control has noted it.", "Lado equivocado en la formación. Vuelve a tu lado ya, dirección de carrera lo ha anotado."),
                        T("Achtung, du bist auf der falschen Seite. Das gibt beim Grün eine Strafe.", "Careful, you're on the wrong side. That's a penalty at the green.", "Cuidado, vas por el lado equivocado. Eso es sanción con la verde."),
                        T("Formation: falsche Seite. Zurück auf deine Spur, bevor es grün wird.", "Formation: wrong side. Back to your lane before the green.", "Formación: lado equivocado. Vuelve a tu carril antes de la verde."),
                        T("Die Rennleitung meldet falsche Seite. Jetzt korrigieren, sonst gibt es eine Strafe.", "Race control reports wrong side. Correct it now or it's a penalty.", "Dirección de carrera indica lado equivocado. Corrígelo ya o habrá sanción."),
                        T("Du stehst auf der falschen Seite. Zurück in deine Reihe, schnell.", "You're on the wrong side. Back into your row, quickly.", "Estás en el lado equivocado. Vuelve a tu fila, rápido."),
                        T("Formation: andere Seite! Korrigieren, bevor es grün wird.", "Formation: other side! Fix it before the green.", "Formación: ¡el otro lado! Corrígelo antes del verde."));
                case "formation-side":
                    bool left = e.Count == 0;
                    return L("formation-side", TeamMember.Sara, 6, 20,
                        left ? T("Formation: Bleib auf der linken Seite.", "Formation: stay on the left side.", "Formación: mantente en el lado izquierdo.")
                             : T("Formation: Bleib auf der rechten Seite.", "Formation: stay on the right side.", "Formación: mantente en el lado derecho."),
                        left ? T("Unsere Seite in der Formation ist links.", "Our side in the formation is the left.", "Nuestro lado en la formación es el izquierdo.")
                             : T("Unsere Seite in der Formation ist rechts.", "Our side in the formation is the right.", "Nuestro lado en la formación es el derecho."),
                        left ? T("Bleib links.", "Stay left.", "Por la izquierda.") : T("Bleib rechts.", "Stay right.", "Por la derecha."),
                        left ? T("Formation links.", "Formation left.", "Formación por la izquierda.") : T("Formation rechts.", "Formation right.", "Formación por la derecha."));
                case "pitlane-start":
                    if (double.IsNaN(e.Value)) return null;
                    string sec = N(e.Value);
                    return L("pitlane-start", TeamMember.Ben, 6, Math.Min(30, Math.Max(5, e.Value)),
                        T("Boxengassenstart. In " + sec + " Sekunden darfst du raus.", "Pit lane start. You can go in " + sec + " seconds.", "Salida desde boxes. Puedes salir en " + sec + " segundos."),
                        T("Wir starten aus der Box, Freigabe in " + sec + " Sekunden.", "We start from the pits, release in " + sec + " seconds.", "Salimos desde boxes, liberación en " + sec + " segundos."),
                        T("Start aus der Boxengasse, noch " + sec + " Sekunden.", "Pit lane start, " + sec + " seconds to go.", "Salida desde el pit lane, faltan " + sec + " segundos."),
                        T("Warten in der Box, in " + sec + " Sekunden geht es los.", "Waiting in the pits, we go in " + sec + " seconds.", "Esperando en boxes, salimos en " + sec + " segundos."),
                        T("Noch " + sec + " Sekunden, dann Freigabe aus der Box.", sec + " seconds, then you're released from the pits.", sec + " segundos y te liberan de boxes."),
                        T("Boxenstart, " + sec + " Sekunden. Bereit machen.", "Pit start, " + sec + " seconds. Get ready.", "Salida de boxes, " + sec + " segundos. Prepárate."));
                case "meatball":
                    return L("meatball", TeamMember.Ben, 8, 30,
                        T("Technische Flagge für uns. Komm an die Box, der Schaden muss repariert werden.", "Meatball flag for us. Box, the damage has to be repaired.", "Bandera técnica para nosotros. A boxes, hay que reparar el daño."),
                        T("Die Rennleitung zeigt uns die Technik-Flagge. Diese Runde rein.", "Race control is showing us the meatball. In this lap.", "Dirección de carrera nos muestra la bandera técnica. Entra esta vuelta."),
                        T("Schwarze Flagge mit orangem Punkt für uns. Reparatur nötig, ab an die Box.", "Black and orange flag for us. Repair needed, box now.", "Bandera negra con círculo naranja. Hay que reparar, a boxes."),
                        T("Technik-Flagge. Rein in die Box, sobald es geht.", "Meatball flag. Box as soon as you can.", "Bandera técnica. A boxes en cuanto puedas."),
                        T("Reparaturflagge für uns. Rein in die Box.", "Repair flag for us. Into the pits.", "Bandera de reparación. A boxes."),
                        T("Wir müssen den Schaden beheben, Technik-Flagge. Box diese Runde.", "We have to fix the damage, meatball flag. Box this lap.", "Hay que reparar el daño, bandera técnica. Boxes esta vuelta."));
                case "red":
                    return L("red", TeamMember.Sara, 9, 20,
                        T("Rote Flagge! Session unterbrochen, langsam und vorsichtig weiter.", "Red flag! Session stopped, slow down and take care.", "¡Bandera roja! Sesión detenida, despacio y con cuidado."),
                        T("Rot, Rot! Tempo raus, die Session ist gestoppt.", "Red, red! Slow down, the session is stopped.", "¡Roja, roja! Reduce, la sesión está parada."),
                        T("Rote Flagge. Runter vom Gas.", "Red flag. Off the throttle.", "Bandera roja. Levanta."),
                        T("Rot! Langsam, Session gestoppt.", "Red! Slow, session stopped.", "¡Roja! Despacio, sesión parada."),
                        T("Rot! Alles raus, Session gestoppt.", "Red! Back off, session stopped.", "¡Roja! Afloja, sesión parada."),
                        T("Rote Flagge. Ganz ruhig, langsam weiter.", "Red flag. Nice and calm, slowly on.", "Bandera roja. Con calma, despacio."));
                case "slippery":
                    return L("slippery", TeamMember.Sara, 7, 20,
                        T("Achtung, rutschige Strecke voraus. Öl oder Schmutz, vorsichtig.", "Careful, slippery track ahead. Oil or debris, take care.", "Cuidado, pista resbaladiza delante. Aceite o suciedad, con cuidado."),
                        T("Rutschflagge, da vorne ist es glatt.", "Slippery surface flag, it's greasy up ahead.", "Bandera de pista resbaladiza, delante está deslizante."),
                        T("Glatt voraus, Öl möglich.", "Slippery ahead, possible oil.", "Resbala delante, posible aceite."),
                        T("Rutschig vorne. Vorsicht.", "Greasy ahead. Careful.", "Deslizante delante. Cuidado."),
                        T("Glatt da vorne, sanft am Gas.", "Slippery up ahead, gentle on the throttle.", "Resbala ahí delante, suave con el gas."),
                        T("Öl voraus möglich. Linie anpassen.", "Possible oil ahead. Adjust your line.", "Posible aceite delante. Ajusta la trazada."));
                case "warning":
                    return L("warning", TeamMember.Ben, 8, 20,
                        T("Verwarnung der Rennleitung wegen unsportlichen Verhaltens. Sauber bleiben, sonst gibt es eine Strafe.", "Race control warning for unsporting behaviour. Keep it clean or it's a penalty.", "Advertencia de dirección de carrera por conducta antideportiva. Limpio o habrá sanción."),
                        T("Schwarz-weiße Flagge für uns, das ist die letzte Warnung.", "Black and white flag for us, that's the last warning.", "Bandera blanca y negra para nosotros, es el último aviso."),
                        T("Die Rennleitung verwarnt uns. Ab jetzt ganz sauber fahren.", "Race control has warned us. Totally clean from here.", "Dirección de carrera nos advierte. A partir de ahora, totalmente limpio."),
                        T("Letzte Warnung von der Rennleitung. Kein Risiko mehr im Zweikampf.", "Final warning from race control. No more risks in battles.", "Último aviso de dirección de carrera. Sin riesgos en los duelos."),
                        T("Verwarnung für unser Verhalten. Ab jetzt blitzsauber.", "Warning for our conduct. Spotless from here.", "Aviso por conducta. A partir de ahora, impecable."),
                        T("Schwarz-weiß für uns. Die nächste Aktion wäre eine Strafe.", "Black and white for us. The next one would be a penalty.", "Blanco y negro para nosotros. La próxima sería sanción."));
                case "cut-giveback":
                    string gained = double.IsNaN(e.Value) ? null : N(e.Value);
                    string metres = e.Remaining > 0 ? e.Remaining.ToString(RadioLanguage.Culture) : null;
                    string deadline = metres == null ? "" : T(" Du hast noch " + metres + " Meter dafür.", " You have " + metres + " metres to do it.", " Tienes " + metres + " metros para hacerlo.");
                    string what = gained == null ? T("Zeit", "time", "tiempo") : gained + T(" Sekunden", " seconds", " segundos");
                    return L("cut-giveback", TeamMember.Mik, 8, 15,
                        T("Abgekürzt und " + what + " gewonnen. Gib die Zeit zurück, sonst gibt es eine Strafe." + deadline, "You cut and gained " + what + ". Give it back or it's a penalty." + deadline, "Recortaste y ganaste " + what + ". Devuélvelo o habrá sanción." + deadline),
                        T("Track Limits: " + what + " zu viel. Zurücknehmen." + deadline, "Track limits: " + what + " too much. Lift and give it back." + deadline, "Límites de pista: " + what + " de más. Levanta y devuélvelo." + deadline),
                        T("Vorteil durchs Abkürzen: " + what + ". Lass die Zeit liegen." + deadline, "Advantage from cutting: " + what + ". Give that time back." + deadline, "Ventaja por recortar: " + what + ". Devuelve ese tiempo." + deadline),
                        T("Das war über die Linie, " + what + " gewonnen. Kurz lupfen und zurückgeben." + deadline, "That was over the line, " + what + " gained. Lift briefly and give it back." + deadline, "Eso fue fuera de pista, " + what + " ganados. Levanta un poco y devuélvelo." + deadline),
                        T("Abkürzung bringt " + what + ". Zeit zurückgeben, sonst Strafe." + deadline, "The cut gained " + what + ". Give it back or it's a penalty." + deadline, "El recorte te dio " + what + ". Devuélvelo o habrá sanción." + deadline),
                        T(what + " durchs Abkürzen gewonnen. Kurz Gas weg." + deadline, what + " gained by cutting. Lift briefly." + deadline, what + " ganados al recortar. Levanta un momento." + deadline));
                case "cut-penalty":
                    if (double.IsNaN(e.Value)) return null;
                    string total = N(e.Value);
                    return L("cut-penalty", TeamMember.Ben, 8, 20,
                        T("Strafzeit fürs Abkürzen, jetzt insgesamt " + total + " Sekunden.", "Time penalty for cutting, now " + total + " seconds in total.", "Penalización por recortar, ahora " + total + " segundos en total."),
                        T("Die Rennleitung rechnet uns " + total + " Sekunden fürs Abkürzen an.", "Race control is adding " + total + " seconds for cutting.", "Dirección de carrera nos suma " + total + " segundos por recortar."),
                        T("Abkürzen kostet uns jetzt " + total + " Sekunden Strafzeit.", "Cutting is now costing us " + total + " seconds of penalty time.", "Recortar nos cuesta ya " + total + " segundos de sanción."),
                        T("Strafzeit steht bei " + total + " Sekunden. Track Limits ab jetzt respektieren.", "Penalty time is at " + total + " seconds. Respect track limits from here.", "La sanción va en " + total + " segundos. Respeta los límites desde ahora."),
                        T(total + " Sekunden Strafzeit fürs Abkürzen. Innerhalb der Linien bleiben.", total + " seconds of penalty for cutting. Stay within the lines.", total + " segundos de sanción por recortar. Dentro de las líneas."),
                        T("Strafkonto Abkürzen: " + total + " Sekunden.", "Cutting penalty total: " + total + " seconds.", "Sanción acumulada por recortar: " + total + " segundos."));
                case "input-lock":
                    string lockS = double.IsNaN(e.Value) ? null : N(e.Value);
                    return L("input-lock", TeamMember.Ben, 8, 10,
                        lockS == null ? T("Kollisionsstrafe: Die Eingaben sind kurz gesperrt.", "Collision penalty: your inputs are locked for a moment.", "Sanción por colisión: los mandos están bloqueados un momento.")
                                      : T("Kollisionsstrafe: Die Eingaben sind " + lockS + " Sekunden gesperrt.", "Collision penalty: inputs locked for " + lockS + " seconds.", "Sanción por colisión: mandos bloqueados " + lockS + " segundos."),
                        T("Die Rennleitung sperrt uns nach dem Kontakt kurz. Ruhig bleiben.", "Race control has locked us briefly after the contact. Stay calm.", "Dirección de carrera nos bloquea un momento tras el contacto. Tranquilo."),
                        T("Nach dem Kontakt sperrt die Rennleitung kurz die Eingaben. Gleich geht es weiter.", "After the contact race control locks the inputs briefly. We go again shortly.", "Tras el contacto, dirección de carrera bloquea los mandos un momento. Enseguida seguimos."),
                        T("Kurze Sperre nach dem Kontakt. Gleich wieder Feuer frei.", "Short lock after the contact. Back on it in a moment.", "Bloqueo breve tras el contacto. En nada volvemos."),
                        T("Sperre wegen Kontakt. Ruhig, gleich hast du das Auto wieder.", "Lock for the contact. Easy, you'll have the car back shortly.", "Bloqueo por el contacto. Tranquilo, enseguida tienes el coche."),
                        lockS == null ? T("Eingaben kurz gesperrt, Kollisionsstrafe. Durchatmen.", "Inputs locked briefly, collision penalty. Breathe.", "Mandos bloqueados un momento, sanción por colisión. Respira.") : T("Kollisionsstrafe, " + lockS + " Sekunden Sperre. Durchatmen.", "Collision penalty, " + lockS + " second lock. Breathe.", "Sanción por colisión, " + lockS + " segundos de bloqueo. Respira."));
                case "fcy-pits-closed":
                    return L("fcy-pits", TeamMember.Ben, 8, 20,
                        T("Box ist geschlossen. Jetzt nicht reinfahren.", "Pits are closed. Don't come in now.", "Boxes cerrados. No entres ahora."),
                        T("Achtung, Boxengasse zu. Draußen bleiben.", "Careful, pit lane closed. Stay out.", "Atención, pit lane cerrado. Quédate fuera."),
                        T("Boxengasse geschlossen. Nicht reinfahren.", "Pit lane closed. Don't come in.", "Pit lane cerrado. No entres."),
                        T("Box zu unter Gelb. Wir bleiben draußen.", "Pits closed under yellow. We stay out.", "Boxes cerrados con amarilla. Nos quedamos fuera."),
                        T("Box zu. Bleib draußen.", "Pits closed. Stay out.", "Boxes cerrados. Quédate fuera."),
                        T("Nicht reinkommen, die Box ist geschlossen.", "Don't come in, the pit lane is closed.", "No entres, el pit lane está cerrado."));
                case "fcy-pits-lead-lap":
                    return L("fcy-pits", TeamMember.Ben, 7, 20,
                        T("Box offen, aber nur für Autos in der Führungsrunde.", "Pits open, but only for cars on the lead lap.", "Boxes abiertos, solo para coches en la vuelta del líder."),
                        T("Die Box öffnet zuerst für die Führungsrunde.", "Pits open first for the lead lap.", "Boxes abren primero para la vuelta del líder."),
                        T("Box nur für Autos in der Führungsrunde offen.", "Pits open for lead-lap cars only.", "Boxes abiertos solo para coches en la vuelta del líder."),
                        T("Achtung: Box offen, aber nur Führungsrunde.", "Careful: pits open, but lead lap only.", "Atención: boxes abiertos, pero solo vuelta del líder."),
                        T("Box öffnet erst für die Führungsrunde.", "Pits open for the lead lap first.", "Boxes abiertos primero para la vuelta del líder."),
                        T("Nur Führungsrunde darf jetzt rein.", "Only the lead lap can pit now.", "Ahora solo entran los de la vuelta del líder."));
                case "fcy-pits-open":
                    return L("fcy-pits", TeamMember.Ben, 7, 20,
                        T("Box ist jetzt offen.", "Pits are open now.", "Boxes abiertos ahora."),
                        T("Boxengasse wieder offen, wenn wir reinwollen.", "Pit lane open again if we want to stop.", "Pit lane abierto otra vez si queremos parar."),
                        T("Boxengasse ist offen.", "Pit lane is open.", "El pit lane está abierto."),
                        T("Box offen. Wenn wir stoppen wollen, jetzt geht es.", "Pits open. If we want to stop, now we can.", "Boxes abiertos. Si queremos parar, ahora se puede."),
                        T("Box frei, wenn wir wollen.", "Pits are open if we want them.", "Boxes libres si queremos."),
                        T("Die Boxengasse ist auf.", "The pit lane is open.", "El pit lane está abierto."));
                case "fcy-last-lap-next":
                    return L("fcy-last", TeamMember.Sara, 7, 30,
                        T("Das Safety Car kommt nächste Runde rein.", "The safety car comes in next lap.", "El coche de seguridad entra la próxima vuelta."),
                        T("Noch eine Runde unter Gelb, dann wird neu gestartet.", "One more lap under yellow, then the restart.", "Una vuelta más bajo amarilla y luego la relanzada."),
                        T("Nächste Runde geht das Safety Car rein.", "Safety car in next lap.", "El coche de seguridad entra en la próxima."),
                        T("Noch eine Runde Gelb.", "One more lap of yellow.", "Una vuelta más de amarilla."),
                        T("Safety Car geht am Ende der nächsten Runde raus.", "Safety car is in at the end of next lap.", "El coche de seguridad entra al final de la próxima vuelta."),
                        T("Eine Runde noch hinter dem Safety Car.", "One more lap behind the safety car.", "Una vuelta más detrás del coche de seguridad."));
                case "fcy-last-lap":
                case "one-to-green":
                    return L("fcy-last", TeamMember.Sara, 8, 30,
                        T("Letzte Runde unter Gelb. Bereit machen für den Restart.", "Last lap under yellow. Get ready for the restart.", "Última vuelta bajo amarilla. Prepárate para la relanzada."),
                        T("Restart kommt. Reifen warm halten, Abstand im Blick.", "Restart coming. Keep the tyres warm, watch the gap.", "Llega la relanzada. Mantén los neumáticos calientes, vigila la distancia."),
                        T("Gleich Restart. Bereit sein.", "Restart soon. Be ready.", "Relanzada enseguida. Prepárate."),
                        T("Letzte Gelbrunde. Restart vorbereiten.", "Last yellow lap. Prepare for the restart.", "Última vuelta de amarilla. Prepara la relanzada."),
                        T("Restart diese Runde. Konzentration!", "Restart this lap. Focus!", "Relanzada esta vuelta. ¡Concentración!"),
                        T("Letzte Runde Gelb. Reifen und Bremsen warm, dann geht's los.", "Last lap of yellow. Tyres and brakes warm, then we go.", "Última vuelta de amarilla. Neumáticos y frenos calientes, y a correr."));
                case "rival-penalty":
                    if (gs == null || e.Car == null) return null;
                    var front = RaceDataTools.Neighbour(gs, true);
                    var rear = RaceDataTools.Neighbour(gs, false);
                    bool ahead = front != null && front.DriverRawName == e.Car, behind = rear != null && rear.DriverRawName == e.Car;
                    if (!ahead && !behind) return null;
                    return L("rival-penalty", TeamMember.Ben, 5, 20,
                        ahead ? T("Der Wagen vor dir hat eine Strafe bekommen.", "The car ahead of you has been given a penalty.", "El coche de delante ha recibido una sanción.")
                              : T("Der Wagen hinter dir hat eine Strafe bekommen.", "The car behind you has been given a penalty.", "El coche de detrás ha recibido una sanción."),
                        ahead ? T("Strafe für deinen Vordermann. Dranbleiben.", "Penalty for the car in front. Stay with him.", "Sanción para el de delante. No le pierdas.")
                              : T("Strafe für deinen Hintermann. Sauber weiterfahren.", "Penalty for the car behind. Keep it clean.", "Sanción para el de detrás. Sigue limpio."),
                        ahead ? T("Dein Vordermann hat eine Strafe kassiert.", "The car in front has picked up a penalty.", "El de delante se ha llevado una sanción.") : T("Dein Hintermann hat eine Strafe kassiert.", "The car behind has picked up a penalty.", "El de detrás se ha llevado una sanción."),
                        ahead ? T("Vorne gibt es eine Strafe. Druck machen.", "Penalty for the car ahead. Keep the pressure on.", "Sanción para el de delante. Mantén la presión.") : T("Hinten gibt es eine Strafe. Fehlerfrei bleiben.", "Penalty for the car behind. Stay mistake-free.", "Sanción para el de detrás. Sin errores."));
            }
            return null;
        }

        /// <summary>Gilt die Meldung beim Sprechen noch?</summary>
        internal static Func<GameStateData, bool> StillCurrent(RaceControlEvent e)
        {
            switch (e.Code)
            {
                case "fcy-pits-closed": return live => live.FlagData.fcyPhase == FullCourseYellowPhase.PITS_CLOSED;
                case "fcy-pits-lead-lap": return live => live.FlagData.fcyPhase == FullCourseYellowPhase.PITS_OPEN_LEAD_LAP_VEHICLES;
                case "fcy-pits-open": return live => live.FlagData.fcyPhase == FullCourseYellowPhase.PITS_OPEN;
                case "fcy-last-lap-next": return live => live.FlagData.fcyPhase == FullCourseYellowPhase.LAST_LAP_NEXT;
                case "fcy-last-lap": return live => live.FlagData.fcyPhase == FullCourseYellowPhase.LAST_LAP_CURRENT;
                case "cut-giveback": return live => { var s = AceRaceControlDetector.Read(live); return !s.Valid || s.CutDelta > .05f; };
                case "formation-side": return live => { var s = R3ERaceControlDetector.Read(live); return !s.Valid || s.StartPhase == 0; };
                case "pitlane-start": return live => live.PitData.InPitlane;
                case "meatball": return live => !live.PitData.InPitlane;
                default: return live => true;
            }
        }
    }
}
