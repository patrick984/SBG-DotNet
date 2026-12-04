using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using SbgECom.BinaryMessages;
using SbgECom.Protocol;

var oracle = args.SingleOrDefault() ?? throw new ArgumentException("Path to C oracle is required.");
var oraclePath = oracle;
var capture = Environment.GetEnvironmentVariable("SBG_CAPTURE") == "1";

// BEGIN MESSAGES
var ExpectedMessages = new Dictionary<string, (string Text, string[] Csv)>
{
    ["Status"] = (
        "StatusLog { TimeStamp=1000, GeneralStatus=0x1234, CommunicationStatus2=0xBEEF, CommunicationStatus=0xDEADBEEF, AidingStatus=0x7, Reserved2=0, Reserved3=65535, Uptime=3600, CpuUsage=42 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1000,Status (1),4660,",
            "1000,Status (1),48879,",
            "1000,Status (1),3735928559,",
            "1000,Status (1),7,",
            "1000,Status (1),0,",
            "1000,Status (1),65535,",
            "1000,Status (1),3600,s",
            "1000,Status (1),42,%",
            "",
        ]
    ),
    ["StatusShort"] = (
        "StatusLog { TimeStamp=5, GeneralStatus=0x1, CommunicationStatus2=0x2, CommunicationStatus=0x3, AidingStatus=0x4, Reserved2=5, Reserved3=6, Uptime=0, CpuUsage=255 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "5,Status (1),1,",
            "5,Status (1),2,",
            "5,Status (1),3,",
            "5,Status (1),4,",
            "5,Status (1),5,",
            "5,Status (1),6,",
            "5,Status (1),0,s",
            "5,Status (1),255,%",
            "",
        ]
    ),
    ["Imu"] = (
        "ImuLog { TimeStamp=123456, Status=0xA55A, Accelerometers[0]=0.100000001, Accelerometers[1]=-1.5, Accelerometers[2]=9.81000042, Gyroscopes[0]=1.00000002E+20, Gyroscopes[1]=-1.00000001E-07, Gyroscopes[2]=3.14159274, Temperature=25.5, DeltaVelocity[0]=0.00100000005, DeltaVelocity[1]=0.00200000009, DeltaVelocity[2]=0.00300000003, DeltaAngle[0]=-0.00400000019, DeltaAngle[1]=0, DeltaAngle[2]=0.333333343 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "123456,ImuData (3),42330,",
            "123456,ImuData (3),0.100000001,m/s²",
            "123456,ImuData (3),-1.5,m/s²",
            "123456,ImuData (3),9.81000042,m/s²",
            "123456,ImuData (3),1.00000002E+20,rad/s",
            "123456,ImuData (3),-1.00000001E-07,rad/s",
            "123456,ImuData (3),3.14159274,rad/s",
            "123456,ImuData (3),25.5,°C",
            "123456,ImuData (3),0.00100000005,m/s",
            "123456,ImuData (3),0.00200000009,m/s",
            "123456,ImuData (3),0.00300000003,m/s",
            "123456,ImuData (3),-0.00400000019,rad",
            "123456,ImuData (3),0,rad",
            "123456,ImuData (3),0.333333343,rad",
            "",
        ]
    ),
    ["ImuNaN"] = (
        "ImuLog { TimeStamp=1, Status=0x0, Accelerometers[0]=NaN, Accelerometers[1]=Infinity, Accelerometers[2]=-Infinity, Gyroscopes[0]=-0, Gyroscopes[1]=1, Gyroscopes[2]=2, Temperature=3, DeltaVelocity[0]=4, DeltaVelocity[1]=5, DeltaVelocity[2]=6, DeltaAngle[0]=7, DeltaAngle[1]=8, DeltaAngle[2]=9 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1,ImuData (3),0,",
            "1,ImuData (3),NaN,m/s²",
            "1,ImuData (3),Infinity,m/s²",
            "1,ImuData (3),-Infinity,m/s²",
            "1,ImuData (3),-0,rad/s",
            "1,ImuData (3),1,rad/s",
            "1,ImuData (3),2,rad/s",
            "1,ImuData (3),3,°C",
            "1,ImuData (3),4,m/s",
            "1,ImuData (3),5,m/s",
            "1,ImuData (3),6,m/s",
            "1,ImuData (3),7,rad",
            "1,ImuData (3),8,rad",
            "1,ImuData (3),9,rad",
            "",
        ]
    ),
    ["ImuShort"] = (
        "ImuShortLog { TimeStamp=77, Status=0xFF, DeltaVelocity[0]=1, DeltaVelocity[1]=-2, DeltaVelocity[2]=3, DeltaAngle[0]=-2147483648, DeltaAngle[1]=2147483647, DeltaAngle[2]=0, Temperature=9370 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "77,ImuShort (44),255,",
            "77,ImuShort (44),1,LSB",
            "77,ImuShort (44),-2,LSB",
            "77,ImuShort (44),3,LSB",
            "77,ImuShort (44),-2147483648,LSB",
            "77,ImuShort (44),2147483647,LSB",
            "77,ImuShort (44),0,LSB",
            "77,ImuShort (44),9370,LSB",
            "",
        ]
    ),
    ["EkfEuler"] = (
        "EkfEulerLog { TimeStamp=500, Euler[0]=0.100000001, Euler[1]=-0.200000003, Euler[2]=3, EulerStdDev[0]=0.00999999978, EulerStdDev[1]=0.0199999996, EulerStdDev[2]=0.0299999993, Status=0x30000000, MagneticDeclination=0.0122999996, MagneticInclination=1.04719996 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "500,EkfEuler (6),0.100000001,rad",
            "500,EkfEuler (6),-0.200000003,rad",
            "500,EkfEuler (6),3,rad",
            "500,EkfEuler (6),0.00999999978,rad",
            "500,EkfEuler (6),0.0199999996,rad",
            "500,EkfEuler (6),0.0299999993,rad",
            "500,EkfEuler (6),805306368,",
            "500,EkfEuler (6),0.0122999996,rad",
            "500,EkfEuler (6),1.04719996,rad",
            "",
        ]
    ),
    ["EkfEulerShort"] = (
        "EkfEulerLog { TimeStamp=501, Euler[0]=0.100000001, Euler[1]=-0.200000003, Euler[2]=3, EulerStdDev[0]=0.00999999978, EulerStdDev[1]=0.0199999996, EulerStdDev[2]=0.0299999993, Status=0x1, MagneticDeclination=NaN, MagneticInclination=NaN }",
        [
            "Timestamp,Message ID,Value,Unit",
            "501,EkfEuler (6),0.100000001,rad",
            "501,EkfEuler (6),-0.200000003,rad",
            "501,EkfEuler (6),3,rad",
            "501,EkfEuler (6),0.00999999978,rad",
            "501,EkfEuler (6),0.0199999996,rad",
            "501,EkfEuler (6),0.0299999993,rad",
            "501,EkfEuler (6),1,",
            "501,EkfEuler (6),NaN,rad",
            "501,EkfEuler (6),NaN,rad",
            "",
        ]
    ),
    ["EkfEulerOneExtraFloat"] = (
        "EkfEulerLog { TimeStamp=502, Euler[0]=0.100000001, Euler[1]=-0.200000003, Euler[2]=3, EulerStdDev[0]=0.00999999978, EulerStdDev[1]=0.0199999996, EulerStdDev[2]=0.0299999993, Status=0x1, MagneticDeclination=NaN, MagneticInclination=NaN }",
        [
            "Timestamp,Message ID,Value,Unit",
            "502,EkfEuler (6),0.100000001,rad",
            "502,EkfEuler (6),-0.200000003,rad",
            "502,EkfEuler (6),3,rad",
            "502,EkfEuler (6),0.00999999978,rad",
            "502,EkfEuler (6),0.0199999996,rad",
            "502,EkfEuler (6),0.0299999993,rad",
            "502,EkfEuler (6),1,",
            "502,EkfEuler (6),NaN,rad",
            "502,EkfEuler (6),NaN,rad",
            "",
        ]
    ),
    ["EkfQuaternion"] = (
        "EkfQuaternionLog { TimeStamp=600, Quaternion[0]=1, Quaternion[1]=0, Quaternion[2]=0, Quaternion[3]=0, EulerStdDev[0]=0.00999999978, EulerStdDev[1]=0.0199999996, EulerStdDev[2]=0.0299999993, Status=0xABCD, MagneticDeclination=0.5, MagneticInclination=0.25 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "600,EkfQuaternion (7),1,",
            "600,EkfQuaternion (7),0,",
            "600,EkfQuaternion (7),0,",
            "600,EkfQuaternion (7),0,",
            "600,EkfQuaternion (7),0.00999999978,rad",
            "600,EkfQuaternion (7),0.0199999996,rad",
            "600,EkfQuaternion (7),0.0299999993,rad",
            "600,EkfQuaternion (7),43981,",
            "600,EkfQuaternion (7),0.5,rad",
            "600,EkfQuaternion (7),0.25,rad",
            "",
        ]
    ),
    ["EkfNavigation"] = (
        "EkfNavigationLog { TimeStamp=700, Velocity[0]=1.5, Velocity[1]=-2.5, Velocity[2]=0.125, VelocityStdDev[0]=0.100000001, VelocityStdDev[1]=0.200000003, VelocityStdDev[2]=0.300000012, Position[0]=48.856614, Position[1]=2.3522219999999998, Position[2]=35.123456789012344, Undulation=44.5, PositionStdDev[0]=1, PositionStdDev[1]=2, PositionStdDev[2]=3, Status=0xFFFFFFFF }",
        [
            "Timestamp,Message ID,Value,Unit",
            "700,EkfNavigation (8),1.5,m/s",
            "700,EkfNavigation (8),-2.5,m/s",
            "700,EkfNavigation (8),0.125,m/s",
            "700,EkfNavigation (8),0.100000001,m/s",
            "700,EkfNavigation (8),0.200000003,m/s",
            "700,EkfNavigation (8),0.300000012,m/s",
            "700,EkfNavigation (8),48.856614,deg",
            "700,EkfNavigation (8),2.3522219999999998,deg",
            "700,EkfNavigation (8),35.123456789012344,m",
            "700,EkfNavigation (8),44.5,m",
            "700,EkfNavigation (8),1,m",
            "700,EkfNavigation (8),2,m",
            "700,EkfNavigation (8),3,m",
            "700,EkfNavigation (8),4294967295,",
            "",
        ]
    ),
    ["EkfVelocityBody"] = (
        "VectorAccuracyLog { TimeStamp=800, Status=0x80000001, Vector[0]=1, Vector[1]=2, Vector[2]=3, StandardDeviation[0]=0.100000001, StandardDeviation[1]=0.200000003, StandardDeviation[2]=0.300000012 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "800,EkfVelocityBody (54),2147483649,",
            "800,EkfVelocityBody (54),1,m/s",
            "800,EkfVelocityBody (54),2,m/s",
            "800,EkfVelocityBody (54),3,m/s",
            "800,EkfVelocityBody (54),0.100000001,m/s",
            "800,EkfVelocityBody (54),0.200000003,m/s",
            "800,EkfVelocityBody (54),0.300000012,m/s",
            "",
        ]
    ),
    ["EkfRotationAccelerationBody"] = (
        "EkfRotationAccelerationLog { TimeStamp=802, Status=0x3, Rate[0]=0.00999999978, Rate[1]=-0.0199999996, Rate[2]=0.0299999993, Acceleration[0]=0.5, Acceleration[1]=-9.81000042, Acceleration[2]=1 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "802,EkfRotationAccelerationBody (52),3,",
            "802,EkfRotationAccelerationBody (52),0.00999999978,rad/s",
            "802,EkfRotationAccelerationBody (52),-0.0199999996,rad/s",
            "802,EkfRotationAccelerationBody (52),0.0299999993,rad/s",
            "802,EkfRotationAccelerationBody (52),0.5,m/s²",
            "802,EkfRotationAccelerationBody (52),-9.81000042,m/s²",
            "802,EkfRotationAccelerationBody (52),1,m/s²",
            "",
        ]
    ),
    ["EkfRotationAccelerationNed"] = (
        "EkfRotationAccelerationLog { TimeStamp=801, Status=0x2, Rate[0]=4, Rate[1]=5, Rate[2]=6, Acceleration[0]=0.400000006, Acceleration[1]=0.5, Acceleration[2]=0.600000024 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "801,EkfRotationAccelerationNed (53),2,",
            "801,EkfRotationAccelerationNed (53),4,rad/s",
            "801,EkfRotationAccelerationNed (53),5,rad/s",
            "801,EkfRotationAccelerationNed (53),6,rad/s",
            "801,EkfRotationAccelerationNed (53),0.400000006,m/s²",
            "801,EkfRotationAccelerationNed (53),0.5,m/s²",
            "801,EkfRotationAccelerationNed (53),0.600000024,m/s²",
            "",
        ]
    ),
    ["AidingVector"] = (
        "AidingVectorLog { TimeStamp=900, Status=0x9, Vector[0]=1, Vector[1]=2, Vector[2]=3, StandardDeviation[0]=0.100000001, StandardDeviation[1]=0.200000003, StandardDeviation[2]=0.300000012 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "900,Velocity1 (58),9,",
            "900,Velocity1 (58),1,m/s",
            "900,Velocity1 (58),2,m/s",
            "900,Velocity1 (58),3,m/s",
            "900,Velocity1 (58),0.100000001,m/s",
            "900,Velocity1 (58),0.200000003,m/s",
            "900,Velocity1 (58),0.300000012,m/s",
            "",
        ]
    ),
    ["Depth"] = (
        "DepthLog { TimeStamp=42, Status=0x3, Pressure=101325.5, Depth=12.25 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "42,Depth (47),3,",
            "42,Depth (47),101325.5,Pa",
            "42,Depth (47),12.25,m",
            "",
        ]
    ),
    ["DvlBottomTrack"] = (
        "DvlLog { TimeStamp=1100, Status=0x10, Velocity[0]=0.5, Velocity[1]=0.600000024, Velocity[2]=0.699999988, VelocityQuality[0]=0.00999999978, VelocityQuality[1]=0.0199999996, VelocityQuality[2]=0.0299999993 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1100,DvlBottomTrack (29),16,",
            "1100,DvlBottomTrack (29),0.5,m/s",
            "1100,DvlBottomTrack (29),0.600000024,m/s",
            "1100,DvlBottomTrack (29),0.699999988,m/s",
            "1100,DvlBottomTrack (29),0.00999999978,m/s",
            "1100,DvlBottomTrack (29),0.0199999996,m/s",
            "1100,DvlBottomTrack (29),0.0299999993,m/s",
            "",
        ]
    ),
    ["DvlWaterTrack"] = (
        "DvlLog { TimeStamp=1101, Status=0x11, Velocity[0]=-0.5, Velocity[1]=-0.600000024, Velocity[2]=-0.699999988, VelocityQuality[0]=0.00999999978, VelocityQuality[1]=0.0199999996, VelocityQuality[2]=0.0299999993 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1101,DvlWaterTrack (30),17,",
            "1101,DvlWaterTrack (30),-0.5,m/s",
            "1101,DvlWaterTrack (30),-0.600000024,m/s",
            "1101,DvlWaterTrack (30),-0.699999988,m/s",
            "1101,DvlWaterTrack (30),0.00999999978,m/s",
            "1101,DvlWaterTrack (30),0.0199999996,m/s",
            "1101,DvlWaterTrack (30),0.0299999993,m/s",
            "",
        ]
    ),
    ["EventA"] = (
        "EventLog { TimeStamp=1200, Status=0xF, TimeOffset0=1, TimeOffset1=2, TimeOffset2=3, TimeOffset3=65535 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1200,EventA (24),15,",
            "1200,EventA (24),1,µs",
            "1200,EventA (24),2,µs",
            "1200,EventA (24),3,µs",
            "1200,EventA (24),65535,µs",
            "",
        ]
    ),
    ["EventOutB"] = (
        "EventLog { TimeStamp=1201, Status=0x0, TimeOffset0=0, TimeOffset1=0, TimeOffset2=0, TimeOffset3=0 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1201,EventOutB (46),0,",
            "1201,EventOutB (46),0,µs",
            "1201,EventOutB (46),0,µs",
            "1201,EventOutB (46),0,µs",
            "1201,EventOutB (46),0,µs",
            "",
        ]
    ),
    ["Mag"] = (
        "MagLog { TimeStamp=1300, Status=0x7, Magnetometers[0]=0.25, Magnetometers[1]=-0.5, Magnetometers[2]=48.5, Accelerometers[0]=0.100000001, Accelerometers[1]=-9.81000042, Accelerometers[2]=0 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1300,Mag (4),7,",
            "1300,Mag (4),0.25,a.u.",
            "1300,Mag (4),-0.5,a.u.",
            "1300,Mag (4),48.5,a.u.",
            "1300,Mag (4),0.100000001,m/s²",
            "1300,Mag (4),-9.81000042,m/s²",
            "1300,Mag (4),0,m/s²",
            "",
        ]
    ),
    ["Odometer"] = (
        "OdometerLog { TimeStamp=1400, Status=0x1, Velocity=1.25 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1400,OdometerVelocity (19),1,",
            "1400,OdometerVelocity (19),1.25,m/s",
            "",
        ]
    ),
    ["Gnss1Raw"] = (
        "RawDataLog { Data=0001ABFF }",
        ["Timestamp,Message ID,Value,Unit", ",Gnss1Raw (31),0001ABFF,hex", ""]
    ),
    ["RtcmRawEmpty"] = (
        "RawDataLog { Data= }",
        ["Timestamp,Message ID,Value,Unit", ",RtcmRaw (49),,hex", ""]
    ),
    ["Diagnostic"] = (
        "DiagnosticLog { TimeStamp=1500, Type=2, ErrorCode=7, Message=all good }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1500,Diagnostic (48),2,",
            "1500,Diagnostic (48),7,",
            "1500,Diagnostic (48),all good,",
            "",
        ]
    ),
    ["DiagnosticQuoted"] = (
        "DiagnosticLog { TimeStamp=1501, Type=3, ErrorCode=8, Message=a,b \"quoted\" c }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1501,Diagnostic (48),3,",
            "1501,Diagnostic (48),8,",
            "1501,Diagnostic (48),\"a,b \"\"quoted\"\" c\",",
            "",
        ]
    ),
    ["DiagnosticEmbeddedNul"] = (
        "DiagnosticLog { TimeStamp=1503, Type=1, ErrorCode=2, Message=ab }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1503,Diagnostic (48),1,",
            "1503,Diagnostic (48),2,",
            "1503,Diagnostic (48),ab,",
            "",
        ]
    ),
    ["DiagnosticNewline"] = (
        "DiagnosticLog { TimeStamp=1502, Type=3, ErrorCode=8, Message=line1\nline2 }",
        [
            "Timestamp,Message ID,Value,Unit",
            "1502,Diagnostic (48),3,",
            "1502,Diagnostic (48),8,",
            "1502,Diagnostic (48),\"line1",
            "line2\",",
            "",
        ]
    ),
    ["SessionInfo"] = (
        "SessionInfoLog { PageIndex=0, PageCount=2, Data=010203 }",
        [
            "Timestamp,Message ID,Value,Unit",
            ",SessionInfo (55),0,",
            ",SessionInfo (55),2,",
            ",SessionInfo (55),010203,hex",
            "",
        ]
    ),
    ["VibrationFft"] = (
        "SessionInfoLog { PageIndex=1, PageCount=2, Data=CAFE }",
        [
            "Timestamp,Message ID,Value,Unit",
            ",VibrationFft (59),1,",
            ",VibrationFft (59),2,",
            ",VibrationFft (59),CAFE,hex",
            "",
        ]
    ),
    ["UnknownIdInLogClass"] = (
        "-",
        ["Timestamp,Message ID,Value,Unit", ",0x00:0x64,010203,hex", ""]
    ),
    ["KnownIdUnparsed"] = ("-", ["Timestamp,Message ID,Value,Unit", ",UtcTime (2),0908,hex", ""]),
    ["UnknownClass"] = ("-", ["Timestamp,Message ID,Value,Unit", ",0x05:0x09,DEAD,hex", ""]),
    ["CommandClassDefinedId"] = ("-", ["Timestamp,Message ID,Value,Unit", ",0x10:0x03,10,hex", ""]),
};

// END MESSAGES
// BEGIN DECODER
string[] ExpectedDecoderLog =
[
    "InvalidCrc:ff5a0200040009095c09673433",
    "InvalidFrame:ff5a030002000707bc0c66",
    "InvalidFrame:ff5a0400ff0f",
    "ExtendedFrameOutOfSequence:1838b:0000000000000000:0000000000000000",
    "msg 0:1:010203",
    "msg 0:4:0404",
    "msg 0:5:05",
    "msg 0:6:0606",
];

// END DECODER
var tests = new (string Name, Action Test)[]
{
    ("C CRC parity", CrcParity),
    ("C frame parity", FrameParity),
    ("C IMU parser parity", ImuParity),
    ("C parser parity for every parsed log type", LogParity),
    ("fragmented stream", FragmentedStream),
    ("noise and CRC recovery", Recovery),
    ("extended payload", ExtendedPayload),
    ("human-readable messages", HumanReadable),
    ("CSV serialization", CsvSerialization),
    ("every message type text and CSV", EveryMessageType),
    ("CSV writes a malformed message as hex and continues", CsvMalformedMessage),
    ("identical payloads parse to equal records", RecordEquality),
    ("quaternion keeps W,X,Y,Z wire order", QuaternionOrder),
    ("decoder error sequence", DecoderErrorSequence),
    ("extended reassembly across chunk boundaries", ExtendedChunking),
    ("DecodeFailed handler may reset the decoder", HandlerReset),
};
var failed = 0;
foreach (var (name, test) in tests)
    try
    {
        test();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception e)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {name}: {e.Message}");
    }
Console.WriteLine($"{tests.Length - failed}/{tests.Length} tests passed");
return failed == 0 ? 0 : 1;

void CrcParity()
{
    var random = new Random(0x5b6e);
    foreach (var size in new[] { 0, 1, 2, 7, 31, 255, 4086 })
    {
        var bytes = new byte[size];
        random.NextBytes(bytes);
        Equal(C(oracle, "crc", Hex(bytes)), Crc16.Compute(bytes).ToString("x4"));
    }
}
void FrameParity()
{
    foreach (
        var payload in new[]
        {
            Array.Empty<byte>(),
            [1, 2, 3, 4, 5],
            Enumerable.Range(0, 255).Select(i => (byte)i).ToArray(),
        }
    )
        Equal(
            C(oracle, "frame", Hex(payload), "16", "42"),
            Hex(SbgFrameCodec.Encode(16, 42, payload))
        );
}
void ImuParity()
{
    var p = new byte[58];
    BinaryPrimitives.WriteUInt32LittleEndian(p, 123456);
    BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4), 0xa55a);
    for (var i = 0; i < 13; i++)
        BinaryPrimitives.WriteInt32LittleEndian(
            p.AsSpan(6 + i * 4),
            BitConverter.SingleToInt32Bits(i + 0.25f)
        );
    var log = (ImuLog)BinaryLogParser.Parse(0, (byte)BinaryLog.ImuData, p);
    var actual =
        $"{log.TimeStamp},{log.Status},{log.Accelerometers.X:G9},{log.Temperature:G9},{log.DeltaAngle.Z:G9}";
    Equal(C(oracle, "imu", Hex(p)), actual);
}
void LogParity()
{
    // (name, oracle mode, message ids, payload sizes). Sizes follow the upstream ReadFromStream
    // functions, including each optional trailing field present and absent.
    var fixedCases = new (string Name, string Mode, BinaryLog[] Ids, int[] Sizes)[]
    {
        ("Status", "status", [BinaryLog.Status], [27, 26, 22]),
        ("Imu", "imufull", [BinaryLog.ImuData], [58]),
        ("ImuShort", "imushort", [BinaryLog.ImuShort], [32]),
        ("Euler", "euler", [BinaryLog.EkfEuler], [40, 36, 32]),
        ("Quaternion", "quat", [BinaryLog.EkfQuaternion], [44, 40, 36]),
        ("Nav", "nav", [BinaryLog.EkfNavigation], [72]),
        ("VelocityBody", "velbody", [BinaryLog.EkfVelocityBody], [32]),
        (
            "RotAccel",
            "rotaccel",
            [BinaryLog.EkfRotationAccelerationBody, BinaryLog.EkfRotationAccelerationNed],
            [32]
        ),
        ("Velocity1", "velocity", [BinaryLog.Velocity1], [30]),
        ("Depth", "depth", [BinaryLog.Depth], [14]),
        ("Dvl", "dvl", [BinaryLog.DvlBottomTrack, BinaryLog.DvlWaterTrack], [30]),
        (
            "Event",
            "event",
            [
                BinaryLog.EventA,
                BinaryLog.EventB,
                BinaryLog.EventC,
                BinaryLog.EventD,
                BinaryLog.EventE,
                BinaryLog.EventOutA,
                BinaryLog.EventOutB,
            ],
            [14]
        ),
        ("Mag", "mag", [BinaryLog.Mag], [30]),
        ("Odometer", "odometer", [BinaryLog.OdometerVelocity], [10]),
    };
    var failures = new Dictionary<string, string>(); // first failure per case
    void Check(string label, string mode, BinaryLog id, byte[] payload)
    {
        var (exit, expected) = Oracle(mode, payload);
        string actual;
        try
        {
            actual = Fields(BinaryLogParser.Parse(0, (byte)id, payload));
        }
        catch (Exception e) when (e is EndOfStreamException or InvalidDataException)
        {
            if (exit != 0)
                return;
            failures.TryAdd(label, $"C# threw {e.GetType().Name}, oracle: {expected}");
            return;
        }
        if (exit != 0)
            failures.TryAdd(label, $"oracle rejected the payload but C# returned: {actual}");
        else if (NormalizeOracle(expected) != actual)
            failures.TryAdd(label, $"oracle {NormalizeOracle(expected)} != C# {actual}");
    }
    foreach (var (name, mode, ids, sizes) in fixedCases)
    foreach (var id in ids)
    {
        foreach (var size in sizes)
        foreach (var payload in RandomPayloads(size, name.Length * 31 + size))
            Check($"{name} {id} size {size}", mode, id, payload.Bytes);
        // One byte short of the smallest valid layout is rejected by both.
        Check($"{name} {id} truncated", mode, id, RandomBytes(new Random(3), sizes.Min() - 1));
    }
    var random = new Random(0xd1a6);
    for (var trial = 0; trial < 24; trial++)
    {
        var text = new byte[random.Next(0, 40)];
        for (var i = 0; i < text.Length; i++)
            text[i] = (byte)random.Next(0x20, 0x7f);
        // trial 0..7 plain, 8..15 trailing NULs, 16..23 an embedded NUL then more text
        if (trial >= 8 && trial < 16)
            text = [.. text, 0, 0];
        else if (trial >= 16 && text.Length > 1)
            text[random.Next(text.Length)] = 0;
        var header = new byte[6];
        random.NextBytes(header);
        Check($"Diagnostic trial {trial}", "diag", BinaryLog.Diagnostic, [.. header, .. text]);
    }
    Check(
        "Diagnostic embedded NUL",
        "diag",
        BinaryLog.Diagnostic,
        [1, 0, 0, 0, 2, 3, .. "ab\0cd"u8]
    );
    Check("Diagnostic empty message", "diag", BinaryLog.Diagnostic, [1, 0, 0, 0, 2, 3]);
    foreach (
        var (mode, id, maxSize) in new[]
        {
            ("session", BinaryLog.SessionInfo, 256),
            ("vibfft", BinaryLog.VibrationFft, 64),
        }
    )
        for (var trial = 0; trial < 14; trial++)
        {
            var count = random.Next(1, 10);
            var index = trial == 11 ? count : random.Next(count); // trial 11: index out of range
            // trial 12: exactly the upstream buffer size; trial 13: one byte over, which upstream rejects
            var size = trial switch
            {
                12 => maxSize,
                13 => maxSize + 1,
                _ => random.Next(0, maxSize + 1),
            };
            var data = RandomBytes(random, size);
            byte[] page =
            [
                .. BitConverter.GetBytes((ushort)index),
                .. BitConverter.GetBytes((ushort)count),
                .. BitConverter.GetBytes((ushort)size),
                .. data,
            ];
            Check($"{id} trial {trial}", mode, id, page);
        }
    if (failures.Count > 0)
        throw new Exception(
            $"{failures.Count} parity failures{Environment.NewLine}"
                + string.Join(Environment.NewLine, failures.Select(f => $"{f.Key}: {f.Value}"))
        );
}
IEnumerable<(string Label, byte[] Bytes)> RandomPayloads(int size, int salt)
{
    var special = new uint[]
    {
        0x80000000,
        0x7fc00000,
        0xffc00000,
        0x7f800000,
        0xff800000,
        0x00000001,
        BitConverter.SingleToUInt32Bits(1.5f),
    };
    for (var seed = 1; seed <= 9; seed++)
    {
        var random = new Random(unchecked(seed * 7919 + salt));
        var bytes = RandomBytes(random, size);
        // seeds 7..9 overwrite a few words with -0, NaN, infinity and denormals
        if (seed >= 7)
            for (var i = 0; i < 6; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(
                    bytes.AsSpan(random.Next(0, size - 3)),
                    special[random.Next(special.Length)]
                );
        yield return ($"seed {seed}", bytes);
    }
}
(int Exit, string Output) Oracle(string mode, byte[] payload)
{
    var info = new ProcessStartInfo(oraclePath)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    info.ArgumentList.Add(mode);
    info.ArgumentList.Add(Hex(payload));
    var p = Process.Start(info)!;
    var output = p.StandardOutput.ReadToEnd().TrimEnd('\n');
    p.StandardError.ReadToEnd();
    p.WaitForExit();
    return (p.ExitCode, output);
}

// C prints nan, -nan, inf and -inf; .NET prints NaN, Infinity and -Infinity.
static string NormalizeOracle(string line) =>
    string.Join(
        ',',
        line.Split(',')
            .Select(token =>
                token.TrimStart('-') switch
                {
                    "nan" => "NaN",
                    "inf" => token[0] == '-' ? "-Infinity" : "Infinity",
                    _ => token,
                }
            )
    );

/// <summary>Flattens a parsed record into comma-separated fields in declaration order.</summary>
static string Fields(object parsed) =>
    string.Join(',', parsed.GetType().GetProperties().SelectMany(p => Flatten(p.GetValue(parsed))));
static string[] Flatten(object? value) =>
    value switch
    {
        float f => [F(f)],
        double d => [D(d)],
        Vector3 v => [F(v.X), F(v.Y), F(v.Z)],
        Quaternion q => [F(q.W), F(q.X), F(q.Y), F(q.Z)],
        Int32Vector3 v => [$"{v.X}", $"{v.Y}", $"{v.Z}"],
        GeoPosition g => [D(g.Latitude), D(g.Longitude), D(g.Altitude)],
        byte[] b => [Hex(b)],
        _ => [Convert.ToString(value, CultureInfo.InvariantCulture)!],
    };
static string D(double d) => d.ToString("G17", CultureInfo.InvariantCulture).Replace('E', 'e');
static byte[] RandomBytes(Random random, int count)
{
    var bytes = new byte[count];
    random.NextBytes(bytes);
    return bytes;
}
static string F(float f) => f.ToString("G9", CultureInfo.InvariantCulture).Replace('E', 'e');
void FragmentedStream()
{
    var frame = SbgFrameCodec.Encode(0, 6, [1, 2, 3]);
    var d = new SbgStreamDecoder();
    var all = new List<SbgMessage>();
    foreach (var b in frame)
        all.AddRange(d.Append([b]));
    Equal(1, all.Count);
    Equal("010203", Hex(all[0].Payload.Span));
}
void Recovery()
{
    var bad = SbgFrameCodec.Encode(0, 1, [9]);
    bad[^2] ^= 1;
    var good = SbgFrameCodec.Encode(0, 2, [8, 7]);
    var input = new byte[] { 3, 4, 5 }
        .Concat(bad)
        .Concat(good)
        .ToArray();
    var d = new SbgStreamDecoder();
    var errors = 0;
    d.DecodeFailed += (_, _) => errors++;
    var messages = d.Append(input);
    Equal(1, messages.Count);
    Equal(2, messages[0].MessageId);
    Equal(1, errors);
}
void ExtendedPayload()
{
    var payload = Enumerable.Range(0, 10000).Select(i => (byte)(i * 17)).ToArray();
    var frames = SbgFrameCodec.EncodeMessage(1, 55, payload, 7);
    Equal(3, frames.Count);
    var d = new SbgStreamDecoder();
    var messages = new List<SbgMessage>();
    foreach (var f in frames)
        messages.AddRange(d.Append(f));
    Equal(1, messages.Count);
    Equal(Hex(payload), Hex(messages[0].Payload.Span));
}
void HumanReadable()
{
    var log = new DepthLog(42, 3, 101325.5f, 12.25f);
    Equal(
        "DepthLog { TimeStamp=42, Status=0x3, Pressure=101325.5, Depth=12.25 }",
        log.ToUserReadableString()
    );
    Equal(log.ToUserReadableString(), log.ToString());
}
void CsvSerialization()
{
    var payload = new byte[14];
    BinaryPrimitives.WriteUInt32LittleEndian(payload, 42);
    BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4), 3);
    BinaryPrimitives.WriteInt32LittleEndian(
        payload.AsSpan(6),
        BitConverter.SingleToInt32Bits(101325.5f)
    );
    BinaryPrimitives.WriteInt32LittleEndian(
        payload.AsSpan(10),
        BitConverter.SingleToInt32Bits(12.25f)
    );
    var csv = CsvMessageSerializer.Serialize([new SbgMessage(0, (byte)BinaryLog.Depth, payload)]);
    var expected = string.Join(
        Environment.NewLine,
        "Timestamp,Message ID,Value,Unit",
        "42,Depth (47),3,",
        "42,Depth (47),101325.5,Pa",
        "42,Depth (47),12.25,m",
        ""
    );
    Equal(expected, csv);
}
static byte[] Payload(params object[] fields)
{
    var bytes = new List<byte>();
    foreach (var field in fields)
        switch (field)
        {
            case byte v:
                bytes.Add(v);
                break;
            case ushort v:
                bytes.AddRange(BitConverter.GetBytes(v));
                break;
            case short v:
                bytes.AddRange(BitConverter.GetBytes(v));
                break;
            case uint v:
                bytes.AddRange(BitConverter.GetBytes(v));
                break;
            case int v:
                bytes.AddRange(BitConverter.GetBytes(v));
                break;
            case float v:
                bytes.AddRange(BitConverter.GetBytes(v));
                break;
            case double v:
                bytes.AddRange(BitConverter.GetBytes(v));
                break;
            case byte[] v:
                bytes.AddRange(v);
                break;
            case string v:
                bytes.AddRange(System.Text.Encoding.UTF8.GetBytes(v));
                break;
            default:
                throw new ArgumentException(field.GetType().Name);
        }
    return [.. bytes];
}
static (string Name, byte Class, byte Id, byte[] Payload)[] MessageCases() =>
    [
        (
            "Status",
            0,
            1,
            Payload(
                1000u,
                (ushort)0x1234,
                (ushort)0xBEEF,
                0xDEADBEEFu,
                7u,
                0u,
                (ushort)0xFFFF,
                3600u,
                (byte)42
            )
        ),
        ("StatusShort", 1, 1, Payload(5u, (ushort)1, (ushort)2, 3u, 4u, 5u, (ushort)6)),
        (
            "Imu",
            0,
            3,
            Payload(
                123456u,
                (ushort)0xA55A,
                0.1f,
                -1.5f,
                9.81f,
                1e20f,
                -1e-7f,
                3.14159274f,
                25.5f,
                0.001f,
                0.002f,
                0.003f,
                -0.004f,
                0f,
                1f / 3f
            )
        ),
        (
            "ImuNaN",
            0,
            3,
            Payload(
                1u,
                (ushort)0,
                float.NaN,
                float.PositiveInfinity,
                float.NegativeInfinity,
                -0f,
                1f,
                2f,
                3f,
                4f,
                5f,
                6f,
                7f,
                8f,
                9f
            )
        ),
        (
            "ImuShort",
            0,
            44,
            Payload(77u, (ushort)0x00FF, 1, -2, 3, -2147483648, 2147483647, 0, (short)9370)
        ),
        (
            "EkfEuler",
            0,
            6,
            Payload(500u, 0.1f, -0.2f, 3.0f, 0.01f, 0.02f, 0.03f, 0x30000000u, 0.0123f, 1.0472f)
        ),
        ("EkfEulerShort", 0, 6, Payload(501u, 0.1f, -0.2f, 3.0f, 0.01f, 0.02f, 0.03f, 0x1u)),
        // A lone trailing float is not a declination/inclination pair: both stay NaN.
        (
            "EkfEulerOneExtraFloat",
            0,
            6,
            Payload(502u, 0.1f, -0.2f, 3.0f, 0.01f, 0.02f, 0.03f, 0x1u, 0.5f)
        ),
        (
            "EkfQuaternion",
            0,
            7,
            Payload(600u, 1f, 0f, 0f, 0f, 0.01f, 0.02f, 0.03f, 0xABCDu, 0.5f, 0.25f)
        ),
        (
            "EkfNavigation",
            0,
            8,
            Payload(
                700u,
                1.5f,
                -2.5f,
                0.125f,
                0.1f,
                0.2f,
                0.3f,
                48.856614,
                2.352222,
                35.123456789012345,
                44.5f,
                1f,
                2f,
                3f,
                0xFFFFFFFFu
            )
        ),
        ("EkfVelocityBody", 0, 54, Payload(800u, 0x80000001u, 1f, 2f, 3f, 0.1f, 0.2f, 0.3f)),
        (
            "EkfRotationAccelerationBody",
            0,
            52,
            Payload(802u, 3u, 0.01f, -0.02f, 0.03f, 0.5f, -9.81f, 1f)
        ),
        ("EkfRotationAccelerationNed", 0, 53, Payload(801u, 2u, 4f, 5f, 6f, 0.4f, 0.5f, 0.6f)),
        ("AidingVector", 0, 58, Payload(900u, (ushort)9, 1f, 2f, 3f, 0.1f, 0.2f, 0.3f)),
        ("Depth", 0, 47, Payload(42u, (ushort)3, 101325.5f, 12.25f)),
        (
            "DvlBottomTrack",
            0,
            29,
            Payload(1100u, (ushort)0x10, 0.5f, 0.6f, 0.7f, 0.01f, 0.02f, 0.03f)
        ),
        (
            "DvlWaterTrack",
            0,
            30,
            Payload(1101u, (ushort)0x11, -0.5f, -0.6f, -0.7f, 0.01f, 0.02f, 0.03f)
        ),
        (
            "EventA",
            0,
            24,
            Payload(1200u, (ushort)0xF, (ushort)1, (ushort)2, (ushort)3, (ushort)65535)
        ),
        ("EventOutB", 0, 46, Payload(1201u, (ushort)0, (ushort)0, (ushort)0, (ushort)0, (ushort)0)),
        ("Mag", 0, 4, Payload(1300u, (ushort)0x7, 0.25f, -0.5f, 48.5f, 0.1f, -9.81f, 0f)),
        ("Odometer", 0, 19, Payload(1400u, (ushort)1, 1.25f)),
        ("Gnss1Raw", 0, 31, Payload(new byte[] { 0, 1, 0xAB, 0xFF })),
        ("RtcmRawEmpty", 0, 49, Payload(Array.Empty<byte>())),
        ("Diagnostic", 0, 48, Payload(1500u, (byte)2, (byte)7, "all good")),
        (
            "DiagnosticQuoted",
            0,
            48,
            Payload(1501u, (byte)3, (byte)8, "a,b \"quoted\" c", (byte)0, (byte)0)
        ),
        ("DiagnosticEmbeddedNul", 0, 48, Payload(1503u, (byte)1, (byte)2, "ab\0cd")),
        ("DiagnosticNewline", 0, 48, Payload(1502u, (byte)3, (byte)8, "line1\nline2")),
        ("SessionInfo", 0, 55, Payload((ushort)0, (ushort)2, (ushort)3, new byte[] { 1, 2, 3 })),
        (
            "VibrationFft",
            1,
            59,
            Payload((ushort)1, (ushort)2, (ushort)2, new byte[] { 0xCA, 0xFE })
        ),
        ("UnknownIdInLogClass", 0, 100, Payload(new byte[] { 1, 2, 3 })),
        ("KnownIdUnparsed", 0, 2, Payload(new byte[] { 9, 8 })),
        ("UnknownClass", 5, 9, Payload(new byte[] { 0xDE, 0xAD })),
        ("CommandClassDefinedId", 0x10, 3, Payload(new byte[] { 0x10 })),
    ];
void RecordEquality()
{
    foreach (var name in new[] { "Imu", "EkfNavigation", "Mag", "ImuShort", "EkfQuaternion" })
    {
        var (_, cls, id, payload) = MessageCases().Single(c => c.Name == name);
        var first = BinaryLogParser.Parse(cls, id, payload);
        var second = BinaryLogParser.Parse(cls, id, payload);
        if (!first.Equals(second))
            throw new Exception($"{name} records parsed from the same payload are not equal");
        Equal(first.GetHashCode(), second.GetHashCode());
    }
}
void QuaternionOrder()
{
    var payload = Payload(1u, 0.1f, 0.2f, 0.3f, 0.4f, 0f, 0f, 0f, 0u);
    var log = (EkfQuaternionLog)BinaryLogParser.Parse(0, (byte)BinaryLog.EkfQuaternion, payload);
    Equal(0.1f, log.Quaternion.W);
    Equal(0.2f, log.Quaternion.X);
    Equal(0.3f, log.Quaternion.Y);
    Equal(0.4f, log.Quaternion.Z);
    var text = log.ToString();
    if (
        !text.Contains(
            "Quaternion[0]=0.100000001, Quaternion[1]=0.200000003, Quaternion[2]=0.300000012, Quaternion[3]=0.400000006"
        )
    )
        throw new Exception(text);
    var csv = CsvLines(
        CsvMessageSerializer.Serialize([new SbgMessage(0, (byte)BinaryLog.EkfQuaternion, payload)])
    );
    Equal(
        "1,EkfQuaternion (7),0.100000001,|1,EkfQuaternion (7),0.200000003,|1,EkfQuaternion (7),0.300000012,|1,EkfQuaternion (7),0.400000006,",
        string.Join("|", csv.Skip(1).Take(4))
    );
}
static string Lit(string s) =>
    "\""
    + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r")
    + "\"";
static string[] CsvLines(string csv) => csv.Split(Environment.NewLine);
void EveryMessageType()
{
    foreach (var (name, cls, id, payload) in MessageCases())
    {
        var parsed = BinaryLogParser.Parse(cls, id, payload);
        var text = parsed is IBinaryMessage m ? m.ToString()! : "-";
        var csv = CsvLines(CsvMessageSerializer.Serialize([new SbgMessage(cls, id, payload)]));
        if (parsed is IBinaryMessage m2)
            Equal(m2.ToString()!, m2.ToUserReadableString());
        if (capture)
        {
            Console.WriteLine(
                $"        [{Lit(name)}] = ({Lit(text)}, [{string.Join(", ", csv.Select(Lit))}]),"
            );
            continue;
        }
        var (expectedText, expectedCsv) = ExpectedMessages[name];
        Equal(expectedText, text);
        Equal(string.Join("|", expectedCsv), string.Join("|", csv));
        var noHeader = CsvLines(
            CsvMessageSerializer.Serialize([new SbgMessage(cls, id, payload)], includeHeader: false)
        );
        Equal(string.Join("|", expectedCsv.Skip(1)), string.Join("|", noHeader));
        var writer = new StringWriter();
        CsvMessageSerializer.Write(writer, [new SbgMessage(cls, id, payload)]);
        Equal(string.Join("|", expectedCsv), string.Join("|", CsvLines(writer.ToString())));
    }
}
void CsvMalformedMessage()
{
    var good = Payload(1400u, (ushort)1, 1.25f);
    var truncated = Payload(77u, (ushort)1, 1, 2, 3); // an ImuShort cut off after DeltaVelocity[2]
    var badPage = Payload((ushort)5, (ushort)2, (ushort)0); // page index >= page count
    var csv = CsvLines(
        CsvMessageSerializer.Serialize([
            new SbgMessage(0, (byte)BinaryLog.OdometerVelocity, good),
            new SbgMessage(0, (byte)BinaryLog.ImuShort, truncated),
            new SbgMessage(0, (byte)BinaryLog.SessionInfo, badPage),
            new SbgMessage(0, (byte)BinaryLog.OdometerVelocity, good),
        ])
    );
    Equal(
        string.Join(
            "|",
            "Timestamp,Message ID,Value,Unit",
            "1400,OdometerVelocity (19),1,",
            "1400,OdometerVelocity (19),1.25,m/s",
            $",ImuShort (44),{Convert.ToHexString(truncated)},hex",
            $",SessionInfo (55),{Convert.ToHexString(badPage)},hex",
            "1400,OdometerVelocity (19),1,",
            "1400,OdometerVelocity (19),1.25,m/s",
            ""
        ),
        string.Join("|", csv)
    );
}
static byte[] Frame(byte cls, byte id, byte[] payload) => SbgFrameCodec.Encode(cls, id, payload);
static byte[] Corrupt(byte[] frame, int index)
{
    var copy = (byte[])frame.Clone();
    copy[index] ^= 0x55;
    return copy;
}
static byte[] Join(byte[][] parts) => [.. parts.SelectMany(p => p)];
static (byte[] Stream, int[] Splits) ErrorStream()
{
    var good1 = Frame(0, 1, [1, 2, 3]);
    var badCrc = Corrupt(Frame(0, 2, [9, 9, 9, 9]), 8);
    var badEtx = Corrupt(Frame(0, 3, [7, 7]), 6 + 2 + 2);
    var oversize = new byte[] { 0xFF, 0x5A, 4, 0, 0xFF, 0x0F, 1, 2, 3 };
    var good2 = Frame(0, 4, [4, 4]);
    var extended = SbgFrameCodec.EncodeMessage(1, 55, new byte[10000], 7);
    var outOfSequence = Join([extended[0], extended[2]]);
    var good3 = Frame(0, 5, [5]);
    var lone = new byte[] { 0xFF };
    var tail = Frame(0, 6, [6, 6]);
    var stream = Join([
        [3, 4, 5],
        good1,
        badCrc,
        badEtx,
        oversize,
        good2,
        [0x01, 0xFF],
        outOfSequence,
        good3,
        [0xAA],
        lone,
        tail,
    ]);
    return (stream, []);
}
List<string> RunErrorStream(int chunk)
{
    var (stream, _) = ErrorStream();
    var log = new List<string>();
    var received = new List<string>();
    var d = new SbgStreamDecoder();
    d.DecodeFailed += (_, e) =>
        log.Add(
            e.Candidate.Length <= 64
                ? $"{e.Error}:{Hex(e.Candidate.Span)}"
                : $"{e.Error}:{e.Candidate.Length}b:{Hex(e.Candidate.Span[..8])}:{Hex(e.Candidate.Span[^8..])}"
        );
    for (var i = 0; i < stream.Length; i += chunk)
        foreach (var m in d.Append(stream.AsSpan(i, Math.Min(chunk, stream.Length - i))))
            received.Add($"msg {m.MessageClass}:{m.MessageId}:{Hex(m.Payload.Span)}");
    return [.. log, .. received];
}
void DecoderErrorSequence()
{
    var all = RunErrorStream(int.MaxValue);
    if (capture)
    {
        foreach (var line in all)
            Console.WriteLine($"        {Lit(line)},");
        return;
    }
    Equal(string.Join("\n", ExpectedDecoderLog), string.Join("\n", all));
    foreach (var chunk in new[] { 1, 2, 3, 5, 7, 64, 4096 })
        Equal(string.Join("\n", ExpectedDecoderLog), string.Join("\n", RunErrorStream(chunk)));
    // A lone trailing 0xFF is retained across Append calls and completes a frame.
    var frame = Frame(0, 9, [1]);
    var d = new SbgStreamDecoder();
    var events = 0;
    d.DecodeFailed += (_, _) => events++;
    Equal(0, d.Append([0x10, 0x20, 0xFF]).Count);
    var messages = d.Append(frame.AsSpan(1));
    Equal(1, messages.Count);
    Equal(9, messages[0].MessageId);
    Equal(0, events);
    // Reset drops retained bytes and any transfer in progress.
    d.Append([0xFF]);
    d.Reset();
    Equal(0, d.Append(frame.AsSpan(1)).Count);
}
void ExtendedChunking()
{
    var random = new Random(11);
    var payload = new byte[9000];
    random.NextBytes(payload);
    var frames = SbgFrameCodec.EncodeMessage(1, 55, payload, 3);
    var stream = Join([
        [0, 1, 2],
        Frame(0, 1, [1]),
        .. frames,
        Frame(0, 2, [2, 2]),
    ]);
    foreach (var chunk in new[] { 1, 2, 3, 6, 9, 10, 11, 100, 4095, 4096, 4097, 100000 })
    {
        var d = new SbgStreamDecoder();
        var messages = new List<SbgMessage>();
        for (var i = 0; i < stream.Length; i += chunk)
            messages.AddRange(d.Append(stream.AsSpan(i, Math.Min(chunk, stream.Length - i))));
        Equal(3, messages.Count);
        Equal(1, messages[0].MessageId);
        Equal(Hex(payload), Hex(messages[1].Payload.Span));
        Equal(55, messages[1].MessageId);
        Equal(1, messages[1].MessageClass);
        Equal(2, messages[2].MessageId);
    }
    var rnd = new Random(5);
    for (var trial = 0; trial < 50; trial++)
    {
        var d = new SbgStreamDecoder();
        var messages = new List<SbgMessage>();
        for (var i = 0; i < stream.Length; )
        {
            var n = Math.Min(rnd.Next(1, 5000), stream.Length - i);
            messages.AddRange(d.Append(stream.AsSpan(i, n)));
            i += n;
        }
        Equal(3, messages.Count);
        Equal(Hex(payload), Hex(messages[1].Payload.Span));
    }
}
void HandlerReset()
{
    var good = Frame(0, 1, [1, 2, 3]);
    var badCrc = Frame(0, 2, [4]);
    badCrc[^3] ^= 0xff;
    var cases = new[]
    {
        Join([badCrc, good]),
        Join([ExtendedClass(Frame(0, 3, [0, 0])), good]), // shorter than its extended header
        Join([ExtendedClass(Frame(0, 3, [0, 1, 0, 2, 0])), good]), // page 1 with no page 0
    };
    foreach (var stream in cases)
    {
        var d = new SbgStreamDecoder();
        var failures = 0;
        d.DecodeFailed += (_, _) =>
        {
            failures++;
            d.Reset();
        };
        Equal(0, d.Append(stream).Count);
        Equal(1, failures);
        Equal(1, d.Append(good).Count);
    }

    static byte[] ExtendedClass(byte[] frame)
    {
        frame[3] |= 0x80;
        BinaryPrimitives.WriteUInt16LittleEndian(
            frame.AsSpan(frame.Length - 3),
            Crc16.Compute(frame.AsSpan(2, frame.Length - 5))
        );
        return frame;
    }
}

static string C(string exe, params string[] arguments)
{
    var info = new ProcessStartInfo(exe)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (var argument in arguments)
        info.ArgumentList.Add(argument);
    var p = Process.Start(info)!;
    var output = p.StandardOutput.ReadToEnd().Trim();
    var error = p.StandardError.ReadToEnd();
    p.WaitForExit();
    if (p.ExitCode != 0)
        throw new Exception($"C oracle exited {p.ExitCode}: {error}");
    return output;
}
static string Hex(ReadOnlySpan<byte> b) => Convert.ToHexString(b).ToLowerInvariant();
static void Equal<T>(T expected, T actual)
    where T : notnull
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"expected {expected}, got {actual}");
}
