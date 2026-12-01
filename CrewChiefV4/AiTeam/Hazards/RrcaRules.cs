// RRCA-Regeln aus dem Mastercode (Mastercode-RRCA.cs, 30.11.2026), unverändert in der Logik.
// Alle Gefahren-, Verkehrs-, Sprit- und Messstand-Entscheidungen gehen über diese eine Stelle.
// Die Adapter liefern die Fakten aus zeitlich zusammenpassenden Daten; unbekannte positive Befunde bleiben false.
using System;

namespace CrewChiefV4.AiTeam.Hazards
{
    public enum Hazard { None, SectionCaution, Stopped, CrossingPath, Obstruction }
    public enum AudioState { Queued, Started, Interrupted, Ended, Discarded }
    public enum TimeBasis { Unknown, CurrentRace, PreviousSessionSameCombination }

    public sealed class TrafficFacts
    {
        // Nur aktiv bei fahrendem Spieler in einer für Warnungen zulässigen Phase.
        public bool WarningsApplicable;
        // Fixiert eine frische, örtlich relevante Flagge. Diese enthält keine Schuldzuweisung.
        public bool SectionCautionRelevant;
        public bool SpeakSectionCaution;
        // Nur wahr bei gleicher Session, stabiler Gegneridentität, frischen
        // unabhängigen Quellbildern und plausiblen Koordinaten; Pit/Replay ausgeschlossen.
        public bool TargetUsable;
        // Getrennte Prüfung für vorne/hinten. Aufholrate, Kurs, Abstand und
        // Fahrerwunsch berücksichtigen. Null-Abstand ist kein Richtungsnachweis.
        public bool TargetRelevant;
        // Ereignis aus Crew Chief. Bezieht sich auf dasselbe Fahrzeug und
        // denselben Abschnitt und gilt zum Zeitpunkt der Ausgabe noch.
        public bool NativeStoppedOrCrawling;
        // Persistenz aus mehreren neuen Bildern; niedrige Geschwindigkeit durch
        // geringe Ortsänderung bestätigt. Ein eingefrorener Slot erfüllt das nicht.
        public bool StoppedAcrossFreshFrames;
        // Eine Querbewegung wird erst durch einen gemessenen Verlauf zum Hindernis.
        public bool CrossesRelevantPath;
        // Lokal langsamer als mehrere unabhängige Durchfahrten vergleichbarer
        // Fahrzeuge, auch nach normalem Anbremsen. Ein trainierter Sollwert
        // oder eine fahrzeugbezogene Flagge erfüllt diese Bedingung allein nicht.
        public bool SustainedLocalAnomaly;
        // Zusätzlicher räumlicher Befund, etwa eine Blockade des Fahrwegs.
        // Nicht aus demselben Geschwindigkeitsverhältnis wie der Befund oben ableiten.
        public bool PathObstructed;
    }

    public static class RrcaRules
    {
        public static Hazard Classify(TrafficFacts f)
        {
            if (f == null || !f.WarningsApplicable) return Hazard.None;
            if (f.TargetUsable && f.TargetRelevant)
            {
                if (f.CrossesRelevantPath) return Hazard.CrossingPath;
                if (f.StoppedAcrossFreshFrames) return Hazard.Stopped;
                // Der Landmark-Befund kann auch ein noch rollendes Fahrzeug betreffen.
                if (f.NativeStoppedOrCrawling || (f.SustainedLocalAnomaly && f.PathObstructed))
                    return Hazard.Obstruction;
            }
            return f.SectionCautionRelevant && f.SpeakSectionCaution
                ? Hazard.SectionCaution : Hazard.None;
        }

        // Nur für den Kanal für gewöhnlichen Verkehr. Bestätigte Gefahren
        // werden entsprechend der separaten Sicherheitseinstellung geroutet.
        public static bool OrdinaryTrafficAllowed(bool spotterOn, bool enabledForSession,
            bool stillRelevant, bool safetyEventAlreadyCoversTarget)
        {
            return spotterOn && enabledForSession && stillRelevant && !safetyEventAlreadyCoversTarget;
        }

        // Backend-Fakten für die Dialoghistorie. Ended bedeutet technisches Clipende.
        public static string PlaybackFact(AudioState state)
        {
            switch (state)
            {
                case AudioState.Queued: return "eingeplant";
                case AudioState.Started: return "Ausgabe begonnen";
                case AudioState.Interrupted: return "Ausgabe unterbrochen";
                case AudioState.Ended: return "Ausgabe beendet";
                case AudioState.Discarded: return "vor Ausgabe verworfen";
                default: throw new ArgumentOutOfRangeException("state");
            }
        }

        // Kandidaten zuvor auf Sim, Layout, Auto, Einheiten, gültige vollständige
        // Runde und Session prüfen. Eine Quali-Runde bleibt als Schätzung markiert.
        public static TimeBasis SelectLapBasis(double? currentRaceLap, double? previousMatchingLap,
            out double seconds)
        {
            if (Positive(currentRaceLap))
            {
                seconds = currentRaceLap.Value;
                return TimeBasis.CurrentRace;
            }
            if (Positive(previousMatchingLap))
            {
                seconds = previousMatchingLap.Value;
                return TimeBasis.PreviousSessionSameCombination;
            }
            seconds = double.NaN;
            return TimeBasis.Unknown;
        }

        private static bool Positive(double? value)
        {
            return value.HasValue && value.Value > 0 && !double.IsInfinity(value.Value);
        }

        // Gesamtbedarf inklusive bereits festgelegter Reserve mit nutzbarem
        // Tankvolumen vergleichen. Aktuelle Füllmenge ist ein anderes Feld.
        public static bool? FitsUsableTank(double? requiredLitres, double? usableCapacityLitres)
        {
            if (!Positive(requiredLitres) || !Positive(usableCapacityLitres)) return null;
            return requiredLitres.Value <= usableCapacityLitres.Value;
        }

        // Kann dieselbe Antwort sowohl Fahrzustand als auch historischen
        // Messstand beschreiben? Die Eigenschaft gehört zum einzelnen Kanal.
        public static string MeasurementLabel(bool available, bool freshForDriving)
        {
            if (!available) return "unbekannt";
            return freshForDriving ? "aktuell" : "letzter Messstand";
        }
    }
}
