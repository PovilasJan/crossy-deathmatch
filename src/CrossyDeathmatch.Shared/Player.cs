namespace CrossyDeathmatch.Shared;

/// <summary>A connected player. During a round they are either a runner or the Mastermind.</summary>
public class Player
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public Animal Animal { get; set; }
    public bool Ready { get; set; }
    public bool IsMastermind { get; set; }
    public bool Left { get; set; }

    // Runner
    public int X { get; set; }
    public int Lane { get; set; }
    public int Lives { get; set; }
    public int Score { get; set; }
    public int Coins { get; set; }
    public int CoinsCollected { get; set; }
    public int MaxLane { get; set; }
    public int Tiles { get; set; }
    public int SecondsAlive { get; set; }
    public bool Out { get; set; }
    public long RespawnAt { get; set; }
    public long InvulnerableUntil { get; set; }
    public long LastHopAt { get; set; }

    // Mastermind
    public double Energy { get; set; }

    /// <summary>Server time at which each ability (indexed by <see cref="Ability"/>) can be used again.</summary>
    public long[] ReadyAt { get; set; } = new long[4];

    /// <summary>Moves the runner one tile. The caller has already checked the hop is allowed.</summary>
    public void Hop(int dx, int dy, long now)
    {
        X += dx;
        Lane += dy;
        Tiles++;
        LastHopAt = now;
        if (Lane > MaxLane)
        {
            Score += Lane - MaxLane;
            MaxLane = Lane;
        }
    }

    public ICoinMemento Save() => new CoinMemento(Coins, MaxLane);

    public void Restore(ICoinMemento memento)
    {
        var saved = (CoinMemento)memento;
        Score -= (Coins - saved.Coins) * Rules.PointsPerCoin;
        Coins = saved.Coins;
    }

    private class CoinMemento : ICoinMemento
    {
        private readonly int _lane;

        public CoinMemento(int coins, int lane)
        {
            Coins = coins;
            _lane = lane;
        }

        public int Coins { get; }

        public int GetLane() => _lane;
    }
}
