using HQ;
using System.Collections.Concurrent;
using System.Diagnostics;

// Exercise the real client, model process and wall clock together in isolated Windows CI.
internal static class Lifetime
{
    public static void Verify()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            throw new InvalidOperationException("Use the Windows workflow for the speech lifetime check.");

        using var queue = new BlockingCollection<Action>();
        using var client = new Speech(queue.Add);
        client.Failed += message => throw new Exception(message);
        var watch = Stopwatch.StartNew();
        void Require(bool condition, string name)
        {
            if (!condition) throw new Exception(name);
            Console.WriteLine($"{watch.Elapsed:mm\\:ss}  {name}");
        }
        void PumpUntil(Func<bool> done, int timeout)
        {
            var deadline = watch.Elapsed.TotalSeconds + timeout;
            while (!done())
            {
                if (watch.Elapsed.TotalSeconds >= deadline)
                    throw new TimeoutException($"Speech timeout at {watch.Elapsed} with status {client.Buffer.Status}");
                if (queue.TryTake(out var callback, 100)) callback();
            }
        }
        bool HasCaption() => client.Buffer.Lines.Any(l => l.Contains("weather", StringComparison.OrdinalIgnoreCase));
        string pidFile = Path.Combine(AppContext.BaseDirectory, "backend", "session.pid");
        Process Begin(int source, string model)
        {
            client.Start(source, model);
            Require(client.Buffer.Live && client.Buffer.Lines.Length == 0, "New session starts blank");
            PumpUntil(HasCaption, 150);
            Require(File.ReadAllText(Path.ChangeExtension(pidFile, "model")) == model, $"Sunno transcribed with {model}");
            var process = Process.GetProcessById(int.Parse(File.ReadAllText(pidFile)));
            Require(!process.HasExited, $"Caption received from process {process.Id}");
            return process;
        }
        using var original = Begin(0, "small");
        DateTime firstStart = original.StartTime;
        client.Stop();
        Require(!client.Buffer.Live && client.Buffer.Lines.Length == 0, "Stop cleared text");
        var idle = Stopwatch.StartNew();
        PumpUntil(() => idle.Elapsed.TotalSeconds >= 240, 245);
        Require(!original.HasExited, "Model stayed warm for four minutes");
        using var resumed = Begin(1, "small");
        Require(resumed.Id == original.Id, "Restart reused the warm process");
        PumpUntil(() => idle.Elapsed.TotalSeconds >= 63 + 240, 75);
        Require(!original.HasExited && client.Buffer.Live && HasCaption(), "First idle deadline cancelled");
        client.Stop();
        idle.Restart();
        PumpUntil(() => idle.Elapsed.TotalSeconds >= 298, 303);
        Require(!original.HasExited, "Second idle window retained the model until expiry");
        PumpUntil(() => original.HasExited, 12);
        Require(idle.Elapsed.TotalSeconds >= 299.8, "Model process exited after five idle minutes");
        using var reloaded = Begin(2, "base");
        Require(reloaded.StartTime > firstStart, "Fresh process reloaded model and transcribed speech");
        client.Stop();
    }
}
