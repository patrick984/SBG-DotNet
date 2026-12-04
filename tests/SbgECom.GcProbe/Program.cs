using System.Diagnostics;
using SbgECom.BinaryMessages;
using SbgECom.Protocol;

// Allocation probe. Run with: dotnet run -c Release --project tests/SbgECom.GcProbe
// Allocated bytes are deterministic; times are the median of 5 runs and vary by machine.

var imuPayload = new byte[58];
new Random(1).NextBytes(imuPayload);
var frame = SbgFrameCodec.Encode(0x00, 3, imuPayload);

byte[] Repeat(byte[] item, int n)
{
    var chunk = new byte[n * item.Length];
    for (var i = 0; i < n; i++)
        item.CopyTo(chunk, i * item.Length);
    return chunk;
}

void Report(string name, int units, string unit, Action action)
{
    action();
    var times = new double[5];
    long bytes = 0;
    int gen0 = 0;
    for (var run = 0; run < times.Length; run++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var collections = GC.CollectionCount(0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var stopwatch = Stopwatch.StartNew();
        action();
        times[run] = stopwatch.Elapsed.TotalMilliseconds;
        bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        gen0 = GC.CollectionCount(0) - collections;
    }
    Array.Sort(times);
    Console.WriteLine(
        $"{name, -44} {bytes / (double)units, 10:F0} B/{unit, -7} {times[2], 9:F1} ms  gen0={gen0}"
    );
}

const int Count = 16000;
var imuChunk = Repeat(frame, Count);
foreach (var n in new[] { 1000, 4000, Count })
{
    var chunk = Repeat(frame, n);
    Report(
        $"decode {n} frames in one Append",
        n,
        "frame",
        () =>
        {
            if (new SbgStreamDecoder().Append(chunk).Count != n)
                throw new InvalidOperationException("decode count");
        }
    );
}

var streaming = new SbgStreamDecoder();
Report(
    $"decode {Count} frames, one Append each",
    Count,
    "frame",
    () =>
    {
        for (var i = 0; i < Count; i++)
            streaming.Append(frame);
    }
);

var noise = new byte[65536];
for (var i = 0; i + 6 <= noise.Length; i += 6)
{
    noise[i] = SbgFrameCodec.Sync1;
    noise[i + 1] = SbgFrameCodec.Sync2;
    noise[i + 5] = 0x0f; // claims a 3840-byte payload
}
Report("decode 64 KiB of false-sync noise", 1, "run", () => new SbgStreamDecoder().Append(noise));

var largePayload = new byte[100_000];
new Random(2).NextBytes(largePayload);
var extendedStream = SbgFrameCodec
    .EncodeMessage(0x00, 0x30, largePayload)
    .SelectMany(f => f)
    .ToArray();
Report(
    "decode 100 KB extended transfer",
    1,
    "run",
    () =>
    {
        if (new SbgStreamDecoder().Append(extendedStream).Count != 1)
            throw new InvalidOperationException("extended count");
    }
);

var messages = new SbgStreamDecoder().Append(imuChunk);
Report(
    $"parse {Count} ImuData",
    Count,
    "msg",
    () =>
    {
        foreach (var m in messages)
            BinaryLogParser.Parse(m.MessageClass, m.MessageId, m.Payload.Span);
    }
);

Report(
    $"csv {Count} ImuData to TextWriter.Null",
    Count,
    "msg",
    () => CsvMessageSerializer.Write(TextWriter.Null, messages)
);

var parsed = messages
    .Select(m => BinaryLogParser.Parse(m.MessageClass, m.MessageId, m.Payload.Span))
    .ToArray();
Report(
    $"ToString {Count} ImuLog",
    Count,
    "msg",
    () =>
    {
        foreach (var p in parsed)
            _ = p.ToString();
    }
);
