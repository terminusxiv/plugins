using System.Numerics;

namespace TerminusHunter;

/// <summary>
/// Walking to a target, by asking vnavmesh to do it.
///
/// Pathfinding a whole zone is not something to reimplement, and vnavmesh
/// already exposes it over IPC. It is an optional dependency in the real sense:
/// if it is not installed the walk button is simply absent, and nothing else
/// here changes.
/// </summary>
public static class Travel
{
    /// Set once the first call proves vnavmesh is absent, so a missing plugin
    /// costs one exception rather than one per frame.
    private static bool missing;

    public static bool Available => !missing && Ready();

    public static void To(Vector3 position)
    {
        try
        {
            Plugin.PluginInterface
                .GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo")
                .InvokeFunc(position, false);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "vnavmesh refused the move");
        }
    }

    public static void Stop()
    {
        try
        {
            Plugin.PluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "vnavmesh refused the stop");
        }
    }

    /// <summary>True only when vnavmesh is loaded and has a mesh for this zone.
    /// Asking is the check: an absent plugin throws rather than answering.</summary>
    private static bool Ready()
    {
        try
        {
            return Plugin.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc();
        }
        catch
        {
            missing = true;
            return false;
        }
    }
}
