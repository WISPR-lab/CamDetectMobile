using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;

namespace CamDetect.MultiRoomPrototype
{
    public enum MultiRoomProductionStage { ConnectionPreflightOnly, NfcDeviceValidation, NfcSessionCaptureValidation, NfcAnalyzedStudy }
    public enum MultiRoomNfcState
    {
        Unavailable, Disabled, Idle, RegistrationArmed, Registered, WaitingForEntryTag,
        ActionActive, WaitingForExitTag, Completed, WrongRegisteredTag, UnknownTag,
        MistakeRecovery, ConnectionLost, Cancelled, Failed, ReaderStarting
    }

    // Generation identifies the armed operation, not the currently displayed row.
    public sealed class NfcTagScan
    {
        public string Uid { get; }
        public long Generation { get; }
        public long DeliveryId { get; }
        public long ObservedUnixMs { get; }
        public NfcTagScan(string uid, long generation, long deliveryId = 0, long observedUnixMs = 0)
        { Uid = MultiRoomNfcUidNormalizer.Normalize(uid); Generation = generation; DeliveryId = deliveryId; ObservedUnixMs = observedUnixMs; }
    }

    public interface INfcTagInput : IDisposable
    {
        bool Available { get; }
        bool Enabled { get; }
        event Action<NfcTagScan> Scanned;
        event Action<long> ReaderEnabled;
        event Action Failed;
        void Begin(long generation);
        void End();
    }

    public interface INfcForegroundInterception
    {
        void SetForegroundInterception(bool enabled);
    }

    // The Editor test seam replaces only Android calls. Production still uses the
    // real provider, input, bridge and operation-correlated native callbacks.
    public interface INfcUidReaderPlatform
    {
        bool Available { get; }
        bool Enabled { get; }
        bool StartUidReader(string operation);
        void StopUidReader();
    }

    public interface IMultiRoomProductionConnectionService : IMultiRoomConnectionService { }

    public interface INfcReaderFailureDetails
    {
        string LastReaderErrorCode { get; }
    }

    public interface IMultiRoomProductionNfcProvider : IMultiRoomNfcProvider
    {
        string ConfigurationError { get; }
        int BridgeCount { get; }
        int InputCount { get; }
        string InputTypeName { get; }
        bool InputIsProduction { get; }
        bool ReaderActive { get; }
        int SubscriptionCount { get; }
        string LastCallbackSource { get; }
    }

    public interface IMultiRoomNfcProvider
    {
        INfcTagInput CreateInput();
    }

    public static class MultiRoomNfcUidNormalizer
    {
        // Same separators, hex validation and canonical case as one-room TryNormalizeUid.
        public static string Normalize(string uid)
        {
            if (string.IsNullOrWhiteSpace(uid)) return string.Empty;
            var value = new StringBuilder();
            foreach (char c in uid)
            {
                if (c == ':' || c == '-' || char.IsWhiteSpace(c)) continue;
                if (!Uri.IsHexDigit(c)) return string.Empty;
                value.Append(char.ToUpperInvariant(c));
            }
            return value.Length >= 2 && value.Length % 2 == 0 ? value.ToString() : string.Empty;
        }
        public static string Fingerprint(string uid)
        {
            string value = Normalize(uid);
            // Never expose a whole short UID, even in diagnostics.
            return value.Length > 4 ? "Tag •••• " + value.Substring(value.Length - 4) : "Tag ••••";
        }
    }

    public sealed class MultiRoomNfcTagRegistry
    {
        private readonly Dictionary<string, string> bySpace = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> byUid = new(StringComparer.Ordinal);
        private HashSet<string> configured = new(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, string> Snapshot =>
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(bySpace));
        public int Count => bySpace.Count;
        public string FingerprintFor(string id) => id != null && bySpace.TryGetValue(id, out var uid) ? MultiRoomNfcUidNormalizer.Fingerprint(uid) : "No tag assigned";
        public bool Has(string id) => id != null && bySpace.ContainsKey(id);
        public string FindSpace(string uid) => byUid.TryGetValue(MultiRoomNfcUidNormalizer.Normalize(uid), out var id) ? id : null;
        public void Synchronize(IEnumerable<string> ids, bool destructive = false)
        {
            configured = new HashSet<string>(ids, StringComparer.Ordinal);
            foreach (string id in bySpace.Keys.ToArray())
                if (destructive || !configured.Contains(id)) { byUid.Remove(bySpace[id]); bySpace.Remove(id); }
        }
        public string Assign(string id, string uid)
        {
            string normalized = MultiRoomNfcUidNormalizer.Normalize(uid);
            if (id == null || !configured.Contains(id) || normalized.Length == 0) return "invalid_tag_rejected";
            if (byUid.TryGetValue(normalized, out var owner) && owner != id) return "duplicate_tag_rejected";
            bool replacing = bySpace.TryGetValue(id, out var old);
            if (replacing) byUid.Remove(old);
            bySpace[id] = normalized;
            byUid[normalized] = id;
            return replacing ? "tag_replaced" : "tag_registered";
        }
    }

    public sealed class MultiRoomNfcActionStateMachine
    {
        private readonly MultiRoomNfcTagRegistry registry;
        private string lastUid;
        private double lastTime = double.NegativeInfinity;
        private readonly HashSet<long> deliveries = new();
        public string ExpectedId { get; private set; }
        public string DetectedId { get; private set; }
        public bool WindowOpen { get; private set; }
        public bool Active { get; private set; }
        public double DebounceSeconds { get; set; } = 0.75;
        public MultiRoomNfcActionStateMachine(MultiRoomNfcTagRegistry registry) { this.registry = registry; }
        public bool Open(string expected)
        {
            if (WindowOpen || !registry.Has(expected)) return false;
            ExpectedId = expected; DetectedId = null; WindowOpen = true; Active = false;
            return true;
        }
        public void Reset() { WindowOpen = false; Active = false; DetectedId = null; }
        // Debounce history deliberately survives reset/open so stale entry delivery cannot start a retry.
        public string Scan(NfcTagScan scan, double now)
        {
            if (scan.Uid.Length == 0) return "invalid_tag_rejected";
            if ((scan.DeliveryId != 0 && !deliveries.Add(scan.DeliveryId)) ||
                (scan.Uid == lastUid && now - lastTime < Math.Max(0, DebounceSeconds)))
                return "duplicate_scan_ignored";
            lastUid = scan.Uid; lastTime = now;
            if (!WindowOpen) return "scan_outside_window";
            DetectedId = registry.FindSpace(scan.Uid);
            if (DetectedId == null) return "unknown_tag";
            if (DetectedId != ExpectedId) return "wrong_registered_tag";
            if (!Active) { Active = true; return "action_started"; }
            Active = false; WindowOpen = false; return "action_finished";
        }
    }

    public sealed class MultiRoomVectorSample
    {
        public int Index { get; }
        public double Timestamp { get; }
        public IReadOnlyList<int> Vector { get; }
        public MultiRoomVectorSample(int index, double timestamp, int[] vector)
        { Index = index; Timestamp = timestamp; Vector = Array.AsReadOnly((int[])vector.Clone()); }
    }

    public sealed class MultiRoomActionVectorRecorder
    {
        private string[] channels = Array.Empty<string>();
        private int[] vector = Array.Empty<int>();
        private readonly List<MultiRoomVectorSample> samples = new();
        private double nextSample;
        private double sampleZero, lastObservedEdge = double.NegativeInfinity;
        private int sealedSampleCount;
        private bool recording;
        public int SealedSampleCount => sealedSampleCount;
        public IReadOnlyList<string> Channels => Array.AsReadOnly((string[])channels.Clone());
        public IReadOnlyList<int> Vector => Array.AsReadOnly((int[])vector.Clone());
        public IReadOnlyList<MultiRoomVectorSample> Samples => samples.AsReadOnly();
        public void Freeze(IEnumerable<PrototypeArea> targets, double now)
        {
            channels = targets.Where(a => !a.IsTransit).Select(a => a.Id).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToArray();
            vector = new int[channels.Length]; samples.Clear(); nextSample = sampleZero = now; recording = true;
            sealedSampleCount = 0; lastObservedEdge = double.NegativeInfinity;
            Tick(now);
        }
        // Only the analyzed profile opts into observed-edge correction. A grid
        // sample at an exact edge retains the preceding state, as SetActive does.
        // Queued samples are sealed; delayed doorway delivery may change only
        // the bounded, locally stored but unpublished tail.
        public bool TrySetActiveObserved(string id, double observedAt, double deliveredAt, out int firstSampleIndex, out string reason)
        {
            firstSampleIndex = -1; reason = null;
            if (!recording || double.IsNaN(observedAt) || double.IsInfinity(observedAt) ||
                observedAt < sampleZero || observedAt > deliveredAt || deliveredAt - observedAt > 1.0000001)
            { reason = "stale_doorway_scan"; return false; }
            if (observedAt <= lastObservedEdge)
            { reason = "out_of_order_doorway_scan"; return false; }
            firstSampleIndex = (int)Math.Floor(observedAt - sampleZero + 1e-9) + 1;
            if (firstSampleIndex < sealedSampleCount)
            { reason = "doorway_scan_crosses_sealed_samples"; return false; }
            if ((id != null && (Array.IndexOf(channels, id) < 0 || vector.Any(v => v != 0))) ||
                (id == null && vector.All(v => v == 0)))
            { reason = "doorway_edge_state_invalid"; return false; }
            Tick(deliveredAt);
            Array.Clear(vector, 0, vector.Length);
            int channel = Array.IndexOf(channels, id);
            if (channel >= 0) vector[channel] = 1;
            for (int index = firstSampleIndex; index < samples.Count; index++)
                samples[index] = new MultiRoomVectorSample(index, samples[index].Timestamp, vector);
            lastObservedEdge = observedAt;
            return true;
        }
        public int PublishableSampleCount(double now) => Math.Min(samples.Count, Math.Max(0, (int)Math.Floor(now - sampleZero)));
        public void SealSamples(int exclusiveEnd)
        {
            if (exclusiveEnd < sealedSampleCount || exclusiveEnd > samples.Count) throw new ArgumentOutOfRangeException(nameof(exclusiveEnd));
            sealedSampleCount = exclusiveEnd;
        }
        public void SetActive(string id, double now)
        {
            Tick(now); // Sample the preceding interval before applying this exact edge.
            Array.Clear(vector, 0, vector.Length);
            int channel = Array.IndexOf(channels, id);
            if (channel >= 0) vector[channel] = 1;
        }
        public void Tick(double now)
        {
            if (!recording || now < nextSample) return;
            // A long frame records the actual observation time; never fabricate historical samples.
            samples.Add(new MultiRoomVectorSample(samples.Count, now, vector));
            nextSample += Math.Floor(now - nextSample) + 1;
        }
        public void StopWithoutSampling() { Array.Clear(vector, 0, vector.Length); recording = false; }
        public void Stop(double now) { SetActive(null, now); recording = false; }
        public void RecordFinalZero(double now)
        {
            if (!recording) return;
            SetActive(null, now);
            samples.Add(new MultiRoomVectorSample(samples.Count, now, vector));
            recording = false;
        }
    }

    /// <summary>Fail-closed presenter contract before the real NFC service is bound.</summary>
    public sealed class MultiRoomUnavailableActionMethodService : IMultiRoomActionMethodService
    {
        public PrototypeActionMethod Method => PrototypeActionMethod.NfcTag;
        public string MethodId => "nfc_tag";
        public string MethodLabel => "NFC Tag";
        public string RegistrationTitle => "NFC setup unavailable";
        public string RegistrationVerb => "Register NFC tag";
        public bool SupportsSetupRegistration => false;
        public string StartActionInstruction(string name) => "NFC setup is unavailable. Check the device configuration.";
        public string FinishActionInstruction(string name) => StartActionInstruction(name);
        public string RegisterArea(PrototypeArea area, int index) => "";
        public bool ValidateStartAction(PrototypeArea area, string observed, out string error)
        { error = "NFC setup is unavailable."; return false; }
        public bool ValidateFinishAction(PrototypeArea area, string observed, out string error)
        { error = "NFC setup is unavailable."; return false; }
        public void ResetAfterMistake(PrototypeArea area) { }
    }

    /// <summary>Pure local service. No session, transport, persistence or view dependency.</summary>
    public sealed class MultiRoomNfcActionMethodService : IMultiRoomActionMethodService, IDisposable
    {
        private readonly INfcTagInput input;
        private readonly Func<double> clock;
        private readonly Func<bool> acceptsScan;
        private long generation;
        private string registrationId;
        private bool subscribed;
        private bool foregroundInterception;
        private double readerAcknowledgementDeadline;
        public const double ReaderAcknowledgementTimeoutSeconds = 3;
        public bool ReaderEnabled { get; private set; }
        public bool ReaderStarting => State == MultiRoomNfcState.ReaderStarting;
        public MultiRoomNfcTagRegistry Registry { get; } = new();
        public MultiRoomNfcActionStateMachine Machine { get; }
        public MultiRoomNfcState State { get; private set; } = MultiRoomNfcState.Idle;
        public string LastResult { get; private set; } = "";
        public string LastReaderErrorCode { get; private set; } = "";
        public string LastFingerprint { get; private set; } = "";
        public long LastScanUnixMs { get; private set; }
        public bool Available => input.Available;
        public bool Enabled => input.Enabled;
        public long Generation => generation;
        public bool RegistrationArmed => registrationId != null;
        public string ArmedSpaceId => registrationId;
        public event Action<string> Changed;
        public MultiRoomNfcActionMethodService(INfcTagInput input, Func<double> clock, Func<bool> acceptsScan = null)
        { this.input = input; this.clock = clock; this.acceptsScan = acceptsScan ?? (() => true); Machine = new MultiRoomNfcActionStateMachine(Registry); }
        public void Activate()
        {
            if (!subscribed) { input.Scanned += OnScan; input.ReaderEnabled += OnReaderEnabled; input.Failed += OnFailure; subscribed = true; }
            State = !Available ? MultiRoomNfcState.Unavailable : !Enabled ? MultiRoomNfcState.Disabled : MultiRoomNfcState.Idle;
            Emit("nfc_availability_checked");
            if (!Available) Emit("nfc_unavailable"); else if (!Enabled) Emit("nfc_disabled");
        }
        public void SetForegroundInterception(bool enabled)
        {
            foregroundInterception = enabled;
            (input as INfcForegroundInterception)?.SetForegroundInterception(enabled);
        }
        public void CheckReaderHealth()
        {
            if (!Machine.WindowOpen && registrationId == null) return;
            if (ReaderStarting && clock() >= readerAcknowledgementDeadline) { ReaderStartTimedOut(); return; }
            bool available = Available;
            bool enabled = available && Enabled;
            if (available && enabled) return;
            Cancel(available ? MultiRoomNfcState.Disabled : MultiRoomNfcState.Unavailable);
            Emit(available ? "nfc_disabled" : "nfc_unavailable");
        }
        public bool ArmRegistration(string id)
        {
            Cancel(); Activate();
            if (!Available || !Enabled) return false;
            registrationId = id; State = MultiRoomNfcState.ReaderStarting;
            ReaderEnabled = false; readerAcknowledgementDeadline = clock() + ReaderAcknowledgementTimeoutSeconds;
            ++generation; Emit("registration_armed"); BeginInput();
            return registrationId != null && (ReaderStarting || State == MultiRoomNfcState.RegistrationArmed);
        }
        public bool OpenAction(string id)
        {
            if (Machine.WindowOpen || registrationId != null) return false;
            Activate();
            if (!Available || !Enabled || !Machine.Open(id)) return false;
            State = MultiRoomNfcState.ReaderStarting;
            ReaderEnabled = false; readerAcknowledgementDeadline = clock() + ReaderAcknowledgementTimeoutSeconds;
            ++generation; Emit("action_window_opened"); BeginInput();
            return Machine.WindowOpen;
        }
        private void BeginInput()
        {
            LastReaderErrorCode = "";
            try { input.Begin(generation); } catch (Exception) { OnFailure(); }
        }
        private void OnReaderEnabled(long acknowledgedGeneration)
        {
            if (!subscribed || acknowledgedGeneration != generation || !ReaderStarting || !acceptsScan()) return;
            if (clock() >= readerAcknowledgementDeadline) { ReaderStartTimedOut(); return; }
            ReaderEnabled = true;
            State = registrationId != null ? MultiRoomNfcState.RegistrationArmed : MultiRoomNfcState.WaitingForEntryTag;
            Emit("reader_enabled");
        }
        private void ReaderStartTimedOut()
        { Cancel(MultiRoomNfcState.Failed); Emit("reader_start_timeout"); }
        private void OnScan(NfcTagScan scan)
        {
            if (!subscribed || scan == null || scan.Generation != generation || !ReaderEnabled || !acceptsScan() ||
                registrationId == null && !Machine.WindowOpen)
            {
                if (!foregroundInterception) Emit("scan_outside_window");
                return;
            }
            LastScanUnixMs = scan.ObservedUnixMs;
            LastFingerprint = MultiRoomNfcUidNormalizer.Fingerprint(scan.Uid);
            if (State == MultiRoomNfcState.RegistrationArmed && registrationId != null)
            {
                string result = Registry.Assign(registrationId, scan.Uid);
                if (result == "tag_registered" || result == "tag_replaced")
                { registrationId = null; State = MultiRoomNfcState.Registered; ReaderEnabled = false; generation++; input.End(); }
                Emit(result); return;
            }
            string outcome = Machine.Scan(scan, clock());
            if (outcome == "action_started") State = MultiRoomNfcState.ActionActive;
            if (outcome == "action_finished") { State = MultiRoomNfcState.Completed; ReaderEnabled = false; generation++; input.End(); }
            if (outcome == "wrong_registered_tag") State = MultiRoomNfcState.WrongRegisteredTag;
            if (outcome == "unknown_tag") State = MultiRoomNfcState.UnknownTag;
            Emit(outcome);
        }
        public void Cancel(MultiRoomNfcState state = MultiRoomNfcState.Cancelled)
        {
            bool armed = registrationId != null;
            registrationId = null; ReaderEnabled = false; generation++; input.End(); Machine.Reset(); State = state;
            if (armed) Emit("registration_cancelled");
        }
        public void Dispose()
        { Cancel(); if (subscribed) { input.Scanned -= OnScan; input.ReaderEnabled -= OnReaderEnabled; input.Failed -= OnFailure; } subscribed = false; input.Dispose(); }
        private void OnFailure()
        {
            LastReaderErrorCode = (input as INfcReaderFailureDetails)?.LastReaderErrorCode == "device_locked" ? "device_locked" : "reader_failed";
            Cancel(MultiRoomNfcState.Failed); Emit("nfc_failed");
        }
        private void Emit(string result) { LastResult = result; Changed?.Invoke(result); }
        public PrototypeActionMethod Method => PrototypeActionMethod.NfcTag;
        public string MethodId => "nfc_tag";
        public string MethodLabel => "NFC Tag";
        public string RegistrationTitle => "Register the physical NFC tag";
        public string RegistrationVerb => "Register NFC tag";
        public bool SupportsSetupRegistration => Available && Enabled;
        public string StartActionInstruction(string name) => "Tap the tag for " + name + " before entering.";
        public string FinishActionInstruction(string name) => "After leaving, tap the same tag again.";
        public string RegisterArea(PrototypeArea area, int index) { ArmRegistration(area.Id); return ""; }
        public bool ValidateStartAction(PrototypeArea area, string observed, out string error)
        { error = "Waiting for the physical NFC tag."; return false; }
        public bool ValidateFinishAction(PrototypeArea area, string observed, out string error)
        { error = "Waiting for the same physical NFC tag."; return false; }
        public void ResetAfterMistake(PrototypeArea area) { Cancel(MultiRoomNfcState.MistakeRecovery); }
    }
}
