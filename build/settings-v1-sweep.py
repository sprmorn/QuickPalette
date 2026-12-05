# -*- coding: utf-8 -*-
# 设置页 V1 样式批量手术（2.7.0）：字号归档/页标题统一/提示降级/裸控件补样式/间距统一
import re

p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read()
bom = raw.startswith(b'\xef\xbb\xbf')
txt = raw.decode('utf-8-sig')
orig = txt

# 1) 字号归档 12→13（正文档）
txt = txt.replace('FontSize="12"', 'FontSize="13"')

# 2) 页标题统一 PageTitleStyle（16/18/22 共 8 处）
txt = re.sub(r'FontSize="(?:16|18|22)"', 'Style="{StaticResource PageTitleStyle}"', txt)

# 3) 提示蓝字降级为说明色
txt = txt.replace('Foreground="{DynamicResource AccentTextBrush}"', 'Foreground="{DynamicResource TextDim2}"')

# 4) 裸按钮补 SecondaryButtonStyle
def add_style(m):
    attrs = m.group(1)
    if 'Style=' in attrs:
        return m.group(0)
    return '<Button Style="{StaticResource SecondaryButtonStyle}" ' + attrs + '>'
txt = re.sub(r'<Button\s+((?:(?!>).)*?)>', add_style, txt, flags=re.S)

# 5) ComboBox 补 ComboBoxStyle
def add_combo(m):
    attrs = m.group(1)
    if 'Style=' in attrs:
        return m.group(0)
    return '<ComboBox Style="{StaticResource ComboBoxStyle}" ' + attrs + '>'
txt = re.sub(r'<ComboBox\s+((?:(?!>).)*?)>', add_combo, txt, flags=re.S)

# 6) 4 个裸 TextBox 补 InputStyle
for name in ['WheelSlotABox', 'WheelSlotBBox', 'WheelBlacklistInput', 'MappedFolderBox']:
    pat = r'<TextBox((?:(?!>).)*?x:Name="' + name + r'"(?:(?!>).)*?)>'
    txt = re.sub(pat, lambda m: '<TextBox Style="{StaticResource InputStyle}"' + m.group(1) + '>', txt, flags=re.S)

# 7) 卡片间距 12→15、应用页页边距 15→20
txt = txt.replace('Margin="0,0,0,12"', 'Margin="0,0,0,15"')
txt = txt.replace('Margin="15"', 'Margin="20"')

open(p, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))

import difflib
added = sum(1 for l in difflib.unified_diff(orig.splitlines(), txt.splitlines()) if l.startswith('+') and not l.startswith('+++'))
print('done. FontSize12->13 x%d, Accent降级 x%d, diff新增行 %d' % (
    orig.count('FontSize="12"'), orig.count('Foreground="{DynamicResource AccentTextBrush}"'), added))
