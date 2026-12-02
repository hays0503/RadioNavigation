using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DWS.Common.InjectionFramework;
using HarmonyLib;
using PlayWay.Water.Extensions;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Environment;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    public static partial class CurrentRuntimeAdapter
    {
        private static void TryBind()
        {
            PlayerShip ship = ResolvePlayerShip();
            if (ship != null && ReferenceEquals(ship, boundShip) && target != null)
                return;
            boundShip = null;
            target = null;
            BindCollisionHooks(null);
            if (useRelativeRudder)
                CurrentRudderAdapter.Bind(null, null, Vector3.zero);
            if (ship == null)
                return;
            Rigidbody body = ship.RigidBody;
            NeuralNetworkPhysics hull = body == null
                ? null : body.GetComponentInChildren<NeuralNetworkPhysics>();
            if (hull == null)
                return;
            if (!TryBuildStep(hull, out step))
                return;
            boundShip = ship;
            target = hull;
            BindCollisionHooks(ship);
            RefreshSampledWater();
            if (useRelativeRudder)
                CurrentRudderAdapter.Bind(body, ship.Rudders, water);
            ReadHullState();
            Debug.Log(LogPrefix + "bound player hull " + hull.name + " ("
                + ship.GetType().Name + ")");
        }

        private static bool TryBuildStep(NeuralNetworkPhysics hull, out CurrentSurfaceDragStep drag)
        {
            drag = null;
            // Game assemblies are obfuscated: field lookups can silently
            // return null after an update, so cache and guard each one.
            if (linearField == null)
                linearField = HullType.GetField("linearDragCoefficient", InstanceFields);
            if (quadraticField == null)
                quadraticField = HullType.GetField("quadraticDragCoefficient", InstanceFields);
            if (uniformField == null)
                uniformField = HullType.GetField("uniformDragCoefficient", InstanceFields);
            if (quadraticArrayField == null)
                quadraticArrayField = HullType.GetField("quadraticDragCoefficients", InstanceFields);
            if (linearField == null || quadraticField == null
                || uniformField == null || quadraticArrayField == null)
            {
                if (WarnOnce.ShouldLog("CurrentRuntimeAdapter.coefficients"))
                    Debug.LogWarning(LogPrefix
                        + "hull drag fields not found (game update?); current transport inert");
                return false;
            }
            drag = new CurrentSurfaceDragStep(
                (float)linearField.GetValue(hull),
                (float)quadraticField.GetValue(hull),
                (bool)uniformField.GetValue(hull)
                    ? null : (float[])quadraticArrayField.GetValue(hull));
            return true;
        }

        private static void RemoveNearbyEntry(NeuralNetworkPhysics hull, NearbyDriftHull entry)
        {
            if (useRelativeRudder)
                CurrentRudderAdapter.UnbindNearby(entry.Body);
            if (useNearby)
                CurrentShipSpeedAdapter.Unbind(entry.Ship);
            Nearby.Remove(hull);
        }

        private static void ScanNearby()
        {
            nextNearbyScan = Time.realtimeSinceStartup + 2f;
            Expired.Clear();
            foreach (var pair in Nearby)
            {
                if (!pair.Value.Current())
                {
                    Expired.Add(pair.Key);
                    continue;
                }
                pair.Value.Refresh();
                if (useRelativeRudder)
                    CurrentRudderAdapter.SetNearbyWater(pair.Value.Body, pair.Value.Water);
                if (useNearby)
                    CurrentShipSpeedAdapter.SetWater(pair.Value.Ship, pair.Value.Water);
            }
            foreach (var hull in Expired)
            {
                if (Nearby.TryGetValue(hull, out NearbyDriftHull stale))
                    RemoveNearbyEntry(hull, stale);
            }

            if (boundShip == null)
                return;
            foreach (var entity in Entity.List)
            {
                if (Nearby.Count >= NearbyLimit)
                    break;
                BindNearby(entity);
            }
        }

        private static void BindNearby(Entity entity)
        {
            if (!IsEligibleNearbyShip(entity, out Ship ship, out Rigidbody body, out NeuralNetworkPhysics hull))
                return;
            if (!TryBuildStep(hull, out CurrentSurfaceDragStep drag))
                return;
            string kind = entity.Blueprint?.Type?.Name ?? entity.GetType().Name;
            var entry = new NearbyDriftHull(kind, entity, ship, body, drag);
            entry.Refresh();
            Nearby.Add(hull, entry);
            if (useRelativeRudder)
                CurrentRudderAdapter.BindNearby(body, ship.Rudders, entry.Water);
            if (useNearby)
                CurrentShipSpeedAdapter.Bind(ship, entry.Water);
            Debug.Log(LogPrefix + "bound nearby " + kind + " (" + entity.name + ")");
        }

        private static bool IsEligibleNearbyShip(Entity entity, out Ship ship, out Rigidbody body,
            out NeuralNetworkPhysics hull)
        {
            ship = entity as Ship;
            body = null;
            hull = null;
            if (ship == null || ship is PlayerShip || ship is Aircraft || ship.DockPoint != null)
                return false;
            var sandboxEntity = entity.SandboxEntity;
            if (sandboxEntity == null)
                return false;
            var group = sandboxEntity.Group;
            if (group == null)
                return false;
            if (group.IsAirborne)
                return false;
            var blueprintType = entity.Blueprint != null ? entity.Blueprint.Type : null;
            if (blueprintType != null)
            {
                if (blueprintType.Category == EntityTypeCategory.Pontoon
                    || (blueprintType.Category & EntityTypeCategory.AircraftMask) != 0)
                    return false;
            }
            hull = entity.GetComponentInChildren<NeuralNetworkPhysics>();
            if (hull == null || Nearby.ContainsKey(hull))
                return false;
            body = hull.GetComponentInParent<Rigidbody>();
            if (body == null)
                return false;
            return !body.isKinematic;
        }

        private sealed class NearbyDriftHull
        {
            private readonly Entity entity;
            private readonly object identity;
            private readonly string kind;
            private int waterSteps;
            private int airSteps;
            internal readonly Rigidbody Body;
            internal readonly CurrentSurfaceDragStep Drag;
            internal readonly Ship Ship;
            internal bool Active { get; private set; }
            internal float Exposure { get; private set; }
            internal Vector3 Water { get; private set; }

            internal NearbyDriftHull(string kind, Entity entity, Ship ship, Rigidbody body, CurrentSurfaceDragStep drag)
            {
                this.kind = kind;
                this.entity = entity;
                identity = entity.SandboxEntity;
                Ship = ship;
                Body = body;
                Drag = drag;
            }

            internal bool Current()
            {
                return entity && entity.isActiveAndEnabled && Body && !Body.isKinematic
                    && Ship.DockPoint == null && ReferenceEquals(identity, entity.SandboxEntity);
            }

            internal void RefreshPhysicsState()
            {
                // Native DockPoint clamps NPC bodies with FreezeAll; the
                // shared callback rejects that constraint on the same tick.
                Active = Current();
                Exposure = Active ? Mathf.Clamp01(-entity.Depth) : 0f;
            }

            internal void Refresh()
            {
                RefreshPhysicsState();
                Vector3 sampled = Vector3.zero;
                if (Active)
                    SampleWater(entity.transform.position, Mathf.Max(0f, entity.Depth), out sampled);
                Water = sampled;
            }

            internal void Record(Vector3 waterDelta, Vector3 airDelta)
            {
                if (HasFlow(waterDelta))
                    waterSteps++;
                if (HasFlow(airDelta) && Exposure > 0f && HasFlow(wind))
                    airSteps++;
            }

            internal void Report()
            {
                if (Active)
                    Debug.Log(LogPrefix + Describe());
            }

            internal string Describe()
            {
                return "nearby " + kind + " water=" + waterSteps + " air=" + airSteps + " velocity="
                    + Horizontal(Body == null ? Vector3.zero : Body.velocity)
                    + " current=" + Horizontal(Water) + " exposure="
                    + Exposure.ToString("F3", CultureInfo.InvariantCulture) + " active=" + Active;
            }
        }

        private static FieldInfo linearField;
        private static FieldInfo quadraticField;
        private static FieldInfo uniformField;
        private static FieldInfo quadraticArrayField;

        private static PlayerShip ResolvePlayerShip()
        {
            if (playerShipField.IsNull())
                playerShipField = typeof(Entity).GetField("playerShip",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (playerShipField.IsNull())
                return null;
            object ship = playerShipField.GetValue(null);
            // Normalize Unity fake-null so the caller can use a plain null check.
            return ship.IsNull() ? null : ship as PlayerShip;
        }

        private static IEnumerable<CodeInstruction> PatchSurfaceFull(IEnumerable<CodeInstruction> original,
            ILGenerator generator)
        {
            var code = original.ToList();
            Verify(code, 2288, 1693, OpCodes.Ldloca_S);
            Verify(code, 2288, 1724, OpCodes.Ldloc_S);
            Verify(code, 2288, 1775, OpCodes.Ldloc_S);
            var waterDelta = generator.DeclareLocal(typeof(Vector3));
            var airDelta = generator.DeclareLocal(typeof(Vector3));
            var active = generator.DeclareLocal(typeof(bool));
            var accumulate = code[1775];
            var skipStockCorrection = code[1724];
            var finishEarly = LabelAt(skipStockCorrection, generator);
            var afterEarly = LabelAt(accumulate, generator);

            // Native short-circuit suppresses its small forces. Nonzero
            // ambient flow must still act, even on a motionless hull.
            Insert(code, 1775, new CodeInstruction(OpCodes.Ldloc, active),
                new CodeInstruction(OpCodes.Brfalse, afterEarly),
                Address(56), Address(98), Address(99), new CodeInstruction(OpCodes.Ldloc, waterDelta),
                new CodeInstruction(OpCodes.Ldloc, airDelta), Load(86), Call(nameof(AddFullDifference)));
            MoveLabelToOriginal(code[1775], accumulate, afterEarly);
            Insert(code, 1724, new CodeInstruction(OpCodes.Ldloc, active),
                new CodeInstruction(OpCodes.Brfalse, finishEarly),
                Address(98), new CodeInstruction(OpCodes.Initobj, typeof(Vector3)),
                Address(99), new CodeInstruction(OpCodes.Initobj, typeof(Vector3)),
                new CodeInstruction(OpCodes.Br, LabelAt(code[1775], generator)));
            MoveLabelToOriginal(code[1724], skipStockCorrection, finishEarly);
            Insert(code, 1693, Load(37), Load(45), Load(56), Load(90), Load(91), Load(86),
                Load(62), Load(49), new CodeInstruction(OpCodes.Ldloca, waterDelta),
                new CodeInstruction(OpCodes.Ldloca, airDelta), Call(nameof(SurfaceFull)),
                new CodeInstruction(OpCodes.Stloc, active));
            return code;
        }

        private static IEnumerable<CodeInstruction> PatchSurfaceSimple(IEnumerable<CodeInstruction> original,
            ILGenerator generator)
        {
            var code = original.ToList();
            Verify(code, 468, 154, OpCodes.Ldloca_S);
            Verify(code, 468, 327, OpCodes.Ldarg_0);
            var waterDelta = generator.DeclareLocal(typeof(Vector3));
            var airDelta = generator.DeclareLocal(typeof(Vector3));
            var active = generator.DeclareLocal(typeof(bool));
            var verticalCorrection = code[327];
            var skip = LabelAt(verticalCorrection, generator);
            Insert(code, 327, new CodeInstruction(OpCodes.Ldloc, active),
                new CodeInstruction(OpCodes.Brfalse, skip),
                Address(3), Address(9), Address(10), new CodeInstruction(OpCodes.Ldloc, waterDelta),
                new CodeInstruction(OpCodes.Ldloc, airDelta), Load(6), Call(nameof(AddFullDifference)));
            MoveLabelToOriginal(code[327], verticalCorrection, skip);
            Insert(code, 154, Arg0(), Arg0(), ReadField("rigidBody"), Load(3),
                Arg0(), ReadField("dragPart"), Arg0(), ReadField("submergedAreaFraction"),
                Arg0(), ReadField("airDensity"), Load(6), Load(2), new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldloca, waterDelta), new CodeInstruction(OpCodes.Ldloca, airDelta),
                Call(nameof(SurfaceSimple)), new CodeInstruction(OpCodes.Stloc, active));
            return code;
        }

        private static object LabelAt(CodeInstruction instruction, ILGenerator generator)
        {
            object label = generator.DefineLabel();
            ((System.Collections.IList)Labels.GetValue(instruction)).Add(label);
            return label;
        }

        private static void MoveLabelToOriginal(CodeInstruction inserted, CodeInstruction original, object label)
        {
            ((System.Collections.IList)Labels.GetValue(inserted)).Remove(label);
            ((System.Collections.IList)Labels.GetValue(original)).Add(label);
        }

        private static void Verify(List<CodeInstruction> code, int length, int anchor, OpCode expected)
        {
            if (code.Count != length || code[anchor].opcode != expected)
                throw new InvalidOperationException("Water DLL IL mismatch at instruction " + anchor
                    + " (expected " + expected + "); game update suspected");
        }

        private static void Insert(List<CodeInstruction> code, int index, params CodeInstruction[] extra)
        {
            // The label list type differs between Unity's facade and the
            // game's Harmony; move it without binding its type.
            Labels.SetValue(extra[0], Labels.GetValue(code[index]));
            Labels.SetValue(code[index], Labels.GetValue(new CodeInstruction(OpCodes.Nop)));
            code.InsertRange(index, extra);
        }

        private static MethodInfo Method(string name)
        {
            return typeof(CurrentRuntimeAdapter).GetMethod(name, AnyStatic);
        }

        private static CodeInstruction Call(string name)
        {
            return new CodeInstruction(OpCodes.Call, Method(name));
        }

        private static CodeInstruction Load(short local)
        {
            return new CodeInstruction(OpCodes.Ldloc, local);
        }

        private static CodeInstruction Address(short local)
        {
            return new CodeInstruction(OpCodes.Ldloca, local);
        }

        private static CodeInstruction Arg0()
        {
            return new CodeInstruction(OpCodes.Ldarg_0);
        }

        private static CodeInstruction ReadField(string name)
        {
            return new CodeInstruction(OpCodes.Ldfld, HullType.GetField(name, InstanceFields));
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
