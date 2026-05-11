"""CAN通信工作线程"""
from PyQt6.QtCore import QThread, pyqtSignal


class CANWorker(QThread):
    """CAN通信工作线程"""
    message_received = pyqtSignal(int, bytes, bool)

    def __init__(self, communicator):
        super().__init__()
        self.communicator = communicator
        self.communicator.add_message_handler(self._on_message)
        self._running = True

    def _on_message(self, msg):
        """处理接收到的CAN消息（在CANCommunicator的接收线程中被调用）"""
        try:
            self.message_received.emit(msg.arbitration_id, bytes(msg.data), msg.is_rx)
        except Exception as e:
            print(f"[CANWorker] _on_message error: {e}")

    def run(self):
        """工作线程主循环 - 用于保持线程活跃"""
        while self._running:
            self.msleep(10)

    def stop(self):
        self._running = False
        self.wait()
