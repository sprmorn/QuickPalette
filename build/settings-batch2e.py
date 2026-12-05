# -*- coding: utf-8 -*-
# 应用管理页行序修正：标题占 Row0，搜索/列表/底栏顺位 +1
import re
p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf')
lines = raw.decode('utf-8-sig').split('\n')

# 1) 行定义 3→4（顶部加一行 Auto）
for i, l in enumerate(lines):
    if '<Grid.RowDefinitions>' in l and i + 1 < len(lines) and 'Height="Auto"' in lines[i+1] and 'Height="*"' in lines[i+2]:
        lines.insert(i + 1, '                            <RowDefinition Height="Auto"/>')
        print('row added at line', i + 2)
        break

# 2) 三处行号顺移（按标记文本定位，插行后行号会漂）
def bump(marker, old, new):
    for i, l in enumerate(lines):
        if marker in l and ('Grid.Row="%s"' % old) in l:
            lines[i] = l.replace('Grid.Row="%s"' % old, 'Grid.Row="%s"' % new)
            print(marker[:20], '-> row', new)
            return
    print('!! marker not found:', marker[:30])

bump('<DockPanel Grid.Row="0" Margin="0,0,0,12">', '0', '1')
# DataGrid 与底栏：行文本含 Grid.Row="1"/"2" 且属于应用管理页（在标题行之后 60 行内）
for i, l in enumerate(lines):
    if 'Grid.Row="1">' in l and i > 340 and i < 390:
        lines[i] = l.replace('Grid.Row="1">', 'Grid.Row="2">')
        print('datagrid -> row 2')
        break
for i, l in enumerate(lines):
    if 'Grid.Row="2"' in l and i > 390 and i < 430:
        lines[i] = l.replace('Grid.Row="2"', 'Grid.Row="3"')
        print('footer -> row 3')
        break

open(p, 'wb').write((('\ufeff' if bom else '') + '\n'.join(lines)).encode('utf-8'))
print('done')
