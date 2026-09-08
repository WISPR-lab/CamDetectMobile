using System;
using System.Collections.Generic;

namespace CamDetect.MultiRoomPrototype
{
    public static class MultiRoomActionMethodServiceFactory
    {
        public static int TotalRegistrationCalls { get; internal set; }
        public static IMultiRoomActionMethodService Create(PrototypeActionMethod method)
        {
            return method switch
            {
                PrototypeActionMethod.ArButton => new MockArButtonMethodService(),
                PrototypeActionMethod.QrCode => new MockQrCodeMethodService(),
                _ => new MockNfcTagMethodService()
            };
        }
    }

    public sealed class MultiRoomMockConnectionService : IMultiRoomConnectionService
    {
        public static int TotalPreflightCalls { get; private set; }
        private int operationGeneration;

        public MultiRoomPreflightResult CurrentResult { get; private set; } = MultiRoomPreflightResult.NotChecked();
        public bool IsPreflightRunning { get; private set; }
        public event Action<MultiRoomPreflightResult> StateChanged;
        public event Action<string> ConnectionLost;

        public bool TryRunPreflight(float timeoutSeconds, Action<MultiRoomPreflightResult> completed)
        {
            TotalPreflightCalls++;
            if (IsPreflightRunning)
                return false;

            int generation = unchecked(++operationGeneration);
            IsPreflightRunning = true;
            CurrentResult = MultiRoomPreflightResult.Checking();
            StateChanged?.Invoke(CurrentResult);
            if (!IsPreflightRunning || generation != operationGeneration)
                return true;

            MultiRoomPreflightResult readyResult = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Ready,
                new[]
                {
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.Ready, true, "Simulated and ready"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.Ready, true, "Simulated and connected"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.Ready, true, "Simulated and ready"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.SnifferReadiness, "Wi-Fi sniffer", MultiRoomPreflightComponentState.Ready, false, "Simulated and ready"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.CaptureState, "Network capture", MultiRoomPreflightComponentState.Ready, true, "Deferred until Start Detection")
                },
                "Mock connection test completed. No production service was contacted.");
            CurrentResult = readyResult;
            IsPreflightRunning = false;
            StateChanged?.Invoke(CurrentResult);
            completed?.Invoke(readyResult);
            return true;
        }

        public void CancelPreflight()
        {
            if (!IsPreflightRunning)
                return;

            unchecked
            {
                operationGeneration++;
            }
            IsPreflightRunning = false;
            CurrentResult = MultiRoomPreflightResult.Cancelled("Mock preflight cancelled.");
            StateChanged?.Invoke(CurrentResult);
        }

        // Used only by deterministic tests; a normal mock preflight never loses a connection.
        public void SimulateConnectionLoss(string reason)
        {
            unchecked
            {
                operationGeneration++;
            }
            IsPreflightRunning = false;
            CurrentResult = MultiRoomPreflightResult.ConnectionLost(reason);
            StateChanged?.Invoke(CurrentResult);
            ConnectionLost?.Invoke(reason ?? string.Empty);
        }
    }

    public sealed class MultiRoomMockSessionService : IMultiRoomSessionService
    {
        public void StartSession(MultiRoomPrototypeState state)
        {
            // Deliberately inert. Mock mode changes only local UI state.
        }

        public void StartCapture(MultiRoomPrototypeState state)
        {
            // Deliberately inert. No network capture is started by the prototype.
        }

        public void StopCapture(MultiRoomPrototypeState state)
        {
            // Deliberately inert.
        }

        public void StopOrFinalizeSession(MultiRoomPrototypeState state)
        {
            // Deliberately inert.
        }
    }

    public sealed class InMemoryStudyEventLogger : IStudyEventLogger
    {
        private readonly List<StudyEvent> events = new();
        public IReadOnlyList<StudyEvent> Events => events;

        public void Log(StudyEvent studyEvent)
        {
            if (studyEvent != null)
                events.Add(studyEvent);
        }
    }

    internal sealed class MultiRoomUnavailableConnectionService : IMultiRoomConnectionService
    {
        public MultiRoomPreflightResult CurrentResult { get; private set; } = MultiRoomPreflightResult.NotChecked();
        public bool IsPreflightRunning => false;
        public event Action<MultiRoomPreflightResult> StateChanged;
        public event Action<string> ConnectionLost;

        public bool TryRunPreflight(float timeoutSeconds, Action<MultiRoomPreflightResult> completed)
        {
            CurrentResult = new MultiRoomPreflightResult(
                MultiRoomPreflightState.Failed,
                new[]
                {
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.Unavailable, true, "Production service unavailable"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.Unavailable, true, "Not connected"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.Unavailable, true, "Not checked"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.SnifferReadiness, "Wi-Fi sniffer", MultiRoomPreflightComponentState.NotExposed, false, "Attachment is not exposed by the server"),
                    MultiRoomPreflightResult.Check(MultiRoomPreflightComponent.CaptureState, "Network capture", MultiRoomPreflightComponentState.Unavailable, true, "Not checked")
                },
                "Production connection service is not configured. Ask the study operator to check this build.",
                "The serialized productionConnectionService does not implement IMultiRoomConnectionService.");
            StateChanged?.Invoke(CurrentResult);
            completed?.Invoke(CurrentResult);
            return true;
        }

        public void CancelPreflight()
        {
        }
    }

    internal abstract class MockActionMethodServiceBase : IMultiRoomActionMethodService
    {
        public abstract PrototypeActionMethod Method { get; }
        public abstract string MethodId { get; }
        public abstract string MethodLabel { get; }
        public abstract string RegistrationTitle { get; }
        public abstract string RegistrationVerb { get; }
        public bool SupportsSetupRegistration => true;
        public abstract string StartActionInstruction(string areaName);
        public abstract string FinishActionInstruction(string areaName);
        public abstract string RegisterArea(PrototypeArea area, int areaIndex);

        public bool ValidateStartAction(PrototypeArea area, string observedIdentifier, out string error)
        {
            error = area == null ? "No target space is selected." : string.Empty;
            return area != null;
        }

        public bool ValidateFinishAction(PrototypeArea area, string observedIdentifier, out string error)
        {
            error = area == null ? "No active target space is selected." : string.Empty;
            return area != null;
        }

        public void ResetAfterMistake(PrototypeArea area)
        {
            // The authoritative prototype state owns recovery; no device state exists.
        }
    }

    internal sealed class MockArButtonMethodService : MockActionMethodServiceBase
    {
        public override PrototypeActionMethod Method => PrototypeActionMethod.ArButton;
        public override string MethodId => "ar_button";
        public override string MethodLabel => "AR + Button";
        public override string RegistrationTitle => "Confirm spaces from the map";
        public override string RegistrationVerb => "Confirm mock map space";
        public override string StartActionInstruction(string areaName) => "Tap Start Action before entering.";
        public override string FinishActionInstruction(string areaName) => "Tap Action Finished after you exit.";
        public override string RegisterArea(PrototypeArea area, int areaIndex)
        { MultiRoomActionMethodServiceFactory.TotalRegistrationCalls++; return $"MAP | {area.Id.ToUpperInvariant()}"; }
    }

    internal sealed class MockQrCodeMethodService : MockActionMethodServiceBase
    {
        public override PrototypeActionMethod Method => PrototypeActionMethod.QrCode;
        public override string MethodId => "qr_code";
        public override string MethodLabel => "QR Code";
        public override string RegistrationTitle => "Register space QR code";
        public override string RegistrationVerb => "Scan mock QR code";
        public override string StartActionInstruction(string areaName) => $"Scan the {areaName} code before entering.";
        public override string FinishActionInstruction(string areaName) => $"Scan the same {areaName} code after exiting.";
        public override string RegisterArea(PrototypeArea area, int areaIndex)
        { MultiRoomActionMethodServiceFactory.TotalRegistrationCalls++; return $"QR | TAG_{areaIndex + 1:000}"; }
    }

    internal sealed class MockNfcTagMethodService : MockActionMethodServiceBase
    {
        public override PrototypeActionMethod Method => PrototypeActionMethod.NfcTag;
        public override string MethodId => "nfc_tag";
        public override string MethodLabel => "NFC Tag";
        public override string RegistrationTitle => "Register space NFC tag";
        public override string RegistrationVerb => "Tap mock NFC tag";
        public override string StartActionInstruction(string areaName) => $"Tap the {areaName} tag before entering.";
        public override string FinishActionInstruction(string areaName) => $"Tap the same {areaName} tag after exiting.";
        public override string RegisterArea(PrototypeArea area, int areaIndex)
        { MultiRoomActionMethodServiceFactory.TotalRegistrationCalls++; return $"NFC | 04:A{areaIndex + 1}:B2:C3"; }
    }
}
