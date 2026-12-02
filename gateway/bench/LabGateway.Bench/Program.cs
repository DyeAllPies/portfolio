// Throughput of the gateway's C# parser on the sample message, on the same
// workload as c-parser/bench.c: parse, then read MSH-10, PID-3.1, and
// OBX-3.1 and OBX-5 of every OBX. Usage: bench [sample] [iterations]
using System.Diagnostics;
using LabGateway.Hl7;

var path = args.Length > 0 ? args[0] : "../samples/oru_r01_cbc_glucose.hl7";
var iters = args.Length > 1 ? long.Parse(args[1]) : 1_000_000;
var text = File.ReadAllText(path);

long sink = 0;
for (var warm = 0; warm < 2; warm++)
{
    var n = warm == 1 ? iters : iters / 10;
    var sw = Stopwatch.StartNew();
    for (long i = 0; i < n; i++)
    {
        var m = Hl7Message.Parse(text);
        sink += m.Msh.Get(10).Length;
        sink += m.First("PID")!.Get(3, 1).Length;
        foreach (var obx in m.All("OBX"))
        {
            sink += obx.Get(3, 1).Length;
            sink += obx.Get(5).Length;
        }
    }
    sw.Stop();
    var dt = sw.Elapsed.TotalSeconds;
    if (warm == 1)
        Console.WriteLine($"csharp: {n} messages in {dt:F3} s = {n / dt:F0} msg/s ({dt / n * 1e6:F2} us/msg, {text.Length} chars each)");
}
return sink == 0 ? 1 : 0;
