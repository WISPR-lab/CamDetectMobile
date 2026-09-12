using System;
using System.Collections;
using System.Text.RegularExpressions;
using CamDetect.BluetoothDebug;
using CamDetect.MultiRoomPrototype;
using UnityEngine;

/// <summary>
/// Production-only connection preflight for the multi-room study prototype.
///
/// This adapter deliberately has a narrow protocol boundary. It may connect to the configured
/// RFCOMM server, request server_info, and request sniffer.status. It never changes server,
/// capture, session, action, upload, or analysis state.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BluetoothRfcommClient))]
[RequireComponent(typeof(BluetoothMonitorServerClient))]
public sealed class MultiRoomProductionConnectionService : MonoBehaviour, IMultiRoomProductionConnectionService, IMultiRoomPreflightDiagnostics
{
    private const float DefaultTimeoutSeconds = 45f;
    private const int MaxDiagnosticCharacters = 900;
    private const string ExpectedService = "CamDetectRfcommDebug";
    private const string ExpectedUuid = "8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21";
    private const string ExpectedProtocol = "uint32_be_json_len + uint32_be_binary_len + json + binary";

    [Header("Existing RFCOMM clients")]
    [SerializeField] private BluetoothMonitorServerClient serverClient;
    [SerializeField] private BluetoothRfcommClient rfcommClient;

    [Header("Manual diagnostic")]
    [SerializeField, Min(1f)] private float manualDiagnosticTimeoutSeconds = DefaultTimeoutSeconds;

    private Coroutine preflightCoroutine;
    private Coroutine operationCoroutine;
    private Action<MultiRoomPreflightResult> completionCallback;
    private IMultiRoomPreflightTransport transport;
    private IMultiRoomPreflightTransport subscribedTransport;
    private double preflightStarted;
    public int ServiceInvocationCount { get; private set; }
    private MultiRoomPreflightEvidence evidence = new MultiRoomPreflightEvidence();
    public MultiRoomPreflightEvidence Evidence => evidence.Snapshot();
    public bool DevelopmentFailureForced
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return forcePreflightFailureForDevelopment;
#else
            return false;
#endif
        }
    }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [SerializeField] private bool forcePreflightFailureForDevelopment;
    public bool ForcePreflightFailureForDevelopment
    { get => forcePreflightFailureForDevelopment; set => forcePreflightFailureForDevelopment = value; }
#endif
#if UNITY_EDITOR
    private bool editorTransportInjected;
    public void ConfigureTransportForTests(IMultiRoomPreflightTransport boundary)
    {
        if (boundary == null) throw new ArgumentNullException(nameof(boundary));
        CancelActivePreflight(false);
        UnsubscribeFromConnectionLoss();
        transport = boundary;
        editorTransportInjected = true;
        SubscribeToConnectionLoss();
    }
#endif
    private int operationGeneration;
    private bool isPreflightRunning;
    private bool hadConfirmedConnection;

    public MultiRoomPreflightResult CurrentResult { get; private set; } =
        MultiRoomPreflightResult.NotChecked();

    public bool IsPreflightRunning => isPreflightRunning;

    public event Action<MultiRoomPreflightResult> StateChanged;
    public event Action<string> ConnectionLost;

    private void Awake()
    {
        ResolveClients();
        DisableImplicitConnection();
    }

    private void OnEnable()
    {
        ResolveClients();
        DisableImplicitConnection();
        SubscribeToConnectionLoss();
    }

    private void OnDisable()
    {
        UnsubscribeFromConnectionLoss();
        CancelActivePreflight(false);
    }

    private void OnDestroy()
    {
        UnsubscribeFromConnectionLoss();
        CancelActivePreflight(false);
    }

    private void Reset()
    {
        ResolveClients();
        DisableImplicitConnection();
    }

    public bool TryRunPreflight(float timeoutSeconds, Action<MultiRoomPreflightResult> completed)
    {
        ServiceInvocationCount++;
        if (isPreflightRunning)
        {
            return false;
        }

        ResolveClients();
        DisableImplicitConnection();
        SubscribeToConnectionLoss();

        int generation = unchecked(++operationGeneration);
        evidence = new MultiRoomPreflightEvidence { Generation = generation };
        preflightStarted = Time.realtimeSinceStartupAsDouble;
        hadConfirmedConnection = false;
        isPreflightRunning = true;
        completionCallback = completed;

        PreflightChecks checks = new PreflightChecks();
        Publish(checks.Build(
            MultiRoomPreflightState.Checking,
            "Checking the detector connection...",
            "Production preflight accepted; generation=" + generation + "."));

        // StateChanged listeners may cancel synchronously. Never begin transport work for a
        // generation that was invalidated while the initial state notification was delivered.
        if (!IsActiveGeneration(generation))
        {
            return true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (forcePreflightFailureForDevelopment)
        {
            checks.Rfcomm = Failed(MultiRoomPreflightComponent.RfcommConnection, "Bluetooth RFCOMM",
                "Failed", "Forced development preflight failure before any RFCOMM request.");
            Complete(generation, checks.Build(MultiRoomPreflightState.Failed,
                "Development connection failure is enabled.", "ForcePreflightFailureForDevelopment=true"));
            return true;
        }
#endif
#if !UNITY_ANDROID || UNITY_EDITOR
#if UNITY_EDITOR
        if (!editorTransportInjected)
#endif
        {
        checks.Bluetooth = Check(
            MultiRoomPreflightComponent.AndroidBluetooth,
            "Bluetooth",
            MultiRoomPreflightComponentState.Unavailable,
            true,
            "Requires an Android device",
            "Production RFCOMM is disabled outside an Android player build; the Editor mock was not used.");
        checks.Rfcomm = Unavailable(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi");
        checks.Server = Unavailable(MultiRoomPreflightComponent.DetectionServer, "Detection server");
        checks.Capture = Unavailable(MultiRoomPreflightComponent.CaptureState, "Network capture");
        Complete(
            generation,
            checks.Build(
                MultiRoomPreflightState.Failed,
                "Production connection checks require an Android device.",
                "Fail-closed platform gate: UNITY_ANDROID player is required; no RFCOMM Editor mock was contacted."));
        return true;
        }
#endif
        float effectiveTimeout = NormalizeTimeout(timeoutSeconds);
        Coroutine started = StartCoroutine(RunPreflight(generation, effectiveTimeout, checks));
        if (IsActiveGeneration(generation))
        {
            preflightCoroutine = started;
        }

        return true;
    }

    public void CancelPreflight()
    {
        CancelActivePreflight(true);
    }

    [ContextMenu("Run Production Connection Diagnostic")]
    private void RunManualDiagnostic()
    {
        bool accepted = TryRunPreflight(manualDiagnosticTimeoutSeconds, result =>
        {
            string logLine = "Multi-room production connection diagnostic: state=" + result.State
                + " canContinue=" + result.CanContinue
                + " detail=" + SanitizeDiagnostic(result.DiagnosticMessage);

            if (result.CanContinue)
            {
                Debug.Log(logLine, this);
            }
            else
            {
                Debug.LogWarning(logLine, this);
            }
        });

        if (!accepted)
        {
            Debug.LogWarning("Multi-room production connection diagnostic is already running.", this);
        }
    }

    private IEnumerator RunPreflight(int generation, float timeoutSeconds, PreflightChecks checks)
    {
        if (!IsActiveGeneration(generation))
        {
            yield break;
        }

        float deadline = Time.realtimeSinceStartup + timeoutSeconds;

        if (transport == null)
        {
            checks.Bluetooth = Failed(
                MultiRoomPreflightComponent.AndroidBluetooth,
                "Bluetooth",
                "Bluetooth setup is unavailable",
                "Required BluetoothMonitorServerClient/BluetoothRfcommClient component is missing.");
            checks.Rfcomm = Unavailable(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi");
            checks.Server = Unavailable(MultiRoomPreflightComponent.DetectionServer, "Detection server");
            checks.Capture = Unavailable(MultiRoomPreflightComponent.CaptureState, "Network capture");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Failed,
                    "The detector connection is not configured. Ask the researcher to check setup.",
                    "Preflight component resolution failed."));
            yield break;
        }

        if (!transport.HasBluetoothSupport)
        {
            checks.Bluetooth = Failed(
                MultiRoomPreflightComponent.AndroidBluetooth,
                "Bluetooth",
                "Bluetooth is unavailable",
                "BluetoothRfcommClient.HasBluetoothSupport returned false.");
            checks.Rfcomm = Unavailable(MultiRoomPreflightComponent.RfcommConnection, "Raspberry Pi");
            checks.Server = Unavailable(MultiRoomPreflightComponent.DetectionServer, "Detection server");
            checks.Capture = Unavailable(MultiRoomPreflightComponent.CaptureState, "Network capture");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Failed,
                    "Bluetooth is unavailable on this device.",
                    "Android Bluetooth Classic/RFCOMM support check failed."));
            yield break;
        }

        if (!string.Equals(transport.ServiceUuid, ExpectedUuid, StringComparison.Ordinal))
        {
            checks.Bluetooth = Check(
                MultiRoomPreflightComponent.AndroidBluetooth,
                "Bluetooth",
                MultiRoomPreflightComponentState.NotChecked,
                true,
                "Available; permission not checked",
                "Bluetooth Classic/RFCOMM support is present, but configuration failed before EnsureConnected could verify permission.");
            checks.Rfcomm = Failed(
                MultiRoomPreflightComponent.RfcommConnection,
                "Raspberry Pi",
                "Connection configuration is invalid",
                "Configured service UUID does not exactly match the shared CamDetect UUID. configured="
                    + SanitizeDiagnostic(transport.ServiceUuid) + " expected=" + ExpectedUuid + ".");
            checks.Server = Unavailable(MultiRoomPreflightComponent.DetectionServer, "Detection server");
            checks.Capture = Unavailable(MultiRoomPreflightComponent.CaptureState, "Network capture");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Failed,
                    "The detector connection is not configured. Ask the researcher to check setup.",
                    checks.Rfcomm.DiagnosticMessage));
            yield break;
        }

        if (!transport.Configured)
        {
            checks.Bluetooth = Check(
                MultiRoomPreflightComponent.AndroidBluetooth,
                "Bluetooth",
                MultiRoomPreflightComponentState.NotChecked,
                true,
                "Available; permission not checked",
                "Bluetooth Classic/RFCOMM support is present, but configuration failed before EnsureConnected could verify permission.");
            checks.Rfcomm = Failed(
                MultiRoomPreflightComponent.RfcommConnection,
                "Raspberry Pi",
                "Raspberry Pi is not configured",
                "Configured Raspberry Pi Bluetooth MAC is empty.");
            checks.Server = Unavailable(MultiRoomPreflightComponent.DetectionServer, "Detection server");
            checks.Capture = Unavailable(MultiRoomPreflightComponent.CaptureState, "Network capture");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Failed,
                    "The detector connection is not configured. Ask the researcher to check setup.",
                    checks.Rfcomm.DiagnosticMessage));
            yield break;
        }

        checks.Rfcomm = Check(
            MultiRoomPreflightComponent.RfcommConnection,
            "Raspberry Pi",
            MultiRoomPreflightComponentState.Checking,
            true,
            "Connecting",
            "EnsureConnected is checking Android permissions and the RFCOMM connection.");
        PublishProgress(generation, checks, "Connecting to the Raspberry Pi...");
        if (!IsActiveGeneration(generation))
        {
            yield break;
        }

        bool connectFinished = false;
        bool connectSucceeded = false;
        string connectDetail = string.Empty;
        operationCoroutine = StartCoroutine(transport.EnsureConnected((ok, message) =>
        {
            if (!IsActiveGeneration(generation))
            {
                return;
            }

            connectSucceeded = ok;
            connectDetail = message;
            connectFinished = true;
        }));

        while (IsActiveGeneration(generation) && !connectFinished)
        {
            if (DeadlineReached(deadline))
            {
                StopActiveOperation();
                checks.Bluetooth = Failed(
                    MultiRoomPreflightComponent.AndroidBluetooth,
                    "Bluetooth",
                    "Bluetooth permission or connection timed out",
                    "EnsureConnected exceeded the total preflight deadline.");
                checks.Rfcomm = Failed(
                    MultiRoomPreflightComponent.RfcommConnection,
                    "Raspberry Pi",
                    "Connection timed out",
                    "EnsureConnected did not finish before the total deadline.");
                CompleteTimedOut(generation, checks, timeoutSeconds, "EnsureConnected");
                yield break;
            }

            yield return null;
        }

        operationCoroutine = null;
        if (!IsActiveGeneration(generation))
        {
            yield break;
        }
        if (DeadlineReached(deadline))
        {
            checks.Bluetooth = Failed(
                MultiRoomPreflightComponent.AndroidBluetooth,
                "Bluetooth",
                "Bluetooth permission or connection timed out",
                "EnsureConnected completed only after the total preflight deadline.");
            checks.Rfcomm = Failed(
                MultiRoomPreflightComponent.RfcommConnection,
                "Raspberry Pi",
                "Connection timed out",
                "EnsureConnected completed only after the total preflight deadline.");
            CompleteTimedOut(generation, checks, timeoutSeconds, "EnsureConnected");
            yield break;
        }

        if (!connectSucceeded)
        {
            checks.Bluetooth = Failed(
                MultiRoomPreflightComponent.AndroidBluetooth,
                "Bluetooth",
                "Bluetooth permission or connection failed",
                "EnsureConnected failed; detail=" + SanitizeDiagnostic(connectDetail));
            checks.Rfcomm = Failed(
                MultiRoomPreflightComponent.RfcommConnection,
                "Raspberry Pi",
                "Could not connect",
                "EnsureConnected returned false; detail=" + SanitizeDiagnostic(connectDetail));
            checks.Server = Unavailable(MultiRoomPreflightComponent.DetectionServer, "Detection server");
            checks.Capture = Unavailable(MultiRoomPreflightComponent.CaptureState, "Network capture");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Failed,
                    "Could not connect to the Raspberry Pi. Check that it is powered on and paired, then retry.",
                    "EnsureConnected failed: " + SanitizeDiagnostic(connectDetail)));
            yield break;
        }

        if (!transport.HasRequiredPermissions)
        {
            checks.Bluetooth = Failed(
                MultiRoomPreflightComponent.AndroidBluetooth,
                "Bluetooth",
                "Bluetooth permission is required",
                "EnsureConnected returned success, but HasRequiredPermissions returned false afterward.");
            checks.Rfcomm = Failed(
                MultiRoomPreflightComponent.RfcommConnection,
                "Raspberry Pi",
                "Connection cannot be verified",
                "RFCOMM permission was absent after EnsureConnected.");
            checks.Server = Unavailable(MultiRoomPreflightComponent.DetectionServer, "Detection server");
            checks.Capture = Unavailable(MultiRoomPreflightComponent.CaptureState, "Network capture");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Failed,
                    "Bluetooth permission is required. Grant permission, then retry.",
                    "Post-EnsureConnected permission verification failed."));
            yield break;
        }

        hadConfirmedConnection = true;
        checks.Bluetooth = Ready(
            MultiRoomPreflightComponent.AndroidBluetooth,
            "Bluetooth",
            "Available and permitted",
            "HasBluetoothSupport and post-EnsureConnected HasRequiredPermissions both returned true.");
        checks.Rfcomm = Ready(
            MultiRoomPreflightComponent.RfcommConnection,
            "Raspberry Pi",
            "Connected",
            "EnsureConnected succeeded; detail=" + SanitizeDiagnostic(connectDetail));
        checks.Server = Check(
            MultiRoomPreflightComponent.DetectionServer,
            "Detection server",
            MultiRoomPreflightComponentState.Checking,
            true,
            "Validating",
            "Requesting read-only server_info.");
        PublishProgress(generation, checks, "Connected. Checking the detection server...");
        if (!IsActiveGeneration(generation))
        {
            yield break;
        }

        bool infoFinished = false;
        bool infoSucceeded = false;
        string serverInfoJson = string.Empty;
        operationCoroutine = StartCoroutine(transport.ServerInfo(id =>
        {
            if (!IsActiveGeneration(generation)) return;
            evidence.ServerInfoRequestId = BoundedIdentity(id);
            LogEvidence("server_info", "request", evidence.ServerInfoRequestId);
        }, reply =>
        {
            if (!IsActiveGeneration(generation))
            {
                return;
            }

            evidence.ServerInfoResponseId = BoundedIdentity(reply?.ResponseId);
            LogEvidence("server_info", "response", evidence.ServerInfoResponseId);
            infoSucceeded = MatchesReply(reply, evidence.ServerInfoRequestId, "server_info");
            serverInfoJson = reply?.Body ?? "No server_info response.";
            infoFinished = true;
        }));

        while (IsActiveGeneration(generation) && !infoFinished)
        {
            if (DeadlineReached(deadline))
            {
                StopActiveOperation();
                checks.Server = Failed(
                    MultiRoomPreflightComponent.DetectionServer,
                    "Detection server",
                    "Server check timed out",
                    "server_info exceeded the total preflight deadline.");
                CompleteTimedOut(generation, checks, timeoutSeconds, "server_info");
                yield break;
            }

            yield return null;
        }

        operationCoroutine = null;
        if (!IsActiveGeneration(generation))
        {
            yield break;
        }
        if (DeadlineReached(deadline))
        {
            checks.Server = Failed(
                MultiRoomPreflightComponent.DetectionServer,
                "Detection server",
                "Server check timed out",
                "server_info completed only after the total preflight deadline.");
            CompleteTimedOut(generation, checks, timeoutSeconds, "server_info");
            yield break;
        }

        if (!infoSucceeded)
        {
            checks.Server = Failed(
                MultiRoomPreflightComponent.DetectionServer,
                "Detection server",
                "Server did not respond",
                "server_info failed; detail=" + SanitizeDiagnostic(serverInfoJson));
            checks.Capture = Unavailable(MultiRoomPreflightComponent.CaptureState, "Network capture");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Failed,
                    "Connected, but the detection server could not be verified. Retry the connection test.",
                    "server_info failed: " + SanitizeDiagnostic(serverInfoJson)));
            yield break;
        }

        bool hasService = RfcommResponse.TryGetStringField(serverInfoJson, "service", out string actualService);
        bool hasUuid = RfcommResponse.TryGetStringField(serverInfoJson, "uuid", out string actualUuid);
        bool hasProtocol = RfcommResponse.TryGetStringField(serverInfoJson, "protocol", out string actualProtocol);
        bool identityMatches = hasService
            && hasUuid
            && hasProtocol
            && string.Equals(actualService, ExpectedService, StringComparison.Ordinal)
            && string.Equals(actualUuid, ExpectedUuid, StringComparison.Ordinal)
            && string.Equals(actualProtocol, ExpectedProtocol, StringComparison.Ordinal);

        if (!identityMatches)
        {
            string identityDiagnostic = "server_info contract mismatch: service=" + DiagnosticValue(hasService, actualService)
                + " expectedService=" + ExpectedService
                + "; uuid=" + DiagnosticValue(hasUuid, actualUuid)
                + " expectedUuid=" + ExpectedUuid
                + "; protocol=" + DiagnosticValue(hasProtocol, actualProtocol)
                + " expectedProtocol=" + ExpectedProtocol + ".";
            checks.Server = Failed(
                MultiRoomPreflightComponent.DetectionServer,
                "Detection server",
                "Unexpected server",
                identityDiagnostic);
            checks.Capture = Unavailable(MultiRoomPreflightComponent.CaptureState, "Network capture");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Failed,
                    "The connected detector is not the expected study server. Ask the researcher to check setup.",
                    identityDiagnostic));
            yield break;
        }

        evidence.ProtocolV2Supported = MultiRoomCaptureProtocol.SupportsV2(serverInfoJson);
        evidence.CheckpointsSupported = MultiRoomCaptureProtocol.SupportsCheckpoints(serverInfoJson);
        evidence.CaptureWithoutAnalysisSupported = MultiRoomCaptureProtocol.SupportsCaptureWithoutAnalysis(serverInfoJson);
        evidence.CaptureOnly = MultiRoomCaptureProtocol.IsCaptureOnly(serverInfoJson);
        evidence.AnalyzedStudySupported = MultiRoomAnalyzedProtocol.Supports(serverInfoJson);
        evidence.Service = actualService;
        evidence.Uuid = actualUuid;
        evidence.Protocol = actualProtocol;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log($"[MultiRoomPreflight] generation={generation} identity_verified=true service={evidence.Service} uuid={evidence.Uuid} protocol={evidence.Protocol}", this);
#endif
        checks.Server = Ready(
            MultiRoomPreflightComponent.DetectionServer,
            "Detection server",
            "Expected server and protocol",
            "server_info exactly matched service=" + ExpectedService + ", uuid=" + ExpectedUuid
                + ", protocol=" + ExpectedProtocol + ".");
        checks.Capture = Check(
            MultiRoomPreflightComponent.CaptureState,
            "Network capture",
            MultiRoomPreflightComponentState.Checking,
            true,
            "Checking",
            "Requesting read-only sniffer.status; no capture command will be sent.");
        PublishProgress(generation, checks, "Server verified. Checking network-capture state...");
        if (!IsActiveGeneration(generation))
        {
            yield break;
        }

        bool statusFinished = false;
        bool statusSucceeded = false;
        string statusJson = string.Empty;
        operationCoroutine = StartCoroutine(transport.SnifferStatus(id =>
        {
            if (!IsActiveGeneration(generation)) return;
            evidence.SnifferStatusRequestId = BoundedIdentity(id);
            LogEvidence("sniffer.status", "request", evidence.SnifferStatusRequestId);
        }, reply =>
        {
            if (!IsActiveGeneration(generation))
            {
                return;
            }

            evidence.SnifferStatusResponseId = BoundedIdentity(reply?.ResponseId);
            LogEvidence("sniffer.status", "response", evidence.SnifferStatusResponseId);
            statusSucceeded = MatchesReply(reply, evidence.SnifferStatusRequestId, "sniffer.status");
            statusJson = reply?.Body ?? "No sniffer.status response.";
            statusFinished = true;
        }));

        while (IsActiveGeneration(generation) && !statusFinished)
        {
            if (DeadlineReached(deadline))
            {
                StopActiveOperation();
                checks.Capture = Failed(
                    MultiRoomPreflightComponent.CaptureState,
                    "Network capture",
                    "Capture-state check timed out",
                    "sniffer.status exceeded the total preflight deadline.");
                CompleteTimedOut(generation, checks, timeoutSeconds, "sniffer.status");
                yield break;
            }

            yield return null;
        }

        operationCoroutine = null;
        if (!IsActiveGeneration(generation))
        {
            yield break;
        }
        if (DeadlineReached(deadline))
        {
            checks.Capture = Failed(
                MultiRoomPreflightComponent.CaptureState,
                "Network capture",
                "Capture-state check timed out",
                "sniffer.status completed only after the total preflight deadline.");
            CompleteTimedOut(generation, checks, timeoutSeconds, "sniffer.status");
            yield break;
        }

        if (!statusSucceeded)
        {
            checks.Capture = Failed(
                MultiRoomPreflightComponent.CaptureState,
                "Network capture",
                "Capture state is unavailable",
                "sniffer.status failed; detail=" + SanitizeDiagnostic(statusJson));
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Failed,
                    "Connected, but the network-capture state could not be checked. Retry the connection test.",
                    "sniffer.status failed: " + SanitizeDiagnostic(statusJson)));
            yield break;
        }

        bool hasCaptureStatus = RfcommResponse.TryGetStringField(statusJson, "status", out string captureStatus);
        if (hasCaptureStatus && string.Equals(captureStatus, "stopped", StringComparison.Ordinal))
        {
            checks.Capture = Ready(
                MultiRoomPreflightComponent.CaptureState,
                "Network capture",
                "Stopped",
                "sniffer.status returned exact status=stopped. No state-changing request was made.");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.Ready,
                    "Detector connection is ready. Network capture is stopped.",
                    "Production preflight passed using server_info and sniffer.status only."));
            yield break;
        }

        if (hasCaptureStatus && string.Equals(captureStatus, "running", StringComparison.Ordinal))
        {
            checks.Capture = Failed(
                MultiRoomPreflightComponent.CaptureState,
                "Network capture",
                "Already running",
                "sniffer.status returned exact status=running. The preflight did not stop it.");
            Complete(
                generation,
                checks.Build(
                    MultiRoomPreflightState.PartiallyReady,
                    "A previous network capture is still running. Ask the researcher to stop it, then retry.",
                    "Capture readiness failed safely: status=running; no stop request was sent."));
            yield break;
        }

        checks.Capture = Failed(
            MultiRoomPreflightComponent.CaptureState,
            "Network capture",
            "Capture state is unknown",
            "sniffer.status did not return the required exact status=stopped; actual="
                + DiagnosticValue(hasCaptureStatus, captureStatus) + ".");
        Complete(
            generation,
            checks.Build(
                MultiRoomPreflightState.PartiallyReady,
                "Connected, but the network-capture state could not be confirmed. Ask the researcher to check it, then retry.",
                checks.Capture.DiagnosticMessage));
    }

    private void CompleteTimedOut(
        int generation,
        PreflightChecks checks,
        float timeoutSeconds,
        string stage)
    {
        Complete(
            generation,
            checks.Build(
                MultiRoomPreflightState.TimedOut,
                "The detector did not respond in time. Check the Raspberry Pi and Bluetooth connection, then retry.",
                "Total preflight timeout reached at stage=" + stage
                    + "; timeoutSeconds=" + timeoutSeconds.ToString("0.###") + "."));
    }

    private void PublishProgress(int generation, PreflightChecks checks, string participantMessage)
    {
        if (!IsActiveGeneration(generation))
        {
            return;
        }

        Publish(checks.Build(
            MultiRoomPreflightState.Checking,
            participantMessage,
            "Production preflight in progress; generation=" + generation + "."));
    }

    private void Complete(int generation, MultiRoomPreflightResult result)
    {
        if (!IsActiveGeneration(generation))
        {
            return;
        }

        evidence.RoundTripMilliseconds = (Time.realtimeSinceStartupAsDouble - preflightStarted) * 1000;
        if (result.CanContinue) evidence.LastVerifiedUtc = DateTime.UtcNow.ToString("O");
        LogEvidence("preflight", result.State.ToString(), "");
        isPreflightRunning = false;
        preflightCoroutine = null;
        operationCoroutine = null;
        Action<MultiRoomPreflightResult> callback = completionCallback;
        completionCallback = null;

        Publish(result);
        callback?.Invoke(result);
    }

    private void CancelActivePreflight(bool publishCancellation)
    {
        if (!isPreflightRunning)
        {
            return;
        }

        unchecked
        {
            operationGeneration++;
        }

        StopActiveOperation();
        if (preflightCoroutine != null)
        {
            StopCoroutine(preflightCoroutine);
            preflightCoroutine = null;
        }

        isPreflightRunning = false;
        completionCallback = null;

        if (!publishCancellation)
        {
            return;
        }

        PreflightChecks checks = new PreflightChecks();
        checks.Bluetooth = Check(
            MultiRoomPreflightComponent.AndroidBluetooth,
            "Bluetooth",
            MultiRoomPreflightComponentState.NotChecked,
            true,
            "Check cancelled",
            "Logical cancellation invalidated the active generation.");
        Publish(checks.Build(
            MultiRoomPreflightState.Cancelled,
            "Connection check cancelled. You can retry when ready.",
            "Preflight was logically cancelled; any late RFCOMM callback will be ignored."));
    }

    private void HandleDisconnected(string message)
    {
        if (!hadConfirmedConnection && !isPreflightRunning)
        {
            return;
        }

        unchecked
        {
            operationGeneration++;
        }

        StopActiveOperation();
        if (preflightCoroutine != null)
        {
            StopCoroutine(preflightCoroutine);
            preflightCoroutine = null;
        }

        isPreflightRunning = false;
        hadConfirmedConnection = false;
        completionCallback = null;

        string diagnostic = "RFCOMM disconnect callback: " + SanitizeDiagnostic(message);
        MultiRoomPreflightResult result = MultiRoomPreflightResult.ConnectionLost(diagnostic);
        Publish(result);
        ConnectionLost?.Invoke(diagnostic);
    }

    private void ResolveClients()
    {
        if (!serverClient)
        {
            serverClient = GetComponent<BluetoothMonitorServerClient>();
        }

        if (serverClient)
        {
            BluetoothRfcommClient colocatedClient = serverClient.GetComponent<BluetoothRfcommClient>();
            if (colocatedClient)
            {
                rfcommClient = colocatedClient;
            }
        }

        if (!rfcommClient)
        {
            rfcommClient = GetComponent<BluetoothRfcommClient>();
        }
        if (transport == null && serverClient && rfcommClient)
            transport = new MultiRoomRfcommPreflightTransport(serverClient, rfcommClient);
    }

    private void DisableImplicitConnection()
    {
        if (serverClient)
        {
            serverClient.autoConnectOnStart = false;
        }
    }

    private void SubscribeToConnectionLoss()
    {
        if (transport == null || subscribedTransport == transport) return;
        UnsubscribeFromConnectionLoss();
        transport.Disconnected += HandleDisconnected;
        subscribedTransport = transport;
    }

    private void UnsubscribeFromConnectionLoss()
    {
        if (subscribedTransport == null) return;
        subscribedTransport.Disconnected -= HandleDisconnected;
        subscribedTransport = null;
    }

    private static bool MatchesReply(MultiRoomPreflightReply reply, string requestId, string operation) =>
        reply != null && reply.Ok && !string.IsNullOrEmpty(requestId) &&
        string.Equals(requestId, reply.ResponseId, StringComparison.Ordinal) &&
        string.Equals(operation, reply.Operation, StringComparison.Ordinal);

    private static string BoundedIdentity(string value) =>
        !string.IsNullOrEmpty(value) && Regex.IsMatch(value, "^[A-Za-z0-9_-]{1,64}$") ? value : "";

    private void LogEvidence(string operation, string phase, string identity)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log($"[MultiRoomPreflight] service_type={GetType().Name} generation={evidence.Generation} op={operation} phase={phase} id={identity} round_trip_ms={evidence.RoundTripMilliseconds:0.0} last_verified_utc={evidence.LastVerifiedUtc}", this);
#endif
    }

    private void StopActiveOperation()
    {
        if (operationCoroutine == null)
        {
            return;
        }

        StopCoroutine(operationCoroutine);
        operationCoroutine = null;
    }

    private bool IsActiveGeneration(int generation)
    {
        return isPreflightRunning && generation == operationGeneration;
    }

    private static bool DeadlineReached(float deadline)
    {
        return Time.realtimeSinceStartup >= deadline;
    }

    private static float NormalizeTimeout(float timeoutSeconds)
    {
        if (float.IsNaN(timeoutSeconds) || float.IsInfinity(timeoutSeconds))
        {
            return DefaultTimeoutSeconds;
        }

        return Mathf.Max(1f, timeoutSeconds);
    }

    private void Publish(MultiRoomPreflightResult result)
    {
        CurrentResult = result ?? MultiRoomPreflightResult.NotChecked();
        StateChanged?.Invoke(CurrentResult);
    }

    private static MultiRoomPreflightComponentResult Check(
        MultiRoomPreflightComponent component,
        string label,
        MultiRoomPreflightComponentState state,
        bool required,
        string participantMessage,
        string diagnosticMessage)
    {
        return MultiRoomPreflightResult.Check(
            component,
            label,
            state,
            required,
            participantMessage,
            diagnosticMessage);
    }

    private static MultiRoomPreflightComponentResult Ready(
        MultiRoomPreflightComponent component,
        string label,
        string participantMessage,
        string diagnosticMessage)
    {
        return Check(
            component,
            label,
            MultiRoomPreflightComponentState.Ready,
            true,
            participantMessage,
            diagnosticMessage);
    }

    private static MultiRoomPreflightComponentResult Failed(
        MultiRoomPreflightComponent component,
        string label,
        string participantMessage,
        string diagnosticMessage)
    {
        return Check(
            component,
            label,
            MultiRoomPreflightComponentState.Failed,
            true,
            participantMessage,
            diagnosticMessage);
    }

    private static MultiRoomPreflightComponentResult Unavailable(
        MultiRoomPreflightComponent component,
        string label)
    {
        return Check(
            component,
            label,
            MultiRoomPreflightComponentState.Unavailable,
            true,
            "Unavailable",
            "A preceding required check did not pass.");
    }

    private static string DiagnosticValue(bool wasPresent, string value)
    {
        return wasPresent ? "\"" + SanitizeDiagnostic(value) + "\"" : "<missing>";
    }

    private static string SanitizeDiagnostic(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "(none)";
        }

        string sanitized = Regex.Replace(
                value,
                "(\\\"token\\\"\\s*:\\s*\\\")[^\\\"]*(\\\")",
                "$1<redacted>$2",
                RegexOptions.IgnoreCase)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace('\t', ' ')
            .Trim();

        return sanitized.Length <= MaxDiagnosticCharacters
            ? sanitized
            : sanitized.Substring(0, MaxDiagnosticCharacters) + "...";
    }

    private sealed class PreflightChecks
    {
        public MultiRoomPreflightComponentResult Bluetooth = Check(
            MultiRoomPreflightComponent.AndroidBluetooth,
            "Bluetooth",
            MultiRoomPreflightComponentState.Checking,
            true,
            "Checking",
            "Waiting for the Android Bluetooth support and permission checks.");

        public MultiRoomPreflightComponentResult Rfcomm = Check(
            MultiRoomPreflightComponent.RfcommConnection,
            "Raspberry Pi",
            MultiRoomPreflightComponentState.NotChecked,
            true,
            "Not checked",
            "RFCOMM connection has not been attempted.");

        public MultiRoomPreflightComponentResult Server = Check(
            MultiRoomPreflightComponent.DetectionServer,
            "Detection server",
            MultiRoomPreflightComponentState.NotChecked,
            true,
            "Not checked",
            "server_info has not been requested.");

        public readonly MultiRoomPreflightComponentResult Sniffer = Check(
            MultiRoomPreflightComponent.SnifferReadiness,
            "Wi-Fi sniffer",
            MultiRoomPreflightComponentState.NotExposed,
            false,
            "Attachment is not exposed by the server",
            "The current server contract exposes capture process state, but no conclusive hardware-attachment field.");

        public MultiRoomPreflightComponentResult Capture = Check(
            MultiRoomPreflightComponent.CaptureState,
            "Network capture",
            MultiRoomPreflightComponentState.NotChecked,
            true,
            "Not checked",
            "sniffer.status has not been requested.");

        public MultiRoomPreflightResult Build(
            MultiRoomPreflightState state,
            string participantMessage,
            string diagnosticMessage)
        {
            return new MultiRoomPreflightResult(
                state,
                new[] { Bluetooth, Rfcomm, Server, Sniffer, Capture },
                participantMessage,
                diagnosticMessage);
        }
    }
}
