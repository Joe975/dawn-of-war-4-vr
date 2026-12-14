using System.Runtime.InteropServices;

namespace DawnOfWar4Vr.XrStereo;

// Minimal OpenXR 1.0 + XR_KHR_D3D11_enable bindings. Layouts follow openxr.h (x64).
internal static class XrType
{
    public const int InstanceCreateInfo = 3, SystemGetInfo = 4, ViewLocateInfo = 6, View = 7,
        SessionCreateInfo = 8, SwapchainCreateInfo = 9, SessionBeginInfo = 10, ViewState = 11,
        FrameEndInfo = 12, EventDataBuffer = 16, EventDataSessionStateChanged = 18,
        FrameWaitInfo = 33, CompositionLayerProjection = 35, ReferenceSpaceCreateInfo = 37,
        ViewConfigurationView = 41, FrameState = 44, FrameBeginInfo = 46,
        CompositionLayerProjectionView = 48, SwapchainImageAcquireInfo = 55,
        SwapchainImageWaitInfo = 56, SwapchainImageReleaseInfo = 57,
        GraphicsBindingD3D11 = 1000027000, SwapchainImageD3D11 = 1000027001,
        GraphicsRequirementsD3D11 = 1000027002;
}

internal enum XrSessionState
{
    Unknown = 0, Idle = 1, Ready = 2, Synchronized = 3, Visible = 4, Focused = 5,
    Stopping = 6, LossPending = 7, Exiting = 8
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrPosef
{
    public float Qx, Qy, Qz, Qw, Px, Py, Pz;
    public static XrPosef Identity => new() { Qw = 1 };
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrFovf { public float AngleLeft, AngleRight, AngleUp, AngleDown; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XrApplicationInfo
{
    public fixed byte ApplicationName[128];
    public uint ApplicationVersion;
    public fixed byte EngineName[128];
    public uint EngineVersion;
    public ulong ApiVersion;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XrInstanceCreateInfo
{
    public int Type; public IntPtr Next; public ulong CreateFlags;
    public XrApplicationInfo ApplicationInfo;
    public uint EnabledApiLayerCount; public IntPtr EnabledApiLayerNames;
    public uint EnabledExtensionCount; public IntPtr EnabledExtensionNames;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrSystemGetInfo { public int Type; public IntPtr Next; public int FormFactor; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrGraphicsRequirementsD3D11
{
    public int Type; public IntPtr Next; public uint LuidLow; public int LuidHigh; public int MinFeatureLevel;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrGraphicsBindingD3D11 { public int Type; public IntPtr Next; public IntPtr Device; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrSessionCreateInfo { public int Type; public IntPtr Next; public ulong CreateFlags; public ulong SystemId; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrSessionBeginInfo { public int Type; public IntPtr Next; public int PrimaryViewConfigurationType; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrReferenceSpaceCreateInfo { public int Type; public IntPtr Next; public int ReferenceSpaceType; public XrPosef Pose; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrViewConfigurationView
{
    public int Type; public IntPtr Next;
    public uint RecommendedWidth, MaxWidth, RecommendedHeight, MaxHeight, RecommendedSamples, MaxSamples;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrSwapchainCreateInfo
{
    public int Type; public IntPtr Next; public ulong CreateFlags; public ulong UsageFlags; public long Format;
    public uint SampleCount, Width, Height, FaceCount, ArraySize, MipCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrSwapchainImageD3D11 { public int Type; public IntPtr Next; public IntPtr Texture; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrInfoHeader { public int Type; public IntPtr Next; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrSwapchainImageWaitInfo { public int Type; public IntPtr Next; public long Timeout; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrFrameState
{
    public int Type; public IntPtr Next; public long PredictedDisplayTime; public long PredictedDisplayPeriod; public uint ShouldRender;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrViewLocateInfo { public int Type; public IntPtr Next; public int ViewConfigurationType; public long DisplayTime; public ulong Space; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrViewState { public int Type; public IntPtr Next; public ulong ViewStateFlags; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrView { public int Type; public IntPtr Next; public XrPosef Pose; public XrFovf Fov; }

[StructLayout(LayoutKind.Sequential)]
internal struct XrCompositionLayerProjectionView
{
    public int Type; public IntPtr Next; public XrPosef Pose; public XrFovf Fov;
    public ulong Swapchain; public int OffsetX, OffsetY, ExtentWidth, ExtentHeight; public uint ImageArrayIndex;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrCompositionLayerProjection
{
    public int Type; public IntPtr Next; public ulong LayerFlags; public ulong Space; public uint ViewCount; public IntPtr Views;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XrFrameEndInfo
{
    public int Type; public IntPtr Next; public long DisplayTime; public int EnvironmentBlendMode; public uint LayerCount; public IntPtr Layers;
}

internal sealed class XrException : Exception
{
    public XrException(string call, int result) : base($"{call} failed: XrResult {result}") => Result = result;
    public int Result { get; }
}

internal sealed unsafe class OpenXr
{
    private readonly delegate* unmanaged<ulong, byte*, IntPtr*, int> getProc;
    public delegate* unmanaged<XrInstanceCreateInfo*, ulong*, int> CreateInstance;
    public delegate* unmanaged<ulong, int> DestroyInstance;
    public delegate* unmanaged<ulong, XrSystemGetInfo*, ulong*, int> GetSystem;
    public delegate* unmanaged<ulong, ulong, XrGraphicsRequirementsD3D11*, int> GetD3D11GraphicsRequirements;
    public delegate* unmanaged<ulong, XrSessionCreateInfo*, ulong*, int> CreateSession;
    public delegate* unmanaged<ulong, int> DestroySession;
    public delegate* unmanaged<ulong, byte*, int> PollEvent;
    public delegate* unmanaged<ulong, XrSessionBeginInfo*, int> BeginSession;
    public delegate* unmanaged<ulong, int> EndSession;
    public delegate* unmanaged<ulong, XrReferenceSpaceCreateInfo*, ulong*, int> CreateReferenceSpace;
    public delegate* unmanaged<ulong, ulong, int, uint, uint*, XrViewConfigurationView*, int> EnumerateViewConfigurationViews;
    public delegate* unmanaged<ulong, uint, uint*, long*, int> EnumerateSwapchainFormats;
    public delegate* unmanaged<ulong, XrSwapchainCreateInfo*, ulong*, int> CreateSwapchain;
    public delegate* unmanaged<ulong, uint, uint*, XrSwapchainImageD3D11*, int> EnumerateSwapchainImages;
    public delegate* unmanaged<ulong, XrInfoHeader*, XrFrameState*, int> WaitFrame;
    public delegate* unmanaged<ulong, XrInfoHeader*, int> BeginFrame;
    public delegate* unmanaged<ulong, XrFrameEndInfo*, int> EndFrame;
    public delegate* unmanaged<ulong, XrViewLocateInfo*, XrViewState*, uint, uint*, XrView*, int> LocateViews;
    public delegate* unmanaged<ulong, XrInfoHeader*, uint*, int> AcquireSwapchainImage;
    public delegate* unmanaged<ulong, XrSwapchainImageWaitInfo*, int> WaitSwapchainImage;
    public delegate* unmanaged<ulong, XrInfoHeader*, int> ReleaseSwapchainImage;

    public OpenXr(string loaderPath)
    {
        var lib = NativeLibrary.Load(loaderPath);
        getProc = (delegate* unmanaged<ulong, byte*, IntPtr*, int>)NativeLibrary.GetExport(lib, "xrGetInstanceProcAddr");
        CreateInstance = (delegate* unmanaged<XrInstanceCreateInfo*, ulong*, int>)Proc(0, "xrCreateInstance");
    }

    public IntPtr Proc(ulong instance, string name)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(name + "\0");
        IntPtr fn;
        fixed (byte* p = bytes)
            Check(getProc(instance, p, &fn), "xrGetInstanceProcAddr " + name);
        return fn;
    }

    public void LoadInstanceFunctions(ulong instance)
    {
        DestroyInstance = (delegate* unmanaged<ulong, int>)Proc(instance, "xrDestroyInstance");
        GetSystem = (delegate* unmanaged<ulong, XrSystemGetInfo*, ulong*, int>)Proc(instance, "xrGetSystem");
        GetD3D11GraphicsRequirements = (delegate* unmanaged<ulong, ulong, XrGraphicsRequirementsD3D11*, int>)Proc(instance, "xrGetD3D11GraphicsRequirementsKHR");
        CreateSession = (delegate* unmanaged<ulong, XrSessionCreateInfo*, ulong*, int>)Proc(instance, "xrCreateSession");
        DestroySession = (delegate* unmanaged<ulong, int>)Proc(instance, "xrDestroySession");
        PollEvent = (delegate* unmanaged<ulong, byte*, int>)Proc(instance, "xrPollEvent");
        BeginSession = (delegate* unmanaged<ulong, XrSessionBeginInfo*, int>)Proc(instance, "xrBeginSession");
        EndSession = (delegate* unmanaged<ulong, int>)Proc(instance, "xrEndSession");
        CreateReferenceSpace = (delegate* unmanaged<ulong, XrReferenceSpaceCreateInfo*, ulong*, int>)Proc(instance, "xrCreateReferenceSpace");
        EnumerateViewConfigurationViews = (delegate* unmanaged<ulong, ulong, int, uint, uint*, XrViewConfigurationView*, int>)Proc(instance, "xrEnumerateViewConfigurationViews");
        EnumerateSwapchainFormats = (delegate* unmanaged<ulong, uint, uint*, long*, int>)Proc(instance, "xrEnumerateSwapchainFormats");
        CreateSwapchain = (delegate* unmanaged<ulong, XrSwapchainCreateInfo*, ulong*, int>)Proc(instance, "xrCreateSwapchain");
        EnumerateSwapchainImages = (delegate* unmanaged<ulong, uint, uint*, XrSwapchainImageD3D11*, int>)Proc(instance, "xrEnumerateSwapchainImages");
        WaitFrame = (delegate* unmanaged<ulong, XrInfoHeader*, XrFrameState*, int>)Proc(instance, "xrWaitFrame");
        BeginFrame = (delegate* unmanaged<ulong, XrInfoHeader*, int>)Proc(instance, "xrBeginFrame");
        EndFrame = (delegate* unmanaged<ulong, XrFrameEndInfo*, int>)Proc(instance, "xrEndFrame");
        LocateViews = (delegate* unmanaged<ulong, XrViewLocateInfo*, XrViewState*, uint, uint*, XrView*, int>)Proc(instance, "xrLocateViews");
        AcquireSwapchainImage = (delegate* unmanaged<ulong, XrInfoHeader*, uint*, int>)Proc(instance, "xrAcquireSwapchainImage");
        WaitSwapchainImage = (delegate* unmanaged<ulong, XrSwapchainImageWaitInfo*, int>)Proc(instance, "xrWaitSwapchainImage");
        ReleaseSwapchainImage = (delegate* unmanaged<ulong, XrInfoHeader*, int>)Proc(instance, "xrReleaseSwapchainImage");
    }

    public static int Check(int result, string call)
    {
        if (result < 0) throw new XrException(call, result);
        return result;
    }
}

// Raw COM vtable calls on the game's D3D11 device.
internal static unsafe class D3D11
{
    private static IntPtr Fn(IntPtr obj, int slot) => (*(IntPtr**)obj)[slot];

    public static IntPtr DeviceFromResource(IntPtr resource)
    {
        IntPtr device;
        ((delegate* unmanaged<IntPtr, IntPtr*, void>)Fn(resource, 3))(resource, &device); // ID3D11DeviceChild::GetDevice
        return device;
    }

    public static IntPtr ImmediateContext(IntPtr device)
    {
        IntPtr context;
        ((delegate* unmanaged<IntPtr, IntPtr*, void>)Fn(device, 40))(device, &context); // ID3D11Device::GetImmediateContext
        return context;
    }

    // ID3D11DeviceContext::Flush, slot 111 in the Windows SDK d3d11.h.
    // Only called on Unity's render thread. Does not wait for GPU completion.
    public static void Flush(IntPtr context) =>
        ((delegate* unmanaged<IntPtr, void>)Fn(context, 111))(context);

    public static void CopyResource(IntPtr context, IntPtr dst, IntPtr src) =>
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Fn(context, 47))(context, dst, src);

    [StructLayout(LayoutKind.Sequential)]
    private struct Box { public uint Left, Top, Front, Right, Bottom, Back; }

    // Copy the top-left width x height of src into the top-left of dst (CopySubresourceRegion, slot 46).
    public static void CopyRegion(IntPtr context, IntPtr dst, IntPtr src, int width, int height)
    {
        var fn = (delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, Box*, void>)Fn(context, 46);
        var box = new Box { Left = 0, Top = 0, Front = 0, Right = (uint)width, Bottom = (uint)height, Back = 1 };
        fn(context, dst, 0, 0, 0, 0, src, 0, &box);
    }

    // Copy src into dst upside down, one row per CopySubresourceRegion (ID3D11DeviceContext slot 46).
    // Unity's D3D11 render textures are bottom-up; OpenXR swapchain images are top-down.
    public static void CopyFlippedRows(IntPtr context, IntPtr dst, IntPtr src, int width, int height)
    {
        var fn = (delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, Box*, void>)Fn(context, 46);
        var box = new Box { Left = 0, Right = (uint)width, Front = 0, Back = 1 };
        for (var y = 0; y < height; y++)
        {
            box.Top = (uint)y;
            box.Bottom = (uint)y + 1;
            fn(context, dst, 0, 0, (uint)(height - 1 - y), 0, src, 0, &box);
        }
    }

    public static bool EnableMultithreadProtection(IntPtr device)
    {
        var iid = new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0"); // ID3D10Multithread
        IntPtr mt;
        var hr = ((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Fn(device, 0))(device, &iid, &mt);
        if (hr < 0) return false;
        ((delegate* unmanaged<IntPtr, int, int>)Fn(mt, 5))(mt, 1); // SetMultithreadProtected(TRUE)
        ((delegate* unmanaged<IntPtr, uint>)Fn(mt, 2))(mt);         // Release
        return true;
    }
}
