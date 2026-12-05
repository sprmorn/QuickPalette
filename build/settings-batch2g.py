# -*- coding: utf-8 -*-
# 修焦点触发器错位：ChipStyle 里的 Bg 焦点触发器 → 挪到 ComboBoxStyle
import re
p = r'D:\Desktop\轻启\src\QuickPalette.App\Styles\Controls.xaml'
raw = open(p, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf'); txt = raw.decode('utf-8-sig')

# 1) 从 ChipStyle 删掉误插的 Bg 焦点触发器
bad = '''                        <Trigger Property="IsKeyboardFocused" Value="True">
                            <Setter TargetName="Bg" Property="BorderBrush" Value="{DynamicResource AccentBrush}"/>
                        </Trigger>
'''
assert bad in txt, 'bad trigger not found'
txt = txt.replace(bad, '', 1)

# 2) 插入 ComboBoxStyle 的触发器（以 x:Key="ComboBoxStyle" 定位其触发块）
m = re.search(r'(<Style x:Key="ComboBoxStyle".*?<ControlTemplate\.Triggers>\s*)(<Trigger Property="IsMouseOver")', txt, flags=re.S)
assert m, 'ComboBoxStyle triggers not found'
good = '''<Trigger Property="IsKeyboardFocused" Value="True">
                            <Setter TargetName="Bg" Property="BorderBrush" Value="{DynamicResource AccentBrush}"/>
                        </Trigger>
                        '''
txt = txt[:m.start(2)] + good + txt[m.start(2):]

open(p, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('focus trigger moved ok')

# 3) 根 Grid 误插行定义删除（以'纯色'注释锚定根 Grid，避免误伤应用管理页同构行组）
lines = txt.split('\n')
anchor = None
for i, l in enumerate(lines):
    if '2.7.0 收尾：设置窗改' in l:
        anchor = i
        break
if anchor is not None:
    for i in range(anchor, min(anchor + 12, len(lines) - 2)):
        if '<Grid.RowDefinitions>' in lines[i] and 'Height="Auto"' in lines[i+1] and 'Height="Auto"' in lines[i+2]:
            del lines[i + 1]
            print('root grid extra row removed at', i + 2)
            break
else:
    print('!! root grid anchor not found')
open(p, 'wb').write((('\ufeff' if bom else '') + '\n'.join(lines)).encode('utf-8'))
print('done')
