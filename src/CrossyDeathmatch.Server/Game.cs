using System.Text.Json;
using CrossyDeathmatch.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CrossyDeathmatch.Server;

/// <summary>
/// The whole game: the lobby, the round simulation and the endless map. Everything lives in one
/// <see cref="GameState"/>, and every method locks it, including the 20 Hz timer, so the hub
/// threads and the game loop never touch it at the same time.
/// </summary>
public class Game
{
    private const int LanesAhead = 20;
    private const int LanesBehind = 8;
    internal const int StartLanes = 5;
    internal const double MinCarGap = 2;
    internal const double MaxCarGap = 5;
    private static readonly int[] SpawnColumns = [6, 3, 9, 1];

    private readonly IHubContext<GameHub> _hub;
    private readonly GameState _state = new();
    private readonly Dictionary<string, IGameObserver> _observers = new();
    private readonly Invoker _moveInvoker = new();
    private readonly Invoker _abilityInvoker = new();
    private readonly Caretaker _checkpoints = new();
    private readonly Timer _timer;
    private readonly int _minPlayers;
    private readonly int _roundSeconds;
    private long _lastTickAt = Environment.TickCount64;
    private long _endsAt;
    private List<DeathStats> _deathStats = [];

    private static readonly Dictionary<Ability, IAbilityStrategy> Abilities = new()
    {
        [Ability.Car] = new CarAbility(),
        [Ability.Boulder] = new BoulderAbility(),
        [Ability.Fox] = new FoxAbility(),
        [Ability.Rain] = new RainAbility(),
    };

    private static readonly RoundAward[] RoundAwards = [new RichestAward(), new ExplorerAward(), new SurvivorAward()];

    // Abstract Factory: one factory per lane type, each making a builder, traffic and a respawn rule that belong
    // together. Game is the client: it only sees LaneFactory and the abstract products, the setup code picks the
    // concrete factories.
    private static readonly Dictionary<LaneType, LaneFactory> LaneFactories = LaneFactorySetup.CreateFactories();

    private static readonly Dictionary<LaneType, LaneBuilder> Builders =
        LaneFactories.ToDictionary(f => f.Key, f => f.Value.CreateBuilder());

    private static readonly Dictionary<LaneType, LaneTraffic> Traffic =
        LaneFactories.ToDictionary(f => f.Key, f => f.Value.CreateTraffic());

    private static readonly Dictionary<LaneType, LaneRespawn> Respawns =
        LaneFactories.ToDictionary(f => f.Key, f => f.Value.CreateRespawn());

    // Chain of Responsibility: every ability request goes through these checks in order, and the first one that
    // refuses it answers. Game is the client: it builds the chain and only ever talks to its first handler.
    private static readonly IAbilityHandler AbilityChecks = CreateAbilityChecks();

    // Proxy: Game asks for the leaderboard on every state it sends; the caching proxy stands in for the file.
    private readonly IHighScores _highScores =
        new CachedHighScores(new FileHighScores(Path.Combine(AppContext.BaseDirectory, "highscores.json")));

    // Interpreter: this round's challenges, written as rules that are interpreted against each runner every tick.
    private readonly Challenges _challenges = new();

    public Game(IHubContext<GameHub> hub, IConfiguration config)
    {
        _hub = hub;
        _minPlayers = Math.Clamp(config.GetValue("min-players", Rules.MaxPlayers), 1, Rules.MaxPlayers);
        _roundSeconds = Math.Max(10, config.GetValue("round-seconds", 180));
        Attach("console", new ConsoleObserver());
        _timer = new Timer(_ => Tick(), null, 0, 1000 / Rules.TickRate);
        ServerLog.GetInstance().Info($"Min players to start: {_minPlayers}   Round length: {_roundSeconds}s");
    }

    private static long Now => Environment.TickCount64;

    private static IAbilityHandler CreateAbilityChecks()
    {
        var first = new RechargeCheck();
        first.SetNext(new EnergyCheck()).SetNext(new TargetCheck()).SetNext(new SafeZoneCheck());
        return first;
    }

    private IEnumerable<Player> Runners => _state.Players.Where(p => !p.IsMastermind);

    // ---- called by GameHub ----

    public void Join(string id, string name)
    {
        name = (name ?? "").Trim();
        lock (_state)
        {
            var error =
                name.Length is 0 or > Rules.MaxNameLength ? $"Nickname must be 1 to {Rules.MaxNameLength} characters" :
                _state.Players.Any(p => p.Id == id) ? "You have already joined" :
                _state.Playing ? "A round is in progress, try again when it ends" :
                _state.Players.Count >= Rules.MaxPlayers ? "The game is full" :
                _state.Players.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ? "That nickname is taken" :
                null;
            if (error != null)
            {
                SendMessage(id, error);
                return;
            }

            var animal = Enum.GetValues<Animal>().FirstOrDefault(a => _state.Players.All(p => p.Animal != a));
            _state.Players.Add(new Player { Id = id, Name = name, Animal = animal });
            Attach(id, new ClientObserver(_hub.Clients.Client(id)));
            Announce($"{name} joined");
            SendState();
        }
    }

    public void Leave(string id)
    {
        lock (_state)
        {
            var player = Find(id);
            if (player == null) return;

            Detach(id);
            if (_state.Playing)
            {
                // Kept until the round ends so the scoreboard still shows them.
                player.Left = true;
                player.Out = true;
            }
            else
            {
                _state.Players.Remove(player);
            }
            Announce($"{player.Name} left");
            SendState();
            StartIfEveryoneReady();
        }
    }

    public void PickAnimal(string id, Animal animal)
    {
        lock (_state)
        {
            var player = Find(id);
            if (player == null || _state.Playing) return;
            player.Animal = animal;
            SendState();
        }
    }

    public void SetReady(string id, bool ready)
    {
        lock (_state)
        {
            var player = Find(id);
            if (player == null || _state.Playing) return;
            player.Ready = ready;
            SendState();
            StartIfEveryoneReady();
        }
    }

    public void Move(string id, int dx, int dy)
    {
        lock (_state)
        {
            var now = Now;
            var runner = Find(id);
            if (!_state.Playing || runner == null || runner.IsMastermind || runner.Out || runner.RespawnAt > 0) return;

            dx = Math.Sign(dx);
            dy = dx != 0 ? 0 : Math.Sign(dy);

            IHopCooldown hop = new AnimalHop(runner.Animal);
            if (now < _state.RainUntil) hop = new RainDecorator(hop);
            if (runner.Lives == 1) hop = new AdrenalineDecorator(hop);
            if (dy < 0) hop = new BackwardDecorator(hop);
            if (now - runner.LastHopAt < hop.GetMs()) return;

            var x = runner.X + dx;
            var laneIndex = runner.Lane + dy;
            var lane = GetLane(laneIndex);
            if (x < 0 || x >= Rules.GridWidth) return;
            if (laneIndex < runner.MaxLane - Rules.BacktrackLimit) return;
            if (lane == null || IsBlocked(lane, x)) return;

            var maxLane = runner.MaxLane;
            _moveInvoker.Run(new MoveCommand(runner, dx, dy, now));
            if (runner.MaxLane > maxLane && runner.MaxLane % Rules.Checkpoint == 0)
            {
                _checkpoints.Backup(runner);
                Announce($"{runner.Name} reached the lane {runner.MaxLane} checkpoint - {runner.Coins} coins saved");
            }
        }
    }

    public void UseAbility(string id, Ability ability, int laneIndex, int column)
    {
        lock (_state)
        {
            var now = Now;
            var mastermind = Find(id);
            if (!_state.Playing || mastermind == null || !mastermind.IsMastermind || mastermind.Left) return;

            var lane = GetLane(laneIndex);
            var name = Rules.Name(ability);
            var error = AbilityChecks.Handle(new AbilityRequest(mastermind, ability, lane, column, now));
            if (error == null && !_abilityInvoker.Run(new UseAbilityCommand(ability, Abilities[ability], _state, lane, column, now))) error = $"{name} can't be used there";
            if (error != null)
            {
                SendMessage(id, error);
                return;
            }

            mastermind.Energy -= Rules.Cost(ability);
            mastermind.ReadyAt[(int)ability] = now + Rules.CooldownMs(ability);
            Announce($"Mastermind used {name}!");
        }
    }

    public void UndoAbility(string id)
    {
        lock (_state)
        {
            var mastermind = Find(id);
            if (!_state.Playing || mastermind == null || !mastermind.IsMastermind || mastermind.Left) return;

            if (_abilityInvoker.Undo() is not UseAbilityCommand command)
            {
                SendMessage(id, "Nothing to undo");
                return;
            }

            mastermind.Energy = Math.Min(Rules.MaxEnergy, mastermind.Energy + Rules.Cost(command.Ability));
            mastermind.ReadyAt[(int)command.Ability] = 0;
            Announce($"Mastermind undid {Rules.Name(command.Ability)}!");
            SendState();
        }
    }

    // ---- rounds ----

    private void StartIfEveryoneReady()
    {
        if (!_state.Playing && _state.Players.Count >= _minPlayers && _state.Players.All(p => p.Ready)) StartRound();
    }

    private void StartRound()
    {
        var now = Now;
        var players = _state.Players;
        var mastermind = players.Count >= 2 ? players[Random.Shared.Next(players.Count)] : null;

        var spawn = 0;
        foreach (var player in players)
        {
            player.Ready = false;
            player.IsMastermind = player == mastermind;
            player.X = player.IsMastermind ? 0 : SpawnColumns[spawn++ % SpawnColumns.Length];
            player.Lane = 1;
            player.MaxLane = 1;
            player.Lives = Rules.Lives(player.Animal);
            player.Score = 0;
            player.Coins = 0;
            player.CoinsCollected = 0;
            player.Tiles = 0;
            player.SecondsAlive = 0;
            player.Out = false;
            player.RespawnAt = 0;
            player.InvulnerableUntil = 0;
            player.LastHopAt = 0;
            player.Energy = Rules.StartEnergy;
            player.ReadyAt = new long[4];
        }

        _state.Lanes.Clear();
        _moveInvoker.Clear();
        _abilityInvoker.Clear();
        _checkpoints.Clear();
        foreach (var runner in Runners) _checkpoints.Backup(runner);
        while (_state.Lanes.Count <= LanesAhead) AddLane(now);

        _state.Playing = true;
        _state.Result = null;
        _state.Awards.Clear();
        _state.RainUntil = 0;
        _endsAt = now + _roundSeconds * 1000L;
        _challenges.StartRound();
        _deathStats = [new DeathLog(), new DeathsByCause(), new DeathsByLane()];
        Announce(mastermind != null ? $"{mastermind.Name} is the Mastermind!" : "The round has started!");
        foreach (var challenge in _challenges.Active) Announce($"Challenge {challenge.Name} (+{challenge.Bonus}): {challenge.Text}");
        SendState();
    }

    private void Tick()
    {
        lock (_state)
        {
            var now = Now;
            var dt = Math.Min(0.1, (now - _lastTickAt) / 1000.0);
            _lastTickAt = now;
            if (!_state.Playing) return;

            try
            {
                Simulate(now, dt);
            }
            catch (Exception ex)
            {
                // An exception on a timer thread would kill the server; log it and carry on instead.
                ServerLog.GetInstance().Error(ex);
            }
            SendState();
        }
    }

    private void Simulate(long now, double dt)
    {
        _state.TimeLeftMs = (int)Math.Max(0, _endsAt - now);
        foreach (var lane in _state.Lanes) UpdateLane(lane, dt, now);

        var seconds = _roundSeconds - (int)((_endsAt - now) / 1000);
        foreach (var runner in Runners.Where(r => !r.Out))
        {
            runner.SecondsAlive = seconds;
            if (runner.RespawnAt > 0)
            {
                if (now >= runner.RespawnAt) Respawn(runner, now);
                continue;
            }

            var lane = GetLane(runner.Lane);
            if (lane == null) continue;

            // The hitbox is a little narrower than the tile, so grazing a bumper is forgiven.
            var hit = lane.Obstacles.FirstOrDefault(o =>
                o.Kind != ObstacleKind.Boulder && o.X + o.Hitbox.Inset < runner.X + 1 && o.X + o.Length - o.Hitbox.Inset > runner.X);
            if (hit != null && now >= runner.InvulnerableUntil)
            {
                Hit(runner, Cause(hit.Kind), now);
                continue;
            }

            if (lane.Coins.Remove(runner.X))
            {
                runner.Coins++;
                runner.CoinsCollected++;
                runner.Score += Rules.PointsPerCoin;
            }

            var pickup = lane.Pickups.FirstOrDefault(p => p.X == runner.X);
            if (pickup != null)
            {
                lane.Pickups.Remove(pickup);
                pickup.Accept(new CollectVisitor(runner, now));
                var describe = new DescribeVisitor(runner);
                pickup.Accept(describe);
                Announce(describe.Text);
            }

            foreach (var challenge in _challenges.Check(runner, seconds))
            {
                runner.Score += challenge.Bonus;
                Announce($"{runner.Name} completed {challenge.Name} (+{challenge.Bonus})");
            }
        }

        foreach (var mastermind in _state.Players.Where(p => p.IsMastermind))
        {
            mastermind.Energy = Math.Min(Rules.MaxEnergy, mastermind.Energy + Rules.EnergyPerSecond * dt);
        }

        // Generate lanes ahead of the leader and drop the ones far behind the last runner.
        var active = Runners.Where(r => !r.Out).ToList();
        if (active.Count > 0)
        {
            while (_state.Lanes[^1].Index < active.Max(r => r.Lane) + LanesAhead) AddLane(now);
            while (_state.Lanes[0].Index < active.Min(r => r.Lane) - LanesBehind) _state.Lanes.RemoveAt(0);
        }

        if (Runners.All(r => r.Out) || now >= _endsAt) EndRound();
    }

    private void EndRound()
    {
        var runners = Runners.ToList();
        var mastermind = _state.Players.FirstOrDefault(p => p.IsMastermind);
        var ranking = runners.OrderBy(r => r.Out).ThenByDescending(r => r.Score).ToList();

        var winner = runners.All(r => r.Out) && mastermind != null ? mastermind : ranking[0];
        var winnerText = winner == mastermind
            ? $"{winner.Name} (Mastermind) wins - every runner is out!"
            : $"{winner.Name} wins with {winner.Score} points!";
        var lines = ranking.Select((r, i) => $"{i + 1}. {r.Name} - {r.Score} points{(r.Out ? " (out)" : "")}");

        _state.Awards = RoundAwards.Select(a => a.Give(ranking, winner)).ToList();
        _state.Result = winnerText + "\n" + string.Join("\n", lines);
        foreach (var stats in _deathStats) AddToResult(stats);
        foreach (var runner in runners.Where(r => r.Score > 0))
        {
            _highScores.Add(new HighScore { Name = runner.Name, Animal = runner.Animal, Score = runner.Score });
        }
        _state.Playing = false;
        _state.Lanes.Clear();
        _state.Players.RemoveAll(p => p.Left);
        foreach (var player in _state.Players)
        {
            player.Ready = false;
            player.IsMastermind = false;
        }
        Announce(winnerText);
    }

    private void AddToResult(DeathStats stats)
    {
        _state.Result += $"\n\n--- {stats.GetTitle()} ---";
        var iterator = stats.CreateIterator();
        while (iterator.HasNext()) _state.Result += "\n" + iterator.Next();
    }

    private void Hit(Player runner, string cause, long now)
    {
        foreach (var stats in _deathStats) stats.Add(runner, cause, GetLane(runner.Lane)!.Type);

        runner.Lives--;
        if (runner.Lives <= 0)
        {
            runner.Out = true;
            Announce($"{runner.Name} {cause} and is OUT!");
            return;
        }
        runner.RespawnAt = now + Rules.RespawnDelayMs;
        Announce($"{runner.Name} {cause} ({runner.Lives} {(runner.Lives == 1 ? "life" : "lives")} left)");

        var coins = runner.Coins;
        _checkpoints.Undo(runner);
        if (runner.Coins < coins) Announce($"{runner.Name} lost {coins - runner.Coins} coins - back to the lane {_checkpoints.CheckpointLane(runner)} checkpoint");
    }

    /// <summary>
    /// Puts the runner on the nearest free grass tile at or behind where they died. Each lane type's respawn rule
    /// says whether and where that is possible on its lanes (only grass allows it).
    /// </summary>
    private void Respawn(Player runner, long now)
    {
        foreach (var lane in _state.Lanes.Where(l => l.Index <= runner.Lane).OrderByDescending(l => l.Index))
        {
            var column = Respawns[lane.Type].FindColumn(lane, runner.X);
            if (column == null) continue;

            runner.X = column.Value;
            runner.Lane = lane.Index;
            break;
        }
        runner.RespawnAt = 0;
        runner.InvulnerableUntil = now + Rules.InvulnerableMs;
        runner.LastHopAt = now;
    }

    private static string Cause(ObstacleKind kind) => kind switch
    {
        ObstacleKind.Car => "got flattened by a car",
        ObstacleKind.Truck => "got flattened by a truck",
        ObstacleKind.Train => "was hit by a train",
        _ => "was caught by a fox",
    };

    // ---- the map ----

    private void UpdateLane(Lane lane, double dt, long now)
    {
        foreach (var obstacle in lane.Obstacles)
        {
            obstacle.X += obstacle.Speed * dt;

            if (obstacle.Kind == ObstacleKind.Fox)
            {
                // A fox turns around at the edges instead of leaving.
                var max = Rules.GridWidth - 1;
                if (obstacle.X < 0)
                {
                    obstacle.X = -obstacle.X;
                    obstacle.Speed = Math.Abs(obstacle.Speed);
                }
                else if (obstacle.X > max)
                {
                    obstacle.X = 2 * max - obstacle.X;
                    obstacle.Speed = -Math.Abs(obstacle.Speed);
                }
            }

            if (obstacle.Kind == ObstacleKind.Boulder && !obstacle.Landed && now >= obstacle.LandsAt)
            {
                obstacle.Landed = true;
                var crushed = Runners.Where(r => r.Lane == lane.Index && r.X == (int)obstacle.X && !r.Out &&
                                                 r.RespawnAt == 0 && now >= r.InvulnerableUntil).ToList();
                foreach (var runner in crushed) Hit(runner, "was crushed by a boulder", now);
            }
        }

        lane.Obstacles.RemoveAll(o =>
            (o.ExpiresAt > 0 && now >= o.ExpiresAt) ||
            (o.Kind != ObstacleKind.Fox && o.Speed > 0 && o.X > Rules.GridWidth + 1) ||
            (o.Kind != ObstacleKind.Fox && o.Speed < 0 && o.X + o.Length < -1));

        Traffic[lane.Type].Update(lane, dt, now);
    }

    /// <summary>
    /// Adds the next lane on top of the map: the first lanes are grass, after that a random type.
    /// Builder: this is the director, the lane builders do the steps that differ per lane type.
    /// </summary>
    private void AddLane(long now)
    {
        var index = _state.Lanes.Count > 0 ? _state.Lanes[^1].Index + 1 : 0;
        var type = index < StartLanes ? LaneType.Grass : (LaneType)Random.Shared.Next(3); // 0 Grass, 1 Road, 2 Rail

        var builder = Builders[type];
        builder.Reset(index, type);
        builder.BuildTrees();
        builder.BuildTraffic(now);
        builder.BuildCoins();
        var lane = builder.GetLane();
        AddPickup(lane);
        _state.Lanes.Add(lane);
    }

    private void AddPickup(Lane lane)
    {
        if (lane.Type != LaneType.Grass || lane.Index < StartLanes || !Chance(Rules.PickupChance)) return;

        var free = Enumerable.Range(0, Rules.GridWidth).Where(c => !lane.Trees.Contains(c) && !lane.Coins.Contains(c)).ToList();
        if (free.Count == 0) return;

        Pickup pickup = Random.Shared.Next(2) == 0 ? new Heart() : new Shield();
        pickup.X = free[Random.Shared.Next(free.Count)];
        lane.Pickups.Add(pickup);
    }

    internal static void AddCoin(Lane lane, double chance)
    {
        var free = Enumerable.Range(0, Rules.GridWidth).Where(c => !lane.Trees.Contains(c)).ToList();
        if (free.Count > 0 && Chance(chance)) lane.Coins.Add(free[Random.Shared.Next(free.Count)]);
    }

    private Lane? GetLane(int index)
    {
        if (_state.Lanes.Count == 0) return null;
        var position = index - _state.Lanes[0].Index;
        return position >= 0 && position < _state.Lanes.Count ? _state.Lanes[position] : null;
    }

    internal static bool IsBlocked(Lane lane, int column) =>
        lane.Trees.Contains(column) ||
        lane.Obstacles.Any(o => o.Kind == ObstacleKind.Boulder && o.Landed && (int)o.X == column);

    internal static double Between(double min, double max) => min + Random.Shared.NextDouble() * (max - min);

    internal static bool Chance(double probability) => Random.Shared.NextDouble() < probability;

    private Player? Find(string id) => _state.Players.FirstOrDefault(p => p.Id == id);

    // ---- sending (Observer: Game is the subject) ----

    private void Attach(string id, IGameObserver observer)
    {
        _observers[id] = observer;
    }

    private void Detach(string id)
    {
        _observers.Remove(id);
    }

    /// <summary>Serialised while the lock is held, so the game loop can't change the state halfway through.</summary>
    private void SendState()
    {
        _state.Time = Now;
        _state.HighScores = _highScores.GetBest();
        var json = JsonSerializer.Serialize(_state);
        foreach (var observer in _observers.Values)
        {
            observer.OnState(json);
        }
    }

    private void Announce(string text)
    {
        foreach (var observer in _observers.Values)
        {
            observer.OnMessage(text);
        }
    }

    /// <summary>Only for errors, which can come before the player has joined and has an observer.</summary>
    private void SendMessage(string id, string text) => _ = _hub.Clients.Client(id).SendAsync("Message", text);
}
