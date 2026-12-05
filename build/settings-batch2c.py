# -*- coding: utf-8 -*-
# 第二批 3.8 焦点可见：Nav（1px 常驻透明边+焦点描边）+ ComboBox（去系统虚线，焦点描边）
import re

# A) NavItemStyle：Border 加边 + 焦点触发器
p = r'D:\Desktop\轻启\src\QuickPalette.App\SettingsWindow.xaml'
raw = open(p, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf'); txt = raw.decode('utf-8-sig')
old = '''<Border x:Name="Bd"
                                Background="Transparent"
                                CornerRadius="6"
                                Padding="{TemplateBinding Padding}">'''
new = '''<Border x:Name="Bd"
                                Background="Transparent"
                                CornerRadius="6"
                                BorderThickness="1"
                                BorderBrush="Transparent"
                                Padding="{TemplateBinding Padding}">'''
assert old in txt, 'Nav border anchor not found'
txt = txt.replace(old, new, 1)
trig_old = '''                            <Trigger Property="IsSelected" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BgSelected}"/>
                                <Setter Property="Foreground" Value="{DynamicResource TextPrimary}"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>'''
trig_new = '''                            <Trigger Property="IsSelected" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BgSelected}"/>
                                <Setter Property="Foreground" Value="{DynamicResource TextPrimary}"/>
                            </Trigger>
                            <Trigger Property="IsKeyboardFocusWithin" Value="True">
                                <Setter TargetName="Bd" Property="BorderBrush" Value="{DynamicResource AccentTextBrush}"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>'''
assert trig_old in txt, 'Nav trigger anchor not found'
txt = txt.replace(trig_old, trig_new, 1)
open(p, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('Nav focus ok')

# B) ComboBoxStyle 焦点触发器
p2 = r'D:\Desktop\轻启\src\QuickPalette.App\Styles\Controls.xaml'
raw = open(p2, 'rb').read(); bom = raw.startswith(b'\xef\xbb\xbf'); txt = raw.decode('utf-8-sig')
old2 = '''                        <Trigger Property="IsEnabled" Value="False">
                            <Setter Property="Opacity" Value="0.4"/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ── 滚动条'''
new2 = '''                        <Trigger Property="IsKeyboardFocused" Value="True">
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
assert old2 in txt, 'ComboBox anchor not found'
txt = txt.replace(old2, new2, 1)
open(p2, 'wb').write((('\ufeff' if bom else '') + txt).encode('utf-8'))
print('Combo focus ok')
