using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Server;

public abstract class RoundAward
{
    public AwardResult Give(List<Player> runners, Player winner)
    {
        var candidates = runners.Where(r => CanWin(r, winner, runners.Count)).ToList();
        var best = FindBest(candidates);
        return CreateResult(best);
    }

    private Player? FindBest(List<Player> candidates) => candidates.Where(r => GetValue(r) > 0).MaxBy(GetValue);
    private AwardResult CreateResult(Player? best)
    {
        if (best == null) return new AwardResult { Award = GetName(), Runner = "-", Result = "-" };
        return new AwardResult { Award = GetName(), Runner = best.Name, Result = $"{GetValue(best)} {GetUnit()}" };
    }

    protected virtual bool CanWin(Player runner, Player winner, int runnerCount) => true;
    protected abstract string GetName();
    protected abstract string GetUnit();
    protected abstract int GetValue(Player runner);
}

public sealed class RichestAward : RoundAward
{
    protected override string GetName() => "Richest";
    protected override string GetUnit() => "coins";
    protected override int GetValue(Player runner) => runner.CoinsCollected;
}

public sealed class ExplorerAward : RoundAward
{
    protected override string GetName() => "Explorer";
    protected override string GetUnit() => "tiles";
    protected override int GetValue(Player runner) => runner.Tiles;
}

public sealed class SurvivorAward : RoundAward
{
    protected override string GetName() => "Survivor";
    protected override string GetUnit() => "seconds";
    protected override int GetValue(Player runner) => runner.SecondsAlive;
    protected override bool CanWin(Player runner, Player winner, int runnerCount) => runner != winner || runnerCount == 1;
}
