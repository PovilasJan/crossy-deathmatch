namespace CrossyDeathmatch.Client;

public interface ILobbyMediator
{
    void Notify(LobbyComponent sender, string ev);
}

public class LobbyMediator : ILobbyMediator
{
    private readonly GameClient _client;

    public LobbyMediator(GameClient client, string server, string name)
    {
        _client = client;
        Connection = new ConnectionForm(this, server, name);
        Animals = new AnimalPicker(this);
        Ready = new ReadyToggle(this);
        Players = new PlayerList(this);
        Awards = new AwardTable(this);
        Info = new InfoBox(this);

        _client.StateChanged += OnStateChanged;
        _client.MessagesChanged += UpdateInfo;
    }

    public ConnectionForm Connection { get; }

    public AnimalPicker Animals { get; }

    public ReadyToggle Ready { get; }

    public PlayerList Players { get; }

    public AwardTable Awards { get; }

    public InfoBox Info { get; }

    public void Notify(LobbyComponent sender, string ev)
    {
        if (sender == Connection && ev == "connect") _ = ConnectAsync();
        else if (sender == Animals && ev == "animal") _client.PickAnimal(Animals.Selected);
        else if (sender == Ready && ev == "ready") _client.ToggleReady();
    }

    private async Task ConnectAsync()
    {
        var name = Connection.PlayerName;
        if (name.Length == 0)
        {
            Info.ShowError("Pick a nickname first.");
            return;
        }

        Connection.SetLocked(true);
        try
        {
            await _client.JoinAsync(Connection.ServerUrl, name);
        }
        catch (Exception ex)
        {
            Info.ShowError($"Could not connect: {ex.Message}");
        }
        finally
        {
            Connection.SetLocked(_client.Me != null);
        }
    }

    private void OnStateChanged()
    {
        var me = _client.Me;
        var joined = me != null;
        Connection.SetLocked(joined);
        Animals.SetActive(joined);
        Ready.SetActive(joined);
        if (me != null) Animals.ShowAnimal(me.Animal);
        Ready.ShowReady(me?.Ready == true);
        Players.ShowPlayers(_client.State?.Players ?? [], me);
        Awards.ShowAwards(_client.State?.Awards ?? []);
        UpdateInfo();
    }

    private void UpdateInfo() => Info.ShowInfo(_client.State, _client.Messages);
}
