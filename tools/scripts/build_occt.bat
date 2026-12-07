@echo off
rem [occt] Builds RobotWin's Open CASCADE bridge into third_party\occt\win-x64 (what the app ships in its occt folder).
rem
rem   tools\scripts\build_occt.bat [path\to\OCCT-8_0_2 source] [x64 | arm64]
rem
rem [kurulum-arm64] arm64 builds third_party\occt\win-arm64 with Visual Studio's ARM64 tools: natively on Windows on ARM
rem (.github/workflows/occt-arm64.yml on GitHub's windows-11-arm runner), or cross from x64 where they are installed.
rem
rem Needs Visual Studio 2022 Build Tools (C++, CMake, Ninja). The source is Open CASCADE Technology V8_0_2 from
rem https://github.com/Open-Cascade-SAS/OCCT (tag V8_0_2), unpacked at a short path (default .o\s: OCCT's file names
rem pass Windows' 260-character limit from deep folders). Only the toolkits the bridge needs are built, with no
rem third-party libraries (no FreeType, FreeImage, FFmpeg, OpenVR, TBB or jemalloc): the bridge reads and writes
rem files, it draws nothing.
setlocal
set ROOT=%~dp0..\..
for %%i in ("%ROOT%") do set ROOT=%%~fi
set S=%~1
if "%S%"=="" set S=%ROOT%\.o\s
set ARCH=%~2
if "%ARCH%"=="" set ARCH=x64
set B=%ROOT%\.o\b-%ARCH%
if defined OCCT_BUILD set B=%OCCT_BUILD%
set OUT=%ROOT%\third_party\occt\win-%ARCH%
set VS=C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools
if not exist "%VS%\VC\Auxiliary\Build\vcvars64.bat" set VS=C:\Program Files\Microsoft Visual Studio\2022\Community
if not exist "%VS%\VC\Auxiliary\Build\vcvars64.bat" set VS=C:\Program Files\Microsoft Visual Studio\2022\Enterprise
rem wherever Visual Studio is (a CI runner's image, another edition): vswhere says
set VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe
if not exist "%VS%\VC\Auxiliary\Build" if exist "%VSWHERE%" for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.ARM64 Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -requiresAny -property installationPath`) do set VS=%%i
echo Visual Studio: %VS%
set VCVARS=vcvars64.bat
if /i "%ARCH%"=="arm64" if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" set VCVARS=vcvarsarm64.bat
if /i "%ARCH%"=="arm64" if /i not "%PROCESSOR_ARCHITECTURE%"=="ARM64" set VCVARS=vcvarsamd64_arm64.bat
call "%VS%\VC\Auxiliary\Build\%VCVARS%" >nul || exit /b 1
set CMAKE=%VS%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe
set NINJA=%VS%\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja\ninja.exe
if not exist "%CMAKE%" set CMAKE=cmake
if not exist "%NINJA%" set NINJA=ninja
if not exist "%S%\CMakeLists.txt" (echo OCCT source not found at %S% & exit /b 1)
if not exist "%B%" mkdir "%B%"
pushd "%B%"
"%CMAKE%" -G Ninja "%S%" -DCMAKE_BUILD_TYPE=Release -DBUILD_LIBRARY_TYPE=Shared -DBUILD_MODULE_Draw=OFF ^
  -DUSE_FREETYPE=OFF -DUSE_TK=OFF -DUSE_TCL=OFF -DUSE_OPENGL=OFF -DUSE_GLES2=OFF -DUSE_D3D=OFF -DUSE_TBB=OFF ^
  -DUSE_VTK=OFF -DUSE_FREEIMAGE=OFF -DUSE_FFMPEG=OFF -DUSE_OPENVR=OFF -DUSE_RAPIDJSON=OFF -DUSE_DRACO=OFF ^
  -DUSE_MMGR_TYPE=NATIVE -DBUILD_DOC_Overview=OFF -DBUILD_USE_PCH=OFF || exit /b 1
rem [kurulum-arm64] source files the compiler crashes on when optimising (OCCT_NO_OPT=name;name, the files' base names) are
rem built without optimisation: Visual Studio 2026's ARM64 compiler fails inside BRepGraph_LayerTopoSupplement.cxx (C1001)
if defined OCCT_NO_OPT powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\tools\scripts\ninja_no_opt.ps1" "%B%\build.ninja" "%OCCT_NO_OPT%" || exit /b 1
"%NINJA%" TKDESTEP TKDEIGES TKMesh TKRWMesh || exit /b 1
popd
if not exist "%B%\shim" mkdir "%B%\shim"
pushd "%B%\shim"
cl /nologo /O2 /EHsc /MD /std:c++17 /DNDEBUG /I"%B%\inc" "%ROOT%\CoreSim\native\occt\rw_occt.cpp" /LD /Fe:RobotWin.Occt.dll ^
  /link /LIBPATH:"%B%\win64\vc14\lib" TKernel.lib TKMath.lib TKBRep.lib TKG2d.lib TKG3d.lib TKGeomBase.lib TKTopAlgo.lib ^
  TKMesh.lib TKXSBase.lib TKDESTEP.lib TKDEIGES.lib TKXCAF.lib TKLCAF.lib TKCAF.lib TKCDF.lib TKRWMesh.lib TKDE.lib || exit /b 1
popd
if not exist "%OUT%" mkdir "%OUT%"
copy /y "%B%\shim\RobotWin.Occt.dll" "%OUT%" >nul
rem The toolkits the bridge loads (its dependency closure) and the Visual C++ runtime beside them.
for %%t in (TKernel TKMath TKG2d TKG3d TKGeomBase TKBRep TKGeomAlgo TKTopAlgo TKPrim TKBO TKBool TKShHealing TKMesh TKHLR TKService TKV3d TKCDF TKLCAF TKCAF TKVCAF TKXCAF TKXSBase TKDE TKDESTEP TKDEIGES TKRWMesh) do copy /y "%B%\win64\vc14\bin\%%t.dll" "%OUT%" >nul
rem the Visual C++ runtime's folder is named by its toolset (VC143 in Visual Studio 2022, a later number after it)
for /d %%r in ("%VS%\VC\Redist\MSVC\*") do for /d %%c in ("%%r\%ARCH%\Microsoft.VC14*.CRT") do if exist "%%c\msvcp140.dll" set CRT=%%c
rem vcruntime140_1 is x64's exception helper: the ARM64 runtime's copy of it is for ARM64EC, which no native ARM64 module imports
set CRTFILES=msvcp140.dll msvcp140_2.dll vcruntime140.dll vcruntime140_1.dll
if /i "%ARCH%"=="arm64" set CRTFILES=msvcp140.dll msvcp140_2.dll vcruntime140.dll
for %%f in (%CRTFILES%) do copy /y "%CRT%\%%f" "%OUT%" >nul
copy /y "%S%\LICENSE_LGPL_21.txt" "%ROOT%\third_party\occt\" >nul
copy /y "%S%\OCCT_LGPL_EXCEPTION.txt" "%ROOT%\third_party\occt\" >nul
echo Open CASCADE bridge in %OUT%
