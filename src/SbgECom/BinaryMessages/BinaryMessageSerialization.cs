using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;
using SbgECom.Protocol;

namespace SbgECom.BinaryMessages;

/// <summary>Creates compact, culture-independent text for parsed binary messages.</summary>
public static class BinaryMessageTextSerializer
{
    [ThreadStatic]
    private static StringBuilder? _cached;

    public static string Serialize(IBinaryMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var builder = _cached ?? new StringBuilder(256);
        _cached = null;
        builder.Clear().Append(MessageFields.NameOf(message)).Append(" { ");
        var sink = new TextSink(builder);
        MessageFields.Visit(message, ref sink);
        var text = builder.Append(" }").ToString();
        if (builder.Capacity <= 4096)
            _cached = builder;
        return text;
    }

    private struct TextSink(StringBuilder builder) : IFieldSink
    {
        private bool _first = true;

        private void Begin(string name, int index)
        {
            if (!_first)
                builder.Append(", ");
            _first = false;
            builder.Append(name);
            if (index >= 0)
                builder.Append('[').Append(index).Append(']');
            builder.Append('=');
        }

        private void Number<T>(string name, int index, T value, string? format)
            where T : ISpanFormattable
        {
            Begin(name, index);
            Span<char> buffer = stackalloc char[MessageFields.NumberBufferSize];
            value.TryFormat(buffer, out var written, format, CultureInfo.InvariantCulture);
            builder.Append(buffer[..written]);
        }

        public void Scalar(string name, int index, byte value, string unit) =>
            Number(name, index, value, null);

        public void Scalar(string name, int index, ushort value, string unit) =>
            Number(name, index, value, null);

        public void Scalar(string name, int index, short value, string unit) =>
            Number(name, index, value, null);

        public void Scalar(string name, int index, uint value, string unit) =>
            Number(name, index, value, null);

        public void Scalar(string name, int index, int value, string unit) =>
            Number(name, index, value, null);

        public void Scalar(string name, int index, float value, string unit) =>
            Number(name, index, value, "G9");

        public void Scalar(string name, int index, double value, string unit) =>
            Number(name, index, value, "G17");

        public void Scalar(string name, int index, string value, string unit)
        {
            Begin(name, index);
            builder.Append(value);
        }

        public void Status(string name, ulong value)
        {
            Begin(name, MessageFields.NoIndex);
            Span<char> buffer = stackalloc char[MessageFields.NumberBufferSize];
            value.TryFormat(buffer, out var written, "X", CultureInfo.InvariantCulture);
            builder.Append("0x").Append(buffer[..written]);
        }

        public void Bytes(string name, ReadOnlySpan<byte> value)
        {
            Begin(name, MessageFields.NoIndex);
            Span<char> buffer = stackalloc char[MessageFields.HexChunkBytes * 2];
            while (!value.IsEmpty)
            {
                var chunk = value[..Math.Min(value.Length, MessageFields.HexChunkBytes)];
                Convert.TryToHexString(chunk, buffer, out var written);
                builder.Append(buffer[..written]);
                value = value[chunk.Length..];
            }
        }
    }
}

/// <summary>
/// Serializes incoming protocol messages as long-form, RFC 4180-compatible CSV.
/// A message whose payload cannot be parsed (truncated or invalid) is written as a single
/// raw hex row with unit <c>hex</c>, like an unknown message, instead of aborting the export.
/// </summary>
public static class CsvMessageSerializer
{
    public const string Header = "Timestamp,Message ID,Value,Unit";

    private static readonly SearchValues<char> NeedsQuoting = SearchValues.Create(",\"\r\n");
    private static readonly string?[]?[] MessageIds = new string?[]?[256];

    public static string Serialize(IEnumerable<SbgMessage> messages, bool includeHeader = true)
    {
        ArgumentNullException.ThrowIfNull(messages);
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        Write(writer, messages, includeHeader);
        return writer.ToString();
    }

    public static void Write(
        TextWriter writer,
        IEnumerable<SbgMessage> messages,
        bool includeHeader = true
    )
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(messages);

        if (includeHeader)
        {
            writer.WriteLine(Header);
        }

        foreach (var message in messages)
        {
            WriteMessage(writer, message);
        }
    }

    private static void WriteMessage(TextWriter writer, SbgMessage message)
    {
        object? parsed;
        try
        {
            parsed = BinaryLogParser.Parse(
                message.MessageClass,
                message.MessageId,
                message.Payload.Span
            );
        }
        catch (Exception e) when (e is EndOfStreamException or InvalidDataException)
        {
            // Malformed payload: fall back to the raw hex row so one bad message cannot abort the export.
            parsed = null;
        }
        var sink = new CsvSink(
            writer,
            GetMessageId(message),
            parsed is IBinaryLog log ? log.TimeStamp : null
        );

        if (parsed is IBinaryMessage binaryMessage)
        {
            MessageFields.Visit(binaryMessage, ref sink);
        }
        else
        {
            sink.Bytes("Data", message.Payload.Span);
        }
    }

    private static string GetMessageId(SbgMessage message)
    {
        var perClass = MessageIds[message.MessageClass] ??= new string?[256];
        return perClass[message.MessageId] ??= CreateMessageId(
            message.MessageClass,
            message.MessageId
        );
    }

    private static string CreateMessageId(byte messageClass, byte messageId)
    {
        if (
            messageClass is (byte)MessageClass.LogECom0 or (byte)MessageClass.LogECom1
            && Enum.IsDefined((BinaryLog)messageId)
        )
        {
            return $"{(BinaryLog)messageId} ({messageId})";
        }

        return $"0x{messageClass:X2}:0x{messageId:X2}";
    }

    private static void WriteEscaped(TextWriter writer, ReadOnlySpan<char> value)
    {
        if (value.IndexOfAny(NeedsQuoting) < 0)
        {
            writer.Write(value);
            return;
        }

        writer.Write('"');
        int quote;
        while ((quote = value.IndexOf('"')) >= 0)
        {
            writer.Write(value[..(quote + 1)]);
            writer.Write('"');
            value = value[(quote + 1)..];
        }
        writer.Write(value);
        writer.Write('"');
    }

    private readonly struct CsvSink(TextWriter writer, string messageId, uint? timeStamp)
        : IFieldSink
    {
        private void RowStart()
        {
            if (timeStamp is { } time)
            {
                Span<char> buffer = stackalloc char[MessageFields.NumberBufferSize];
                time.TryFormat(buffer, out var written, default, CultureInfo.InvariantCulture);
                writer.Write(buffer[..written]);
            }
            writer.Write(',');
            WriteEscaped(writer, messageId);
            writer.Write(',');
        }

        private void RowEnd(string unit)
        {
            writer.Write(',');
            WriteEscaped(writer, unit);
            writer.WriteLine();
        }

        private void Row(ReadOnlySpan<char> value, string unit)
        {
            RowStart();
            WriteEscaped(writer, value);
            RowEnd(unit);
        }

        private void Number<T>(T value, string? format, string unit)
            where T : ISpanFormattable
        {
            Span<char> buffer = stackalloc char[MessageFields.NumberBufferSize];
            value.TryFormat(buffer, out var written, format, CultureInfo.InvariantCulture);
            Row(buffer[..written], unit);
        }

        public void Scalar(string name, int index, byte value, string unit) =>
            Number(value, null, unit);

        public void Scalar(string name, int index, ushort value, string unit) =>
            Number(value, null, unit);

        public void Scalar(string name, int index, short value, string unit) =>
            Number(value, null, unit);

        public void Scalar(string name, int index, uint value, string unit)
        {
            if (index == MessageFields.NoIndex && name == nameof(IBinaryLog.TimeStamp))
                return;
            Number(value, null, unit);
        }

        public void Scalar(string name, int index, int value, string unit) =>
            Number(value, null, unit);

        public void Scalar(string name, int index, float value, string unit) =>
            Number(value, "G9", unit);

        public void Scalar(string name, int index, double value, string unit) =>
            Number(value, "G17", unit);

        public void Scalar(string name, int index, string value, string unit) => Row(value, unit);

        public void Status(string name, ulong value) => Number(value, null, "");

        public void Bytes(string name, ReadOnlySpan<byte> value)
        {
            RowStart();
            Span<char> buffer = stackalloc char[MessageFields.HexChunkBytes * 2];
            while (!value.IsEmpty)
            {
                var chunk = value[..Math.Min(value.Length, MessageFields.HexChunkBytes)];
                Convert.TryToHexString(chunk, buffer, out var written);
                writer.Write(buffer[..written]);
                value = value[chunk.Length..];
            }
            RowEnd("hex");
        }
    }
}

/// <summary>Receives each field of a message in declaration order. Vector elements carry an index.</summary>
internal interface IFieldSink
{
    void Scalar(string name, int index, byte value, string unit);
    void Scalar(string name, int index, ushort value, string unit);
    void Scalar(string name, int index, short value, string unit);
    void Scalar(string name, int index, uint value, string unit);
    void Scalar(string name, int index, int value, string unit);
    void Scalar(string name, int index, float value, string unit);
    void Scalar(string name, int index, double value, string unit);
    void Scalar(string name, int index, string value, string unit);

    /// <summary>A bit field: hexadecimal in text output, decimal in CSV.</summary>
    void Status(string name, ulong value);
    void Bytes(string name, ReadOnlySpan<byte> value);
}

/// <summary>The one place that lists the fields of every message type.</summary>
internal static class MessageFields
{
    public const int NoIndex = -1;
    public const int NumberBufferSize = 40;
    public const int HexChunkBytes = 64;

    public static void Visit<TSink>(IBinaryMessage message, ref TSink sink)
        where TSink : struct, IFieldSink
    {
        switch (message)
        {
            case StatusLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("GeneralStatus", value.GeneralStatus);
                sink.Status("CommunicationStatus2", value.CommunicationStatus2);
                sink.Status("CommunicationStatus", value.CommunicationStatus);
                sink.Status("AidingStatus", value.AidingStatus);
                sink.Scalar("Reserved2", NoIndex, value.Reserved2, "");
                sink.Scalar("Reserved3", NoIndex, value.Reserved3, "");
                sink.Scalar("Uptime", NoIndex, value.Uptime, "s");
                sink.Scalar("CpuUsage", NoIndex, value.CpuUsage, "%");
                break;
            case ImuLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                Vector(ref sink, "Accelerometers", value.Accelerometers, "m/s²");
                Vector(ref sink, "Gyroscopes", value.Gyroscopes, "rad/s");
                sink.Scalar("Temperature", NoIndex, value.Temperature, "°C");
                Vector(ref sink, "DeltaVelocity", value.DeltaVelocity, "m/s");
                Vector(ref sink, "DeltaAngle", value.DeltaAngle, "rad");
                break;
            case ImuShortLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                Vector(ref sink, "DeltaVelocity", value.DeltaVelocity, "LSB");
                Vector(ref sink, "DeltaAngle", value.DeltaAngle, "LSB");
                sink.Scalar("Temperature", NoIndex, value.Temperature, "LSB");
                break;
            case EkfEulerLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                Vector(ref sink, "Euler", value.Euler, "rad");
                Vector(ref sink, "EulerStdDev", value.EulerStdDev, "rad");
                sink.Status("Status", value.Status);
                sink.Scalar("MagneticDeclination", NoIndex, value.MagneticDeclination, "rad");
                sink.Scalar("MagneticInclination", NoIndex, value.MagneticInclination, "rad");
                break;
            case EkfQuaternionLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                Vector(ref sink, "Quaternion", value.Quaternion);
                Vector(ref sink, "EulerStdDev", value.EulerStdDev, "rad");
                sink.Status("Status", value.Status);
                sink.Scalar("MagneticDeclination", NoIndex, value.MagneticDeclination, "rad");
                sink.Scalar("MagneticInclination", NoIndex, value.MagneticInclination, "rad");
                break;
            case EkfNavigationLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                Vector(ref sink, "Velocity", value.Velocity, "m/s");
                Vector(ref sink, "VelocityStdDev", value.VelocityStdDev, "m/s");
                sink.Scalar("Position", 0, value.Position.Latitude, "deg");
                sink.Scalar("Position", 1, value.Position.Longitude, "deg");
                sink.Scalar("Position", 2, value.Position.Altitude, "m");
                sink.Scalar("Undulation", NoIndex, value.Undulation, "m");
                Vector(ref sink, "PositionStdDev", value.PositionStdDev, "m");
                sink.Status("Status", value.Status);
                break;
            case VectorAccuracyLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                Vector(ref sink, "Vector", value.Vector, "m/s");
                Vector(ref sink, "StandardDeviation", value.StandardDeviation, "m/s");
                break;
            case EkfRotationAccelerationLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                Vector(ref sink, "Rate", value.Rate, "rad/s");
                Vector(ref sink, "Acceleration", value.Acceleration, "m/s²");
                break;
            case AidingVectorLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                Vector(ref sink, "Vector", value.Vector, "m/s");
                Vector(ref sink, "StandardDeviation", value.StandardDeviation, "m/s");
                break;
            case DepthLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                sink.Scalar("Pressure", NoIndex, value.Pressure, "Pa");
                sink.Scalar("Depth", NoIndex, value.Depth, "m");
                break;
            case DvlLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                Vector(ref sink, "Velocity", value.Velocity, "m/s");
                Vector(ref sink, "VelocityQuality", value.VelocityQuality, "m/s");
                break;
            case EventLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                sink.Scalar("TimeOffset0", NoIndex, value.TimeOffset0, "µs");
                sink.Scalar("TimeOffset1", NoIndex, value.TimeOffset1, "µs");
                sink.Scalar("TimeOffset2", NoIndex, value.TimeOffset2, "µs");
                sink.Scalar("TimeOffset3", NoIndex, value.TimeOffset3, "µs");
                break;
            case MagLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                Vector(ref sink, "Magnetometers", value.Magnetometers, "a.u.");
                Vector(ref sink, "Accelerometers", value.Accelerometers, "m/s²");
                break;
            case OdometerLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Status("Status", value.Status);
                sink.Scalar("Velocity", NoIndex, value.Velocity, "m/s");
                break;
            case RawDataLog value:
                sink.Bytes("Data", value.Data);
                break;
            case DiagnosticLog value:
                sink.Scalar("TimeStamp", NoIndex, value.TimeStamp, "µs");
                sink.Scalar("Type", NoIndex, value.Type, "");
                sink.Scalar("ErrorCode", NoIndex, value.ErrorCode, "");
                sink.Scalar("Message", NoIndex, value.Message, "");
                break;
            case SessionInfoLog value:
                sink.Scalar("PageIndex", NoIndex, value.PageIndex, "");
                sink.Scalar("PageCount", NoIndex, value.PageCount, "");
                sink.Bytes("Data", value.Data);
                break;
            default:
                throw new ArgumentException("Unsupported binary message type.", nameof(message));
        }
    }

    public static string NameOf(IBinaryMessage message) =>
        message switch
        {
            StatusLog => nameof(StatusLog),
            ImuLog => nameof(ImuLog),
            ImuShortLog => nameof(ImuShortLog),
            EkfEulerLog => nameof(EkfEulerLog),
            EkfQuaternionLog => nameof(EkfQuaternionLog),
            EkfNavigationLog => nameof(EkfNavigationLog),
            VectorAccuracyLog => nameof(VectorAccuracyLog),
            EkfRotationAccelerationLog => nameof(EkfRotationAccelerationLog),
            AidingVectorLog => nameof(AidingVectorLog),
            DepthLog => nameof(DepthLog),
            DvlLog => nameof(DvlLog),
            EventLog => nameof(EventLog),
            MagLog => nameof(MagLog),
            OdometerLog => nameof(OdometerLog),
            RawDataLog => nameof(RawDataLog),
            DiagnosticLog => nameof(DiagnosticLog),
            SessionInfoLog => nameof(SessionInfoLog),
            _ => throw new ArgumentException("Unsupported binary message type.", nameof(message)),
        };

    private static void Vector<TSink>(ref TSink sink, string name, Vector3 value, string unit)
        where TSink : struct, IFieldSink
    {
        sink.Scalar(name, 0, value.X, unit);
        sink.Scalar(name, 1, value.Y, unit);
        sink.Scalar(name, 2, value.Z, unit);
    }

    private static void Vector<TSink>(ref TSink sink, string name, Int32Vector3 value, string unit)
        where TSink : struct, IFieldSink
    {
        sink.Scalar(name, 0, value.X, unit);
        sink.Scalar(name, 1, value.Y, unit);
        sink.Scalar(name, 2, value.Z, unit);
    }

    /// <summary>Wire order is W, X, Y, Z.</summary>
    private static void Vector<TSink>(ref TSink sink, string name, Quaternion value)
        where TSink : struct, IFieldSink
    {
        sink.Scalar(name, 0, value.W, "");
        sink.Scalar(name, 1, value.X, "");
        sink.Scalar(name, 2, value.Y, "");
        sink.Scalar(name, 3, value.Z, "");
    }
}
