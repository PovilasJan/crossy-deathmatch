using System.Diagnostics;

namespace CrossyDeathmatch.Client;

/// <summary>One run of <see cref="ParticleBenchmark"/>: one mode, how much memory and time it took.</summary>
public record Measurement(bool UseFlyweight, int Particles, int Types, long Bytes, double CreateMs, double UpdateMs, int Gen0Collections);

/// <summary>
/// Flyweight: the measurements. Creates the same particles with the flyweight on and off and measures the memory
/// they hold, how long creating and updating them takes, and how often the garbage collector had to run meanwhile.
/// </summary>
public static class ParticleBenchmark
{
    public const int Updates = 30;

    /// <summary>
    /// Runs both modes once to warm up, then again for real. The warm-up has to be the full size: after a small one
    /// the JIT was still optimising during the first real run, which came out up to three times slower.
    /// </summary>
    public static IReadOnlyList<Measurement> Run(int count)
    {
        Measure(true, count);
        Measure(false, count);
        return [Measure(true, count), Measure(false, count)];
    }

    /// <summary>One line for the menu.</summary>
    public static string Describe(Measurement m) =>
        $"{(m.UseFlyweight ? "Flyweight" : "No flyweight")}: {m.Types:N0} types, {Megabytes(m.Bytes):0.0} MB, " +
        $"create {m.CreateMs:0.0} ms, update {m.UpdateMs:0.0} ms, {m.Gen0Collections} gen-0 GCs";

    /// <summary>Writes the results as the Markdown table the report uses.</summary>
    public static void Save(IReadOnlyList<Measurement> results, string path)
    {
        var lines = new List<string>
        {
            $"Particle benchmark, {DateTime.Now:yyyy-MM-dd HH:mm}",
            "",
            $"| Mode | Particles | ParticleType objects | Memory (MB) | Create (ms) | {Updates} updates (ms) | Gen-0 GCs |",
            "|---|---|---|---|---|---|---|",
        };
        lines.AddRange(results.Select(m =>
            $"| {(m.UseFlyweight ? "Flyweight" : "No flyweight")} | {m.Particles:N0} | {m.Types:N0} | {Megabytes(m.Bytes):0.0} | " +
            $"{m.CreateMs:0.0} | {m.UpdateMs:0.0} | {m.Gen0Collections} |"));
        File.WriteAllLines(path, lines);
    }

    private static Measurement Measure(bool useFlyweight, int count)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetTotalMemory(true);
        var collections = GC.CollectionCount(0);

        var system = new ParticleSystem();
        system.Types.UseFlyweight = useFlyweight;
        var kinds = Enum.GetValues<ParticleKind>();
        var watch = Stopwatch.StartNew();
        foreach (var kind in kinds) system.Emit(kind, 6.5f, 10, count / kinds.Length);
        var createMs = watch.Elapsed.TotalMilliseconds;

        // 0.15 s in all: shorter than any kind lives, so every particle is still there to be measured.
        watch.Restart();
        for (var i = 0; i < Updates; i++) system.Update(1 / 200f);
        var updateMs = watch.Elapsed.TotalMilliseconds;
        collections = GC.CollectionCount(0) - collections;

        var bytes = GC.GetTotalMemory(true) - before;
        var measurement = new Measurement(useFlyweight, system.Count, system.Types.Created, bytes, createMs, updateMs, collections);
        GC.KeepAlive(system);
        return measurement;
    }

    private static double Megabytes(long bytes) => bytes / (1024.0 * 1024.0);
}
