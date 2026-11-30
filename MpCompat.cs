using System;
using System.Reflection;
using UnityEngine;

namespace EmergencyEvasion
{
    /// <summary>
    /// Together integration. Detection is retried because plugins load in an
    /// arbitrary order. The block-request packet is the same one Together's own
    /// client-side item placement uses, so the host applies it even when the
    /// host does not run this mod.
    /// </summary>
    internal static class MpCompat
    {
        private static bool _resolved;
        private static MethodInfo _isClient;
        private static MethodInfo _isServer;
        private static MethodInfo _flushChangedBlocks;

        private static bool _packetResolved;
        private static MethodInfo _tryGetSyncInfo;
        private static MethodInfo _createWriter;
        private static MethodInfo _putUshort;
        private static MethodInfo _putVector2;
        private static MethodInfo _clientSend;
        private static ushort _itemPlaceBlockId;
        private static object _deliveryReliable;
        private static bool _packetErrorLogged;

        public static bool IsClientOnly()
        {
            if (!Resolve()) return false;
            try
            {
                object client = _isClient.Invoke(null, null);
                object server = _isServer.Invoke(null, null);
                return client is bool && (bool)client && server is bool && !(bool)server;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsNetworkActive()
        {
            if (!Resolve()) return false;
            try
            {
                object client = _isClient.Invoke(null, null);
                object server = _isServer.Invoke(null, null);
                return (client is bool && (bool)client) || (server is bool && (bool)server);
            }
            catch
            {
                return false;
            }
        }

        public static void FlushBlockChanges()
        {
            if (!Resolve()) return;
            try
            {
                if (_flushChangedBlocks == null)
                {
                    Type patch = FindType("Together.WorldGeneration_SetBlock_MultiplayerPatch");
                    if (patch != null)
                    {
                        _flushChangedBlocks = patch.GetMethod(
                            "FlushChangedBlocks",
                            BindingFlags.Public | BindingFlags.Static);
                    }
                }
                if (_flushChangedBlocks != null) _flushChangedBlocks.Invoke(null, null);
            }
            catch
            {
            }
        }

        /// <summary>
        /// Send Together's SERVER_ItemPlaceBlock request: (ushort item syncId, Vector2 worldPos).
        /// The server validates conscious/reach and places the block, consuming the item.
        /// </summary>
        public static bool SendItemPlaceBlock(Item item, Vector2 worldPos)
        {
            if (item == null) return false;
            if (!ResolvePacket()) return false;

            try
            {
                object[] args = new object[] { item, null };
                bool ok = (bool)_tryGetSyncInfo.Invoke(null, args);
                object syncInfo = args[1];
                if (!ok || syncInfo == null) return false;

                object syncId = syncInfo.GetType().GetProperty("syncId").GetValue(syncInfo);
                if (syncId == null) return false;

                FieldInfo idField = syncId.GetType().GetField("id");
                ushort id = idField != null
                    ? Convert.ToUInt16(idField.GetValue(syncId))
                    : Convert.ToUInt16(syncId);

                object writer = _createWriter.Invoke(null, new object[] { _itemPlaceBlockId });
                _putUshort.Invoke(writer, new object[] { id });
                _putVector2.Invoke(writer, new object[] { worldPos });
                _clientSend.Invoke(null, new object[] { _deliveryReliable, writer });
                return true;
            }
            catch (Exception e)
            {
                if (!_packetErrorLogged)
                {
                    _packetErrorLogged = true;
                    EmergencyEvasionPlugin.Warn("发送放块请求失败: " + e.Message);
                }
                return false;
            }
        }

        private static bool Resolve()
        {
            if (_resolved) return true;

            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Type multiplayer = assemblies[i].GetType("Together.Multiplayer");
                    if (multiplayer == null) continue;

                    MethodInfo server = multiplayer.GetMethod(
                        "IsNetworkActiveAndIsServer",
                        BindingFlags.Public | BindingFlags.Static);
                    MethodInfo client = multiplayer.GetMethod(
                        "IsNetworkActiveAndIsClient",
                        BindingFlags.Public | BindingFlags.Static);

                    if (server == null || client == null) continue;

                    _isServer = server;
                    _isClient = client;
                    _resolved = true;
                    return true;
                }
            }
            catch
            {
            }

            return false; // retry on the next call
        }

        private static bool ResolvePacket()
        {
            if (_packetResolved) return true;

            try
            {
                Type net = FindType("Together.Net");
                Type itemSync = FindType("Together.ItemSync");
                Type syncInfo = FindType("Together.SyncInfo");
                Type msgId = FindType("Together.NetmsgId");
                Type delivery = FindType("LiteNetLib.DeliveryMethod");
                Type writerType = FindType("LiteNetLib.Utils.NetDataWriter");
                if (net == null || itemSync == null || syncInfo == null ||
                    msgId == null || delivery == null || writerType == null)
                {
                    return false; // Together not fully loaded yet; retry later
                }

                _tryGetSyncInfo = itemSync.GetMethod(
                    "TryGetSyncInfo",
                    new Type[] { typeof(Item), syncInfo.MakeByRefType() });
                if (_tryGetSyncInfo == null) return false;

                MethodInfo[] netMethods = net.GetMethods(BindingFlags.Public | BindingFlags.Static);
                for (int i = 0; i < netMethods.Length; i++)
                {
                    MethodInfo m = netMethods[i];
                    if (m.Name == "CreateWriter" && m.GetParameters().Length == 1 &&
                        m.GetParameters()[0].ParameterType == typeof(ushort))
                    {
                        _createWriter = m;
                    }
                    else if (m.Name == "Client_Send" && m.GetParameters().Length == 2 &&
                             m.GetParameters()[1].ParameterType.Name.Contains("NetDataWriter"))
                    {
                        _clientSend = m;
                    }
                }

                _putUshort = writerType.GetMethod("Put", new Type[] { typeof(ushort) });
                _putVector2 = writerType.GetMethod("Put", new Type[] { typeof(Vector2) });
                if (_createWriter == null || _clientSend == null || _putUshort == null || _putVector2 == null)
                {
                    return false;
                }

                object msg = Enum.Parse(msgId, "SERVER_ItemPlaceBlock");
                _itemPlaceBlockId = Convert.ToUInt16(msg);
                _deliveryReliable = Enum.Parse(delivery, "ReliableUnordered");

                _packetResolved = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static Type FindType(string fullName)
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type type = assemblies[i].GetType(fullName);
                if (type != null) return type;
            }
            return null;
        }
    }
}
