using System.Text.Json;
using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Server;

/// <summary>Proxy: the service interface. Game only knows this, so it gets the proxy where it expects the service.</summary>
public interface IHighScores
{
    /// <summary>The best scores of all time, best first.</summary>
    IReadOnlyList<HighScore> GetBest();

    void Add(HighScore score);
}

/// <summary>
/// Proxy: the real service. It keeps the leaderboard in a JSON file, so it survives a server restart, and reads
/// the file on every call, which is too slow for the 20 Hz game loop.
/// </summary>
public class FileHighScores(string path) : IHighScores
{
    public const int Kept = 10;

    private readonly string _path = path;

    public IReadOnlyList<HighScore> GetBest() => Load();

    public void Add(HighScore score)
    {
        var scores = Load();
        scores.Add(score);
        var best = scores.OrderByDescending(s => s.Score).Take(Kept).ToList();
        File.WriteAllText(_path, JsonSerializer.Serialize(best));
    }

    private List<HighScore> Load() =>
        File.Exists(_path) ? JsonSerializer.Deserialize<List<HighScore>>(File.ReadAllText(_path)) ?? [] : [];
}

/// <summary>
/// Proxy: a caching proxy for <see cref="FileHighScores"/>. Game asks for the leaderboard every time it sends the
/// state, 20 times a second during a round; the proxy reads the file only the first time and after a new score was
/// written, and answers from memory the rest of the time.
/// </summary>
public class CachedHighScores(FileHighScores service) : IHighScores
{
    private readonly FileHighScores _realService = service;
    private IReadOnlyList<HighScore>? _cache;

    public IReadOnlyList<HighScore> GetBest()
    {
        if (!IsCached())
        {
            _cache = _realService.GetBest();
            ServerLog.GetInstance().Info($"High scores read from disk ({_cache.Count})");
        }
        return _cache!;
    }

    /// <summary>Writes go straight to the file; the cached list is out of date then, so it is dropped.</summary>
    public void Add(HighScore score)
    {
        _realService.Add(score);
        _cache = null;
    }

    private bool IsCached() => _cache != null;
}
