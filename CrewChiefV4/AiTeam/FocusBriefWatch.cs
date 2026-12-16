using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Der Renningenieur liest das Rennen (Rob 16.11.2026: „Der Hauptingenieur muss logisch besser denken, selbstständig das Rennen
    /// lesen und mich informieren“). Ändert sich die Lage des Rennkopfs dauerhaft – jetzt Angriff, jetzt Verteidigung, sicher
    /// ankommen, Schlussphase oder wieder Ruhe –, erklärt Ben, warum (Abstand, Tempo pro Runde, Hochrechnung, Vorfallpunkte) und
    /// was jetzt zählt. Nur aus gemessenen Werten des Rennkopfs, mit wechselnden Formulierungen, höchstens jede Minute.
    /// </summary>
    internal sealed class FocusBriefWatch
    {
        internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(15), MinGap = TimeSpan.FromSeconds(60);
        private int session = int.MinValue;
        private RaceFocus stable = RaceFocus.None, candidate = RaceFocus.None;
        private DateTime candidateSince = DateTime.MinValue, lastCall = DateTime.MinValue;
        private readonly int[] variants = new int[6];
        private ObservedRaceCall call;

        internal void Reset()
        {
            session = int.MinValue; stable = candidate = RaceFocus.None; candidateSince = lastCall = DateTime.MinValue; call = null;
            for (int i = 0; i < variants.Length; i++) variants[i] = 0;
        }

        /// <summary>frontName/rearName nur übergeben, wenn Namen erlaubt sind.</summary>
        internal void Observe(GameStateData gs, RaceSituation x, string frontName, string rearName, string driver, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (x == null || x.SessionId != s.SessionId || !x.Fresh(now)) return;
            if (x.Phase == RacePhase.PreStart || x.Phase == RacePhase.Start || x.Phase == RacePhase.Finished || x.Phase == RacePhase.NotRacing) return;
            if (x.Focus != candidate) { candidate = x.Focus; candidateSince = now; return; }
            if (candidate == stable || now - candidateSince < Settle) return;
            var previous = stable;
            stable = candidate;
            // Die erste Lage nach dem Start erklärt das Startfazit; danach nur echte Wechsel.
            if (previous == RaceFocus.None || stable == RaceFocus.None || now - lastCall < MinGap || call != null && call.IsValid(gs, now)) return;
            // iRacing Navarra 28.11. (N10): Ben „Vorfallpunkte werden knapp“ und 6 s später Mik „15 von 17“. Hat Mik die Punkte
            // gerade gemeldet (oder meldet sie gleich), sagt Ben das Gleiche nicht noch einmal.
            if (stable == RaceFocus.Safe && IncidentPointsWatch.SpokeRecently(now, TimeSpan.FromSeconds(90)))
            { LiveDiagnostics.Decision("focus-brief", "suppressed", "incident_points_just_reported_by_mik"); return; }
            string text = Compose(x, stable, previous, frontName, rearName, driver, variants[(int)stable]++);
            if (text == null) return;
            lastCall = now;
            var focus = stable;
            call = new ObservedRaceCall
            {
                Topic = "focus-brief", Text = text, Evidence = "race_mind_focus_change_" + previous + "_to_" + focus, Member = TeamMember.Ben, Priority = 4,
                Position = s.ClassPosition, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(15),
                AdditionalValidity = live => !live.PitData.InPitlane && (RaceMind.Latest == null || RaceMind.Latest.Focus == focus)
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        private static string Gap(float s) => GermanRadioText.Interval(s);
        private static string Who(string name, string fallbackKey) =>
            string.IsNullOrWhiteSpace(name) ? RadioLanguage.Get(fallbackKey) : name;
        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        internal static string Compose(RaceSituation x, RaceFocus focus, RaceFocus previous, string frontName, string rearName, string driver, int variant)
        {
            string n = string.IsNullOrWhiteSpace(driver) ? "" : driver;
            int v = ((variant % 5) + 5) % 5; // Rob 17.11.: mehr Abwechslung, fünf Formulierungen je Lage
            string front = Who(frontName, "focus_brief_watch.front_nom");
            string rear = Who(rearName, "focus_brief_watch.rear_nom");
            switch (focus)
            {
                case RaceFocus.Attack:
                {
                    if (!(x.GapAhead > 0)) return null;
                    string rate = x.FrontRate >= GapTrendWatch.MinRate ? RadioLanguage.Format("focus_brief_watch.you_re_a_lap_quicker", GapTrendWatch.Rate(x.FrontRate)) : "";
                    string catchUp = x.FrontLapsToCatch > 1 ? RadioLanguage.Format("focus_brief_watch.on_paper_you_re_on_him", x.FrontLapsToCatch) : "";
                    if (v == 0) return n.Length > 0
                        ? RadioLanguage.Format("focus_brief_watch.attack_v0_named", n, front, Gap(x.GapAhead), rate, catchUp)
                        : RadioLanguage.Format("focus_brief_watch.attack_v0_unnamed", front, Gap(x.GapAhead), rate, catchUp);
                    if (v == 1) return RadioLanguage.Format("focus_brief_watch.is_in_range_clean_corner_exits", Cap(front), Gap(x.GapAhead), rate, catchUp);
                    string frontAcc = Who(frontName, "focus_brief_watch.front_acc");
                    if (v == 3) return RadioLanguage.Format("focus_brief_watch.there_s_something_on_to_be", (n.Length > 0 ? ", " + n : ""), Gap(x.GapAhead), frontAcc, rate, catchUp);
                    if (v == 4) return RadioLanguage.Format("focus_brief_watch.hunting_mode_is_ahead_hit_your", Cap(front), Gap(x.GapAhead), rate, catchUp);
                    return RadioLanguage.Format("focus_brief_watch.attack_default", Gap(x.GapAhead), frontAcc, rate, catchUp);
                }
                case RaceFocus.Defend:
                {
                    if (!(x.GapBehind > 0)) return null;
                    string rate = x.RearRate >= GapTrendWatch.MinRate ? RadioLanguage.Format("focus_brief_watch.and_is_a_lap_quicker", GapTrendWatch.Rate(x.RearRate)) : "";
                    if (v == 0) return RadioLanguage.Format("focus_brief_watch.heads_up_is_coming_behind_clean", (n.Length > 0 ? ", " + n : ""), rear, Gap(x.GapBehind), rate);
                    if (v == 1) return RadioLanguage.Format("focus_brief_watch.time_to_defend_is_behind_no", Cap(rear), Gap(x.GapBehind), rate);
                    if (v == 3) return RadioLanguage.Format("focus_brief_watch.eyes_on_the_mirrors_is_behind", (n.Length > 0 ? ", " + n : ""), Cap(rear), Gap(x.GapBehind), rate);
                    if (v == 4) return RadioLanguage.Format("focus_brief_watch.defence_mode_good_exits_are_your", Cap(rear), Gap(x.GapBehind), rate);
                    return RadioLanguage.Format("focus_brief_watch.is_pushing_from_behind_stay_calm", Cap(rear), Gap(x.GapBehind), rate);
                }
                case RaceFocus.Safe:
                    return v % 2 == 0
                        ? RadioLanguage.Get("focus_brief_watch.incident_points_are_getting_tight_from")
                        : (n.Length > 0 ? RadioLanguage.Format("focus_brief_watch.safe_named", n) : RadioLanguage.Get("focus_brief_watch.safe_unnamed"));
                case RaceFocus.BringHome:
                {
                    string ahead = x.GapAhead > 0 ? RadioLanguage.Format("focus_brief_watch.to_the_car_ahead", Gap(x.GapAhead)) : "";
                    string behind = x.GapBehind > 0 ? RadioLanguage.Format("focus_brief_watch.of_margin_behind", Gap(x.GapBehind)) : "";
                    if (v == 3) return RadioLanguage.Format("focus_brief_watch.the_final_laps_are_on_keep", ahead, behind);
                    if (v == 4) return n.Length > 0
                        ? RadioLanguage.Format("focus_brief_watch.bring_home_v4_named", n, ahead, behind)
                        : RadioLanguage.Format("focus_brief_watch.bring_home_v4_unnamed", ahead, behind);
                    return v % 2 == 0
                        ? RadioLanguage.Format("focus_brief_watch.closing_laps_bring_it_home_cleanly", (n.Length > 0 ? ", " + n : ""), ahead, behind)
                        : RadioLanguage.Format("focus_brief_watch.heading_for_the_flag_no_experiments", ahead, behind);
                }
                case RaceFocus.Rhythm:
                {
                    string why = previous == RaceFocus.Defend ? RadioLanguage.Get("focus_brief_watch.the_pressure_from_behind_is_gone")
                        : previous == RaceFocus.Attack ? RadioLanguage.Get("focus_brief_watch.nothing_to_gain_ahead_right_now") : "";
                    string ahead = x.GapAhead > 0 ? RadioLanguage.Format("focus_brief_watch.ahead", Gap(x.GapAhead)) : "";
                    string behind = x.GapBehind > 0 ? RadioLanguage.Format("focus_brief_watch.behind", Gap(x.GapBehind)) : "";
                    string gaps = ahead.Length > 0 && behind.Length > 0 ? ahead + ", " + behind + ". " : ahead.Length + behind.Length > 0 ? Cap(ahead + behind) + ". " : "";
                    if (v == 3) return RadioLanguage.Format("focus_brief_watch.time_to_breathe_string_some_clean", why, gaps);
                    if (v == 4) return RadioLanguage.Format("focus_brief_watch.now_settle_into_a_rhythm_and", why, gaps);
                    return v % 2 == 0
                        ? RadioLanguage.Format("focus_brief_watch.now_consistent_laps_find_your_rhythm", why, gaps)
                        : RadioLanguage.Format("focus_brief_watch.keep_it_calm_look_after_the", why, gaps);
                }
                default: return null;
            }
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
