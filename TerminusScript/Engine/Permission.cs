namespace TerminusScript;

public enum Permission
{
    Social,
    Movement,
    Travel,
    Interact,
    Scripts,

    // Grants are stored as these numbers: append, never reorder.
    Combat,
}

public sealed class PermissionException(string message) : InvalidOperationException(message);

public sealed class Caller(string name, IReadOnlySet<Permission> declared, IReadOnlySet<Permission> granted)
{
    public string Name => name;

    public bool Has(Permission permission) => declared.Contains(permission) && granted.Contains(permission);

    public void Require(Permission permission)
    {
        if (!declared.Contains(permission))
            throw new PermissionException($"{name} must declare {permission} in meta.permissions");
        if (!granted.Contains(permission))
            throw new PermissionException($"{name} has no {permission} permission; grant it in /tscript");
    }
}
