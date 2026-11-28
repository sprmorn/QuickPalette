# drag grid test: 12 points x 2 themes, record drag result per point
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public class G {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
}
'@
[void][G]::SetProcessDpiAwarenessContext([IntPtr](-4))

function Find-MainWindow {
    $script:found = [IntPtr]::Zero
    $cb = [G+EnumProc]{ param($hh, $l)
        $sb = New-Object System.Text.StringBuilder 256
        [G]::GetClassName($hh, $sb, 256) | Out-Null
        if (-not $sb.ToString().StartsWith('HwndWrapper[QuickPalette.App')) { return $true }
        $tt = New-Object System.Text.StringBuilder 256
        [G]::GetWindowText($hh, $tt, 256) | Out-Null
        if ($tt.ToString() -eq '轻启') { $script:found = $hh }
        return $true
    }
    [G]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
    return $script:found
}

function Grid-Test([string]$tag) {
    $h = Find-MainWindow
    if ($h -eq [IntPtr]::Zero) { Start-Process -FilePath 'D:\Desktop\轻启\src\QuickPalette.App\bin\Debug\net9.0-windows10.0.22621.0\QuickPalette.App.exe'; Start-Sleep -Milliseconds 1800; [System.Windows.Forms.SendKeys]::SendWait('%s'); Start-Sleep -Milliseconds 1500; $h = Find-MainWindow }
    [void][G]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 300
    $pts = @( @(0.15,0.10), @(0.50,0.10), @(0.85,0.10), @(0.15,0.30), @(0.50,0.30), @(0.85,0.30), @(0.15,0.55), @(0.50,0.55), @(0.85,0.55), @(0.15,0.85), @(0.50,0.85), @(0.85,0.85) )
    foreach ($p in $pts) {
        $h = Find-MainWindow
        if ($h -eq [IntPtr]::Zero) { Start-Process -FilePath 'D:\Desktop\轻启\src\QuickPalette.App\bin\Debug\net9.0-windows10.0.22621.0\QuickPalette.App.exe'; Start-Sleep -Milliseconds 1800; [System.Windows.Forms.SendKeys]::SendWait('%s'); Start-Sleep -Milliseconds 1500; $h = Find-MainWindow; [void][G]::SetForegroundWindow($h); Start-Sleep -Milliseconds 300 }
        $r = New-Object G+RECT
        [G]::GetWindowRect($h, [ref]$r) | Out-Null
        $x = [int]($r.Left + ($r.Right - $r.Left) * $p[0])
        $y = [int]($r.Top + ($r.Bottom - $r.Top) * $p[1])
        [G]::SetCursorPos($x, $y)
        Start-Sleep -Milliseconds 150
        [G]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 120
        for ($i = 1; $i -le 6; $i++) { [G]::SetCursorPos($x + $i * 8, $y + $i * 5); Start-Sleep -Milliseconds 70 }
        [G]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 500
        $r2 = New-Object G+RECT
        $h2 = Find-MainWindow
        if ($h2 -eq [IntPtr]::Zero) {
            "  $tag ($($p[0]),$($p[1])) => HID"
        } else {
            [G]::GetWindowRect($h2, [ref]$r2) | Out-Null
            $dx = $r2.Left - $r.Left; $dy = $r2.Top - $r.Top
            $ok = if (($dx -ne 0) -or ($dy -ne 0)) { 'DRAG-OK' } else { 'NO-DRAG' }
            "  $tag ($($p[0]),$($p[1])) => $ok moved=($dx,$dy)"
        }
    }
}

Grid-Test 'dark'
[System.Windows.Forms.SendKeys]::SendWait('>theme light')
Start-Sleep -Milliseconds 400
[System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
Start-Sleep -Milliseconds 1500
Grid-Test 'light'
'done'
