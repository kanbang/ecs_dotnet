"""板卡Tab页模块"""
from PyQt6.QtWidgets import QWidget, QVBoxLayout, QHBoxLayout, QGroupBox
from PyQt6.QtCore import pyqtSignal, Qt
from typing import List

from .input_widgets import DigitalInputWidget, AnalogInputWidget, NTCWidget
from .output_widgets import AnalogOutputWidget


class IOBoardWidget(QWidget):
    """综合IO板控件 - 包含DI、AI、AO、NTC"""

    # 信号转发
    digital_changed = pyqtSignal(int, int, int)  # board_ch, channel, state
    analog_in_changed = pyqtSignal(int, int, int)  # board_ch, channel, value
    ntc_changed = pyqtSignal(int, int, int)  # board_ch, channel, value
    pulse_clear = pyqtSignal(int, int)  # board_ch, channel
    # 注: AO输出是只读的，不发送信号

    def __init__(self, board, parent=None):
        super().__init__(parent)
        self.board = board
        self.di_widgets: List[DigitalInputWidget] = []
        self.ai_widgets: List[AnalogInputWidget] = []
        self.ao_widgets: List[AnalogOutputWidget] = []
        self.ntc_widgets: List[NTCWidget] = []
        self._setup_ui()

    def _setup_ui(self):
        layout = QVBoxLayout(self)
        layout.setSpacing(5)
        layout.setContentsMargins(5, 5, 5, 5)

        # 第一行：DI + AO + AI (紧凑排列)
        top_row = QHBoxLayout()
        top_row.setSpacing(8)

        # DI Group (2路输入)
        di_group = QGroupBox("DI (2路)")
        di_group.setMinimumHeight(140)
        di_layout = QHBoxLayout(di_group)
        di_layout.setSpacing(8)
        di_layout.setContentsMargins(5, 5, 5, 5)
        for i in range(2):
            widget = DigitalInputWidget(self.board.config.channel, i)
            widget.state_changed.connect(self.digital_changed)
            widget.pulse_clear.connect(self.pulse_clear)
            di_layout.addWidget(widget, stretch=1)
            self.di_widgets.append(widget)
        top_row.addWidget(di_group)

        # AO Group (2路输出)
        ao_group = QGroupBox("AO (2路)")
        ao_group.setMinimumHeight(140)
        ao_layout = QHBoxLayout(ao_group)
        ao_layout.setSpacing(8)
        ao_layout.setContentsMargins(5, 5, 5, 5)
        ao_layout.setAlignment(Qt.AlignmentFlag.AlignTop)
        for i in range(2):
            widget = AnalogOutputWidget(self.board.config.channel, i)
            ao_layout.addWidget(widget, stretch=1)
            self.ao_widgets.append(widget)
        top_row.addWidget(ao_group, stretch=2)

        # AI Group (3路)
        ai_group = QGroupBox("AI (3路)")
        ai_group.setMinimumHeight(140)
        ai_layout = QHBoxLayout(ai_group)
        ai_layout.setSpacing(8)
        ai_layout.setContentsMargins(5, 5, 5, 5)
        for i in range(3):
            widget = AnalogInputWidget(self.board.config.channel, i)
            widget.value_changed.connect(self.analog_in_changed)
            ai_layout.addWidget(widget, stretch=1)
            self.ai_widgets.append(widget)
        top_row.addWidget(ai_group, stretch=3)

        layout.addLayout(top_row)

        # 第二行：NTC (8路) - 一行显示
        ntc_group = QGroupBox("NTC温度 (8路)")
        ntc_group.setMinimumHeight(140)
        ntc_layout = QHBoxLayout(ntc_group)
        ntc_layout.setSpacing(6)
        ntc_layout.setContentsMargins(5, 5, 5, 5)

        for i in range(8):
            widget = NTCWidget(self.board.config.channel, i)
            widget.value_changed.connect(self.ntc_changed)
            ntc_layout.addWidget(widget, stretch=1)
            self.ntc_widgets.append(widget)

        layout.addWidget(ntc_group)

        layout.addStretch()

    def update_display(self):
        """更新显示"""
        # 更新DI
        for i, widget in enumerate(self.di_widgets):
            state = self.board.digital_inputs[i]
            pulse = self.board.pulse_counters[i]
            widget.update_state(state, pulse)

        # 更新AO (显示当前输出值)
        for i, widget in enumerate(self.ao_widgets):
            voltage = self.board.analog_outputs[i] / 100.0  # 10mV -> V
            widget.set_output(voltage)
