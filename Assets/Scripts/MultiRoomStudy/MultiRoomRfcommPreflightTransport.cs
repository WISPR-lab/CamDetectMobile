using System;
using System.Collections;
using CamDetect.BluetoothDebug;
using CamDetect.MultiRoomPrototype;

/// <summary>Uses the existing RFCOMM client, builders, callbacks, auth and framing.</summary>
internal sealed class MultiRoomRfcommPreflightTransport : IMultiRoomPreflightTransport
{
    private readonly BluetoothMonitorServerClient server;
    private readonly BluetoothRfcommClient rfcomm;
    private Action<string> disconnected;
    public MultiRoomRfcommPreflightTransport(BluetoothMonitorServerClient server, BluetoothRfcommClient rfcomm)
    { this.server = server; this.rfcomm = rfcomm; }
    public bool Configured => server != null && rfcomm != null && !string.IsNullOrWhiteSpace(server.RpiBluetoothMac);
    public bool HasBluetoothSupport => rfcomm != null && rfcomm.HasBluetoothSupport();
    public bool HasRequiredPermissions => rfcomm != null && rfcomm.HasRequiredPermissions();
    public string ServiceUuid => server != null ? server.ServiceUuid : "";
    public event Action<string> Disconnected
    {
        add { if (disconnected == null && server != null) server.OnDisconnected.AddListener(Relay); disconnected += value; }
        remove { disconnected -= value; if (disconnected == null && server != null) server.OnDisconnected.RemoveListener(Relay); }
    }
    private void Relay(string reason) => disconnected?.Invoke(reason);
    public IEnumerator EnsureConnected(Action<bool, string> completed) => server.EnsureConnected(completed);
    public IEnumerator ServerInfo(Action<string> requestCreated, Action<MultiRoomPreflightReply> completed)
    {
        string id = "", op = "";
        yield return server.ServerInfo((ok, body) => completed(new MultiRoomPreflightReply(ok, body, id, op)),
            requestCreated, (responseId, operation) => { id = responseId; op = operation; });
    }
    public IEnumerator SnifferStatus(Action<string> requestCreated, Action<MultiRoomPreflightReply> completed)
    {
        string id = "", op = "";
        yield return server.SnifferStatus((ok, body) => completed(new MultiRoomPreflightReply(ok, body, id, op)),
            requestCreated, (responseId, operation) => { id = responseId; op = operation; });
    }
}
