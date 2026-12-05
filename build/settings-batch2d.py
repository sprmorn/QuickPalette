# -*- coding: utf-8 -*-
# 第二批补漏 2：ComboBox 焦点、WindowChrome 真缩放、标题栏最大化钮
import re

# A) ComboBoxStyle 焦点触发器
p2 = r'D:\Desktop\轻启\src\QuickPalette.App\Styles\Controls.xaml'
raw = open(p2, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf'); txt = raw.decode('utf-8-sig')
anchor = '''                        <Trigger Property="IsEnabled" Value="False">
                            <Setter Property="Opacity" Value="0.4"/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ── 滚动条'''
rep = '''                        <Trigger Property="IsKeyboardFocused" Value="True">
                            <Setter TargetName="Bg" Property="BorderBrush" Value="{DynamicResource AccentBrush}"/>
                        </Trigger>
                        <Trigger Property="IsEnabled" Value="False">
                            <Setter Property="Opacity" Value="0.4"/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ── 滚动条'''
assert anchor in txt, 'combo anchor not found'
txt = txt.replace(anchor, rep, 1)
open(p2, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('combo focus ok')

# B) SettingsWindow：WindowChrome 真缩放 + 最大化钮
p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf'); txt = raw.decode('utf-8-sig')

m = re.search(r'ResizeBorderThickness="(\d+)"', txt)
print('ResizeBorderThickness:', m.group(1) if m else 'none')
txt = re.sub(r'ResizeBorderThickness="\d+"', 'ResizeBorderThickness="8"', txt)

# 标题栏关闭钮前插最大化/还原钮（WindowChrome 区已有 CaptionHeight=0；按钮驱动 WindowState）
close_tag = re.search(r'(\s*<Button x:Name="CloseButton".*?</Button>)', txt, flags=re.S)
assert close_tag, 'close button not found'
max_btn = '''
                            <Button x:Name="MaximizeButton"
                                    Style="{StaticResource SecondaryButtonStyle}"
                                    Width="28" Height="28"
                                    VerticalAlignment="Center"
                                    Background="Transparent"
                                    BorderThickness="0"
                                    Content="▢"
                                    FontSize="13"
                                    Foreground="{DynamicResource CloseButtonBrush}"
                                    Cursor="Hand"
                                    Click="MaximizeButton_Click"
                                    ToolTip="最大化/还原"/>'''
txt = txt.replace(close_tag.group(1), max_btn + close_tag.group(1), 1)

open(p, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('chrome resize + max button ok')
