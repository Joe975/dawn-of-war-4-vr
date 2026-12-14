using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using System.Reflection;
using Vec = System.Numerics.Vector3;
using KingArt.Dow.Pool;

namespace DawnOfWar4Vr.XrStereo;

// Explicit opt-in for isolated tests. No detours by address. Keep the old
// HDRP timer list disabled on this build, including both unsafe cull hooks.
internal static class CrowdProfile
{
    static ConfigEntry<bool> enabled, limit;
    static ConfigEntry<float> margin, distance;
    static bool installed, observing, ready, limitNow;
    static float padding, range;
    static CrowdEye left;
    static CrowdView pair;
    static int main, seen, lowered, hidden, missed;
    static long allocated;
    static int collections;
    static readonly Dictionary<int,(Vec Centre,float Radius)> bounds = new();
    static readonly Harmony patch = new("local.dow4vr.crowd");
    static readonly long[] elapsed = new long[4];
    static readonly int[] calls = new int[4];
    static readonly string[] labels = { "Update", "Fixed", "Animation", "Simulation" };
    const string Updater = "KingArt.GameCore.Internal.ApplicationUpdater.ApplicationUpdateBehaviour, KingArt.GameCore.Internal";

    internal static void Bind(ConfigFile cfg)
    {
        enabled = cfg.Bind("Diagnostics","CrowdProfile",false,"Isolated profiling on build 27288060. Restart to remove hooks.");
        distance = cfg.Bind("Diagnostics","CrowdLowBeyond",0f,"Cap medium detail beyond this many world units from both eyes. Zero disables.");
        limit = cfg.Bind("Diagnostics","CrowdLimitRaise",false,"Do not promote native hidden objects outside both padded eye frusta.");
        margin = cfg.Bind("Diagnostics","CrowdMargin",25f,"Extra world units around object bounds for head and camera motion.");
    }

    static MethodInfo Require(string type, string name, string result, params string[] args)
    {
        var c = Type.GetType(type, true);
        return c.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Single(m => m.Name == name && !m.IsAbstract && m.ReturnType.FullName == result &&
                m.GetParameters().Select(p => p.ParameterType.FullName).SequenceEqual(args));
    }

    static void Timer(int slot,string type,string name,string result,params string[] args)
    {
        try
        {
            var method = Require(type,name,result,args);
            patch.Patch(method, prefix:new HarmonyMethod(typeof(CrowdProfile),nameof(Start)),
                postfix:new HarmonyMethod(typeof(CrowdProfile),"End"+slot));
            XrStereoPlugin.L.LogInfo($"Crowd timer {labels[slot]} installed on {method.DeclaringType.Name}.{name}");
        }
        catch(Exception e) { XrStereoPlugin.L.LogWarning($"Crowd timer {labels[slot]} unavailable: {e.Message}"); }
    }

    static void Start(out long __state) => __state = Bench.NowTicks;
    static void End0(long __state) => End(0,__state);
    static void End1(long __state) => End(1,__state);
    static void End2(long __state) => End(2,__state);
    static void End3(long __state) => End(3,__state);
    static void End(int i,long start)
    {
        // Simulation may run on a worker. Do not touch Unity or Bench columns there.
        Interlocked.Add(ref elapsed[i],Bench.NowTicks-start);
        Interlocked.Increment(ref calls[i]);
    }

    static void Install()
    {
        installed = true;
        main = Environment.CurrentManagedThreadId;
        Timer(0,Updater,"Update","System.Void");
        Timer(1,Updater,"FixedUpdate","System.Void");
        Timer(2,"Code.Pool.AnimationUpdateControl, Assembly-CSharp","OnUpdate","System.Void","KingArt.GameCore.Services.UpdateInfo");
        Timer(3,"KingArt.CommandStream.Playback.AbstractPlaybackPolicy, KingArt.CommandStream.Public",
            "Process","KingArt.CommandStream.Playback.Frame","KingArt.CommandStream.Control.ICommandReceiver");
        try
        {
            const string type = "KingArt.Dow.Pool.CameraCullingLODSystem, Assembly-CSharp";
            var update = Require(type,"Update","System.Void","System.Int32&","UnityEngine.BoundingSphere","KingArt.Config.VisibilityDistanceGroup");
            var remove = Require(type,"Remove","System.Void","System.Int32&");
            var clear = Require(type,"Clear","System.Void");
            var reset = Require(type,"Reset","System.Void");
            patch.Patch(clear,prefix:new HarmonyMethod(typeof(CrowdProfile),nameof(Clear)));
            patch.Patch(reset,prefix:new HarmonyMethod(typeof(CrowdProfile),nameof(Clear)));
            patch.Patch(remove,prefix:new HarmonyMethod(typeof(CrowdProfile),nameof(Remove)));
            patch.Patch(update,postfix:new HarmonyMethod(typeof(CrowdProfile),nameof(Update)));
            observing = true;
            XrStereoPlugin.L.LogInfo("Crowd bounds tracking installed.");
        }
        catch(Exception e) { XrStereoPlugin.L.LogWarning($"Crowd bounds disabled: {e.Message}"); }
    }

    static void Clear() { if (Environment.CurrentManagedThreadId == main) bounds.Clear(); }
    static void Remove(int __0) { if (Environment.CurrentManagedThreadId == main) bounds.Remove(__0); }
    static void Update(int __0, BoundingSphere __1)
    {
        if (!observing || __0 < 0 || Environment.CurrentManagedThreadId != main) return;
        var p = __1.position;
        bounds[__0]=(new Vec(p.x,p.y,p.z),__1.radius);
    }

    public static void Frame()
    {
        ready=false;
        if (XrStereoPlugin.VerifiedBuild != 27288060 || !enabled.Value) return;
        if (!installed) Install();
        for (int i=0; i<elapsed.Length; ++i)
        {
            Bench.AddExtra("cpu:crowd"+labels[i],Bench.TicksToMsF(Interlocked.Exchange(ref elapsed[i],0)));
            Bench.AddExtra("diag:calls"+labels[i],Interlocked.Exchange(ref calls[i],0));
        }
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var count = GC.CollectionCount(0);
        if (allocated != 0)
        {
            Bench.AddExtra("diag:pluginThreadKiB",(bytes-allocated)/1024f);
            Bench.AddExtra("diag:coreclrGC",count-collections);
        }
        allocated=bytes;
        collections=count;
        Bench.AddExtra("diag:bounds",bounds.Count);
        Bench.AddExtra("diag:evaluated",seen);
        Bench.AddExtra("diag:lowered",lowered);
        Bench.AddExtra("diag:keptHidden",hidden);
        Bench.AddExtra("diag:unknownBounds",missed);
        seen=lowered=hidden=missed=0;
    }

    public static void Eye(int eye,Vector3 pos,Quaternion rot,XrFovf f)
    {
        if (!observing || !enabled.Value || !Motion.Active || Motion.Menu || Motion.KeyboardMouse) return;
        var e = new CrowdEye(new(pos.x,pos.y,pos.z),new(-rot.x,-rot.y,-rot.z,rot.w),
            MathF.Tan(f.AngleLeft),MathF.Tan(f.AngleRight),MathF.Tan(f.AngleDown),MathF.Tan(f.AngleUp));
        if (eye==0) left=e;
        else
        {
            pair=new(left,e);
            range=distance.Value;
            limitNow=limit.Value;
            padding=margin.Value;
            ready=true;
        }
    }

    public static bool Apply(int index,ref VisibilityLOD lod,VisibilityLOD minimum)
    {
        if (!ready || Environment.CurrentManagedThreadId!=main) return false;
        if (!bounds.TryGetValue(index,out var b)) { missed++; return false; }
        seen++;
        if (range<=0 && !limitNow) return false;
        var choice=pair.Choose(b.Centre,b.Radius,lod==VisibilityLOD.None,limitNow,padding,range);
        if (choice==CrowdChoice.KeepHidden) { hidden++; return true; }
        if (choice==CrowdChoice.LowerDetail && lod==VisibilityLOD.Medium && minimum<=VisibilityLOD.Low)
        {
            lowered++;
            lod=VisibilityLOD.Low;
        }
        return false;
    }
}
