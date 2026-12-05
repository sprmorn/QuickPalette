# -*- coding: utf-8 -*-
# 行组终修：根 Grid 删误插 Auto；应用管理页 3→4 行
p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf')
lines = raw.decode('utf-8-sig').split('\n')

# 1) 根 Grid：深缩进的误插行（28 空格）紧邻正常行（16 空格）→ 删深缩进那行
for i, l in enumerate(lines):
    if l.startswith('                            <RowDefinition Height="Auto"/>') and 'RowDefinition' in lines[i+1] and lines[i+1].startswith('                <RowDefinition'):
        del lines[i]
        print('root extra row removed at', i + 1)
        break

# 2) 应用管理页：3 行组（Auto/*/Auto，28 空格）→ 4 行（Auto/Auto/*/Auto）
for i, l in enumerate(lines):
    if l.startswith('                            <RowDefinition Height="Auto"/>') and 'Height="*"' in lines[i+1] and 'Height="Auto"' in lines[i+2]:
        lines.insert(i + 1, '                            <RowDefinition Height="Auto"/>')
        print('apps 4th row added at', i + 2)
        break

open(p, 'wb').write((('\ufeff' if bom else '') + '\n'.join(lines)).encode('utf-8'))
print('done')
