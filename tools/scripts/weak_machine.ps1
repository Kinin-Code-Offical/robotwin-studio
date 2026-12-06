<#
.SYNOPSIS
  [d13-3] The performance check (--perf-check) on a weak computer, emulated: the app runs in a job object with fewer
  cores, slower cores and less memory, and every world template's real-time ratio is set against this computer's.

.DESCRIPTION
  The job holds the app and every process it starts (the check measures each world in a process of its own):
    - Cores:    the logical processors it may use (on a computer with two threads per core, one per core);
    - Speed:    each of those cores' share of one of this computer's cores (a hard cap on the job's CPU time);
    - MemoryGB: the memory all its processes together may commit.
  The defaults (2 cores at 30 %, 4 GB) stand for a low-end laptop. The real-time ratio is simulated seconds per
  wall-clock second: 1 keeps pace, 3 is three times as fast as real time.
  The runs use their own profile folder under -Out, never the user's settings.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\scripts\weak_machine.ps1
  powershell -ExecutionPolicy Bypass -File tools\scripts\weak_machine.ps1 -Cores 4 -Speed 0.5 -MemoryGB 8 -Filter car,scara
#>
param(
    [string]$Exe = "",
    [int]$Cores = 2,
    [double]$Speed = 0.30,
    [double]$MemoryGB = 4,
    [double]$Seconds = 1.0,
    [string]$Filter = "",
    [string]$Out = "logs/weak-machine",
    [switch]$NoReference
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")
Set-Location $RepoRoot

if (-not $Exe) {
    $Exe = Get-ChildItem -Path "builds\RobotWin.Studio\Release", "builds\RobotWin.Studio\Debug" -Filter RobotWinStudio.exe -Recurse -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
    if (-not $Exe) { throw "RobotWinStudio.exe yok: önce derleyin (dotnet build -c Release) ya da -Exe verin." }
}
$Exe = (Resolve-Path $Exe).Path
$OutDir = [System.IO.Path]::GetFullPath((Join-Path $RepoRoot $Out))
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

public static class WeakJob
{
    [StructLayout(LayoutKind.Sequential)]
    struct Basic
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Io { public ulong R, W, O, RB, WB, OB; }

    [StructLayout(LayoutKind.Sequential)]
    struct Extended
    {
        public Basic Basic;
        public Io Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CpuRate { public uint ControlFlags, Rate; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo
    {
        public int cb;
        public string Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2Size;
        public IntPtr Reserved2, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInformation { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, ref Extended info, int size);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, ref CpuRate info, int size);
    [DllImport("kernel32", SetLastError = true)] static extern bool QueryInformationJobObject(IntPtr job, int kind, ref Extended info, int size, IntPtr returned);
    [DllImport("kernel32", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcess(string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inherit,
        uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInformation info);
    [DllImport("kernel32", SetLastError = true)] static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32", SetLastError = true)] static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32", SetLastError = true)] static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32", SetLastError = true)] static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32", SetLastError = true)] static extern bool CloseHandle(IntPtr handle);

    const int ExtendedLimits = 9, CpuRateControl = 15;
    const uint LimitAffinity = 0x10, LimitJobMemory = 0x200, KillOnClose = 0x2000;
    const uint CpuEnable = 0x1, CpuHardCap = 0x4;
    const uint Suspended = 0x4;

    public static long PeakBytes;

    // The process starts suspended, is put in the job, then runs: it and whatever it starts are under the limits from
    // their first instruction. Closing the job ends anything left.
    public static int Run(string exe, string commandLine, string directory, ulong affinity, int rate, long memoryBytes)
    {
        IntPtr job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var limits = new Extended();
            limits.Basic.LimitFlags = LimitAffinity | LimitJobMemory | KillOnClose;
            limits.Basic.Affinity = new UIntPtr(affinity);
            limits.JobMemoryLimit = new UIntPtr((ulong)memoryBytes);
            if (!SetInformationJobObject(job, ExtendedLimits, ref limits, Marshal.SizeOf(typeof(Extended)))) throw new Win32Exception();
            var cpu = new CpuRate();
            cpu.ControlFlags = CpuEnable | CpuHardCap;
            cpu.Rate = (uint)rate;
            if (!SetInformationJobObject(job, CpuRateControl, ref cpu, Marshal.SizeOf(typeof(CpuRate)))) throw new Win32Exception();

            var startup = new StartupInfo();
            startup.cb = Marshal.SizeOf(typeof(StartupInfo));
            ProcessInformation info;
            if (!CreateProcess(exe, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, false, Suspended, IntPtr.Zero, directory, ref startup, out info))
                throw new Win32Exception();
            try
            {
                if (!AssignProcessToJobObject(job, info.Process))
                {
                    var error = new Win32Exception();
                    TerminateProcess(info.Process, 1);
                    throw error;
                }

                ResumeThread(info.Thread);
                WaitForSingleObject(info.Process, 0xFFFFFFFF);
                uint code;
                GetExitCodeProcess(info.Process, out code);
                var used = new Extended();
                if (QueryInformationJobObject(job, ExtendedLimits, ref used, Marshal.SizeOf(typeof(Extended)), IntPtr.Zero))
                    PeakBytes = (long)used.PeakJobMemoryUsed.ToUInt64();
                return (int)code;
            }
            finally
            {
                CloseHandle(info.Thread);
                CloseHandle(info.Process);
            }
        }
        finally
        {
            CloseHandle(job);
        }
    }
}
'@

# The cores: one logical processor per physical core where each core runs two threads.
$logical = [Environment]::ProcessorCount
$physical = (Get-CimInstance Win32_Processor | Measure-Object -Property NumberOfCores -Sum).Sum
$stride = if ($physical -gt 0 -and $logical -ge 2 * $physical) { 2 } else { 1 }
if ($Cores -lt 1 -or $Cores * $stride -gt [Math]::Min($logical, 64)) { throw "-Cores 1 ile $([Math]::Floor([Math]::Min($logical, 64) / $stride)) arasında olmalı." }
[uint64]$mask = 0
for ($i = 0; $i -lt $Cores; $i++) { $mask = $mask -bor ([uint64]1 -shl ($i * $stride)) }
# The job's share of the whole computer's CPU time, in hundredths of a percent.
$rate = [int][Math]::Max(1, [Math]::Min(10000, [Math]::Round($Speed * $Cores / $logical * 10000)))
$memory = [long]($MemoryGB * 1GB)

# The runs' own profile: the user's settings, library and projects stay untouched.
$env:APPDATA = Join-Path $OutDir "appdata\Roaming"
$env:LOCALAPPDATA = Join-Path $OutDir "appdata\Local"
New-Item -ItemType Directory -Force -Path $env:APPDATA, $env:LOCALAPPDATA | Out-Null

function Invoke-PerfCheck([string]$Name, [bool]$Limited) {
    $report = Join-Path $OutDir "$Name.txt"
    $json = Join-Path $OutDir "$Name.json"
    $baseline = Join-Path $OutDir "$Name-baseline.json"
    Remove-Item -Force -ErrorAction SilentlyContinue $report, $json, $baseline
    $arguments = @("--perf-check", "`"$report`"", "--perf-baseline", "`"$baseline`"", "--perf-json", "`"$json`"",
        "--perf-seconds", $Seconds.ToString([Globalization.CultureInfo]::InvariantCulture))
    if ($Filter) { $arguments += @("--perf-filter", $Filter) }
    $started = Get-Date
    if ($Limited) {
        $code = [WeakJob]::Run($Exe, "`"$Exe`" " + ($arguments -join " "), $RepoRoot.Path, $mask, $rate, $memory)
        $peak = [WeakJob]::PeakBytes
    }
    else {
        $code = (Start-Process -FilePath $Exe -ArgumentList $arguments -WorkingDirectory $RepoRoot.Path -Wait -PassThru -NoNewWindow).ExitCode
        $peak = 0
    }
    $minutes = ((Get-Date) - $started).TotalMinutes
    if (-not (Test-Path $json)) { throw "$Name koşusu sonuç yazmadı (çıkış kodu $code); rapor: $report" }
    $result = @{}
    foreach ($p in (Get-Content -Raw -Encoding UTF8 $json | ConvertFrom-Json).templates.PSObject.Properties) {
        $result[$p.Name] = [double]$p.Value.ms_per_s
    }
    Write-Host ("{0}: {1} şablon, {2:0.0} dk{3}" -f $Name, $result.Count, $minutes, $(if ($peak) { ", en çok {0:0.00} GB bellek" -f ($peak / 1GB) } else { "" }))
    return @{ Times = $result; Peak = $peak }
}

$inv = [Globalization.CultureInfo]::InvariantCulture
$limits = "{0} çekirdek × %{1:0}, {2:0.#} GB" -f $Cores, ($Speed * 100), $MemoryGB
Write-Host "Zayıf makine: $limits (iş nesnesi: çekirdek maskesi 0x$($mask.ToString('X')), işlemci oranı %$(($rate / 100).ToString('0.##', $inv)))"
$reference = if ($NoReference) { $null } else { Invoke-PerfCheck "reference" $false }
$weak = Invoke-PerfCheck "weak" $true

function Ratio([double]$ms) { if ($ms -gt 0) { (1000 / $ms).ToString("0.0", $inv) } else { "—" } }

$lines = New-Object System.Collections.Generic.List[string]
$cpuName = (Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name).Trim()
$lines.Add("Gerçek zaman oranı (benzetim saniyesi / duvar saati saniyesi; 1: gerçek zamanla aynı hızda). $(Get-Date -Format 'yyyy-MM-dd'), $cpuName, $Seconds s/şablon.")
$lines.Add("")
if ($reference) {
    $lines.Add("| Şablon | Bu bilgisayar ($physical çekirdek) | Zayıf makine ($limits) |")
    $lines.Add("|---|---:|---:|")
}
else {
    $lines.Add("| Şablon | Zayıf makine ($limits) |")
    $lines.Add("|---|---:|")
}
$slowest = $null
foreach ($id in ($weak.Times.Keys | Sort-Object)) {
    $ms = $weak.Times[$id]
    if ($ms -gt 0 -and ($null -eq $slowest -or $ms -gt $weak.Times[$slowest])) { $slowest = $id }
    if ($reference) { $lines.Add("| $id | $(Ratio $reference.Times[$id]) | $(Ratio $ms) |") }
    else { $lines.Add("| $id | $(Ratio $ms) |") }
}
$lines.Add("")
if ($slowest) { $lines.Add("En yavaş şablon zayıf makinede: $slowest, $(Ratio $weak.Times[$slowest])×. En çok bellek: $(($weak.Peak / 1GB).ToString('0.00', $inv)) GB.") }
$table = Join-Path $OutDir "weak-machine.md"
[System.IO.File]::WriteAllLines($table, $lines, (New-Object System.Text.UTF8Encoding($false)))
$lines | ForEach-Object { Write-Host $_ }
Write-Host "Tablo: $table"
