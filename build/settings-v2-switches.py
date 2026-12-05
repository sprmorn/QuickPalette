# -*- coding: utf-8 -*-
# V2 开关/Chip 化批量替换（2.7.0）：19 总开关 → local:Switch；22 多选组 → ToggleButton ChipStyle
import re

p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read()
bom = raw.startswith(b'\xef\xbb\xbf')
txt = raw.decode('utf-8-sig')

SWITCH = ['ScreenshotSmartCheckBox', 'RecordMicCheckBox', 'RecordSystemAudioCheckBox',
          'TopmostToolCheckBox', 'UsbAssistantCheckBox', 'LinkAssistantCheckBox',
          'LinkSmartJumpCheckBox', 'DeepSeekCheckBox', 'AttachmentCheckBox',
          'QueryActionsCheckBox', 'HomeMappedFolderCheckBox', 'ClipboardHistoryCheckBox',
          'DragDockCheckBox', 'AutoStartCheckBox', 'ShowDemoOnStartupCheckBox',
          'WheelEnabledCheckBox', 'PreviewCheckBox', 'FileSearchCheckBox',
          'FilterSystemComponentsCheckBox']

CHIP = ['LinkCatMeetingCheckBox', 'LinkCatRemoteCheckBox', 'LinkCatCloudCheckBox',
        'LinkCatDownloadCheckBox', 'LinkCatMediaCheckBox', 'LinkCatWebCheckBox',
        'LinkCatOtherCheckBox', 'HomePinnedCheckBox', 'HomeRecentFilesCheckBox',
        'HomeQuickActionsCheckBox', 'HomeFolderJumpCheckBox', 'HomeTodoCheckBox',
        'HomeCountdownCheckBox', 'HomeClipboardCheckBox', 'HomeRecentShotsCheckBox',
        'HomeFoldersCheckBox', 'WheelItemSearch', 'WheelItemShelf', 'WheelItemShot',
        'WheelItemRecord', 'WheelItemSettings', 'WheelItemHome']

def swap(name, newtag, extra):
    global txt
    pat = r'<CheckBox((?:(?!>).)*?x:Name="' + name + r'"(?:(?!>).)*?)>'
    def rep(m):
        attrs = m.group(1)
        return '<' + newtag + ' ' + extra + attrs + '>'
    txt, n = re.subn(pat, rep, txt, flags=re.S)
    if n == 0:
        print('  !! 未找到: ' + name)
    return n

total_s = 0
for name in SWITCH:
    total_s += swap(name, 'local:Switch',
                    'Style="{StaticResource SwitchStyle}" Checked="SwitchToggled" Unchecked="SwitchToggled" ')
total_c = 0
for name in CHIP:
    total_c += swap(name, 'ToggleButton', 'Style="{StaticResource ChipStyle}" ')

# 根元素补 xmlns:local
txt = txt.replace('xmlns:acrylic="clr-namespace:QuickPalette.App.Services"',
                  'xmlns:local="clr-namespace:QuickPalette.App"\n        xmlns:acrylic="clr-namespace:QuickPalette.App.Services"', 1)

open(p, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('Switch x%d, Chip x%d' % (total_s, total_c))
