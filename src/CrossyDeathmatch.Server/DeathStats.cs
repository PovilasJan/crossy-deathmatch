using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Server;

public abstract class DeathStats
{
    public abstract void Add(Player runner, string cause, LaneType lane);
    public abstract string GetTitle();
    public abstract IIterator CreateIterator();
}

public class DeathLog : DeathStats
{
    private readonly List<string> _deaths = [];
    public override string GetTitle() => "Death log";
    public override void Add(Player runner, string cause, LaneType lane) => _deaths.Add($"{runner.Name} {cause}");
    public override IIterator CreateIterator() => new ListIterator(_deaths);
}

public class DeathsByCause : DeathStats
{
    private readonly Dictionary<string, int> _counts = [];
    public override string GetTitle() => "Deaths by cause";
    public override void Add(Player runner, string cause, LaneType lane) => _counts[cause] = _counts.GetValueOrDefault(cause) + 1;
    public override IIterator CreateIterator() => new DictionaryIterator(_counts);
}

public class DeathsByLane : DeathStats
{
    private readonly int[] _counts = new int[Enum.GetValues<LaneType>().Length];
    public override string GetTitle() => "Deaths by lane";
    public override void Add(Player runner, string cause, LaneType lane) => _counts[(int)lane]++;
    public override IIterator CreateIterator() => new ArrayIterator(_counts);
}
