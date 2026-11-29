using System.Text.RegularExpressions;
using CrossyDeathmatch.Shared;

namespace CrossyDeathmatch.Server;

/// <summary>
/// Interpreter: the context. What a challenge rule can ask about one runner: score, coins, lives, lane (the
/// furthest one reached), seconds (since the round started) and animal.
/// </summary>
public class ChallengeContext(Player runner, int seconds)
{
    private readonly Player _runner = runner;
    private readonly int _seconds = seconds;

    public int Lookup(string variable) => variable switch
    {
        "score" => _runner.Score,
        "coins" => _runner.Coins,
        "lives" => _runner.Lives,
        "lane" => _runner.MaxLane,
        "seconds" => _seconds,
        _ => throw new ArgumentException($"Unknown variable '{variable}'"),
    };

    public Animal Animal => _runner.Animal;
}

/// <summary>Interpreter: the abstract expression. Every rule of the grammar is one subclass.</summary>
public abstract class Expression
{
    public abstract bool Interpret(ChallengeContext context);
}

// Terminal expressions: they need nothing but the context.

/// <summary>comparison ::= variable ( "&gt;" | "&gt;=" | "&lt;" | "&lt;=" | "=" | "!=" ) number</summary>
public class CompareExpression(string variable, string op, int number) : Expression
{
    private readonly string _variable = variable;
    private readonly string _op = op;
    private readonly int _number = number;

    public override bool Interpret(ChallengeContext context)
    {
        var value = context.Lookup(_variable);
        return _op switch
        {
            ">" => value > _number,
            ">=" => value >= _number,
            "<" => value < _number,
            "<=" => value <= _number,
            "=" => value == _number,
            _ => value != _number,
        };
    }
}

/// <summary>animal ::= "animal" "is" ( "chicken" | "rabbit" | "duck" | "pig" )</summary>
public class AnimalExpression(Animal animal) : Expression
{
    private readonly Animal _animal = animal;

    public override bool Interpret(ChallengeContext context) => context.Animal == _animal;
}

// Nonterminal expressions: they hold other expressions and combine what those return.

/// <summary>and ::= expression "and" expression</summary>
public class AndExpression(Expression left, Expression right) : Expression
{
    private readonly Expression _left = left;
    private readonly Expression _right = right;

    public override bool Interpret(ChallengeContext context) => _left.Interpret(context) && _right.Interpret(context);
}

/// <summary>or ::= expression "or" expression</summary>
public class OrExpression(Expression left, Expression right) : Expression
{
    private readonly Expression _left = left;
    private readonly Expression _right = right;

    public override bool Interpret(ChallengeContext context) => _left.Interpret(context) || _right.Interpret(context);
}

/// <summary>not ::= "not" expression</summary>
public class NotExpression(Expression operand) : Expression
{
    private readonly Expression _operand = operand;

    public override bool Interpret(ChallengeContext context) => !_operand.Interpret(context);
}

/// <summary>
/// Turns a rule's text into its abstract syntax tree. "and" binds tighter than "or", "not" tighter than both, and
/// brackets group:
/// <code>
/// rule   ::= term { "or" term }
/// term   ::= factor { "and" factor }
/// factor ::= "not" factor | "(" rule ")" | comparison | animal
/// </code>
/// </summary>
public class ChallengeParser
{
    private static readonly Regex Token = new(@"\s*(>=|<=|!=|[<>=()]|\w+)", RegexOptions.Compiled);
    private static readonly string[] Variables = ["score", "coins", "lives", "lane", "seconds"];

    private readonly List<string> _tokens;
    private int _position;

    private ChallengeParser(string text)
    {
        _tokens = [];
        var at = 0;
        foreach (Match match in Token.Matches(text))
        {
            if (match.Index != at) throw Error($"can't read '{text[at..].Trim()}'");
            _tokens.Add(match.Groups[1].Value.ToLower());
            at = match.Index + match.Length;
        }
        if (text[at..].Trim().Length > 0) throw Error($"can't read '{text[at..].Trim()}'");
    }

    public static Expression Parse(string text)
    {
        var parser = new ChallengeParser(text);
        var rule = parser.ParseRule();
        if (parser.Peek() is { } extra) throw Error($"unexpected '{extra}'");
        return rule;
    }

    private Expression ParseRule()
    {
        var left = ParseTerm();
        while (Accept("or")) left = new OrExpression(left, ParseTerm());
        return left;
    }

    private Expression ParseTerm()
    {
        var left = ParseFactor();
        while (Accept("and")) left = new AndExpression(left, ParseFactor());
        return left;
    }

    private Expression ParseFactor()
    {
        if (Accept("not")) return new NotExpression(ParseFactor());
        if (Accept("("))
        {
            var inner = ParseRule();
            Expect(")");
            return inner;
        }
        if (Accept("animal"))
        {
            Expect("is");
            var name = Next("an animal");
            return Enum.TryParse<Animal>(name, true, out var animal) && !int.TryParse(name, out _)
                ? new AnimalExpression(animal)
                : throw Error($"'{name}' is not an animal");
        }

        var variable = Next("a variable");
        if (!Variables.Contains(variable)) throw Error($"'{variable}' is not one of {string.Join(", ", Variables)}");
        var op = Next("a comparison");
        if (op is not (">" or ">=" or "<" or "<=" or "=" or "!=")) throw Error($"'{op}' is not a comparison");
        var number = Next("a number");
        return int.TryParse(number, out var value) ? new CompareExpression(variable, op, value) : throw Error($"'{number}' is not a number");
    }

    private string? Peek() => _position < _tokens.Count ? _tokens[_position] : null;

    private bool Accept(string token)
    {
        if (Peek() != token) return false;
        _position++;
        return true;
    }

    private void Expect(string token)
    {
        if (!Accept(token)) throw Error($"expected '{token}'");
    }

    private string Next(string what) => Peek() != null ? _tokens[_position++] : throw Error($"expected {what}");

    private static FormatException Error(string message) => new($"Challenge rule: {message}");
}

/// <summary>A bonus a runner earns once per round, when its rule becomes true for them.</summary>
public class Challenge(string name, int bonus, string text)
{
    public string Name { get; } = name;
    public int Bonus { get; } = bonus;
    public string Text { get; } = text;
    public Expression Rule { get; } = ChallengeParser.Parse(text);
}

/// <summary>
/// Interpreter: the client. The rules are written as text; at start-up each one is parsed once into a tree of
/// expressions, and every tick the active ones are interpreted against each runner.
/// </summary>
public class Challenges
{
    public const int PerRound = 3;

    private static readonly Challenge[] All =
    [
        new("Collector", 15, "coins >= 5"),
        new("Sprinter", 20, "lane >= 25 and seconds <= 40"),
        new("Last breath", 20, "lives = 1 and lane >= 30"),
        new("Greedy start", 10, "coins >= 3 and not lane >= 15"),
        new("Bunny hop", 25, "animal is rabbit and lane >= 40"),
        new("Slow and steady", 20, "(animal is pig or animal is duck) and lane >= 35"),
        new("Marathon", 30, "lane >= 60"),
        new("High roller", 15, "score >= 80 or coins >= 8"),
    ];

    private readonly Dictionary<string, HashSet<Challenge>> _done = new();

    public IReadOnlyList<Challenge> Active { get; private set; } = [];

    /// <summary>Picks this round's challenges and forgets who completed the last round's.</summary>
    public void StartRound()
    {
        Active = All.OrderBy(_ => Random.Shared.Next()).Take(PerRound).ToList();
        _done.Clear();
    }

    /// <summary>The active challenges the runner has just completed; each one is reported only once a round.</summary>
    public List<Challenge> Check(Player runner, int seconds)
    {
        var context = new ChallengeContext(runner, seconds);
        if (!_done.TryGetValue(runner.Id, out var done)) _done[runner.Id] = done = [];
        var completed = Active.Where(c => !done.Contains(c) && c.Rule.Interpret(context)).ToList();
        done.UnionWith(completed);
        return completed;
    }
}
