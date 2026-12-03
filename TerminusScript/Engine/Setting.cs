using System.Text.Json.Nodes;
using Acornima;
using Acornima.Ast;

namespace TerminusScript;

/// <summary>One value a script lets the player set in /tscript instead of in its code, declared in
/// <c>meta.settings</c>: <c>bool</c>, <c>number</c> (<c>min</c>, <c>max</c>, <c>whole</c>), <c>text</c> or
/// <c>choice</c> (<c>choices</c>), <c>sound</c> (one of the 16 chat sounds, 1 to 16) or <c>action</c> with
/// <c>perJob: true</c> (an action row id per job, keyed by the English job abbreviation), each with a <c>default</c>, as SomethingNeedDoing's <c>configs</c>, WeakAuras'
/// custom options and Home Assistant's blueprint inputs declare theirs. The host stores the values and the script reads
/// them from <c>settings</c>.</summary>
public sealed record Setting(
    string Key,
    string Type,
    string Label,
    string Description,
    JsonNode Default,
    double? Min = null,
    double? Max = null,
    bool Whole = false,
    IReadOnlyList<string>? Choices = null,
    bool PerJob = false)
{
    public static readonly string[] Types = ["bool", "number", "text", "choice", "sound", "action"];

    /// <summary>The chat sounds a <c>sound</c> setting picks from: <c>&lt;se.1&gt;</c> to <c>&lt;se.16&gt;</c>.</summary>
    public const int Sounds = 16;

    /// <summary>The value if it fits this setting, else null: a stored value outlives a change to the script.</summary>
    public JsonNode? Accept(JsonNode? value) => Type switch
    {
        "bool" when value is JsonValue v && v.TryGetValue<bool>(out var b) => JsonValue.Create(b),
        "number" when NumberOf(value) is { } n && Fits(n) => JsonValue.Create(n),
        "text" when value is JsonValue v && v.TryGetValue<string>(out var s) => JsonValue.Create(s),
        "choice" when value is JsonValue v && v.TryGetValue<string>(out var c) && Choices!.Contains(c) => JsonValue.Create(c),
        "sound" when NumberOf(value) is { } n && n is >= 1 and <= Sounds && n == Math.Floor(n) => JsonValue.Create(n),
        "action" when value is JsonObject picks => PicksOf(picks),
        _ => null,
    };

    /// <summary>A JSON number however it was made: parsed text holds a JsonElement, but a value created from an int
    /// answers only TryGetValue&lt;int&gt;, not &lt;double&gt;.</summary>
    private static double? NumberOf(JsonNode? value) =>
        value is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
        && double.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? n
            : null;

    /// <summary>An action per job: each key three capital letters (PLD, BST…), each value an action row id.</summary>
    private static JsonObject? PicksOf(JsonObject picks)
    {
        var accepted = new JsonObject();
        foreach (var (job, id) in picks)
        {
            if (job.Length != 3 || !job.All(char.IsAsciiLetterUpper) || NumberOf(id) is not (>= 1 and <= uint.MaxValue and var n) || n != Math.Floor(n))
                return null;
            accepted[job] = n;
        }

        return accepted;
    }

    private bool Fits(double number) =>
        double.IsFinite(number) && (Min is not { } min || number >= min) && (Max is not { } max || number <= max)
        && (!Whole || number == Math.Floor(number));

    /// <summary>What the script sees: each stored value that still fits, else the default.</summary>
    public static JsonObject Resolve(IEnumerable<Setting> settings, IReadOnlyDictionary<string, string> stored)
    {
        var values = new JsonObject();
        foreach (var setting in settings)
            values[setting.Key] = (stored.TryGetValue(setting.Key, out var json) ? setting.Accept(Parse(json)) : null) ?? setting.Default.DeepClone();
        return values;
    }

    private static JsonNode? Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads <c>meta.settings</c>: an object literal of plain literals, refused when a default would not fit
    /// its own setting.</summary>
    public static IReadOnlyList<Setting> Read(ObjectExpression declared)
    {
        var settings = new List<Setting>();
        foreach (var entry in declared.Properties)
        {
            if (entry is not Property { Computed: false, Value: ObjectExpression fields } property)
                throw new FormatException("each meta.settings entry must be a plain object literal");
            var key = Meta.KeyOf(property);
            if (settings.Any(setting => setting.Key == key)) throw new FormatException($"meta.settings.{key} is declared twice");
            string? type = null, label = null, description = null;
            Node? fallback = null;
            double? min = null, max = null;
            var whole = false;
            var perJob = false;
            List<string>? choices = null;
            foreach (var field in fields.Properties)
            {
                if (field is not Property { Computed: false } plain) throw new FormatException($"meta.settings.{key} fields must be plain");
                switch (Meta.KeyOf(plain))
                {
                    case "type": type = Meta.Text(plain.Value, $"meta.settings.{key}.type"); break;
                    case "label": label = Meta.Text(plain.Value, $"meta.settings.{key}.label"); break;
                    case "description": description = Meta.Text(plain.Value, $"meta.settings.{key}.description"); break;
                    case "default": fallback = plain.Value; break;
                    case "min": min = Number(plain.Value) ?? throw new FormatException($"meta.settings.{key}.min must be a number"); break;
                    case "max": max = Number(plain.Value) ?? throw new FormatException($"meta.settings.{key}.max must be a number"); break;
                    case "whole":
                        whole = plain.Value is BooleanLiteral { Value: var w } ? w : throw new FormatException($"meta.settings.{key}.whole must be true or false");
                        break;
                    case "perJob":
                        perJob = plain.Value is BooleanLiteral { Value: var p } ? p : throw new FormatException($"meta.settings.{key}.perJob must be true or false");
                        break;
                    case "choices":
                        choices = plain.Value is ArrayExpression list
                            ? list.Elements.Select(element => element is StringLiteral { Value: var choice }
                                ? choice
                                : throw new FormatException($"meta.settings.{key}.choices must be string literals")).ToList()
                            : throw new FormatException($"meta.settings.{key}.choices must be an array of strings");
                        break;
                    case var other: throw new FormatException($"unknown field {other} in meta.settings.{key}");
                }
            }

            if (type is null || !Types.Contains(type))
                throw new FormatException($"meta.settings.{key}.type must be one of {string.Join(", ", Types)}");
            if ((min is not null || max is not null || whole) && type != "number")
                throw new FormatException($"meta.settings.{key}: min, max and whole are for numbers");
            if (choices is not null != (type == "choice"))
                throw new FormatException($"meta.settings.{key}: choices go with type choice, and it needs them");
            if (choices is [])
                throw new FormatException($"meta.settings.{key}.choices must not be empty");
            if (min > max) throw new FormatException($"meta.settings.{key}: min is above max");
            if (perJob != (type == "action"))
                throw new FormatException($"meta.settings.{key}: an action setting is per job for now, so it needs perJob: true, and only it");

            var setting = new Setting(key, type, label ?? key, description ?? "", JsonValue.Create(0), min, max, whole, choices, perJob);
            JsonNode? value = fallback switch
            {
                null when perJob => new JsonObject(),
                null => throw new FormatException($"meta.settings.{key}.default is required"),
                ObjectExpression perJobDefault => PerJobDefault(perJobDefault, key),
                BooleanLiteral { Value: var b } => (JsonNode)JsonValue.Create(b),
                StringLiteral { Value: var s } => JsonValue.Create(s),
                _ => Number(fallback) is { } n ? JsonValue.Create(n) : null,
            };
            settings.Add(setting with
            {
                Default = setting.Accept(value) ?? throw new FormatException($"meta.settings.{key}.default does not fit a {type}{Bounds(setting)}"),
            });
        }

        return settings;
    }

    private static string Bounds(Setting setting) => setting.Type switch
    {
        "number" => $"{(setting.Min is { } min ? $", at least {min}" : "")}{(setting.Max is { } max ? $", at most {max}" : "")}{(setting.Whole ? ", whole" : "")}",
        "choice" => $" among {string.Join(", ", setting.Choices!)}",
        "sound" => $", a whole number from 1 to {Sounds}",
        "action" => ": an object of job abbreviations (PLD, BST…) to action row ids",
        _ => "",
    };

    private static JsonObject PerJobDefault(ObjectExpression declared, string key)
    {
        var picks = new JsonObject();
        foreach (var entry in declared.Properties)
            picks[entry is Property { Computed: false } pick ? Meta.KeyOf(pick) : throw new FormatException($"meta.settings.{key}.default entries must be plain")] =
                entry is Property { Value: var value } && Number(value) is { } id ? id : throw new FormatException($"meta.settings.{key}.default values must be action row ids");
        return picks;
    }

    private static double? Number(Node node) => node switch
    {
        NumericLiteral { Value: var n } => n,
        UnaryExpression { Operator: Operator.UnaryNegation, Argument: NumericLiteral { Value: var n } } => -n,
        _ => null,
    };
}
