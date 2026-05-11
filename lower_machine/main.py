'''
Descripttion: 
version: 0.x
Author: zhai
Date: 2026-05-06 10:30:57
LastEditors: zhai
LastEditTime: 2026-05-06 10:32:50
'''
"""
环控器传感器模拟器 - 主入口
多扩展板CAN模拟器
"""
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
if str(REPO_ROOT) not in sys.path:
    sys.path.insert(0, str(REPO_ROOT))
from PyQt6.QtWidgets import QApplication
from PyQt6.QtGui import QFont, QColor, QPalette

from ui.main_window import SimulatorMainWindow


def main():
    app = QApplication(sys.argv)
    app.setStyle('Fusion')

    # 设置样式
    palette = QPalette()
    palette.setColor(QPalette.ColorRole.Window, QColor(245, 245, 245))
    palette.setColor(QPalette.ColorRole.WindowText, QColor(33, 33, 33))
    app.setPalette(palette)

    window = SimulatorMainWindow()
    window.show()
    sys.exit(app.exec())


if __name__ == "__main__":
    main()
