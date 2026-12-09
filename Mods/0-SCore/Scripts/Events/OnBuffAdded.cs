using System;
using HarmonyLib;
using UnityEngine;


public static class EventOnBuffAdded {
    public delegate void OnBuffAdded(BuffClass buffClass);

    public static event OnBuffAdded BuffAdded;

    [HarmonyPatch(typeof(EntityBuffs))]
    [HarmonyPatch(nameof(EntityBuffs.AddBuff))]
    // v3.5 added a trailing string _instigatorItemName to both AddBuff overloads. The overload
    // without a position forwards to this one, so patching it still catches every buff added.
    [HarmonyPatch(new Type[] { typeof(string), typeof(Vector3i), typeof(int), typeof(bool), typeof(bool), typeof(float), typeof(string) })]
    public class BuffManagerAddBuff {
        private static void Prefix(string _name) {
            if (string.IsNullOrEmpty(_name)) return;
            foreach (var buffName in _name.Split(','))
            {
                var buff = BuffManager.GetBuff(buffName);
                if (buff == null) continue;

                BuffAdded?.Invoke(buff);
            }
        }
    }
}