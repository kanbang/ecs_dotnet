"""输入控件模块 - DI, AI, NTC"""
from PyQt6.QtWidgets import (
    QGroupBox, QVBoxLayout, QHBoxLayout, QLabel, QLCDNumber,
    QSlider, QSizePolicy
)
from PyQt6.QtCore import Qt, pyqtSignal
from qfluentwidgets import PushButton, SpinBox, DoubleSpinBox


class DigitalInputWidget(QGroupBox):
    """数字量输入控件 - 工业风格大按钮设计"""

    state_changed = pyqtSignal(int, int, int)  # board_channel, channel, state
    pulse_clear = pyqtSignal(int, int)  # board_channel, channel

    def __init__(self, board_channel: int, channel: int, parent=None):
        super().__init__(f"DI {channel}", parent)
        self.board_channel = board_channel
        self.channel = channel
        self._is_closed = False
        self._setup_ui()

    def _setup_ui(self):
        layout = QVBoxLayout(self)
        layout.setSpacing(6)
        layout.setContentsMargins(8, 8, 8, 8)

        # 工业风格大按钮 - 点击切换
        self.btn_main = PushButton("OFF")
        self.btn_main.setMinimumHeight(50)
        self.btn_main.setMaximumHeight(80)
        self.btn_main.setStyleSheet("""
            PushButton {
                font-size: 16px;
                font-weight: bold;
                background-color: #757575;
                color: white;
                border: 3px solid #424242;
                border-radius: 8px;
            }
            PushButton:hover {
                background-color: #9e9e9e;
            }
            PushButton:pressed {
                background-color: #616161;
            }
        """)
        self.btn_main.clicked.connect(self._toggle_state)
        layout.addWidget(self.btn_main, stretch=1)

        # 脉冲计数显示
        pulse_layout = QHBoxLayout()
        pulse_layout.setSpacing(5)
        pulse_layout.addWidget(QLabel("脉冲:"))
        self.lbl_pulse = QLabel("0")
        self.lbl_pulse.setStyleSheet("font-family: Consolas; font-size: 16px; font-weight: bold; color: #2196F3;")
        self.lbl_pulse.setMinimumWidth(80)
        pulse_layout.addWidget(self.lbl_pulse)
        pulse_layout.addStretch()
        layout.addLayout(pulse_layout)

        # 清零按钮 - 独占一行
        self.btn_clear = PushButton("清零")
        self.btn_clear.setFixedHeight(30)
        self.btn_clear.clicked.connect(self._on_clear)
        layout.addWidget(self.btn_clear)

        layout.addStretch()

    def _toggle_state(self):
        self._is_closed = not self._is_closed
        self._update_button_style()
        self.state_changed.emit(self.board_channel, self.channel, 1 if self._is_closed else 0)

    def _update_button_style(self):
        if self._is_closed:
            self.btn_main.setText("ON")
            self.btn_main.setStyleSheet("""
                PushButton {
                    font-size: 18px;
                    font-weight: bold;
                    background-color: #4CAF50;
                    color: white;
                    border: 3px solid #2E7D32;
                    border-radius: 8px;
                }
                PushButton:hover {
                    background-color: #66BB6A;
                }
                PushButton:pressed {
                    background-color: #43A047;
                }
            """)
        else:
            self.btn_main.setText("OFF")
            self.btn_main.setStyleSheet("""
                PushButton {
                    font-size: 18px;
                    font-weight: bold;
                    background-color: #757575;
                    color: white;
                    border: 3px solid #424242;
                    border-radius: 8px;
                }
                PushButton:hover {
                    background-color: #9e9e9e;
                }
                PushButton:pressed {
                    background-color: #616161;
                }
            """)

    def _on_clear(self):
        self.pulse_clear.emit(self.board_channel, self.channel)

    def update_state(self, state: int, pulse: int):
        """更新显示"""
        self._is_closed = (state == 1)
        self._update_button_style()
        self.lbl_pulse.setText(str(pulse))


class AnalogInputWidget(QGroupBox):
    """模拟量输入控件 - 输入信号 (LCD显示) + 滑块/数字设置"""

    value_changed = pyqtSignal(int, int, int)  # board_channel, channel, value_10uv

    def __init__(self, board_channel: int, channel: int, parent=None):
        super().__init__(f"AI {channel}", parent)
        self.board_channel = board_channel
        self.channel = channel
        self._setup_ui()

    def _setup_ui(self):
        layout = QVBoxLayout(self)
        layout.setSpacing(8)
        layout.setContentsMargins(10, 10, 10, 10)

        # 电压显示 (LCD - 输入值显示)
        self.lcd = QLCDNumber()
        self.lcd.setDigitCount(6)
        self.lcd.setSmallDecimalPoint(True)
        self.lcd.display("0.00")
        self.lcd.setMinimumHeight(60)
        self.lcd.setMinimumWidth(100)
        layout.addWidget(self.lcd)

        # 设置区
        settings = QGroupBox("设定")
        settings_layout = QVBoxLayout(settings)
        settings_layout.setSpacing(8)
        settings_layout.setContentsMargins(8, 8, 8, 8)

        # 滑块 (0-12V)
        self.slider = QSlider(Qt.Orientation.Horizontal)
        self.slider.setRange(0, 1200)  # 0.01V 精度
        self.slider.setMinimumHeight(25)
        self.slider.valueChanged.connect(self._on_slider_changed)
        settings_layout.addWidget(self.slider)

        # 数值输入 - Fluent DoubleSpinBox
        self.spin = DoubleSpinBox()
        self.spin.setRange(0, 12)
        self.spin.setDecimals(2)
        self.spin.setSuffix(" V")
        self.spin.valueChanged.connect(self._on_spin_changed)
        settings_layout.addWidget(self.spin)

        layout.addWidget(settings)
        layout.addStretch()

    def _on_slider_changed(self, value):
        voltage = value / 100.0
        self.spin.blockSignals(True)
        self.spin.setValue(voltage)
        self.spin.blockSignals(False)
        self._update_value(voltage)

    def _on_spin_changed(self, voltage):
        self.slider.blockSignals(True)
        self.slider.setValue(int(voltage * 100))
        self.slider.blockSignals(False)
        self._update_value(voltage)

    def _update_value(self, voltage: float):
        self.lcd.display(f"{voltage:.2f}")
        raw_value = int(voltage * 100000)  # 10μV 单位
        self.value_changed.emit(self.board_channel, self.channel, raw_value)

    def set_voltage(self, voltage: float):
        """外部设置电压"""
        self.spin.setValue(voltage)


class NTCWidget(QGroupBox):
    """NTC控件 - 输入信号 (显示温度) + 可模拟设置温度"""

    value_changed = pyqtSignal(int, int, int)  # board_channel, channel, value_mv

    def __init__(self, board_channel: int, channel: int, parent=None):
        super().__init__(f"NTC {channel}", parent)
        self.board_channel = board_channel
        self.channel = channel
        self._setup_ui()

    def _setup_ui(self):
        layout = QVBoxLayout(self)
        layout.setSpacing(6)
        layout.setContentsMargins(8, 8, 8, 8)

        # 温度显示 (大字体)
        # 默认温度 25°C
        default_temp = 25.0
        default_value = self._temp_to_value(default_temp)

        self.lbl_temp = QLabel(f"{default_temp:.1f} °C")
        self.lbl_temp.setStyleSheet("font-size: 22px; font-weight: bold; color: #9C27B0;")
        self.lbl_temp.setAlignment(Qt.AlignmentFlag.AlignCenter)
        layout.addWidget(self.lbl_temp)

        # 原始值显示
        self.lbl_value = QLabel(f"{default_value} mV")
        self.lbl_value.setStyleSheet("font-size: 12px; color: #666;")
        self.lbl_value.setAlignment(Qt.AlignmentFlag.AlignCenter)
        layout.addWidget(self.lbl_value)

        # 温度设置区
        settings = QGroupBox("设定温度")
        settings_layout = QVBoxLayout(settings)
        settings_layout.setSpacing(6)
        settings_layout.setContentsMargins(6, 6, 6, 6)

        # 温度滑块 (-40 ~ 125 °C)
        self.slider = QSlider(Qt.Orientation.Horizontal)
        self.slider.setRange(-4000, 12500)  # 0.01°C 精度
        self.slider.setValue(int(default_temp * 100))
        self.slider.setMinimumHeight(25)
        self.slider.valueChanged.connect(self._on_slider_changed)
        settings_layout.addWidget(self.slider)

        # 温度数值输入 - DoubleSpinBox
        self.spin = DoubleSpinBox()
        self.spin.setRange(-40.0, 125.0)
        self.spin.setDecimals(1)
        self.spin.setSuffix(" °C")
        self.spin.setValue(default_temp)
        self.spin.valueChanged.connect(self._on_spin_changed)
        settings_layout.addWidget(self.spin)

        layout.addWidget(settings)
        layout.addStretch()

    def _temp_to_value(self, temp: float) -> int:
        """温度转原始值: v = (t + 237.15) * 100"""
        return int((temp + 237.15) * 100)

    def _value_to_temp(self, value: int) -> float:
        """原始值转温度: t = v/100 - 237.15"""
        return value / 100.0 - 237.15

    def _on_slider_changed(self, value):
        temp = value / 100.0
        self.spin.blockSignals(True)
        self.spin.setValue(temp)
        self.spin.blockSignals(False)
        self._update_value(temp)

    def _on_spin_changed(self, temp):
        self.slider.blockSignals(True)
        self.slider.setValue(int(temp * 100))
        self.slider.blockSignals(False)
        self._update_value(temp)

    def _update_value(self, temp: float):
        value = self._temp_to_value(temp)
        self.lbl_temp.setText(f"{temp:.1f} °C")
        self.lbl_value.setText(f"{value} mV")
        self.value_changed.emit(self.board_channel, self.channel, value)

    def set_value(self, value: int):
        """外部设置原始值"""
        temp = self._value_to_temp(value)
        self.slider.blockSignals(True)
        self.spin.blockSignals(True)
        self.slider.setValue(int(temp * 100))
        self.spin.setValue(temp)
        self.slider.blockSignals(False)
        self.spin.blockSignals(False)
        self.lbl_temp.setText(f"{temp:.1f} °C")
        self.lbl_value.setText(f"{value} mV")
