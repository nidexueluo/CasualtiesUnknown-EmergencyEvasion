using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace EmergencyEvasion
{
    internal struct PlaceableChoice
    {
        public Item item;
        public ushort block;
        public float cost;
    }

    internal static class EmergencyPlacement
    {
        private const ushort ScrapBlock = 3;
        private const ushort ScaffoldBlock = 21;

        private static float _lastNoItemLog;
        private static float _lastUnableLog;
        private static bool _loggedClient;
        private static readonly System.Collections.Generic.Dictionary<int, float> CannonAttempts =
            new System.Collections.Generic.Dictionary<int, float>();
        private static readonly System.Collections.Generic.Dictionary<int, float> HostTurretAttempts =
            new System.Collections.Generic.Dictionary<int, float>();
        private static readonly System.Collections.Generic.Dictionary<int, float> ClientTurretAttempts =
            new System.Collections.Generic.Dictionary<int, float>();

        private static Body LocalPlayer
        {
            get { return PlayerCamera.main != null ? PlayerCamera.main.body : null; }
        }

        // ---------- 炮塔 / 天花板炮塔：开火瞬间拦截 ----------

        public static void OnShoot(FireInfo info)
        {
            if (info == null || info.ignoreTrans == null) return;
            if (!EmergencyEvasionPlugin.Enabled.Value) return;

            string threatName;
            if (!IsTurretShooter(info.ignoreTrans, out threatName)) return;

            if (MpCompat.IsClientOnly())
            {
                TryClientShootRequest(info);
                return;
            }

            Vector2 dir = info.dir;
            if (dir.sqrMagnitude < 0.0001f) return;
            dir.Normalize();

            Body target;
            Vector2 entry;
            if (!TryGetPlayerShotEntry(info, dir, out target, out entry)) return;
            if (!CanActNow(target)) return;

            bool local = IsLocalBody(target);
            PlaceableChoice choice;
            if (!TryFindPlaceableForTarget(target, out choice)) return;
            if (local && target.HoldingItem(choice.item) && !EnsureMainHand(target, ref choice)) return;

            Vector2 probe = entry - dir * 0.8f;
            for (int i = 0; i < 4; i++)
            {
                Vector2Int cell = WorldGeneration.world.WorldToBlockPos(probe);
                if (!CellBlocksCreature(cell) && TryPlace(target, choice, cell, local))
                {
                    EmergencyEvasionPlugin.Log(
                        threatName + (local ? "：" : "（队友）：") +
                        "放置 1 格 " + choice.item.id + " @ " + cell);
                    return;
                }
                probe -= dir * 0.5f;
            }
        }

        private static bool TryGetPlayerShotEntry(
            FireInfo info, Vector2 dir, out Body target, out Vector2 entry)
        {
            return TryGetNearestPlayerHit(info.pos, dir, info.ignoreTrans, out target, out entry);
        }

        private static void TryClientShootRequest(FireInfo info)
        {
            Body me = LocalPlayer;
            if (me == null || !me.alive || !me.conscious) return;

            Vector2 dir = info.dir;
            if (dir.sqrMagnitude < 0.0001f) return;
            dir.Normalize();

            Body target;
            Vector2 entry;
            if (!TryGetNearestPlayerHit(info.pos, dir, info.ignoreTrans, out target, out entry)) return;
            if (target != me) return;
            if (RayBlockedBefore(info.pos, entry, info.ignoreTrans)) return;

            PlaceableChoice choice;
            if (!TryFindPlaceableThorough(me, out choice)) return;

            Vector2 probe = entry - dir * 0.8f;
            for (int i = 0; i < 4; i++)
            {
                Vector2Int cell = WorldGeneration.world.WorldToBlockPos(probe);
                if (!CellBlocksCreature(cell) &&
                    MpCompat.SendItemPlaceBlock(choice.item, WorldGeneration.world.BlockToWorldPos(cell)))
                {
                    EmergencyEvasionPlugin.Log(
                        "客机请求炮塔放块（开火时）：1 格 " + choice.item.id + " @ " + cell);
                    return;
                }
                probe -= dir * 0.5f;
            }
        }

        private static bool TryGetNearestPlayerHit(
            Vector2 origin, Vector2 dir, Transform ignore, out Body target, out Vector2 entry)
        {
            target = null;
            entry = Vector2.zero;

            RaycastHit2D[] hits = Physics2D.RaycastAll(
                origin, dir, 200f,
                LayerMask.GetMask("Ground", "Body", "Limb"));

            float groundDist = float.MaxValue;
            float bodyDist = float.MaxValue;
            Body nearestBody = null;
            Vector2 nearestPoint = Vector2.zero;

            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit2D hit = hits[i];
                if (hit.collider == null) continue;
                if (ignore != null)
                {
                    Transform tr = hit.collider.transform;
                    if (tr == ignore || tr.IsChildOf(ignore) || ignore.IsChildOf(tr)) continue;
                }
                if (hit.distance < 0.05f) continue;

                if (hit.collider.gameObject.layer == 6)
                {
                    if (hit.distance < groundDist) groundDist = hit.distance;
                    continue;
                }

                Body hitBody;
                if (Utils.GetBody(hit.collider.gameObject, out hitBody) && hit.distance < bodyDist)
                {
                    bodyDist = hit.distance;
                    nearestBody = hitBody;
                    nearestPoint = hit.point;
                }
            }

            if (nearestBody != null && IsPlayerBody(nearestBody) && bodyDist < groundDist)
            {
                target = nearestBody;
                entry = nearestPoint;
                return true;
            }
            return false;
        }

        private static bool IsTurretShooter(Transform shooter, out string name)
        {
            name = "炮塔";
            if (shooter == null) return false;
            if (shooter.GetComponent<TurretScript>() != null) return true;
            if (shooter.GetComponent<CeilingTurret>() != null)
            {
                name = "天花板炮塔";
                return true;
            }
            if (shooter.GetComponentInParent<TurretScript>() != null) return true;
            if (shooter.GetComponentInParent<CeilingTurret>() != null)
            {
                name = "天花板炮塔";
                return true;
            }
            return false;
        }

        private static bool IsPartOfShooter(Transform shooter, RaycastHit2D hit)
        {
            if (hit.collider == null) return true;
            Transform tr = hit.collider.transform;
            return tr == shooter || tr.IsChildOf(shooter) || shooter.IsChildOf(tr);
        }

        private static bool RayBlockedBefore(Vector2 origin, Vector2 end, Transform shooter)
        {
            RaycastHit2D[] hits = Physics2D.LinecastAll(origin, end, LayerMask.GetMask("Ground"));
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider == null) continue;
                Transform tr = hits[i].collider.transform;
                if (shooter != null &&
                    (tr == shooter || tr.IsChildOf(shooter) || shooter.IsChildOf(tr)))
                {
                    continue;
                }
                if (hits[i].distance > 0.2f) return true;
            }
            return false;
        }

        // ---------- 音波炮 ----------

        /// <summary>单人/旧版音波炮：WarnSoundCannon 只通知本地玩家。</summary>
        public static void OnSoundCannonWarn(Vector2 cannonPos)
        {
            if (!EmergencyEvasionPlugin.Enabled.Value) return;
            if (MpCompat.IsClientOnly())
            {
                if (EmergencyEvasionPlugin.Instance != null)
                {
                    EmergencyEvasionPlugin.Instance.StartCoroutine(ClientCannonRequests(cannonPos));
                }
                return;
            }
            // 联机时由 CannonScanner 统一处理所有玩家，避免只保护本地玩家。
            if (MpCompat.IsNetworkActive()) return;
            if (EmergencyEvasionPlugin.Instance == null) return;
            EmergencyEvasionPlugin.Instance.StartCoroutine(DefendAgainstCannon(cannonPos));
        }

        /// <summary>联机（主机）提前扫描炮塔：替远程队友预判放块，避免最后一瞬来不及。</summary>
        public static IEnumerator HostTurretScanner()
        {
            while (true)
            {
                yield return new WaitForSeconds(0.2f);

                try
                {
                    if (!EmergencyEvasionPlugin.Enabled.Value) continue;
                    if (MpCompat.IsClientOnly()) continue;
                    if (!MpCompat.IsNetworkActive()) continue; // 单人由 Shoot 前缀处理

                    TurretScript[] turrets = UnityEngine.Object.FindObjectsOfType<TurretScript>();
                    for (int i = 0; i < turrets.Length; i++)
                    {
                        TurretScript turret = turrets[i];
                        if (turret == null || turret.barrel == null) continue;
                        // 只处理真正进入 beep 状态的炮塔
                        if (!turret.didBeep || turret.timeSinceFired <= 14f) continue;
                        Vector2 dir = turret.transform.right * turret.transform.localScale.x;
                        ScanHostTurret(turret.GetInstanceID(), turret.transform,
                            turret.barrel.position, dir);
                    }

                    CeilingTurret[] ceilings = UnityEngine.Object.FindObjectsOfType<CeilingTurret>();
                    for (int i = 0; i < ceilings.Length; i++)
                    {
                        CeilingTurret ceiling = ceilings[i];
                        if (ceiling == null || ceiling.lowerGun == null) continue;
                        if (!IsCeilingActive(ceiling)) continue;
                        Vector2 dir = -ceiling.lowerGun.up;
                        ScanHostTurret(ceiling.GetInstanceID(), ceiling.transform,
                            ceiling.lowerGun.position, dir);
                    }
                }
                catch (Exception e)
                {
                    EmergencyEvasionPlugin.Warn("炮塔预判扫描异常: " + e.Message);
                }
            }
        }

        private static void ScanHostTurret(
            int id, Transform shooter, Vector2 origin, Vector2 dir)
        {
            if (dir.sqrMagnitude < 0.0001f) return;
            dir.Normalize();

            Body target;
            Vector2 entry;
            if (!TryGetNearestPlayerHit(origin, dir, shooter, out target, out entry)) return;
            if (IsLocalBody(target)) return; // 主机自己走 Shoot 前缀
            if (!CanActNow(target)) return;

            // 射线上已经有方块就不重复放
            if (RayBlockedBefore(origin, entry, shooter)) return;

            int key = id * 397 ^ target.GetInstanceID();
            float last;
            if (HostTurretAttempts.TryGetValue(key, out last) && Time.time - last < 2f) return;

            PlaceableChoice choice;
            if (!TryFindPlaceableForTarget(target, out choice)) return;

            Vector2 probe = entry - dir * 0.8f;
            for (int i = 0; i < 4; i++)
            {
                Vector2Int cell = WorldGeneration.world.WorldToBlockPos(probe);
                if (!CellBlocksCreature(cell) && TryPlace(target, choice, cell, false))
                {
                    if (HostTurretAttempts.Count > 256) HostTurretAttempts.Clear();
                    HostTurretAttempts[key] = Time.time;
                    EmergencyEvasionPlugin.Log(
                        "炮塔（队友预判）：放置 1 格 " + choice.item.id + " @ " + cell);
                    return;
                }
                probe -= dir * 0.5f;
            }
        }

        /// <summary>联机（客机）提前扫描炮塔：用 Together 的请求通道让主机替自己放块。</summary>
        public static IEnumerator ClientTurretScanner()
        {
            while (true)
            {
                yield return new WaitForSeconds(0.2f);

                try
                {
                    if (!EmergencyEvasionPlugin.Enabled.Value) continue;
                    if (!MpCompat.IsClientOnly()) continue;

                    Body me = LocalPlayer;
                    if (me == null || !me.alive || !me.conscious) continue;

                    TurretScript[] turrets = UnityEngine.Object.FindObjectsOfType<TurretScript>();
                    for (int i = 0; i < turrets.Length; i++)
                    {
                        TurretScript turret = turrets[i];
                        if (turret == null || turret.barrel == null) continue;
                        // 客机的 didBeep 由 Together 的 TrackerTurret 同步；没 beep 不预放
                        if (!turret.didBeep || turret.timeSinceFired <= 14f) continue;
                        Vector2 dir = turret.transform.right * turret.transform.localScale.x;
                        ScanClientTurret(turret.GetInstanceID(), turret.transform,
                            turret.barrel.position, dir, me);
                    }

                    CeilingTurret[] ceilings = UnityEngine.Object.FindObjectsOfType<CeilingTurret>();
                    for (int i = 0; i < ceilings.Length; i++)
                    {
                        CeilingTurret ceiling = ceilings[i];
                        if (ceiling == null || ceiling.lowerGun == null) continue;
                        if (me.transform.position.y >= ceiling.transform.position.y) continue;
                        if (!IsCeilingActive(ceiling)) continue;
                        Vector2 dir = -ceiling.lowerGun.up;
                        ScanClientTurret(ceiling.GetInstanceID(), ceiling.transform,
                            ceiling.lowerGun.position, dir, me);
                    }
                }
                catch (Exception e)
                {
                    EmergencyEvasionPlugin.Warn("客机炮塔扫描异常: " + e.Message);
                }
            }
        }

        private static void ScanClientTurret(
            int id, Transform shooter, Vector2 origin, Vector2 dir, Body me)
        {
            if (dir.sqrMagnitude < 0.0001f) return;
            dir.Normalize();

            Body target;
            Vector2 entry;
            if (!TryGetNearestPlayerHit(origin, dir, shooter, out target, out entry)) return;
            if (target != me) return;
            if (RayBlockedBefore(origin, entry, shooter)) return;

            int key = id * 397 ^ me.GetInstanceID();
            float last;
            if (ClientTurretAttempts.TryGetValue(key, out last) && Time.time - last < 2f) return;

            PlaceableChoice choice;
            if (!TryFindPlaceableThorough(me, out choice)) return;

            Vector2 probe = entry - dir * 0.8f;
            for (int i = 0; i < 4; i++)
            {
                Vector2Int cell = WorldGeneration.world.WorldToBlockPos(probe);
                if (!CellBlocksCreature(cell) &&
                    MpCompat.SendItemPlaceBlock(choice.item, WorldGeneration.world.BlockToWorldPos(cell)))
                {
                    if (ClientTurretAttempts.Count > 256) ClientTurretAttempts.Clear();
                    ClientTurretAttempts[key] = Time.time;
                    EmergencyEvasionPlugin.Log(
                        "客机请求炮塔放块：1 格 " + choice.item.id + " @ " + cell);
                    return;
                }
                probe -= dir * 0.5f;
            }
        }

        /// <summary>联机（主机）扫描：替所有被音波炮看见的玩家放块。</summary>
        public static IEnumerator CannonScanner()
        {
            while (true)
            {
                yield return new WaitForSeconds(0.3f);

                try
                {
                    if (!EmergencyEvasionPlugin.Enabled.Value) continue;
                    bool client = MpCompat.IsClientOnly();

                    SoundCannon[] cannons = UnityEngine.Object.FindObjectsOfType<SoundCannon>();
                    for (int i = 0; i < cannons.Length; i++)
                    {
                        SoundCannon cannon = cannons[i];
                        if (cannon == null) continue;

                        Component tracker = cannon.GetComponent("TrackerSoundCannon");
                        if (tracker == null) continue;

                        bool charging = GetField<bool>(tracker, "charging");
                        float chargeTime = GetField<float>(tracker, "chargeTime");
                        bool spent = GetField<bool>(tracker, "spent");
                        if (!charging || spent || chargeTime < 4.2f) continue;

                        Vector2 cannonPos = cannon.transform.position;

                        if (client)
                        {
                            Body me = LocalPlayer;
                            if (me == null || !me.alive || !me.conscious) continue;

                            Vector2 head = GetHeadPoint(me);
                            if (!CannonSeesPoint(cannonPos, head)) continue;

                            int key = cannon.GetInstanceID() * 397 ^ me.GetInstanceID();
                            float last;
                            if (CannonAttempts.TryGetValue(key, out last) && Time.time - last < 0.45f) continue;
                            if (CannonAttempts.Count > 256) CannonAttempts.Clear();
                            CannonAttempts[key] = Time.time;

                            TryPlaceCannonCrossSection(me, cannonPos, head);
                            continue;
                        }

                        Body[] bodies = UnityEngine.Object.FindObjectsOfType<Body>();
                        for (int j = 0; j < bodies.Length; j++)
                        {
                            Body body = bodies[j];
                            if (!IsPlayerBody(body)) continue;
                            if (!CanActNow(body)) continue;

                            Vector2 head = GetHeadPoint(body);
                            if (!CannonSeesPoint(cannonPos, head)) continue;

                            int key = cannon.GetInstanceID() * 397 ^ body.GetInstanceID();
                            float last;
                            if (CannonAttempts.TryGetValue(key, out last) && Time.time - last < 0.45f) continue;
                            if (CannonAttempts.Count > 256) CannonAttempts.Clear();
                            CannonAttempts[key] = Time.time;

                            TryPlaceCannonCrossSection(body, cannonPos, head);
                        }
                    }
                }
                catch (Exception e)
                {
                    EmergencyEvasionPlugin.Warn("音波炮扫描异常: " + e.Message);
                }
            }
        }

        private static IEnumerator DefendAgainstCannon(Vector2 cannonPos)
        {
            yield return new WaitForSeconds(4.2f);

            int attempts = 0;
            float end = Time.time + 0.9f;
            while (Time.time < end && attempts < 2)
            {
                if (!EmergencyEvasionPlugin.Enabled.Value) yield break;
                Body body = LocalPlayer;
                if (body == null || !body.alive) yield break;
                if (!CannonSeesPoint(cannonPos, body.transform.position)) yield break;
                if (!CanActNow(body)) yield break;

                if (TryPlaceCannonCrossSection(body, cannonPos, body.transform.position)) attempts++;
                yield return new WaitForSeconds(0.3f);
            }
        }

        /// <summary>客机：WarnSoundCannon 在充能早期/中期都可能触发，直接尽早发请求并持续补。</summary>
        private static IEnumerator ClientCannonRequests(Vector2 cannonPos)
        {
            for (int i = 0; i < 12; i++)
            {
                if (!EmergencyEvasionPlugin.Enabled.Value) yield break;
                Body me = LocalPlayer;
                if (me == null || !me.alive || !me.conscious) yield break;

                Vector2 head = GetHeadPoint(me);
                if (!CannonSeesPoint(cannonPos, head)) yield break;

                TryPlaceCannonCrossSection(me, cannonPos, head);
                yield return new WaitForSeconds(0.35f);
            }
        }

        private static bool CannonSeesPoint(Vector2 cannonPos, Vector2 point)
        {
            RaycastHit2D[] hits = Physics2D.LinecastAll(
                cannonPos, point, LayerMask.GetMask("Ground"));

            for (int i = 0; i < hits.Length; i++)
            {
                if (Vector2.Distance(cannonPos, hits[i].point) < 0.8f) continue;
                return false;
            }
            return true;
        }

        private static bool TryPlaceCannonCrossSection(Body body, Vector2 cannonPos, Vector2 aimPoint)
        {
            bool request = MpCompat.IsClientOnly();
            PlaceableChoice choice;

            if (request)
            {
                // 客机：自己背包（含容器）里的方块，发请求让主机放
                if (!TryFindPlaceableThorough(body, out choice)) return false;
            }
            else
            {
                if (!TryFindPlaceableForTarget(body, out choice)) return false;
                if (IsLocalBody(body) && body.HoldingItem(choice.item) && !EnsureMainHand(body, ref choice)) return false;
            }

            Vector2 dir = aimPoint - cannonPos;
            if (dir.sqrMagnitude < 0.0001f) return false;
            dir.Normalize();

            Bounds bounds = body.col != null
                ? body.col.bounds
                : new Bounds(body.transform.position, new Vector3(1f, 3f, 1f));
            bounds.Encapsulate(new Vector3(aimPoint.x, aimPoint.y, bounds.center.z));
            bounds.Expand(0.1f);

            Ray ray = new Ray(
                new Vector3(cannonPos.x, cannonPos.y, bounds.center.z),
                new Vector3(dir.x, dir.y, 0f));

            float distance;
            if (!bounds.IntersectRay(ray, out distance)) return false;

            Vector2 entry = cannonPos + dir * Mathf.Max(0f, distance);
            Vector2 point = entry - dir * 0.75f;
            Vector2 perp = new Vector2(-dir.y, dir.x);
            int count = (body.crouching || body.crouchAmount > 0.5f) ? 3 : 4;

            int[] offsets = new int[count];
            for (int i = 0; i < count; i++)
            {
                offsets[i] = (i % 2 == 0) ? (i / 2) : (-(i + 1) / 2);
            }

            HashSet<Vector2Int> used = new HashSet<Vector2Int>();
            int placed = 0;
            bool local = IsLocalBody(body);
            for (int i = 0; i < count; i++)
            {
                Vector2 pos = point + perp * offsets[i];
                Vector2Int cell = WorldGeneration.world.WorldToBlockPos(pos);
                if (!used.Add(cell)) continue;
                if (CellBlocksCreature(cell)) continue;
                if (request)
                {
                    if (MpCompat.SendItemPlaceBlock(choice.item, WorldGeneration.world.BlockToWorldPos(cell))) placed++;
                }
                else if (TryPlace(body, choice, cell, local))
                {
                    placed++;
                }
            }

            if (placed == 0)
            {
                for (int d = 1; d <= 3 && placed == 0; d++)
                {
                    Vector2 fallback = entry - dir * (0.45f + 0.35f * d);
                    Vector2Int cell = WorldGeneration.world.WorldToBlockPos(fallback);
                    if (CellBlocksCreature(cell)) continue;
                    if (request)
                    {
                        if (MpCompat.SendItemPlaceBlock(choice.item, WorldGeneration.world.BlockToWorldPos(cell))) placed++;
                    }
                    else if (TryPlace(body, choice, cell, local))
                    {
                        placed++;
                    }
                }
            }

            if (placed > 0)
            {
                EmergencyEvasionPlugin.Log(
                    (request ? "客机请求音波炮" : "音波炮") + (local ? "：" : "（队友）：") +
                    "放置 " + placed + " 格 " + choice.item.id +
                    "（" + (body.crouching ? "蹲" : "站") + "）");
            }
            return placed > 0;
        }

        // ---------- 玩家判定 ----------

        private static bool IsLocalBody(Body body)
        {
            return body != null && PlayerCamera.main != null && body == PlayerCamera.main.body;
        }

        private static bool IsPlayerBody(Body body)
        {
            if (body == null) return false;
            if (IsLocalBody(body)) return true;

            // Together 的远程玩家：Body 所在物体（或父物体）上挂 NetBody
            if (body.GetComponent("NetBody") != null) return true;
            Transform t = body.transform;
            for (int i = 0; i < 2 && t != null; i++)
            {
                if (t.GetComponent("NetBody") != null) return true;
                t = t.parent;
            }
            return false;
        }

        private static Vector2 GetHeadPoint(Body body)
        {
            if (body.limbs != null && body.limbs.Length > 0 && body.limbs[0] != null)
            {
                return body.limbs[0].transform.position;
            }
            return body.transform.position;
        }

        private static bool IsCeilingActive(CeilingTurret ceiling)
        {
            // 客机：Together 同步的 Seeing/TimeSaw
            Component client = ceiling.GetComponent("CeilingTurretClient");
            if (client != null)
            {
                bool seeing = GetField<bool>(client, "Seeing");
                float timeSaw = GetField<float>(client, "TimeSaw");
                return seeing && timeSaw > 0.35f;
            }

            // 主机：CeilingTurret 私有 timeSawMovement
            float hostTime = GetField<float>(ceiling, "timeSawMovement");
            return hostTime > 0.35f;
        }

        private static bool CanActNow(Body body)
        {
            if (body == null || !body.alive) return false;

            bool normal = body.conscious
                && body.standing
                && body.canPlaceBlock
                && !body.bothHandsUnusable
                && !body.sleeping;

            if (normal) return true;
            if (SettingsIntegration.AllowWhenUnable) return true;

            if (Time.time - _lastUnableLog > 3f)
            {
                _lastUnableLog = Time.time;
                EmergencyEvasionPlugin.Log("目标当前无法正常放置方块（布娃娃/昏迷/移动中），设置未允许强制放置");
            }
            return false;
        }

        // ---------- 找可放置方块 ----------

        private static bool TryFindPlaceable(Body body, out PlaceableChoice choice)
        {
            choice = default(PlaceableChoice);

            Item hand = body.GetItem(body.handSlot);
            if (IsUsableBlockItem(hand))
            {
                choice = MakeChoice(hand);
                return true;
            }

            Item scaffold = null;
            Item scrap = null;
            for (int i = 0; i < body.slots.Length; i++)
            {
                Item item = body.GetItem(i);
                if (item == null || item == hand) continue;
                if (item.id == "scaffoldingpack" && IsUsableBlockItem(item)) scaffold = item;
                else if (item.id == "scrapmetal" && IsUsableBlockItem(item) && scrap == null) scrap = item;
            }

            if (scaffold != null)
            {
                choice = MakeChoice(scaffold);
                return true;
            }
            if (scrap != null)
            {
                choice = MakeChoice(scrap);
                return true;
            }

            return false;
        }

        private static bool TryFindPlaceableThorough(Body body, out PlaceableChoice choice)
        {
            choice = default(PlaceableChoice);

            try
            {
                List<Item> all = body.GetAllItemsThorough();
                Item scaffold = null;
                Item scrap = null;

                for (int i = 0; i < all.Count; i++)
                {
                    Item item = all[i];
                    if (item == null) continue;
                    if (item.id == "scaffoldingpack" && IsUsableBlockItem(item)) scaffold = item;
                    else if (item.id == "scrapmetal" && IsUsableBlockItem(item) && scrap == null) scrap = item;
                }

                if (scaffold != null)
                {
                    choice = MakeChoice(scaffold);
                    return true;
                }
                if (scrap != null)
                {
                    choice = MakeChoice(scrap);
                    return true;
                }
            }
            catch
            {
            }

            if (Time.time - _lastNoItemLog > 3f)
            {
                _lastNoItemLog = Time.time;
                EmergencyEvasionPlugin.Log("目标背包（含容器）里没有可放置方块");
                LogInventory(body);
            }
            return false;
        }

        private static void LogInventory(Body body)
        {
            try
            {
                List<Item> all = body.GetAllItemsThorough();
                StringBuilder sb = new StringBuilder("背包物品: ");
                bool sawScrap = false;
                float bestScrap = 0f;
                int shown = 0;

                for (int i = 0; i < all.Count && shown < 8; i++)
                {
                    Item item = all[i];
                    if (item == null) continue;
                    sb.Append(item.id).Append('(').Append(item.condition.ToString("0.00")).Append(") ");
                    if (item.id == "scrapmetal" && item.condition > bestScrap) bestScrap = item.condition;
                    if (item.id == "scrapmetal") sawScrap = true;
                    shown++;
                }

                if (sawScrap)
                {
                    sb.Append("[金属废料最高耐久 ").Append(bestScrap.ToString("0.00"))
                      .Append("，放置需要 0.25]");
                }
                EmergencyEvasionPlugin.Log(sb.ToString());
            }
            catch
            {
            }
        }

        private static bool TryFindPlaceableForTarget(Body target, out PlaceableChoice choice)
        {
            if (TryFindPlaceable(target, out choice)) return true;
            if (TryFindPlaceableThorough(target, out choice)) return true;

            // 队友背包里没有时，主机可以拿自己的方块兜底（可关）
            if (target != null && !IsLocalBody(target) && SettingsIntegration.UseHostBlocks)
            {
                Body host = LocalPlayer;
                if (host != null && host != target)
                {
                    if (TryFindPlaceable(host, out choice))
                    {
                        EmergencyEvasionPlugin.Log("队友没方块，改用主机方块");
                        return true;
                    }
                    if (TryFindPlaceableThorough(host, out choice))
                    {
                        EmergencyEvasionPlugin.Log("队友没方块，改用主机背包方块");
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsUsableBlockItem(Item item)
        {
            if (item == null) return false;
            if (item.id == "scaffoldingpack") return item.condition >= 0.01f;
            if (item.id == "scrapmetal") return item.condition >= 0.25f;
            return false;
        }

        private static bool IsBlockPlaceable(Item item)
        {
            if (item == null) return false;
            if (item.id == "scaffoldingpack") return true;
            if (item.id == "scrapmetal") return item.condition >= 0.25f;
            return false;
        }

        private static PlaceableChoice MakeChoice(Item item)
        {
            if (item.id == "scrapmetal")
            {
                return new PlaceableChoice { item = item, block = ScrapBlock, cost = 0.25f };
            }
            return new PlaceableChoice { item = item, block = ScaffoldBlock, cost = 0.01f };
        }

        // ---------- 换到主手（仅本地玩家） ----------

        private static bool EnsureMainHand(Body body, ref PlaceableChoice choice)
        {
            Item item = choice.item;
            if (item == null) return false;
            if (body.GetItem(body.handSlot) == item) return true;

            Item hand = body.GetItem(body.handSlot);
            if (hand != null)
            {
                bool handIsScaffold = hand.id == "scaffoldingpack";
                bool handIsPlaceable = IsBlockPlaceable(hand);
                int empty = FindEmptySlot(body);

                if (empty >= 0)
                {
                    body.SwapSlots(body.handSlot, empty);
                }
                else if (handIsScaffold)
                {
                    return false; // 宁可不放，也不丢脚手架
                }
                else if (!handIsPlaceable)
                {
                    body.DropItem(body.handSlot);
                }
                else
                {
                    choice = MakeChoice(hand);
                    return true;
                }

                if (body.HoldingItem(body.handSlot)) return false;
            }

            int other = 1 - body.handSlot;
            if (body.GetItem(other) == item)
            {
                body.SwitchHands();
                return body.GetItem(body.handSlot) == item;
            }

            if (!body.HoldingItem(item)) return false;
            int slot = body.SlotOf(item);
            if (slot != body.handSlot)
            {
                body.SwapSlots(slot, body.handSlot);
            }
            return body.GetItem(body.handSlot) == item;
        }

        private static int FindEmptySlot(Body body)
        {
            int fallback = -1;
            for (int i = 0; i < body.slots.Length; i++)
            {
                if (i == body.handSlot) continue;
                if (body.HoldingItem(i)) continue;
                if (body.slots[i].canPickUp) return i;
                if (fallback < 0) fallback = i;
            }
            return fallback;
        }

        // ---------- 放置 ----------

        private static bool TryPlace(Body body, PlaceableChoice choice, Vector2Int cell, bool animate)
        {
            if (choice.item == null || choice.item.condition + 0.0001f < choice.cost) return false;

            WorldGeneration world = WorldGeneration.world;
            if (world == null || !world.worldExists) return false;
            if (cell.x <= 0 || cell.y <= 0 || cell.x >= (int)world.width - 1 || cell.y >= (int)world.height - 1) return false;
            if (world.GetBlock(cell) > 0) return false;

            world.SetBlock(cell, choice.block);
            choice.item.condition -= choice.cost;

            Vector2 pos = world.BlockToWorldPos(cell);
            Sound.Play("scrapmetal", pos);
            if (animate && body.armsAnimator != null)
            {
                body.armsAnimator.Play("ArmsSwing", -1, 0f);
            }
            RefreshCollider(cell);
            MpCompat.FlushBlockChanges();
            return true;
        }

        private static void RefreshCollider(Vector2Int cell)
        {
            try
            {
                WorldGeneration world = WorldGeneration.world;
                if (world == null) return;
                Tilemap chunk = world.GetClosestChunk(cell);
                if (chunk == null) return;

                TilemapCollider2D tc = chunk.GetComponent<TilemapCollider2D>();
                if (tc != null) tc.ProcessTilemapChanges();

                CompositeCollider2D cc = chunk.GetComponent<CompositeCollider2D>();
                if (cc != null) cc.GenerateGeometry();

                Physics2D.SyncTransforms();
            }
            catch (Exception e)
            {
                EmergencyEvasionPlugin.Warn("刷新碰撞体失败: " + e.Message);
            }
        }

        private static bool CellBlocksCreature(Vector2Int cell)
        {
            WorldGeneration world = WorldGeneration.world;
            if (world == null) return true;

            Vector2 center = world.BlockToWorldPos(cell);
            Collider2D hit = Physics2D.OverlapBox(
                center, new Vector2(0.9f, 0.9f), 0f,
                LayerMask.GetMask("Body", "Limb", "Ground"));
            return hit != null;
        }

        private static void LogClientSkip()
        {
            if (_loggedClient) return;
            _loggedClient = true;
            EmergencyEvasionPlugin.Log("联机客机端跳过：炮塔/音波炮由主机模拟，请让主机安装本模组");
        }

        private static T GetField<T>(object obj, string name)
        {
            if (obj == null) return default(T);
            FieldInfo field = obj.GetType().GetField(
                name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null) return default(T);
            object value = field.GetValue(obj);
            return value is T ? (T)value : default(T);
        }
    }
}
