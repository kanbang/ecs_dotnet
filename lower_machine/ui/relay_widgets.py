"""继电器相关控件"""
from PyQt6.QtWidgets import QWidget, QGroupBox, QVBoxLayout, QHBoxLayout, QLabel
from PyQt6.QtCore import Qt
from typing import List


class RelayBoardWidget(QGroupBox):
    """单块继电器板控件 - 显示16路继电器状态"""

    def __init__(self, board, parent=None):
        super().__init__(f"继电器板 (地址:0x{board.config.address:02X})", parent)
        self.board = board
        self.labels: List[QLabel] = []
        self._setup_ui()

    def _setup_ui(self):
        layout = QVBoxLayout(self)
        layout.setSpacing(8)

        # 16路继电器 - 水平排列
        relays_row = QHBoxLayout()
        relays_row.setSpacing(8)

        for i in range(16):
            lbl = QLabel(f"R{i}")
            lbl.setFixedHeight(50)
            lbl.setAlignment(Qt.AlignmentFlag.AlignCenter)
            lbl.setStyleSheet(self._get_label_style(False))
            relays_row.addWidget(lbl)
            self.labels.append(lbl)

        layout.addLayout(relays_row)

    def _get_label_style(self, active: bool) -> str:
        if active:
            return """
                QLabel {
                    background-color: #4CAF50;
                    color: white;
                    border: 2px solid #2E7D32;
                    border-radius: 4px;
                    font-weight: bold;
                }
            """
        else:
            return """
                QLabel {
                    background-color: #e0e0e0;
                    color: #666;
                    border: 2px solid #999;
                    border-radius: 4px;
                }
            """

    def update_display(self):
        """更新继电器显示"""
        for i, state in enumerate(self.board.relays):
            if i < len(self.labels):
                self.labels[i].setStyleSheet(self._get_label_style(state == 1))


class AllRelaysWidget(QWidget):
    """所有继电器合并显示 - 48路 (3板 x 16路)"""

    def __init__(self, boards: List, parent=None):
        super().__init__(parent)
        self.board_widgets: List[RelayBoardWidget] = []
        self._setup_ui(boards)

    def _setup_ui(self, boards: List):
        layout = QVBoxLayout(self)
        layout.setSpacing(15)

        # 标题
        title = QLabel("继电器输出状态总览 (48路)")
        title.setStyleSheet("font-size: 16px; font-weight: bold; color: #2196F3;")
        layout.addWidget(title)

        info = QLabel("绿色=闭合，灰色=断开 - 输出由CAN协议控制，此处只读显示")
        info.setStyleSheet("color: #666;")
        layout.addWidget(info)

        # 三个继电器板垂直排列
        for board in boards:
            board_widget = RelayBoardWidget(board)
            self.board_widgets.append(board_widget)
            layout.addWidget(board_widget)

        layout.addStretch()

    def update_display(self):
        """更新所有继电器显示"""
        for widget in self.board_widgets:
            widget.update_display()
