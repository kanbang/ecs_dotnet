'''
Descripttion: 
version: 0.x
Author: zhai
Date: 2026-04-01 15:05:21
LastEditors: zhai
LastEditTime: 2026-04-01 15:54:24
'''
"""输出控件模块 - AO"""
from PyQt6.QtWidgets import QGroupBox, QVBoxLayout, QLabel, QSlider, QLCDNumber, QSizePolicy
from PyQt6.QtCore import Qt


class AnalogOutputWidget(QGroupBox):
    """模拟量输出控件 - 输出信号 (LCD显示，类似AI风格)"""

    def __init__(self, board_channel: int, channel: int, parent=None):
        super().__init__(f"AO {channel}", parent)
        self.board_channel = board_channel
        self.channel = channel
        self._setup_ui()

    def _setup_ui(self):
        layout = QVBoxLayout(self)
        layout.setSpacing(8)
        layout.setContentsMargins(10, 10, 10, 10)

        # 电压显示 (LCD - LED风格)
        self.lcd = QLCDNumber()
        self.lcd.setDigitCount(6)
        self.lcd.setSmallDecimalPoint(True)
        self.lcd.display("0.00")
        self.lcd.setMinimumHeight(60)
        self.lcd.setMinimumWidth(100)
        layout.addWidget(self.lcd)

        # 进度条显示 (只读)
        self.progress = QSlider(Qt.Orientation.Horizontal)
        self.progress.setRange(0, 1200)
        self.progress.setEnabled(False)  # 只读
        self.progress.setMinimumHeight(25)
        layout.addWidget(self.progress)

        # 说明文字
        self.lbl_note = QLabel("输出由上位机控制\n此处只读显示")
        self.lbl_note.setStyleSheet("font-size: 11px; color: #888888;")
        self.lbl_note.setAlignment(Qt.AlignmentFlag.AlignCenter)
        layout.addWidget(self.lbl_note)

        layout.addStretch()

    def set_output(self, voltage: float):
        """更新显示 (由协议层调用)"""
        self.lcd.display(f"{voltage:.2f}")
        self.progress.setValue(int(voltage * 100))
