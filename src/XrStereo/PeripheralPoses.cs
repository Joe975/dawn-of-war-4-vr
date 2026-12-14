using Assets.Code.Gameplay.Puppet;
using BepInEx.Configuration;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Playables;
using KingArt.Dow.Pool;

namespace DawnOfWar4Vr.XrStereo;

// Isolated experiment. No visibility, simulation, controller speed or root motion changes.
internal static class PeripheralPoses
{
    static ConfigEntry<string> mode;
    static ConfigEntry<float> width, ramp, padding, scan;
    static ConfigEntry<int> stride;
    static bool faulted, ran;
    static float nextScan;
    static readonly PoseRoster<Entry> models = new();

    internal static void Bind(ConfigFile cfg)
    {
        mode=cfg.Bind("Diagnostics","PoseCone","Off","Off, Observe (measure coverage) or Apply (hold peripheral poses).");
        width=cfg.Bind("Diagnostics","PoseWidth",40f,"Full angle in degrees protected in either eye.");
        ramp=cfg.Bind("Diagnostics","PoseRamp",20f,"Transition width in degrees beyond the protected region.");
        stride=cfg.Bind("Diagnostics","PoseStride",3,"Frames between evaluations in the outer region.");
        padding=cfg.Bind("Diagnostics","PosePadding",3f,"Protect a sphere around the model origin in world units.");
        scan=cfg.Bind("Diagnostics","PoseScanSeconds",1f,"Period between discovery of new visual controllers.");
    }

    public static string Settings => $"PoseCone={mode.Value} PoseWidth={width.Value} PoseRamp={ramp.Value} PoseStride={stride.Value} PosePadding={padding.Value} PoseScanSeconds={scan.Value}";
    public static bool Enabled => XrStereoPlugin.VerifiedBuild==27288060 && !faulted &&
        (mode.Value=="Observe" || mode.Value=="Apply");

    static Func<PlayableGraph,DirectorUpdateMode> ReadMode;
    static Func<PlayableGraph,int> Outputs;

    readonly record struct VisualGraph(PlayableGraph Graph) : IPoseGraph
    {
        public bool Playing => Graph.IsPlaying();
        public void SetManual(bool manual) =>
            Graph.SetTimeUpdateMode(manual ? DirectorUpdateMode.Manual : DirectorUpdateMode.GameTime);
        public void Play() => Graph.Play();
    }

    static void CheckBindings()
    {
        if (ReadMode!=null) return;
        var get=ValueGetter<PlayableGraph>.Bind<DirectorUpdateMode>("GetTimeUpdateModeDelegateField");
        var count=ValueGetter<PlayableGraph>.Bind<int>("GetOutputCountDelegateField");
        var probe=PlayableGraph.Create("Cone clock check");
        if (!probe.IsValid()) throw new InvalidOperationException("Test graph unavailable");
        try
        {
            if (count(probe)!=0) throw new InvalidOperationException("Unexpected test graph output");
            probe.Play();
            if (!probe.IsPlaying()) throw new InvalidOperationException("Playback probe inactive");
            foreach (var value in new[] {DirectorUpdateMode.Manual,DirectorUpdateMode.GameTime})
            {
                PoseSwitch.Change(new VisualGraph(probe), value==DirectorUpdateMode.Manual);
                if (get(probe)!=value) throw new InvalidOperationException("Clock readback mismatch");
            }
        }
        finally { probe.Destroy(); }
        Outputs=count;
        ReadMode=get;
        XrStereoPlugin.L.LogInfo("Pose cone clock and playback readback PASS");
    }

    sealed class Entry
    {
        public VisualPuppetController Model;
        public PlayableGraph Graph;
        public PoseClock Clock;
        public bool Owned;

        public void Release(float delta)
        {
            if (!Owned) return;
            if (Graph.IsValid() && ReadMode(Graph)==DirectorUpdateMode.Manual)
            {
                // Flush elapsed time only for the same live model. Never resume a stopped graph.
                var dt=Clock.Take()+delta;
                try { if (dt>0 && Graph.IsPlaying()) Graph.Evaluate(dt); }
                finally { if (Graph.IsValid()) PoseSwitch.Change(new VisualGraph(Graph),false); }
            }
            Owned=false;
        }
    }

    static int Track(VisualPuppetController model)
    {
        if (model==null) return 0;
        return models.Track(model.Pointer,model,static m => new Entry { Model=m }) ? 1 : 0;
    }

    static bool listUnavailable;
    static void Discover()
    {
        using var timer=new Bench.Sample("cpu:poseDiscover");
        models.Begin();
        // Only walk the game's live models. A scene-wide Unity object
        // search cost 74 ms per poll in cg23, even with just 23 puppets.
        var factory=ModelInstance.ModelFactory?.Value?.TryCast<ModelFactory>();
        int listed=0, rooted=0;
        if (factory!=null && !listUnavailable)
        {
            try
            {
                var live=factory._gameInstances;
                if (live!=null)
                    foreach (var instance in live.Values) listed+=Track(instance?.Controller);
            }
            catch (Exception ex)
            {
                listUnavailable=true;
                XrStereoPlugin.L.LogWarning($"Pose model list unavailable, trying active root: {ex.Message}");
            }
        }
        if (listed==0 && factory?._activeRoot is { } root && root!=null)
            foreach (var obj in root.GetComponentsInChildren(Il2CppType.Of<VisualPuppetController>(),false))
                rooted+=Track(obj.TryCast<VisualPuppetController>());
        Bench.AddExtra("diag:poseListed",listed);
        Bench.AddExtra("diag:poseRooted",rooted);
        models.End(static entry => entry.Release(0));
    }

    // Called once in LateUpdate, after the game's animation update, before either render.
    public static void Frame(CrowdView pair)
    {
        float dt=Time.deltaTime;
        var cone=new AnimationCone(width.Value,ramp.Value,stride.Value,padding.Value);
        if (!cone.Valid || !pair.Left.Valid || !pair.Right.Valid || !(dt>0) || !float.IsFinite(dt) ||
            !(scan.Value>0) || !float.IsFinite(scan.Value)) return;
        using var timer=new Bench.Sample("cpu:poseCone");
        try
        {
            CheckBindings();
            bool apply=mode.Value=="Apply";
            bool discover=Time.unscaledTime>=nextScan;
            if (discover) { Discover(); nextScan=Time.unscaledTime+scan.Value; }
            int eligible=0, outer=0, held=0, evaluated=0, playing=0, manual=0;
            foreach (var e in models.Values)
            {
                var model=e.Model;
                if (model==null || !model.isActiveAndEnabled || !model.Initialized) { e.Release(0); continue; }
                var graph=model._graph;
                if (e.Owned && (graph.m_Handle!=e.Graph.m_Handle || graph.m_Version!=e.Graph.m_Version))
                    e.Release(0);
                if (!graph.IsValid() || !graph.IsPlaying()) { e.Release(0); continue; }
                playing++;
                var clock=ReadMode(graph);
                if (clock==DirectorUpdateMode.Manual) manual++;
                if (e.Owned && clock!=DirectorUpdateMode.Manual) e.Owned=false;
                if (!e.Owned && clock!=DirectorUpdateMode.GameTime) continue;
                var animator=model.Animator;
                if (animator==null || !animator.isActiveAndEnabled || animator.applyRootMotion ||
                    Outputs(graph)!=1) { e.Release(0); continue; }
                eligible++;
                var p=animator.transform.position;
                float rate=cone.Rate(pair,new(p.x,p.y,p.z));
                if (rate<1) outer++;
                if (!apply || rate>=1) { e.Release(dt); continue; }
                if (!e.Owned)
                {
                    e.Graph=graph;
                    e.Clock=new PoseClock((unchecked((uint)model.Id*2654435761u)>>8)/16777216f);
                    e.Owned=true;
                    PoseSwitch.Change(new VisualGraph(graph),true);
                    if (ReadMode(graph)!=DirectorUpdateMode.Manual)
                        throw new InvalidOperationException("Manual clock unavailable");
                    continue; // auto update already ran this frame
                }
                float due=e.Clock.Advance(dt,rate);
                if (due>0) { graph.Evaluate(due); evaluated++; }
                else held++;
            }
            Bench.AddExtra("diag:poseModels",models.Count);
            Bench.AddExtra("diag:posePlaying",playing);
            Bench.AddExtra("diag:poseManual",manual);
            Bench.AddExtra("diag:poseEligible",eligible);
            Bench.AddExtra("diag:poseOuter",outer);
            Bench.AddExtra("diag:poseHeld",held);
            Bench.AddExtra("diag:poseEvaluated",evaluated);
            if (discover) XrStereoPlugin.L.LogInfo($"Pose cone {mode.Value} models={models.Count} playing={playing} manual={manual} eligible={eligible} outer={outer} held={held} evaluated={evaluated}");
            ran=true;
        }
        catch (Exception ex) { faulted=true; XrStereoPlugin.L.LogError($"Pose cone disabled: {ex}"); }
    }

    public static void EndTick(bool failed)
    {
        if ((!ran || failed) && models.Count!=0)
        {
            bool clean=true;
            foreach (var e in models.Values)
            {
                try { e.Release(Time.timeScale>0 ? Time.deltaTime : 0); }
                catch (Exception ex)
                {
                    if (!faulted) XrStereoPlugin.L.LogError($"Pose clock restore failed: {ex}");
                    faulted=true;
                    clean=false;
                }
            }
            if (clean)
            {
                models.Clear();
                nextScan=0;
                XrStereoPlugin.L.LogInfo("Pose cone released.");
            }
        }
        ran=false;
    }
}
