using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomStudyCoordinatorTests
    {
        private readonly List<GameObject> createdObjects = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject createdObject in createdObjects)
            {
                if (createdObject != null)
                    UnityEngine.Object.DestroyImmediate(createdObject);
            }

            createdObjects.Clear();
        }

        [TestCase(MultiRoomRuntimeMode.Mock)]
        [TestCase(MultiRoomRuntimeMode.Production)]
        public void RuntimeModeIsSelectedExplicitly(MultiRoomRuntimeMode mode)
        {
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                mode,
                new DeferredConnectionService());

            Assert.AreEqual(mode, coordinator.SelectedRuntimeMode);
            Assert.AreEqual(mode, coordinator.RuntimeMode);
            Assert.IsFalse(coordinator.IsModeLockedToMock);
        }

        [Test]
        public void ForcedMockSceneCannotSelectProductionAtRuntime()
        {
            GameObject root = CreateInactiveRoot();
            MultiRoomFlowControllerCore coordinator = root.AddComponent<MultiRoomMockFlowController>();
            coordinator.ConfigureScene(MultiRoomRuntimeMode.Production, true, null);
            root.SetActive(true);

            Assert.AreEqual(MultiRoomRuntimeMode.Production, coordinator.SelectedRuntimeMode);
            Assert.AreEqual(MultiRoomRuntimeMode.Mock, coordinator.RuntimeMode);
            Assert.IsTrue(coordinator.IsModeLockedToMock);
        }

        [Test]
        public void ConfigureSceneAfterInitializationIsRejectedWithoutRebindingServices()
        {
            GameObject root = CreateInactiveRoot();
            var providerObject = new GameObject("ProductionProvider");
            providerObject.transform.SetParent(root.transform, false);
            providerObject.SetActive(false);
            createdObjects.Add(providerObject);
            CoordinatorTestConnectionProvider provider =
                providerObject.AddComponent<CoordinatorTestConnectionProvider>();
            MultiRoomFlowControllerCore coordinator = root.AddComponent<MultiRoomMockFlowController>();
            coordinator.ConfigureScene(MultiRoomRuntimeMode.Mock, false, provider);
            root.SetActive(true);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            Assert.AreEqual(0, provider.TryRunCalls, "Mock mode must not contact the production provider.");

            Assert.Throws<InvalidOperationException>(() =>
                coordinator.ConfigureScene(MultiRoomRuntimeMode.Production, false, provider));
            Assert.AreEqual(MultiRoomRuntimeMode.Mock, coordinator.RuntimeMode);
            Assert.IsFalse(providerObject.activeSelf);
            Assert.AreEqual(0, provider.TryRunCalls,
                "A rejected mid-run mode change must not activate or contact the production provider.");
        }

        [Test]
        public void InvalidProductionProviderFailsClosedWithoutBeingActivated()
        {
            GameObject root = CreateInactiveRoot();
            var providerObject = new GameObject("InvalidProductionProvider");
            providerObject.transform.SetParent(root.transform, false);
            providerObject.SetActive(false);
            createdObjects.Add(providerObject);
            CoordinatorInvalidProviderProbe invalidProvider =
                providerObject.AddComponent<CoordinatorInvalidProviderProbe>();
            MultiRoomFlowControllerCore coordinator = root.AddComponent<MultiRoomStudyCoordinator>();
            coordinator.ConfigureScene(MultiRoomRuntimeMode.Production, false, invalidProvider);

            root.SetActive(true);
            coordinator.NavigateTo(PrototypeScreen.Connection);
            Assert.IsTrue(coordinator.TryRunConnectionPreflight());

            Assert.IsFalse(providerObject.activeSelf,
                "A serialized MonoBehaviour must implement IMultiRoomConnectionService before it is activated.");
            Assert.AreEqual(0, invalidProvider.EnableCount);
            Assert.AreEqual(MultiRoomPreflightState.Failed, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
        }

        [Test]
        public void OnlyOnePreflightCanRunConcurrently()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            Assert.IsFalse(coordinator.TryRunConnectionPreflight());
            Assert.AreEqual(1, connection.TryRunCalls);
            Assert.IsTrue(coordinator.IsPreflightRunning);
            Assert.AreEqual(MultiRoomPreflightState.Checking, coordinator.LatestPreflight.State);
        }

        [Test]
        public void ReadyPreflightEnablesContinue()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            connection.Complete(ReadyResult());

            Assert.AreEqual(MultiRoomPreflightState.Ready, coordinator.LatestPreflight.State);
            Assert.IsTrue(coordinator.CanContinueFromConnection);
            Assert.IsTrue(coordinator.State.ConnectionChecked);
            Assert.IsFalse(coordinator.IsPreflightRunning);
        }

        [Test]
        public void PartialPreflightKeepsContinueDisabled()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            coordinator.TryRunConnectionPreflight();
            connection.Complete(PartialResult());

            Assert.AreEqual(MultiRoomPreflightState.PartiallyReady, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(coordinator.State.ConnectionChecked);
        }

        [Test]
        public void FailedPreflightExposesRetry()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            coordinator.TryRunConnectionPreflight();
            connection.Complete(FailedResult());

            Assert.AreEqual(MultiRoomPreflightState.Failed, coordinator.LatestPreflight.State);
            Assert.IsTrue(coordinator.LatestPreflight.CanRetry);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
        }

        [Test]
        public void CoordinatorTimeoutIsBoundedAndRetryable()
        {
            var connection = new DeferredConnectionService();
            GameObject root = CreateInactiveRoot();
            MultiRoomFlowControllerCore coordinator = root.AddComponent<MultiRoomStudyCoordinator>();
            coordinator.ConfigureScene(MultiRoomRuntimeMode.Production, false, null, 2f);
            coordinator.ConfigureForTests(MultiRoomRuntimeMode.Production, connection);
            root.SetActive(true);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            Assert.AreEqual(2f, connection.LastTimeoutSeconds, 0.001f);
            InvokePrivate(coordinator, "TimeOutActivePreflight");

            Assert.AreEqual(1, connection.CancelCalls);
            Assert.AreEqual(MultiRoomPreflightState.TimedOut, coordinator.LatestPreflight.State);
            Assert.IsTrue(coordinator.LatestPreflight.CanRetry);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            StringAssert.Contains("retry", coordinator.LatestPreflight.ParticipantMessage.ToLowerInvariant());
        }

        [Test]
        public void CompletionAtOrAfterCoordinatorDeadlineCannotBecomeReady()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            SetPrivateField(coordinator, "preflightDeadline", Time.realtimeSinceStartup - 1f);

            connection.Complete(ReadyResult());

            Assert.AreEqual(1, connection.CancelCalls);
            Assert.AreEqual(MultiRoomPreflightState.TimedOut, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.IsPreflightRunning);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(coordinator.State.ConnectionChecked);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CheckingListenerInvalidationPreventsTransportFromStarting(bool navigateAway)
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);
            coordinator.PreflightChanged += result =>
            {
                if (result.State != MultiRoomPreflightState.Checking)
                    return;

                if (navigateAway)
                    coordinator.NavigateTo(PrototypeScreen.SpaceCount);
                else
                    coordinator.CancelConnectionPreflight();
            };

            Assert.IsFalse(coordinator.TryRunConnectionPreflight());

            Assert.AreEqual(0, connection.TryRunCalls,
                "A synchronous Checking listener invalidated the request before transport invocation.");
            Assert.AreEqual(1, connection.CancelCalls);
            Assert.AreEqual(MultiRoomPreflightState.Cancelled, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.IsPreflightRunning);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.AreEqual(
                navigateAway ? PrototypeScreen.SpaceCount : PrototypeScreen.Connection,
                coordinator.State.Screen);
        }

        [Test]
        public void OnDisableDuringActivePreflightPublishesCancelledAndIgnoresLateCompletion()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);
            Assert.IsTrue(coordinator.TryRunConnectionPreflight());

            InvokePrivate(coordinator, "OnDisable");

            Assert.AreEqual(1, connection.CancelCalls);
            Assert.AreEqual(MultiRoomPreflightState.Cancelled, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.IsPreflightRunning);

            connection.Complete(ReadyResult());

            Assert.AreEqual(MultiRoomPreflightState.Cancelled, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(coordinator.State.ConnectionChecked);
        }

        [Test]
        public void OnDisableAfterProductionReadyRequiresFreshPreflight()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);
            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            connection.Complete(ReadyResult());
            Assert.IsTrue(coordinator.CanContinueFromConnection);

            InvokePrivate(coordinator, "OnDisable");

            Assert.AreEqual(MultiRoomPreflightState.ConnectionLost, coordinator.LatestPreflight.State);
            Assert.IsTrue(coordinator.LatestPreflight.CanRetry);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(coordinator.State.ConnectionChecked);
        }

        [Test]
        public void ServiceCheckingProgressIsRelayedWhileRequestIsCurrent()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);
            var observed = new List<MultiRoomPreflightResult>();
            coordinator.PreflightChanged += observed.Add;
            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            var serviceProgress = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Checking,
                new[]
                {
                    Component(MultiRoomPreflightComponent.AndroidBluetooth, MultiRoomPreflightComponentState.Ready, true),
                    Component(MultiRoomPreflightComponent.RfcommConnection, MultiRoomPreflightComponentState.Checking, true),
                    Component(MultiRoomPreflightComponent.DetectionServer, MultiRoomPreflightComponentState.NotChecked, true),
                    Component(MultiRoomPreflightComponent.SnifferReadiness, MultiRoomPreflightComponentState.NotExposed, false),
                    Component(MultiRoomPreflightComponent.CaptureState, MultiRoomPreflightComponentState.NotChecked, true)
                },
                "Bluetooth is ready; checking the Raspberry Pi.",
                "Distinct service progress marker.");

            connection.PublishProgress(serviceProgress);

            Assert.AreSame(serviceProgress, coordinator.LatestPreflight);
            CollectionAssert.Contains(observed, serviceProgress);
            Assert.IsTrue(coordinator.IsPreflightRunning);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
        }

        [TestCase(false, MultiRoomPreflightState.Cancelled)]
        [TestCase(true, MultiRoomPreflightState.TimedOut)]
        public void CancellationExceptionStillLeavesTerminalCoordinatorState(
            bool timeOut,
            MultiRoomPreflightState expectedState)
        {
            var connection = new DeferredConnectionService
            {
                ThrowOnCancel = true
            };
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);
            Assert.IsTrue(coordinator.TryRunConnectionPreflight());

            if (timeOut)
                InvokePrivate(coordinator, "TimeOutActivePreflight");
            else
                coordinator.CancelConnectionPreflight();

            Assert.AreEqual(1, connection.CancelCalls);
            Assert.AreEqual(expectedState, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.IsPreflightRunning);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            StringAssert.Contains(
                nameof(InvalidOperationException),
                coordinator.LatestPreflight.DiagnosticMessage);
        }

        [Test]
        public void MockServiceReentrantCancellationCannotOverwriteCancelledWithReady()
        {
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Mock,
                new MultiRoomMockConnectionService());
            coordinator.NavigateTo(PrototypeScreen.Connection);
            int checkingNotifications = 0;
            coordinator.PreflightChanged += result =>
            {
                if (result.State != MultiRoomPreflightState.Checking)
                    return;

                checkingNotifications++;
                if (checkingNotifications == 2)
                    coordinator.CancelConnectionPreflight();
            };

            Assert.IsTrue(coordinator.TryRunConnectionPreflight());

            Assert.AreEqual(2, checkingNotifications,
                "Expected coordinator Checking followed by the mock service Checking event.");
            Assert.AreEqual(MultiRoomPreflightState.Cancelled, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.IsPreflightRunning);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(coordinator.State.ConnectionChecked);
        }

        [Test]
        public void CancellingPreflightIgnoresLateCompletion()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);
            coordinator.TryRunConnectionPreflight();

            coordinator.CancelConnectionPreflight();

            Assert.AreEqual(1, connection.CancelCalls);
            Assert.AreEqual(MultiRoomPreflightState.Cancelled, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.IsPreflightRunning);

            connection.Complete(ReadyResult());

            Assert.AreEqual(MultiRoomPreflightState.Cancelled, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(coordinator.State.ConnectionChecked);
        }

        [Test]
        public void NavigatingAwayInvalidatesAndCancelsActivePreflight()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);
            coordinator.TryRunConnectionPreflight();

            coordinator.NavigateTo(PrototypeScreen.SpaceCount);

            Assert.AreEqual(PrototypeScreen.SpaceCount, coordinator.State.Screen);
            Assert.AreEqual(1, connection.CancelCalls);
            Assert.AreEqual(MultiRoomPreflightState.Cancelled, coordinator.LatestPreflight.State);
            connection.Complete(ReadyResult());
            Assert.AreEqual(MultiRoomPreflightState.Cancelled, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
        }

        [Test]
        public void ConnectionLossAfterSuccessDisablesContinue()
        {
            var connection = new DeferredConnectionService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection);
            coordinator.NavigateTo(PrototypeScreen.Connection);
            coordinator.TryRunConnectionPreflight();
            connection.Complete(ReadyResult());
            Assert.IsTrue(coordinator.CanContinueFromConnection);

            connection.RaiseConnectionLost("test disconnect");

            Assert.AreEqual(MultiRoomPreflightState.ConnectionLost, coordinator.LatestPreflight.State);
            Assert.IsTrue(coordinator.LatestPreflight.CanRetry);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(coordinator.State.ConnectionChecked);
        }

        [Test]
        public void InternalMockPreflightNeedsNoProductionProviderAndSucceeds()
        {
            GameObject root = CreateInactiveRoot();
            MultiRoomFlowControllerCore coordinator = root.AddComponent<MultiRoomMockFlowController>();
            coordinator.ConfigureScene(MultiRoomRuntimeMode.Mock, true, null);
            root.SetActive(true);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            Assert.IsNull(coordinator.ProductionConnectionService);
            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            Assert.AreEqual(MultiRoomRuntimeMode.Mock, coordinator.RuntimeMode);
            Assert.AreEqual(MultiRoomPreflightState.Ready, coordinator.LatestPreflight.State);
            Assert.IsTrue(coordinator.CanContinueFromConnection);
        }

        [Test]
        public void ProductionPreflightDoesNotInvokeSessionOrActionServices()
        {
            var connection = new DeferredConnectionService();
            var session = new TrackingSessionService();
            var action = new TrackingActionMethodService();
            MultiRoomFlowControllerCore coordinator = CreateCoordinator(
                MultiRoomRuntimeMode.Production,
                connection,
                session,
                _ => action);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            connection.Complete(ReadyResult());

            Assert.AreEqual(1, connection.TryRunCalls);
            Assert.AreEqual(0, session.StartSessionCalls);
            Assert.AreEqual(0, session.StartCaptureCalls);
            Assert.AreEqual(0, session.StopCaptureCalls);
            Assert.AreEqual(0, session.StopOrFinalizeCalls);
            Assert.AreEqual(0, action.RegisterAreaCalls);
            Assert.AreEqual(0, action.ValidateStartCalls);
            Assert.AreEqual(0, action.ValidateFinishCalls);
            Assert.AreEqual(0, action.ResetAfterMistakeCalls);
        }

        private MultiRoomFlowControllerCore CreateCoordinator(
            MultiRoomRuntimeMode mode,
            IMultiRoomConnectionService connection,
            IMultiRoomSessionService session = null,
            Func<PrototypeActionMethod, IMultiRoomActionMethodService> methodFactory = null)
        {
            GameObject root = CreateInactiveRoot();
            MultiRoomFlowControllerCore coordinator = (mode == MultiRoomRuntimeMode.Mock ? (MultiRoomFlowControllerCore)root.AddComponent<MultiRoomMockFlowController>() : root.AddComponent<MultiRoomStudyCoordinator>());
            coordinator.ConfigureForTests(mode, connection, session, methodFactory);
            root.SetActive(true);
            return coordinator;
        }

        private GameObject CreateInactiveRoot()
        {
            var root = new GameObject("MultiRoomStudyCoordinatorTest");
            root.SetActive(false);
            createdObjects.Add(root);
            return root;
        }

        private static MultiRoomPreflightResult ReadyResult()
        {
            return new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready,
                new[]
                {
                    Component(MultiRoomPreflightComponent.AndroidBluetooth, MultiRoomPreflightComponentState.Ready, true),
                    Component(MultiRoomPreflightComponent.RfcommConnection, MultiRoomPreflightComponentState.Ready, true),
                    Component(MultiRoomPreflightComponent.DetectionServer, MultiRoomPreflightComponentState.Ready, true),
                    Component(MultiRoomPreflightComponent.SnifferReadiness, MultiRoomPreflightComponentState.NotExposed, false),
                    Component(MultiRoomPreflightComponent.CaptureState, MultiRoomPreflightComponentState.Ready, true)
                },
                "Detector ready.");
        }

        private static MultiRoomPreflightResult PartialResult()
        {
            return new MultiRoomPreflightResult(
                MultiRoomPreflightState.PartiallyReady,
                new[]
                {
                    Component(MultiRoomPreflightComponent.AndroidBluetooth, MultiRoomPreflightComponentState.Ready, true),
                    Component(MultiRoomPreflightComponent.RfcommConnection, MultiRoomPreflightComponentState.Ready, true),
                    Component(MultiRoomPreflightComponent.DetectionServer, MultiRoomPreflightComponentState.Failed, true),
                    Component(MultiRoomPreflightComponent.SnifferReadiness, MultiRoomPreflightComponentState.NotExposed, false),
                    Component(MultiRoomPreflightComponent.CaptureState, MultiRoomPreflightComponentState.Unavailable, true)
                },
                "Some detector checks need attention.");
        }

        private static MultiRoomPreflightResult FailedResult()
        {
            return new MultiRoomPreflightResult(
                MultiRoomPreflightState.Failed,
                new[]
                {
                    Component(MultiRoomPreflightComponent.AndroidBluetooth, MultiRoomPreflightComponentState.Failed, true),
                    Component(MultiRoomPreflightComponent.RfcommConnection, MultiRoomPreflightComponentState.Unavailable, true),
                    Component(MultiRoomPreflightComponent.DetectionServer, MultiRoomPreflightComponentState.Unavailable, true),
                    Component(MultiRoomPreflightComponent.SnifferReadiness, MultiRoomPreflightComponentState.NotExposed, false),
                    Component(MultiRoomPreflightComponent.CaptureState, MultiRoomPreflightComponentState.Unavailable, true)
                },
                "Connection check failed. Retry when ready.");
        }

        private static MultiRoomPreflightComponentResult Component(
            MultiRoomPreflightComponent component,
            MultiRoomPreflightComponentState state,
            bool required)
        {
            return MultiRoomPreflightResult.Check(
                component,
                component.ToString(),
                state,
                required,
                state.ToString());
        }

        private static void InvokePrivate(object target, string methodName)
        {
            MethodInfo method = null;
            for (Type type = target.GetType(); type != null && method == null; type = type.BaseType)
                method = type.GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, methodName);
            method.Invoke(target, null);
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = null;
            for (Type type = target.GetType(); type != null && field == null; type = type.BaseType)
                field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, fieldName);
            field.SetValue(target, value);
        }

        private sealed class DeferredConnectionService : IMultiRoomConnectionService
        {
            private Action<MultiRoomPreflightResult> completion;

            public MultiRoomPreflightResult CurrentResult { get; private set; } = MultiRoomPreflightResult.NotChecked();
            public bool IsPreflightRunning { get; private set; }
            public int TryRunCalls { get; private set; }
            public int CancelCalls { get; private set; }
            public float LastTimeoutSeconds { get; private set; }
            public bool ThrowOnCancel { get; set; }
            public event Action<MultiRoomPreflightResult> StateChanged;
            public event Action<string> ConnectionLost;

            public bool TryRunPreflight(
                float timeoutSeconds,
                Action<MultiRoomPreflightResult> completed)
            {
                if (IsPreflightRunning)
                    return false;

                TryRunCalls++;
                LastTimeoutSeconds = timeoutSeconds;
                IsPreflightRunning = true;
                completion = completed;
                CurrentResult = MultiRoomPreflightResult.Checking();
                StateChanged?.Invoke(CurrentResult);
                return true;
            }

            public void CancelPreflight()
            {
                CancelCalls++;
                if (ThrowOnCancel)
                    throw new InvalidOperationException("Synthetic cancellation failure.");

                IsPreflightRunning = false;
                CurrentResult = MultiRoomPreflightResult.Cancelled("Fake request cancelled.");
                StateChanged?.Invoke(CurrentResult);
            }

            public void PublishProgress(MultiRoomPreflightResult result)
            {
                CurrentResult = result;
                StateChanged?.Invoke(CurrentResult);
            }

            public void Complete(MultiRoomPreflightResult result)
            {
                IsPreflightRunning = false;
                CurrentResult = result;
                StateChanged?.Invoke(CurrentResult);
                completion?.Invoke(result);
            }

            public void RaiseConnectionLost(string reason)
            {
                IsPreflightRunning = false;
                CurrentResult = MultiRoomPreflightResult.ConnectionLost(reason);
                StateChanged?.Invoke(CurrentResult);
                ConnectionLost?.Invoke(reason);
            }
        }

        private sealed class TrackingSessionService : IMultiRoomSessionService
        {
            public int StartSessionCalls { get; private set; }
            public int StartCaptureCalls { get; private set; }
            public int StopCaptureCalls { get; private set; }
            public int StopOrFinalizeCalls { get; private set; }

            public void StartSession(MultiRoomPrototypeState state)
            {
                StartSessionCalls++;
            }

            public void StartCapture(MultiRoomPrototypeState state)
            {
                StartCaptureCalls++;
            }

            public void StopCapture(MultiRoomPrototypeState state)
            {
                StopCaptureCalls++;
            }

            public void StopOrFinalizeSession(MultiRoomPrototypeState state)
            {
                StopOrFinalizeCalls++;
            }
        }

        private sealed class TrackingActionMethodService : IMultiRoomActionMethodService
        {
            public PrototypeActionMethod Method => PrototypeActionMethod.NfcTag;
            public string MethodId => "tracking_nfc";
            public string MethodLabel => "Tracking NFC";
            public string RegistrationTitle => "Tracking registration";
            public string RegistrationVerb => "Register";
            public bool SupportsSetupRegistration => true;
            public int RegisterAreaCalls { get; private set; }
            public int ValidateStartCalls { get; private set; }
            public int ValidateFinishCalls { get; private set; }
            public int ResetAfterMistakeCalls { get; private set; }

            public string StartActionInstruction(string areaName)
            {
                return "Start";
            }

            public string FinishActionInstruction(string areaName)
            {
                return "Finish";
            }

            public string RegisterArea(PrototypeArea area, int areaIndex)
            {
                RegisterAreaCalls++;
                return "tracking-tag";
            }

            public bool ValidateStartAction(
                PrototypeArea area,
                string observedIdentifier,
                out string error)
            {
                ValidateStartCalls++;
                error = string.Empty;
                return true;
            }

            public bool ValidateFinishAction(
                PrototypeArea area,
                string observedIdentifier,
                out string error)
            {
                ValidateFinishCalls++;
                error = string.Empty;
                return true;
            }

            public void ResetAfterMistake(PrototypeArea area)
            {
                ResetAfterMistakeCalls++;
            }
        }
    }

    public sealed class CoordinatorTestConnectionProvider : MonoBehaviour, IMultiRoomConnectionService
    {
        public MultiRoomPreflightResult CurrentResult { get; private set; } = MultiRoomPreflightResult.NotChecked();
        public bool IsPreflightRunning => false;
        public int TryRunCalls { get; private set; }
        public event Action<MultiRoomPreflightResult> StateChanged;
        public event Action<string> ConnectionLost;

        public bool TryRunPreflight(float timeoutSeconds, Action<MultiRoomPreflightResult> completed)
        {
            TryRunCalls++;
            CurrentResult = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready,
                new[]
                {
                    Ready(MultiRoomPreflightComponent.AndroidBluetooth),
                    Ready(MultiRoomPreflightComponent.RfcommConnection),
                    Ready(MultiRoomPreflightComponent.DetectionServer),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.SnifferReadiness, "Sniffer", MultiRoomPreflightComponentState.NotExposed, false, "Not exposed"),
                    Ready(MultiRoomPreflightComponent.CaptureState)
                },
                "Ready.");
            StateChanged?.Invoke(CurrentResult);
            completed?.Invoke(CurrentResult);
            return true;
        }

        public void CancelPreflight()
        {
        }

        private static MultiRoomPreflightComponentResult Ready(MultiRoomPreflightComponent component)
        {
            return MultiRoomPreflightResult.Check(
                component, component.ToString(), MultiRoomPreflightComponentState.Ready, true, "Ready");
        }
    }

    public sealed class CoordinatorInvalidProviderProbe : MonoBehaviour
    {
        public int EnableCount { get; private set; }

        private void OnEnable()
        {
            EnableCount++;
        }
    }
}
