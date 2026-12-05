# -*- coding: utf-8 -*-
# V3 清理：TabItem Header 去 emoji（模板不渲染的死代码）+ 文案统一 U盘→U 盘
import re, glob

p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read()
bom = raw.startswith(b'\xef\xbb\xbf')
txt = raw.decode('utf-8-sig')

# 1) Header emoji 清除（📋⌨📷🧰⚙🔍💾🎀）
emojis = ['📋', '⌨', '📷', '🧰', '⚙', '🔍', '💾', '🎀']
n1 = 0
for e in emojis:
    txt, k = re.subn(r'Header="' + re.escape(e) + r'\s*', 'Header="', txt)
    n1 += k

# 2) 文案统一：U盘 → U 盘（除进程名/路径/键名）
txt, n2 = re.subn(r'U盘', 'U 盘', txt)

open(p, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('emoji 去除 x%d, U盘→U 盘 x%d (SettingsWindow.xaml)' % (n1, n2))

# 3) UiText 两文件同样统一 U盘（文案层）
for p2 in [r'D:\Desktop\轻启\src\QuickPalette.App\Services\UiText.cs',
           r'D:\Desktop\轻启\src\QuickPalette.App\Services\UiText.Main.cs']:
    raw = open(p2, 'rb').read()
    bom = raw.startswith(b'\xef\xbb\xbf')
    txt = raw.decode('utf-8-sig')
    txt, k = re.subn(r'U盘', 'U 盘', txt)
    open(p2, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
    print('%s: U盘→U 盘 x%d' % (p2.split("\\")[-1], k))
