using System;
using UnityEngine;

public class NetPackageWeaponSwap : NetPackage
{
    private int entityId;
    private string item;

    public NetPackageWeaponSwap Setup(EntityAlive _entity, string _item)
    {
        if (_entity == null)
        {
            Log.Out("WeaponSwap Entity null");
            Log.Out(Environment.StackTrace);
            return null;
        }
        entityId = _entity.entityId;
        item = _item;
        return this;
    }

    public override void read(PooledBinaryReader _reader)
    {
        entityId = _reader.ReadInt32();
        item = _reader.ReadString();
    }

    public override void write(PooledBinaryWriter _writer)
    {
        base.write(_writer);
        _writer.Write(entityId);
        _writer.Write(item);
    }

    public override void ProcessPackage(World _world, GameManager _callbacks)
    {
        if (_world == null)
        {
            return;
        }

        var entityAlive = _world.GetEntity(entityId) as EntityAlive;
        if (!entityAlive) return;
        var itemValue = ItemClass.GetItem(item);

        // The ItemValue overload, not UpdateWeapon(string): the string one sends this package
        // again, which would bounce the swap between server and clients.
        if (entityAlive is EntityAliveSDX v3)
            v3.UpdateWeapon(itemValue);
        else if (entityAlive is EntityAliveSDXV4 v4)
            v4.UpdateWeapon(itemValue);
        else
            return;

        // If you are the server, relay the weapon it actually holds now, not the one asked for:
        // the server falls back to the default when the NPC does not have it, and clients no
        // longer fall back on their own (they cannot see the server's bag). It goes to every
        // client, the requester included, so a refused swap is corrected there too; a client
        // that already holds it returns early in UpdateWeapon and does not relay.
        if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
        {
            var held = entityAlive.inventory?.holdingItem?.GetItemName();
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(
                NetPackageManager.GetPackage<NetPackageWeaponSwap>().Setup(entityAlive, string.IsNullOrEmpty(held) ? item : held),
                false, -1, -1);
        }
    }

}