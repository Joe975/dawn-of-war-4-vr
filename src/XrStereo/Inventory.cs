using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace DawnOfWar4Vr.XrStereo;

// Read-only snapshot written at each bench start (2026-12-10): every camera (enabled or not) with
// its target and HD settings, UI canvases by render mode, the SRP XR state, the single-pass stereo
// keywords and whether HDRP's profiling samplers record anything in this player. Each section is
// independent, so one failing interop call doesn't hide the rest.
internal static class Inventory
{
    private static readonly string[] ProbeSamplers = { "RenderShadowMaps", "Inl_RenderShadowMaps", "ForwardOpaque", "TemporalAntialiasing", "CullResultsCull" };
    private static Recorder[] probes;

    public static void Write(string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# inventory {DateTime.Now:yyyy-MM-ddTHH:mm:ss} frame {Time.frameCount}");
        Try(sb, "pacing", s => s.AppendLine($"maxQueuedFrames={QualitySettings.maxQueuedFrames} vSync={QualitySettings.vSyncCount} targetFrameRate={Application.targetFrameRate}"));
        Try(sb, "monitor", s => s.AppendLine($"desktopSkipped={DesktopScene.Skipped}"));
        Try(sb, "cameras", Cameras);
        Try(sb, "canvases", Canvases);
        Try(sb, "xr", Xr);
        Try(sb, "xr pass probe", s => s.AppendLine($"xrPassProbe.enabledWithOneView={ProbePass()}"));
        // One of these two crashed coreclr (c0000005 +0x56525, 2026-12-10 09:08), so they only run when
        // BepInEx/xr-inventory-deep.txt names them ("keywords" and/or "samplers").
        var deepPath = Path.Combine(BepInEx.Paths.BepInExRootPath, "xr-inventory-deep.txt");
        var deep = File.Exists(deepPath) ? File.ReadAllText(deepPath) : "";
        if (deep.Length > 0) File.Delete(deepPath);
        if (deep.Contains("keywords")) Try(sb, "stereo keywords", Keywords);
        if (deep.Contains("samplers")) Try(sb, "profiling samplers", Samplers);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, sb.ToString());
    }

    private static void Try(StringBuilder sb, string name, Action<StringBuilder> section)
    {
        sb.AppendLine("## " + name);
        try { section(sb); }
        catch (Exception ex) { sb.AppendLine($"section failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    private static void Cameras(StringBuilder sb)
    {
        var all = Camera.allCameras;
        sb.AppendLine($"Camera.allCamerasCount={Camera.allCamerasCount} (enabled cameras)");
        foreach (var c in all) Describe(sb, c);
        sb.AppendLine("-- all Camera objects (Resources.FindObjectsOfTypeAll)");
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<Camera>()))
        {
            var c = o.TryCast<Camera>();
            if (c != null) Describe(sb, c);
        }
    }

    private static void Describe(StringBuilder sb, Camera c)
    {
        var hd = c.GetComponent<HDAdditionalCameraData>();
        var rt = c.targetTexture;
        sb.AppendLine($"{c.name}\tenabled={c.enabled}\tactive={c.gameObject.activeInHierarchy}\tdepth={c.depth}\ttype={c.cameraType}" +
            $"\ttarget={(rt != null ? $"{rt.name}:{rt.width}x{rt.height}" : "screen")}\tmask=0x{c.cullingMask:X8}\tfov={c.fieldOfView:0.#}\tortho={c.orthographic}" +
            $"\thd={(hd != null ? $"aa={hd.antialiasing},custom={hd.customRenderingSettings},xr={hd.xrRendering}" : "none")}");
    }

    private static void Canvases(StringBuilder sb)
    {
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Canvas>()))
        {
            var cv = o.TryCast<Canvas>();
            if (cv == null) continue;
            sb.AppendLine($"{cv.name}\tmode={cv.renderMode}\tenabled={cv.isActiveAndEnabled}\tcamera={(cv.worldCamera != null ? cv.worldCamera.name : "-")}\torder={cv.sortingOrder}");
        }
    }

    private static void Xr(StringBuilder sb)
    {
        sb.AppendLine($"XRSystem.displayActive={XRSystem.displayActive} singlePassAllowed={XRSystem.singlePassAllowed} TextureXR.slices={TextureXR.slices} useTexArray={TextureXR.useTexArray}");
        sb.AppendLine($"SystemInfo.supportsMultiview={SystemInfo.supportsMultiview} supportsGpuRecorder={SystemInfo.supportsGpuRecorder} graphicsDeviceType={SystemInfo.graphicsDeviceType}");
    }

    private static void Keywords(StringBuilder sb)
    {
        foreach (var name in new[] { "HDRP/Lit", "HDRP/Unlit", "Hidden/HDRP/FinalPass", "Hidden/HDRP/DeferredTile" })
        {
            var shader = Shader.Find(name);
            if (shader == null) { sb.AppendLine($"{name}: not found"); continue; }
            var names = shader.keywordSpace.keywordNames;
            var stereo = new List<string>();
            for (var i = 0; i < names.Length; i++)
            {
                var k = names[i];
                if (k.Contains("STEREO") || k.Contains("INSTANCING") || k.Contains("MULTIVIEW")) stereo.Add(k);
            }
            sb.AppendLine($"{name}: {names.Length} local keywords; stereo/instancing: [{string.Join(",", stereo)}]");
        }
        var globals = Shader.globalKeywords;
        var found = new List<string>();
        for (var i = 0; i < globals.Length; i++)
        {
            var n = globals[i].name;
            if (n.Contains("STEREO") || n.Contains("MULTIVIEW")) found.Add(n);
        }
        sb.AppendLine($"global keywords {globals.Length}; stereo: [{string.Join(",", found)}]");
    }

    private static void Samplers(StringBuilder sb)
    {
        var list = new Il2CppSystem.Collections.Generic.List<string>();
        var count = Sampler.GetNames(list);
        sb.AppendLine($"Sampler.GetNames: {count}");
        var hdrpNames = new HashSet<string>(Enum.GetNames(typeof(HDProfileId)));
        var hdrpFound = 0;
        for (var i = 0; i < list.Count; i++) if (hdrpNames.Contains(list[i])) hdrpFound++;
        sb.AppendLine($"HDProfileId names present as samplers: {hdrpFound} of {hdrpNames.Count}");
        if (probes == null)
        {
            probes = new Recorder[ProbeSamplers.Length];
            for (var i = 0; i < probes.Length; i++) { probes[i] = Recorder.Get(ProbeSamplers[i]); probes[i].enabled = true; }
            sb.AppendLine("probe recorders enabled now; their counts appear in the next inventory");
        }
        else
        {
            for (var i = 0; i < probes.Length; i++)
                sb.AppendLine($"recorder {ProbeSamplers[i]}: valid={probes[i].isValid} cpu_ns={probes[i].elapsedNanoseconds} n={probes[i].sampleBlockCount} gpu_ns={probes[i].gpuElapsedNanoseconds} gn={probes[i].gpuSampleBlockCount}");
        }
        sb.AppendLine("-- first 300 sampler names");
        for (var i = 0; i < list.Count && i < 300; i++) sb.AppendLine(list[i]);
    }

    // Does an XRPass with one view report enabled? False means ENABLE_VR/ENABLE_XR_MODULE were off when
    // SRP Core was compiled and HDRP will treat every pass as non-XR.
    private static bool ProbePass()
    {
        var info = new XRPassCreateInfo();
        info.multipassId = 0;
        info.cullingPassId = 0;
        var pass = XRPass.CreateDefault(info);
        pass.AddView(new XRView(Matrix4x4.identity, Matrix4x4.identity, Matrix4x4.identity, false, new Rect(0, 0, 16, 16), null, null, 0));
        var enabled = pass.enabled;
        var views = pass.viewCount;
        pass.Release();
        XrStereoPlugin.L.LogInfo($"XRPass probe: viewCount={views} enabled={enabled}");
        return enabled;
    }
}
