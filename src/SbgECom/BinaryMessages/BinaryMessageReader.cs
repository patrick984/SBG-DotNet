using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace SbgECom.BinaryMessages;

/// <summary>Bounds-checked little-endian reader for sbgECom message payloads.</summary>
public ref struct BinaryMessageReader(ReadOnlySpan<byte> payload)
{
    private ReadOnlySpan<byte> _remaining = payload;
    public int Remaining => _remaining.Length;

    public byte UInt8() => Take(1)[0];

    public sbyte Int8() => unchecked((sbyte)UInt8());

    public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public short Int16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));

    public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public ulong UInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    public long Int64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));

    public float Float32() => BitConverter.Int32BitsToSingle(Int32());

    public double Float64() => BitConverter.Int64BitsToDouble(Int64());

    public byte[] Bytes(int count) => Take(count).ToArray();

    public string Utf8(int count) => Encoding.UTF8.GetString(Take(count)).TrimEnd('\0');

    public Vector3 Vector3() => new(Float32(), Float32(), Float32());

    public Int32Vector3 Int32Vector3() => new(Int32(), Int32(), Int32());

    public Int16Vector3 Int16Vector3() => new(Int16(), Int16(), Int16());

    public GeoPosition GeoPosition() => new(Float64(), Float64(), Float64());

    /// <summary>Reads a quaternion stored in W, X, Y, Z order.</summary>
    public Quaternion Quaternion()
    {
        var w = Float32();
        var x = Float32();
        var y = Float32();
        var z = Float32();
        return new Quaternion(x: x, y: y, z: z, w: w);
    }

    public void EnsureFullyConsumed()
    {
        if (!_remaining.IsEmpty)
            throw new InvalidDataException(
                $"Unexpected {_remaining.Length} trailing payload bytes."
            );
    }

    private ReadOnlySpan<byte> Take(int count)
    {
        if ((uint)count > (uint)_remaining.Length)
            throw new EndOfStreamException("Truncated sbgECom binary message.");
        var value = _remaining[..count];
        _remaining = _remaining[count..];
        return value;
    }
}
