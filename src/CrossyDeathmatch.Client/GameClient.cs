using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Client;

/// <summary>What the window shows: the lobby panel, or one of the game screens.</summary>
public enum ClientScreen { Disconnected, Lobby, Playing, Spectating, Results, Reconnecting }

/// <summary>
/// Facade: the one object the window's parts talk to. Behind it are the server connection
/// (<see cref="SignalRGameServer"/>), the views (<see cref="RunnerView"/>, <see cref="MastermindView"/>,
/// <see cref="SpectatorView"/>, <see cref="ResultsView"/>) and the two renderers (<see cref="GdiRenderer"/>,
/// <see cref="WireframeRenderer"/>). The lobby joins, picks an animal and readies up; the game screen passes input
/// and asks for a frame. Which screen is up, which view and renderer do the work, and how the server's clock is
/// estimated between updates, stays in here.
/// </summary>
public class GameClient : IAsyncDisposable
{
    private const int ResultsMs = 5000;
    private const int ReconnectTries = 3;
    private const int ReconnectDelayMs = 2000;

    private readonly IGameServer _server = new SignalRGameServer();
    private readonly List<(string Text, long At)> _messages = [];
    private readonly RunnerView _runnerView;
    private readonly MastermindView _mastermindView;
    private readonly SpectatorView _spectatorView;
    private readonly ResultsView _resultsView = new();

    private long _stateReceivedAt;
    private string _serverUrl = "";
    private string _myName = "";
    private ClientScreen _screen = ClientScreen.Disconnected;
    private GameView _view;
    private long _resultsUntil;
    private bool _wireframe;

    /// <param name="onUi">
    /// Runs an action on the UI thread. The server's events arrive on a background thread; they are handed over
    /// through this, so the state, the messages and this class's events only ever change on the UI thread.
    /// </param>
    public GameClient(Action<Action> onUi)
    {
        _runnerView = new RunnerView(_server, _messages);
        _mastermindView = new MastermindView(_server, _messages);
        _spectatorView = new SpectatorView(_messages);
        _view = _runnerView;

        _server.StateReceived += state => onUi(() => OnState(state));
        _server.MessageReceived += text => onUi(() => AddMessage(text));
        _server.Disconnected += () => onUi(OnDisconnected);
    }

    /// <summary>A new state has arrived, or the connection was lost and <see cref="State"/> is null.</summary>
    public event Action? StateChanged;

    /// <summary>A message was added to <see cref="Messages"/>.</summary>
    public event Action? MessagesChanged;

    /// <summary>The screen changed, so <see cref="ShowsLobby"/> may have too.</summary>
    public event Action? ScreenChanged;

    public GameState? State { get; private set; }

    public Player? Me => State?.Players.FirstOrDefault(p => p.Name == _myName);

    /// <summary>The window shows the lobby panel, not the game screen.</summary>
    public bool ShowsLobby => _screen switch
    {
        ClientScreen.Playing or ClientScreen.Spectating or ClientScreen.Results => false,
        _ => true,
    };

    /// <summary>The latest server messages, oldest first, with when each arrived.</summary>
    public IReadOnlyList<(string Text, long At)> Messages => _messages;

    // ---- the lobby ----

    /// <summary>Connects to the server (dropping any earlier connection) and joins its lobby.</summary>
    public async Task JoinAsync(string url, string name)
    {
        // Connecting by hand stops the automatic reconnecting.
        if (_screen == ClientScreen.Reconnecting) SetScreen(ClientScreen.Disconnected);

        await _server.ConnectAsync(url);
        _serverUrl = url;
        _myName = name;
        await _server.JoinAsync(name);
    }

    public void PickAnimal(Animal animal) => _server.PickAnimal(animal);

    public void ToggleReady() => _server.SetReady(!(Me?.Ready ?? false));

    // ---- the game screen ----

    /// <summary>Switches between the normal look and the wireframe debug look.</summary>
    public void ToggleWireframe() => _wireframe = !_wireframe;

    /// <summary>Returns false for keys the current screen doesn't use.</summary>
    public bool HandleKey(Keys key)
    {
        switch (_screen)
        {
            case ClientScreen.Playing:
                return _view.HandleKey(key);
            case ClientScreen.Spectating:
                if (key != Keys.Tab || State == null) return false;
                _spectatorView.FollowNext(State);
                return true;
            case ClientScreen.Results:
                SetScreen(ClientScreen.Lobby);
                return true;
            default:
                return false;
        }
    }

    public void HandleMouseMove(Point location)
    {
        switch (_screen)
        {
            case ClientScreen.Playing:
                _view.HandleMouseMove(location);
                break;
        }
    }

    public void HandleMouseDown(MouseEventArgs e)
    {
        switch (_screen)
        {
            case ClientScreen.Playing:
                _view.HandleMouseDown(e);
                break;
        }
    }

    /// <summary>Called every frame while the game screen is up. The results screen moves on to the lobby by itself.</summary>
    public void Tick()
    {
        switch (_screen)
        {
            case ClientScreen.Results when Environment.TickCount64 >= _resultsUntil:
                SetScreen(ClientScreen.Lobby);
                break;
        }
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
        switch (_screen)
        {
            case ClientScreen.Playing when Me is { } me:
                _view.Renderer = renderer;
                _view.Draw(state, me, now, elapsed, screen);
                break;
            case ClientScreen.Spectating when Me is { } me:
                _spectatorView.Renderer = renderer;
                _spectatorView.Draw(state, me, now, elapsed, screen);
                break;
            case ClientScreen.Results:
                var secondsLeft = (int)Math.Ceiling((_resultsUntil - Environment.TickCount64) / 1000.0);
                _resultsView.Draw(renderer, state, screen, Math.Max(0, secondsLeft));
                break;
        }
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    // ---- from the server ----

    private void OnState(GameState state)
    {
        State = state;
        _stateReceivedAt = Environment.TickCount64;
        var me = Me;

        switch (_screen)
        {
            case ClientScreen.Disconnected or ClientScreen.Reconnecting when me != null:
                SetScreen(ClientScreen.Lobby);
                break;
            case ClientScreen.Lobby when state.Playing && me != null:
                // A player's role is fixed for the whole round, so the view is picked once, as it starts.
                _view = me.IsMastermind ? _mastermindView : _runnerView;
                _view.Reset();
                SetScreen(ClientScreen.Playing);
                break;
            case ClientScreen.Playing or ClientScreen.Spectating when !state.Playing || me == null:
                _resultsUntil = Environment.TickCount64 + ResultsMs;
                SetScreen(ClientScreen.Results);
                break;
            case ClientScreen.Playing when me is { Out: true, IsMastermind: false }:
                _spectatorView.Reset();
                SetScreen(ClientScreen.Spectating);
                break;
        }
        StateChanged?.Invoke();
    }

    private void OnDisconnected()
    {
        State = null;
        StateChanged?.Invoke();
        AddMessage("Disconnected from the server.");
        switch (_screen)
        {
            case ClientScreen.Lobby or ClientScreen.Playing or ClientScreen.Spectating or ClientScreen.Results:
                SetScreen(ClientScreen.Reconnecting);
                _ = ReconnectAsync();
                break;
        }
    }

    /// <summary>
    /// Tries the last server again a few times. Runs on the UI thread between its awaits, and stops as soon as the
    /// screen is no longer <see cref="ClientScreen.Reconnecting"/> (a state arrived, or Connect was pressed).
    /// </summary>
    private async Task ReconnectAsync()
    {
        for (var attempt = 1; attempt <= ReconnectTries; attempt++)
        {
            AddMessage($"Reconnecting ({attempt}/{ReconnectTries})...");
            await Task.Delay(ReconnectDelayMs);
            if (_screen != ClientScreen.Reconnecting) return;
            try
            {
                await _server.ConnectAsync(_serverUrl);
                await _server.JoinAsync(_myName);
                if (_screen == ClientScreen.Reconnecting) SetScreen(ClientScreen.Lobby);
                return;
            }
            catch (Exception)
            {
                // The server isn't back yet; the next attempt tries again.
            }
        }

        if (_screen != ClientScreen.Reconnecting) return;
        SetScreen(ClientScreen.Disconnected);
        AddMessage("Could not reconnect. Press Connect to try again.");
    }

    private void SetScreen(ClientScreen screen)
    {
        _screen = screen;
        ScreenChanged?.Invoke();
    }

    private void AddMessage(string text)
    {
        _messages.Add((text, Environment.TickCount64));
        if (_messages.Count > 20) _messages.RemoveAt(0);
        MessagesChanged?.Invoke();
    }
}
