param(
    [Parameter(Position = 0)]
    [string]$Action = '',

    [Parameter(Position = 1)]
    [string]$Arg1 = '',

    [Parameter(Position = 2)]
    [string]$Arg2 = '',

    [int]$ProcessId = 0,
    [string]$Repo = '',
    [ValidateSet('Light', 'Dark', 'System')]
    [string]$Theme = 'Light',
    [int]$Width = 1400,
    [int]$Height = 860,
    [string]$Title = '',
    [string]$RunDir = '',
    [switch]$Main
)
# Drives the built app without taking focus: posts mouse/key messages to its window and captures windows with PrintWindow.
# start runs a temporary portable copy in -RunDir <folder>, else $env:WOODPILE_UI_SHOT_DIR, else %TEMP%\woodpile-ui-shot (use your own folder per agent; start deletes it only when it is empty or holds an old ui-shot run); click, key, and shot target a running process by -ProcessId.
# By default they use the top-most window of the process. -Title <text> picks the first window whose title contains the text.
# -Main picks the main window (title ends with '- Woodpile', else the largest window), even if a tooltip or dialog is on top.
# hover X Y posts a mouse move (not the real mouse) so a tooltip opens; then run shot without -Main to capture it.
# resize W H sets the outer window size in screen pixels (DIP x scale, for example x1.5 at 150 %) with SetWindowPos and SWP_NOMOVE, SWP_NOZORDER, SWP_NOACTIVATE: no mouse, no focus change.
# Windows clamps the size to the minimum (WM_GETMINMAXINFO), so 'resize 1 1' gives the minimum size. list prints the window sizes.

$ErrorActionPreference = 'Stop'

function ConvertTo-Integer {
    param([string]$Text, [string]$Name)
    if ([string]::IsNullOrWhiteSpace($Text)) {
        throw "$Name is required."
    }

    if ($Text -match '^0[xX]([0-9a-fA-F]+)$') {
        return [Convert]::ToInt32($Matches[1], 16)
    }

    $value = 0
    if (-not [int]::TryParse($Text, [System.Globalization.NumberStyles]::Integer, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$value)) {
        throw "Invalid $Name '$Text'."
    }

    return $value
}

if ($Action -eq 'start') {
    if ([string]::IsNullOrWhiteSpace($Repo)) {
        throw 'Repo is required: pass -Repo <path> to the demo repository.'
    }

    $repoItem = Get-Item -LiteralPath $Repo -ErrorAction SilentlyContinue
    if ($null -eq $repoItem -or -not $repoItem.PSIsContainer) {
        throw "Repository folder not found: $Repo. Run tools/make-demo.sh first."
    }

    $repoRoot = Split-Path -Parent $PSScriptRoot
    $buildDir = [System.IO.Path]::Combine($repoRoot, 'src', 'Woodpile.App', 'bin', 'Debug', 'net10.0')
    if (-not (Test-Path -LiteralPath (Join-Path $buildDir 'Woodpile.exe') -PathType Leaf)) {
        throw "Build output not found: $buildDir. Run 'dotnet build Woodpile.sln' first."
    }

    $runDir = $RunDir
    if ([string]::IsNullOrWhiteSpace($runDir)) {
        $runDir = $env:WOODPILE_UI_SHOT_DIR
    }
    if ([string]::IsNullOrWhiteSpace($runDir)) {
        $runDir = Join-Path ([System.IO.Path]::GetTempPath()) 'woodpile-ui-shot'
    }
    $runDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($runDir)
    if (Test-Path -LiteralPath $runDir) {
        $isOldRun = (Test-Path -LiteralPath (Join-Path $runDir 'portable.flag')) -and (Test-Path -LiteralPath (Join-Path $runDir 'Woodpile.exe'))
        $isEmpty = -not (Get-ChildItem -LiteralPath $runDir -Force | Select-Object -First 1)
        if (-not ($isOldRun -or $isEmpty)) {
            throw "Run folder '$runDir' is not empty and is not an old ui-shot run. Give an empty or new folder."
        }
        try {
            Remove-Item -LiteralPath $runDir -Recurse -Force
        }
        catch {
            throw "Cannot clean '$runDir'. Stop the previous app instance first. $($_.Exception.Message)"
        }
    }

    New-Item -ItemType Directory -Path $runDir -Force | Out-Null
    Get-ChildItem -LiteralPath $buildDir | Copy-Item -Destination $runDir -Recurse -Force

    # Portable mode keeps settings, logs, and cache in the temporary copy; %APPDATA%\Woodpile is never used.
    New-Item -ItemType File -Path (Join-Path $runDir 'portable.flag') -Force | Out-Null
    $dataDir = Join-Path $runDir 'data'
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

    $normalizedTheme = switch ($Theme.ToLowerInvariant()) {
        'light' { 'Light' }
        'dark' { 'Dark' }
        default { 'System' }
    }
    $settings = [ordered]@{
        openRepositories = @($repoItem.FullName)
        activeRepository = $repoItem.FullName
        recentRepositories = @($repoItem.FullName)
        window = [ordered]@{
            width = $Width
            height = $Height
            maximized = $false
        }
        ui = [ordered]@{
            theme = $normalizedTheme
        }
    }
    $json = $settings | ConvertTo-Json -Depth 5
    $settingsPath = Join-Path $dataDir 'settings.json'
    [System.IO.File]::WriteAllText($settingsPath, $json, [System.Text.UTF8Encoding]::new($false))

    $process = Start-Process -FilePath (Join-Path $runDir 'Woodpile.exe') -WorkingDirectory $runDir -PassThru
    # stderr keeps the folder out of the captured output, so `$uiPid = ... start` gets only the process id.
    [Console]::Error.WriteLine("ui-shot folder: $runDir")
    Write-Output $process.Id
    return
}

if ($Action -eq 'stop') {
    if ($ProcessId -le 0) {
        throw 'ProcessId is required: pass -ProcessId <pid> printed by start.'
    }

    $process = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        throw "Process $ProcessId is not running."
    }

    Stop-Process -Id $ProcessId
    Wait-Process -Id $ProcessId -Timeout 5 -ErrorAction SilentlyContinue
    Write-Output "stopped $ProcessId"
    return
}

if ($Action -notin @('list', 'click', 'hover', 'key', 'shot', 'resize')) {
    throw "Unknown action '$Action'. Use start, stop, list, click X Y, hover X Y, key VK, shot Out, or resize W H."
}
if ($ProcessId -le 0) {
    throw 'ProcessId is required: pass -ProcessId <pid> printed by start.'
}
if ($null -eq (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) {
    throw "Process $ProcessId is not running."
}

Add-Type -AssemblyName System.Drawing
if (-not ('W2' -as [type])) {
    Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class W2 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  public static List<IntPtr> Windows(uint pid) {
    var list = new List<IntPtr>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
  public static string Title(IntPtr h) { var s = new StringBuilder(256); GetWindowText(h, s, 256); return s.ToString(); }
}
'@
}

[W2]::SetProcessDPIAware() | Out-Null
$wins = [W2]::Windows([uint32]$ProcessId)
if ($wins.Count -eq 0) {
    throw "No visible window found for process $ProcessId."
}

function Get-WindowRect([IntPtr]$Handle) {
    $r = New-Object W2+RECT
    if (-not [W2]::GetWindowRect($Handle, [ref]$r)) {
        throw "GetWindowRect failed for window $Handle."
    }

    return $r
}

# The first enumerated visible window is the top-most one (a dialog or tooltip, if open).
$h = $wins[0]
if (-not [string]::IsNullOrEmpty($Title)) {
    $h = [IntPtr]::Zero
    foreach ($w in $wins) {
        if ([W2]::Title($w).IndexOf($Title, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $h = $w
            break
        }
    }

    if ($h -eq [IntPtr]::Zero) {
        throw "No window of process $ProcessId has '$Title' in its title. Run list to see the windows."
    }
}
elseif ($Main) {
    $mainSuffix = [string][char]0x2014 + ' Woodpile'
    $best = [long]-1
    foreach ($w in $wins) {
        $r = Get-WindowRect $w
        $area = [long]($r.R - $r.L) * ($r.B - $r.T)
        if ([W2]::Title($w).EndsWith($mainSuffix, [System.StringComparison]::Ordinal)) {
            $area += [int]::MaxValue
        }

        if ($area -gt $best) {
            $best = $area
            $h = $w
        }
    }
}

switch ($Action) {
    'list' {
        foreach ($w in $wins) {
            $r = Get-WindowRect $w
            "$w '$([W2]::Title($w))' $($r.R - $r.L)x$($r.B - $r.T)"
        }
    }
    'resize' {
        $newWidth = ConvertTo-Integer -Text $Arg1 -Name 'Width'
        $newHeight = ConvertTo-Integer -Text $Arg2 -Name 'Height'
        if ($newWidth -le 0 -or $newHeight -le 0) {
            throw 'resize needs a positive width and height in pixels.'
        }

        # SWP_NOSIZE is not set. SWP_NOMOVE 0x2, SWP_NOZORDER 0x4, SWP_NOACTIVATE 0x10.
        if (-not [W2]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, $newWidth, $newHeight, 0x16)) {
            throw "SetWindowPos failed for window $h."
        }

        Start-Sleep -Milliseconds 200
        $r = Get-WindowRect $h
        "resized '$([W2]::Title($h))' to $($r.R - $r.L)x$($r.B - $r.T)"
    }
    'click' {
        $x = ConvertTo-Integer -Text $Arg1 -Name 'X'
        $y = ConvertTo-Integer -Text $Arg2 -Name 'Y'
        $r = Get-WindowRect $h
        $width = $r.R - $r.L
        $height = $r.B - $r.T
        # The target window can be a small tooltip, so never post a click outside it.
        if ($x -lt 0 -or $y -lt 0 -or $x -ge $width -or $y -ge $height) {
            throw "Click point ($x,$y) is outside the target window '$([W2]::Title($h))' ($($width)x$($height)). No click was sent."
        }

        # X,Y are window-relative pixels as seen in a capture of that window.
        $p = New-Object W2+POINT
        $p.X = $r.L + $x
        $p.Y = $r.T + $y
        [W2]::ScreenToClient($h, [ref]$p) | Out-Null
        $l = [IntPtr](($p.Y -shl 16) -bor ($p.X -band 0xFFFF))
        [W2]::PostMessage($h, 0x0200, [IntPtr]0, $l) | Out-Null
        Start-Sleep -Milliseconds 80
        [W2]::PostMessage($h, 0x0201, [IntPtr]1, $l) | Out-Null
        Start-Sleep -Milliseconds 60
        [W2]::PostMessage($h, 0x0202, [IntPtr]0, $l) | Out-Null
        "click $($p.X),$($p.Y) on '$([W2]::Title($h))'"
    }
    'hover' {
        $x = ConvertTo-Integer -Text $Arg1 -Name 'X'
        $y = ConvertTo-Integer -Text $Arg2 -Name 'Y'
        $r = Get-WindowRect $h
        $width = $r.R - $r.L
        $height = $r.B - $r.T
        if ($x -lt 0 -or $y -lt 0 -or $x -ge $width -or $y -ge $height) {
            throw "Hover point ($x,$y) is outside the target window '$([W2]::Title($h))' ($($width)x$($height)). No message was sent."
        }

        $p = New-Object W2+POINT
        $p.X = $r.L + $x
        $p.Y = $r.T + $y
        [W2]::ScreenToClient($h, [ref]$p) | Out-Null
        $l = [IntPtr](($p.Y -shl 16) -bor ($p.X -band 0xFFFF))
        # Two moves, then a wait: the tooltip opens after its show delay. Run shot without -Main to capture the tooltip.
        [W2]::PostMessage($h, 0x0200, [IntPtr]0, $l) | Out-Null
        Start-Sleep -Milliseconds 100
        [W2]::PostMessage($h, 0x0200, [IntPtr]0, $l) | Out-Null
        Start-Sleep -Milliseconds 1500
        "hover $($p.X),$($p.Y) on '$([W2]::Title($h))'"
    }
    'key' {
        $keyCode = ConvertTo-Integer -Text $Arg1 -Name 'Key'
        [W2]::PostMessage($h, 0x0100, [IntPtr]$keyCode, [IntPtr]1) | Out-Null
        Start-Sleep -Milliseconds 50
        [W2]::PostMessage($h, 0x0101, [IntPtr]$keyCode, [IntPtr]0xC0000001) | Out-Null
        "key $keyCode"
    }
    'shot' {
        $out = $Arg1
        if ([string]::IsNullOrWhiteSpace($out)) {
            throw 'shot requires an output path: pass shot <file.png>.'
        }

        $fullOut = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($out)
        $outDir = Split-Path -Parent $fullOut
        if ($outDir -and -not (Test-Path -LiteralPath $outDir)) {
            New-Item -ItemType Directory -Path $outDir -Force | Out-Null
        }

        $r = Get-WindowRect $h
        $width = $r.R - $r.L
        $height = $r.B - $r.T
        if ($width -le 0 -or $height -le 0) {
            throw "Window has an empty size ($($width)x$($height))."
        }

        $bmp = New-Object System.Drawing.Bitmap -ArgumentList $width, $height
        $graphics = [System.Drawing.Graphics]::FromImage($bmp)
        $dc = $graphics.GetHdc()
        try {
            $captured = [W2]::PrintWindow($h, $dc, 2)
        }
        finally {
            $graphics.ReleaseHdc($dc)
            $graphics.Dispose()
        }

        if (-not $captured) {
            $bmp.Dispose()
            throw 'PrintWindow failed.'
        }

        $bmp.Save($fullOut, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        "saved $fullOut '$([W2]::Title($h))' $($width)x$($height)"
    }
}
