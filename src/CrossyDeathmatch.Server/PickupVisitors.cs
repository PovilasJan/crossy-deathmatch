using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Server;

public class CollectVisitor : IPickupVisitor
{
    private readonly Player _runner;
    private readonly long _now;

    public CollectVisitor(Player runner, long now)
    {
        _runner = runner;
        _now = now;
    }

    public void VisitHeart(Heart heart) => _runner.Lives = Math.Min(_runner.Lives + 1, Rules.Lives(_runner.Animal));

    public void VisitShield(Shield shield) => _runner.InvulnerableUntil = Math.Max(_runner.InvulnerableUntil, _now + Rules.ShieldMs);
}

public class DescribeVisitor : IPickupVisitor
{
    private readonly Player _runner;

    public DescribeVisitor(Player runner)
    {
        _runner = runner;
    }

    public string Text { get; private set; } = "";

    public void VisitHeart(Heart heart) =>
        Text = $"{_runner.Name} grabbed a heart ({_runner.Lives} {(_runner.Lives == 1 ? "life" : "lives")})";

    public void VisitShield(Shield shield) => Text = $"{_runner.Name} grabbed a shield ({Rules.ShieldMs / 1000}s)";
}
