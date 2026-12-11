using System;
using System.Linq;
using CrewChiefV4.GameState;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Zu viel Sprit im Qualifying (Rob 16.11.2026, Mosport: „Ich hab zu viel Sprit für Quali … das habt ihr vergessen“).
    /// Nach der ersten vollen Runde mit gemessenem Verbrauch vergleicht Ben die Spritmenge mit dem, was die restliche
    /// Qualifying-Zeit noch braucht. Sind es mindestens drei Runden zu viel, sagt er es einmal – als Hinweis fürs nächste Mal,
    /// ohne einen Zeitverlust zu beziffern (der ist nicht gemessen).
    /// </summary>
    internal sealed class QualiFuelWatch
    {
        private int session = int.MinValue;
        private bool done;
        private ObservedRaceCall call;

        internal void Reset() { session = int.MinValue; done = false; call = null; }

        internal static bool IsQuali(SessionType t) => t == SessionType.Qualify || t == SessionType.PrivateQualify;

        /// <summary>Runden, die der Sprit reicht, und Runden, die die Restzeit noch erlaubt (+1 für die angefangene).</summary>
        internal static string Advice(float fuelLeft, float perLap, float timeLeft, float lapTime, string name)
        {
            if (!(fuelLeft > 0) || !(perLap > .1f) || !(timeLeft > 0) || !(lapTime > 10)) return null;
            int fuelLaps = (int)Math.Floor(fuelLeft / perLap);
            int needLaps = (int)Math.Ceiling(timeLeft / lapTime) + 1;
            if (fuelLaps < needLaps + 3) return null;
            float extra = fuelLeft - needLaps * perLap;
            string n = string.IsNullOrWhiteSpace(name) ? "" : name + ", ";
            string litres = RadioLanguage.Num(extra, "0");
            return RadioVariants.Pick("quali-fuel-ballast",
                RadioLanguage.Format("quali_fuel_watch.you_ve_got_fuel_for_about", n, fuelLaps, needLaps, RadioLanguage.Num(extra, "0")),
                RadioLanguage.Format("quali_fuel_watch.the_rest_of_qualifying_needs_around", n, needLaps, fuelLaps, litres),
                RadioLanguage.Format("quali_fuel_watch.you_re_carrying_a_good_litres", n, litres, fuelLaps, needLaps),
                RadioLanguage.Format("quali_fuel_watch.just_so_you_know_around_laps", n, needLaps, fuelLaps, litres));
        }

        /// <summary>
        /// LMU Bahrain 22.11.: „In der Quali keine Spritschätzung.“ Passte die Menge, schwieg Ben. Jetzt gibt es immer eine kurze
        /// Schätzung nach der ersten gemessenen Runde: reicht knapp, passt, oder reicht nicht bis zum Ende.
        /// </summary>
        internal static string Estimate(float fuelLeft, float perLap, float timeLeft, float lapTime, string name)
        {
            if (!(fuelLeft > 0) || !(perLap > .1f) || !(timeLeft > 0) || !(lapTime > 10)) return null;
            int fuelLaps = (int)Math.Floor(fuelLeft / perLap);
            int needLaps = (int)Math.Ceiling(timeLeft / lapTime) + 1;
            string n = string.IsNullOrWhiteSpace(name) ? "" : name + ", ";
            string fl = fuelLaps.ToString(), nl = needLaps.ToString();
            if (fuelLaps < needLaps)
                return RadioVariants.Pick("quali-fuel-short",
                    RadioLanguage.Format("quali_fuel_watch.fuel_is_good_for_about_laps", n, fl, nl),
                    RadioLanguage.Format("quali_fuel_watch.the_tank_won_t_last_to", n, fl, nl),
                    RadioLanguage.Format("quali_fuel_watch.fuel_warning_about_laps_left_in", n, fl, nl),
                    RadioLanguage.Format("quali_fuel_watch.your_fuel_gets_you_about_laps", n, fl, nl));
            return RadioVariants.Pick("quali-fuel-ok",
                RadioLanguage.Format("quali_fuel_watch.fuel_is_fine_about_laps_in", n, fl, nl),
                RadioLanguage.Format("quali_fuel_watch.quick_fuel_note_good_for_about", n, fl, nl),
                RadioLanguage.Format("quali_fuel_watch.the_tank_lasts_to_the_end", n, fl, nl),
                RadioLanguage.Format("quali_fuel_watch.fuel_estimate_around_laps_of_qualifying", n, nl, fl));
        }

        internal void Observe(GameStateData gs, AiRaceMemory memory, string name, DateTime now)
        {
            if (gs == null) return;
            var s = gs.SessionData;
            if (s.SessionId != session) { Reset(); session = s.SessionId; }
            if (done || !IsQuali(s.SessionType) || s.SessionPhase != SessionPhase.Green || !s.IsNewLap || gs.PitData.InPitlane) return;
            if (!gs.FuelData.FuelUseActive || !s.SessionHasFixedTime) return;
            float perLap = FuelEstimate.Consumption(memory, gs, out bool provisional, out int fullLaps);
            if (provisional || fullLaps < 1) return;
            float lap = s.LapTimePrevious > 10 && s.LapTimePrevious < 3600 ? s.LapTimePrevious : s.PlayerLapTimeSessionBest;
            string radioName = AiPersonas.CleanForRadio(name ?? "", 30, false);
            string text = Advice(gs.FuelData.FuelLeft, perLap, s.SessionTimeRemaining, lap, radioName) ??
                Estimate(gs.FuelData.FuelLeft, perLap, s.SessionTimeRemaining, lap, radioName);
            done = true; // einmal je Qualifying – auch wenn es passt, wird nicht später erneut gerechnet
            if (text == null) return;
            call = new ObservedRaceCall
            {
                Topic = "quali-fuel", Text = text, Evidence = "measured_fuel_per_lap_vs_remaining_qualifying_time", Member = TeamMember.Ben, Priority = 3,
                Position = -1, SessionId = s.SessionId, SessionType = s.SessionType, DetectedUtc = now, ExpiresUtc = now.AddSeconds(40),
                AdditionalValidity = live => !live.PitData.InPitlane
            };
            LiveDiagnostics.Decision(call.Topic, "detected", call.Evidence, text, call.EventId);
        }

        internal ObservedRaceCall Take(GameStateData gs, DateTime now, bool busy, bool benEnabled)
        {
            if (call != null && (!call.IsValid(gs, now) || call.DeliveryStartedUtc != DateTime.MinValue)) call = null;
            if (busy || !benEnabled || call == null) return null;
            return call.TryReserve(now) ? call : null;
        }
    }
}
