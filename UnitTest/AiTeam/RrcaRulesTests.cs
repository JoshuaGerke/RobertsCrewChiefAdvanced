using CrewChiefV4.AiTeam.Hazards;
using NUnit.Framework;

namespace UnitTest.AiTeamTests
{
    /// <summary>
    /// Die 22 Referenz-Prüffälle aus dem Mastercode (ReferenceChecks.Main), einzeln als Unit-Tests.
    /// Reihenfolge und Werte wie im Mastercode; jeder Fall baut seine Fakten selbst auf.
    /// </summary>
    [TestFixture, Category("AiTeam")]
    public class RrcaRulesTests
    {
        private static TrafficFacts Target() =>
            new TrafficFacts { WarningsApplicable = true, TargetUsable = true, TargetRelevant = true };

        [Test]
        public void Imola_SpeedSuspicionOnly_IsNone()
        {
            var f = Target(); f.SustainedLocalAnomaly = true;
            Assert.AreEqual(Hazard.None, RrcaRules.Classify(f));
        }

        [Test]
        public void Yellow_WithoutCulprit_IsSectionCaution()
        {
            var f = Target(); f.SustainedLocalAnomaly = true; f.SectionCautionRelevant = true; f.SpeakSectionCaution = true;
            Assert.AreEqual(Hazard.SectionCaution, RrcaRules.Classify(f));
        }

        [Test]
        public void Yellow_GeneralCallDisabled_IsNone()
        {
            var f = Target(); f.SustainedLocalAnomaly = true; f.SectionCautionRelevant = true; f.SpeakSectionCaution = false;
            Assert.AreEqual(Hazard.None, RrcaRules.Classify(f));
        }

        [Test]
        public void SustainedAnomalyAndBlockedPath_IsObstruction()
        {
            var f = Target(); f.SustainedLocalAnomaly = true; f.PathObstructed = true;
            Assert.AreEqual(Hazard.Obstruction, RrcaRules.Classify(f));
        }

        [Test]
        public void StoppedWithoutFlagOrLandmark_IsStopped()
        {
            var f = Target(); f.StoppedAcrossFreshFrames = true;
            Assert.AreEqual(Hazard.Stopped, RrcaRules.Classify(f));
        }

        [Test]
        public void CrewChiefEvent_TargetConfirmed_IsObstruction()
        {
            var f = Target(); f.NativeStoppedOrCrawling = true;
            Assert.AreEqual(Hazard.Obstruction, RrcaRules.Classify(f));
        }

        [Test]
        public void OldOrReusedSlot_IsNone()
        {
            var f = Target(); f.NativeStoppedOrCrawling = true; f.TargetUsable = false;
            Assert.AreEqual(Hazard.None, RrcaRules.Classify(f));
        }

        [Test]
        public void ConfirmedCrossing_IsCrossingPath()
        {
            var f = Target(); f.CrossesRelevantPath = true;
            Assert.AreEqual(Hazard.CrossingPath, RrcaRules.Classify(f));
        }

        [Test]
        public void HazardAlreadyPassed_IsNone()
        {
            var f = Target(); f.CrossesRelevantPath = true; f.TargetRelevant = false;
            Assert.AreEqual(Hazard.None, RrcaRules.Classify(f));
        }

        [Test]
        public void ReplayOrMenu_IsNone()
        {
            var f = Target(); f.CrossesRelevantPath = true; f.WarningsApplicable = false;
            Assert.AreEqual(Hazard.None, RrcaRules.Classify(f));
            Assert.AreEqual(Hazard.None, RrcaRules.Classify(null));
        }

        [Test]
        public void SpotterOff_BlocksOrdinaryTraffic() => Assert.IsFalse(RrcaRules.OrdinaryTrafficAllowed(false, true, true, false));

        [Test]
        public void DuplicateCall_IsBlocked() => Assert.IsFalse(RrcaRules.OrdinaryTrafficAllowed(true, true, true, true));

        [Test]
        public void OrdinaryTraffic_Allowed() => Assert.IsTrue(RrcaRules.OrdinaryTrafficAllowed(true, true, true, false));

        [Test]
        public void LastLap_AfterInterruption_IsRecordedAsInterrupted() =>
            Assert.AreEqual("Ausgabe unterbrochen", RrcaRules.PlaybackFact(AudioState.Interrupted));

        [Test]
        public void Lmu_OwnQualiLap_IsMarkedEstimate()
        {
            double seconds;
            Assert.AreEqual(TimeBasis.PreviousSessionSameCombination, RrcaRules.SelectLapBasis(-1, 106.86118, out seconds));
            Assert.AreEqual(106.86118, seconds);
        }

        [Test]
        public void CurrentRaceLap_HasPriority()
        {
            double seconds;
            Assert.AreEqual(TimeBasis.CurrentRace, RrcaRules.SelectLapBasis(107.06, 106.86, out seconds));
            Assert.AreEqual(107.06, seconds);
        }

        [Test]
        public void MissingOrInvalidTimes_AreUnknown()
        {
            double seconds;
            Assert.AreEqual(TimeBasis.Unknown, RrcaRules.SelectLapBasis(double.NaN, double.PositiveInfinity, out seconds));
            Assert.IsTrue(double.IsNaN(seconds));
        }

        [Test]
        public void RaceRoom_UnknownCapacity_IsUnknown() => Assert.IsNull(RrcaRules.FitsUsableTank(90, null));

        [Test]
        public void TotalNeedAboveCapacity_DoesNotFit() => Assert.AreEqual(false, RrcaRules.FitsUsableTank(90, 75));

        [Test]
        public void TotalNeedFits() => Assert.AreEqual(true, RrcaRules.FitsUsableTank(90, 100));

        [Test]
        public void IRacing_FrozenTyreValues_AreLastMeasurement() =>
            Assert.AreEqual("letzter Messstand", RrcaRules.MeasurementLabel(true, false));

        [Test]
        public void UnsupportedSensor_IsUnknown() => Assert.AreEqual("unbekannt", RrcaRules.MeasurementLabel(false, false));
    }
}
