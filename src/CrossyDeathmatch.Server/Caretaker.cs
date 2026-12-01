using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Server;

public class Caretaker
{
    private readonly Dictionary<string, ICoinMemento> _saved = new();

    public void Backup(Player runner) => _saved[runner.Id] = runner.Save();

    public void Undo(Player runner) => runner.Restore(_saved[runner.Id]);

    public int CheckpointLane(Player runner) => _saved[runner.Id].GetLane();

    public void Clear() => _saved.Clear();
}
