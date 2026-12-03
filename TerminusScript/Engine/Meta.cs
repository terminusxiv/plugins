using Acornima;
using Acornima.Ast;

namespace TerminusScript;

public sealed record Meta(
    string Name,
    string Description,
    IReadOnlyDictionary<Permission, string> Permissions,
    int ActsPerMinute,
    double Radius,
    IReadOnlyList<Setting> Settings)
{
    public const int DefaultActsPerMinute = 6;

    /// <summary>How far a script sees players and enemies unless its meta says otherwise, and the farthest it may ask
    /// for. The game only loads what is near the character, so a larger radius would promise more than it can see.</summary>
    public const double DefaultRadius = 30, MaxRadius = 100;

    public static Meta Read(string source)
    {
        var script = new Parser().ParseScript(source);
        var call = script.Body.FirstOrDefault() is ExpressionStatement { Expression: CallExpression { Callee: Identifier { Name: "meta" } } found }
            ? found
            : throw new FormatException("a script must start with meta({ ... })");
        if (call.Arguments is not [ObjectExpression fields])
            throw new FormatException("meta takes one object literal");

        string? name = null, description = null;
        var permissions = new Dictionary<Permission, string>();
        var actsPerMinute = DefaultActsPerMinute;
        var radius = DefaultRadius;
        IReadOnlyList<Setting> settings = [];
        foreach (var field in fields.Properties)
        {
            if (field is not Property { Computed: false } property) throw new FormatException("meta fields must be plain");
            switch (KeyOf(property))
            {
                case "name": name = Text(property.Value, "name"); break;
                case "description": description = Text(property.Value, "description"); break;
                case "actsPerMinute": actsPerMinute = Count(property.Value, "actsPerMinute"); break;
                case "radius":
                    radius = property.Value is NumericLiteral { Value: > 0 and <= MaxRadius and var yalms }
                        ? yalms
                        : throw new FormatException($"meta.radius must be a number of yalms above 0, at most {MaxRadius}");
                    break;
                case "permissions":
                    if (property.Value is not ObjectExpression wanted) throw new FormatException("meta.permissions must be an object literal");
                    foreach (var entry in wanted.Properties)
                    {
                        if (entry is not Property { Computed: false } reason) throw new FormatException("meta.permissions entries must be plain");
                        var key = KeyOf(reason);
                        if (!Enum.TryParse<Permission>(key, ignoreCase: false, out var permission))
                            throw new FormatException($"unknown permission {key}; known: {string.Join(", ", Enum.GetNames<Permission>())}");
                        permissions[permission] = Text(reason.Value, $"the reason for {key}");
                    }
                    break;
                case "settings":
                    settings = property.Value is ObjectExpression declared
                        ? Setting.Read(declared)
                        : throw new FormatException("meta.settings must be an object literal");
                    break;
                case var other: throw new FormatException($"unknown meta field {other}");
            }
        }

        return new Meta(
            name ?? throw new FormatException("meta.name is required"),
            description ?? "",
            permissions,
            actsPerMinute,
            radius,
            settings);
    }

    internal static string KeyOf(Property property) => property.Key switch
    {
        Identifier identifier => identifier.Name,
        StringLiteral literal => literal.Value,
        _ => throw new FormatException("meta keys must be names or strings"),
    };

    internal static string Text(Node value, string what) =>
        value is StringLiteral literal ? literal.Value : throw new FormatException($"{what} must be a string literal");

    private static int Count(Node value, string what) =>
        value is NumericLiteral { Value: >= 1 and <= 600 and var number } && number == Math.Floor(number)
            ? (int)number
            : throw new FormatException($"{what} must be a whole number from 1 to 600");
}
