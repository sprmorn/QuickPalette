param(
    [string]$OutFile = 'D:\Desktop\轻启\.session-logs-prev\glass-capture.png',
    [int]$WaitMs = 3500,
    [switch]$PatternHost
)
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class Dpi { [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v); }
'@
[void][Dpi]::SetProcessDpiAwarenessContext([IntPtr](-4))

if ($PatternHost) {
    # dedicated pattern host process: real message pump, paint stays alive
    [void][System.Windows.Forms.Application]::SetCompatibleTextRenderingDefault($false)
    $form = New-Object System.Windows.Forms.Form
    $form.FormBorderStyle = 'None'
    $form.StartPosition = 'Manual'
    $form.Bounds = New-Object System.Drawing.Rectangle 605, 229, 1350, 1020
    $form.ShowInTaskbar = $false
    $form.BackColor = [System.Drawing.Color]::Lime
    $bmp = New-Object System.Drawing.Bitmap 1350, 1020
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $cols = @([System.Drawing.Color]::FromArgb(220,30,30), [System.Drawing.Color]::FromArgb(30,180,70), [System.Drawing.Color]::FromArgb(30,90,220), [System.Drawing.Color]::FromArgb(240,200,20))
    for ($i = 0; $i -lt 4; $i++) { $g.FillRectangle((New-Object System.Drawing.SolidBrush $cols[$i]), ($i * 338), 0, 338, 340) }
    for ($y = 340; $y -lt 680; $y += 40) {
        for ($x = 0; $x -lt 1350; $x += 40) {
            $c = if ((($x / 40) + ($y / 40)) % 2 -eq 0) { [System.Drawing.Color]::White } else { [System.Drawing.Color]::Black }
            $g.FillRectangle((New-Object System.Drawing.SolidBrush $c), $x, $y, 40, 40)
        }
    }
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(200,90,60))), 0, 680, 1350, 340)
    $form.BackgroundImage = $bmp
    $form.BackgroundImageLayout = 'None'
    $form.Show()
    [System.Windows.Forms.Application]::Run($form)
    return
}

Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public class Cap {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
}
'@
[void][Cap]::SetProcessDpiAwarenessContext([IntPtr](-4))

# pattern host: separate process with a real message pump
$patternProc = Start-Process -FilePath 'powershell.exe' -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',$PSCommandPath,'-PatternHost' -PassThru
Start-Sleep -Seconds 3

$exe = 'D:\Desktop\轻启\src\QuickPalette.App\bin\Debug\net9.0-windows10.0.22621.0\QuickPalette.App.exe'
$proc = Get-Process -Name 'QuickPalette.App' -ErrorAction SilentlyContinue
if (-not $proc) {
    Start-Process -FilePath $exe
    Start-Sleep -Seconds 5
    $proc = Get-Process -Name 'QuickPalette.App' -ErrorAction SilentlyContinue
}

# show main window: 2nd instance (single-instance protocol forwards show)
Start-Process -FilePath $exe
Start-Sleep -Milliseconds $WaitMs

$script:found = [IntPtr]::Zero
$cb = [Cap+EnumProc]{ param($hh, $l)
    $sb = New-Object System.Text.StringBuilder 256
    [Cap]::GetClassName($hh, $sb, 256) | Out-Null
    if (-not $sb.ToString().StartsWith('HwndWrapper[QuickPalette.App')) { return $true }
    $tt = New-Object System.Text.StringBuilder 256
    [Cap]::GetWindowText($hh, $tt, 256) | Out-Null
    if ($tt.ToString() -eq '轻启') { $script:found = $hh }
    return $true
}
[Cap]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
$h = $script:found
if ($h -eq [IntPtr]::Zero) {
    [System.Windows.Forms.SendKeys]::SendWait('%s')
    Start-Sleep -Milliseconds 2000
    [Cap]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null
    $h = $script:found
}
if ($h -eq [IntPtr]::Zero) { Stop-Process -Id $patternProc.Id -Force; throw 'main window not found' }

# hide glass shadow windows (test pollution check)
$sb2 = { param($hh2, $l2)
    $t2 = New-Object System.Text.StringBuilder 256
    [Cap]::GetWindowText($hh2, $t2, 256) | Out-Null
    if ($t2.ToString() -eq '玻璃影子') { [void][Cap]::SetWindowPos($hh2, [IntPtr](1), 0, 0, 0, 0, 0x0080) }  # HWND_BOTTOM+HIDE
    return $true
}
[Cap]::EnumWindows([Cap+EnumProc]$sb2, [IntPtr]::Zero) | Out-Null

# keep main window above pattern
[void][Cap]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0001 -bor 0x0002 -bor 0x0040)
Start-Sleep -Milliseconds 800

$r = New-Object Cap+RECT
[Cap]::GetWindowRect($h, [ref]$r) | Out-Null
$w = $r.Right - $r.Left; $h2 = $r.Bottom - $r.Top
if ($w -le 0 -or $h2 -le 0) { Stop-Process -Id $patternProc.Id -Force; throw "bad window rect ($($r.Left),$($r.Top),$w,$h2)" }

$bmp2 = New-Object System.Drawing.Bitmap $w, $h2
$g2 = [System.Drawing.Graphics]::FromImage($bmp2)
$g2.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size $w, $h2))
$bmp2.Save($OutFile, [System.Drawing.Imaging.ImageFormat]::Png)
$g2.Dispose(); $bmp2.Dispose()
Stop-Process -Id $patternProc.Id -Force
"saved $OutFile ($w x $h2 @ $($r.Left),$($r.Top))"
