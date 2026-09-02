using System;
using UnityEngine;

public class NfcBridge : MonoBehaviour
{
    public const string ReceiverGameObjectName = "NfcBridgeReceiver";

    public event Action<NfcTagInfo> OnTagScanned;
    public event Action<string> OnError;

    public bool IsInitialized { get; private set; }
    public bool IsReaderActive { get; private set; }
    public string LastError { get; private set; }

#if UNITY_ANDROID && !UNITY_EDITOR
    private AndroidJavaObject nativeBridge;
    private AndroidJavaObject unityActivity;
#endif

    private void Awake()
    {
        if (gameObject.name != ReceiverGameObjectName)
        {
            gameObject.name = ReceiverGameObjectName;
        }
    }

    private void OnDisable()
    {
        StopReader();
    }

    public void Initialize()
    {
        if (IsInitialized)
        {
            return;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            {
                unityActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
            }

            nativeBridge = new AndroidJavaObject("com.wispr.nfc.NfcUnityBridge");
            nativeBridge.Call("init", unityActivity, ReceiverGameObjectName);
            IsInitialized = true;
            LastError = string.Empty;
        }
        catch (Exception ex)
        {
            ReportError("Failed to initialize Android NFC bridge: " + ex.Message);
        }
#else
        IsInitialized = true;
        IsReaderActive = false;
        ReportError("NFC is Android-only. Build and run this scene on an NFC-capable Android phone.");
#endif
    }

    public bool StartReader()
    {
        Initialize();

#if UNITY_ANDROID && !UNITY_EDITOR
        if (nativeBridge == null)
        {
            ReportError("Android NFC bridge is not initialized.");
            return false;
        }

        try
        {
            var started = nativeBridge.Call<bool>("startReader");
            IsReaderActive = started;
            if (!started)
            {
                ReportError("NFC reader mode did not start. Check NFC hardware and Android settings.");
            }
            return started;
        }
        catch (Exception ex)
        {
            ReportError("Failed to start NFC reader mode: " + ex.Message);
            return false;
        }
#else
        IsReaderActive = false;
        ReportError("NFC is Android-only. Build and run this scene on an NFC-capable Android phone.");
        return false;
#endif
    }

    public void StopReader()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (nativeBridge == null)
        {
            IsReaderActive = false;
            return;
        }

        try
        {
            nativeBridge.Call("stopReader");
        }
        catch (Exception ex)
        {
            ReportError("Failed to stop NFC reader mode: " + ex.Message);
        }
#endif
        IsReaderActive = false;
    }

    public bool IsAvailable()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!IsInitialized)
        {
            return false;
        }
        try
        {
            return nativeBridge != null && nativeBridge.Call<bool>("isNfcAvailable");
        }
        catch (Exception ex)
        {
            ReportError("Failed to query NFC hardware availability: " + ex.Message);
            return false;
        }
#else
        return false;
#endif
    }

    public bool IsEnabled()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!IsInitialized)
        {
            return false;
        }
        try
        {
            return nativeBridge != null && nativeBridge.Call<bool>("isNfcEnabled");
        }
        catch (Exception ex)
        {
            ReportError("Failed to query whether NFC is enabled: " + ex.Message);
            return false;
        }
#else
        return false;
#endif
    }

    public void SimulateTag()
    {
        var tag = new NfcTagInfo
        {
            uidHex = "04:A1:B2:C3:D4:E5:80",
            rawUidLength = 7,
            scannedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            technologies = new[]
            {
                "android.nfc.tech.NfcA",
                "android.nfc.tech.Ndef",
                "android.nfc.tech.MifareUltralight"
            },
            hasNdef = true,
            isNdefFormatted = true,
            isNdefFormatable = false,
            isWritable = true,
            maxSize = 492,
            cachedMessageSize = 32,
            textRecords = new[] { "NFC test tag" },
            uriRecords = new[] { "https://example.com/nfc-test" },
            records = new[]
            {
                new NfcNdefRecordInfo
                {
                    tnf = 1,
                    type = "T",
                    typeHex = "54",
                    idHex = string.Empty,
                    payloadHex = "02656E4E4643207465737420746167",
                    text = "NFC test tag",
                    uri = string.Empty
                }
            }
        };

        var json = JsonUtility.ToJson(tag, false);
        OnNativeTagScanned(json);
    }

    public void OnNativeTagScanned(string json)
    {
        try
        {
            var tag = JsonUtility.FromJson<NfcTagInfo>(json);
            if (tag == null)
            {
                ReportError("Received empty NFC tag payload.");
                return;
            }

            tag.rawJson = json;
            LastError = string.Empty;
            OnTagScanned?.Invoke(tag);
        }
        catch (Exception ex)
        {
            ReportError("Failed to parse NFC tag JSON: " + ex.Message);
        }
    }

    public void OnNativeNfcError(string message)
    {
        ReportError(message);
    }

    private void ReportError(string message)
    {
        LastError = string.IsNullOrEmpty(message) ? string.Empty : message;
        if (!string.IsNullOrEmpty(LastError))
        {
            Debug.LogWarning("[NfcBridge] " + LastError);
        }
        OnError?.Invoke(LastError);
    }
}
