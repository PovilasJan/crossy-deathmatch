using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Client;

public enum ParticleKind { Dust, Sparkle, Feather, Debris }

public enum ParticleShape { Square, Circle }

/// <summary>
/// One particle: where it is and how it moves, and how a particle of its kind looks over its life. Positions are
/// in tiles, with the lane growing upwards like the map's, so particles move with the camera.
/// </summary>
public class Particle
{
    public ParticleKind Kind { get; set; }
    public float X { get; set; }
    public float Lane { get; set; }
    public float VelocityX { get; set; }
    public float VelocityY { get; set; }
    public float Age { get; set; }

    /// <summary>Seconds it lives.</summary>
    public float Lifetime { get; set; }

    /// <summary>Tiles per second² it falls.</summary>
    public float Gravity { get; set; }

    /// <summary>How much of its speed it loses per second.</summary>
    public float Drag { get; set; }

    public ParticleShape Shape { get; set; }

    /// <summary>Its colour from birth to death, in even steps.</summary>
    public Color[] Colors { get; set; } = [];

    /// <summary>Its size in tiles from birth to death, in even steps.</summary>
    public float[] Sizes { get; set; } = [];

    public bool IsDead => Age >= Lifetime;
}

/// <summary>
/// The little effects on the game screen: dust when someone hops, sparkles when a coin is picked up, feathers when a
/// runner loses a life, debris when a boulder lands. The client spots these by comparing each state with the one
/// before it; the server knows nothing about particles.
/// </summary>
public class ParticleSystem
{
    private const int Steps = 16;

    private readonly List<Particle> _particles = [];

    public bool Enabled { get; set; } = true;

    public int Count => _particles.Count;

    public void Emit(ParticleKind kind, float x, float lane, int count)
    {
        if (!Enabled) return;
        for (var i = 0; i < count; i++) _particles.Add(Create(kind, x, lane));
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
            particle.VelocityY -= particle.Gravity * dt;
            var slow = Math.Max(0, 1 - particle.Drag * dt);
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
        foreach (var particle in _particles)
        {
            var step = (int)(particle.Age / particle.Lifetime * (Steps - 1));
            var tile = cell(particle.X, particle.Lane);
            var size = particle.Sizes[step] * tile.Width;
            var area = new RectangleF(tile.X - size / 2, tile.Bottom - size / 2, size, size);
            switch (particle.Shape)
            {
                case ParticleShape.Square:
                    renderer.FillRect(particle.Colors[step], area);
                    break;
                case ParticleShape.Circle:
                    renderer.FillEllipse(particle.Colors[step], area);
                    break;
            }
        }
    }

    /// <summary>A new particle of the kind: its look, and a random push away from where it starts.</summary>
    private static Particle Create(ParticleKind kind, float x, float lane)
    {
        var particle = new Particle { Kind = kind, X = x, Lane = lane };
        float spreadX, riseMin, riseMax;
        switch (kind)
        {
            case ParticleKind.Dust:
                particle.Lifetime = 0.45f;
                particle.Gravity = 0.5f;
                particle.Drag = 4;
                particle.Shape = ParticleShape.Circle;
                particle.Colors = Fade(Color.FromArgb(200, 214, 196, 160), Color.FromArgb(0, 214, 196, 160));
                particle.Sizes = Curve(0.18f, 0.36f);
                (spreadX, riseMin, riseMax) = (0.9f, 0, 0.6f);
                break;
            case ParticleKind.Sparkle:
                particle.Lifetime = 0.6f;
                particle.Gravity = 0;
                particle.Drag = 2;
                particle.Shape = ParticleShape.Square;
                particle.Colors = Fade(Color.FromArgb(255, 255, 214, 59), Color.FromArgb(0, 255, 255, 255));
                particle.Sizes = Curve(0.14f, 0.04f);
                (spreadX, riseMin, riseMax) = (1.6f, -1.6f, 1.6f);
                break;
            case ParticleKind.Feather:
                particle.Lifetime = 1.4f;
                particle.Gravity = 0.8f;
                particle.Drag = 2.5f;
                particle.Shape = ParticleShape.Circle;
                particle.Colors = Fade(Color.FromArgb(255, 248, 249, 250), Color.FromArgb(0, 173, 181, 189));
                particle.Sizes = Curve(0.16f, 0.1f);
                (spreadX, riseMin, riseMax) = (2.5f, 0.5f, 3);
                break;
            default:
                particle.Lifetime = 0.8f;
                particle.Gravity = 6;
                particle.Drag = 0.5f;
                particle.Shape = ParticleShape.Square;
                particle.Colors = Fade(Color.FromArgb(255, 138, 144, 151), Color.FromArgb(0, 92, 96, 102));
                particle.Sizes = Curve(0.16f, 0.1f);
                (spreadX, riseMin, riseMax) = (2, 1, 3);
                break;
        }
        particle.VelocityX = (Random.Shared.NextSingle() * 2 - 1) * spreadX;
        particle.VelocityY = riseMin + Random.Shared.NextSingle() * (riseMax - riseMin);
        return particle;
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
