@echo off
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%V in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSROOT=%%V"
if not defined VSROOT exit /b 1
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
set "FXC=%WindowsSdkVerBinPath%x64\fxc.exe"
set "SRC=%~dp0"
set "OUT=%~dp0..\obj\native"
if not exist "%OUT%" mkdir "%OUT%"
pushd "%OUT%" || exit /b 1
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E AtmospherePs /Vn tmAtmospherePs /Fh tm_atmosphere.h "%SRC%SkyPipeline.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E CloudLutPs /Vn tmCloudLutPs /Fh tm_cloud_lut.h "%SRC%SkyPipeline.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E RiftResolvePs /Vn tmRiftResolvePs /Fh tm_rift_resolve.h "%SRC%SkyPipeline.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E ResolveRawPs /Vn tmResolveRawPs /Fh tm_resolve_raw.h "%SRC%SkyPipeline.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T vs_5_0 /E Vs /Vn tmVs /Fh tm_vs.h "%SRC%TheMountaineerSky.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E SkyPs /Vn tmSkyPs /Fh tm_sky.h "%SRC%TheMountaineerSky.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E RiftPs /Vn tmRiftPs /Fh tm_rift.h "%SRC%TheMountaineerSky.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E SunMaskPs /Vn tmSunMaskPs /Fh tm_sunmask.h "%SRC%TheMountaineerSky.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E SunScatterPs /Vn tmSunScatterPs /Fh tm_sunscatter.h "%SRC%TheMountaineerSky.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E SunCompositePs /Vn tmSunCompPs /Fh tm_suncomp.h "%SRC%TheMountaineerSky.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E RiftLightMaskPs /Vn tmRiftLightMaskPs /Fh tm_riftlightmask.h "%SRC%TheMountaineerSky.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E RiftLightBlurPs /Vn tmRiftLightBlurPs /Fh tm_riftlightblur.h "%SRC%TheMountaineerSky.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E RiftLightCompPs /Vn tmRiftLightCompPs /Fh tm_riftlightcomp.h "%SRC%TheMountaineerSky.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E EmpPs /Vn tmEmpPs /Fh tm_emp.h "%SRC%PeakEmp.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E EmpSurfacePs /Vn tmEmpSurfacePs /Fh tm_emp_surface.h "%SRC%PeakEmp.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T vs_5_0 /E CatalogueVs /Vn tmCatalogueVs /Fh tm_catalogue.h "%SRC%EarthWarp.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T vs_5_0 /E CargoVs /Vn tmCargoVs /Fh tm_cargo.h "%SRC%EarthWarp.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E StarlightPs /Vn tmStarlightPs /Fh tm_starlight.h "%SRC%EarthWarp.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E WarpPs /Vn tmWarpPs /Fh tm_warp.h "%SRC%EarthWarp.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T vs_5_0 /E PresentVs /Vn tmPresentVs /Fh tm_present_vs.h "%SRC%EarthWarp.hlsl" || goto :fail
"%FXC%" /nologo /WX /O2 /T ps_5_0 /E PresentPs /Vn tmPresentPs /Fh tm_present.h "%SRC%EarthWarp.hlsl" || goto :fail
cl /nologo /W4 /WX /O2 /MT /EHsc /std:c++17 /LD /I. "%SRC%TheMountaineerSky.cpp" /link /OUT:TheMountaineer.Native.dll /IMPLIB:TheMountaineer.Native.lib || goto :fail
popd
exit /b 0
:fail
popd
exit /b 1
