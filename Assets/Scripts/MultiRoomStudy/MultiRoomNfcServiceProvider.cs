using CamDetect.MultiRoomPrototype;
using UnityEngine;
using System.Linq;

[DisallowMultipleComponent]
public sealed class MultiRoomNfcServiceProvider : MonoBehaviour, IMultiRoomProductionNfcProvider
{
    [SerializeField] private NfcBridge bridge;
    private INfcTagInput input;
    public int InputCount => input == null ? 0 : 1;
    public string InputTypeName => input?.GetType().Name ?? "none";
    public bool InputIsProduction => input is AndroidNfcTagInput;
    public int BridgeCount => gameObject.scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<NfcBridge>(true).Length);
    public string ConfigurationError => !isActiveAndEnabled ? "Enable the production NFC service and its hierarchy." :
        gameObject.scene.GetRootGameObjects().Sum(r => r.GetComponentsInChildren<MultiRoomNfcServiceProvider>(true).Length) != 1 ? "Exactly one production NFC service is required." : BridgeCount != 1 ? "Exactly one NFC bridge is required." :
        bridge == null || bridge.gameObject.scene != gameObject.scene ? "Assign the study scene NFC bridge." :
        !bridge.isActiveAndEnabled ? "Enable the study NFC bridge and its hierarchy." : "";
    public bool ReaderActive => bridge != null && bridge.IsReaderActive;
    public int SubscriptionCount => (input as AndroidNfcTagInput)?.SubscriptionCount ?? 0;
    public string LastCallbackSource => (input as AndroidNfcTagInput)?.LastCallbackSource ?? "none";
    public INfcTagInput CreateInput()
    {
        if (!string.IsNullOrEmpty(ConfigurationError)) throw new System.InvalidOperationException(ConfigurationError);
        return input ??= new AndroidNfcTagInput(bridge);
    }
    private void OnDisable() { input?.End(); }
    private void OnDestroy() { input?.Dispose(); input = null; }
}
