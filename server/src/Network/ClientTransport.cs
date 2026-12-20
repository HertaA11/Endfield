using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Campofinale.Crypto;

namespace Campofinale.Network;

public sealed class ClientTransport : IDisposable
{
    private ChaChaStream? send;
    private ChaChaStream? receive;
    public bool EncryptionEnabled => send != null;

    public void Enable(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce)
    {
        if (send != null) throw new InvalidOperationException("Encryption is already enabled for this connection.");
        send = new ChaChaStream(key, nonce);
        receive = new ChaChaStream(key, nonce);
    }

    public void DecryptPayload(Span<byte> payload) => receive?.Transform(payload);

    /// <summary>Each frame retains its three cleartext length bytes, even in a batch.</summary>
    public void EncryptFrames(Span<byte> frames)
    {
        int cursor = 0;
        // Validate the entire batch before advancing the stream state.
        while (cursor < frames.Length)
        {
            if (frames.Length - cursor < 3) throw new InvalidDataException("Truncated frame prefix.");
            int payload = frames[cursor] + BinaryPrimitives.ReadUInt16LittleEndian(frames[(cursor + 1)..]);
            if (frames[cursor] == 0 || frames.Length - cursor - 3 < payload)
                throw new InvalidDataException("Invalid or truncated frame payload.");
            cursor += 3 + payload;
        }
        if (send == null) return;
        cursor = 0;
        while (cursor < frames.Length)
        {
            int payload = frames[cursor] + BinaryPrimitives.ReadUInt16LittleEndian(frames[(cursor + 1)..]);
            send.Transform(frames.Slice(cursor + 3, payload));
            cursor += 3 + payload;
        }
    }

    public static byte[] EncryptSessionKey(ReadOnlySpan<byte> clientPublicKey, byte[] sessionKey)
    {
        using RSA rsa = RSA.Create();
        string text = Encoding.UTF8.GetString(clientPublicKey).Trim();
        if (text.Contains("-----BEGIN")) rsa.ImportFromPem(text);
        else if (text.StartsWith("MI", StringComparison.Ordinal))
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(text), out _);
        else rsa.ImportSubjectPublicKeyInfo(clientPublicKey, out _);
        // HGNetSession._RSADecrypt uses RSAEncryptionPadding.Pkcs1 (not OAEP).
        return rsa.Encrypt(sessionKey, RSAEncryptionPadding.Pkcs1);
    }

    public static uint BodyChecksum(ReadOnlySpan<byte> body)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in body)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xEDB88320u);
        }
        return ~crc;
    }

    public void Dispose() { send?.Dispose(); receive?.Dispose(); }
}
