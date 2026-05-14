using UnityEngine;

namespace CamDetect.BluetoothDebug
{
    [CreateAssetMenu(menuName = "CamDetect/Bluetooth Config", fileName = "CamDetectBluetoothConfig")]
    public class CamDetectBluetoothConfig : ScriptableObject
    {
        public string DefaultRpiBluetoothMac = "";
        public string DefaultServiceUuid = RfcommDebugProtocol.DefaultServiceUuid;
        public string DefaultToken = "dev123";
        public bool AutoConnectOnStart = false;
        public bool HideAdvancedConnectionFields = false;
    }
}
