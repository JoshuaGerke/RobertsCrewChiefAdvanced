using System;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Kommentare aus Robs Bestzeiten-Datenbank (Wunsch 16.11.2026): Vor allem im Training und Qualifying sagt Mik einmal je
    /// Sitzung, wo Robs Allzeit-Bestzeit für dieses Auto auf dieser Strecke liegt und unter welchen Bedingungen sie gefahren wurde,
    /// vergleicht mit heute (Sprit, Streckentemperatur) und schließt mit wechselnder Motivation. Dazu: neue Allzeit-Bestzeit
    /// (jede Sitzungsart) und „knapp dran“ (einmal je Sitzung). Alles nur aus gespeicherten und aktuell gemessenen Werten.
    /// </summary>
    internal sealed class PersonalBestWatch
    {
        private int session = int.MinValue, variant, lastSectorLap = -100, briefAttempts;
        private bool briefed, nearDone;
        private DateTime drivingSince = DateTime.MinValue, sessionStartUtc = DateTime.MinValue;
        private bool standingBrief;
        private ObservedRaceCall call;

        internal void Reset() { session = int.MinValue; lastSectorLap = -100; briefAttempts = 0; briefed = nearDone = standingBrief = false; drivingSince = sessionStartUtc = greetingCarriesBriefUntil = DateTime.MinValue; call = null; }

        internal static bool Practiceish(SessionType t) => t == SessionType.Practice || t == SessionType.LonePractice || t == SessionType.Qualify ||
            t == SessionType.PrivateQualify || t == SessionType.HotLap;

        internal static string Time(float s) => LocalAnswers.LapTime(s);

        /// <summary>RaceRoom 27.11.: „Reifen R3E_2017_HARD“ wurde wörtlich vorgelesen. Interne Kennungen werden zur Mischung, sonst weggelassen.</summary>
        internal static string SpokenCompound(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string u = raw.ToUpperInvariant();
            if (u.Contains("HARD")) return RadioLanguage.Get("personal_best_watch.hard_tyres");
            if (u.Contains("MEDIUM")) return RadioLanguage.Get("personal_best_watch.medium_tyres");
            if (u.Contains("SOFT")) return RadioLanguage.Get("personal_best_watch.soft_tyres");
            if (u.Contains("INTER")) return RadioLanguage.Get("personal_best_watch.intermediates");
            if (u.Contains("WET") || u.Contains("RAIN")) return RadioLanguage.Get("personal_best_watch.wet_tyres");
            if (raw.Contains("_") || System.Text.RegularExpressions.Regex.IsMatch(raw, @"\d{3,}")) return null;
            return RadioLanguage.Format("personal_best_watch.tyres", raw);
        }

        /// <summary>„gefahren mit 30 Litern, Soft, 27 Grad Strecke und 30 Grad Luft“ – nur was gespeichert ist.</summary>
        internal static string Conditions(PersonalBest pb, bool shortPrefix = false)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (pb.FuelAtStart >= 0) parts.Add(RadioLanguage.Format("personal_best_watch.litres", RadioLanguage.Num(pb.FuelAtStart, "0")));
            string compound = SpokenCompound(pb.Compound);
            if (compound != null) parts.Add(compound);
            if (PersonalBest.Finite(pb.TrackC)) parts.Add(RadioLanguage.Format("personal_best_watch.degrees_track", RadioLanguage.Num(pb.TrackC, "0")));
            if (PersonalBest.Finite(pb.AirC)) parts.Add(RadioLanguage.Format("personal_best_watch.degrees_air", RadioLanguage.Num(pb.AirC, "0")));
            if (parts.Count == 0) return "";
            string joined = parts.Count == 1 ? parts[0] : string.Join(", ", parts.GetRange(0, parts.Count - 1)) + RadioLanguage.Get("top_speed_watch.and") + parts[parts.Count - 1];
            return RadioLanguage.Get(shortPrefix ? "personal_best_watch.with" : "personal_best_watch.set_with") + joined;
        }

        /// <summary>Vergleich mit heute: nur deutliche, gemessene Unterschiede.</summary>
        internal static string Compare(PersonalBest pb, float fuelNow, float trackNow)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (pb.FuelAtStart >= 0 && fuelNow >= 0)
            {
                float d = fuelNow - pb.FuelAtStart;
                if (d <= -5) parts.Add(RadioLanguage.Get("personal_best_watch.you_re_lighter_today_that_helps"));
                else if (d >= 5) parts.Add(RadioLanguage.Format("personal_best_watch.you_ve_got_about_litres_more", RadioLanguage.Num(d, "0")));
            }
            if (PersonalBest.Finite(pb.TrackC) && trackNow > -30 && trackNow < 90)
            {
                float d = trackNow - pb.TrackC;
                if (d >= 4) parts.Add(RadioLanguage.Format("personal_best_watch.the_track_is_degrees_warmer_today", RadioLanguage.Num(d, "0")));
                else if (d <= -4) parts.Add(RadioLanguage.Format("personal_best_watch.the_track_is_degrees_cooler_today", RadioLanguage.Num(-d, "0")));
            }
            return string.Join(" ", parts);
        }

        /// <summary>„vor 3 Monaten“, „vor 2 Wochen“, „letzte Woche“, „vor ein paar Tagen“ – aus dem gespeicherten Datum.</summary>
        internal static string Ago(DateTime then, DateTime now)
        {
            if (then == DateTime.MinValue || then > now) return "";
            double days = (now - then).TotalDays;
            if (days < 2) return RadioLanguage.Get("personal_best_watch.just_recently");
            if (days < 7) return RadioLanguage.Get("personal_best_watch.a_few_days_ago");
            if (days < 14) return RadioLanguage.Get("personal_best_watch.last_week");
            if (days < 60) return RadioLanguage.Format("personal_best_watch.weeks_ago", (int)(days / 7));
            if (days < 365) return RadioLanguage.Format("personal_best_watch.months_ago", (int)(days / 30));
            int years = (int)(days / 365);
            return years == 1 ? RadioLanguage.Get("personal_best_watch.a_year_ago") : RadioLanguage.Format("personal_best_watch.years_ago", years);
        }

        internal static string Briefing(PersonalBest pb, float fuelNow, float trackNow, string name, int variant)
        {
            string n = string.IsNullOrWhiteSpace(name) ? "" : name + ", ";
            // Rob 16.11.: „Rob, vor 3 Monaten bist du hier schon mal eine … gefahren … danach richten wir uns. Ich schaue auf deine Sektoren.“
            string ago = Ago(pb.DateUtc, DateTime.UtcNow);
            if (((variant % 3) + 3) % 3 == 2 && ago.Length > 0)
            {
                string compareToday = Compare(pb, fuelNow, trackNow);
                return RadioLanguage.Format("personal_best_watch.briefing_ago",
                    n, ago, Time(pb.LapSeconds), Conditions(pb, true),
                    compareToday.Length > 0 ? " " + compareToday : "");
            }
            // Rob 23.11.: Der Vergleich aus der Datenbank am Anfang der Session, immer mit mehreren Formulierungen.
            // Rob 25.11.: „Deine absolute Bestzeit hier auf der Strecke liegt bisher bei …“ – Zeit, Sprit, Strecke und Luft, dann
            // „Das ist deine Referenz.“ Vier Fassungen zur Abwechslung; fehlende Werte werden weggelassen, nie geraten.
            string t = Time(pb.LapSeconds);
            string opening = RadioVariants.Pick("pb-brief-opening",
                RadioLanguage.Format("personal_best_watch.your_absolute_best_on_this_track", n, t),
                RadioLanguage.Format("personal_best_watch.your_fastest_lap_here_in_this", n, t),
                RadioLanguage.Format("personal_best_watch.for_reference_your_benchmark_on_this", n, t),
                RadioLanguage.Format("personal_best_watch.from_our_database_your_all_time", n, t));
            if (n.Length == 0) opening = char.ToUpperInvariant(opening[0]) + opening.Substring(1);
            var reference = RadioLanguage.Pick("personal_best_watch.briefing_ref");
            string compare = Compare(pb, fuelNow, trackNow);
            // 0.53.4 (Rob 13.12.: „Wetter, Sprit und dann die Zeit konkret … und fertig“): kurz, ohne Motivationsanhang – der lange Satz
            // (bis 260 Zeichen, rund 18 s) fand in der Outlap keine Lücke und verfiel am 11.12. zweimal.
            return opening + Conditions(pb) + ". " + reference[((variant % reference.Length) + reference.Length) % reference.Length] +
                (compare.Length > 0 ? " " + compare : "");
        }

        internal static string Record(float now, PersonalBest previous, string name, int variant)
        {
            string n = string.IsNullOrWhiteSpace(name) ? "" : name + ", ";
            string gain = RadioLanguage.Num(previous.LapSeconds - now, "0.000");
            string who = n.Length > 0 ? n.TrimEnd(',', ' ') : "Rob";
            switch (((variant % 5) + 5) % 5)
            {
                case 3: return RadioLanguage.Format("personal_best_watch.all_time_best_quicker_than_ever", Time(now), gain, who);
                case 4: return RadioLanguage.Format("personal_best_watch.record_lap_the_old_mark_of", who, Time(now), Time(previous.LapSeconds));
                case 0: return RadioLanguage.Format("personal_best_watch.that_s_your_fastest_lap_ever", n, Time(now), gain);
                case 1: return RadioLanguage.Format("personal_best_watch.new_all_time_record_for_you", Time(now), (n.Length > 0 ? n.TrimEnd(',', ' ') : "Rob"));
                default: return RadioLanguage.Format("personal_best_watch.personal_benchmark_broken_old_time_was", Time(now), Time(previous.LapSeconds));
            }
        }

        /// <summary>
        /// Allzeit-Rekord, wenn dieselbe Runde gerade schon als Bestzeit angesagt wurde (Rob 17.11., Bathurst: „Sauber, neue
        /// Bestzeit. 2:03,173.“ und fünf Sekunden später „Persönliche Bestmarke geknackt! 2:03,173 …“). Die Zeit kennt Rob dann
        /// schon – Mik ordnet nur ein: Allzeit-Bestmarke und Abstand zur alten Marke, ohne die Zeit zu wiederholen.
        /// </summary>
        internal static string RecordFollowUp(float now, PersonalBest previous, string name, int variant)
        {
            string gain = RadioLanguage.Num(previous.LapSeconds - now, "0.000");
            string who = string.IsNullOrWhiteSpace(name) ? "Rob" : name;
            switch (((variant % 4) + 4) % 4)
            {
                case 0: return RadioLanguage.Format("personal_best_watch.that_s_also_your_all_time", gain);
                case 1: return RadioLanguage.Format("personal_best_watch.and_not_just_today_that_lap", gain);
                case 2: return RadioLanguage.Format("personal_best_watch.quick_add_on_that_also_beats", who, gain);
                default: return RadioLanguage.Format("personal_best_watch.the_old_benchmark_from_earlier_runs", gain);
            }
        }

        internal static string SectorLoss(int sector, float loss, int variant)
        {
            string d = loss < 1 ? RadioLanguage.Num(loss, "0.00") : GermanRadioText.Interval(loss);
            switch (((variant % 5) + 5) % 5)
            {
                case 3: return RadioLanguage.Format("personal_best_watch.compared_with_your_best_lap_left", sector, d);
                case 4: return RadioLanguage.Format("personal_best_watch.sector_is_costing_you_to_your", sector, d);
                case 0: return RadioLanguage.Format("personal_best_watch.against_your_stored_best_lap_you", sector, d);
                case 1: return RadioLanguage.Format("personal_best_watch.sector_is_the_key_slower_than", sector, d);
                default: return RadioLanguage.Format("personal_best_watch.most_of_the_time_to_your", sector, d);
            }
        }

        internal static string Near(float now, PersonalBest pb, int variant)
        {
            string d = RadioLanguage.Num(now - pb.LapSeconds, "0.000");
            switch (((variant % 5) + 5) % 5)
            {
                case 0: return RadioLanguage.Format("personal_best_watch.only_off_your_all_time_best", d);
                case 1: return RadioLanguage.Format("personal_best_watch.short_of_your_best_lap_ever", d);
                case 2: return RadioLanguage.Format("personal_best_watch.so_close_off_your_record_the", d);
                case 3: return RadioLanguage.Format("personal_best_watch.your_all_time_mark_is_within", d);
                default: return RadioLanguage.Format("personal_best_watch.that_was_from_your_track_record", d);
            }
        }

        /// <summary>Pro Tick: Bestzeit-Briefing einmal je Training/Qualifying, sobald Rob 8 s auf der Strecke fährt.</summary>
        internal void Observe(GameStateData gs, PersonalBestStore store, string game, string name, DateTime now)
        {
            if (gs == null || store == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (sessionStartUtc == DateTime.MinValue) sessionStartUtc = now;
            if (briefed || !Practiceish(s.SessionType) || s.SessionPhase != SessionPhase.Green) return;
            if (now < greetingCarriesBriefUntil) return; // die Begrüßung bringt die Referenz mit
            // 0.53.4 (Rob 13.12.: „wird am Start noch verglichen?“): Seit Suzuka 07.12. wurde die Referenz erkannt, aber nie gesprochen –
            // 8 s nach dem Losfahren ist Rob in der Outlap im Kurvengeschlängel, der 20-s-Satz wartete auf eine Gerade und verfiel.
            // Jetzt zuerst im Stand (Garage, Box, stehendes Auto), wo die Crew Zeit hat; auf der Strecke nur, wenn Rob schon fährt.
            bool standing = gs.PitData.InPitlane && gs.PositionAndMotionData.CarSpeed < 3 || gs.PitData.IsInGarage ||
                !gs.PitData.InPitlane && gs.PositionAndMotionData.CarSpeed < .5f;
            bool driving = !gs.PitData.InPitlane && gs.PositionAndMotionData.CarSpeed > 20;
            if (!driving && !standing) { drivingSince = DateTime.MinValue; return; }
            if (standing != standingBrief) { drivingSince = DateTime.MinValue; standingBrief = standing; }
            if (drivingSince == DateTime.MinValue) drivingSince = now;
            if (now - drivingSince < TimeSpan.FromSeconds(standing ? 3 : 8) || call != null) return;
            var ctx = RaceFactContext.FromGameState(game, gs, now);
            // Hockenheim 25.11.: Kam das Automodell erst später an, war das Briefing schon „erledigt“. Ohne Identität noch nicht abhaken.
            if (!ctx.IdentityKnown) return;
            briefed = true;
            var pb = store.Find(ctx.Game, ctx.Car, ctx.Track, ctx.Layout);
            if (pb == null || pb.DateUtc >= sessionStartUtc) return;
            briefAttempts++;
            var c = gs.Conditions.LatestConditions;
            float trackNow = c != null && c.Time != DateTime.MinValue ? c.TrackTemperature : float.NaN;
            float fuelNow = gs.FuelData.FuelUseActive ? gs.FuelData.FuelLeft : -1;
            Offer(gs, now, "personal-best-brief", Briefing(pb, fuelNow, trackNow, AiPersonas.CleanForRadio(name ?? "", 30, false), variant++), 3, "stored_personal_best_and_live_conditions");
            // Rob 25.11.: Ben sagt die Referenz, wenn er zusammenfasst, und sie muss ankommen: zwei Minuten gültig statt 30 s.
            call.Member = TeamMember.Ben;
            call.ExpiresUtc = now.AddSeconds(BriefValiditySeconds);
            if (standing) { call.AllowPitlane = true; call.AdditionalValidity = null; }
        }

        internal const int BriefValiditySeconds = 120, BriefAttempts = 3;

        private DateTime greetingCarriesBriefUntil = DateTime.MinValue;
        internal static readonly TimeSpan GreetingCarriesBrief = TimeSpan.FromSeconds(60);
        internal const string GreetingEvidence = "personal_best_brief_in_greeting";

        /// <summary>
        /// 0.53.4 (Rob 13.12.: „am besten noch in der Box zusammen mit den anderen Begrüßungsansagen in einer Rutsche“, „für alle Sims“):
        /// Training und Quali – liegt eine gespeicherte Bestzeit für Sim, Auto, Strecke und Layout vor, hängt die Begrüßung sie an:
        /// Zeit, Sprit und Wetter von damals, kurz mit heute verglichen. Gilt für jede Sim mit Bestzeiten-Datenbank.
        /// Wird die Begrüßung nicht gespielt, kommt die Referenz nach einer Minute allein (im Stand oder auf der Strecke).
        /// </summary>
        internal string GreetingBrief(GameStateData gs, PersonalBestStore store, string game, DateTime now)
        {
            if (gs == null || store == null || !Practiceish(gs.SessionData.SessionType)) return null;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (sessionStartUtc == DateTime.MinValue) sessionStartUtc = now;
            if (briefed) return null;
            var ctx = RaceFactContext.FromGameState(game, gs, now);
            if (!ctx.IdentityKnown) return null;
            var pb = store.Find(ctx.Game, ctx.Car, ctx.Track, ctx.Layout);
            if (pb == null || pb.DateUtc >= sessionStartUtc) return null;
            var c = gs.Conditions.LatestConditions;
            float trackNow = c != null && c.Time != DateTime.MinValue ? c.TrackTemperature : float.NaN;
            float fuelNow = gs.FuelData.FuelUseActive ? gs.FuelData.FuelLeft : -1;
            string text = Briefing(pb, fuelNow, trackNow, "", variant++);
            if (string.IsNullOrEmpty(text)) return null;
            greetingCarriesBriefUntil = now + GreetingCarriesBrief;
            LiveDiagnostics.Decision("personal-best-brief", "in_greeting", "stored_personal_best_and_live_conditions", text);
            return char.ToUpper(text[0]) + text.Substring(1);
        }

        /// <summary>Die Begrüßung mit der Referenz läuft: für diese Sitzung erledigt.</summary>
        internal void GreetingBriefSpoken() { briefed = true; greetingCarriesBriefUntil = DateTime.MinValue; call = null; }

        /// <summary>Nach jeder beendeten Runde: speichern und bei Allzeit-Bestzeit oder knapp dahinter kommentieren.</summary>
        /// <summary>Verschleißrate dieser Fahrt in die Datenbank (nach jeder sauberen Runde, sobald zwei Runden Messung vorliegen).</summary>
        internal static void RecordWear(GameStateData gs, PersonalBestStore store, string game, float[] perLap, DateTime now)
        {
            if (gs == null || store == null || perLap == null) return;
            var ctx = RaceFactContext.FromGameState(game, gs, now);
            if (ctx.IdentityKnown) store.RecordWear(ctx.Game, ctx.Car, ctx.Track, ctx.Layout, PersonalBestStore.Compound(gs), perLap);
        }

        internal void ObserveLap(GameStateData gs, LapRecord lap, PersonalBestStore store, string game, string name, DateTime now,
            Func<float, bool> lapTimeAlreadyAnnounced = null)
        {
            if (gs == null || lap == null || store == null) return;
            if (gs.SessionData.SessionId != session) { Reset(); session = gs.SessionData.SessionId; }
            if (sessionStartUtc == DateTime.MinValue) sessionStartUtc = now;
            var entry = PersonalBestStore.FromLap(game, gs, lap, now);
            if (entry == null) return;
            var known = store.Find(entry.Game, entry.Car, entry.Track, entry.Layout);
            if (store.Offer(entry, out var previous))
            {
                // Rob 16.11., Bathurst: „schnellste Runde überhaupt … 2,9 besser als die alte Marke“ kam, obwohl die alte Marke
                // erst eine Runde vorher in derselben Sitzung gespeichert war. Ein Rekord zählt nur gegen frühere Sitzungen.
                if (previous != null && previous.DateUtc < sessionStartUtc)
                {
                    string cleanName = AiPersonas.CleanForRadio(name ?? "", 30, false);
                    bool announced = lapTimeAlreadyAnnounced != null && lapTimeAlreadyAnnounced(entry.LapSeconds);
                    Offer(gs, now, "personal-best-record", announced ? RecordFollowUp(entry.LapSeconds, previous, cleanName, variant++) :
                        Record(entry.LapSeconds, previous, cleanName, variant++), 5,
                        announced ? "lap_beats_stored_personal_best_time_already_announced" : "lap_beats_stored_personal_best");
                }
                LiveDiagnostics.Decision("personal-best", "stored", "valid_lap", entry.Track + " " + entry.Car + " " + entry.LapSeconds.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
                return;
            }
            if (known != null && known.DateUtc >= sessionStartUtc) known = null; // nur gegen frühere Sitzungen vergleichen
            if (!nearDone && known != null && entry.LapSeconds - known.LapSeconds <= .3f && entry.LapSeconds > known.LapSeconds)
            {
                nearDone = true;
                Offer(gs, now, "personal-best-near", Near(entry.LapSeconds, known, variant++), 3, "lap_within_0_3s_of_stored_personal_best");
                return;
            }
            // Rob 16.11.: In Quali/Training/Hotlap sagen, in welchem Sektor er gegenüber der gespeicherten Bestrunde verliert –
            // höchstens jede zweite Runde, nur ab 0,1 s und wenn Sektorzahl übereinstimmt.
            if (known != null && Practiceish(gs.SessionData.SessionType) && PersonalBest.GoodSectors(known.Sectors) && PersonalBest.GoodSectors(entry.Sectors) &&
                known.Sectors.Length == entry.Sectors.Length && gs.SessionData.CompletedLaps - lastSectorLap >= 2)
            {
                int worst = -1; float loss = .1f;
                for (int i = 0; i < entry.Sectors.Length; i++) if (entry.Sectors[i] - known.Sectors[i] > loss) { loss = entry.Sectors[i] - known.Sectors[i]; worst = i; }
                if (worst >= 0)
                {
                    lastSectorLap = gs.SessionData.CompletedLaps;
                    Offer(gs, now, "personal-best-sector", SectorLoss(worst + 1, loss, variant++), 3, "sector_vs_stored_personal_best_lap");
                }
            }
        }

        private bool BriefPending => call != null && call.Topic == "personal-best-brief" && call.DeliveryStartedUtc == DateTime.MinValue;

        private void Offer(GameStateData gs, DateTime now, string topic, string text, int priority, string evidence)
        {
            // Die Referenz vom Anfang wird nicht von „knapp dran“ oder einem Sektorvergleich verdrängt, nur von einem Rekord.
            if (BriefPending && topic != "personal-best-brief" && priority <= call.Priority && call.IsValid(gs, now)) return;
            call = new ObservedRaceCall
            {
                Topic = topic, Text = text, Evidence = evidence, Member = TeamMember.Mik, Priority = priority, Position = -1,
                SessionId = gs.SessionData.SessionId, SessionType = gs.SessionData.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(30),
                AdditionalValidity = live => !live.PitData.InPitlane
            };
            LiveDiagnostics.Decision(topic, "detected", evidence, text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool mikEnabled, bool benEnabled = true)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue))
            {
                // Nie abgespielt (verfallen, verworfen, in der Box): beim nächsten Losfahren noch einmal, höchstens dreimal je Sitzung.
                if (BriefPending && briefAttempts < BriefAttempts) { briefed = false; drivingSince = DateTime.MinValue; }
                call = null;
            }
            if (call != null && call.Member == TeamMember.Ben && !benEnabled) call.Member = TeamMember.Mik;
            if (busy || call == null || !(call.Member == TeamMember.Ben ? benEnabled : mikEnabled)) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
