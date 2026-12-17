using BepInEx;
using BepInEx.Configuration;
using KingArt.BattleLib.Control;
using UnityEngine;

namespace DawnOfWar4Vr.XrStereo;

internal static partial class Motion
{
    static ConfigEntry<bool> recordHands;
    static InputTrace trace;
    static bool traceFailed;
    static Il2CppSystem.Collections.Generic.List<OrderId> orderBuffer;

    // Read the selected unit before dispatching the next game's input update.
    // A routed mouse request alone never counts as an accepted order.
    static object CurrentOrders(int? selected)
    {
        if (selected is not int unit || !GameBuild.SupportsSquads(XrStereoPlugin.VerifiedBuild)) return null;
        try
        {
            var system = KingArt.BattleLib.Battle.OrderSystem;
            if (system == null) return null;
            var orders = new List<object>();
            void Add(OrderId id, bool active)
            {
                bool known = system.TryGetTargetPosition(id, out var p);
                orders.Add(InputTrace.Order((int)id, system.GetType(id).ToString(), active, known, p.X, p.Y));
            }
            if (system.HasActiveOrder(unit, out var first)) Add(first, true);
            if (system.TryGetOrderQueueId(unit, out var queue))
            {
                orderBuffer ??= new Il2CppSystem.Collections.Generic.List<OrderId>();
                orderBuffer.Clear();
                system.FillQueuedOrders(queue, orderBuffer);
                for (int i = 0; i < orderBuffer.Count; i++) Add(orderBuffer[i], false);
            }
            return orders;
        }
        catch (Exception error) { return new { unavailable = error.Message }; }
    }

    // Diagnostics must never disable the controller path, even on a full disk.
    static bool Recording()
    {
        if (recordHands?.Value == true) return !traceFailed;
        if (trace != null) CloseTrace();
        traceFailed = false;
        return false;
    }

    static void CloseTrace()
    {
        try { trace?.Dispose(); }
        catch (Exception e) { XrStereoPlugin.L.LogWarning($"Closing hand trace: {e.Message}"); }
        trace = null;
    }

    static void Record(object detail)
    {
        if (trace == null)
        {
            trace = new InputTrace(Path.Combine(Paths.BepInExRootPath, "xr-input"), XrStereoPlugin.VerifiedBuild);
            XrStereoPlugin.L.LogInfo($"Recording controllers to {trace.FileName}");
        }
        trace.Write(new { frame = Time.frameCount, utc = DateTimeOffset.UtcNow, gate = previousGate,
            menu = Menu, loading = mouse.Loading, screen = ScreenId, width = Screen.width, height = Screen.height, detail });
    }

    static void TracePan(Vector3 point, string reason, bool applied)
    {
        if (!Recording()) return;
        try { Record(new { pan = reason, target = N(point), applied }); }
        catch (Exception e) { TraceFailure(e); }
    }

    static void TraceGate()
    {
        if (!Recording()) return;
        try { Record((object)null); }
        catch (Exception e) { TraceFailure(e); }
    }

    static void TraceFailure(Exception e)
    {
        traceFailed = true;
        CloseTrace();
        XrStereoPlugin.L.LogWarning($"Hand recording stopped: {e.Message}");
    }

    // Freeze the transform at picking time, before grip travel, focus retry or a stick changes it.
    readonly record struct PickSpace(Vector3 Origin, Quaternion Rotation, float Scale)
    {
        internal object Describe(int i, XrHands.Sample sample, Hit hit)
        {
            if (!sample.Valid) return new { sample, hit };
            string uiCandidate = hit.Surface == Surface.Ui && (sample.Trigger >= release.Value || sample.Confirm >= release.Value)
                ? hud.UiCandidate(hit.Pixel) : null;
            return new { sample, hit, uiCandidate, panel = hud.Picked[i],
                start = N(Origin + Rotation * hud.Starts[i] * Scale),
                end = N(Origin + Rotation * hud.Ends[i] * Scale),
                ground = hud.Ground[i] ? N(groundPoints[i]) : (System.Numerics.Vector3?)null };
        }
    }

    static void RecordFrame(PickSpace space, long xrTime, Vector3 head, Vector3 origin, Quaternion recenter,
        XrHands.Sample leftSample, XrHands.Sample rightSample, Hit leftHit, Hit rightHit,
        long context, bool reset, bool panelGrip, bool battle)
    {
        try
        {
            var selected = mouse.ObservedSelection;
            Record(new {
                xrTime, context, reset, battle, title = mouse.Title, paused = mouse.Paused,
                selected, count = mouse.SelectedCount, orders = CurrentOrders(selected),
                origin = N(origin), recenter = new[] { recenter.x, recenter.y, recenter.z, recenter.w },
                eye = N(space.Origin + space.Rotation * head * space.Scale), unitsPerMetre = space.Scale,
                left = space.Describe(0,leftSample,leftHit), right = space.Describe(1,rightSample,rightHit),
                router.ArmedTriggers, router.ArmedGrips, router.ArmedPrimary, router.Dragging,
                panelGrip, heldPanel = hud.Parts.Held, page = hud.Parts.Page.Centre,
                cursor, output = mouse.Output,
                pixelGround = cursor.Hit.Surface == Surface.World && cursor.Button != Button.Up
                    ? GamePointer.Ground?.Invoke(cursor.Hit.Pixel) : null, orderDragPixels = orderDrag.Value * Screen.height,
                press = press.Value, release = release.Value, occlusionLimit = occlusionLimit.Value
            });
        }
        catch (Exception e) { TraceFailure(e); }
    }
}
