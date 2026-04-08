using System;
using UnityEngine;

namespace RF.Indoor.WisprBridge
{
#if UNITY_ANDROID && !UNITY_EDITOR
    // Implements only onLineReceived(String). onStatus/onError are default in Java, so we omit them.
    public sealed class RFUsbLineOnlyProxy : AndroidJavaProxy
    {
        private readonly Action<string> onLine;

        public RFUsbLineOnlyProxy(Action<string> onLine)
            : base("com.wispr.wisprlab_usb_bridge.UsbLineCallback")
        {
            this.onLine = onLine;
        }

        // Must match Java method name exactly:
        void onLineReceived(string line) { onLine?.Invoke(line); }
    }
#endif
}
