using JetBrains.Annotations;

/// <summary>
/// Server to clients: every fire has been cleared (fireclear). Each client drops its own fire map,
/// particles, smoke and lights. There is deliberately no client-to-server direction: a client
/// asks through the fireclear console command, which runs on the server with its permission check.
/// </summary>
[UsedImplicitly]
public class NetPackageFireClearAll : NetPackage
{
    public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

    public NetPackageFireClearAll Setup()
    {
        return this;
    }

    public override void read(PooledBinaryReader br)
    {
    }

    public override void write(PooledBinaryWriter bw)
    {
        base.write(bw);
    }

    public override void ProcessPackage(World world, GameManager callbacks)
    {
        if (world == null) return;
        FireManager.Instance?.ResetLocal();
    }
}
