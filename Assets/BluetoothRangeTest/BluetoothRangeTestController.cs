using System;
using System.Collections;
using System.Globalization;
using CamDetect.BluetoothDebug;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace CamDetect.BluetoothRangeTest
{
    // Owns only this experiment. Framing, IDs, native calls and response correlation stay in the existing client.
    public sealed class BluetoothRangeTestController : MonoBehaviour
    {
        [SerializeField] private BluetoothRfcommClient client;
        [SerializeField] private BluetoothRangeTestView view;
        [SerializeField] private string macAddress;
        [SerializeField] private string serviceUuid = RfcommDebugProtocol.DefaultServiceUuid;
        [SerializeField] private string token;
        [SerializeField, Min(1f)] private float heartbeatIntervalSeconds = 1f;
        [SerializeField, Min(1f)] private float requestTimeoutSeconds = 3f;
        [SerializeField, Min(0.1f)] private float healthyWindowSeconds = 2f;
        [SerializeField, Min(0.2f)] private float lostWindowSeconds = 5f;

        private readonly Stopwatch clock = Stopwatch.StartNew();
        private BluetoothRangeTestLogger logger;
        private Coroutine heartbeatLoop;
        private Sample pending;
        private bool initialized, connecting, disconnecting, verified, socketConnected;
        private bool active, sampling, paused, interrupted, invalidated, destroyed, logFault;
        private bool sleepOverridden;
        private int previousSleepTimeout, heartbeatsSent, responsesReceived, consecutiveFailures;
        private double sessionStart, lastSuccess = -1, nextRefresh, nextFlush;
        private double? lastRtt, firstLoss;
        private string lastSuccessUtc = "Never", state = "Disconnected", applicationState = "Unverified";
        private string lastError = "", logErrorMessage = "", diagnostic = "No send attempted", sessionId, outputDirectory = "";

        private sealed class Sample
        {
            public string Id, StartUtc, Route, Position, Distance, Notes;
            public int Sequence;
            public double Start, StartElapsed;
            public bool Verification, Flushed;
        }

        private static bool AndroidDevice => Application.platform == RuntimePlatform.Android && !Application.isEditor;
        private double Now => clock.Elapsed.TotalSeconds;
        private double ElapsedMs => Math.Max(0, (Now - sessionStart) * 1000);
        private bool CanStart => AndroidDevice && verified && socketConnected && !connecting && !disconnecting
            && !active && logger == null && string.IsNullOrEmpty(outputDirectory) && pending == null
            && lastSuccess >= 0 && Now - lastSuccess < lostWindowSeconds;

        private void Start()
        {
            if (!client || !view)
            {
                Debug.LogError("[BluetoothRangeTest] Scene client/view reference is missing.");
                enabled = false;
                return;
            }

            heartbeatIntervalSeconds = Mathf.Max(1f, heartbeatIntervalSeconds);
            requestTimeoutSeconds = Mathf.Max(1f, requestTimeoutSeconds);
            lostWindowSeconds = Mathf.Max(healthyWindowSeconds + 0.1f, lostWindowSeconds);
            view.connectButton.onClick.AddListener(ConnectNearRpi);
            view.verifyButton.onClick.AddListener(VerifyConnection);
            view.startButton.onClick.AddListener(StartSustainedTest);
            view.markButton.onClick.AddListener(MarkPosition);
            view.stopButton.onClick.AddListener(StopAndSave);
            view.disconnectButton.onClick.AddListener(Disconnect);
            view.resetButton.onClick.AddListener(ResetSession);
            ResetSession();
            view.configText.text = "RPi: " + macAddress + "\nRFCOMM UUID: " + serviceUuid;

            // Do not initialize or call the existing client's Editor mock branch.
            if (AndroidDevice)
            {
                client.OnConnected += HandleConnected;
                client.OnDisconnected += HandleDisconnected;
                client.OnError += HandleError;
                client.OnStatus += HandleStatus;
                client.OnFrameSent += HandleFrameSent;
                client.OnFrameSendError += HandleFrameSendError;
                initialized = true;
                client.Initialize(client.gameObject);
                socketConnected = client.IsConnected();
                state = socketConnected ? "Connected; verify application response" : "Disconnected";
            }
            RefreshView();
        }

        private void Update()
        {
            if (!view || Now < nextRefresh) return;
            nextRefresh = Now + 0.1;
            if (initialized && !paused && !connecting)
            {
                socketConnected = client.IsConnected();
                if (active && sampling && !socketConnected)
                    HaltTransport("Existing API reports socket disconnected.");
            }
            if (logger != null && Now >= nextFlush)
            {
                nextFlush = Now + 2;
                FlushLog();
            }
            UpdateLiveness();
            RefreshView();
        }

        private void ConnectNearRpi()
        {
            if (!initialized || active || connecting || disconnecting || socketConnected || pending != null) return;
            if (!string.IsNullOrEmpty(outputDirectory)) return;
            if (!client.HasBluetoothSupport())
            {
                lastError = "Bluetooth support is unavailable.";
                return;
            }
            if (!client.HasRequiredPermissions())
            {
                client.RequestRequiredPermissions();
                state = "Grant Bluetooth permission, then press Connect again";
                return;
            }
            if (string.IsNullOrWhiteSpace(macAddress) || serviceUuid != RfcommDebugProtocol.DefaultServiceUuid)
            {
                lastError = "Check this scene's MAC and shared service UUID in the Inspector.";
                return;
            }
            connecting = true;
            verified = false;
            lastError = "";
            state = "Connecting near RPi (wait for native result; no cancel API)...";
            diagnostic = "Connect requested; no send attempted";
            Debug.Log("[BluetoothRangeTest] CONNECT requested by user.");
            client.Connect(macAddress.Trim(), serviceUuid);
            RefreshView();
        }

        private void VerifyConnection()
        {
            if (!initialized || active || connecting || disconnecting || !socketConnected || pending != null) return;
            if (!string.IsNullOrEmpty(outputDirectory)) return;
            state = "Verifying application response...";
            SendHealth(true);
            RefreshView();
        }

        private void StartSustainedTest()
        {
            if (!CanStart || !TryDistance(out _)) return;
            sessionId = BluetoothRangeTestLogger.NormalizeSessionId(view.sessionIdInput.text);
            try
            {
                logger = new BluetoothRangeTestLogger(Application.persistentDataPath, sessionId);
                outputDirectory = logger.OutputDirectory;
            }
            catch (Exception ex)
            {
                logger = null;
                lastError = "Cannot create CSV (use a new Session ID if it already exists): " + ex.Message;
                return;
            }
            view.sessionIdInput.text = sessionId;
            sessionStart = Now;
            heartbeatsSent = responsesReceived = consecutiveFailures = 0;
            firstLoss = null;
            interrupted = invalidated = logFault = false;
            active = sampling = true;
            state = "Sustained test running";
            applicationState = "Healthy";
            previousSleepTimeout = Screen.sleepTimeout;
            sleepOverridden = true;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Write("TEST_STARTED", "verified_connection", flush: true);
            UpdateLiveness();
            if (sampling) heartbeatLoop = StartCoroutine(HeartbeatLoop());
            RefreshView();
        }

        private IEnumerator HeartbeatLoop()
        {
            while (active && sampling)
            {
                while (paused && active && sampling) yield return new WaitForSecondsRealtime(0.1f);
                if (!active || !sampling) break;
                double started = Now;
                SendHealth(false);
                // At most one outstanding request. Slow/failed requests reduce the sampling rate.
                while (pending != null && active && sampling) yield return new WaitForSecondsRealtime(0.05f);
                while (active && sampling && Now - started < heartbeatIntervalSeconds)
                    yield return new WaitForSecondsRealtime(0.05f);
            }
            heartbeatLoop = null;
        }

        private void SendHealth(bool verification)
        {
            if (pending != null || destroyed) return;
            var request = RfcommDebugProtocol.Health(token);
            var sample = new Sample
            {
                Id = request.Id, Sequence = verification ? 0 : ++heartbeatsSent,
                Verification = verification, Start = Now, StartUtc = UtcNow(), StartElapsed = ElapsedMs,
                Route = view.routeIdInput.text, Position = view.positionInput.text,
                Distance = ReadDistance(), Notes = view.notesInput.text
            };
            pending = sample; // Pre-send failures can invoke the callback synchronously.
            diagnostic = "Send attempted; waiting for flush callback";
            Write(verification ? "VERIFY_REQUEST" : "HEARTBEAT_REQUEST", "send_attempted", sample: sample);
            Debug.Log("[BluetoothRangeTest] SEND attempted seq=" + sample.Sequence + " id=" + sample.Id + " op=health");
            try
            {
                client.SendRequest(request, response => CompleteHealth(sample, response), requestTimeoutSeconds);
            }
            catch (Exception ex)
            {
                // A scene-local catch; no transport retry, replacement socket or private API access.
                CompleteHealth(sample, new RfcommResponse { Id = sample.Id, Operation = "health", Error = ex.Message });
            }
        }

        private void CompleteHealth(Sample sample, RfcommResponse response)
        {
            if (destroyed || pending != sample) return; // Ignore completion after Stop/Reset/destroy.
            pending = null;
            double received = Now;
            bool hasResponse = response != null && !string.IsNullOrEmpty(response.RawJson);
            bool timeout = !hasResponse && response != null
                && (response.Error ?? "").StartsWith("TIMEOUT", StringComparison.Ordinal);
            bool bodyOk = response != null && RfcommResponse.TryGetBoolField(response.BodyRawJson, "ok", out bool ok) && ok;
            bool success = hasResponse && response.Id == sample.Id && response.Operation == "health"
                && response.Ok && response.Status == 200 && string.IsNullOrEmpty(response.Error) && bodyOk;
            string result = success ? "success" : timeout ? "timeout" : !hasResponse ? "transport_error"
                : response.Id != sample.Id || response.Operation != "health" || response.Ok ? "protocol_error" : "server_error";
            string error = success ? "" : (response == null ? "Empty request callback." : response.Error);
            if (!success && string.IsNullOrEmpty(error)) error = "Invalid health response; expected ok=true, status=200, body.ok=true.";

            if (success)
            {
                // Observe any >=5 s gap before the arriving response changes the liveness clock.
                UpdateLiveness();
                lastSuccess = received;
                lastSuccessUtc = UtcNow();
                lastRtt = (received - sample.Start) * 1000;
                consecutiveFailures = 0;
                lastError = "";
                diagnostic = "Application response received";
                if (sample.Verification)
                {
                    verified = true;
                    state = "Ready: application response verified";
                }
                else responsesReceived++;
                SetApplicationState("Healthy");
            }
            else
            {
                lastError = error;
                diagnostic = sample.Flushed ? "Flushed; no valid application response" : "Send attempted; flush not confirmed";
                if (sample.Verification)
                {
                    verified = false;
                    state = "Verification failed";
                    applicationState = "Unverified";
                }
                else
                {
                    consecutiveFailures++;
                    if (result == "transport_error") SetApplicationState("Lost");
                }
            }

            Write(sample.Verification ? "VERIFY_RESULT" : "HEARTBEAT_RESULT", result, error, sample,
                hasResponse ? (double?)((received - sample.Start) * 1000) : null,
                hasResponse ? UtcNow() : "", hasResponse ? (double?)ElapsedMs : null);
            Debug.Log("[BluetoothRangeTest] RESULT seq=" + sample.Sequence + " id=" + sample.Id + " result=" + result);
            if (!success && !sample.Verification && result == "transport_error")
            {
                socketConnected = client.IsConnected();
                if (!socketConnected) HaltTransport(error);
            }
            RefreshView();
        }

        private void UpdateLiveness()
        {
            if (!active || !sampling || lastSuccess < 0) return;
            double age = Now - lastSuccess;
            // Lost is held until a valid response; a cached recent success cannot erase an explicit error.
            if (applicationState == "Lost") return;
            SetApplicationState(age >= lostWindowSeconds ? "Lost" : age >= healthyWindowSeconds ? "Degraded" : "Healthy");
        }

        private void SetApplicationState(string next)
        {
            if (applicationState == next) return;
            bool recovered = applicationState == "Lost" && next == "Healthy";
            applicationState = next;
            if (!active) return;
            if (next == "Lost")
            {
                if (!firstLoss.HasValue) firstLoss = ElapsedMs;
                Write("LINK_LOST", "lost", lastError, flush: true);
            }
            else if (recovered) Write("LINK_RECOVERED", "valid_response_on_existing_connection", flush: true);
            else if (next == "Degraded") Write("LINK_DEGRADED", "no_recent_valid_response", flush: true);
            else Write("LINK_HEALTHY", "valid_response", flush: true);
        }

        private void HaltTransport(string error)
        {
            if (!active) return;
            lastError = error;
            SetApplicationState("Lost");
            if (sampling) Write("HEARTBEATS_HALTED", "transport_unavailable", error, flush: true);
            sampling = false;
            state = "Test halted: transport unavailable; Stop and Save";
        }

        private void HandleConnected(string message)
        {
            socketConnected = true;
            connecting = disconnecting = false;
            if (active)
            {
                // The current client never reconnects itself. A second connect event invalidates this run.
                invalidated = true;
                sampling = false;
                state = "INVALID: unexpected connection event; Stop and Save";
                Write("AUTO_RECONNECT_DETECTED", "run_invalidated", message, flush: true);
                return;
            }
            verified = false;
            state = "Connected; press Verify Connection";
            diagnostic = "Socket connected; no send attempted";
            Debug.Log("[BluetoothRangeTest] CONNECTED; no health send attempted yet.");
        }

        private void HandleDisconnected(string message)
        {
            // A native Connect can close a previous connection before its new socket attempt finishes.
            if (connecting)
            {
                socketConnected = false;
                return;
            }
            socketConnected = connecting = disconnecting = verified = false;
            if (active) HaltTransport(message);
            else state = string.IsNullOrEmpty(outputDirectory) ? "Disconnected" : "Stopped and disconnected";
            Write("DISCONNECTED", "transport_error", message, flush: true);
        }

        private void HandleError(string message)
        {
            lastError = message;
            if (connecting)
            {
                // The native API has no cancel handle. Unlock only for its exposed terminal failures.
                bool terminal = message.StartsWith("RFCOMM connect failed.", StringComparison.Ordinal)
                    || message.StartsWith("Connect failed:", StringComparison.Ordinal)
                    || message.StartsWith("Missing Bluetooth permission", StringComparison.Ordinal)
                    || message.StartsWith("This Android device does not report Bluetooth Classic support.", StringComparison.Ordinal)
                    || message.StartsWith("Invalid RFCOMM UUID:", StringComparison.Ordinal);
                if (terminal) connecting = false;
                state = terminal ? "Connection failed; retry near RPi" : "Connection error; waiting for native result";
            }
            Debug.LogWarning("[BluetoothRangeTest] " + message);
        }

        private void HandleStatus(string message)
        {
            // Existing native diagnostics identify send/flush/read stages without changing their implementation.
            Debug.Log("[BluetoothRangeTest/client] " + message);
        }

        private void HandleFrameSent(string message)
        {
            if (pending == null || !HasRequestId(message, pending.Id)) return;
            pending.Flushed = true;
            diagnostic = "Flush confirmed; waiting for application response";
            Write("FRAME_FLUSHED", "flush_confirmed", sample: pending);
            Debug.Log("[BluetoothRangeTest] FLUSH confirmed id=" + pending.Id + "; awaiting response.");
        }

        private void HandleFrameSendError(string message)
        {
            // Request callback owns failure counting; this event records the exposed send-stage evidence only.
            // A timed-out native write may finish after Reset; it must not mark a subsequent run Lost.
            if (pending != null && HasRequestId(message, pending.Id))
                Write("FRAME_SEND_ERROR", "transport_error", message, sample: pending, flush: true);
        }

        private static bool HasRequestId(string message, string id)
        {
            return !string.IsNullOrEmpty(message) && (message + " ").Contains("id=" + id + " ");
        }

        private void MarkPosition()
        {
            if (!active || !TryDistance(out _)) return;
            UpdateLiveness();
            Write("POSITION_MARK", applicationState, flush: true);
        }

        private void StopAndSave()
        {
            if (!active) return;
            sampling = false;
            if (heartbeatLoop != null) StopCoroutine(heartbeatLoop);
            heartbeatLoop = null;
            if (pending != null)
            {
                Write("HEARTBEAT_RESULT", "stopped_before_completion", "Request is not cancelled by the public API; later callback ignored.", pending);
                pending = null;
            }
            Write("TEST_STOPPED", invalidated ? "invalidated" : interrupted ? "interrupted" : "stopped", flush: true);
            active = false;
            RestoreSleep();
            CloseLog();
            state = logFault ? "Stopped; CSV error (see Last error)" : "Stopped and saved";
            RefreshView();
        }

        private void Disconnect()
        {
            if (!initialized || connecting || disconnecting) return;
            if (active) StopAndSave();
            pending = null;
            connecting = verified = false;
            disconnecting = true;
            state = "Disconnecting...";
            Debug.Log("[BluetoothRangeTest] DISCONNECT requested by user.");
            client.Disconnect();
            RefreshView();
        }

        private void ResetSession()
        {
            if (active || pending != null || connecting || disconnecting) return;
            verified = interrupted = invalidated = logFault = false;
            heartbeatsSent = responsesReceived = consecutiveFailures = 0;
            firstLoss = lastRtt = null;
            lastSuccess = -1;
            lastSuccessUtc = "Never";
            outputDirectory = lastError = logErrorMessage = "";
            applicationState = "Unverified";
            diagnostic = "No send attempted";
            state = socketConnected ? "Connected; press Verify Connection" : "Disconnected";
            view.sessionIdInput.text = "BT_RANGE_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(view.distanceInput.text)) view.distanceInput.text = "0";
            RefreshView();
        }

        private void Write(string eventType, string result, string error = "", Sample sample = null,
            double? rtt = null, string responseUtc = "", double? responseElapsed = null, bool flush = false)
        {
            if (logger == null || logFault) return;
            try
            {
                logger.Write(new BluetoothRangeTestLogger.Record
                {
                    SessionId = sessionId, UtcTimestamp = UtcNow(), ElapsedMs = ElapsedMs,
                    EventType = eventType, RouteId = sample == null ? view.routeIdInput.text : sample.Route,
                    PositionLabel = sample == null ? view.positionInput.text : sample.Position,
                    DistanceM = sample == null ? ReadDistance() : sample.Distance,
                    HeartbeatSequence = sample == null ? heartbeatsSent : sample.Sequence,
                    SocketConnected = socketConnected ? "true" : "false",
                    ApplicationAlive = applicationState == "Healthy" ? "true" : "false",
                    Result = result, RttMs = sample == null ? lastRtt : rtt,
                    HeartbeatsSent = heartbeatsSent, ResponsesReceived = responsesReceived,
                    ConsecutiveFailures = consecutiveFailures, FirstLossElapsedMs = firstLoss,
                    ErrorMessage = error, Notes = sample == null ? view.notesInput.text : sample.Notes,
                    RequestStartUtc = sample == null ? "" : sample.StartUtc,
                    RequestStartElapsedMs = sample == null ? (double?)null : sample.StartElapsed,
                    ResponseUtc = responseUtc, ResponseElapsedMs = responseElapsed
                }, flush);
            }
            catch (Exception ex) { LogFailure(ex); }
        }

        private void FlushLog()
        {
            if (logger == null) return;
            try { logger.Flush(); }
            catch (Exception ex) { LogFailure(ex); }
        }

        private void CloseLog()
        {
            if (logger == null) return;
            try { logger.Dispose(); }
            catch (Exception ex) { LogFailure(ex); }
            logger = null;
        }

        private void LogFailure(Exception ex)
        {
            logFault = true;
            sampling = false;
            lastError = logErrorMessage = "CSV write failed: " + ex.Message;
            state = "Test halted: CSV error; Stop and Save";
            Debug.LogError("[BluetoothRangeTest] " + lastError);
        }

        private bool TryDistance(out double distance)
        {
            bool valid = double.TryParse(view.distanceInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out distance)
                && !double.IsNaN(distance) && !double.IsInfinity(distance) && distance >= 0;
            if (!valid) lastError = "Enter a nonnegative distance in meters (decimal point: .).";
            return valid;
        }

        private string ReadDistance()
        {
            // A partially edited distance is left blank on heartbeat records, never silently turned into zero.
            return double.TryParse(view.distanceInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0 ? Number(value) : "";
        }

        private void RefreshView()
        {
            if (!view) return;
            bool available = initialized && !active && !connecting && !disconnecting && pending == null
                && string.IsNullOrEmpty(outputDirectory);
            view.connectButton.interactable = available && !socketConnected;
            view.verifyButton.interactable = available && socketConnected;
            view.startButton.interactable = CanStart;
            view.markButton.interactable = active && !logFault;
            view.stopButton.interactable = active;
            view.disconnectButton.interactable = initialized && !connecting && !disconnecting && (socketConnected || active);
            view.resetButton.interactable = !active && !connecting && !disconnecting && pending == null;
            view.sessionIdInput.interactable = !active && string.IsNullOrEmpty(outputDirectory);
            string first = firstLoss.HasValue ? Number(firstLoss.Value / 1000) + " s from test start" : "Not observed";
            string app = !active && verified && lastSuccess >= 0 && Now - lastSuccess >= lostWindowSeconds
                && string.IsNullOrEmpty(outputDirectory) ? "Verification stale; verify again" : applicationState;
            view.statusText.text = "Test: " + (AndroidDevice ? state : "Android device required")
                + "\nSocket connected (reported): " + (AndroidDevice ? socketConnected.ToString() : "N/A")
                + "\nApplication response: " + app
                + "\nLast successful response (UTC): " + lastSuccessUtc
                + "\nCurrent RTT: " + (lastRtt.HasValue ? Number(lastRtt.Value) + " ms" : "N/A")
                + "\nHeartbeats sent: " + heartbeatsSent + "    Responses received: " + responsesReceived
                + "\nConsecutive failures: " + consecutiveFailures
                + "\nFirst confirmed loss: " + first
                + "\nSend stage: " + diagnostic
                + "\nLast error: " + (logFault ? Short(logErrorMessage, 160) : string.IsNullOrEmpty(lastError) ? "None" : Short(lastError, 160));
            view.warningText.text = !AndroidDevice ? "Bluetooth RFCOMM testing requires an Android device."
                : (firstLoss.HasValue ? "FIRST LOSS: " + first + ". " : "")
                + (invalidated ? "INVALID RUN: unexpected connection event. " : "")
                + (interrupted ? "INTERRUPTED: app paused/lost focus; background timing is not reliable." : "Keep this app foreground. No automatic reconnection.");
            view.outputText.text = string.IsNullOrEmpty(outputDirectory)
                ? "Connect near RPi > Verify > Start. Walk and mark measured positions, then Stop and Save."
                : (active ? "CSV recording to:\n" : logFault ? "CSV may be incomplete:\n" : "CSV saved in:\n") + outputDirectory;
        }

        private void OnApplicationPause(bool pause)
        {
            paused = pause;
            if (!active) return;
            if (pause) interrupted = true;
            Write(pause ? "APP_PAUSED" : "APP_RESUMED", "interruption", flush: true);
            FlushLog();
            RefreshView();
        }

        private void OnApplicationFocus(bool focus)
        {
            if (!active) return;
            if (!focus) interrupted = true;
            Write(focus ? "APP_FOCUS_GAINED" : "APP_FOCUS_LOST", "focus_change", flush: true);
            RefreshView();
        }

        private void RestoreSleep()
        {
            if (!sleepOverridden) return;
            Screen.sleepTimeout = previousSleepTimeout;
            sleepOverridden = false;
        }

        private void OnDestroy()
        {
            destroyed = true;
            if (active)
            {
                Write("SCENE_DESTROYED", "interrupted", flush: true);
                StopAndSave();
            }
            RestoreSleep();
            CloseLog();
            if (!initialized || !client) return;
            client.OnConnected -= HandleConnected;
            client.OnDisconnected -= HandleDisconnected;
            client.OnError -= HandleError;
            client.OnStatus -= HandleStatus;
            client.OnFrameSent -= HandleFrameSent;
            client.OnFrameSendError -= HandleFrameSendError;
            // The existing client's OnDestroy owns native disconnection.
        }

        private static string UtcNow() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        private static string Short(string value, int limit) => value.Length <= limit ? value : value.Substring(0, limit) + "...";
    }
}
