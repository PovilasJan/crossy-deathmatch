using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Client;

/// <summary>
/// The screen between the end of a round and the lobby: the winner, the ranking and the awards. It isn't a
/// <see cref="GameView"/>, because once the round is over the server has cleared the map.
/// </summary>
public class ResultsView
{
    private const float ColumnWidth = 180;
    private static readonly Color Background = Color.FromArgb(22, 26, 33);
    private static readonly Color Panel = Color.FromArgb(38, 44, 54);
    private static readonly Color Accent = Color.FromArgb(255, 212, 59);

    public void Draw(IRenderer renderer, GameState state, Size screen, int secondsLeft)
    {
        renderer.Clear(Background);

        // The result starts with the winner and the ranking; the death statistics after the first blank line
        // stay in the lobby.
        var lines = (state.Result ?? "").Split("\n\n")[0].Split('\n');
        var y = 50f;
        renderer.TextCentered(lines[0], 20f, Accent, new RectangleF(0, y, screen.Width, 44));
        y += 64;
        foreach (var line in lines.Skip(1))
        {
            renderer.TextCentered(line, 12f, Color.White, new RectangleF(0, y, screen.Width, 26));
            y += 28;
        }

        if (state.Awards.Count > 0)
        {
            var left = screen.Width / 2f - 1.5f * ColumnWidth;
            y += 24;
            renderer.FillRect(Panel, new RectangleF(left - 10, y - 6, 3 * ColumnWidth + 20, 38 + state.Awards.Count * 30));
            DrawRow(renderer, ["Award", "Runner", "Result"], left, y, Color.Silver);
            y += 32;
            foreach (var award in state.Awards)
            {
                DrawRow(renderer, [award.Award, award.Runner, award.Result], left, y, Color.White);
                y += 30;
            }
        }

        var footer = new RectangleF(0, screen.Height - 60, screen.Width, 30);
        renderer.TextCentered($"Back to the lobby in {secondsLeft}s - press any key to go now", 9.5f, Color.Gainsboro, footer);
    }

    private static void DrawRow(IRenderer renderer, string[] cells, float left, float y, Color color)
    {
        for (var i = 0; i < cells.Length; i++)
        {
            renderer.TextCentered(cells[i], 11f, color, new RectangleF(left + i * ColumnWidth, y, ColumnWidth, 26));
        }
    }
}
