using System.Text.Json.Serialization;

namespace CrossyDeathmatch.Shared;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(Heart), "heart")]
[JsonDerivedType(typeof(Shield), "shield")]
public abstract class Pickup
{
    public int X { get; set; }

    public abstract void Accept(IPickupVisitor visitor);
}

public class Heart : Pickup
{
    public override void Accept(IPickupVisitor visitor) => visitor.VisitHeart(this);
}

public class Shield : Pickup
{
    public override void Accept(IPickupVisitor visitor) => visitor.VisitShield(this);
}
