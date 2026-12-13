using System.IO.Pipes;
using System.Text;
using System.Text.Json;

// Standalone example, no references to Pad2Wheel. Replace the console input
// with your hardware reader. Do not repeat a cached reading if your device dies!
if (args.Length != 2 || args[0].Length is < 1 or > 40 ||
    !args[0].All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
{
    Console.Error.WriteLine("Bridge <local-name> <descriptor.json>");
    return;
}
using var doc = JsonDocument.Parse(File.ReadAllText(args[1]));
var header = JsonSerializer.Serialize(doc.RootElement);
var state = new State(new double[doc.RootElement.GetProperty("Axes").GetArrayLength()],
    new int[doc.RootElement.GetProperty("Buttons").GetArrayLength()]);
using var stop = new CancellationTokenSource();
_ = Task.Run(() =>
{
    try
    {
        while (Console.ReadLine() is { } line)
        {
            if (line == "exit") return;
            var frame = JsonSerializer.Deserialize<State>(line);
            if (frame is { Axes:not null, Buttons:not null }) Volatile.Write(ref state, frame);
        }
    }
    finally { stop.Cancel(); }
});
while (!stop.IsCancellationRequested)
{
    bool stdout = args[0] == "stdout";
    using var pipe = stdout ? null : new NamedPipeServerStream("P2W." + args[0], PipeDirection.Out, 1,
        PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
    try
    {
        if (!stdout) await pipe.WaitForConnectionAsync(stop.Token);
        using var writer = new StreamWriter(pipe ?? Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        await writer.WriteLineAsync(header);
        long seq = 0;
        while (!stop.IsCancellationRequested)
        {
            var s = Volatile.Read(ref state);
            await writer.WriteLineAsync(JsonSerializer.Serialize(new { Seq = ++seq, s.Axes, s.Buttons }));
            await Task.Delay(16, stop.Token);
        }
    }
    catch (IOException) { if (stdout) break; }
    catch (OperationCanceledException) { break; }
}
record State(double[] Axes, int[] Buttons);
