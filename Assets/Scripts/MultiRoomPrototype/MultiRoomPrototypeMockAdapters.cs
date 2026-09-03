using System;

namespace CamDetect.MultiRoomPrototype
{
    public interface IMultiRoomPrototypeAdapter
    {
        string MethodLabel { get; }
        string RegistrationTitle { get; }
        string RegistrationVerb { get; }
        string StartActionInstruction(string areaName);
        string FinishActionInstruction(string areaName);
        string RegisterArea(PrototypeArea area, int areaIndex);
        MockConnectionStatus RunConnectionCheck();
        void StartSession();
        void StartAction(PrototypeArea area);
        void FinishAction(PrototypeArea area);
    }

    public readonly struct MockConnectionStatus
    {
        public readonly bool BluetoothConnected;
        public readonly bool DetectionServerReady;
        public readonly bool SnifferAttached;
        public readonly bool CaptureDeferred;

        public MockConnectionStatus(
            bool bluetoothConnected,
            bool detectionServerReady,
            bool snifferAttached,
            bool captureDeferred)
        {
            BluetoothConnected = bluetoothConnected;
            DetectionServerReady = detectionServerReady;
            SnifferAttached = snifferAttached;
            CaptureDeferred = captureDeferred;
        }
    }

    public static class MultiRoomPrototypeAdapterFactory
    {
        public static IMultiRoomPrototypeAdapter Create(PrototypeActionMethod method)
        {
            return method switch
            {
                PrototypeActionMethod.ArButton => new MockArButtonAdapter(),
                PrototypeActionMethod.QrCode => new MockQrCodeAdapter(),
                _ => new MockNfcTagAdapter()
            };
        }
    }

    internal abstract class MockAdapterBase : IMultiRoomPrototypeAdapter
    {
        public abstract string MethodLabel { get; }
        public abstract string RegistrationTitle { get; }
        public abstract string RegistrationVerb { get; }
        public abstract string StartActionInstruction(string areaName);
        public abstract string FinishActionInstruction(string areaName);
        public abstract string RegisterArea(PrototypeArea area, int areaIndex);

        public MockConnectionStatus RunConnectionCheck()
        {
            return new MockConnectionStatus(true, true, true, true);
        }

        public void StartSession()
        {
            // Deliberately inert: the prototype never opens a server or hardware connection.
        }

        public void StartAction(PrototypeArea area)
        {
            // Deliberately inert: UI state is the only state changed in this prototype.
        }

        public void FinishAction(PrototypeArea area)
        {
            // Deliberately inert: no action signal or participant data is recorded.
        }
    }

    internal sealed class MockArButtonAdapter : MockAdapterBase
    {
        public override string MethodLabel => "AR + Button";
        public override string RegistrationTitle => "Confirm spaces from the map";
        public override string RegistrationVerb => "Confirm mock map space";
        public override string StartActionInstruction(string areaName) => "Tap Start Action before entering.";
        public override string FinishActionInstruction(string areaName) => "Tap Action Finished after you exit.";

        public override string RegisterArea(PrototypeArea area, int areaIndex)
        {
            return $"MAP | {area.Id.ToUpperInvariant()}";
        }
    }

    internal sealed class MockQrCodeAdapter : MockAdapterBase
    {
        public override string MethodLabel => "QR Code";
        public override string RegistrationTitle => "Register space QR code";
        public override string RegistrationVerb => "Scan mock QR code";
        public override string StartActionInstruction(string areaName) => $"Scan the {areaName} code before entering.";
        public override string FinishActionInstruction(string areaName) => $"Scan the same {areaName} code after exiting.";

        public override string RegisterArea(PrototypeArea area, int areaIndex)
        {
            return $"QR | TAG_{areaIndex + 1:000}";
        }
    }

    internal sealed class MockNfcTagAdapter : MockAdapterBase
    {
        public override string MethodLabel => "NFC Tag";
        public override string RegistrationTitle => "Register space NFC tag";
        public override string RegistrationVerb => "Tap mock NFC tag";
        public override string StartActionInstruction(string areaName) => $"Tap the {areaName} tag before entering.";
        public override string FinishActionInstruction(string areaName) => $"Tap the same {areaName} tag after exiting.";

        public override string RegisterArea(PrototypeArea area, int areaIndex)
        {
            return $"NFC | 04:A{areaIndex + 1}:B2:C3";
        }
    }
}
