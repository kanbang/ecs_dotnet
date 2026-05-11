'''
Descripttion: 
version: 0.x
Author: zhai
Date: 2026-04-01 16:52:17
LastEditors: zhai
LastEditTime: 2026-04-01 17:13:21
'''
"""
FluentIcon 图标映射工具
将常用功能映射到 qfluentwidgets 的 FluentIcon
"""
from qfluentwidgets import FluentIcon as FIF


class Icons:
    """常用图标映射"""
    # 操作类
    READ = FIF.SEARCH           # 读取/书本 (替代 📖)
    REFRESH = FIF.SYNC           # 刷新 (替代 🔄)
    CONNECT = FIF.CONNECT        # 连接/插头 (替代 🔌)
    SETTING = FIF.SETTING        # 设置/扳手 (替代 🔧)
    ACCEPT = FIF.ACCEPT          # 确认/勾选 (替代 ✓)
    DELETE = FIF.DELETE          # 删除/清空 (替代 🗑️)
    BROOM = FIF.BROOM            # 清扫 (替代 🗑️)

    # 状态类
    TOGGLE_ON = FIF.CHECKBOX     # 开启 (替代 🔛)
    TOGGLE_OFF = FIF.CLOSE       # 关闭 (替代 ⭕)
    INFO = FIF.INFO              # 信息 (替代 ℹ️)
    RINGER = FIF.RINGER          # 警告/报警 (替代 ⚠️)

    # 功能类
    SPEED_HIGH = FIF.SPEED_HIGH  # 高速/批量 (替代 ⚡)
    FRIGID = FIF.FRIGID          # 温度/冰箱 (替代 🌡️)
    CHART = FIF.PIE_SINGLE       # 图表/数据 (替代 📊)
    CHECKBOX = FIF.CHECKBOX      # 数字输入 (替代 🔘)

    # 设备类
    IOT = FIF.IOT                # IO板/物联网 (替代 🔧)
    POWER = FIF.POWER_BUTTON     # 电源 (替代 🔌)

    # 其他
    GLOBE = FIF.GLOBE            # 网络/通信
    LIBRARY = FIF.LIBRARY        # 书库/文档
    HISTORY = FIF.HISTORY        # 历史记录
    SEND = FIF.SEND              # 发送
    SAVE = FIF.SAVE              # 保存
    PRINT = FIF.PRINT            # 打印
    SEARCH = FIF.SEARCH          # 搜索
