"""Compile the production RFCOMM Java source against hardware-boundary stubs.

No device, network, Unity, or third-party Python package is required. Only the
sanitized test-name summary is printed; sources/classes live in a temporary dir.
"""
import argparse
from pathlib import Path
import subprocess
import tempfile


STUBS = {
    "android/Manifest.java": """
package android;
public class Manifest { public static class permission {
 public static final String BLUETOOTH_CONNECT="connect", BLUETOOTH_SCAN="scan";
}}
""",
    "android/app/Activity.java": """
package android.app;
public class Activity {
 public int checkSelfPermission(String permission) { return 0; }
 public void runOnUiThread(Runnable runnable) { runnable.run(); }
 public void requestPermissions(String[] permissions, int request) {}
}
""",
    "android/content/pm/PackageManager.java": """
package android.content.pm;
public class PackageManager { public static final int PERMISSION_GRANTED=0; }
""",
    "android/os/Build.java": """
package android.os;
public class Build {
 public static class VERSION { public static final int SDK_INT=32; }
 public static class VERSION_CODES { public static final int S=31; }
}
""",
    "android/util/Base64.java": """
package android.util;
public class Base64 {
 public static final int DEFAULT=0;
 public static byte[] decode(String value,int flags) { return java.util.Base64.getDecoder().decode(value); }
}
""",
    "android/util/Log.java": """
package android.util;
import java.util.*;
public class Log {
 public static final List<String> lines=Collections.synchronizedList(new ArrayList<String>());
 public static int i(String tag,String message) { lines.add(message); return 0; }
 public static int e(String tag,String message) { lines.add(message); return 0; }
 public static int e(String tag,String message,Throwable error) {
  lines.add(message + " " + error); if(error.getCause()!=null) lines.add(error.getCause().toString()); return 0;
 }
}
""",
    "com/unity3d/player/UnityPlayer.java": """
package com.unity3d.player;
import java.util.*;
public class UnityPlayer {
 public static android.app.Activity currentActivity=new android.app.Activity();
 public static final List<String> diagnostics=Collections.synchronizedList(new ArrayList<String>());
 public static String response;
 public static void UnitySendMessage(String target,String method,String value) {
  if(method.equals("OnBtMessage")) response=value; else diagnostics.add(value);
 }
}
""",
    "android/bluetooth/BluetoothAdapter.java": """
package android.bluetooth;
import java.util.*;
public class BluetoothAdapter {
 public static final BluetoothAdapter instance=new BluetoothAdapter();
 public static final List<String> addresses=new ArrayList<String>();
 public static BluetoothAdapter getDefaultAdapter() { return instance; }
 public BluetoothDevice getRemoteDevice(String address) { addresses.add(address); return new BluetoothDevice(); }
 public boolean isDiscovering() { return false; }
 public void cancelDiscovery() {}
}
""",
    "android/bluetooth/BluetoothDevice.java": """
package android.bluetooth;
import java.util.UUID;
public class BluetoothDevice {
 public static final int BOND_NONE=10,BOND_BONDING=11,BOND_BONDED=12;
 public static UUID lastUuid;
 public int getBondState() { return BOND_BONDED; }
 public BluetoothSocket createRfcommSocketToServiceRecord(UUID uuid) {
  lastUuid=uuid; return new BluetoothSocket();
 }
}
""",
    "android/bluetooth/BluetoothSocket.java": """
package android.bluetooth;
import java.io.*;
import java.util.concurrent.CountDownLatch;
public class BluetoothSocket {
 public static String failure;
 public static String diagnosticFailure;
 private final CountDownLatch closed=new CountDownLatch(1);
 public void connect() throws IOException { if(failure!=null) throw new IOException(failure); }
 public boolean isConnected() {
  if(diagnosticFailure!=null) throw new IllegalStateException(diagnosticFailure); return true;
 }
 public InputStream getInputStream() { return new InputStream() {
  public int read() { try { closed.await(); } catch(InterruptedException e) { Thread.currentThread().interrupt(); } return -1; }
 }; }
 public OutputStream getOutputStream() { return new ByteArrayOutputStream(); }
 public void close() { closed.countDown(); }
}
""",
    "RfcommPrivacyHarness.java": r'''
import android.bluetooth.*;
import android.util.Log;
import com.unity3d.player.UnityPlayer;
import com.wispr.camdetect.bluetooth.CamDetectRfcommClient;
import java.io.*;
import java.lang.reflect.*;
import java.nio.charset.StandardCharsets;
import java.util.*;

public class RfcommPrivacyHarness {
 private static final String MAC="AA:BB:CC:DD:EE:FF";
 private static final String PATH="/org/bluez/hci0/dev_AA_BB_CC_DD_EE_FF";
 private static final String UUID_TEXT="8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21";
 private static Object call(String name,Class<?>[] types,Object... args) throws Exception {
  Method m=CamDetectRfcommClient.class.getDeclaredMethod(name,types); m.setAccessible(true); return m.invoke(null,args);
 }
 private static void field(String name,Object value) throws Exception {
  Field f=CamDetectRfcommClient.class.getDeclaredField(name); f.setAccessible(true); f.set(null,value);
 }
 private static void require(boolean condition,String diagnostic) {
  if(!condition) throw new AssertionError(diagnostic);
 }
 private static void privateLogs() {
  List<String> all=new ArrayList<String>(Log.lines); all.addAll(UnityPlayer.diagnostics);
  for(String line:all) {
   require(!line.toUpperCase(Locale.ROOT).contains(MAC),"Full colon address reached diagnostic sink");
   require(!line.toUpperCase(Locale.ROOT).contains("AA_BB_CC_DD_EE_FF"),"Full device path reached diagnostic sink");
  }
 }
 private static void pass(String name) { privateLogs(); System.out.println("PASS "+name); }
 private static void waitReaderClosed() throws Exception {
  for(Thread thread:Thread.getAllStackTraces().keySet())
   if(thread.getName().equals("CamDetectRfcommRead")) { thread.join(2000); require(!thread.isAlive(),"Reader failed to stop"); }
 }
 public static void main(String[] args) throws Exception {
  CamDetectRfcommClient.initialize("Receiver");
  for(int i=0;i<2;i++) {
   call("connectBlocking",new Class<?>[]{String.class,String.class},MAC,UUID_TEXT);
   require(CamDetectRfcommClient.isConnected(),"Connected state changed");
   CamDetectRfcommClient.disconnect(); waitReaderClosed();
  }
  require(BluetoothAdapter.addresses.equals(Arrays.asList(MAC,MAC)),"Bluetooth API address was masked");
  require(BluetoothDevice.lastUuid.toString().equals(UUID_TEXT),"Service UUID changed");
  require(UnityPlayer.diagnostics.stream().anyMatch(x->x.contains("**:**:**:**:EE:FF")),"Masked suffix missing");
  pass("ConnectAndReconnectMaskLogsPreserveApiAddress");

  BluetoothSocket.failure="connect failed "+MAC+" "+PATH;
  call("connectBlocking",new Class<?>[]{String.class,String.class},MAC,UUID_TEXT);
  BluetoothSocket.failure=null;
  pass("ConnectionFailureMasksDevicePathAndAddress");

  IOException nested=new IOException("outer "+MAC,new IOException("cause "+PATH));
  call("logError",new Class<?>[]{String.class,Throwable.class},"failed "+PATH,nested);
  pass("ThrowableAndManagedErrorAreSanitized");

  field("socket",new BluetoothSocket()); BluetoothSocket.diagnosticFailure=MAC+" "+PATH;
  CamDetectRfcommClient.getDebugState(); BluetoothSocket.diagnosticFailure=null;
  call("closeQuietly",new Class<?>[]{Object.class},new OutputStream() {
   public void write(int b) {}
   public void close() throws IOException { throw new IOException(MAC+" "+PATH); }
  });
  pass("DirectDiagnosticExceptionPathsAreSanitized");

  String token="sensitive\\\"token-value";
  String uid="04112233445566";
  String json="{\"id\":\"request-1\",\"op\":\"server_info\",\"token\":\""+token+"\",\"body\":{\"uid\":\""+uid+"\",\"mac\":\""+MAC+"\"}}";
  byte[] bytes=json.getBytes(StandardCharsets.UTF_8), binary=new byte[]{1,2,3};
  ByteArrayOutputStream wire=new ByteArrayOutputStream();
  field("outputStream",wire); field("running",true);
  boolean sent=(Boolean)call("sendFrameBlocking",new Class<?>[]{String.class,String.class,String.class,byte[].class},"request-1","server_info",json,binary);
  require(sent,"Frame did not send");
  byte[] frame=wire.toByteArray();
  require(frame.length==8+bytes.length+binary.length,"Framing size changed");
  require(Arrays.equals(bytes,Arrays.copyOfRange(frame,8,8+bytes.length)),"Wire JSON changed");
  require(Arrays.equals(binary,Arrays.copyOfRange(frame,8+bytes.length,frame.length)),"Wire binary changed");
  call("sendUnity",new Class<?>[]{String.class,String.class},"OnBtMessage",json);
  require(json.equals(UnityPlayer.response),"Protocol callback changed");
  field("unityGameObjectName",null);
  call("sendUnity",new Class<?>[]{String.class,String.class},"OnBtMessage",json);
  for(String line:Log.lines) require(!line.contains("token-value")&&!line.contains(uid),"Payload secret reached ordinary log");
  pass("PayloadLogsOmittedWireAndCorrelationUnchanged");

  String masked=(String)call("sanitizeDiagnostic",new Class<?>[]{String.class},"aa:bb:cc:dd:ee:ff dev_aa_bb_cc_dd_ee_ff");
  require(masked.equals("**:**:**:**:ee:ff dev_**_**_**_**_ee_ff"),"Lowercase masking failed");
  pass("ColonAndBluezMaskingAreCaseInsensitive");
  field("running",false); field("socket",null); field("outputStream",null);
  System.out.println("TOTAL 6 passed, 0 failed");
 }
}
''',
}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--jdk", type=Path, default=Path(
        "E:/UnityVersions/2022.3.37f1/Editor/Data/PlaybackEngines/AndroidPlayer/OpenJDK"))
    args = parser.parse_args()
    repository = Path(__file__).resolve().parent.parent
    source = repository / "Assets/Plugins/Android/CamDetectRfcommClient.java"
    with tempfile.TemporaryDirectory(prefix="camdetect-native-privacy-") as scratch:
        root = Path(scratch)
        sources = []
        for name, text in STUBS.items():
            target = root / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_text(text, encoding="utf-8")
            sources.append(str(target))
        classes = root / "classes"
        classes.mkdir()
        subprocess.run([str(args.jdk / "bin/javac.exe"), "-encoding", "UTF-8", "-d", str(classes),
                        *sources, str(source)], check=True)
        subprocess.run([str(args.jdk / "bin/java.exe"), "-cp", str(classes),
                        "RfcommPrivacyHarness"], check=True)


if __name__ == "__main__":
    main()
