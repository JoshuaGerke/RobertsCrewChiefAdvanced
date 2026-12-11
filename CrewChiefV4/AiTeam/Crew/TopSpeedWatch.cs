using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CrewChiefV4.AiTeam.Field;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Höchstgeschwindigkeit im Rennen (Rob 23.11.2026: „Topgeschwindigkeiten … vereinzelt was an der Spitze los ist“). Aus dem
    /// Lagebild der Sim: der direkte Gegner vorn oder hinten ist auf der Geraden deutlich schneller oder langsamer (Ben sagt, was
    /// das für Angriff und Verteidigung heißt), und ab und zu, wer in der Klasse den höchsten Topspeed hat. Einmal je Runde geprüft,
    /// mit großem Abstand zwischen den Meldungen.
    /// </summary>
    internal sealed class TopSpeedWatch
    {
        /// <summary>Erst ab dieser Runde: am Start verfälschen Windschatten im Pulk die Spitzenwerte.</summary>
        internal const int StartLap = 3;
        /// <summary>Unterschied zum direkten Gegner, ab dem es für Angriff oder Verteidigung zählt.</summary>
        internal const float RivalDeltaKmh = 5f;
        /// <summary>Größer ist kein echter Unterschied, sondern ein Messfehler (Box, Abflug, Neustart).</summary>
        internal const float ImplausibleDeltaKmh = 40f;
        /// <summary>Nur wenn der Gegner in Reichweite ist; weiter weg ist der Topspeed kein Thema.</summary>
        internal const float MaximumGapSeconds = 2.5f;
        /// <summary>RaceRoom Hockenheim 23.11.: in neun Runden kam keine einzige Topspeed-Meldung durch (Rob nach dem Ziel). Öfter
        /// anbieten; die Meldung wartet bis zu 45 s auf eine Gerade.</summary>
        internal const int RivalEveryLaps = 4, FieldEveryLaps = 6;
        /// <summary>Unterschied zur Klassenspitze, ab dem sie erwähnt wird.</summary>
        internal const float FieldDeltaKmh = 3f;

        /// <summary>RaceRoom Salzburg 24.11. (Rob: „das Höchsttempo wenigstens zweimal im Rennen vergleichen, im ersten Drittel und im
        /// letzten Viertel“): Der Klassenvergleich war zweimal fertig, wartete aber hinter anderem Funk und verfiel; in den letzten
        /// Runden war er gesperrt. Jetzt gibt es zwei feste Termine mit den drei Schnellsten und Robs Wert, die bis zum Ende ihres
        /// Abschnitts gültig bleiben.</summary>
        internal const int FieldStartLap = 2;
        /// <summary>Ende des ersten Drittels (mit etwas Spielraum, falls die Runde knapp darüber endet).</summary>
        internal const double FirstWindowEnd = 0.40;
        /// <summary>Zweiter Termin (0.50, Suzuka 06.12.: Rob wünscht die Ansage nach einem und nach zwei Dritteln).</summary>
        internal const double LastWindowStart = 0.62;

        private int session = -1, lastLap = -1, rivalAheadLap = -99, rivalBehindLap = -99;
        private readonly bool[] fieldSlotDone = new bool[2];
        private ObservedRaceCall call, fieldCall;
        /// <summary>
        /// LMU Algarve 24.11.: Der Vergleich im ersten Drittel wurde zweimal vor dem Abspielen verworfen und war danach verloren.
        /// Ein nicht gesprochener Termin wird mit frischen Werten neu gebildet (höchstens <see cref="FieldRetries"/>-mal),
        /// der erste auch nach seinem Abschnitt, solange das letzte Viertel noch nicht begonnen hat.
        /// </summary>
        internal const int FieldRetries = 3;
        private int fieldCallSlot = -1, retrySlot = -1;
        private readonly int[] fieldTries = new int[2];

        internal void Reset()
        {
            session = -1; lastLap = -1; rivalAheadLap = -99; rivalBehindLap = -99; call = null; fieldCall = null;
            fieldSlotDone[0] = fieldSlotDone[1] = false; fieldCallSlot = retrySlot = -1; fieldTries[0] = fieldTries[1] = 0;
        }

        /// <summary>Anteil des Rennens (0..1) nach Uhr oder Runden; -1 = unbekannt.</summary>
        internal static double Progress(SessionData s)
        {
            if (s == null) return -1;
            if (s.SessionHasFixedTime && s.SessionTotalRunTime > 0 && s.SessionTimeRemaining >= 0)
                return Math.Max(0, Math.Min(1, 1 - s.SessionTimeRemaining / s.SessionTotalRunTime));
            if (s.SessionNumberOfLaps > 0) return Math.Max(0, Math.Min(1, s.CompletedLaps / (double)s.SessionNumberOfLaps));
            return -1;
        }

        /// <summary>Welcher feste Topspeed-Termin gerade offen ist: 0 = erstes Drittel, 1 = letztes Viertel, -1 = keiner.</summary>
        internal static int FieldSlot(SessionData s)
        {
            if (s == null || s.CompletedLaps < FieldStartLap) return -1;
            double p = Progress(s);
            if (p < 0) return s.CompletedLaps >= StartLap ? 0 : -1;
            if (p <= FirstWindowEnd) return 0;
            if (p >= LastWindowStart) return 1;
            return -1;
        }

        /// <summary>Pro Tick: einmal je beendeter Runde mit dem aktuellen Lagebild prüfen.</summary>
        internal void Observe(GameStateData gs, DateTime now, bool names)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; lastLap = s.CompletedLaps; return; }
            if (s.CompletedLaps == lastLap) return;
            lastLap = s.CompletedLaps;
            FieldView view;
            try { view = FieldService.Fresh(2); } catch (Exception) { view = null; }
            Evaluate(gs, view, names, now, TopSpeedBoard.Speedometer());
        }

        /// <param name="speedometerKmh">Robs Sitzungshöchstwert nach Tacho (NaN = unbekannt, dann zählt das Lagebild).</param>
        internal void Evaluate(GameStateData gs, FieldView view, bool names, DateTime now, float speedometerKmh = float.NaN)
        {
            var s = gs.SessionData;
            EvaluateField(gs, view, names, now, speedometerKmh);
            if (call != null && (call.DeliveryStartedUtc != DateTime.MinValue || now > call.ExpiresUtc || call.DeliveryFailed)) call = null;
            if (call != null || s.SessionType != SessionType.Race || s.SessionPhase != SessionPhase.Green || gs.PitData.InPitlane ||
                s.CompletedLaps < StartLap || view == null || view.Player == null || view.Cars == null) return;
            // Arbeitsmappe 0.51, A1: Robs Wert vom Tacho; Gegnerwerte nur, wenn das Lagebild bei Rob zum Tacho passt.
            var board = TopSpeedBoard.Build(view, speedometerKmh);
            float mine = board.Mine;
            if (float.IsNaN(mine) || mine < 60 || !board.FieldTrusted) return;
            int lap = s.CompletedLaps;

            ObservedRaceCall best = null; float bestDelta = 0;
            foreach (bool ahead in new[] { true, false })
            {
                if (lap - (ahead ? rivalAheadLap : rivalBehindLap) < RivalEveryLaps) continue;
                var op = RaceDataTools.Neighbour(gs, ahead);
                if (op == null || op.InPits || !op.CanUseName || !names) continue;
                string name = RadioPhraseCatalog.SafeRivalName(op.DriverRawName);
                if (string.IsNullOrWhiteSpace(name)) continue;
                var car = Match(view, op.DriverRawName);
                if (car == null || car.InPit || float.IsNaN(car.TopSpeed)) continue;
                if (!float.IsNaN(car.GapS) && Math.Abs(car.GapS) > MaximumGapSeconds) continue;
                float delta = car.TopSpeed * 3.6f - mine;
                if (Math.Abs(delta) < RivalDeltaKmh || Math.Abs(delta) > ImplausibleDeltaKmh || Math.Abs(delta) <= Math.Abs(bestDelta)) continue;
                string key = OpponentStopLog.Key(op);
                bool side = ahead;
                bestDelta = delta;
                best = Build(gs, now, "rival-topspeed", RivalText(ahead, delta > 0, name, Kmh(Math.Abs(delta))), 3,
                    live => RaceDataTools.Neighbour(live, side) is OpponentData n && OpponentStopLog.Key(n) == key,
                    "field_top_speed_rival;ahead=" + ahead + ";delta_kmh=" + Kmh(delta));
                best.Evidence += ";side=" + (ahead ? "ahead" : "behind");
            }
            if (best != null)
            {
                if (best.Evidence.EndsWith("side=ahead", StringComparison.Ordinal)) rivalAheadLap = lap; else rivalBehindLap = lap;
                call = best;
                LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, call.Text, call.EventId);
                return;
            }
        }

        /// <summary>Feste Termine: Robs Höchsttempo gegen die drei Schnellsten seiner Klasse.</summary>
        private void EvaluateField(GameStateData gs, FieldView view, bool names, DateTime now, float speedometerKmh)
        {
            var s = gs.SessionData;
            if (fieldCall != null && fieldCall.DeliveryStartedUtc != DateTime.MinValue) { fieldCall = null; retrySlot = -1; }
            if (fieldCall != null && (fieldCall.DeliveryFailed || now > fieldCall.ExpiresUtc)) RetryField(fieldCall.DeliveryFailed ? "not_spoken" : "expired_unspoken");
            if (fieldCall != null || s.SessionType != SessionType.Race || s.SessionPhase != SessionPhase.Green ||
                view == null || view.Player == null || view.Cars == null) return;
            int slot = FieldSlot(s);
            if (slot < 0 && retrySlot == 0 && s.CompletedLaps >= FieldStartLap && Progress(s) >= 0 && Progress(s) < LastWindowStart) slot = 0;
            if (slot < 0 || fieldSlotDone[slot]) return;
            // Arbeitsmappe 0.51, A1 (Suzuka 07.12.: „Speedtrap: 279, 279 und 277. Für dich 254, Platz 20“, Tacho 230): Robs Wert
            // kommt vom Tacho, die Gegner nur, wenn das Lagebild bei Rob selbst stimmt. Sonst bleibt es bei Robs eigenem Vergleich.
            var board = TopSpeedBoard.Build(view, speedometerKmh, c => c.ClassId == view.Player.ClassId && c.Motion != CarMotion.Retired);
            float mine = board.Mine;
            if (float.IsNaN(mine) || mine < 60) return;
            // LMU Algarve 24.11.: „Speedtrap: 269, Ike … 268“ – der Schnellste war ein ausgeschiedener Wagen ohne Namen. Gezählt
            // werden nur Autos, die noch fahren und (mit Namen) zugeordnet werden können.
            // 0.50 (Suzuka 06.12.): In 15 Minuten iRacing kam kein einziger Topspeed-Termin. Autos ohne sprechbaren Namen zählen
            // jetzt mit (nur der Wert), ausgeschiedene weiterhin nicht. Reicht das Feld nicht, kommt Robs eigener Rundenvergleich.
            var ranked = board.Ranked.Where(e => e.Kmh >= 60 && e.Kmh - mine <= ImplausibleDeltaKmh).ToList();
            string own = LapTopSpeedLog.OwnSummary(LapTopSpeedLog.Shared.Laps(s.SessionId), fieldTries[slot] + slot);
            int rank = ranked.FindIndex(e => e.Car.IsPlayer) + 1;
            if (ranked.Count < 2 || rank < 1)
            {
                if (own == null) return;
                fieldSlotDone[slot] = true;
                fieldCallSlot = slot; fieldTries[slot]++;
                fieldCall = Build(gs, now, "field-topspeed", RadioLanguage.Get("top_speed_watch.top_speed_check") + own, 4, null,
                    "own_lap_top_speed;slot=" + (slot == 0 ? "first_third" : "second_third") + ";own_kmh=" + Kmh(mine));
                fieldCall.ExpiresUtc = now.AddSeconds(slot == 0 ? 240 : 600);
                fieldCall.Position = -1;
                LiveDiagnostics.Decision(fieldCall.Topic, "detected", fieldCall.Evidence, fieldCall.Text, fieldCall.EventId);
                return;
            }
            var top = ranked.Take(3).Select(e => new TopSpeedEntry
            {
                Name = e.Car.IsPlayer ? null : SpeakableName(gs, e.Car.Name, names),
                IsPlayer = e.Car.IsPlayer,
                Kmh = Kmh(e.Kmh)
            }).ToList();
            fieldSlotDone[slot] = true;
            fieldCallSlot = slot; fieldTries[slot]++;
            float best = ranked[0].Kmh;
            string text = TopThreeText(top, Kmh(mine), rank, ranked.Count, Kmh(Math.Max(0, best - mine)));
            if (own != null) text += " " + own;
            fieldCall = Build(gs, now, "field-topspeed", text, 4, null,
                "field_top_speed_top3;slot=" + (slot == 0 ? "first_third" : "second_third") + ";top_kmh=" + Kmh(best) + ";own_kmh=" + Kmh(mine) + ";rank=" + rank);
            // Bis zum Ende des Abschnitts gültig: das erste Drittel bis zur Rennmitte, das letzte Viertel bis zur Zielflagge.
            fieldCall.ExpiresUtc = now.AddSeconds(slot == 0 ? 240 : 600);
            // RaceRoom Road America 02.12.: Topspeed verfiel nach jedem Platzwechsel – die Feldliste hängt nicht am eigenen Platz.
            fieldCall.Position = -1;
            LiveDiagnostics.Decision(fieldCall.Topic, "detected", fieldCall.Evidence, fieldCall.Text, fieldCall.EventId);
        }

        internal sealed class TopSpeedEntry { public string Name; public bool IsPlayer; public string Kmh; }

        private static string SpeakableName(GameStateData gs, string raw, bool names)
        {
            if (!names || string.IsNullOrWhiteSpace(raw)) return null;
            var op = gs.OpponentData.Values.FirstOrDefault(o => o != null && SameName(o.DriverRawName, raw));
            if (op == null || !op.CanUseName) return null;
            string name = RadioPhraseCatalog.SafeRivalName(op.DriverRawName);
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }

        /// <summary>Liste „A 249, B 247 und C 246 km/h“; Robs Eintrag heißt „du“, ohne Namen nur die Werte.</summary>
        internal static string TopList(IList<TopSpeedEntry> top)
        {
            var parts = top.Select(e => e.IsPlayer ? RadioLanguage.Get("top_speed_watch.you") + e.Kmh :
                string.IsNullOrWhiteSpace(e.Name) ? e.Kmh : e.Name + " " + e.Kmh).ToList();
            string and = RadioLanguage.Get("top_speed_watch.and");
            string list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + and + parts[parts.Count - 1];
            return list + " km/h";
        }

        /// <summary>Top 3 im Topspeed und Robs Wert, sechs Formulierungen je Sprache (DE/EN/ES).</summary>
        internal static string TopThreeText(IList<TopSpeedEntry> top, string mine, int rank, int total, string behind)
        {
            string list = TopList(top);
            string r = rank.ToString(CultureInfo.InvariantCulture), n = total.ToString(CultureInfo.InvariantCulture);
            if (rank == 1)
                return RadioVariants.Pick("topspeed-top3-own-best",
                    RadioLanguage.Format("top_speed_watch.top_speed_check_you_re_the", list),
                    RadioLanguage.Format("top_speed_watch.class_top_speeds_nobody_is_faster", list),
                    RadioLanguage.Format("top_speed_watch.you_top_the_speed_trap", list),
                    RadioLanguage.Format("top_speed_watch.quick_look_at_the_top_end", list),
                    RadioLanguage.Format("top_speed_watch.top_three_on_speed_the_best", list),
                    RadioLanguage.Format("top_speed_watch.speed_trap_you_re_at_the", list));
            if (rank <= 3)
                return RadioVariants.Pick("topspeed-top3-own-in",
                    RadioLanguage.Format("top_speed_watch.top_speed_check_you_re_p", list, r, n),
                    RadioLanguage.Format("top_speed_watch.class_top_speeds_that_puts_you", list),
                    RadioLanguage.Format("top_speed_watch.quickest_on_the_straight_you_re", list, behind),
                    RadioLanguage.Format("top_speed_watch.quick_look_at_the_top_end_2", list, r),
                    RadioLanguage.Format("top_speed_watch.top_three_on_speed_you_re", list),
                    RadioLanguage.Format("top_speed_watch.speed_trap_p_for_you", list, r));
            return RadioVariants.Pick("topspeed-top3-own-out",
                RadioLanguage.Format("top_speed_watch.top_speed_check_up_front_you", list, mine, r, n),
                RadioLanguage.Format("top_speed_watch.quickest_on_the_straight_you_re_2", list, mine, behind),
                RadioLanguage.Format("top_speed_watch.class_top_speeds_you_re_on", list, mine, r),
                RadioLanguage.Format("top_speed_watch.quick_look_at_the_top_end_3", list, mine, r, n),
                RadioLanguage.Format("top_speed_watch.top_three_on_speed_you_re_2", list, mine, behind),
                RadioLanguage.Format("top_speed_watch.speed_trap_you_ve_got_km", list, mine, r));
        }

        /// <summary>
        /// Hockenheim 25.11.: Der erste Topspeed-Termin verfiel ungehört; der Wiederholversuch aus 0.38 griff nur bei einem
        /// abgebrochenen Abspielen, nicht beim Verfallen. Beides setzt den Termin jetzt neu an (höchstens dreimal).
        /// </summary>
        private void RetryField(string why)
        {
            if (fieldCallSlot >= 0 && fieldTries[fieldCallSlot] < FieldRetries) { fieldSlotDone[fieldCallSlot] = false; retrySlot = fieldCallSlot; }
            LiveDiagnostics.Decision("field-topspeed", "retry", why + ";slot=" + fieldCallSlot + ";tries=" + (fieldCallSlot >= 0 ? fieldTries[fieldCallSlot] : 0));
            fieldCall = null;
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool enabled)
        {
            if (busy || !enabled) return null;
            if (fieldCall != null)
            {
                if (fieldCall.IsValid(gs, now)) { if (fieldCall.TryReserve(now)) return fieldCall; }
                else if (now > fieldCall.ExpiresUtc)
                {
                    LiveDiagnostics.Decision(fieldCall.Topic, "suppressed", "expired", fieldCall.Evidence, fieldCall.EventId);
                    if (fieldCall.DeliveryStartedUtc == DateTime.MinValue) RetryField("expired_unspoken"); else fieldCall = null;
                }
            }
            if (call == null) return null;
            if (!call.IsValid(gs, now))
            {
                if (now > call.ExpiresUtc) { LiveDiagnostics.Decision(call.Topic, "suppressed", "expired", call.Evidence, call.EventId); call = null; }
                return null;
            }
            return call.TryReserve(now) ? call : null;
        }

        private static FieldCarView Match(FieldView view, string rawName) =>
            view.Cars.FirstOrDefault(c => c != null && !c.IsPlayer && SameName(c.Name, rawName));

        private static bool SameName(string a, string b) =>
            !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
            string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        private static string Kmh(float v) => ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture);

        private static ObservedRaceCall Build(GameStateData gs, DateTime now, string topic, string text, int priority,
            Func<GameStateData, bool> still, string evidence)
        {
            var s = gs.SessionData;
            int position = s.ClassPosition;
            return new ObservedRaceCall
            {
                Topic = topic, Text = text, Evidence = evidence, Member = TeamMember.Ben, Priority = priority,
                Position = position, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now,
                ExpiresUtc = now.AddSeconds(45), AdditionalValidity = still
            };
        }

        private static string Cap(string who) => string.IsNullOrEmpty(who) ? who : char.ToUpperInvariant(who[0]) + who.Substring(1);

        /// <summary>Direkter Gegner auf der Geraden schneller oder langsamer, je fünf Formulierungen (DE/EN/ES).</summary>
        internal static string RivalText(bool ahead, bool rivalFaster, string who, string d)
        {
            string Who = Cap(who);
            if (ahead && rivalFaster)
                return RadioVariants.Pick("topspeed-front-faster",
                    RadioLanguage.Format("top_speed_watch.is_km_h_quicker_than_you", Who, d),
                    RadioLanguage.Format("top_speed_watch.km_h_more_top_speed_for", d, who),
                    RadioLanguage.Format("top_speed_watch.for_info_has_km_h_more", who, d),
                    RadioLanguage.Format("top_speed_watch.pulls_km_h_on_you_down", Who, d),
                    RadioLanguage.Format("top_speed_watch.top_speed_check_is_km_h", who, d));
            if (ahead)
                return RadioVariants.Pick("topspeed-front-slower",
                    RadioLanguage.Format("top_speed_watch.is_km_h_down_on_you_chance", Who, who, d),
                    RadioLanguage.Format("top_speed_watch.you_re_km_h_faster_than", d, who),
                    RadioLanguage.Format("top_speed_watch.you_ve_got_km_h_more", d, who),
                    RadioLanguage.Format("top_speed_watch.is_km_h_slower_on_the", Who, d),
                    RadioLanguage.Format("top_speed_watch.km_h_top_speed_advantage_for", d, who));
            if (rivalFaster)
                return RadioVariants.Pick("topspeed-rear-faster",
                    RadioLanguage.Format("top_speed_watch.behind_you_has_km_h_more", Who, d),
                    RadioLanguage.Format("top_speed_watch.heads_up_is_km_h_faster", who, d),
                    RadioLanguage.Format("top_speed_watch.km_h_more_top_end_for", d, who),
                    RadioLanguage.Format("top_speed_watch.has_km_h_more_on_the", Who, d),
                    RadioLanguage.Format("top_speed_watch.the_car_behind_has_km_h", who, d));
            return RadioVariants.Pick("topspeed-rear-slower",
                RadioLanguage.Format("top_speed_watch.is_km_h_down_on_you_safe", Who, who, d),
                RadioLanguage.Format("top_speed_watch.you_re_km_h_faster_than_2", d, who),
                RadioLanguage.Format("top_speed_watch.has_km_h_less_top_speed", Who, d),
                RadioLanguage.Format("top_speed_watch.km_h_top_speed_advantage_over", d, who),
                RadioLanguage.Format("top_speed_watch.is_km_h_slower_on_the_2", Who, d));
        }

        /// <summary>Höchster Topspeed der Klasse, je fünf Formulierungen (DE/EN/ES).</summary>
        internal static string FieldText(bool mineIsBest, string who, string top, string mine, string d)
        {
            if (mineIsBest)
                return RadioVariants.Pick("topspeed-field-own",
                    RadioLanguage.Format("top_speed_watch.you_ve_got_the_highest_top", top),
                    RadioLanguage.Format("top_speed_watch.nobody_is_faster_than_you_on", top),
                    RadioLanguage.Format("top_speed_watch.top_speed_list_you_re_at", top),
                    RadioLanguage.Format("top_speed_watch.km_h_that_s_the_best", top),
                    RadioLanguage.Format("top_speed_watch.you_re_the_quickest_on_the", top));
            string Who = Cap(who);
            return RadioVariants.Pick("topspeed-field-other",
                RadioLanguage.Format("top_speed_watch.highest_top_speed_in_the_class", who, top, mine),
                RadioLanguage.Format("top_speed_watch.is_the_quickest_on_the_straight", Who, top, d),
                RadioLanguage.Format("top_speed_watch.top_speed_list_leads_with_km", who, top, mine),
                RadioLanguage.Format("top_speed_watch.on_the_straight_is_top_with", who, top, mine),
                RadioLanguage.Format("top_speed_watch.top_speed_in_the_class_belongs", who, top, d));
        }
    }
}
