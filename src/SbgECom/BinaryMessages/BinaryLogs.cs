using System.Numerics;

namespace SbgECom.BinaryMessages;

public interface IBinaryMessage
{
    string ToUserReadableString();
}

public abstract record BinaryMessageModel : IBinaryMessage
{
    public string ToUserReadableString() => BinaryMessageTextSerializer.Serialize(this);

    public sealed override string ToString() => ToUserReadableString();
}

public interface IBinaryLog : IBinaryMessage
{
    uint TimeStamp { get; }
}

public sealed record StatusLog(
    uint TimeStamp,
    ushort GeneralStatus,
    ushort CommunicationStatus2,
    uint CommunicationStatus,
    uint AidingStatus,
    uint Reserved2,
    ushort Reserved3,
    uint Uptime,
    byte CpuUsage
) : BinaryMessageModel, IBinaryLog;

public sealed record ImuLog(
    uint TimeStamp,
    ushort Status,
    Vector3 Accelerometers,
    Vector3 Gyroscopes,
    float Temperature,
    Vector3 DeltaVelocity,
    Vector3 DeltaAngle
) : BinaryMessageModel, IBinaryLog;

/// <summary>
/// Compact IMU sample. The deltas and the temperature are raw integers as sent by the sensor.
/// <paramref name="Temperature"/> is in units of 1/256 °C (256 LSB per °C).
/// </summary>
public sealed record ImuShortLog(
    uint TimeStamp,
    ushort Status,
    Int32Vector3 DeltaVelocity,
    Int32Vector3 DeltaAngle,
    short Temperature
) : BinaryMessageModel, IBinaryLog;

public sealed record EkfEulerLog(
    uint TimeStamp,
    Vector3 Euler,
    Vector3 EulerStdDev,
    uint Status,
    float MagneticDeclination,
    float MagneticInclination
) : BinaryMessageModel, IBinaryLog;

public sealed record EkfQuaternionLog(
    uint TimeStamp,
    Quaternion Quaternion,
    Vector3 EulerStdDev,
    uint Status,
    float MagneticDeclination,
    float MagneticInclination
) : BinaryMessageModel, IBinaryLog;

public sealed record EkfNavigationLog(
    uint TimeStamp,
    Vector3 Velocity,
    Vector3 VelocityStdDev,
    GeoPosition Position,
    float Undulation,
    Vector3 PositionStdDev,
    uint Status
) : BinaryMessageModel, IBinaryLog;

public sealed record VectorAccuracyLog(
    uint TimeStamp,
    uint Status,
    Vector3 Vector,
    Vector3 StandardDeviation
) : BinaryMessageModel, IBinaryLog;

/// <summary>Body or NED angular rate in rad/s and acceleration in m/s² (message ids 52 and 53).</summary>
public sealed record EkfRotationAccelerationLog(
    uint TimeStamp,
    uint Status,
    Vector3 Rate,
    Vector3 Acceleration
) : BinaryMessageModel, IBinaryLog;

public sealed record AidingVectorLog(
    uint TimeStamp,
    ushort Status,
    Vector3 Vector,
    Vector3 StandardDeviation
) : BinaryMessageModel, IBinaryLog;

public sealed record DepthLog(uint TimeStamp, ushort Status, float Pressure, float Depth)
    : BinaryMessageModel,
        IBinaryLog;

public sealed record DvlLog(
    uint TimeStamp,
    ushort Status,
    Vector3 Velocity,
    Vector3 VelocityQuality
) : BinaryMessageModel, IBinaryLog;

public sealed record EventLog(
    uint TimeStamp,
    ushort Status,
    ushort TimeOffset0,
    ushort TimeOffset1,
    ushort TimeOffset2,
    ushort TimeOffset3
) : BinaryMessageModel, IBinaryLog;

/// <summary>Magnetometers in arbitrary units and accelerometers in m/s².</summary>
public sealed record MagLog(
    uint TimeStamp,
    ushort Status,
    Vector3 Magnetometers,
    Vector3 Accelerometers
) : BinaryMessageModel, IBinaryLog;

public sealed record OdometerLog(uint TimeStamp, ushort Status, float Velocity)
    : BinaryMessageModel,
        IBinaryLog;

public sealed record RawDataLog(byte[] Data) : BinaryMessageModel;

public sealed record DiagnosticLog(uint TimeStamp, byte Type, byte ErrorCode, string Message)
    : BinaryMessageModel,
        IBinaryLog;

public sealed record SessionInfoLog(ushort PageIndex, ushort PageCount, byte[] Data)
    : BinaryMessageModel;

/// <summary>Typed parser for the binary output messages. Unknown IDs are returned as immutable raw payloads.</summary>
public static class BinaryLogParser
{
    public static object Parse(byte messageClass, byte messageId, ReadOnlySpan<byte> payload)
    {
        if (
            messageClass != (byte)MessageClass.LogECom0
            && messageClass != (byte)MessageClass.LogECom1
        )
            return payload.ToArray();
        var r = new BinaryMessageReader(payload);
        return (BinaryLog)messageId switch
        {
            BinaryLog.Status => Status(ref r),
            BinaryLog.ImuData => Imu(ref r),
            BinaryLog.ImuShort => ImuShort(ref r),
            BinaryLog.EkfEuler => Euler(ref r),
            BinaryLog.EkfQuaternion => Quaternion(ref r),
            BinaryLog.EkfNavigation => Navigation(ref r),
            BinaryLog.EkfVelocityBody => VectorAccuracy(ref r),
            BinaryLog.EkfRotationAccelerationBody or BinaryLog.EkfRotationAccelerationNed =>
                new EkfRotationAccelerationLog(r.UInt32(), r.UInt32(), r.Vector3(), r.Vector3()),
            BinaryLog.Velocity1 => AidingVector(ref r),
            BinaryLog.Depth => new DepthLog(r.UInt32(), r.UInt16(), r.Float32(), r.Float32()),
            BinaryLog.DvlBottomTrack or BinaryLog.DvlWaterTrack => new DvlLog(
                r.UInt32(),
                r.UInt16(),
                r.Vector3(),
                r.Vector3()
            ),
            BinaryLog.EventA
            or BinaryLog.EventB
            or BinaryLog.EventC
            or BinaryLog.EventD
            or BinaryLog.EventE
            or BinaryLog.EventOutA
            or BinaryLog.EventOutB => new EventLog(
                r.UInt32(),
                r.UInt16(),
                r.UInt16(),
                r.UInt16(),
                r.UInt16(),
                r.UInt16()
            ),
            BinaryLog.Mag => new MagLog(r.UInt32(), r.UInt16(), r.Vector3(), r.Vector3()),
            BinaryLog.OdometerVelocity => new OdometerLog(r.UInt32(), r.UInt16(), r.Float32()),
            BinaryLog.Gnss1Raw or BinaryLog.Gnss2Raw or BinaryLog.RtcmRaw => new RawDataLog(
                payload.ToArray()
            ),
            BinaryLog.Diagnostic => new DiagnosticLog(
                r.UInt32(),
                r.UInt8(),
                r.UInt8(),
                r.Utf8(r.Remaining)
            ),
            BinaryLog.SessionInfo => Page(ref r, MaximumSessionInfoPageSize),
            BinaryLog.VibrationFft => Page(ref r, MaximumVibrationFftPageSize),
            _ => payload.ToArray(),
        };
    }

    private static StatusLog Status(ref BinaryMessageReader r) =>
        new(
            r.UInt32(),
            r.UInt16(),
            r.UInt16(),
            r.UInt32(),
            r.UInt32(),
            r.UInt32(),
            r.UInt16(),
            r.Remaining >= 4 ? r.UInt32() : 0,
            r.Remaining >= 1 ? r.UInt8() : byte.MaxValue
        );

    private static ImuLog Imu(ref BinaryMessageReader r) =>
        new(
            r.UInt32(),
            r.UInt16(),
            r.Vector3(),
            r.Vector3(),
            r.Float32(),
            r.Vector3(),
            r.Vector3()
        );

    private static ImuShortLog ImuShort(ref BinaryMessageReader r) =>
        new(r.UInt32(), r.UInt16(), r.Int32Vector3(), r.Int32Vector3(), r.Int16());

    private static EkfEulerLog Euler(ref BinaryMessageReader r)
    {
        var time = r.UInt32();
        var euler = r.Vector3();
        var std = r.Vector3();
        var status = r.UInt32();
        var (declination, inclination) = MagneticField(ref r);
        return new(time, euler, std, status, declination, inclination);
    }

    /// <summary>Like upstream, reads declination and inclination only as a pair: both when 8 bytes remain, otherwise NaN for both.</summary>
    private static (float Declination, float Inclination) MagneticField(
        ref BinaryMessageReader r
    ) => r.Remaining >= 8 ? (r.Float32(), r.Float32()) : (float.NaN, float.NaN);

    private static EkfQuaternionLog Quaternion(ref BinaryMessageReader r)
    {
        var time = r.UInt32();
        var q = r.Quaternion();
        var std = r.Vector3();
        var status = r.UInt32();
        var (declination, inclination) = MagneticField(ref r);
        return new(time, q, std, status, declination, inclination);
    }

    private static EkfNavigationLog Navigation(ref BinaryMessageReader r) =>
        new(
            r.UInt32(),
            r.Vector3(),
            r.Vector3(),
            r.GeoPosition(),
            r.Float32(),
            r.Vector3(),
            r.UInt32()
        );

    private static VectorAccuracyLog VectorAccuracy(ref BinaryMessageReader r) =>
        new(r.UInt32(), r.UInt32(), r.Vector3(), r.Vector3());

    private static AidingVectorLog AidingVector(ref BinaryMessageReader r) =>
        new(r.UInt32(), r.UInt16(), r.Vector3(), r.Vector3());

    /// <summary>Upstream page buffer sizes: sbgEComLogSessionInfo.h and sbgEComLogVibMon.h.</summary>
    private const int MaximumSessionInfoPageSize = 256;
    private const int MaximumVibrationFftPageSize = 64;

    private static SessionInfoLog Page(ref BinaryMessageReader r, int maximumSize)
    {
        var index = r.UInt16();
        var count = r.UInt16();
        var size = r.UInt16();
        if (index >= count)
            throw new InvalidDataException("Invalid page index.");
        if (size > maximumSize)
            throw new InvalidDataException(
                $"Page size {size} exceeds the {maximumSize}-byte limit."
            );
        return new(index, count, r.Bytes(size));
    }
}
