using System;
using System.Collections.Generic;
using System.IO;
using CamDetect.MultiRoomPrototype;
using UnityEngine;

/// <summary>Production-only binding to the existing RFCOMM client and private app storage.</summary>
public sealed class MultiRoomProductionSessionService : MonoBehaviour, IMultiRoomCaptureSessionService
{
    [SerializeField] private BluetoothMonitorServerClient serverClient;
    private MultiRoomCaptureSession session;
    public MultiRoomCaptureSession Session
    {
        get
        {
            if (session?.Phase == CapturePhase.Archived)
            {
                session = session.CreateFreshSession();
                session.Diagnostic += message => Debug.Log("[MultiRoomCapture] " + message);
            }
            if (session == null)
            {
                if (serverClient == null) serverClient = GetComponent<BluetoothMonitorServerClient>();
                if (serverClient == null) throw new InvalidOperationException("CAPTURE_TRANSPORT_MISSING");
                session = new MultiRoomCaptureSession(new Transport(this, serverClient),
                    new AtomicCaptureOutbox(Path.Combine(Application.persistentDataPath, "multiroom-capture-v2", "outbox.json")),
                    () => Time.realtimeSinceStartupAsDouble, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                session.Diagnostic += message => Debug.Log("[MultiRoomCapture] " + message);
            }
            return session;
        }
    }
#if UNITY_EDITOR
    public void ConfigureHardwareForTests(IMultiRoomCaptureTransport transport, ICaptureOutbox outbox, Func<double> clock, Func<long> utc)
    { session = new MultiRoomCaptureSession(transport, outbox, clock, utc); }
#endif
    // The authoritative coordinator supplies the frozen setup and the local schedule.
    // Legacy scalar methods are deliberately unavailable through this implementation.
    public void StartSession(MultiRoomPrototypeState state) => throw new InvalidOperationException("Use the capture stage startup transaction.");
    public void StartCapture(MultiRoomPrototypeState state) => throw new InvalidOperationException("Capture belongs to the startup transaction.");
    public void StopCapture(MultiRoomPrototypeState state) => Session.Finish(true);
    public void StopOrFinalizeSession(MultiRoomPrototypeState state) => Session.Finish(true);
    private sealed class Transport : IMultiRoomCaptureFailureTransport
    {
        private readonly MultiRoomProductionSessionService owner;
        private readonly BluetoothMonitorServerClient server;
        private sealed class PendingSend { public Coroutine coroutine; }
        private readonly List<PendingSend> current = new();
        public Transport(MultiRoomProductionSessionService owner, BluetoothMonitorServerClient server) { this.owner = owner; this.server = server; }
        public void Send(CaptureWireRequest request, Action<string> response)
            => SendObserved(request, response, null);
        public void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed)
            => SendObserved(request, response, observed, null);
        public void SendObserved(CaptureWireRequest request, Action<string> response, Action<string> observed, Action<CaptureTransportFailure> failed)
        {
            // One ordinary upload/health request and one checkpoint build may
            // coexist. Existing RFCOMM IDs correlate their out-of-order replies.
            if (current.Count >= 2) throw new InvalidOperationException("CAPTURE_TRANSPORT_REQUEST_BOUND");
            var pending = new PendingSend(); current.Add(pending);
            pending.coroutine = owner.StartCoroutine(server.SendCaptureValidationRequest(request, json =>
            { current.Remove(pending); response(json); }, observed, failure =>
            { current.Remove(pending); if (failed != null) failed(failure); else response(null); }));
        }
        public void SendCleanup(CaptureWireRequest request, Action<string> response) => server.SendCaptureCleanupRequest(request, response);
        public void Cancel()
        {
            foreach (var pending in current) if (pending.coroutine != null) owner.StopCoroutine(pending.coroutine);
            current.Clear();
        }
    }
}
