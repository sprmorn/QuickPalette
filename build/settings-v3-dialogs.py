# -*- coding: utf-8 -*-
# V3 批次5：对话框开关化（总开关语义项 → local:Switch，不挂即时事件——对话框走确定按钮）
# FirstRun 全选/列表多选保留复选框（集合挑选语义）；DemoWindow 不动（本次裁决）。
import re

def swap(path, names):
    raw = open(path, 'rb').read()
    bom = raw.startswith(b'\xef\xbb\xbf')
    txt = raw.decode('utf-8-sig')
    n_total = 0
    for name in names:
        pat = r'<CheckBox((?:(?!>).)*?x:Name="' + name + r'"(?:(?!>).)*?)>'
        txt, n = re.subn(pat, lambda m: '<local:Switch Style="{StaticResource SwitchStyle}"' + m.group(1) + '>', txt, flags=re.S)
        n_total += n
        if n == 0:
            print('  !! 未找到 %s in %s' % (name, path.split("\\")[-1]))
    if 'xmlns:local=' not in txt:
        txt = re.sub(r'(<Window\b[^>]*?)>', r'\1\n        xmlns:local="clr-namespace:QuickPalette.App">', txt, count=1, flags=re.S)
    open(path, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
    print('%s: x%d' % (path.split("\\")[-1], n_total))

base = r'D:\Desktop\轻启\src\QuickPalette.App'
swap(base + r'\AddAppWindow.xaml', ['AdminCheckBox'])
swap(base + r'\EditAppWindow.xaml', ['AdminCheckBox', 'EnabledCheckBox'])
swap(base + r'\CountdownAddWindow.xaml', ['YearlyBox'])
