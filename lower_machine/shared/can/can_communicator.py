"""
CAN communication module.

Supports Linux SocketCAN and Windows Kvaser backends.
"""
from dataclasses import dataclass
import os
import sys
import threading
import time
from typing import Callable, Dict, List, Optional

import can
from PyQt6.QtCore import QObject, pyqtSignal


@dataclass
class CANConfig:
    """CAN configuration."""

    interface: str = "socketcan"
    channel: int = 0
    channel_name: str = "vcan0"
    bitrate: int = 500000


class CANCommunicator(QObject):
    """Wrap python-can bus lifecycle and receive loop."""

    message_received = pyqtSignal(can.Message)
    connection_status_changed = pyqtSignal(bool)
    error_occurred = pyqtSignal(str)

    def __init__(self, config: CANConfig | None = None):
        super().__init__()
        self.config = config or CANConfig()
        self.bus: Optional[can.Bus] = None
        self._running = False
        self._receive_thread: Optional[threading.Thread] = None
        self._message_handlers: List[Callable[[can.Message], None]] = []

    def connect(self) -> bool:
        """Open the configured CAN bus."""
        try:
            self.bus = can.Bus(**self._build_bus_kwargs())
            self._running = True
            self._receive_thread = threading.Thread(target=self._receive_loop, daemon=True)
            self._receive_thread.start()
            self.connection_status_changed.emit(True)
            return True
        except Exception as exc:
            self.error_occurred.emit(f"CAN连接失败: {exc}")
            return False

    def _build_bus_kwargs(self) -> Dict:
        interface = (self.config.interface or "socketcan").lower()
        if interface == "kvaser":
            return {
                "interface": "kvaser",
                "channel": self.config.channel,
                "bitrate": self.config.bitrate,
            }

        return {
            "interface": interface,
            "channel": self.config.channel_name,
            "bitrate": self.config.bitrate,
        }

    def disconnect(self):
        """Close the CAN bus."""
        self._running = False
        if self._receive_thread:
            self._receive_thread.join(timeout=1.0)
        if self.bus:
            self.bus.shutdown()
            self.bus = None
        self.connection_status_changed.emit(False)

    def send_message(self, arbitration_id: int, data: bytes, is_extended_id: bool = False) -> bool:
        """Send a CAN frame."""
        if not self.bus:
            self.error_occurred.emit("CAN未连接")
            return False

        try:
            message = can.Message(
                arbitration_id=arbitration_id,
                data=data,
                is_extended_id=is_extended_id,
            )
            self.bus.send(message)
            return True
        except Exception as exc:
            self.error_occurred.emit(f"发送失败: {exc}")
            return False

    def add_message_handler(self, handler: Callable[[can.Message], None]):
        if handler not in self._message_handlers:
            self._message_handlers.append(handler)

    def remove_message_handler(self, handler: Callable[[can.Message], None]):
        if handler in self._message_handlers:
            self._message_handlers.remove(handler)

    def _receive_loop(self):
        while self._running:
            try:
                if self.bus:
                    message = self.bus.recv(timeout=0.1)
                    if message:
                        self.message_received.emit(message)
                        for handler in self._message_handlers:
                            try:
                                handler(message)
                            except Exception as exc:
                                print(f"message handler error: {exc}")
            except Exception as exc:
                if self._running:
                    self.error_occurred.emit(f"接收错误: {exc}")
                time.sleep(0.1)

    @staticmethod
    def detect_available_channels() -> List[Dict]:
        if sys.platform.startswith("win"):
            return CANCommunicator._detect_kvaser_channels()
        return CANCommunicator._detect_socketcan_channels()

    @staticmethod
    def _detect_socketcan_channels() -> List[Dict]:
        configs: List[Dict] = []
        try:
            net_path = "/sys/class/net/"
            if os.path.exists(net_path):
                for iface in sorted(os.listdir(net_path)):
                    if iface.startswith("can") or iface.startswith("vcan"):
                        channel_num = 0
                        for index, char in enumerate(iface):
                            if char.isdigit():
                                channel_num = int(iface[index:])
                                break

                        is_virtual = iface.startswith("vcan")
                        iface_type = "虚拟CAN" if is_virtual else "真实CAN"
                        configs.append(
                            {
                                "interface": "socketcan",
                                "channel": channel_num,
                                "channel_name": iface,
                                "device_name": iface,
                                "display_name": f"[{iface}] {iface_type}",
                                "is_virtual": is_virtual,
                            }
                        )
        except Exception:
            pass

        return configs

    @staticmethod
    def _detect_kvaser_channels() -> List[Dict]:
        configs: List[Dict] = []
        try:
            detected = can.detect_available_configs(interfaces=["kvaser"])
        except Exception:
            detected = []

        for cfg in detected:
            channel = cfg.get("channel", 0)
            device_name = cfg.get("device_name") or f"Kvaser CH{channel}"
            serial = cfg.get("serial")
            dongle_channel = cfg.get("dongle_channel")
            is_virtual = bool(
                (isinstance(serial, int) and serial == 0)
                or ("virtual" in str(device_name).lower())
            )
            device_type = "虚拟CAN" if is_virtual else "Kvaser"

            details = []
            if serial is not None:
                details.append(f"SN:{serial}")
            if dongle_channel is not None:
                details.append(f"Dongle Ch:{dongle_channel}")
            suffix = f" ({', '.join(details)})" if details else ""

            configs.append(
                {
                    "interface": "kvaser",
                    "channel": channel,
                    "channel_name": str(channel),
                    "device_name": device_name,
                    "serial": serial,
                    "dongle_channel": dongle_channel,
                    "display_name": f"[CH{channel}] {device_name} - {device_type}{suffix}",
                    "is_virtual": is_virtual,
                }
            )

        return configs


if __name__ == "__main__":
    configs = CANCommunicator.detect_available_channels()
    print("可用CAN通道:")
    for cfg in configs:
        print(f"  {cfg}")
