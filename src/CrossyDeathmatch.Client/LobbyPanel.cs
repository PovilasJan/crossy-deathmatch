namespace CrossyDeathmatch.Client;

public class LobbyPanel : FlowLayoutPanel
{
    private readonly LobbyMediator _mediator;

    public LobbyPanel(GameClient client, string server, string name)
    {
        Dock = DockStyle.Fill;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoScroll = true;
        Padding = new Padding(24);

        _mediator = new LobbyMediator(client, server, name);

        Controls.Add(new Label { Text = "Crossy Deathmatch", Font = new Font("Segoe UI", 22f, FontStyle.Bold), AutoSize = true });
        Controls.Add(Caption("Three runners hop across roads and railways. One Mastermind tries to stop them."));
        Controls.Add(_mediator.Connection);
        Controls.Add(Row(_mediator.Animals, _mediator.Ready));
        Controls.Add(_mediator.Players);
        Controls.Add(_mediator.Awards);
        Controls.Add(_mediator.Info);
    }

    // ---- small helpers ----

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(0, 7, 6, 0) };

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 4) };
        row.Controls.AddRange(controls);
        return row;
    }
}
