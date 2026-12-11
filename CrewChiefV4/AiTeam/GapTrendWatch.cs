using System;
using System.Collections.Generic;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Rennkopf, Teil 2: Zusammenhang zwischen Abstand und Rundentempo erkennen, wie es ein Renningenieur tut.
    /// Pro Runde misst der Rennkopf den Abstand zum Klassen-Vorder- und Hintermann (nur derselbe Gegner, keine Box- oder
    /// reinen Streckenmeter-Schätzungen). Nach mindestens drei Runden mit gleichgerichtetem Trend rechnet Ben hoch: „Du holst drei Zehntel pro Runde auf
    /// Keller, in etwa fünf Runden bist du dran“ – oder er ordnet ein, dass es bis zum Ende nicht reicht bzw. der Hintermann
    /// uns bis zur Flagge nicht erreicht. Kein Zweikampf (unter 1 s), nicht in der letzten Runde, je Gegner höchstens alle vier Runden.
    /// </summary>
    internal sealed class GapTrendWatch
    {
        internal const float MinRate = .15f, CatchMargin = .8f;
        private sealed class Announced { public int Lap = -100; public string Id; }

        private readonly Announced front = new Announced(), rear = new Announced();
        private int session = int.MinValue, lastLap = -1, lastCallLap = -100, variant;
        private ObservedRaceCall call;

        internal void Reset()
        {
            session = int.MinValue; lastLap = -1; lastCallLap = -100; call = null;
            foreach (var t in new[] { front, rear }) { t.Lap = -100; t.Id = null; }
        }

        /// <summary>Hat Ben über diesen Gegner in den letzten Runden schon einen Trend gemeldet? (Verhindert doppelte KI-Trendmeldung.)</summary>
        internal bool CoversRecently(bool ahead, int completedLaps) => completedLaps - (ahead ? front : rear).Lap < 4;

        /// <summary>Zeit pro Runde, um die sich der Abstand verkleinert (positiv = schrumpft); 0 ohne klaren, gleichgerichteten Trend.</summary>
        internal static float ClosingRate(IList<float> gaps)
        {
            if (gaps == null || gaps.Count < 4) return 0;
            float rate = (gaps[0] - gaps[gaps.Count - 1]) / (gaps.Count - 1);
            int agree = 0;
            for (int i = 1; i < gaps.Count; i++)
            {
                float step = gaps[i - 1] - gaps[i];
                if (Math.Sign(step) == Math.Sign(rate)) agree++;
                else if (Math.Abs(step) > Math.Abs(rate)) return 0; // großer Rücksprung: kein verlässlicher Trend
            }
            return agree >= gaps.Count - 2 ? rate : 0; // höchstens ein kleiner Ausreißer
        }

        /// <summary>Runden, bis der Abstand auf Angriffsdistanz (0,8 s) geschrumpft ist; -1 ohne Annäherung.</summary>
        internal static int LapsToCatch(float gap, float rate) => rate < MinRate || gap <= CatchMargin ? -1 : (int)Math.Ceiling((gap - CatchMargin) / rate);

        /// <summary>Die Abstandsmessung je Runde führt der Rennkopf (RaceMind); hier wird nur bewertet und formuliert.</summary>
        internal void Observe(GameStateData gs, RaceMind mind, Func<RaceDataContext> context, DateTime now)
        {
            if (gs == null || mind == null) return;
            var s = gs.SessionData;
            if (s.SessionType != SessionType.Race) { if (session != int.MinValue) Reset(); return; }
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (s.SessionPhase != SessionPhase.Green || mind.SampledLap == lastLap || mind.SampledLap < 2) return;
            lastLap = mind.SampledLap;
            if (call != null || s.CompletedLaps - lastCallLap < 2) return;
            int left = LapWatch.LapsLeft(s);
            if (left == 1) return;
            var ctx = context();
            bool aheadCall = true;
            string text = Decide(ctx, mind.Front, front, true, left);
            if (text == null) { text = Decide(ctx, mind.Rear, rear, false, left); aheadCall = false; }
            if (text == null) return;
            lastCallLap = s.CompletedLaps;
            var basis = aheadCall ? mind.Front : mind.Rear;
            string rivalId = basis.Id;
            RaceGapKind kind = basis.Kind;
            float lastGap = basis.Gaps[basis.Gaps.Count - 1];
            call = new ObservedRaceCall
            {
                Topic = "gap-trend", Text = text, Evidence = "measured_class_gap_over_laps_same_rival", Member = TeamMember.Ben, Priority = 3,
                Position = s.ClassPosition, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(20),
                AdditionalValidity = live => live.SessionData.ClassPosition == s.ClassPosition && !live.PitData.InPitlane &&
                    StillSameRival(live, aheadCall, rivalId, kind, lastGap),
                ObservationKey = ClosingKey(s.SessionId, aheadCall, rivalId), ObservationSource = "rrca"
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        private string Decide(RaceDataContext ctx, GapHistory t, Announced said, bool ahead, int lapsLeft)
        {
            var s = ctx.GameState.SessionData;
            if (t.Gaps.Count < 4 || t.Id == null) return null;
            var op = RaceDataTools.Neighbour(ctx.GameState, ahead);
            if (op == null || OpponentStopLog.Key(op) != t.Id) return null;
            if (said.Id == t.Id && s.CompletedLaps - said.Lap < 4) return null;
            if (ahead && s.ClassPosition <= 1) return null;
            float gap = t.Gaps[t.Gaps.Count - 1], rate = ClosingRate(t.Gaps);
            if (gap < 1f || gap > (ahead ? 10f : 8f) || rate < MinRate) return null;
            int laps = LapsToCatch(gap, rate);
            if (laps < 1 || laps > (ahead ? 15 : 10)) return null;
            string name = ctx.SendDriverNames && op.CanUseName ? RadioPhraseCatalog.SafeRivalName(op.DriverRawName) : "";
            // Bis zur Flagge sind lapsLeft - 1 volle Runden zum Aufholen übrig (die aktuelle läuft schon).
            bool tooLate = lapsLeft > 1 && laps > lapsLeft - 1;
            said.Id = t.Id; said.Lap = s.CompletedLaps;
            // Rennverlauf: trifft die Hochrechnung ein, sagt Ben später „wie angekündigt“.
            if (!tooLate) RaceStorylineWatch.Expect(s.SessionId, t.Id, ahead, s.CompletedLaps + laps);
            int v = variant++;
            return ahead ? AheadText(name, rate, laps, tooLate, lapsLeft, gap, v) : BehindText(name, rate, laps, tooLate, v);
        }

        /// <summary>
        /// 0.45 (Rob 02.12.): Die Prognose gilt nur, solange derselbe Gegner (Name und Startnummer) direkt vor bzw. hinter Rob fährt
        /// und nicht in der Box ist. Ist ein Abstand derselben Messart lesbar, darf er sich seit der letzten Messung nicht sprunghaft
        /// verändert haben (mehr als 0,6 s). Wechselt der Gegner vor dem Audiostart, wird die alte Prognose verworfen.
        /// </summary>
        internal static bool StillSameRival(GameStateData live, bool ahead, string rivalId, RaceGapKind kind, float lastGap)
        {
            var op = RaceDataTools.Neighbour(live, ahead);
            if (op == null || op.InPits || rivalId == null || OpponentStopLog.Key(op) != rivalId) return false;
            var now = RaceDataTools.ReadGap(live, op, ahead);
            return !now.HasValue || now.Kind != kind || Math.Abs(now.Seconds - lastGap) <= .6f;
        }

        /// <summary>0.45: Kennung der Beobachtung „Abstand zum direkten Gegner schrumpft“ (vorn: Rob holt auf, hinten: er holt auf).</summary>
        internal static string ClosingKey(int session, bool ahead, string rivalId) =>
            rivalId == null ? null : "closing|" + session + "|" + (ahead ? "front" : "rear") + "|" + rivalId;

        internal static string Rate(float rate)
        {
            if (rate >= .95f) return GermanRadioText.Interval(rate);
            int tenths = Math.Max(1, (int)Math.Round(rate * 10, MidpointRounding.AwayFromZero));
            return tenths == 1 ? RadioLanguage.Get("gap_trend_watch.a_tenth")
                : tenths + RadioLanguage.Get("gap_trend_watch.tenths");
        }

        private static string Laps(int laps) => laps == 1 ? RadioLanguage.Get("endgame_brief_watch.one_lap")
            : RadioLanguage.Format("endgame_brief_watch.about_laps", laps);

        internal static string AheadText(string name, float rate, int laps, bool tooLate, int lapsLeft, float gap, int variant)
        {
            string who = name.Length > 0 ? name : RadioLanguage.Get("gap_trend_watch.the_car_ahead");
            string whoNom = name.Length > 0 ? name : RadioLanguage.Get("gap_trend_watch.the_car_ahead_nom");
            string r = Rate(rate);
            if (tooLate)
            {
                float needed = (gap - CatchMargin) / Math.Max(1, lapsLeft - 1);
                return RadioLanguage.Format("gap_trend_watch.you_re_gaining_a_lap_on", r, who, Rate(needed));
            }
            switch (((variant % 6) + 6) % 6)
            {
                case 3: return name.Length > 0
                    ? RadioLanguage.Format("gap_trend_watch.gap_melting_named", who, r, Laps(laps))
                    : RadioLanguage.Format("gap_trend_watch.gap_melting_unnamed", r, Laps(laps));
                case 4: return RadioLanguage.Format("gap_trend_watch.keep_it_up_you_re_closing", r, who, Laps(laps));
                case 5: return RadioLanguage.Format("gap_trend_watch.in_range", Cap(whoNom), r, Laps(laps));
                case 0: return RadioLanguage.Format("gap_trend_watch.you_re_gaining_a_lap_on_2", r, who, Laps(laps));
                case 1: return RadioLanguage.Format("gap_trend_watch.losing_per_lap", Cap(whoNom), r, Laps(laps));
                default: return RadioLanguage.Format("gap_trend_watch.good_pace", r, who, Laps(laps));
            }
        }

        internal static string BehindText(string name, float rate, int laps, bool tooLate, int variant)
        {
            string who = name.Length > 0 ? name : RadioLanguage.Get("backmarker_watch.the_car_behind");
            string r = Rate(rate);
            if (tooLate)
                return RadioLanguage.Format("gap_trend_watch.is_closing_a_lap_but_at", Cap(who), r);
            switch (((variant % 6) + 6) % 6)
            {
                case 3: return RadioLanguage.Format("gap_trend_watch.info_behind_is_a_lap_quicker", who, r, Laps(laps));
                case 4: return RadioLanguage.Format("gap_trend_watch.is_coming_a_lap_stay_in", Cap(who), r);
                case 5: return name.Length > 0
                    ? RadioLanguage.Format("gap_trend_watch.getting_closer_behind_named", r, who, Laps(laps))
                    : RadioLanguage.Format("gap_trend_watch.getting_closer_behind_unnamed", r, Laps(laps));
                case 0: return RadioLanguage.Format("gap_trend_watch.is_gaining_a_lap_he_ll", Cap(who), r, Laps(laps));
                case 1: return RadioLanguage.Format("gap_trend_watch.heads_up_is_a_lap_quicker", who, r, Laps(laps));
                default: return RadioLanguage.Format("gap_trend_watch.is_pushing_a_lap_clean_laps", Cap(who), r);
            }
        }

        private static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], RadioLanguage.Culture) + s.Substring(1);

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
