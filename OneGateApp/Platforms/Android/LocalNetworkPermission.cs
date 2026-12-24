namespace NeoOrder.OneGate.Platforms.Android;

internal sealed class LocalNetworkPermission : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions { get; } =
        [("android.permission.ACCESS_LOCAL_NETWORK", true)];
}
