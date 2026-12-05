# -*- coding: utf-8 -*-
# 修误插行定义（根 Grid）+ HomeSettings → _settings
p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf')
lines = raw.decode('utf-8-sig').split('\n')
# 根 Grid 的连续两个 Auto 行 = 我误插的 → 删第一个（行 192 = index 191）
if 'RowDefinition Height="Auto"' in lines[190] and 'RowDefinition Height="Auto"' in lines[191]:
    del lines[190]
    print('root grid row removed')
else:
    print('!! pattern mismatch at 191:', lines[190].strip()[:40], '/', lines[191].strip()[:40])
open(p, 'wb').write((('\ufeff' if bom else '') + '\n'.join(lines)).encode('utf-8'))

p2 = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml.cs'
raw = open(p2, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf'); txt = raw.decode('utf-8-sig')
txt = txt.replace('HomeSettings.HomeMappedFolder', '_settings.HomeMappedFolder')
open(p2, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('HomeSettings fixed')
