using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Campofinale.Crypto;

/// <summary>
/// Stateful ChaCha20, matching Beyond.XXEnc.XXE1. The unused bytes of a
/// 64-byte keystream block must survive both packet and socket boundaries.
/// </summary>
public sealed class ChaChaStream : IDisposable
{
    private readonly uint[] state = new uint[16];
    private readonly byte[] block = new byte[64];
    private int position = 64;
    private bool disposed;

    public ChaChaStream(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, uint counter = 1)
    {
        if (key.Length != 32 || nonce.Length != 12)
            throw new ArgumentException("ChaCha20 requires a 32-byte key and 12-byte nonce.");
        ReadOnlySpan<byte> sigma = "expand 32-byte k"u8;
        for (int i = 0; i < 4; i++) state[i] = BinaryPrimitives.ReadUInt32LittleEndian(sigma[(i * 4)..]);
        for (int i = 0; i < 8; i++) state[i + 4] = BinaryPrimitives.ReadUInt32LittleEndian(key[(i * 4)..]);
        state[12] = counter;
        for (int i = 0; i < 3; i++) state[i + 13] = BinaryPrimitives.ReadUInt32LittleEndian(nonce[(i * 4)..]);
    }

    public void Transform(Span<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        foreach (ref byte value in bytes)
        {
            if (position == 64) Refill();
            value ^= block[position++];
        }
    }

    private void Refill()
    {
        Span<uint> x = stackalloc uint[16];
        state.CopyTo(x);
        for (int i = 0; i < 10; i++)
        {
            Quarter(x, 0, 4, 8, 12); Quarter(x, 1, 5, 9, 13);
            Quarter(x, 2, 6, 10, 14); Quarter(x, 3, 7, 11, 15);
            Quarter(x, 0, 5, 10, 15); Quarter(x, 1, 6, 11, 12);
            Quarter(x, 2, 7, 8, 13); Quarter(x, 3, 4, 9, 14);
        }
        for (int i = 0; i < 16; i++) BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(i * 4), unchecked(x[i] + state[i]));
        if (++state[12] == 0) ++state[13];
        position = 0;
    }

    private static void Quarter(Span<uint> x, int a, int b, int c, int d)
    {
        unchecked
        {
            x[a] += x[b]; x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 16);
            x[c] += x[d]; x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 12);
            x[a] += x[b]; x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 8);
            x[c] += x[d]; x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 7);
        }
    }

    public void Dispose()
    {
        Array.Clear(state);
        CryptographicOperations.ZeroMemory(block);
        disposed = true;
    }
}
