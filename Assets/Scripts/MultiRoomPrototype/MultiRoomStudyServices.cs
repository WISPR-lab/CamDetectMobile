using System;
using System.Collections.Generic;

namespace CamDetect.MultiRoomPrototype
{
    public enum MultiRoomRuntimeMode
    {
        Mock,
        Production
    }

    public enum MultiRoomPreflightState
    {
        NotChecked,
        Checking,
        Ready,
        PartiallyReady,
        Failed,
        TimedOut,
        Cancelled,
        ConnectionLost
    }

    public enum MultiRoomPreflightComponent
    {
        AndroidBluetooth,
        RfcommConnection,
        DetectionServer,
        SnifferReadiness,
        CaptureState
    }

    public enum MultiRoomPreflightComponentState
    {
        NotChecked,
        Checking,
        Ready,
        NotExposed,
        Unavailable,
        Failed
    }

    [Serializable]
    public sealed class MultiRoomPreflightComponentResult
    {
        public MultiRoomPreflightComponent Component { get; }
        public string Label { get; }
        public MultiRoomPreflightComponentState State { get; }
        public bool Required { get; }
        public string ParticipantMessage { get; }
        public string DiagnosticMessage { get; }

        public MultiRoomPreflightComponentResult(
            MultiRoomPreflightComponent component,
            string label,
            MultiRoomPreflightComponentState state,
            bool required,
            string participantMessage,
            string diagnosticMessage = "")
        {
            Component = component;
            Label = label ?? string.Empty;
            State = state;
            Required = required;
            ParticipantMessage = participantMessage ?? string.Empty;
            DiagnosticMessage = diagnosticMessage ?? string.Empty;
        }
    }

    [Serializable]
    public sealed class MultiRoomPreflightResult
    {
        private readonly List<MultiRoomPreflightComponentResult> components;

        public MultiRoomPreflightState State { get; }
        public string ParticipantMessage { get; }
        public string DiagnosticMessage { get; }
        public IReadOnlyList<MultiRoomPreflightComponentResult> Components => components;

        public bool CanContinue
        {
            get
            {
                if (State != MultiRoomPreflightState.Ready)
                    return false;

                MultiRoomPreflightComponent[] requiredComponents =
                {
                    MultiRoomPreflightComponent.AndroidBluetooth,
                    MultiRoomPreflightComponent.RfcommConnection,
                    MultiRoomPreflightComponent.DetectionServer,
                    MultiRoomPreflightComponent.CaptureState
                };

                foreach (MultiRoomPreflightComponent requiredComponent in requiredComponents)
                {
                    int matches = 0;
                    MultiRoomPreflightComponentResult matchedResult = null;
                    foreach (MultiRoomPreflightComponentResult component in components)
                    {
                        if (component == null)
                            return false;
                        if (component.Component != requiredComponent)
                            continue;
                        matches++;
                        matchedResult = component;
                    }

                    // The fixed safety-critical set cannot be omitted, duplicated,
                    // or downgraded to optional by a service implementation.
                    if (matches != 1 || matchedResult == null || !matchedResult.Required ||
                        matchedResult.State != MultiRoomPreflightComponentState.Ready)
                        return false;
                }

                int snifferMatches = 0;
                MultiRoomPreflightComponentResult snifferResult = null;
                foreach (MultiRoomPreflightComponentResult component in components)
                {
                    if (component == null)
                        return false;
                    if (component.Component != MultiRoomPreflightComponent.SnifferReadiness)
                        continue;
                    snifferMatches++;
                    snifferResult = component;
                }

                // Attachment is optional because the current server cannot prove
                // it, but the result must still disclose exactly one honest row.
                return snifferMatches == 1 && snifferResult != null && !snifferResult.Required &&
                    (snifferResult.State == MultiRoomPreflightComponentState.Ready ||
                     snifferResult.State == MultiRoomPreflightComponentState.NotExposed);
            }
        }

        public bool CanRetry =>
            State == MultiRoomPreflightState.PartiallyReady ||
            State == MultiRoomPreflightState.Failed ||
            State == MultiRoomPreflightState.TimedOut ||
            State == MultiRoomPreflightState.Cancelled ||
            State == MultiRoomPreflightState.ConnectionLost;

        public MultiRoomPreflightResult(
            MultiRoomPreflightState state,
            IEnumerable<MultiRoomPreflightComponentResult> componentResults,
            string participantMessage,
            string diagnosticMessage = "")
        {
            State = state;
            components = componentResults == null
                ? new List<MultiRoomPreflightComponentResult>()
                : new List<MultiRoomPreflightComponentResult>(componentResults);
            ParticipantMessage = participantMessage ?? string.Empty;
            DiagnosticMessage = diagnosticMessage ?? string.Empty;
        }

        public MultiRoomPreflightComponentResult Find(MultiRoomPreflightComponent component)
        {
            return components.Find(item => item != null && item.Component == component);
        }

        public static MultiRoomPreflightResult NotChecked()
        {
            return new MultiRoomPreflightResult(
                MultiRoomPreflightState.NotChecked,
                DefaultComponents(MultiRoomPreflightComponentState.NotChecked, "Not checked"),
                "Run the connection test before setup can continue.");
        }

        public static MultiRoomPreflightResult Checking()
        {
            return new MultiRoomPreflightResult(
                MultiRoomPreflightState.Checking,
                DefaultComponents(MultiRoomPreflightComponentState.Checking, "Checking"),
                "Checking the detector connection…");
        }

        public static MultiRoomPreflightResult TimedOut(string diagnosticMessage = "")
        {
            return new MultiRoomPreflightResult(
                MultiRoomPreflightState.TimedOut,
                new[]
                {
                    Check(MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.Failed, true, "Check timed out"),
                    Check(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.Failed, true, "Check timed out"),
                    Check(MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.Failed, true, "Check timed out"),
                    Check(MultiRoomPreflightComponent.SnifferReadiness, "Wi-Fi sniffer", MultiRoomPreflightComponentState.NotExposed, false, "Attachment is not exposed by the server"),
                    Check(MultiRoomPreflightComponent.CaptureState, "Network capture", MultiRoomPreflightComponentState.Failed, true, "Check timed out")
                },
                "The detector did not respond in time. Check the Raspberry Pi and Bluetooth connection, then retry.",
                diagnosticMessage);
        }

        public static MultiRoomPreflightResult Cancelled(string diagnosticMessage = "")
        {
            return new MultiRoomPreflightResult(
                MultiRoomPreflightState.Cancelled,
                new[]
                {
                    Check(MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.NotChecked, true, "Cancelled"),
                    Check(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.NotChecked, true, "Cancelled"),
                    Check(MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.NotChecked, true, "Cancelled"),
                    Check(MultiRoomPreflightComponent.SnifferReadiness, "Wi-Fi sniffer", MultiRoomPreflightComponentState.NotExposed, false, "Attachment is not exposed by the server"),
                    Check(MultiRoomPreflightComponent.CaptureState, "Network capture", MultiRoomPreflightComponentState.NotChecked, true, "Cancelled")
                },
                "Connection check cancelled. You can retry when ready.",
                diagnosticMessage);
        }

        public static MultiRoomPreflightResult ConnectionLost(string diagnosticMessage = "")
        {
            return new MultiRoomPreflightResult(
                MultiRoomPreflightState.ConnectionLost,
                new[]
                {
                    Check(MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", MultiRoomPreflightComponentState.Ready, true, "Available"),
                    Check(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", MultiRoomPreflightComponentState.Failed, true, "Connection lost"),
                    Check(MultiRoomPreflightComponent.DetectionServer, "Detection server", MultiRoomPreflightComponentState.Unavailable, true, "Unavailable"),
                    Check(MultiRoomPreflightComponent.SnifferReadiness, "Wi-Fi sniffer", MultiRoomPreflightComponentState.NotExposed, false, "Attachment is not exposed by the server"),
                    Check(MultiRoomPreflightComponent.CaptureState, "Network capture", MultiRoomPreflightComponentState.Unavailable, true, "State unavailable")
                },
                "The Raspberry Pi connection was lost. Reconnect, then retry the connection test.",
                diagnosticMessage);
        }

        public static MultiRoomPreflightComponentResult Check(
            MultiRoomPreflightComponent component,
            string label,
            MultiRoomPreflightComponentState state,
            bool required,
            string participantMessage,
            string diagnosticMessage = "")
        {
            return new MultiRoomPreflightComponentResult(
                component,
                label,
                state,
                required,
                participantMessage,
                diagnosticMessage);
        }

        private static IEnumerable<MultiRoomPreflightComponentResult> DefaultComponents(
            MultiRoomPreflightComponentState state,
            string message)
        {
            yield return Check(MultiRoomPreflightComponent.AndroidBluetooth, "Bluetooth", state, true, message);
            yield return Check(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi", state, true, message);
            yield return Check(MultiRoomPreflightComponent.DetectionServer, "Detection server", state, true, message);
            yield return Check(MultiRoomPreflightComponent.SnifferReadiness, "Wi-Fi sniffer", state, false, message);
            yield return Check(MultiRoomPreflightComponent.CaptureState, "Network capture", state, true, message);
        }
    }

    public interface IMultiRoomConnectionService
    {
        MultiRoomPreflightResult CurrentResult { get; }
        bool IsPreflightRunning { get; }
        event Action<MultiRoomPreflightResult> StateChanged;
        event Action<string> ConnectionLost;
        bool TryRunPreflight(float timeoutSeconds, Action<MultiRoomPreflightResult> completed);
        void CancelPreflight();
    }

    public interface IMultiRoomSessionService
    {
        void StartSession(MultiRoomPrototypeState state);
        void StartCapture(MultiRoomPrototypeState state);
        void StopCapture(MultiRoomPrototypeState state);
        void StopOrFinalizeSession(MultiRoomPrototypeState state);
    }

    public interface IMultiRoomActionMethodService
    {
        PrototypeActionMethod Method { get; }
        string MethodId { get; }
        string MethodLabel { get; }
        string RegistrationTitle { get; }
        string RegistrationVerb { get; }
        bool SupportsSetupRegistration { get; }
        string StartActionInstruction(string areaName);
        string FinishActionInstruction(string areaName);
        string RegisterArea(PrototypeArea area, int areaIndex);
        bool ValidateStartAction(PrototypeArea area, string observedIdentifier, out string error);
        bool ValidateFinishAction(PrototypeArea area, string observedIdentifier, out string error);
        void ResetAfterMistake(PrototypeArea area);
    }

    [Serializable]
    public sealed class StudyEvent
    {
        private static long nextEventId;
        public long EventId { get; }
        public double MonotonicTimestamp { get; }
        public string EventType { get; }
        public DateTime OccurredUtc { get; }
        public IReadOnlyDictionary<string, string> Fields { get; }

        public StudyEvent(string eventType, IReadOnlyDictionary<string, string> fields = null)
        {
            EventId = System.Threading.Interlocked.Increment(ref nextEventId);
            MonotonicTimestamp = (double)System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency;
            EventType = eventType ?? string.Empty;
            OccurredUtc = DateTime.UtcNow;
            var copy = new Dictionary<string, string>();
            if (fields != null) foreach (var field in fields) copy.Add(field.Key, field.Value);
            Fields = new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(copy);
        }
    }

    public interface IStudyEventLogger
    {
        void Log(StudyEvent studyEvent);
    }
}
