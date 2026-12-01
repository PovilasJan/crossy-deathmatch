using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Client;

public class DrawVisitor : IPickupVisitor
{
    private readonly IRenderer _renderer;
    private readonly RectangleF _cell;

    public DrawVisitor(IRenderer renderer, RectangleF cell)
    {
        _renderer = renderer;
        _cell = cell;
    }

    public void VisitHeart(Heart heart)
    {
        _renderer.FillEllipse(Color.FromArgb(255, 228, 232), RectangleF.Inflate(_cell, -_cell.Width * 0.2f, -_cell.Height * 0.2f));
        _renderer.TextCentered("♥", _cell.Height * 0.35f, Color.FromArgb(232, 54, 74), _cell);
    }

    public void VisitShield(Shield shield)
    {
        _renderer.FillEllipse(Color.FromArgb(34, 139, 230), RectangleF.Inflate(_cell, -_cell.Width * 0.2f, -_cell.Height * 0.2f));
        _renderer.OutlineEllipse(Color.White, _cell.Height * 0.06f, RectangleF.Inflate(_cell, -_cell.Width * 0.3f, -_cell.Height * 0.3f));
    }
}
