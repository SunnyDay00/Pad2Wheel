using System.Buffers.Binary;
using System.IO;

namespace G7Pro.Extensions;

// MGY1 + the same 14-byte payload as GATT + little-endian CRC-16/CCITT-FALSE.
// Retain partial headers across reads and resync after a corrupt or truncated frame.
internal sealed class MatrixFramer
{
    private readonly byte[] buffer = new byte[20];
    private int count;

    internal static ushort Crc(ReadOnlySpan<byte> bytes)
    {
        ushort crc = 0xffff;
        foreach (var b in bytes)
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++)
                crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
        }
        return crc;
    }

    internal void Push(ReadOnlySpan<byte> bytes, Action<byte[]> receive)
    {
        foreach (var b in bytes)
        {
            buffer[count++] = b;
            if (count != buffer.Length) continue;
            if (buffer.AsSpan().StartsWith("MGY1"u8) &&
                Crc(buffer.AsSpan(4, 14)) == BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(18)))
            {
                count = 0;
                receive(buffer[4..18]);
                continue;
            }
            int skip = 1;
            while (skip < count && buffer[skip] != (byte)'M') skip++;
            buffer.AsSpan(skip).CopyTo(buffer);
            count -= skip;
        }
    }
}

internal sealed class MatrixSerial : IDisposable
{
    private CancellationTokenSource session;
    private Task worker = Task.CompletedTask;
    private volatile string port;
    internal string Port => port;
    internal bool Busy => !worker.IsCompleted;
    internal string Error { get; private set; }

    internal async Task Connect(string name, int axis, bool reverse)
    {
        if (Busy) throw new IOException("请先断开当前串口。");
        session?.Dispose();
        session = new CancellationTokenSource();
        var ct = session.Token;
        Error = null;
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        worker = Task.Run(async () =>
        {
            try
            {
                using var stream = WindowsPorts.OpenCom(name);
                using var close = ct.Register(stream.Dispose);
                var parser = new MatrixFramer();
                var bytes = new byte[512];
                long last = Environment.TickCount64;
                void Accept(byte[] frame)
                {
                    ct.ThrowIfCancellationRequested();
                    last = Environment.TickCount64;
                    MatrixHub.Receive(MatrixPath.Usb, frame, axis, reverse);
                    port = name;
                    first.TrySetResult();
                }
                while (!ct.IsCancellationRequested)
                {
                    int n = await stream.ReadAsync(bytes.AsMemory(), ct);
                    if (n > 0) parser.Push(bytes.AsSpan(0, n), Accept);
                    else await Task.Delay(3, ct);
                    if (Environment.TickCount64 - last > (port == null ? 3000 : 700))
                        throw new IOException(port == null ? "未收到 MGY1 数据，请检查端口和双路固件。" : "串口数据中断，请重连。");
                }
            }
            catch (Exception error)
            {
                if (!ct.IsCancellationRequested)
                {
                    Error = error.Message;
                    first.TrySetException(error);
                }
            }
            finally
            {
                port = null;
                MatrixHub.Disconnect(MatrixPath.Usb, "串口已断开");
                first.TrySetCanceled();
            }
        });
        try { await first.Task.WaitAsync(TimeSpan.FromSeconds(5), ct); }
        catch { await CloseAsync(); throw; }
    }

    internal async Task CloseAsync()
    {
        session?.Cancel();
        await worker;
    }

    public void Dispose() => session?.Cancel();
}
