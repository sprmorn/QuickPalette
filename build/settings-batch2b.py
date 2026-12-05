# -*- coding: utf-8 -*-
# 第二批 XAML 补漏
import re
p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read()
bom = raw.startswith(b'\xef\xbb\xbf')
txt = raw.decode('utf-8-sig')
log = []

# 1) 马赛克滑杆接样式（真名 ScreenshotMosaicSlider）
txt, n = re.subn(r'<Slider((?:(?!>).)*?x:Name="ScreenshotMosaicSlider"(?:(?!>).)*?)>',
                 lambda m: '<Slider Style="{StaticResource SliderStyle}"' + m.group(1) + '>', txt, flags=re.S)
log.append('mosaic slider x%d' % n)

# 2) 应用管理页补页标题（TabAppsItem 内第一个子元素之后）
txt, n = re.subn(r'(<TabItem x:Name="TabAppsItem"[^>]*>\s*<[^!][^>]*>\s*)',
                 r'\1<TextBlock Text="应用管理" Style="{StaticResource PageTitleStyle}"/>', txt, count=1, flags=re.S)
log.append('apps title x%d' % n)

# 3) TabItem 样式死代码整段删除
txt, n = re.subn(r'\s*<Style TargetType="TabItem">.*?</Style>', '', txt, count=1, flags=re.S)
log.append('TabItem style removed x%d' % n)

# 4) 「立即备份」降级 Secondary
txt, n = re.subn(r'(<Button(?:(?!>).)*?)PrimaryButtonStyle((?:(?!>).)*?Content="立即备份")',
                 r'\1SecondaryButtonStyle\2', txt, flags=re.S)
log.append('backup button x%d' % n)

open(p, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('\n'.join(log))
