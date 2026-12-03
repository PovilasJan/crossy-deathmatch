namespace CrossyDeathmatch.Client;

/// <summary>
/// Composite: the component. One line of the in-game menu, whether it runs something, flips a setting, only says
/// something, or opens a submenu; <see cref="GameMenu"/> works with all of them through this.
/// Safe variant: adding and removing lines is only on <see cref="Menu"/>, so it can't be called on a leaf.
/// </summary>
public abstract class MenuComponent(string text)
{
    public const float Padding = 16;
    private static readonly Color Highlight = Color.FromArgb(95, 61, 196);

    public string Text { get; } = text;

    /// <summary>Whether ↑/↓ can stop on this line.</summary>
    public virtual bool Selectable => true;

    /// <summary>Enter or → on this line.</summary>
    public virtual void Activate(GameMenu menu) { }

    public abstract void DrawRow(IRenderer renderer, RectangleF row, bool selected);

    /// <summary>The width this line needs, without the panel's padding.</summary>
    public virtual float Measure(IRenderer renderer) => renderer.MeasureText(Text, 11f).Width;

    protected static void DrawText(IRenderer renderer, string text, RectangleF row, bool selected)
    {
        if (selected) renderer.FillRect(Highlight, row);
        renderer.Text(text, 11f, Color.White, row.X + Padding, row.Y + 5);
    }
}

/// <summary>Composite: a leaf that runs an action.</summary>
public class MenuItem(string text, Action run) : MenuComponent(text)
{
    private readonly Action _run = run;

    public override void Activate(GameMenu menu) => _run();

    public override void DrawRow(IRenderer renderer, RectangleF row, bool selected) => DrawText(renderer, Text, row, selected);
}

/// <summary>Composite: a leaf that flips a setting and shows whether it is on.</summary>
public class ToggleItem(string text, Func<bool> isOn, Action flip) : MenuComponent(text)
{
    private static readonly Color Accent = Color.FromArgb(255, 212, 59);

    private readonly Func<bool> _isOn = isOn;
    private readonly Action _flip = flip;

    public override void Activate(GameMenu menu) => _flip();

    public override void DrawRow(IRenderer renderer, RectangleF row, bool selected)
    {
        var on = _isOn();
        DrawText(renderer, Text, row, selected);
        renderer.Text(on ? "[on]" : "[off]", 11f, on ? Accent : Color.Gray, row.Right - Padding - 44, row.Y + 5, bold: true);
    }

    public override float Measure(IRenderer renderer) => base.Measure(renderer) + 60;
}

/// <summary>Composite: a leaf that only says something; ↑/↓ skip it.</summary>
public class MenuLabel(string text) : MenuComponent(text)
{
    public override bool Selectable => false;

    public override void DrawRow(IRenderer renderer, RectangleF row, bool selected) =>
        renderer.Text(Text, 9.5f, Color.Gainsboro, row.X + Padding, row.Y + 7);

    public override float Measure(IRenderer renderer) => renderer.MeasureText(Text, 9.5f).Width;
}

/// <summary>
/// Composite: the composite. A submenu: a line in its parent, and a list of lines of its own, which may be submenus
/// too. Drawing and measuring it means asking its lines; activating it opens it.
/// </summary>
public class Menu(string text) : MenuComponent(text)
{
    public const float RowHeight = 30;

    private readonly List<MenuComponent> _children = [];

    public int Count => _children.Count;

    public void Add(MenuComponent child) => _children.Add(child);

    public void Remove(MenuComponent child) => _children.Remove(child);

    public MenuComponent GetChild(int index) => _children[index];

    public override void Activate(GameMenu menu) => menu.Open(this);

    public override void DrawRow(IRenderer renderer, RectangleF row, bool selected)
    {
        DrawText(renderer, Text, row, selected);
        renderer.Text("▸", 11f, Color.Silver, row.Right - Padding - 14, row.Y + 5);
    }

    /// <summary>As wide as its widest line, all the way down through its submenus.</summary>
    public override float Measure(IRenderer renderer) =>
        Math.Max(base.Measure(renderer) + 30, _children.Select(c => c.Measure(renderer)).DefaultIfEmpty(0).Max());

    /// <summary>Draws this submenu's lines, one row each, from the top of <paramref name="area"/>.</summary>
    public void Draw(IRenderer renderer, RectangleF area, int selected)
    {
        for (var i = 0; i < _children.Count; i++)
        {
            _children[i].DrawRow(renderer, new RectangleF(area.X, area.Y + i * RowHeight, area.Width, RowHeight), i == selected);
        }
    }
}

/// <summary>
/// The in-game menu (F1 during a round): an overlay drawn over the game screen, worked with the keyboard. The game
/// keeps running underneath. ↑/↓ move, Enter or → opens or runs a line, ← or Backspace goes back, F1 or Esc closes it.
/// Composite: the client. It builds the tree of <see cref="MenuComponent"/>s and only ever talks to them through it.
/// </summary>
public class GameMenu
{
    private const float TitleHeight = 36;
    private const float HintHeight = 30;
    private const string Hint = "↑↓ move   Enter select   ← back   F1 close";
    private const int BenchmarkParticles = 100_000;
    private const string BenchmarkFile = "particle-benchmark.md";
    private static readonly Color Panel = Color.FromArgb(230, 22, 26, 33);

    private readonly GameClient _client;
    private readonly Menu _spectate = new("Spectate");
    private readonly MenuLabel _nobody = new("Only while you're out");
    private readonly Menu _root;
    private readonly Stack<Menu> _path = new();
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

    /// <summary>Goes into a submenu, with the cursor on its first line that can be picked.</summary>
    public void Open(Menu menu)
    {
        _path.Push(menu);
        _selected = FirstSelectable(menu);
    }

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
                if (_selected >= 0) _path.Peek().GetChild(_selected).Activate(this);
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

    /// <summary>
    /// The runners the Spectate submenu offers to follow; empty when the player isn't spectating. Runners who are out
    /// are removed and new ones added, so the others keep their place under the cursor.
    /// </summary>
    public void ShowRunners(IReadOnlyList<string> names)
    {
        for (var i = _spectate.Count - 1; i >= 0; i--)
        {
            var child = _spectate.GetChild(i);
            if (child == _nobody ? names.Count > 0 : !names.Contains(child.Text)) _spectate.Remove(child);
        }
        foreach (var name in names.Where(n => !Lists(_spectate, n)))
        {
            _spectate.Add(new MenuItem(name, () =>
            {
                _client.Follow(name);
                Close();
            }));
        }
        if (_spectate.Count == 0) _spectate.Add(_nobody);

        // The list can change under the player's cursor.
        if (IsOpen && _path.Peek() == _spectate && (_selected >= _spectate.Count || !_spectate.GetChild(Math.Max(0, _selected)).Selectable))
        {
            _selected = FirstSelectable(_spectate);
        }
    }

    public void Draw(IRenderer renderer, Size screen)
    {
        var menu = _path.Peek();
        var title = string.Join("  ›  ", _path.Reverse().Select(m => m.Text));

        // As wide as the widest line anywhere in the menu, so it keeps its size going in and out of submenus.
        var width = Math.Max(_root.Measure(renderer), renderer.MeasureText(title, 9.5f, bold: true).Width) + 2 * MenuComponent.Padding;
        var height = TitleHeight + menu.Count * Menu.RowHeight + HintHeight;
        var panel = new RectangleF((screen.Width - width) / 2, (screen.Height - height) / 2, width, height);

        renderer.FillRect(Panel, panel);
        renderer.Text(title, 9.5f, Color.Silver, panel.X + MenuComponent.Padding, panel.Y + 10, bold: true);
        menu.Draw(renderer, new RectangleF(panel.X, panel.Y + TitleHeight, panel.Width, menu.Count * Menu.RowHeight), _selected);
        renderer.TextCentered(Hint, 8f, Color.Gray, new RectangleF(panel.X, panel.Bottom - HintHeight, panel.Width, HintHeight));
    }

    private Menu Build()
    {
        var graphics = new Menu("Graphics");
        graphics.Add(new ToggleItem("Wireframe (F3)", () => _client.Wireframe, _client.ToggleWireframe));
        graphics.Add(new ToggleItem("Particles", () => _client.Particles.Enabled, () => _client.Particles.Enabled = !_client.Particles.Enabled));
        graphics.Add(new ToggleItem("Flyweight", () => _client.Particles.Types.UseFlyweight, () => _client.Particles.Types.UseFlyweight = !_client.Particles.Types.UseFlyweight));
        graphics.Add(new ToggleItem("Particle stats", () => _client.Particles.ShowStats, () => _client.Particles.ShowStats = !_client.Particles.ShowStats));

        var benchmark = new Menu("Benchmark");
        benchmark.Add(new MenuItem($"Run with {BenchmarkParticles:N0} particles", () => RunBenchmark(benchmark)));

        var help = new Menu("Help");
        help.Add(new MenuLabel("Runner: W A S D or the arrow keys hop"));
        help.Add(new MenuLabel("Mastermind: 1-4 picks an ability, click the map to use it"));
        help.Add(new MenuLabel("Mastermind: Esc or right-click cancels, Z undoes"));
        help.Add(new MenuLabel("Out of lives: Tab follows the next runner"));
        help.Add(new MenuLabel("F3 wireframe, F1 this menu"));

        var root = new Menu("Menu");
        root.Add(new MenuItem("Resume", Close));
        root.Add(graphics);
        root.Add(_spectate);
        root.Add(benchmark);
        root.Add(help);
        return root;
    }

    /// <summary>
    /// Measures the particles with and without the flyweight (the window waits a second or two meanwhile), shows the
    /// results under the Run line in place of the last ones, and saves them next to the client.
    /// </summary>
    private static void RunBenchmark(Menu benchmark)
    {
        var results = ParticleBenchmark.Run(BenchmarkParticles);
        ParticleBenchmark.Save(results, Path.Combine(AppContext.BaseDirectory, BenchmarkFile));
        while (benchmark.Count > 1) benchmark.Remove(benchmark.GetChild(1));
        foreach (var result in results) benchmark.Add(new MenuLabel(ParticleBenchmark.Describe(result)));
        benchmark.Add(new MenuLabel($"Saved as {BenchmarkFile} next to the client"));
    }

    private static bool Lists(Menu menu, string text)
    {
        for (var i = 0; i < menu.Count; i++)
        {
            if (menu.GetChild(i).Text == text) return true;
        }
        return false;
    }

    private static int FirstSelectable(Menu menu)
    {
        for (var i = 0; i < menu.Count; i++)
        {
            if (menu.GetChild(i).Selectable) return i;
        }
        return -1;
    }

    /// <summary>Moves to the next selectable line up or down, going round; labels are skipped.</summary>
    private void Move(int step)
    {
        var menu = _path.Peek();
        if (_selected < 0) return;
        for (var i = 1; i <= menu.Count; i++)
        {
            var index = ((_selected + step * i) % menu.Count + menu.Count) % menu.Count;
            if (!menu.GetChild(index).Selectable) continue;
            _selected = index;
            return;
        }
    }
}
