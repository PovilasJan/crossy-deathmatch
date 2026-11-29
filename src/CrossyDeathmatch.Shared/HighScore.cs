namespace CrossyDeathmatch.Shared;

/// <summary>One entry on the all-time leaderboard.</summary>
public class HighScore
{
    public string Name { get; set; } = "";
    public Animal Animal { get; set; }
    public int Score { get; set; }
}
