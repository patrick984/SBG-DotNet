# sbgECom for .NET 10

A dependency-free C# implementation of the SBG Systems binary protocol and binary output messages.
It is pinned and parity-tested against upstream sbgECom 5.8.935-stable commit
`15c6a492c1f1463ab2f2f73ab60ac935fa223e8d`.

The port intentionally excludes serial/UDP interfaces, CAN messages, commands, REST configuration,
file transfer, and examples. Supply bytes from any `Stream`, serial library, socket, or other transport.

## Use

```csharp
using SbgECom.BinaryMessages;
using SbgECom.Protocol;

var decoder = new SbgStreamDecoder();
foreach (var message in decoder.Append(bytesReadFromYourTransport))
{
    object log = BinaryLogParser.Parse(message.MessageClass, message.MessageId, message.Payload.Span);
    if (log is EkfNavigationLog nav)
        Console.WriteLine($"{nav.Position.Latitude}, {nav.Position.Longitude}");
}

byte[] request = SbgFrameCodec.Encode(messageClass: 0x10, messageId: 0x01, payload);
```

Every typed message provides `ToUserReadableString()` and overrides `ToString()` with the same
culture-independent representation. Incoming messages can also be exported in long-form CSV:

```csharp
string csv = CsvMessageSerializer.Serialize(messages);
// Timestamp,Message ID,Value,Unit
// 42,Depth (47),101325.5,Pa
```

`SbgStreamDecoder` accepts arbitrary chunks, retains incomplete frames, skips noise, reports corrupt
frames through `DecodeFailed`, and reassembles extended multi-page payloads. `BinaryMessageReader`
is public for binary log layouts not represented by a typed record; unknown message IDs remain available
as immutable `byte[]` payloads.

## Build and test

```bash
dotnet build tests/SbgECom.Tests/SbgECom.Tests.csproj
./tests/run-tests.sh
```

The test script compiles an independent C oracle from the pinned upstream sources. It verifies C/C#
CRC parity, standard frame bytes, and the parsing of every log type that `BinaryLogParser` handles
(random payloads of the upstream size, each field compared with the upstream `ReadFromStream`
function), plus incremental input, corrupt-frame recovery, and extended payload behavior in
C#—without xUnit, NuGet test packages, P/Invoke, or runtime dependencies.

The C# project itself has no `PackageReference` entries. Upstream C source is included only as a test
reference and remains under its MIT license.

## API change: value-type vectors (December 2026)

Array fields of the parsed log records are now value types. Parsing a message no longer allocates
one array per vector, and records compare by value. The wire format and the text and CSV output are
unchanged.

| Record | Field | Old type | New type | Migrate |
| --- | --- | --- | --- | --- |
| `ImuLog` | `Accelerometers`, `Gyroscopes`, `DeltaVelocity`, `DeltaAngle` | `float[]` | `System.Numerics.Vector3` | `x[0]`, `x[1]`, `x[2]` become `x.X`, `x.Y`, `x.Z` |
| `ImuShortLog` | `DeltaVelocity`, `DeltaAngle` | `int[]` | `Int32Vector3` | same as above |
| `EkfEulerLog` | `Euler`, `EulerStdDev` | `float[]` | `Vector3` | `Euler[0]` to `Euler.X` (roll), `.Y` (pitch), `.Z` (yaw) |
| `EkfQuaternionLog` | `Quaternion` | `float[]` | `System.Numerics.Quaternion` | see the mapping below |
| `EkfQuaternionLog` | `EulerStdDev` | `float[]` | `Vector3` | `EulerStdDev[0]` to `EulerStdDev.X` |
| `EkfNavigationLog` | `Velocity`, `VelocityStdDev`, `PositionStdDev` | `float[]` | `Vector3` | `Velocity[0]` to `Velocity.X` (north), `.Y` (east), `.Z` (down) |
| `EkfNavigationLog` | `Position` | `double[]` | `GeoPosition` | `Position[0]`, `[1]`, `[2]` become `Position.Latitude`, `.Longitude`, `.Altitude` |
| `VectorAccuracyLog`, `AidingVectorLog` | `Vector`, `StandardDeviation` | `float[]` | `Vector3` | `Vector[0]` to `Vector.X` |
| `DvlLog` | `Velocity`, `VelocityQuality` | `float[]` | `Vector3` | `Velocity[0]` to `Velocity.X` |
| `MagLog` | `Magnetometers`, `Accelerometers` | `short[]` | `Int16Vector3` (superseded, see [Layout fixes](#layout-fixes-december-2026)) | `Magnetometers[0]` to `Magnetometers.X` |
| `BinaryMessageReader` | `Vector3()` | `float[]` | `System.Numerics.Vector3` | index with `.X`, `.Y`, `.Z` |

`Int32Vector3` and `GeoPosition` are `readonly record struct` types in
`SbgECom.BinaryMessages`. `GeoPosition` holds latitude and longitude in degrees and altitude above
mean sea level in meters. `BinaryMessageReader` gains `Int32Vector3()`,
`GeoPosition()` and `Quaternion()`. (`Int16Vector3` and `BinaryMessageReader.Int16Vector3()` were
added here and removed again below.) `RawDataLog.Data` and `SessionInfoLog.Data` stay `byte[]`.

The sensor sends a quaternion in W, X, Y, Z order. `System.Numerics.Quaternion` is constructed as
(X, Y, Z, W), so the old indices map as follows. The text and CSV output still lists the elements in
wire order.

| Old | New |
| --- | --- |
| `Quaternion[0]` | `Quaternion.W` |
| `Quaternion[1]` | `Quaternion.X` |
| `Quaternion[2]` | `Quaternion.Y` |
| `Quaternion[3]` | `Quaternion.Z` |

Two logs parsed from the same payload now compare equal with `==` and `Equals`, and have the same
hash code. Before, record equality compared the arrays by reference, so identical logs were unequal.
`byte[]` fields still compare by reference.

## Layout fixes (December 2026)

Several records did not match the upstream sbgECom layouts. The parser now reads the same fields in
the same order as the upstream `ReadFromStream` functions, and the test suite checks this against
the C code for every log type. Text and CSV output follow the new records.

| Record | Old | New |
| --- | --- | --- |
| `MagLog` | `Magnetometers` and `Accelerometers` as `Int16Vector3` (LSB), plus `ushort Rejection` | `Magnetometers` (`Vector3`, a.u.) and `Accelerometers` (`Vector3`, m/s²) as floats, 30 bytes; `Rejection` removed |
| `Int16Vector3`, `BinaryMessageReader.Int16Vector3()` | public | removed |
| `ImuShortLog` | `float Temperature` after `Status`, then the deltas | `Int32Vector3 DeltaVelocity`, `Int32Vector3 DeltaAngle`, then `short Temperature` |
| `ImuShortLog.Temperature` | float, °C (reading real messages threw `EndOfStreamException`) | raw integer, 256 LSB per °C; output unit `LSB` |
| `EkfRotationAccelerationBody` and `...Ned` (ids 52 and 53) | `VectorAccuracyLog` (`Vector`, `StandardDeviation`, m/s) | new `EkfRotationAccelerationLog` (`Rate` in rad/s, `Acceleration` in m/s²); `VectorAccuracyLog` remains for `EkfVelocityBody` |
| `EkfEulerLog`, `EkfQuaternionLog` | `MagneticDeclination` and `MagneticInclination` each read when 4 bytes remain | read as a pair when 8 bytes remain, otherwise both are `NaN` |
| `DiagnosticLog.Message` | trailing NUL bytes trimmed | ends at the first NUL byte, as a C string |
| `SessionInfoLog` (SessionInfo, VibrationFft) | any page size accepted | pages over 256 bytes (SessionInfo) or 64 bytes (VibrationFft) throw `InvalidDataException`, as upstream rejects them |

`CsvMessageSerializer` no longer stops at a message that cannot be parsed. When the parser throws
`EndOfStreamException` or `InvalidDataException`, that message is written as one raw hex row with
unit `hex`, like an unknown message, and the export continues.

## Native AOT

The library enables the .NET trimming and native-AOT compatibility analyzers through
`IsAotCompatible`. Message formatting uses exhaustive type patterns and does not use reflection or
runtime code generation. `tests/run-tests.sh` publishes and runs a native-AOT smoke executable that
exercises framing, parsing, human-readable output, and CSV serialization.

## Formatting

CSharpier 1.3.0 is pinned as a local .NET tool. After restoring tools, format or validate sources with:

```bash
dotnet tool restore
dotnet csharpier format .
dotnet csharpier check .
```
