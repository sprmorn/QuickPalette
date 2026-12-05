# -*- coding: utf-8 -*-
# 设置页第二批 XAML 批量手术：B1 ListBox/Slider 接线、B2 Radio 接线、B5 标题/间距/字号/按钮、
# B6 圆角/关闭钮、B7 缩放预备（内容 MaxWidth）。结构性改动（附件行/最大化钮）走手工编辑。
import re

p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read()
bom = raw.startswith(b'\xef\xbb\xbf')
txt = raw.decode('utf-8-sig')
log = []

# 1) 4 个 ListBox 接 ListBoxStyle + 删手写背景三件套
for name in ['WheelBlacklistList', 'KeywordsList', 'PathsList', 'WhitelistItems']:
    pat = r'<ListBox((?:(?!>).)*?x:Name="' + name + r'"(?:(?!>).)*?)>'
    def lb(m):
        a = m.group(1)
        a = re.sub(r'\s*(Background|Foreground|BorderBrush|BorderThickness)="[^"]*"', '', a)
        return '<ListBox Style="{StaticResource ListBoxStyle}"' + a + '>'
    txt, n = re.subn(pat, lb, txt, flags=re.S)
    log.append('ListBox %s x%d' % (name, n))

# 2) 3 个 Slider 接 SliderStyle
for name in ['MosaicSizeSlider', 'WheelSensitivitySlider', 'MaxResultsSlider']:
    pat = r'<Slider((?:(?!>).)*?x:Name="' + name + r'"(?:(?!>).)*?)>'
    txt, n = re.subn(pat, lambda m: '<Slider Style="{StaticResource SliderStyle}"' + m.group(1) + '>', txt, flags=re.S)
    log.append('Slider %s x%d' % (name, n))

# 3) RadioButton 全部接 RadioStyle（3 个主题单选）
def radio(m):
    a = m.group(1)
    if 'Style=' in a:
        return m.group(0)
    return '<RadioButton Style="{StaticResource RadioStyle}"' + a + '>'
txt, n = re.subn(r'<RadioButton((?:(?!>).)*?)>', radio, txt, flags=re.S)
log.append('Radio x%d' % n)

# 4) 页标题：就地覆盖全剥（字号/字重/外边距统一归 PageTitleStyle）
def strip_title(m):
    a = m.group(1)
    a = re.sub(r'\s*FontWeight="[^"]*"', '', a)
    a = re.sub(r'\s*Margin="[^"]*"', '', a)
    return '<TextBlock' + a + '>'
txt, n = re.subn(r'<TextBlock((?:(?!>).)*?PageTitleStyle(?:(?!>).)*?)>', strip_title, txt, flags=re.S)
log.append('PageTitle strip x%d' % n)

# 5) 应用管理页补页标题（此前唯一无标题页）
txt, n = re.subn(r'(<TabItem x:Name="TabAppsItem"[^>]*>\s*<ScrollViewer[^>]*>\s*<StackPanel Margin="20">)',
                 r'\1\n                        <TextBlock Text="应用管理" Style="{StaticResource PageTitleStyle}"/>',
                 txt, count=1, flags=re.S)
log.append('Apps title x%d' % n)

# 6) 间距栅格：4 的倍数（5→8, 6→8, 10→12, 15→16）
for a, b in [('Margin="0,0,0,5"', 'Margin="0,0,0,8"'), ('Margin="0,0,0,6"', 'Margin="0,0,0,8"'),
             ('Margin="0,0,0,10"', 'Margin="0,0,0,12"'), ('Margin="0,0,0,15"', 'Margin="0,0,0,16"')]:
    k = txt.count(a)
    txt = txt.replace(a, b)
    log.append('margin %s->%s x%d' % (a[12:-1], b[12:-1], k))

# 7) 按钮固定高度删除（26 与自然 30 高低差）
txt, n = re.subn(r'(<Button(?:(?!>).)*?)\s*Height="26"', r'\1', txt, flags=re.S)
log.append('button height26 removed x%d' % n)

# 8) 标题栏圆角 12→8（子大于父=露边）+ 关闭钮垂直居中
txt = txt.replace('CornerRadius="12,12,0,0"', 'CornerRadius="8,8,0,0"')
txt = txt.replace('x:Name="CloseButton"', 'x:Name="CloseButton"')
# 关闭钮 VerticalAlignment="Top" → Center（只在 CloseButton 标签内）
txt = re.sub(r'(<Button x:Name="CloseButton"(?:(?!>).)*?)VerticalAlignment="Top"', r'\1VerticalAlignment="Center"', txt, flags=re.S)

# 9) 内容页最大宽度（窗口可缩放后防行长失控）
txt, n = re.subn(r'(<StackPanel Margin="20">)', r'<StackPanel Margin="20" MaxWidth="900" HorizontalAlignment="Center">', txt)
log.append('page maxWidth x%d' % n)

# 10) 「立即备份」降级为 Secondary（同刻只留一个主按钮）
txt = re.sub(r'(<Button(?:(?!>).)*?x:Name="[^"]*Backup[^"]*"(?:(?!>).)*?)PrimaryButtonStyle', r'\1SecondaryButtonStyle', txt, flags=re.S)

# 11) 删死代码：TabItem 样式/隐式 CheckBox/Radio/Slider 样式块（Window.Resources 内）
txt, n1 = re.subn(r'\s*<!--\s*TabItem[^\n]*-->\s*<Style TargetType="TabItem">.*?</Style>', '', txt, flags=re.S)
txt, n2 = re.subn(r'\s*<Style TargetType="CheckBox">.*?</Style>', '', txt, flags=re.S)
txt, n3 = re.subn(r'\s*<Style TargetType="RadioButton">.*?</Style>', '', txt, flags=re.S)
txt, n4 = re.subn(r'\s*<!--\s*滑块样式[^>]*-->\s*<Style TargetType="Slider">.*?</Style>', '', txt, flags=re.S)
log.append('dead styles removed T%d C%d R%d S%d' % (n1, n2, n3, n4))

# 12) 未使用的 xmlns:acrylic 清理（Backdrop 已移除）
txt = txt.replace('\n        xmlns:acrylic="clr-namespace:QuickPalette.App.Services"', '')

open(p, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('\n'.join(log))
