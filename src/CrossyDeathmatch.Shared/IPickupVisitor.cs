namespace CrossyDeathmatch.Shared;

public interface IPickupVisitor
{
    void VisitHeart(Heart heart);
    void VisitShield(Shield shield);
}
