using System;
using System.IO;
using System.Runtime.InteropServices;

namespace TheMountaineer;

internal sealed class SkyNative
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct SkyFrame
    {
        public float SunX, SunY, Aspect, Time;
        public float AtmAlt, AtmDensity, CloudFactor, CloudBase;
        public float Rain, CamCloudKm, CamPitch, CloudSeaFactor;
        public float CamX, CamY, ViewW, ViewH;
        public float RiftSeed, RiftDensity, RiftCrack, SpaceOpenBias;
        public float Pixelate, CloudWindX, CloudWindY, RiftLightSpread;
        public float SpaceOpenSlope, Storm, RainScroll, BelowStorm;
        public float FarFlashAX, FarFlashAY, FarFlashARadius, FarFlashAIntensity;
        public float FarFlashBX, FarFlashBY, FarFlashBRadius, FarFlashBIntensity;
        public float NearFlashX, NearFlashY, NearFlashRadius, NearFlashIntensity;
        public float SunScreenX, SunScreenY, SeaElevation, Peak;
        public float EmpAltitudeKm, EmpPhase, EmpStrength, EmpVisibility;
        public float WarpTime, StarX, StarY, WarpActive;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SunFrame
    {
        public float SunX, SunY, Aspect, Radius;
        public float R, G, B, Strength;
        public float Reach, Debug;
        public int Samples, Flipped;
        public int CropX, CropY, CropW, CropH;
        public float GridW, GridH, CamX, CamY;
        public float ViewW, ViewH, RiftSeed, RiftDensity;
        public float RiftCrack, SpaceOpenBias, SpaceOpenSlope, Peak;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RiftLightFrame
    {
        public float R, G, B, RiftStrength;
        public float AmbientStrength, InvHdrScale, BlurStepX, BlurStepY;
        public int Flipped;
        public float DebugMode, LightningRiftStrength, LightningAmbientStrength;
    }

    [StructLayout(LayoutKind.Sequential, Size = 96)]
    internal struct EmpFrame
    {
        public float Age, Strength, Exposure, Buildup;
        public float Interference, Time, SurfacePhase, SurfaceStrength;
        public float CamX, CamY, ViewW, ViewH;
        public float YSign, BlurOnly, BulletTimeAmount, BulletTimePhase;
        public float WarpTime, StarX, StarY, WarpActive;
        public float CargoX, CargoY, Aspect, PixelPerfect;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int ReadInt();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr ReadPtr();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr SubmitSky(IntPtr compositeRt, IntPtr rainTex, ref SkyFrame frame);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr SubmitSun(IntPtr terrainTex, ref SunFrame frame);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr SubmitRiftLight(ref RiftLightFrame frame);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr SubmitEmp(IntPtr scene, IntPtr target, IntPtr terrain, ref EmpFrame frame);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SubmitPeakWall(IntPtr data, int width, int height);

    internal readonly IntPtr SkyEvent;
    internal readonly IntPtr SunEvent;
    internal readonly IntPtr RiftLightEvent;
    internal readonly IntPtr EmpEvent;
    internal readonly SubmitSky PrepareSky;
    internal readonly SubmitSun PrepareSun;
    internal readonly SubmitRiftLight PrepareRiftLight;
    internal readonly SubmitEmp PrepareEmp;
    internal readonly ReadInt Status;
    private readonly ReadPtr diagnostics;
    private readonly SubmitPeakWall setPeakWall;
    internal string Diagnostics => Marshal.PtrToStringAnsi(diagnostics()) ?? "";

    internal SkyNative()
    {
        string path = Path.Combine(Plugin.Directory, "TheMountaineer.Native.dll");
        IntPtr dll = LoadLibraryExW(path, IntPtr.Zero, 0x900);
        if (dll == IntPtr.Zero)
            throw new DllNotFoundException($"TheMountaineer.Native.dll not found or failed to load ({path}): Win32 {Marshal.GetLastWin32Error()}");
        try
        {
            if (Export<ReadInt>(dll, "TM_Version")() != 13)
                throw new InvalidOperationException("TheMountaineer native ABI mismatch.");
            SkyEvent = Export<ReadPtr>(dll, "TM_SkyEvent")();
            SunEvent = Export<ReadPtr>(dll, "TM_SunEvent")();
            RiftLightEvent = Export<ReadPtr>(dll, "TM_RiftLightEvent")();
            EmpEvent = Export<ReadPtr>(dll, "TM_EmpEvent")();
            PrepareSky = Export<SubmitSky>(dll, "TM_PrepareSky");
            PrepareSun = Export<SubmitSun>(dll, "TM_PrepareSun");
            PrepareRiftLight = Export<SubmitRiftLight>(dll, "TM_PrepareRiftLight");
            PrepareEmp = Export<SubmitEmp>(dll, "TM_PrepareEmp");
            Status = Export<ReadInt>(dll, "TM_Status");
            diagnostics = Export<ReadPtr>(dll, "TM_Diagnostics");
            setPeakWall = Export<SubmitPeakWall>(dll, "TM_SetPeakWall");
        }
        catch
        {
            FreeLibrary(dll);
            throw;
        }
    }

    internal void UploadPeakWall(byte[]? thresholds)
    {
        if (thresholds == null)
        {
            Marshal.ThrowExceptionForHR(setPeakWall(IntPtr.Zero, 0, 0));
            return;
        }
        if (thresholds.Length != PeakTerrain.Width * PeakTerrain.Height)
            throw new ArgumentException("Peak wall field has the wrong size.", nameof(thresholds));
        var pin = GCHandle.Alloc(thresholds, GCHandleType.Pinned);
        try { Marshal.ThrowExceptionForHR(setPeakWall(pin.AddrOfPinnedObject(), PeakTerrain.Width, PeakTerrain.Height)); }
        finally { pin.Free(); }
    }

    private static T Export<T>(IntPtr dll, string name) where T : Delegate
    {
        IntPtr proc = GetProcAddress(dll, name);
        if (proc == IntPtr.Zero)
            throw new EntryPointNotFoundException($"TheMountaineer.Native.dll missing required export '{name}'.");
        return Marshal.GetDelegateForFunctionPointer<T>(proc);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr module);
}
