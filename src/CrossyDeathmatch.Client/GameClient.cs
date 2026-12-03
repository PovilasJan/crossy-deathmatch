using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Client;

/// <summary>
/// Facade: the one object the window's parts talk to. Behind it are the server connection
/// (<see cref="SignalRGameServer"/>), the screens (<see cref="ScreenState"/>), the views (<see cref="RunnerView"/>,
/// <see cref="MastermindView"/>, <see cref="SpectatorView"/>, <see cref="ResultsView"/>) and the two renderers
/// (<see cref="GdiRenderer"/>, <see cref="WireframeRenderer"/>). The lobby joins, picks an animal and readies up;
/// the game screen passes input and asks for a frame. Which screen is up, which view and renderer do the work, and
/// how the server's clock is estimated between updates, stays in here.
/// State: this is also the context of the screens. It keeps the current one and passes it every input, frame,
/// tick and server event; the screen decides what they mean and which screen comes next.
/// </summary>
public class GameClient : IAsyncDisposable
{
    private readonly List<(string Text, long At)> _messages = [];

    private readonly GameMenu _menu;

    private long _stateReceivedAt;
    private long _lastTickAt = Environment.TickCount64;
    private ScreenState _screen;
    private bool _wireframe;

    /// <param name="onUi">
    /// Runs an action on the UI thread. The server's events arrive on a background thread; they are handed over
    /// through this, so the state, the messages, the screen and this class's events only ever change on the UI thread.
    /// </param>
    public GameClient(Action<Action> onUi)
    {
        RunnerView = new RunnerView(Server, _messages);
        MastermindView = new MastermindView(Server, _messages);
        SpectatorView = new SpectatorView(_messages);
        RunnerView.Particles = MastermindView.Particles = SpectatorView.Particles = Particles;
        _menu = new GameMenu(this);
        _screen = new DisconnectedScreen(this);

        Server.StateReceived += state => onUi(() => OnState(state));
        Server.MessageReceived += text => onUi(() => AddMessage(text));
        Server.Disconnected += () => onUi(OnDisconnected);
    }

    /// <summary>A new state has arrived, or the connection was lost and <see cref="State"/> is null.</summary>
    public event Action? StateChanged;

    /// <summary>A message was added to <see cref="Messages"/>.</summary>
    public event Action? MessagesChanged;

    /// <summary>The screen changed, so <see cref="ShowsLobby"/> may have too.</summary>
    public event Action? ScreenChanged;

    public GameState? State { get; private set; }

    public Player? Me => State?.Players.FirstOrDefault(p => p.Name == MyName);

    /// <summary>The window shows the lobby panel, not the game screen.</summary>
    public bool ShowsLobby => _screen.ShowsLobby;

    /// <summary>The latest server messages, oldest first, with when each arrived.</summary>
    public IReadOnlyList<(string Text, long At)> Messages => _messages;

    /// <summary>The effects drawn over the map; the menu switches them on and off.</summary>
    public ParticleSystem Particles { get; } = new();

    // ---- for the screens ----

    internal ScreenState Screen => _screen;

    internal IGameServer Server { get; } = new SignalRGameServer();

    internal string ServerUrl { get; private set; } = "";

    internal string MyName { get; private set; } = "";

    internal RunnerView RunnerView { get; }

    internal MastermindView MastermindView { get; }

    internal SpectatorView SpectatorView { get; }

    internal ResultsView ResultsView { get; } = new();

    internal void SetScreen(ScreenState next)
    {
        _screen = next;
        if (!next.AllowsMenu) _menu.Close();
        next.Enter();
        ScreenChanged?.Invoke();
    }

    internal void AddMessage(string text)
    {
        _messages.Add((text, Environment.TickCount64));
        if (_messages.Count > 20) _messages.RemoveAt(0);
        MessagesChanged?.Invoke();
    }

    // ---- the lobby ----

    /// <summary>Connects to the server (dropping any earlier connection) and joins its lobby.</summary>
    public async Task JoinAsync(string url, string name)
    {
        _screen.OnConnect();
        await Server.ConnectAsync(url);
        ServerUrl = url;
        MyName = name;
        await Server.JoinAsync(name);
    }

    public void PickAnimal(Animal animal) => Server.PickAnimal(animal);

    public void ToggleReady() => Server.SetReady(!(Me?.Ready ?? false));

    // ---- the game screen ----

    public bool Wireframe => _wireframe;

    /// <summary>Switches between the normal look and the wireframe debug look.</summary>
    public void ToggleWireframe() => _wireframe = !_wireframe;

    /// <summary>The runner a player who is out follows.</summary>
    public void Follow(string name) => SpectatorView.Follow(name);

    /// <summary>
    /// Returns false for keys the current screen doesn't use. F1 opens and closes the menu where the screen allows
    /// it; while it is open it gets every key, so nothing reaches the game underneath.
    /// </summary>
    public bool HandleKey(Keys key)
    {
        if (key == Keys.F1 && (_menu.IsOpen || _screen.AllowsMenu))
        {
            _menu.Toggle();
            return true;
        }
        return _menu.IsOpen ? _menu.HandleKey(key) : _screen.HandleKey(key);
    }

    public void HandleMouseMove(Point location) => _screen.HandleMouseMove(location);

    /// <summary>Clicks are dropped while the menu is open, so they can't fire an ability under it.</summary>
    public void HandleMouseDown(MouseEventArgs e)
    {
        if (!_menu.IsOpen) _screen.HandleMouseDown(e);
    }

    /// <summary>Called every frame while the game screen is up. Particles move every frame, not on every state.</summary>
    public void Tick()
    {
        var now = Environment.TickCount64;
        Particles.Update(Math.Min(0.1f, (now - _lastTickAt) / 1000f));
        _lastTickAt = now;
        _screen.Tick(now);
    }

    /// <summary>Draws one frame of the current game screen.</summary>
    public void Draw(Graphics graphics, Size screen)
    {
        if (State is not { } state) return;

        var sinceState = Environment.TickCount64 - _stateReceivedAt;
        var now = state.Time + sinceState; // estimated server clock
        var elapsed = Math.Min(0.15, sinceState / 1000.0);

        // A renderer wraps one frame's Graphics, so a new one is made for every frame.
        IRenderer renderer = _wireframe ? new WireframeRenderer(graphics) : new GdiRenderer(graphics);
        _screen.Draw(renderer, now, elapsed, screen);
        if (_menu.IsOpen) _menu.Draw(renderer, screen);
    }

    public ValueTask DisposeAsync() => Server.DisposeAsync();

    // ---- from the server ----

    private void OnState(GameState state)
    {
        Particles.EmitFor(State, state);
        State = state;
        _stateReceivedAt = Environment.TickCount64;
        _screen.OnState(state);
        _menu.ShowRunners(_screen.CanFollow
            ? state.Players.Where(p => !p.IsMastermind && !p.Out).Select(p => p.Name).ToList()
            : []);
        StateChanged?.Invoke();
    }

    private void OnDisconnected()
    {
        State = null;
        StateChanged?.Invoke();
        AddMessage("Disconnected from the server.");
        _screen.OnDisconnected();
    }
}
