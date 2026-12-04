using System.Buffers.Binary;

namespace SbgECom.Protocol;

/// <summary>Incremental, noise-tolerant decoder with transparent extended-frame reassembly.</summary>
public sealed class SbgStreamDecoder
{
    private const int HeaderSize = 6;
    private const int FrameOverhead = 9;
    private const int InitialCapacity = 512;

    private static ReadOnlySpan<byte> SyncBytes => [SbgFrameCodec.Sync1, SbgFrameCodec.Sync2];

    // Live bytes are _buffer[_start.._end].
    private byte[] _buffer = [];
    private int _start;
    private int _end;
    private LargeTransfer? _transfer;

    public event EventHandler<DecodeErrorEventArgs>? DecodeFailed;

    public IReadOnlyList<SbgMessage> Append(ReadOnlySpan<byte> data)
    {
        if (!data.IsEmpty)
        {
            Reserve(data.Length);
            data.CopyTo(_buffer.AsSpan(_end));
            _end += data.Length;
        }
        List<SbgMessage>? messages = null;
        while (TryTakeFrame(out var message))
            if (message is not null)
                (messages ??= []).Add(message);
        return messages ?? (IReadOnlyList<SbgMessage>)[];
    }

    public void Reset()
    {
        _start = 0;
        _end = 0;
        _transfer = null;
    }

    private void Reserve(int count)
    {
        if (_buffer.Length - _end >= count)
            return;
        var live = _end - _start;
        if (live + count <= _buffer.Length)
        {
            Buffer.BlockCopy(_buffer, _start, _buffer, 0, live);
        }
        else
        {
            var capacity = Math.Max(_buffer.Length, InitialCapacity);
            while (capacity < live + count)
                capacity *= 2;
            var grown = new byte[capacity];
            Buffer.BlockCopy(_buffer, _start, grown, 0, live);
            _buffer = grown;
        }
        _start = 0;
        _end = live;
    }

    /// <summary>Consumes one frame or noise run. Returns false once more bytes are needed.</summary>
    private bool TryTakeFrame(out SbgMessage? message)
    {
        message = null;
        var live = _buffer.AsSpan(_start, _end - _start);
        var sync = live.IndexOf(SyncBytes);
        if (sync < 0)
        {
            // A trailing lone Sync1 may be the first half of a split sync pair.
            _start = !live.IsEmpty && live[^1] == SbgFrameCodec.Sync1 ? _end - 1 : _end;
            return false;
        }
        live = live[sync..];
        _start += sync;
        if (live.Length < HeaderSize)
            return false;
        var wirePayloadSize = live[4] | (live[5] << 8);
        if (wirePayloadSize > SbgFrameCodec.MaximumPayloadSize)
        {
            Fail(DecodeError.InvalidFrame, live[..HeaderSize]);
            return true;
        }
        var frameSize = wirePayloadSize + FrameOverhead;
        if (live.Length < frameSize)
            return false;
        var frame = live[..frameSize];
        if (frame[^1] != SbgFrameCodec.Etx)
        {
            Fail(DecodeError.InvalidFrame, frame);
            return true;
        }
        var expected = BinaryPrimitives.ReadUInt16LittleEndian(frame[(frameSize - 3)..]);
        if (expected != Crc16.Compute(frame.Slice(2, wirePayloadSize + 4)))
        {
            Fail(DecodeError.InvalidCrc, frame);
            return true;
        }
        // Advance before any handler runs so a handler may call Append or Reset.
        // The frame span stays valid: nothing below writes to the buffer before raising an event.
        _start += frameSize;
        var messageClass = frame[3];
        if ((messageClass & 0x80) == 0)
            message = new(
                messageClass,
                frame[2],
                frame.Slice(HeaderSize, wirePayloadSize).ToArray()
            );
        else
            message = TakeExtended(frame, wirePayloadSize);
        return true;
    }

    /// <summary>Handles a CRC-valid extended frame the caller has already consumed.</summary>
    private SbgMessage? TakeExtended(ReadOnlySpan<byte> frame, int wirePayloadSize)
    {
        if (wirePayloadSize < 5)
            return FailExtended(DecodeError.InvalidExtendedFrame, frame);
        var transferId = (byte)(frame[6] & 0x0f);
        var page = BinaryPrimitives.ReadUInt16LittleEndian(frame[7..]);
        var pages = BinaryPrimitives.ReadUInt16LittleEndian(frame[9..]);
        if (pages == 0 || page >= pages)
            return FailExtended(DecodeError.InvalidExtendedFrame, frame);
        var messageClass = (byte)(frame[3] & 0x7f);
        var messageId = frame[2];
        var payload = frame.Slice(11, wirePayloadSize - 5);
        if (page == 0)
            _transfer = new(messageClass, messageId, transferId, pages);
        if (
            _transfer is null
            || !_transfer.Matches(messageClass, messageId, transferId, pages)
            || page != _transfer.NextPage
        )
        {
            _transfer = null;
            return FailExtended(DecodeError.ExtendedFrameOutOfSequence, payload);
        }
        _transfer.Append(payload);
        if (_transfer.NextPage != _transfer.PageCount)
            return null;
        var message = new SbgMessage(messageClass, messageId, _transfer.TakePayload());
        _transfer = null;
        return message;
    }

    private SbgMessage? FailExtended(DecodeError error, ReadOnlySpan<byte> candidate)
    {
        if (DecodeFailed is { } handler)
            handler(this, new(error, candidate.ToArray()));
        return null;
    }

    /// <summary>Reports a failed candidate at the front of the buffer and skips its sync bytes.</summary>
    private void Fail(DecodeError error, ReadOnlySpan<byte> candidate)
    {
        var handler = DecodeFailed;
        var args = handler is null ? null : new DecodeErrorEventArgs(error, candidate.ToArray());
        _start += 2;
        handler?.Invoke(this, args!);
    }

    private sealed class LargeTransfer(
        byte messageClass,
        byte messageId,
        byte transferId,
        ushort pageCount
    )
    {
        private byte[] _data = [];
        private int _length;

        public ushort PageCount { get; } = pageCount;
        public ushort NextPage { get; private set; }

        public bool Matches(
            byte frameClass,
            byte frameId,
            byte frameTransferId,
            ushort framePages
        ) =>
            messageClass == frameClass
            && messageId == frameId
            && transferId == frameTransferId
            && PageCount == framePages;

        // Grows by doubling. The page count is attacker-controlled, so it never sizes the array.
        public void Append(ReadOnlySpan<byte> page)
        {
            if (_data.Length - _length < page.Length)
                Array.Resize(ref _data, Math.Max(_data.Length * 2, _length + page.Length));
            page.CopyTo(_data.AsSpan(_length));
            _length += page.Length;
            NextPage++;
        }

        public byte[] TakePayload() =>
            _length == _data.Length ? _data : _data.AsSpan(0, _length).ToArray();
    }
}
