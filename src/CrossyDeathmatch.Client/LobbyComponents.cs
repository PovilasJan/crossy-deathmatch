using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Client;

public abstract class LobbyComponent : FlowLayoutPanel
{
    protected readonly ILobbyMediator _mediator;

    protected LobbyComponent(ILobbyMediator mediator)
    {
        _mediator = mediator;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        WrapContents = false;
        Margin = Padding.Empty;
    }
}

public class ConnectionForm : LobbyComponent
{
    private readonly TextBox _serverBox;
    private readonly TextBox _nameBox;
    private readonly Button _connectButton;

    public ConnectionForm(ILobbyMediator mediator, string server, string name) : base(mediator)
    {
        Margin = new Padding(0, 8, 0, 4);
        _serverBox = new TextBox { Text = server, Width = 260 };
        _nameBox = new TextBox { Text = name, Width = 160, MaxLength = Rules.MaxNameLength };
        _connectButton = new Button { Text = "Connect", AutoSize = true };

        Controls.Add(new Label { Text = "Server", AutoSize = true, Margin = new Padding(0, 7, 6, 0) });
        Controls.Add(_serverBox);
        Controls.Add(new Label { Text = "Nickname", AutoSize = true, Margin = new Padding(0, 7, 6, 0) });
        Controls.Add(_nameBox);
        Controls.Add(_connectButton);

        _connectButton.Click += (_, _) => _mediator.Notify(this, "connect");
    }

    public string ServerUrl => _serverBox.Text;

    public string PlayerName => _nameBox.Text.Trim();

    public void SetLocked(bool locked) => _serverBox.Enabled = _nameBox.Enabled = _connectButton.Enabled = !locked;
}

public class AnimalPicker : LobbyComponent
{
    private readonly ComboBox _animalBox;

    public AnimalPicker(ILobbyMediator mediator) : base(mediator)
    {
        _animalBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, Enabled = false };
        _animalBox.Items.AddRange(Enum.GetValues<Animal>().Cast<object>().ToArray());

        Controls.Add(new Label { Text = "Animal", AutoSize = true, Margin = new Padding(0, 7, 6, 0) });
        Controls.Add(_animalBox);

        _animalBox.SelectionChangeCommitted += (_, _) => _mediator.Notify(this, "animal");
    }

    public Animal Selected => (Animal)_animalBox.SelectedItem!;

    public void SetActive(bool active) => _animalBox.Enabled = active;

    public void ShowAnimal(Animal animal)
    {
        if (!_animalBox.DroppedDown) _animalBox.SelectedItem = animal;
    }
}

public class ReadyToggle : LobbyComponent
{
    private readonly Button _readyButton;

    public ReadyToggle(ILobbyMediator mediator) : base(mediator)
    {
        _readyButton = new Button { Text = "Ready", AutoSize = true, Enabled = false };
        Controls.Add(_readyButton);

        _readyButton.Click += (_, _) => _mediator.Notify(this, "ready");
    }

    public void SetActive(bool active) => _readyButton.Enabled = active;

    public void ShowReady(bool ready) => _readyButton.Text = ready ? "Not ready" : "Ready";
}

public class PlayerList : LobbyComponent
{
    private readonly ListBox _playerList;

    public PlayerList(ILobbyMediator mediator) : base(mediator)
    {
        _playerList = new ListBox { Width = 420, Height = 100 };
        Controls.Add(_playerList);
    }

    public void ShowPlayers(List<Player> players, Player? me)
    {
        _playerList.BeginUpdate();
        _playerList.Items.Clear();
        foreach (var player in players)
        {
            _playerList.Items.Add($"{player.Name}  -  {player.Animal}{(player.Ready ? "  -  ready" : "")}{(player == me ? "  (you)" : "")}");
        }
        _playerList.EndUpdate();
    }
}

public class AwardTable : LobbyComponent
{
    private readonly ListView _table;

    public AwardTable(ILobbyMediator mediator) : base(mediator)
    {
        var column = LogicalToDeviceUnits(160);
        _table = new ListView
        {
            View = View.Details, GridLines = true, Font = new Font("Segoe UI", 12f),
            Width = column * 3 + LogicalToDeviceUnits(10), Height = LogicalToDeviceUnits(115),
        };
        _table.Columns.Add("Award", column);
        _table.Columns.Add("Runner", column);
        _table.Columns.Add("Result", column);
        Controls.Add(_table);
        Visible = false;
    }

    public void ShowAwards(List<AwardResult> awards)
    {
        Visible = awards.Count > 0;
        _table.Items.Clear();
        foreach (var award in awards)
        {
            _table.Items.Add(new ListViewItem([award.Award, award.Runner, award.Result]));
        }
    }
}

public class InfoBox : LobbyComponent
{
    private readonly Label _infoLabel;

    public InfoBox(ILobbyMediator mediator) : base(mediator)
    {
        _infoLabel = new Label { AutoSize = true, MaximumSize = new Size(800, 0), Margin = new Padding(0, 12, 0, 0) };
        Controls.Add(_infoLabel);
    }

    public void ShowError(string text) => _infoLabel.Text = text;

    public void ShowInfo(GameState? state, IReadOnlyList<(string Text, long At)> messages)
    {
        var lines = new List<string>();
        if (state is { Playing: false })
        {
            lines.Add("When everyone is ready, the round starts and one random player becomes the Mastermind.");
        }
        if (state?.Result is { } result) lines.Add("\nLast round: " + result);
        if (state is { HighScores.Count: > 0 })
        {
            lines.Add("\nAll-time best:");
            lines.AddRange(state.HighScores.Take(5).Select((s, i) => $"{i + 1}. {s.Name} ({s.Animal}) - {s.Score} points"));
        }
        lines.Add("\n--- Messages ---");
        lines.AddRange(messages.TakeLast(6).Select(m => m.Text));
        _infoLabel.Text = string.Join("\n", lines);
    }
}
