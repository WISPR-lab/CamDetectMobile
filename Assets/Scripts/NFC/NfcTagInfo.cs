using System;

[Serializable]
public class NfcTagInfo
{
    public string uidHex;
    public int rawUidLength;
    public string[] technologies = new string[0];
    public bool hasNdef;
    public bool isNdefFormatted;
    public bool isNdefFormatable;
    public bool isWritable;
    public int maxSize;
    public int cachedMessageSize;
    public NfcNdefRecordInfo[] records = new NfcNdefRecordInfo[0];
    public string[] textRecords = new string[0];
    public string[] uriRecords = new string[0];
    public string rawJson;
    public long scannedAtUnixMs;
    public string readerOperationId;
    public string callbackSource;
}

[Serializable]
public class NfcNdefRecordInfo
{
    public int tnf;
    public string type;
    public string typeHex;
    public string idHex;
    public string payloadHex;
    public string text;
    public string uri;
}
