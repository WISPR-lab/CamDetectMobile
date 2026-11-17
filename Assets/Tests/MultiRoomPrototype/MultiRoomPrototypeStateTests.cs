using System;
using System.Linq;
using NUnit.Framework;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomPrototypeStateTests
    {
        [Test]
        public void CustomNamesAreNotDependentSetupData()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(3);
            state.ApplySpaceNames(new[] { "Bedroom", "Hallway", "Kitchen" });
            CollectionAssert.AreEqual(new[] { "Bedroom", "Hallway", "Kitchen" }, state.Areas.Select(area => area.Name));
            Assert.IsFalse(state.HasDependentSetupData, "Names typed on the count screen must not trigger the reset warning.");
        }

        [Test]
        public void ApplySpaceNamesSkipsBlanksAndNeverChangesCountOrSetup()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(3);
            state.Areas[1].IsRegistered = true;
            state.Areas[1].TagId = "tag";
            state.SetLinked("space_01", "space_02", true);
            state.ApplySpaceNames(new[] { "Bedroom", " ", "Kitchen", "Extra" });
            CollectionAssert.AreEqual(new[] { "Bedroom", "space2", "Kitchen" }, state.Areas.Select(area => area.Name));
            Assert.AreEqual(3, state.Areas.Count);
            Assert.IsTrue(state.Areas[1].IsRegistered);
            Assert.IsTrue(state.AreLinked("space_01", "space_02"));
        }

        [Test]
        public void LinksAreTwoWayAndOnlySetDoorOrOpenBoundary()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(3);
            state.SetLinked("space_02", "space_01", true);
            Assert.IsTrue(state.AreLinked("space_01", "space_02"));
            Assert.IsTrue(state.AreLinked("space_02", "space_01"));
            Assert.IsFalse(state.AreLinked("space_01", "space_03"), "Unpicked pairs are not connected.");
            Assert.IsFalse(state.AreLinked("space_02", "space_03"));
            PrototypeConnection link = state.Connections.Single(connection => connection.Connects("space_01", "space_02"));
            Assert.IsTrue(link.DoorOrOpenBoundary);
            Assert.IsFalse(link.RequiredPassThrough);
            Assert.IsFalse(link.VisibleFromEachOther);
            Assert.AreEqual(2, state.Connections.Count(connection => !connection.IsConnected));
            state.SetLinked("space_01", "space_02", false);
            Assert.IsTrue(state.Connections.All(connection => !connection.IsConnected));
        }

        [Test]
        public void FreshExperimentClearsOldRunCountersWithoutChangingReviewedLayoutOrRegistration()
        {
            var state = new MultiRoomPrototypeState(); state.ConfigureSpaces(2);
            state.Areas[0].IsRoi = true; state.Areas[1].IsTransit = true;
            state.Areas[0].IsRegistered = true; state.Areas[0].TagId = "test-registration";
            state.Connections[0].DoorOrOpenBoundary = true;
            Assert.IsTrue(state.TryBuildGroups(out _));
            state.StartSession(); state.SetDeviceValidationProgress("space_01", 4, 3, PrototypeScreen.ActionActive);
            state.ReportMistake();
            Assert.Greater(state.MistakeCount, 0);
            state.ResetArchivedExperimentProgress();
            Assert.AreEqual(0, state.MistakeCount); Assert.AreEqual(0, state.CompletedActionCount);
            Assert.AreEqual(1, state.CurrentRepetition); Assert.IsFalse(state.ActionActive); Assert.IsFalse(state.SessionStarted);
            Assert.IsTrue(state.Areas[0].IsRegistered); Assert.AreEqual("test-registration", state.Areas[0].TagId);
            Assert.IsTrue(state.Areas[0].IsRoi); Assert.IsTrue(state.Areas[1].IsTransit);
            Assert.IsTrue(state.Connections[0].DoorOrOpenBoundary); Assert.AreEqual(1, state.Areas[0].Group);
        }

        [Test]
        public void ConfigureSpacesOneCreatesOneUnregisteredDefault()
        {
            var state = new MultiRoomPrototypeState();

            state.ConfigureSpaces(1);

            Assert.AreEqual(1, state.Areas.Count);
            Assert.AreEqual("space1", state.Areas[0].Name);
            Assert.AreEqual("space_01", state.Areas[0].Id);
            Assert.IsFalse(state.Areas[0].IsRegistered);
            Assert.AreEqual(string.Empty, state.Areas[0].TagId);
            Assert.AreEqual(0, state.Connections.Count);
        }

        [Test]
        public void ConfigureSpacesFiveUsesOnlyStableGenericDefaults()
        {
            var state = new MultiRoomPrototypeState();

            state.ConfigureSpaces(5);

            CollectionAssert.AreEqual(
                new[] { "space1", "space2", "space3", "space4", "space5" },
                state.Areas.Select(area => area.Name));
            Assert.AreEqual(5, state.Areas.Select(area => area.Id).Distinct().Count());
            CollectionAssert.AreEqual(
                new[] { "space_01", "space_02", "space_03", "space_04", "space_05" },
                state.Areas.Select(area => area.Id));
            Assert.IsTrue(state.Areas.All(area => !area.IsTransit && !area.IsRoi && !area.IsRegistered));
        }

        [Test]
        public void ConfigureSpacesTwentyHasValidPairReferences()
        {
            var state = new MultiRoomPrototypeState();

            state.ConfigureSpaces(20);

            Assert.AreEqual(20, state.Areas.Count);
            Assert.AreEqual(190, state.Connections.Count);
            Assert.IsTrue(state.ConnectionsReferenceExistingSpaces());
            Assert.DoesNotThrow(() => _ = state.CurrentConnection);
        }

        [Test]
        public void RenamePersistsThroughRoiAndGroupingState()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(3);
            state.Areas[1].Name = "Living Area";
            state.Areas[1].IsRoi = true;

            Assert.IsTrue(state.TryBuildGroups(out string error), error);

            Assert.AreEqual("Living Area", state.Areas[1].Name);
            Assert.AreEqual("Living Area", state.TargetAreas.Single().Name);
            Assert.AreEqual(1, state.Areas[1].Group);
        }

        [Test]
        public void AddSpaceUsesMonotonicNameAndPreservesExistingNames()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(5);
            state.Areas[1].Name = "Living Area";

            PrototypeArea added = state.AddArea();

            Assert.AreEqual(6, state.Areas.Count);
            Assert.AreEqual("Living Area", state.Areas[1].Name);
            Assert.AreEqual("space6", added.Name);
            Assert.AreEqual("space_06", added.Id);
            Assert.IsFalse(added.IsRegistered);
            Assert.AreEqual(string.Empty, added.TagId);
            Assert.AreSame(added, state.CurrentArea);
            Assert.IsTrue(state.ConnectionsReferenceExistingSpaces());
        }

        [Test]
        public void ConfigureSpacesDestructivelyResetsDependentData()
        {
            var state = new MultiRoomPrototypeState();
            state.Areas[0].IsRegistered = true;
            state.Areas[0].TagId = "tag-1";
            state.Areas[0].IsTransit = true;
            state.Areas[1].IsRoi = true;
            state.Connections[0].DoorOrOpenBoundary = true;
            Assert.IsTrue(state.HasDependentSetupData);

            state.ConfigureSpaces(2);

            Assert.AreEqual(2, state.Areas.Count);
            Assert.IsTrue(state.Areas.All(area => !area.IsRegistered && string.IsNullOrEmpty(area.TagId)));
            Assert.IsTrue(state.Areas.All(area => !area.IsTransit && !area.IsRoi && area.Group == 0));
            Assert.IsTrue(state.Connections.All(connection => !connection.IsConnected));
            Assert.IsTrue(state.ConnectionsReferenceExistingSpaces());
            Assert.AreEqual(0, state.RegistrationIndex);
            Assert.AreEqual(0, state.ConnectionIndex);
        }

        [Test]
        public void ConfigureSpacesRejectsZero()
        {
            var state = new MultiRoomPrototypeState();
            Assert.Throws<ArgumentOutOfRangeException>(() => state.ConfigureSpaces(0));
        }

        [Test]
        public void GroupingSeparatesConnectedTargetSpaces()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(3);
            state.Areas[0].IsRoi = true;
            state.Areas[1].IsRoi = true;
            state.Connections.Single(connection => connection.Connects("space_01", "space_02"))
                .DoorOrOpenBoundary = true;

            Assert.IsTrue(state.TryBuildGroups(out string error), error);
            Assert.AreEqual(2, state.RoundCount);
            Assert.AreEqual(1, state.Areas[0].Group);
            Assert.AreEqual(2, state.Areas[1].Group);
            Assert.AreEqual(0, state.Areas[2].Group);
        }

        [Test]
        public void PassThroughSpaceRemainsGraphContextAndCannotBecomeTarget()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(2);
            state.Areas[0].IsTransit = true;
            state.Areas[0].IsRoi = true;
            state.Areas[1].IsRoi = true;

            Assert.AreEqual(1, state.TargetCount);
            Assert.AreEqual("space_02", state.TargetAreas.Single().Id);
        }

        [Test]
        public void WholeHomeIncludesOnlyTargetCapableSpaces()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(3);
            state.Areas[1].IsTransit = true;
            state.WholeHome = true;

            Assert.AreEqual(2, state.TargetCount);
            Assert.IsTrue(state.TargetAreas.All(area => !area.IsTransit));
        }

        [Test]
        public void WrongTagCandidateIsRegisteredAndNeverCurrentTarget()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(2);
            state.Areas[0].IsRoi = true;
            Assert.IsTrue(state.TryBuildGroups(out _));
            state.Areas[0].IsRegistered = true;
            state.Areas[0].TagId = "tag-current";
            Assert.IsFalse(state.CanSimulateWrongTag);

            state.Areas[1].IsRegistered = true;
            state.Areas[1].TagId = "tag-other";

            Assert.IsTrue(state.TryGetDetectedWrongArea(out PrototypeArea detected));
            Assert.AreSame(state.Areas[1], detected);
            Assert.AreNotSame(state.ActiveArea, detected);
        }

        [Test]
        public void MockServicesNeverRequireHardwareToCompleteSetup()
        {
            var space = new PrototypeArea("space_01", "space1");
            IMultiRoomActionMethodService method = MultiRoomActionMethodServiceFactory.Create(PrototypeActionMethod.QrCode);
            var connection = new MultiRoomMockConnectionService();
            MultiRoomPreflightResult result = null;

            string tag = method.RegisterArea(space, 0);
            bool accepted = connection.TryRunPreflight(1f, value => result = value);

            StringAssert.StartsWith("QR", tag);
            Assert.IsTrue(accepted);
            Assert.IsNotNull(result);
            Assert.IsTrue(result.CanContinue);
            Assert.AreEqual(MultiRoomPreflightState.Ready, result.State);
            Assert.AreEqual(MultiRoomPreflightComponentState.Ready,
                result.Find(MultiRoomPreflightComponent.AndroidBluetooth).State);
            Assert.AreEqual(MultiRoomPreflightComponentState.Ready,
                result.Find(MultiRoomPreflightComponent.CaptureState).State);
        }

        [Test]
        public void MockCompletionUsesItsCapturedResultDuringFinalNotificationReentrancy()
        {
            var connection = new MultiRoomMockConnectionService();
            MultiRoomPreflightResult completed = null;
            connection.StateChanged += result =>
            {
                if (result.State == MultiRoomPreflightState.Ready)
                    connection.SimulateConnectionLoss("Reentrant test loss.");
            };

            Assert.IsTrue(connection.TryRunPreflight(1f, result => completed = result));

            Assert.IsNotNull(completed);
            Assert.AreEqual(MultiRoomPreflightState.Ready, completed.State);
            Assert.AreEqual(MultiRoomPreflightState.ConnectionLost, connection.CurrentResult.State);
        }

        [Test]
        public void ReadyPreflightCannotOmitASafetyCriticalComponent()
        {
            var result = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready,
                new[]
                {
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.Ready, true, "Ready"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.Ready, true, "Ready"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.Ready, true, "Ready")
                },
                "Incorrectly reported ready.");

            Assert.IsFalse(result.CanContinue, "Missing capture state must fail closed.");
        }

        [Test]
        public void ReadyPreflightCannotDowngradeASafetyCriticalComponentToOptional()
        {
            var result = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready,
                new[]
                {
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.Ready, true, "Ready"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.Ready, true, "Ready"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.Ready, false, "Ready"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.CaptureState, "Network capture", MultiRoomPreflightComponentState.Ready, true, "Ready")
                },
                "Incorrectly reported ready.");

            Assert.IsFalse(result.CanContinue, "Detection server cannot be made optional by an adapter.");
        }

        [Test]
        public void ReadyPreflightRejectsNullOrDuplicateSafetyResults()
        {
            MultiRoomPreflightComponentResult bluetooth = MultiRoomPreflightResult.Check(
                MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.Ready, true, "Ready");
            MultiRoomPreflightComponentResult rpi = MultiRoomPreflightResult.Check(
                MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.Ready, true, "Ready");
            MultiRoomPreflightComponentResult server = MultiRoomPreflightResult.Check(
                MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.Ready, true, "Ready");
            MultiRoomPreflightComponentResult capture = MultiRoomPreflightResult.Check(
                MultiRoomPreflightComponent.CaptureState, "Network capture", MultiRoomPreflightComponentState.Ready, true, "Ready");

            var withNull = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready,
                new[] { bluetooth, rpi, server, capture, null },
                "Malformed result.");
            var withDuplicate = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready,
                new[] { bluetooth, bluetooth, rpi, server, capture },
                "Malformed result.");

            Assert.IsFalse(withNull.CanContinue, "A malformed component list must fail closed.");
            Assert.IsFalse(withDuplicate.CanContinue, "Duplicate safety results must fail closed.");
        }

        [Test]
        public void ReadyPreflightRequiresExactlyOneOptionalSnifferDisclosure()
        {
            MultiRoomPreflightComponentResult bluetooth = MultiRoomPreflightResult.Check(
                MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.Ready, true, "Ready");
            MultiRoomPreflightComponentResult rpi = MultiRoomPreflightResult.Check(
                MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.Ready, true, "Ready");
            MultiRoomPreflightComponentResult server = MultiRoomPreflightResult.Check(
                MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.Ready, true, "Ready");
            MultiRoomPreflightComponentResult capture = MultiRoomPreflightResult.Check(
                MultiRoomPreflightComponent.CaptureState, "Network capture", MultiRoomPreflightComponentState.Ready, true, "Ready");
            MultiRoomPreflightComponentResult sniffer = MultiRoomPreflightResult.Check(
                MultiRoomPreflightComponent.SnifferReadiness, "Wi-Fi sniffer", MultiRoomPreflightComponentState.NotExposed, false, "Not exposed");

            var missing = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready, new[] { bluetooth, rpi, server, capture }, "Malformed result.");
            var duplicate = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready, new[] { bluetooth, rpi, server, capture, sniffer, sniffer }, "Malformed result.");
            var promotedToRequired = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready,
                new[]
                {
                    bluetooth, rpi, server, capture,
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.SnifferReadiness, "Wi-Fi sniffer", MultiRoomPreflightComponentState.Ready, true, "Ready")
                },
                "Malformed result.");

            Assert.IsFalse(missing.CanContinue);
            Assert.IsFalse(duplicate.CanContinue);
            Assert.IsFalse(promotedToRequired.CanContinue);
        }

        [Test]
        public void CurrentActionCountersAdvanceFromConfiguredState()
        {
            var state = new MultiRoomPrototypeState();
            state.ConfigureSpaces(1);
            state.Areas[0].IsRoi = true;
            Assert.IsTrue(state.TryBuildGroups(out string error), error);
            state.StartSession();

            state.CompleteCurrentAction();

            Assert.AreEqual(1, state.CompletedActionCount);
            Assert.AreEqual(2, state.CurrentRepetition);
            Assert.AreEqual(1, state.CurrentRound);
            Assert.AreEqual(4, state.TotalActionCount);
        }
    }
}
