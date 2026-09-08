using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace CamDetect.MultiRoom.ProtocolV2
{
    public static class MultiRoomActionMatrixCodec
    {
        public const int MaxBytes = 8 * 1024 * 1024;
        public static byte[] EncodeFloat32LittleEndian(IReadOnlyList<float[]> samples, int channelCount)
        {
            if (samples == null || samples.Count == 0 || channelCount < 1 || channelCount > 20 ||
                (long)samples.Count * channelCount * 4 > MaxBytes) throw new ArgumentException("Invalid matrix shape/size");
            var bytes = new byte[samples.Count * channelCount * 4];
            int offset = 0;
            foreach (var row in samples)
            {
                if (row == null || row.Length != channelCount) throw new ArgumentException("Inconsistent row length");
                int active = 0;
                foreach (float value in row)
                {
                    if (float.IsNaN(value) || float.IsInfinity(value) || (value != 0f && value != 1f) ||
                        (value == 1f && ++active > 1)) throw new ArgumentException("Matrix must be finite one-hot 0/1");
                    byte[] word = BitConverter.GetBytes(value);
                    if (!BitConverter.IsLittleEndian) Array.Reverse(word);
                    Buffer.BlockCopy(word, 0, bytes, offset, 4); offset += 4;
                }
            }
            return bytes;
        }
        public static float[][] DecodeFloat32LittleEndian(byte[] binary, int sampleCount, int channelCount)
        {
            if (binary == null || sampleCount < 1 || channelCount < 1 || channelCount > 20 ||
                binary.Length > MaxBytes || binary.LongLength != (long)sampleCount * channelCount * 4)
                throw new ArgumentException("Matrix length mismatch");
            var rows = new float[sampleCount][];
            for (int i = 0; i < sampleCount; i++)
            {
                rows[i] = new float[channelCount];
                for (int j = 0; j < channelCount; j++)
                {
                    var word = new byte[4]; Buffer.BlockCopy(binary, (i * channelCount + j) * 4, word, 0, 4);
                    if (!BitConverter.IsLittleEndian) Array.Reverse(word);
                    rows[i][j] = BitConverter.ToSingle(word, 0);
                }
            }
            EncodeFloat32LittleEndian(rows, channelCount);
            return rows;
        }
        public static string Sha256(byte[] bytes)
        {
            using var sha = SHA256.Create();
            var text = new StringBuilder(); foreach (byte b in sha.ComputeHash(bytes)) text.Append(b.ToString("x2"));
            return text.ToString();
        }
    }
}
