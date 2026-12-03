using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Client;

/// <summary>
/// State: what the window is showing, and so what input, frames and server events mean right now.
/// <see cref="GameClient"/> is the context: it keeps the current screen and passes everything to it. Every method
/// does nothing by default, so a screen only overrides what it handles, and it picks the next screen itself.
/// The state machine is docs/uml/screen-states.puml.
/// </summary>
public abstract class ScreenState(GameClient client)
{
    protected GameClient Client { get; } = client;

    /// <summary>The window shows the lobby panel, not the game screen.</summary>
    public virtual bool ShowsLobby => false;

    /// <summary>F1 opens the in-game menu on this screen.</summary>
    public virtual bool AllowsMenu => false;

    /// <summary>The menu's Spectate submenu lists the runners to follow.</summary>
    public virtual bool CanFollow => false;

    /// <summary>Called once, when the client switches to this screen.</summary>
    public virtual void Enter() { }

    /// <summary>The player pressed Connect in the lobby.</summary>
    public virtual void OnConnect() { }

    public virtual void OnState(GameState state) { }

    public virtual void OnDisconnected() { }

    /// <summary>Called every frame while the game screen is up.</summary>
    public virtual void Tick(long now) { }

    /// <summary>Returns false for keys this screen doesn't use.</summary>
    public virtual bool HandleKey(Keys key) => false;

    public virtual void HandleMouseDown(MouseEventArgs e) { }

    public virtual void HandleMouseMove(Point location) { }

    public virtual void Draw(IRenderer renderer, long now, double elapsed, Size screen) { }
}

/// <summary>Not connected yet, or reconnecting gave up: the lobby panel with the Connect form.</summary>
public class DisconnectedScreen(GameClient client) : ScreenState(client)
{
    public override bool ShowsLobby => true;

    public override void OnState(GameState state)
    {
        if (Client.Me != null) Client.SetScreen(new LobbyScreen(Client));
    }
}

/// <summary>The connection dropped: tries the last server again a few times, then gives up.</summary>
public class ReconnectingScreen(GameClient client) : ScreenState(client)
{
    private const int Tries = 3;
    private const int DelayMs = 2000;

    public override bool ShowsLobby => true;

    public override void Enter() => _ = RetryAsync();

    /// <summary>Connecting by hand stops the automatic reconnecting.</summary>
    public override void OnConnect() => Client.SetScreen(new DisconnectedScreen(Client));

    public override void OnState(GameState state)
    {
        if (Client.Me != null) Client.SetScreen(new LobbyScreen(Client));
    }

    /// <summary>Runs on the UI thread between its awaits, and stops as soon as this is no longer the screen.</summary>
    private async Task RetryAsync()
    {
        for (var attempt = 1; attempt <= Tries; attempt++)
        {
            Client.AddMessage($"Reconnecting ({attempt}/{Tries})...");
            await Task.Delay(DelayMs);
            if (Client.Screen != this) return;
            try
            {
                await Client.Server.ConnectAsync(Client.ServerUrl);
                await Client.Server.JoinAsync(Client.MyName);

                // Joined once a state with me in it arrives: OnState moves on to the lobby. The server only answers
                // a refused join with a message (a round is in progress, say), so still being here means this try failed.
                await Task.Delay(DelayMs);
                if (Client.Screen != this) return;
            }
            catch (Exception)
            {
                // The server isn't back yet; the next attempt tries again.
            }
        }

        // A last try whose join was refused is still connected; drop it, so Disconnected means disconnected.
        if (Client.Screen != this) return;
        await Client.Server.DisposeAsync();
        if (Client.Screen != this) return;
        Client.SetScreen(new DisconnectedScreen(Client));
        Client.AddMessage("Could not reconnect. Press Connect to try again.");
    }
}

/// <summary>The "Connected" superstate: losing the connection on any of its screens means reconnecting.</summary>
public abstract class ConnectedScreen(GameClient client) : ScreenState(client)
{
    public override void OnDisconnected() => Client.SetScreen(new ReconnectingScreen(Client));
}

/// <summary>Between rounds: the lobby panel.</summary>
public class LobbyScreen(GameClient client) : ConnectedScreen(client)
{
    public override bool ShowsLobby => true;

    public override void OnState(GameState state)
    {
        // A player's role is fixed for the whole round, so the view is picked once, as it starts.
        if (state.Playing && Client.Me is { } me)
        {
            Client.SetScreen(new PlayingScreen(Client, me.IsMastermind ? Client.MastermindView : Client.RunnerView));
        }
    }
}

/// <summary>In the round, as a runner or the Mastermind: input and frames go to that role's view.</summary>
public class PlayingScreen(GameClient client, GameView view) : ConnectedScreen(client)
{
    private readonly GameView _view = view;

    public override bool AllowsMenu => true;

    public override void Enter() => _view.Reset();

    public override void OnState(GameState state)
    {
        if (!state.Playing || Client.Me is not { } me) Client.SetScreen(new ResultsScreen(Client));
        else if (me is { Out: true, IsMastermind: false }) Client.SetScreen(new SpectatingScreen(Client));
    }

    public override bool HandleKey(Keys key) => _view.HandleKey(key);

    public override void HandleMouseDown(MouseEventArgs e) => _view.HandleMouseDown(e);

    public override void HandleMouseMove(Point location) => _view.HandleMouseMove(location);

    public override void Draw(IRenderer renderer, long now, double elapsed, Size screen)
    {
        if (Client.State is not { } state || Client.Me is not { } me) return;
        _view.Renderer = renderer;
        _view.Draw(state, me, now, elapsed, screen);
    }
}

/// <summary>Out of lives while others are still in: follows one of them; Tab switches to the next.</summary>
public class SpectatingScreen(GameClient client) : ConnectedScreen(client)
{
    public override bool AllowsMenu => true;

    public override bool CanFollow => true;

    public override void Enter() => Client.SpectatorView.Reset();

    public override void OnState(GameState state)
    {
        if (!state.Playing || Client.Me == null) Client.SetScreen(new ResultsScreen(Client));
    }

    public override bool HandleKey(Keys key)
    {
        if (key != Keys.Tab || Client.State is not { } state) return false;
        Client.SpectatorView.FollowNext(state);
        return true;
    }

    public override void Draw(IRenderer renderer, long now, double elapsed, Size screen)
    {
        if (Client.State is not { } state || Client.Me is not { } me) return;
        Client.SpectatorView.Renderer = renderer;
        Client.SpectatorView.Draw(state, me, now, elapsed, screen);
    }
}

/// <summary>The round is over: the results for a few seconds, or until a key, then the lobby.</summary>
public class ResultsScreen(GameClient client) : ConnectedScreen(client)
{
    private const int ShownMs = 5000;

    private long _until;

    public override void Enter() => _until = Environment.TickCount64 + ShownMs;

    public override void Tick(long now)
    {
        if (now >= _until) Client.SetScreen(new LobbyScreen(Client));
    }

    public override bool HandleKey(Keys key)
    {
        Client.SetScreen(new LobbyScreen(Client));
        return true;
    }

    public override void Draw(IRenderer renderer, long now, double elapsed, Size screen)
    {
        if (Client.State is not { } state) return;
        var secondsLeft = (int)Math.Ceiling((_until - Environment.TickCount64) / 1000.0);
        Client.ResultsView.Draw(renderer, state, screen, Math.Max(0, secondsLeft));
    }
}
