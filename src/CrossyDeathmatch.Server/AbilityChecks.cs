using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Server;

/// <summary>What the Mastermind asked for: the request that travels along the chain of checks.</summary>
public class AbilityRequest(Player mastermind, Ability ability, Lane? lane, int column, long now)
{
    public Player Mastermind { get; } = mastermind;
    public Ability Ability { get; } = ability;
    public Lane? Lane { get; } = lane;
    public int Column { get; } = column;
    public long Now { get; } = now;
    public string Name => Rules.Name(Ability);
}

/// <summary>
/// Chain of Responsibility: the handler. Each handler either answers the request, with the reason it is refused,
/// or passes it on to the next one. A request that comes out of the end of the chain unanswered (null) is allowed.
/// </summary>
public interface IAbilityHandler
{
    /// <summary>Returns <paramref name="handler"/>, so a chain can be built as a.SetNext(b).SetNext(c).</summary>
    IAbilityHandler SetNext(IAbilityHandler handler);

    string? Handle(AbilityRequest request);
}

/// <summary>Chain of Responsibility: the base handler. Keeps the link to the next handler and passes requests on.</summary>
public abstract class AbilityHandler : IAbilityHandler
{
    private IAbilityHandler? _next;

    public IAbilityHandler SetNext(IAbilityHandler handler)
    {
        _next = handler;
        return handler;
    }

    public virtual string? Handle(AbilityRequest request) => _next?.Handle(request);
}

// The concrete handlers. Each checks one thing and refuses the request, or leaves it to the next handler.

public class RechargeCheck : AbilityHandler
{
    public override string? Handle(AbilityRequest request) =>
        request.Now < request.Mastermind.ReadyAt[(int)request.Ability] ? $"{request.Name} is recharging" : base.Handle(request);
}

public class EnergyCheck : AbilityHandler
{
    public override string? Handle(AbilityRequest request) =>
        request.Mastermind.Energy < Rules.Cost(request.Ability) ? $"Not enough energy for {request.Name}" : base.Handle(request);
}

/// <summary>Cars only go on roads and foxes only on grass. Rain needs no target, so it is passed on.</summary>
public class TargetCheck : AbilityHandler
{
    public override string? Handle(AbilityRequest request)
    {
        if (request.Ability == Ability.Rain) return base.Handle(request);
        if (request.Lane is not { } lane) return $"Pick a lane for {request.Name}";
        return Rules.WorksOn(request.Ability, lane.Type) ? base.Handle(request) : $"{request.Name} doesn't work on {lane.Type.ToString().ToLower()}";
    }
}

/// <summary>The first lanes, where the runners start, are a safe zone: nothing can be sent there. Rain falls everywhere.</summary>
public class SafeZoneCheck : AbilityHandler
{
    public override string? Handle(AbilityRequest request) =>
        request.Ability != Ability.Rain && request.Lane is { } lane && lane.Index < Game.StartLanes
            ? "The start area is a safe zone"
            : base.Handle(request);
}
