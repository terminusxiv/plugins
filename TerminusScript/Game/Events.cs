using System.Text.Json.Nodes;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Game.DutyState;
using Lumina.Excel.Sheets;

namespace TerminusScript;

/// <summary>The game events Dalamud reports, turned into script events. Chat from our own echo channel is never passed
/// on, so a script can't react to its own log lines.</summary>
public sealed class Events : IDisposable
{
    private static readonly HashSet<XivChatType> Channels =
    [
        XivChatType.Say, XivChatType.Shout, XivChatType.Yell, XivChatType.TellIncoming, XivChatType.Party,
        XivChatType.CrossParty, XivChatType.Alliance, XivChatType.FreeCompany, XivChatType.SystemMessage,
    ];

    private readonly PlayerIds ids;
    private readonly System.Action<string, JsonObject> raise;
    private readonly System.Action login;
    private readonly System.Action logout;

    public Events(PlayerIds ids, System.Action<string, JsonObject> raise, System.Action login, System.Action logout)
    {
        this.ids = ids;
        this.raise = raise;
        this.login = login;
        this.logout = logout;
        Plugin.ClientState.TerritoryChanged += OnTerritory;
        Plugin.ClientState.Login += OnLogin;
        Plugin.ClientState.Logout += OnLogout;
        Plugin.ClientState.ClassJobChanged += OnClassJob;
        Plugin.ClientState.LevelChanged += OnLevel;
        Plugin.ClientState.InstanceChanged += OnInstance;
        Plugin.ClientState.CfPop += OnDutyPop;
        Plugin.Condition.ConditionChange += OnCondition;
        Plugin.DutyState.DutyStarted += OnDutyStarted;
        Plugin.DutyState.DutyWiped += OnDutyWiped;
        Plugin.DutyState.DutyRecommenced += OnDutyRecommenced;
        Plugin.DutyState.DutyCompleted += OnDutyCompleted;
        Plugin.Chat.ChatMessage += OnChat;
    }

    public void Dispose()
    {
        Plugin.ClientState.TerritoryChanged -= OnTerritory;
        Plugin.ClientState.Login -= OnLogin;
        Plugin.ClientState.Logout -= OnLogout;
        Plugin.ClientState.ClassJobChanged -= OnClassJob;
        Plugin.ClientState.LevelChanged -= OnLevel;
        Plugin.ClientState.InstanceChanged -= OnInstance;
        Plugin.ClientState.CfPop -= OnDutyPop;
        Plugin.Condition.ConditionChange -= OnCondition;
        Plugin.DutyState.DutyStarted -= OnDutyStarted;
        Plugin.DutyState.DutyWiped -= OnDutyWiped;
        Plugin.DutyState.DutyRecommenced -= OnDutyRecommenced;
        Plugin.DutyState.DutyCompleted -= OnDutyCompleted;
        Plugin.Chat.ChatMessage -= OnChat;
    }

    private void OnTerritory(uint territory) => raise("territory", new JsonObject
    {
        ["territoryId"] = territory,
        ["territory"] = Plugin.Sheet<TerritoryType>().TryGetRow(territory, out var row) ? row.PlaceName.Value.Name.ExtractText() : null,
    });

    private void OnLogin()
    {
        login();
        raise("login", []);
    }

    private void OnLogout(int type, int code)
    {
        raise("logout", []);
        logout();
    }

    private void OnClassJob(uint classJob) => raise("job", new JsonObject { ["jobId"] = classJob, ["job"] = Job(classJob) });

    private void OnLevel(uint classJob, uint level) =>
        raise("level", new JsonObject { ["jobId"] = classJob, ["job"] = Job(classJob), ["level"] = level });

    private void OnInstance(uint instance) => raise("instance", new JsonObject { ["instance"] = instance });

    private void OnDutyPop(ContentFinderCondition duty) =>
        raise("duty", new JsonObject { ["what"] = "popped", ["dutyId"] = duty.RowId, ["duty"] = duty.Name.ExtractText() });

    private static string? Job(uint classJob) => Plugin.Sheet<ClassJob>().TryGetRow(classJob, out var row) ? row.Abbreviation.ExtractText() : null;

    private void OnCondition(ConditionFlag flag, bool value)
    {
        raise("condition", new JsonObject { ["flag"] = flag.ToString(), ["value"] = value });
        if (flag == ConditionFlag.InCombat) raise("combat", new JsonObject { ["started"] = value });
    }

    private void OnDutyStarted(IDutyStateEventArgs args) => Duty("started");

    private void OnDutyWiped(IDutyStateEventArgs args) => Duty("wiped");

    private void OnDutyRecommenced(IDutyStateEventArgs args) => Duty("recommenced");

    private void OnDutyCompleted(IDutyStateEventArgs args) => Duty("completed");

    private void Duty(string what) => raise("duty", new JsonObject { ["what"] = what });

    private void OnChat(IHandleableChatMessage message)
    {
        if (!Channels.Contains(message.LogKind)) return;
        var sender = message.Sender.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        raise("chat", new JsonObject
        {
            ["channel"] = message.LogKind.ToString(),
            ["sender"] = sender is null ? null : ids.Of(sender.PlayerName, sender.World.RowId),
            ["name"] = sender?.PlayerName,
            ["world"] = sender is null ? null : PlayerIds.WorldName(sender.World.RowId),
            ["text"] = message.Message.TextValue,
            ["untrusted"] = true,
        });
    }
}
