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

        private static string N(double v) => Math.Abs(v - Math.Round(v)) < .05
            ? ((int)Math.Round(v)).ToString(RadioLanguage.Culture) : RadioLanguage.Num(v, "0.0");

        private static Line L(string topic, TeamMember member, int priority, double valid, string key, params object[] args)
        {
            string raw = RadioVariants.Pick("rc2-" + topic, RadioLanguage.Pick(key));
            string text = args != null && args.Length > 0 ? string.Format(RadioLanguage.Culture, raw, args) : raw;
            return new Line { Topic = "warning-rc-" + topic, Member = member, Priority = priority, ValidSeconds = valid, Text = text };
        }

        /// <summary>Funkzeile oder null (nur Chronik und Lagebild).</summary>
        internal static Line Call(RaceControlEvent e, GameStateData gs)
        {
            if (e == null) return null;
            switch (e.Code)
            {
                case "dq":
                    return L("dq", TeamMember.Ben, 9, 30, "race_control_radio.dq");
                case "start-jump":
                    return L("start-offence", TeamMember.Ben, 9, 20, "race_control_radio.start_jump");
                case "start-side":
                    return L("start-offence", TeamMember.Ben, 9, 20, "race_control_radio.start_side");
                case "formation-side":
                    return L("formation-side", TeamMember.Sara, 6, 20,
                        e.Count == 0 ? "race_control_radio.formation_side_left" : "race_control_radio.formation_side_right");
                case "pitlane-start":
                    if (double.IsNaN(e.Value)) return null;
                    return L("pitlane-start", TeamMember.Ben, 6, Math.Min(30, Math.Max(5, e.Value)), "race_control_radio.pitlane_start", N(e.Value));
                case "meatball":
                    return L("meatball", TeamMember.Ben, 8, 30, "race_control_radio.meatball");
                case "red":
                    return L("red", TeamMember.Sara, 9, 20, "race_control_radio.red");
                case "slippery":
                    return L("slippery", TeamMember.Sara, 7, 20, "race_control_radio.slippery");
                case "warning":
                    return L("warning", TeamMember.Ben, 8, 20, "race_control_radio.warning");
                case "cut-giveback":
                    string gained = double.IsNaN(e.Value) ? null : N(e.Value);
                    string metres = e.Remaining > 0 ? e.Remaining.ToString(RadioLanguage.Culture) : null;
                    string deadline = metres == null ? "" : RadioLanguage.Format("race_control_radio.cut_giveback_deadline", metres);
                    string what = gained == null
                        ? RadioLanguage.Get("race_control_radio.cut_giveback_time")
                        : RadioLanguage.Format("race_control_radio.cut_giveback_seconds", gained);
                    return L("cut-giveback", TeamMember.Mik, 8, 15, "race_control_radio.cut_giveback", what, deadline);
                case "cut-penalty":
                    if (double.IsNaN(e.Value)) return null;
                    return L("cut-penalty", TeamMember.Ben, 8, 20, "race_control_radio.cut_penalty", N(e.Value));
                case "input-lock":
                    string lockS = double.IsNaN(e.Value) ? null : N(e.Value);
                    return L("input-lock", TeamMember.Ben, 8, 10,
                        lockS == null ? "race_control_radio.input_lock_brief" : "race_control_radio.input_lock_seconds",
                        lockS ?? "");
                case "fcy-pits-closed":
                    return L("fcy-pits", TeamMember.Ben, 8, 20, "race_control_radio.fcy_pits_closed");
                case "fcy-pits-lead-lap":
                    return L("fcy-pits", TeamMember.Ben, 7, 20, "race_control_radio.fcy_pits_lead_lap");
                case "fcy-pits-open":
                    return L("fcy-pits", TeamMember.Ben, 7, 20, "race_control_radio.fcy_pits_open");
                case "fcy-last-lap-next":
                    return L("fcy-last", TeamMember.Sara, 7, 30, "race_control_radio.fcy_last_lap_next");
                case "fcy-last-lap":
                case "one-to-green":
                    return L("fcy-last", TeamMember.Sara, 8, 30, "race_control_radio.fcy_last_lap");
                case "rival-penalty":
                    if (gs == null || e.Car == null) return null;
                    var front = RaceDataTools.Neighbour(gs, true);
                    var rear = RaceDataTools.Neighbour(gs, false);
                    bool ahead = front != null && front.DriverRawName == e.Car, behind = rear != null && rear.DriverRawName == e.Car;
                    if (!ahead && !behind) return null;
                    return L("rival-penalty", TeamMember.Ben, 5, 20,
                        ahead ? "race_control_radio.rival_penalty_ahead" : "race_control_radio.rival_penalty_behind");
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
