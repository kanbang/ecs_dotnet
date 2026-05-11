"""主窗口模块"""
from PyQt6.QtWidgets import (
    QMainWindow, QWidget, QVBoxLayout, QHBoxLayout,
    QGroupBox, QLabel, QTextEdit, QTabWidget,
    QStatusBar
)
from PyQt6.QtGui import QFont, QColor, QPalette
from PyQt6.QtCore import Qt
from typing import Optional, List

from qfluentwidgets import PushButton, ComboBox

from shared.utils.fluent_icons import Icons
from shared.can.can_communicator import CANCommunicator, CANConfig
from shared.boards.device_boards import BoardManager, BoardConfig, BoardType
from shared.workers.can_worker import CANWorker
from ui.relay_widgets import AllRelaysWidget
from ui.board_tabs import IOBoardWidget


class SimulatorMainWindow(QMainWindow):
    """主窗口 - 多Tab扩展板"""

    def __init__(self):
        super().__init__()
        self.setWindowTitle("环控器传感器模拟器 v2.0 - 多扩展板")
        self.setMinimumSize(1400, 900)

        # CAN通信
        self.can_comm = CANCommunicator()
        self.can_comm.connection_status_changed.connect(self._on_connection_changed)
        self.can_comm.error_occurred.connect(self._on_can_error)

        # 板卡管理器
        self.board_manager = BoardManager()
        self._init_boards()

        # 工作线程
        self.can_worker: Optional[CANWorker] = None

        self._setup_ui()
        self._refresh_can_channels()

    def _init_boards(self):
        """初始化扩展板 - 按照协议 V2.2 地址分配规则

        地址规则：每个接口一个地址，同类型顺序递增
        - 继电器：起始地址0x10，第1块 0x10-0x1F, 第2块 0x20-0x2F, 第3块 0x30-0x3F
        - DI：第1块 0x00-0x01, 第2块 0x02-0x03, 第3块 0x04-0x05
        - AO：第1块 0x00-0x01, 第2块 0x02-0x03, 第3块 0x04-0x05
        - AI：第1块 0x00-0x02, 第2块 0x03-0x05, 第3块 0x06-0x08
        - NTC：第1块 0x00-0x07, 第2块 0x08-0x0F, 第3块 0x10-0x17
        """
        # 3个继电器板，起始地址 0x10
        for i in range(3):
            from shared.boards.device_boards import RelayBoard
            base_addr = 0x10 + i * 16  # 0x10, 0x20, 0x30
            config = BoardConfig(BoardType.RELAY_BOARD, address=base_addr, channel=i)
            board = RelayBoard(config)
            board.on_state_changed = self._on_board_state_changed
            self.board_manager.add_board(board)

        # 3个IO板
        for i in range(3):
            from shared.boards.device_boards import IOBoard
            # 计算本板在每种类型的基地址
            di_base = i * 2      # 0, 2, 4
            ao_base = i * 2      # 0, 2, 4
            ai_base = i * 3      # 0, 3, 6
            ntc_base = i * 8     # 0, 8, 16 (0x00, 0x08, 0x10)
            # 注意：NTC第3块基地址0x10与继电器冲突，实际使用时应避免同时配置
            config = BoardConfig(BoardType.IO_BOARD, address=0x20 + i, channel=i + 3)
            board = IOBoard(config, di_base, ao_base, ai_base, ntc_base)
            board.on_state_changed = self._on_board_state_changed
            self.board_manager.add_board(board)

    def _setup_ui(self):
        central_widget = QWidget()
        self.setCentralWidget(central_widget)
        main_layout = QVBoxLayout(central_widget)
        main_layout.setSpacing(10)
        main_layout.setContentsMargins(10, 10, 10, 10)

        # 连接控制区
        main_layout.addWidget(self._create_connection_group())

        # 扩展板Tab
        self.tab_widget = QTabWidget()

        # 所有继电器合并到一个Tab (48路)
        relay_boards = self.board_manager.get_boards_by_type(BoardType.RELAY_BOARD)
        self.all_relays_widget = AllRelaysWidget(relay_boards)
        self.all_relays_widget = AllRelaysWidget(relay_boards)
        self.tab_widget.addTab(self.all_relays_widget, "继电器 (48路)")

        # IO板Tabs (每个板一个Tab)
        self.io_tabs: List[IOBoardWidget] = []
        for board in self.board_manager.get_boards_by_type(BoardType.IO_BOARD):
            widget = IOBoardWidget(board)
            widget.digital_changed.connect(self._on_digital_set)
            widget.analog_in_changed.connect(self._on_analog_in_set)
            widget.ntc_changed.connect(self._on_ntc_set)
            widget.pulse_clear.connect(self._on_pulse_clear)
            self.tab_widget.addTab(widget, f"IO板 #{board.config.channel - 2}")
            self.io_tabs.append(widget)

        main_layout.addWidget(self.tab_widget)

        # 日志区域 - 固定在底部
        log_group = QGroupBox("通信日志")
        log_layout = QVBoxLayout(log_group)

        self.txt_log = QTextEdit()
        self.txt_log.setReadOnly(True)
        self.txt_log.setFont(QFont("Consolas", 9))
        log_layout.addWidget(self.txt_log, stretch=1)

        btn_clear = PushButton("清空日志")
        btn_clear.setIcon(Icons.BROOM)
        btn_clear.setFixedHeight(28)
        btn_clear.clicked.connect(self.txt_log.clear)
        log_layout.addWidget(btn_clear)

        main_layout.addWidget(log_group, stretch=1)

        # 状态栏
        self.status_bar = QStatusBar()
        self.setStatusBar(self.status_bar)
        self.status_bar.showMessage("就绪 - 已配置: 3x继电器板 + 3xIO板")

    def _create_connection_group(self) -> QGroupBox:
        """创建连接控制组"""
        group = QGroupBox("CAN连接")
        layout = QHBoxLayout(group)

        # 通道选择
        layout.addWidget(QLabel("通道:"))
        self.combo_channel = ComboBox()
        self.combo_channel.setMinimumWidth(180)
        layout.addWidget(self.combo_channel)

        self.btn_refresh = PushButton("刷新")
        self.btn_refresh.setIcon(Icons.REFRESH)
        self.btn_refresh.clicked.connect(self._refresh_can_channels)
        layout.addWidget(self.btn_refresh)

        layout.addSpacing(10)

        # 波特率选择
        layout.addWidget(QLabel("波特率:"))
        self.combo_bitrate = ComboBox()
        self.combo_bitrate.addItem("125K", None, 125000)
        self.combo_bitrate.addItem("250K", None, 250000)
        self.combo_bitrate.addItem("500K", None, 500000)
        self.combo_bitrate.addItem("1M", None, 1000000)
        self.combo_bitrate.setCurrentIndex(2)  # 默认500K
        layout.addWidget(self.combo_bitrate)

        layout.addSpacing(20)

        self.btn_connect = PushButton("连接")
        self.btn_connect.setIcon(Icons.CONNECT)
        self.btn_connect.setCheckable(True)
        self.btn_connect.clicked.connect(self._toggle_connection)
        layout.addWidget(self.btn_connect)

        self.lbl_status = QLabel("● 未连接")
        self.lbl_status.setStyleSheet("color: red; font-weight: bold;")
        layout.addWidget(self.lbl_status)

        layout.addStretch()
        return group

    # ========== 事件处理 ==========

    def _refresh_can_channels(self):
        """刷新CAN通道"""
        self.combo_channel.clear()
        configs = CANCommunicator.detect_available_channels()
        if configs:
            for cfg in configs:
                display_name = cfg.get('display_name', f"[{cfg.get('device_name', 'Unknown')}]")
                self.combo_channel.addItem(display_name, None, cfg)
        else:
            self.combo_channel.addItem("未检测到CAN设备", None, None)

    def _toggle_connection(self):
        """切换连接"""
        if self.btn_connect.isChecked():
            cfg = self.combo_channel.currentData()
            bitrate = self.combo_bitrate.currentData() or 500000

            if cfg:
                config = CANConfig(
                    interface=cfg.get('interface', 'socketcan'),
                    channel=cfg.get('channel', 0),
                    channel_name=cfg.get('channel_name') or cfg.get('device_name', 'vcan0'),
                    bitrate=bitrate
                )
                self.can_comm.config = config

            if self.can_comm.connect():
                self.can_worker = CANWorker(self.can_comm)
                self.can_worker.message_received.connect(self._on_can_message)
                self.can_worker.start()
                self.btn_connect.setText("断开")
                self._log(f"CAN连接成功 - 通道: {cfg.get('device_name', 'N/A') if cfg else 'N/A'}, 波特率: {bitrate//1000}K")
            else:
                self.btn_connect.setChecked(False)
        else:
            if self.can_worker:
                self.can_worker.stop()
                self.can_worker = None
            self.can_comm.disconnect()
            self.btn_connect.setText("连接")
            self._log("CAN已断开")

    def _on_connection_changed(self, connected: bool):
        if connected:
            self.lbl_status.setText("● 已连接")
            self.lbl_status.setStyleSheet("color: green; font-weight: bold;")
            self.status_bar.showMessage("CAN总线已连接")
            self.btn_connect.setText("断开")
        else:
            self.lbl_status.setText("● 未连接")
            self.lbl_status.setStyleSheet("color: red; font-weight: bold;")
            self.status_bar.showMessage("CAN总线已断开")
            self.btn_connect.setText("连接")
            if self.btn_connect.isChecked():
                self.btn_connect.setChecked(False)

    def _on_can_message(self, msg_id: int, data: bytes):
        """处理CAN消息 - 接收(int, bytes)信号"""
        data_str = ' '.join(f'{b:02X}' for b in data)
        self._log(f"RX: ID=0x{msg_id:03X}  Data=[{data_str}]")

        # 分发到所有板卡处理
        responses = self.board_manager.handle_message(msg_id, data)
        for resp_id, resp_data in responses:
            self.can_comm.send_message(resp_id, resp_data)
            data_str = ' '.join(f'{b:02X}' for b in resp_data)
            self._log(f"TX: ID=0x{resp_id:03X}  Data=[{data_str}]")

    def _on_can_error(self, error: str):
        self._log(f"[错误] {error}")
        self.status_bar.showMessage(f"错误: {error}")

    def _on_board_state_changed(self, channel: int):
        """板卡状态变化"""
        # 更新继电器显示 (所有板在一个widget中)
        if channel < 3:  # 继电器板通道 0-2
            self.all_relays_widget.update_display()

        # 更新IO板显示
        for widget in self.io_tabs:
            if widget.board.config.channel == channel:
                widget.update_display()

    # ========== UI事件转发到板卡 ==========

    def _on_digital_set(self, board_ch: int, channel: int, state: int):
        """设置数字量输入"""
        for board in self.board_manager.get_boards_by_type(BoardType.IO_BOARD):
            if board.config.channel == board_ch:
                board.set_digital_input(channel, state)
                self._log(f"IO板#{board_ch-2} DI{channel} -> {'闭合' if state else '断开'}")
                break

    def _on_analog_in_set(self, board_ch: int, channel: int, value: int):
        """设置模拟量输入"""
        for board in self.board_manager.get_boards_by_type(BoardType.IO_BOARD):
            if board.config.channel == board_ch:
                board.set_analog_input(channel, value)
                voltage = value / 100000.0
                self._log(f"IO板#{board_ch-2} AI{channel} -> {voltage:.2f}V")
                break

    def _on_ntc_set(self, board_ch: int, channel: int, value: int):
        """设置NTC - 公式: t = v/100 - 237.15"""
        for board in self.board_manager.get_boards_by_type(BoardType.IO_BOARD):
            if board.config.channel == board_ch:
                board.set_ntc(channel, value)
                # 计算温度
                temp = value / 100.0 - 237.15
                self._log(f"IO板#{board_ch-2} NTC{channel} -> {temp:.1f}°C (v={value})")
                break

    def _on_pulse_clear(self, board_ch: int, channel: int):
        """清零脉冲"""
        for board in self.board_manager.get_boards_by_type(BoardType.IO_BOARD):
            if board.config.channel == board_ch:
                board.clear_pulse(channel)
                self._log(f"IO板#{board_ch-2} DI{channel} 脉冲清零")
                break

    def _log(self, message: str):
        """记录日志"""
        from datetime import datetime
        timestamp = datetime.now().strftime("%H:%M:%S.%f")[:-3]
        self.txt_log.append(f"[{timestamp}] {message}")

    def closeEvent(self, event):
        """关闭事件"""
        if self.can_worker:
            self.can_worker.stop()
        self.can_comm.disconnect()
        event.accept()
