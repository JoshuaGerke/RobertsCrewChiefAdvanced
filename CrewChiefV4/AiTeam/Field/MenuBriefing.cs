using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CrewChiefV4.AiTeam.Field
{
    /// <summary>
    /// Begrüßung schon im Boxenmenü (Rob 21.11.2026: „Rob, heute sind wir in Monza, 29 Fahrer, vor uns liegen 10 Minuten
    /// Practice … dann das Rennen 20 Minuten. Dann starten wir mal unser Programm, viel Erfolg, leg los.“).
    /// RaceRoom meldet im Menü Strecke, Feld, Art und Länge der laufenden Session und die Renndauer; Ben sagt nur das, was die
    /// Sim gemeldet hat – keine Temperatur, keine Quali-Länge, wenn sie fehlen.
    /// </summary>
    internal static class MenuBriefing
    {
        internal const int Variants = 8;

        /// <summary>Kennung einer Session im Menü; dieselbe Kennung wird nur einmal begrüßt.</summary>
        internal static string Key(FieldView v) => v == null ? null : v.Sim + "|" + v.Track + "|" + v.Layout + "|" + v.Session;

        /// <summary>Steht Rob im Menü bzw. in der Garage einer bekannten Session?</summary>
        internal static bool Ready(FieldView v) => v != null && !string.IsNullOrWhiteSpace(v.Track) && v.Session != FieldSession.Unknown &&
            v.Player != null && !v.InReplay && (v.InMenus || v.PlayerInGarage || v.Phase == FieldPhase.Garage);

        /// <summary>
        /// AC Monza 21.11.: Nach der schwarzen Flagge stellte AC Rob in die Garage, das Rennen lief weiter (Phase Green,
        /// noch 4 Runden) – und Ben begrüßte ihn zum Rennen. Ein Rennen, das schon läuft oder vorbei ist, wird nicht begrüßt.
        /// </summary>
        /// RaceRoom Mantorp 21.11.: 15:49:44, 30 s nach der Zielflagge, Rob im Menü (Phase unbekannt, 0 Runden übrig) –
        /// „Viel Erfolg, leg los!“. Keine Runde mehr übrig heißt: Das Rennen ist für Rob vorbei.
        internal static bool RaceUnderway(FieldView v) => v != null && v.Session == FieldSession.Race &&
            (v.Phase == FieldPhase.Checkered || v.PlayerLapsLeft == 0 ||
             (v.Phase == FieldPhase.Green || v.Phase == FieldPhase.FullCourseYellow || v.Phase == FieldPhase.Stopped) && v.Player != null &&
             (v.Player.CompletedLaps > 0 || v.Player.Motion == CarMotion.Finished || v.Player.Motion == CarMotion.Retired));

        internal static int FieldSize(FieldView v) => v == null ? 0 : Math.Max(v.NumCars, v.MaxPlace);

        private static string SessionName(FieldSession s)
        {
            switch (s)
            {
                case FieldSession.Practice: return RadioLanguage.Get("ai_team_service.practice");
                case FieldSession.Qualify: return RadioLanguage.Get("ai_team_service.qualifying");
                case FieldSession.Warmup: return RadioLanguage.Get("menu_briefing.warm_up");
                case FieldSession.Race: return RadioLanguage.Get("menu_briefing.race");
                default: return null;
            }
        }

        private static string Minutes(int m) => m == 1 ? RadioLanguage.Get("menu_briefing.one_minute") :
            RadioLanguage.Format("menu_briefing.minutes", m);
        private static string Laps(int l) => l == 1 ? RadioLanguage.Get("menu_briefing.one_lap") :
            RadioLanguage.Format("menu_briefing.laps", l);

        /// <summary>Länge der laufenden Session als gesprochener Ausdruck, null = unbekannt.</summary>
        internal static string Length(FieldView v)
        {
            if (v.TimedSession && !float.IsNaN(v.TimeDuration) && v.TimeDuration >= 30)
                return Minutes((int)Math.Round(v.TimeDuration / 60f));
            if (v.LapsSession && v.SessionLaps > 0) return Laps(v.SessionLaps);
            return null;
        }

        /// <summary>Die Rennen des Events (Dauer je Rennen), leer = keine Angabe.</summary>
        internal static List<string> Races(FieldView v)
        {
            var list = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                if (v.RaceMinutes != null && v.RaceMinutes[i] > 0) list.Add(Minutes(v.RaceMinutes[i]));
                else if (v.RaceLaps != null && v.RaceLaps[i] > 0) list.Add(Laps(v.RaceLaps[i]));
            }
            return list;
        }

        internal static string Compose(FieldView v, string driverName, string speakerName, int variant)
        {
            if (!Ready(v)) return null;
            string session = SessionName(v.Session);
            if (session == null) return null;
            string name = string.IsNullOrWhiteSpace(driverName) ? RadioLanguage.Get("ai_team_service.driver") : driverName.Trim();
            string track = SessionGreetingDirector.SpokenTrack(v.Track);
            int vv = Math.Abs(variant) % Variants;
            string[] intro = RadioLanguage.Pick("menu_briefing.intro");
            var parts = new List<string> { string.Format(RadioLanguage.Culture, RadioVariants.At(vv, intro), name, track, speakerName) };
            string temps = Temperatures(v);
            if (temps != null) parts.Add(temps);
            int field = FieldSize(v);
            if (field > 1) parts.Add(RadioLanguage.Format("menu_briefing.drivers_in_the_field", field));
            string len = Length(v);
            string now = len == null
                ? RadioLanguage.Format("menu_briefing.up_now", session)
                : RadioLanguage.Format("menu_briefing.ahead_of_us_of", len, session);
            if (v.Session == FieldSession.Race && len != null)
                now = RadioLanguage.Format("menu_briefing.the_race_runs_for", len);
            parts.Add(now);
            var races = Races(v);
            string next = Next(v);
            if (next != null) parts.Add(next);
            else if (v.Session != FieldSession.Race && races.Count == 1)
                parts.Add(RadioLanguage.Format("menu_briefing.then_the_race", races[0]));
            else if (v.Session != FieldSession.Race && races.Count > 1)
                parts.Add(RadioLanguage.Format("menu_briefing.races_after_that", races.Count, Join(races, RadioLanguage.Get("menu_briefing.and"))));
            string[] close = RadioLanguage.Pick("menu_briefing.then_let_s_start_our_programme");
            parts.Add(RadioVariants.At(vv + 2, close));
            return string.Join(" ", parts);
        }

        /// <summary>„Luft 24 Grad, Strecke 36 Grad.“ – nur, was die Sim meldet (RaceRoom meldet keine Temperatur).</summary>
        internal static string Temperatures(FieldView v)
        {
            bool air = !float.IsNaN(v.AirTempC), track = !float.IsNaN(v.TrackTempC);
            if (!air && !track) return null;
            string a = air ? RadioLanguage.Num(Math.Round(v.AirTempC), "0") : null, t = track ? RadioLanguage.Num(Math.Round(v.TrackTempC), "0") : null;
            if (air && track) return RadioLanguage.Format("menu_briefing.air_degrees_track", a, t);
            return air ? RadioLanguage.Format("menu_briefing.air_degrees", a)
                : RadioLanguage.Format("menu_briefing.track_degrees", t);
        }

        /// <summary>Der weitere Ablauf, wenn die Sim alle Sessions meldet (iRacing): „Danach Qualifying über 10 Minuten und das Rennen über 20 Minuten.“</summary>
        internal static string Next(FieldView v)
        {
            if (v.Upcoming == null || v.Upcoming.Length == 0) return null;
            var items = new List<string>();
            foreach (var u in v.Upcoming.Take(4))
            {
                string name = SessionName(u.Session);
                if (name == null) continue;
                string len = u.Minutes > 0 ? Minutes(u.Minutes) : u.Laps > 0 ? Laps(u.Laps) : null;
                string article = u.Session == FieldSession.Race ? RadioLanguage.Get("menu_briefing.the") : "";
                items.Add(len == null ? article + name : RadioLanguage.Format("menu_briefing.over", article, name, len));
            }
            if (items.Count == 0) return null;
            string joined = Join(items, RadioLanguage.Get("menu_briefing.and"));
            return RadioLanguage.Format("menu_briefing.then", joined);
        }

        private static string Join(List<string> items, string and) =>
            items.Count <= 1 ? string.Join("", items) : string.Join(", ", items.Take(items.Count - 1)) + " " + and + " " + items.Last();
    }
}
