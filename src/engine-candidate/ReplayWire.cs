using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace TuringSignalRelay;

// These are the old wire primitives, not .NET object serialization.
// Combining adjacent integers does not add an array marker to the digest.
internal interface IReplayWire
{
    void Integer(int value);
    void Integers(ReadOnlySpan<int> values);
    void Flag(bool value);
    void Text(string value);
}

internal static class ReplayWireSequence
{
    internal static void Items<T>(this IReplayWire wire, IEnumerable<T> values, Action<IReplayWire, T> item)
    {
        foreach (T value in values)
            item(wire, value);
    }

    internal static void Counted<T>(this IReplayWire wire, IReadOnlyCollection<T> values, Action<IReplayWire, T> item)
    {
        wire.Integer(values.Count);
        wire.Items(values, item);
    }
}

internal sealed class ReplayHashBuffer : IReplayWire, IDisposable
{
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
    private byte[] bytes = ArrayPool<byte>.Shared.Rent(4096);
    private int length;

    private Span<byte> Reserve(int count)
    {
        int end = checked(length + count);
        if (end > bytes.Length)
        {
            int growth = (int)Math.Min((long)bytes.Length * 2, Array.MaxLength);
            byte[] replacement = ArrayPool<byte>.Shared.Rent(Math.Max(end, growth));
            bytes.AsSpan(0, length).CopyTo(replacement);
            ArrayPool<byte>.Shared.Return(bytes, clearArray: true);
            bytes = replacement;
        }
        Span<byte> destination = bytes.AsSpan(length, count);
        length = end;
        return destination;
    }

    internal void Raw(ReadOnlySpan<byte> value) => value.CopyTo(Reserve(value.Length));
    public void Integer(int value) => BinaryPrimitives.WriteInt32LittleEndian(Reserve(4), value);

    public void Integers(ReadOnlySpan<int> values)
    {
        Span<byte> destination = Reserve(checked(values.Length * 4));
        foreach (int value in values)
        {
            BinaryPrimitives.WriteInt32LittleEndian(destination, value);
            destination = destination[4..];
        }
    }

    public void Flag(bool value) => Reserve(1)[0] = value ? (byte)1 : (byte)0;

    public void Text(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        int byteCount = Utf8.GetByteCount(value);
        uint remaining = (uint)byteCount;
        Span<byte> prefix = stackalloc byte[5];
        int index = 0;
        while (remaining >= 128)
        {
            prefix[index++] = (byte)((remaining & 127) | 128);
            remaining >>= 7;
        }
        prefix[index++] = (byte)remaining;
        Raw(prefix[..index]);
        Utf8.GetBytes(value.AsSpan(), Reserve(byteCount));
    }

    // Only the bootstrap rules field uses a fixed-width UTF-8 byte length.
    internal void TextWithIntLength(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        int size = Utf8.GetByteCount(value);
        Integer(size);
        Utf8.GetBytes(value.AsSpan(), Reserve(size));
    }

    internal string Sha256() => Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0, length)));

    public void Dispose()
    {
        if (bytes.Length == 0) return;
        ArrayPool<byte>.Shared.Return(bytes, clearArray: true);
        bytes = Array.Empty<byte>();
        length = 0;
    }
}

// Preserve the existing BinaryWriter sink for independent raw trailer checks.
internal sealed class ReplayBinaryWire(BinaryWriter writer) : IReplayWire
{
    public void Integer(int value) => writer.Write(value);
    public void Integers(ReadOnlySpan<int> values)
    {
        foreach (int value in values)
            writer.Write(value);
    }
    public void Flag(bool value) => writer.Write(value);
    public void Text(string value) => writer.Write(value);
}