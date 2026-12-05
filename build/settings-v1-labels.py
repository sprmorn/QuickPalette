# -*- coding: utf-8 -*-
# 标签列归一：左标签 TextBlock 宽 56/92/110 → 110（表单栅格感）
import re
p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read()
bom = raw.startswith(b'\xef\xbb\xbf')
txt = raw.decode('utf-8-sig')
n = 0
for w in ['56']:
    pat = r'(<TextBlock(?:(?!>).)*?)Width="' + w + r'"((?:(?!>).)*?>)'
    txt, k = re.subn(pat, r'\g<1>Width="110"\g<2>', txt, flags=re.S)
    n += k
open(p, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('标签列归一 x%d' % n)
