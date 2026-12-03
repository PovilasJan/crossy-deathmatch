namespace CrossyDeathmatch.Client;

public enum MenuEntryKind { Action, Toggle, Submenu, Label }

/// <summary>One line of the in-game menu. Which fields mean anything depends on <see cref="Kind"/>.</summary>
public class MenuEntry
{
    public string Text { get; init; } = "";
    public MenuEntryKind Kind { get; init; }

    /// <summary>What an <see cref="MenuEntryKind.Action"/> does.</summary>
    public Action? Run { get; init; }

    /// <summary>Whether a <see cref="MenuEntryKind.Toggle"/> is on, and how to flip it.</summary>
    public Func<bool>? IsOn { get; init; }
    public Action? Flip { get; init; }

    /// <summary>The lines of a <see cref="MenuEntryKind.Submenu"/>.</summary>
    public List<MenuEntry> Entries { get; init; } = [];
}

/// <summary>
/// The in-game menu (F1 during a round): an overlay drawn over the game screen, worked with the keyboard. The game
/// keeps running underneath. ↑/↓ move, Enter or → opens or runs a line, ← or Backspace goes back, F1 or Esc closes it.
/// </summary>
public class GameMenu
{
    private const float RowHeight = 30;
    private const float TitleHeight = 36;
    private const float HintHeight = 30;
    private const float Padding = 16;
    private const string Hint = "↑↓ move   Enter select   ← back   F1 close";
    private static readonly Color Panel = Color.FromArgb(230, 22, 26, 33);
    private static readonly Color Selected = Color.FromArgb(95, 61, 196);
    private static readonly Color Accent = Color.FromArgb(255, 212, 59);

    private readonly GameClient _client;
    private readonly MenuEntry _spectate = new() { Text = "Spectate", Kind = MenuEntryKind.Submenu };
    private readonly MenuEntry _root;
    private readonly Stack<MenuEntry> _path = new();
    private int _selected;

    public GameMenu(GameClient client)
    {
        _client = client;
        _root = Build();
        ShowRunners([]);
    }

    public bool IsOpen => _path.Count > 0;

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open(_root);
    }

    public void Close() => _path.Clear();

    /// <summary>While the menu is open it takes every key, so none of them reach the game underneath.</summary>
    public bool HandleKey(Keys key)
    {
        switch (key)
        {
            case Keys.Escape:
                Close();
                break;
            case Keys.Up:
                Move(-1);
                break;
            case Keys.Down:
                Move(1);
                break;
            case Keys.Enter or Keys.Right:
                var menu = _path.Peek();
                if (_selected >= 0) Activate(menu.Entries[_selected]);
                break;
            case Keys.Left or Keys.Back:
                if (_path.Count > 1)
                {
                    _path.Pop();
                    _selected = FirstSelectable(_path.Peek());
                }
                break;
        }
        return true;
    }

    /// <summary>The runners the Spectate submenu offers to follow; empty when the player isn't spectating.</summary>
    public void ShowRunners(IReadOnlyList<string> names)
    {
        _spectate.Entries.Clear();
        foreach (var name in names)
        {
            _spectate.Entries.Add(new MenuEntry
            {
                Text = name,
                Kind = MenuEntryKind.Action,
                Run = () =>
                {
                    _client.Follow(name);
                    Close();
                },
            });
        }
        if (names.Count == 0) _spectate.Entries.Add(new MenuEntry { Text = "Only while you're out", Kind = MenuEntryKind.Label });

        // The list can change under the player's cursor.
        if (IsOpen && _path.Peek() == _spectate && (_selected >= _spectate.Entries.Count || !IsSelectable(_spectate.Entries[Math.Max(0, _selected)])))
        {
            _selected = FirstSelectable(_spectate);
        }
    }

    public void Draw(IRenderer renderer, Size screen)
    {
        var menu = _path.Peek();
        var title = string.Join("  ›  ", _path.Reverse().Select(m => m.Text));

        // As wide as the widest line anywhere in the menu, so it keeps its size going in and out of submenus.
        var width = Math.Max(Width(renderer, _root), renderer.MeasureText(title, 9.5f, bold: true).Width) + 2 * Padding;
        var height = TitleHeight + menu.Entries.Count * RowHeight + HintHeight;
        var panel = new RectangleF((screen.Width - width) / 2, (screen.Height - height) / 2, width, height);

        renderer.FillRect(Panel, panel);
        renderer.Text(title, 9.5f, Color.Silver, panel.X + Padding, panel.Y + 10, bold: true);
        for (var i = 0; i < menu.Entries.Count; i++)
        {
            var row = new RectangleF(panel.X, panel.Y + TitleHeight + i * RowHeight, panel.Width, RowHeight);
            DrawRow(renderer, menu.Entries[i], row, i == _selected);
        }
        renderer.TextCentered(Hint, 8f, Color.Gray, new RectangleF(panel.X, panel.Bottom - HintHeight, panel.Width, HintHeight));
    }

    private MenuEntry Build() => new()
    {
        Text = "Menu",
        Kind = MenuEntryKind.Submenu,
        Entries =
        [
            new MenuEntry { Text = "Resume", Kind = MenuEntryKind.Action, Run = Close },
            new MenuEntry
            {
                Text = "Graphics",
                Kind = MenuEntryKind.Submenu,
                Entries =
                [
                    new MenuEntry { Text = "Wireframe (F3)", Kind = MenuEntryKind.Toggle, IsOn = () => _client.Wireframe, Flip = _client.ToggleWireframe },
                ],
            },
            _spectate,
            new MenuEntry
            {
                Text = "Help",
                Kind = MenuEntryKind.Submenu,
                Entries =
                [
                    new MenuEntry { Text = "Runner: W A S D or the arrow keys hop", Kind = MenuEntryKind.Label },
                    new MenuEntry { Text = "Mastermind: 1-4 picks an ability, click the map to use it", Kind = MenuEntryKind.Label },
                    new MenuEntry { Text = "Mastermind: Esc or right-click cancels, Z undoes", Kind = MenuEntryKind.Label },
                    new MenuEntry { Text = "Out of lives: Tab follows the next runner", Kind = MenuEntryKind.Label },
                    new MenuEntry { Text = "F3 wireframe, F1 this menu", Kind = MenuEntryKind.Label },
                ],
            },
        ],
    };

    private void Open(MenuEntry menu)
    {
        _path.Push(menu);
        _selected = FirstSelectable(menu);
    }

    private void Activate(MenuEntry entry)
    {
        switch (entry.Kind)
        {
            case MenuEntryKind.Action:
                entry.Run?.Invoke();
                break;
            case MenuEntryKind.Toggle:
                entry.Flip?.Invoke();
                break;
            case MenuEntryKind.Submenu:
                Open(entry);
                break;
            case MenuEntryKind.Label:
                break;
        }
    }

    private static bool IsSelectable(MenuEntry entry) => entry.Kind switch
    {
        MenuEntryKind.Label => false,
        _ => true,
    };

    private static int FirstSelectable(MenuEntry menu) => menu.Entries.FindIndex(IsSelectable);

    /// <summary>Moves to the next selectable line up or down, going round; labels are skipped.</summary>
    private void Move(int step)
    {
        var entries = _path.Peek().Entries;
        if (_selected < 0) return;
        for (var i = 1; i <= entries.Count; i++)
        {
            var index = ((_selected + step * i) % entries.Count + entries.Count) % entries.Count;
            if (!IsSelectable(entries[index])) continue;
            _selected = index;
            return;
        }
    }

    private void DrawRow(IRenderer renderer, MenuEntry entry, RectangleF row, bool selected)
    {
        if (selected) renderer.FillRect(Selected, row);
        var x = row.X + Padding;
        var y = row.Y + 5;
        switch (entry.Kind)
        {
            case MenuEntryKind.Action:
                renderer.Text(entry.Text, 11f, Color.White, x, y);
                break;
            case MenuEntryKind.Toggle:
                var on = entry.IsOn?.Invoke() == true;
                renderer.Text(entry.Text, 11f, Color.White, x, y);
                renderer.Text(on ? "[on]" : "[off]", 11f, on ? Accent : Color.Gray, row.Right - Padding - 44, y, bold: true);
                break;
            case MenuEntryKind.Submenu:
                renderer.Text(entry.Text, 11f, Color.White, x, y);
                renderer.Text("▸", 11f, Color.Silver, row.Right - Padding - 14, y);
                break;
            case MenuEntryKind.Label:
                renderer.Text(entry.Text, 9.5f, Color.Gainsboro, x, y + 2);
                break;
        }
    }

    /// <summary>The width a line needs; a submenu needs as much as its widest line, all the way down.</summary>
    private static float Width(IRenderer renderer, MenuEntry entry) => entry.Kind switch
    {
        MenuEntryKind.Toggle => renderer.MeasureText(entry.Text, 11f).Width + 60,
        MenuEntryKind.Submenu => Math.Max(renderer.MeasureText(entry.Text, 11f).Width + 30, entry.Entries.Select(e => Width(renderer, e)).DefaultIfEmpty(0).Max()),
        MenuEntryKind.Label => renderer.MeasureText(entry.Text, 9.5f).Width,
        _ => renderer.MeasureText(entry.Text, 11f).Width,
    };
}
