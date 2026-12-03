using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Client;

public enum ParticleKind { Dust, Sparkle, Feather, Debris }

public enum ParticleShape { Square, Circle }

/// <summary>
/// Flyweight: the flyweight. How a particle of one kind looks and moves over its life: its colour fade, its size
/// curve, how long it lives, how it falls and slows down, and how hard it is thrown. The same for every particle of
/// the kind, so one is shared by all of them and never changes; where a particle is and how old it is (the extrinsic
/// state) is passed in.
/// </summary>
public class ParticleType(
    ParticleKind kind, float lifetime, float gravity, float drag, ParticleShape shape, Color[] colors, float[] sizes,
    float spreadX, float riseMin, float riseMax)
{
    private readonly Color[] _colors = colors;
    private readonly float[] _sizes = sizes;

    public ParticleKind Kind { get; } = kind;

    /// <summary>Seconds it lives.</summary>
    public float Lifetime { get; } = lifetime;

    /// <summary>Tiles per second² it falls.</summary>
    public float Gravity { get; } = gravity;

    /// <summary>How much of its speed it loses per second.</summary>
    public float Drag { get; } = drag;

    public ParticleShape Shape { get; } = shape;

    /// <summary>The most it is thrown sideways, either way, in tiles per second.</summary>
    public float SpreadX { get; } = spreadX;

    /// <summary>How fast it is thrown upwards (negative: downwards), in tiles per second.</summary>
    public float RiseMin { get; } = riseMin;
    public float RiseMax { get; } = riseMax;

    /// <param name="t">0 when the particle is born, 1 when it dies.</param>
    public Color ColorAt(float t) => _colors[Step(t, _colors.Length)];

    public float SizeAt(float t) => _sizes[Step(t, _sizes.Length)];

    /// <param name="tile">The screen rectangle of the tile whose bottom-left corner is at the particle.</param>
    public void Draw(IRenderer renderer, RectangleF tile, float age)
    {
        var t = age / Lifetime;
        var size = SizeAt(t) * tile.Width;
        var area = new RectangleF(tile.X - size / 2, tile.Bottom - size / 2, size, size);
        switch (Shape)
        {
            case ParticleShape.Square:
                renderer.FillRect(ColorAt(t), area);
                break;
            case ParticleShape.Circle:
                renderer.FillEllipse(ColorAt(t), area);
                break;
        }
    }

    private static int Step(float t, int steps) => Math.Clamp((int)(t * (steps - 1)), 0, steps - 1);
}

/// <summary>
/// Flyweight: the flyweight factory. Builds each kind's <see cref="ParticleType"/> once and hands out that one.
/// With <see cref="UseFlyweight"/> off it builds a new one on every call instead, as if every particle carried its
/// own copy, so the two can be measured side by side (<see cref="ParticleBenchmark"/>).
/// </summary>
public class ParticleTypeFactory
{
    private const int Steps = 16;

    private readonly Dictionary<ParticleKind, ParticleType> _types = new();

    public bool UseFlyweight { get; set; } = true;

    /// <summary>How many <see cref="ParticleType"/>s this factory has built.</summary>
    public int Created { get; private set; }

    public ParticleType Get(ParticleKind kind)
    {
        if (!UseFlyweight) return Build(kind);
        if (!_types.TryGetValue(kind, out var type)) _types[kind] = type = Build(kind);
        return type;
    }

    private ParticleType Build(ParticleKind kind)
    {
        Created++;
        return kind switch
        {
            ParticleKind.Dust => new ParticleType(kind, 0.45f, 0.5f, 4, ParticleShape.Circle,
                Fade(Color.FromArgb(200, 214, 196, 160), Color.FromArgb(0, 214, 196, 160)), Curve(0.18f, 0.36f), 0.9f, 0, 0.6f),
            ParticleKind.Sparkle => new ParticleType(kind, 0.6f, 0, 2, ParticleShape.Square,
                Fade(Color.FromArgb(255, 255, 214, 59), Color.FromArgb(0, 255, 255, 255)), Curve(0.14f, 0.04f), 1.6f, -1.6f, 1.6f),
            ParticleKind.Feather => new ParticleType(kind, 1.4f, 0.8f, 2.5f, ParticleShape.Circle,
                Fade(Color.FromArgb(255, 248, 249, 250), Color.FromArgb(0, 173, 181, 189)), Curve(0.16f, 0.1f), 2.5f, 0.5f, 3),
            _ => new ParticleType(kind, 0.8f, 6, 0.5f, ParticleShape.Square,
                Fade(Color.FromArgb(255, 138, 144, 151), Color.FromArgb(0, 92, 96, 102)), Curve(0.16f, 0.1f), 2, 1, 3),
        };
    }

    private static Color[] Fade(Color from, Color to)
    {
        var colors = new Color[Steps];
        for (var i = 0; i < Steps; i++)
        {
            var t = i / (Steps - 1f);
            colors[i] = Color.FromArgb(Mix(from.A, to.A, t), Mix(from.R, to.R, t), Mix(from.G, to.G, t), Mix(from.B, to.B, t));
        }
        return colors;
    }

    private static float[] Curve(float from, float to)
    {
        var sizes = new float[Steps];
        for (var i = 0; i < Steps; i++) sizes[i] = from + (to - from) * i / (Steps - 1f);
        return sizes;
    }

    private static int Mix(int from, int to, float t) => (int)(from + (to - from) * t);
}

/// <summary>
/// Flyweight: the context. One particle: only what is its own (where it is, how fast it moves, how old it is), and
/// the shared <see cref="ParticleType"/> for the rest. Positions are in tiles, with the lane growing upwards like the
/// map's, so particles move with the camera.
/// </summary>
public class Particle(ParticleType type, float x, float lane, float velocityX, float velocityY)
{
    public ParticleType Type { get; } = type;
    public float X { get; set; } = x;
    public float Lane { get; set; } = lane;
    public float VelocityX { get; set; } = velocityX;
    public float VelocityY { get; set; } = velocityY;
    public float Age { get; set; }

    public bool IsDead => Age >= Type.Lifetime;
}

/// <summary>
/// The little effects on the game screen: dust when someone hops, sparkles when a coin is picked up, feathers when a
/// runner loses a life, debris when a boulder lands. The client spots these by comparing each state with the one
/// before it; the server knows nothing about particles.
/// Flyweight: the client. It gets each particle's type from the factory and passes the particle's own state in.
/// </summary>
public class ParticleSystem
{
    private readonly List<Particle> _particles = [];

    public ParticleTypeFactory Types { get; } = new();

    public bool Enabled { get; set; } = true;

    /// <summary>The game screen shows how many particles and types there are, and the memory in use.</summary>
    public bool ShowStats { get; set; }

    public int Count => _particles.Count;

    /// <summary>The different <see cref="ParticleType"/> objects the living particles point to.</summary>
    public int TypesInUse => _particles.Select(p => p.Type).Distinct().Count();

    public void Emit(ParticleKind kind, float x, float lane, int count)
    {
        if (!Enabled) return;
        for (var i = 0; i < count; i++)
        {
            var type = Types.Get(kind);
            var velocityX = (Random.Shared.NextSingle() * 2 - 1) * type.SpreadX;
            var velocityY = type.RiseMin + Random.Shared.NextSingle() * (type.RiseMax - type.RiseMin);
            _particles.Add(new Particle(type, x, lane, velocityX, velocityY));
        }
    }

    /// <summary>Emits the effects for what changed between two states of a round.</summary>
    public void EmitFor(GameState? previous, GameState current)
    {
        if (previous is not { Playing: true } || !current.Playing) return;

        foreach (var runner in current.Players.Where(p => !p.IsMastermind))
        {
            if (previous.Players.FirstOrDefault(p => p.Name == runner.Name) is not { } before) continue;
            if (runner.Lives < before.Lives) Emit(ParticleKind.Feather, before.X + 0.5f, before.Lane + 0.5f, 30);
            else if (runner.RespawnAt == 0 && before.RespawnAt == 0 && (runner.X != before.X || runner.Lane != before.Lane))
            {
                Emit(ParticleKind.Dust, before.X + 0.5f, before.Lane + 0.2f, 6);
            }
        }

        var lanesBefore = previous.Lanes.ToDictionary(l => l.Index);
        foreach (var lane in current.Lanes)
        {
            if (!lanesBefore.TryGetValue(lane.Index, out var before)) continue;
            foreach (var column in before.Coins.Except(lane.Coins)) Emit(ParticleKind.Sparkle, column + 0.5f, lane.Index + 0.5f, 12);

            // Obstacles have no id, but a boulder doesn't move: the same column on the same lane is the same boulder.
            foreach (var boulder in lane.Obstacles.Where(o => o.Kind == ObstacleKind.Boulder && o.Landed))
            {
                if (before.Obstacles.Any(o => o.Kind == ObstacleKind.Boulder && !o.Landed && (int)o.X == (int)boulder.X))
                {
                    Emit(ParticleKind.Debris, (int)boulder.X + 0.5f, lane.Index + 0.3f, 20);
                }
            }
        }
    }

    public void Update(float dt)
    {
        foreach (var particle in _particles)
        {
            particle.Age += dt;
            particle.VelocityY -= particle.Type.Gravity * dt;
            var slow = Math.Max(0, 1 - particle.Type.Drag * dt);
            particle.VelocityX *= slow;
            particle.VelocityY *= slow;
            particle.X += particle.VelocityX * dt;
            particle.Lane += particle.VelocityY * dt;
        }
        _particles.RemoveAll(p => p.IsDead);
    }

    /// <param name="cell">The screen rectangle of the tile whose bottom-left corner is at a map position.</param>
    public void Draw(IRenderer renderer, Func<float, float, RectangleF> cell)
    {
        if (!Enabled) return;
        foreach (var particle in _particles) particle.Type.Draw(renderer, cell(particle.X, particle.Lane), particle.Age);
    }
}
