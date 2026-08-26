using Dalamud.Game.Chat;
using Dalamud.Game.ClientState;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Config;
using Dalamud.Game.DutyState;
using Dalamud.Game.Gui.FlyText;
using Dalamud.Game.Gui.Toast;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Game.Network.Structures;
using Dalamud.Game.Text.SeStringHandling;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace TerminusLogger;

/// <summary>
/// Every game-state event Dalamud offers, funnelled into the log.
///
/// Everything is hooked unconditionally and what reaches disk is the Filter's
/// business, so a kind keeps reporting what it costs even while it is dropped.
/// Per-frame render callbacks (nameplate and agent updates) are excluded --
/// they are not game state and would cost frame time rather than disk.
/// </summary>
public sealed class GameEvents : IDisposable
{
    /// <summary>Every kind the plugin can emit, in the order the settings list
    /// shows them. Declared rather than discovered so a kind can be muted before
    /// it has ever fired; anything missing here still appears once it does, so
    /// forgetting an entry costs ordering rather than visibility.</summary>
    public static readonly string[] Kinds =
    [
        "snapshot",
        "zone",
        "zone_init",
        "instance",
        "map",
        "logout",

        "level",
        "job",
        "unlock",

        "cfpop",
        "duty_start",
        "duty_end",
        "duty_wipe",
        "duty_restart",
        "pvp",

        "chat",
        "log",
        "condition",
        "flytext",

        "inventory",
        "market_buy",

        "toast",
        "toast_quest",
        "toast_error",
        "gameconfig",
    ];

    private readonly Plugin plugin;

    public GameEvents(Plugin plugin)
    {
        this.plugin = plugin;

        Plugin.ClientState.Logout += OnLogout;
        Plugin.ClientState.LevelChanged += OnLevelChanged;
        Plugin.ClientState.ClassJobChanged += OnClassJobChanged;
        Plugin.ClientState.InstanceChanged += OnInstanceChanged;
        Plugin.ClientState.MapIdChanged += OnMapIdChanged;
        Plugin.ClientState.CfPop += OnCfPop;
        Plugin.ClientState.EnterPvP += OnEnterPvP;
        Plugin.ClientState.LeavePvP += OnLeavePvP;
        Plugin.ClientState.ZoneInit += OnZoneInit;
        Plugin.DutyState.DutyStarted += OnDutyStarted;
        Plugin.DutyState.DutyCompleted += OnDutyCompleted;
        Plugin.DutyState.DutyWiped += OnDutyWiped;
        Plugin.DutyState.DutyRecommenced += OnDutyRecommenced;
        Plugin.UnlockState.Unlock += OnUnlock;
        Plugin.ChatGui.LogMessage += OnLogMessage;
        Plugin.GameInventory.InventoryChanged += OnInventoryChanged;
        Plugin.Condition.ConditionChange += OnConditionChange;
        Plugin.ToastGui.Toast += OnToast;
        Plugin.ToastGui.QuestToast += OnQuestToast;
        Plugin.ToastGui.ErrorToast += OnErrorToast;
        Plugin.FlyTextGui.FlyTextCreated += OnFlyText;
        Plugin.MarketBoard.ItemPurchased += OnItemPurchased;
        Plugin.GameConfig.Changed += OnGameConfigChanged;
    }

    public void Dispose()
    {
        Plugin.GameConfig.Changed -= OnGameConfigChanged;
        Plugin.MarketBoard.ItemPurchased -= OnItemPurchased;
        Plugin.FlyTextGui.FlyTextCreated -= OnFlyText;
        Plugin.ToastGui.ErrorToast -= OnErrorToast;
        Plugin.ToastGui.QuestToast -= OnQuestToast;
        Plugin.ToastGui.Toast -= OnToast;
        Plugin.Condition.ConditionChange -= OnConditionChange;
        Plugin.GameInventory.InventoryChanged -= OnInventoryChanged;
        Plugin.ChatGui.LogMessage -= OnLogMessage;
        Plugin.UnlockState.Unlock -= OnUnlock;
        Plugin.DutyState.DutyRecommenced -= OnDutyRecommenced;
        Plugin.DutyState.DutyWiped -= OnDutyWiped;
        Plugin.DutyState.DutyCompleted -= OnDutyCompleted;
        Plugin.DutyState.DutyStarted -= OnDutyStarted;
        Plugin.ClientState.ZoneInit -= OnZoneInit;
        Plugin.ClientState.LeavePvP -= OnLeavePvP;
        Plugin.ClientState.EnterPvP -= OnEnterPvP;
        Plugin.ClientState.CfPop -= OnCfPop;
        Plugin.ClientState.MapIdChanged -= OnMapIdChanged;
        Plugin.ClientState.InstanceChanged -= OnInstanceChanged;
        Plugin.ClientState.ClassJobChanged -= OnClassJobChanged;
        Plugin.ClientState.LevelChanged -= OnLevelChanged;
        Plugin.ClientState.Logout -= OnLogout;
    }

    private void OnLogout(int type, int code) => plugin.Track("logout", new { type, code });

    private void OnInstanceChanged(uint instance) => plugin.Track("instance", new { instance });

    private void OnMapIdChanged(uint map) => plugin.Track("map", new { map });

    private void OnCfPop(ContentFinderCondition cf) => plugin.Track("cfpop", new { content = cf.RowId });

    private void OnEnterPvP() => plugin.Track("pvp", new { active = true });

    private void OnLeavePvP() => plugin.Track("pvp", new { active = false });

    private void OnLevelChanged(uint job, uint level)
    {
        plugin.Track("level", new { job, level });
        plugin.SnapshotNow("level");
    }

    private void OnClassJobChanged(uint job)
    {
        plugin.Track("job", new { job });
        plugin.SnapshotNow("job");
    }

    private void OnZoneInit(ZoneInitEventArgs e) => plugin.Track("zone_init", new
    {
        territory = e.TerritoryType.RowId,
        content = e.ContentFinderCondition.RowId,
        instance = e.Instance,
        weather = e.Weather.RowId,
        festivals = e.ActiveFestivals.Count,
    });

    private void OnDutyStarted(IDutyStateEventArgs a) => Duty("duty_start", a);

    private void OnDutyCompleted(IDutyStateEventArgs a) => Duty("duty_end", a);

    private void OnDutyWiped(IDutyStateEventArgs a) => Duty("duty_wipe", a);

    private void OnDutyRecommenced(IDutyStateEventArgs a) => Duty("duty_restart", a);

    private void Duty(string kind, IDutyStateEventArgs a) => plugin.Track(kind, new
    {
        territory = a.TerritoryType.RowId,
        content = a.ContentFinderCondition.RowId,
        handler = a.EventHandlerId,
    });

    /// The sheet is the whole taxonomy -- Mount, Companion, Emote, Recipe,
    /// Achievement, Quest -- so a row reference is the entire record.
    private void OnUnlock(RowRef row) =>
        plugin.Track("unlock", new { sheet = row.RowType?.Name, row = row.RowId });

    /// The structured twin of a chat line: a sheet row plus its arguments,
    /// rather than the sentence they were formatted into.
    private void OnLogMessage(ILogMessage m)
    {
        var args = new object?[m.ParameterCount];
        for (var i = 0; i < m.ParameterCount; i++)
        {
            if (m.TryGetIntParameter(i, out var n))
                args[i] = n;
            else if (m.TryGetStringParameter(i, out var s))
                args[i] = Convert.ToBase64String(s.Data.Span);
        }

        plugin.Track("log", new
        {
            id = m.LogMessageId,
            src = Entity(m.SourceEntity),
            dst = Entity(m.TargetEntity),
            args,
        });
    }

    private static object? Entity(ILogMessageEntity? e) => e is null ? null : new
    {
        name = Convert.ToBase64String(e.Name.Data.Span),
        player = e.IsPlayer,
        world = e.HomeWorldId,
        obj = e.ObjStrId,
    };

    private void OnInventoryChanged(IReadOnlyCollection<InventoryEventArgs> events)
    {
        foreach (var e in events)
            plugin.Track("inventory", new
            {
                type = e.Type.ToString(),
                item = e.Item.ItemId,
                qty = e.Item.Quantity,
                container = e.Item.ContainerType.ToString(),
                slot = e.Item.InventorySlot,
                hq = e.Item.IsHq,
            });
    }

    private void OnConditionChange(ConditionFlag flag, bool value) =>
        plugin.Track("condition", new { flag = flag.ToString(), value });

    private void OnToast(ref SeString message, ref ToastOptions options, ref bool handled) =>
        Toast("toast", message);

    private void OnQuestToast(ref SeString message, ref QuestToastOptions options, ref bool handled) =>
        Toast("toast_quest", message);

    private void OnErrorToast(ref SeString message, ref bool handled) =>
        Toast("toast_error", message);

    private void Toast(string kind, SeString message) =>
        plugin.Track(kind, new { raw = Encode(message) });

    private void OnFlyText(
        ref FlyTextKind kind, ref int val1, ref int val2, ref SeString text1, ref SeString text2,
        ref uint color, ref uint icon, ref uint damageTypeIcon, ref float yOffset, ref bool handled) =>
        plugin.Track("flytext", new
        {
            kind = kind.ToString(),
            val1,
            val2,
            text1 = Encode(text1),
            text2 = Encode(text2),
            color,
            icon,
        });

    private void OnItemPurchased(IMarketBoardPurchase p) =>
        plugin.Track("market_buy", new { item = p.CatalogId, qty = p.ItemQuantity });

    private void OnGameConfigChanged(object? sender, ConfigChangeEvent e) =>
        plugin.Track("gameconfig", new { option = e.Name });

    private static string? Encode(SeString? s) =>
        s is null ? null : Convert.ToBase64String(s.Encode());
}
