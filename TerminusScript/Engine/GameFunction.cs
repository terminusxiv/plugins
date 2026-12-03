using System.Text.Json.Nodes;

namespace TerminusScript;

/// <summary>A function scripts call by name. <see cref="Acts"/> marks one that changes game state: it counts against the
/// action budget, and its implementation must start with <see cref="Caller.Require"/>.</summary>
public sealed record GameFunction(
    string Name,
    bool Acts,
    Func<Caller, JsonArray, CancellationToken, Task<JsonNode?>> Call);

/// <summary>A function scripts call by name that reads the game and returns at once, from a snapshot; never changes
/// anything, so it needs no permission.</summary>
public sealed record GameRead(string Name, Func<JsonArray, JsonNode?> Read);
