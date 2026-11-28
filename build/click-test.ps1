# dark-mode click-through test: start app, click empty area, switch theme via >theme cmd, repeat
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public class Ct {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
}
'@
[void][Ct]::SetProcessDpiAwarenessContext([IntPtr](-4))

function Find-MainWindow {
    $script:found = [IntPtr]::Zero
    $cb = [Ct+EnumProc]{ param($hh, $l)
        $sb = New-Object System.Text.StringBuilder 256
        [Ct]::GetClassName($hh, $sb, 256) | Out-Null
        if (-not $sb.ToString().StartsWith('HwndWrapper[QuickPalette.App')) { return $true }
        $tt = New-Object System.Text.StringBuilder 256
        [Ct]::GetWindowText($hh, $tt, 256) | Out-Null
        if ($tt.ToString() -eq '轻启') { $script:found = $hh }
        return $true
    }
    [Ct]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
    return $script:found
}

function Show-MainWindow {
    Start-Process -FilePath 'D:\Desktop\轻启\src\QuickPalette.App\bin\Debug\net9.0-windows10.0.22621.0\QuickPalette.App.exe'
    Start-Sleep -Milliseconds 1500
    $h = Find-MainWindow
    if ($h -eq [IntPtr]::Zero) { [System.Windows.Forms.SendKeys]::SendWait('%s'); Start-Sleep -Milliseconds 1500; $h = Find-MainWindow }
    return $h
}

function Click-Empty([IntPtr]$h, [double]$fx, [double]$fy, [string]$tag) {
    [void][Ct]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 300
    $r = New-Object Ct+RECT
    [Ct]::GetWindowRect($h, [ref]$r) | Out-Null
    $x = [int]($r.Left + ($r.Right - $r.Left) * $fx)
    $y = [int]($r.Top + ($r.Bottom - $r.Top) * $fy)
    [Ct]::SetCursorPos($x, $y)
    Start-Sleep -Milliseconds 200
    $wp = [Ct]::WindowFromPoint((New-Object Ct+POINT -Property @{X=$x; Y=$y}))
    $csb = New-Object Text.StringBuilder 256
    [Ct]::GetClassName($wp, $csb, 256) | Out-Null
    $tsb = New-Object Text.StringBuilder 256
    [Ct]::GetWindowText($wp, $tsb, 256) | Out-Null
    "  hit at ($x,$y): 0x$($wp.ToInt64().ToString('X')) [$csb] [$tsb] main=0x$($h.ToInt64().ToString('X'))"
    [Ct]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [Ct]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 600
    $vis = [Ct]::IsWindowVisible($h)
    "click $tag at ($x,$y) => window visible afterwards: $vis"
}

function Set-Theme([string]$t) {
    [System.Windows.Forms.SendKeys]::SendWait(">$t")
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Start-Sleep -Milliseconds 1200
}

$h = Show-MainWindow
"main hwnd=0x{0:X}" -f $h.ToInt64()
Click-Empty $h 0.50 0.28 'A-start'
Click-Empty $h 0.62 0.62 'B-start'
Set-Theme 'theme light'
$h = Find-MainWindow
Click-Empty $h 0.50 0.28 'A-light'
Click-Empty $h 0.62 0.62 'B-light'
Set-Theme 'theme dark'
$h = Find-MainWindow
Click-Empty $h 0.50 0.28 'A-dark'
Click-Empty $h 0.62 0.62 'B-dark'
function Drag-Empty([IntPtr]$h, [string]$tag) {
    [void][Ct]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 300
    $r = New-Object Ct+RECT
    [Ct]::GetWindowRect($h, [ref]$r) | Out-Null
    $x0 = [int]($r.Left + ($r.Right - $r.Left) * 0.5)
    $y0 = [int]($r.Top + ($r.Bottom - $r.Top) * 0.28)
    [Ct]::SetCursorPos($x0, $y0)
    Start-Sleep -Milliseconds 200
    [Ct]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 150
    for ($i = 1; $i -le 10; $i++) { [Ct]::SetCursorPos($x0 + $i * 12, $y0 + $i * 8); Start-Sleep -Milliseconds 80 }
    Start-Sleep -Milliseconds 300
    [Ct]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 600
    $vis = [Ct]::IsWindowVisible($h)
    $r2 = New-Object Ct+RECT
    [Ct]::GetWindowRect($h, [ref]$r2) | Out-Null
    "drag $tag => visible=$vis moved=($($r2.Left - $r.Left),$($r2.Top - $r.Top))"
}

Drag-Empty $h 'dark-1'
Drag-Empty $h 'dark-2'
Set-Theme 'theme light'
$h = Find-MainWindow
Drag-Empty $h 'light-1'
Drag-Empty $h 'light-2'
Set-Theme 'theme dark'
$h = Find-MainWindow
Drag-Empty $h 'dark-again'
'done'
