"""
环控器扩展板基类及实现
支持继电器板和综合IO板
"""
from abc import ABC, abstractmethod
from dataclasses import dataclass, field
from typing import List, Tuple, Optional, Callable
import struct


class BoardType:
    """板卡类型"""
    IO_BOARD = 0x55      # 综合IO板
    RELAY_BOARD = 0xEE   # 继电器板


@dataclass
class BoardConfig:
    """扩展板配置"""
    board_type: int
    address: int        # 板卡地址 (0-255)
    channel: int        # 通道号 (用于多板卡区分)


class BaseBoard(ABC):
    """扩展板基类"""

    def __init__(self, config: BoardConfig):
        self.config = config
        self.on_state_changed: Optional[Callable] = None

    @property
    @abstractmethod
    def board_name(self) -> str:
        """板卡名称"""
        pass

    @abstractmethod
    def handle_message(self, arbitration_id: int, data: bytes) -> Optional[Tuple[int, bytes]]:
        """
        处理CAN消息
        :return: (响应ID, 响应数据) 或 None
        """
        pass

    def _notify_change(self):
        """通知状态变化"""
        if self.on_state_changed:
            self.on_state_changed(self.config.channel)


class RelayBoard(BaseBoard):
    """
    继电器扩展板
    - 16路继电器输出
    - 只接收控制命令，状态可查询
    """

    def __init__(self, config: BoardConfig):
        super().__init__(config)
        # 16路继电器状态 (0=断开, 1=闭合)
        self.relays: List[int] = [0] * 16

    @property
    def board_name(self) -> str:
        return f"继电器板 #{self.config.channel} (地址:0x{self.config.address:02X})"

    def handle_message(self, arbitration_id: int, data: bytes) -> Optional[Tuple[int, bytes]]:
        """处理继电器相关消息 - 严格按照协议 V2.2"""
        if len(data) < 2:
            return None

        func_code = (arbitration_id >> 8) & 0xF
        addr = arbitration_id & 0xFF

        # 检查功能码
        if func_code != 0x0:
            return None

        # 计算本板地址范围：基地址 + 通道偏移
        # 每板16路，地址范围 base_addr ~ base_addr + 15
        relay_idx = addr - self.config.address
        if not (0 <= relay_idx < 16):
            return None

        flag = data[0]
        resp_id = arbitration_id

        # 协议: TX 0XX 00 YY (YY=断开/闭合), RX 0XX 10 55
        if flag == 0x00:  # 写操作 - 继电器开启/关闭
            relay_state = data[1]  # 00=断开, 01=闭合
            self.relays[relay_idx] = 1 if relay_state == 0x01 else 0
            self._notify_change()
            return (resp_id, bytes([0x10, 0x55, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]))

        # 协议: TX 0XX 01 00, RX 0XX 11 00/01
        elif flag == 0x01:  # 读操作 - 继电器状态
            status = self.relays[relay_idx]
            return (resp_id, bytes([0x11, status, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]))

        return None

    def set_relay(self, index: int, state: int):
        """外部设置继电器状态 (用于UI控制)"""
        if 0 <= index < 16:
            self.relays[index] = 1 if state else 0
            self._notify_change()


class IOBoard(BaseBoard):
    """
    综合IO板
    - 数字量输入 × 2 (带脉冲计数)
    - 模拟量输入 × 3
    - 模拟量输出 × 2
    - NTC × 8
    """

    def __init__(self, config: BoardConfig, di_base=0, ao_base=0, ai_base=0, ntc_base=0):
        super().__init__(config)

        # 各类型的基地址（用于地址范围计算）
        self.di_base_addr = di_base
        self.ao_base_addr = ao_base
        self.ai_base_addr = ai_base
        self.ntc_base_addr = ntc_base

        # 数字量输入 (只读，UI可模拟)
        self.digital_inputs: List[int] = [0, 0]
        self.pulse_counters: List[int] = [0, 0]
        self.last_digital_states: List[int] = [0, 0]

        # 模拟量输入 (只读，UI可模拟) - 单位: 10μV
        self.analog_inputs: List[int] = [0, 0, 0]

        # 模拟量输出 (读写) - 单位: 10mV
        self.analog_outputs: List[int] = [0, 0]

        # NTC (只读，UI可模拟) - 单位: mV
        self.ntc_values: List[int] = [5000] * 8

        # 报警状态
        self.alarm_code: int = 0x0000

        # 软件版本
        self.firmware_version: bytes = b'\x01\x00'

    @property
    def board_name(self) -> str:
        return f"综合IO板 #{self.config.channel} (地址:0x{self.config.address:02X})"

    def handle_message(self, arbitration_id: int, data: bytes) -> Optional[Tuple[int, bytes]]:
        """处理IO板相关消息 - 严格按照协议 V2.2"""
        if len(data) < 2:
            return None

        func_code = (arbitration_id >> 8) & 0xF
        addr = arbitration_id & 0xFF
        flag = data[0]

        # 功能命令 (0x500-0x504)
        if arbitration_id in [0x500, 0x501, 0x502, 0x503, 0x504]:
            return self._handle_command(arbitration_id, data)

        # 检查功能码
        if func_code == 0x1:  # DI
            # 计算本板的DI地址范围
            di_idx = addr - self.di_base_addr
            if 0 <= di_idx < 2:
                return self._handle_digital_input(arbitration_id, di_idx, flag, data)

        elif func_code == 0x2:  # AI
            # 计算本板的AI地址范围
            ai_idx = addr - self.ai_base_addr
            if 0 <= ai_idx < 3:
                return self._handle_analog_input(arbitration_id, ai_idx, flag)

        elif func_code == 0x3:  # AO
            # 计算本板的AO地址范围
            ao_idx = addr - self.ao_base_addr
            if 0 <= ao_idx < 2:
                return self._handle_analog_output(arbitration_id, ao_idx, flag, data)

        elif func_code == 0x4:  # NTC
            # 计算本板的NTC地址范围
            ntc_idx = addr - self.ntc_base_addr
            if 0 <= ntc_idx < 8:
                return self._handle_ntc(arbitration_id, ntc_idx, flag)

        return None

    def _handle_digital_input(self, arbitration_id: int, channel: int, flag: int, data: bytes) -> Optional[Tuple[int, bytes]]:
        """处理开关量输入"""
        if channel >= 2:
            return None

        # 响应ID与请求ID相同（包含完整地址）
        resp_id = arbitration_id

        if flag == 0x00:  # 读状态
            status = self.digital_inputs[channel]
            return (resp_id, bytes([0x10, status, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]))

        elif flag == 0x01:  # 读脉冲
            pulse = self.pulse_counters[channel]
            pulse_bytes = struct.pack('>I', pulse)
            return (resp_id, bytes([0x11]) + pulse_bytes + bytes([0x00, 0x00, 0x00]))

        elif flag == 0x02:  # 清零脉冲
            self.pulse_counters[channel] = 0
            self._notify_change()
            return (resp_id, bytes([0x12, 0xAA, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]))

        return None

    def _handle_analog_input(self, arbitration_id: int, channel: int, flag: int) -> Optional[Tuple[int, bytes]]:
        """处理模拟量输入"""
        if channel >= 3 or flag != 0x00:
            return None

        # 响应ID与请求ID相同（包含完整地址）
        resp_id = arbitration_id
        value = self.analog_inputs[channel]
        value_bytes = struct.pack('>I', value)
        return (resp_id, bytes([0x10]) + value_bytes + bytes([0x00, 0x00, 0x00]))

    def _handle_analog_output(self, arbitration_id: int, channel: int, flag: int, data: bytes) -> Optional[Tuple[int, bytes]]:
        """处理模拟量输出"""
        if channel >= 2:
            return None

        # 响应ID与请求ID相同（包含完整地址）
        resp_id = arbitration_id

        if flag == 0x00 and len(data) >= 3:  # 设置输出
            voltage = (data[1] << 8) | data[2]
            if voltage > 1200:  # 超过12V
                return (resp_id, bytes([0xF0, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]))
            self.analog_outputs[channel] = voltage
            self._notify_change()
            return (resp_id, bytes([0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]))

        elif flag == 0x01:  # 查询
            voltage = self.analog_outputs[channel]
            voltage_bytes = struct.pack('>H', voltage)
            return (resp_id, bytes([0x11]) + voltage_bytes + bytes([0x00, 0x00, 0x00, 0x00, 0x00]))

        return None

    def _handle_ntc(self, arbitration_id: int, channel: int, flag: int) -> Optional[Tuple[int, bytes]]:
        """处理NTC读取"""
        if channel >= 8 or flag != 0x00:
            return None

        # 响应ID与请求ID相同（包含完整地址）
        resp_id = arbitration_id
        value = self.ntc_values[channel]
        value_bytes = struct.pack('>H', value)
        return (resp_id, bytes([0x10]) + value_bytes + bytes([0x00, 0x00, 0x00, 0x00, 0x00]))

    def _handle_command(self, cmd_id: int, data: bytes) -> Optional[Tuple[int, bytes]]:
        """处理功能命令"""
        if len(data) < 3:
            return None

        board_type = data[1]
        device_addr = data[2]

        # 检查地址匹配
        if device_addr != self.config.address:
            return None

        if cmd_id == 0x500:  # 批量读取
            return (-1, bytes([self.config.address]))  # 特殊标记

        elif cmd_id == 0x501:  # 报警读取
            resp_id = 0x511
            alarm_bytes = struct.pack('>H', self.alarm_code)
            resp_data = bytes([board_type, device_addr, 0x11]) + alarm_bytes + bytes([0x00, 0x00, 0x00, 0x00])
            return (resp_id, resp_data)

        elif cmd_id == 0x502:  # 版本读取
            resp_id = 0x512
            resp_data = bytes([board_type, device_addr, 0x12]) + self.firmware_version + bytes([0x00, 0x00, 0x00, 0x00])
            return (resp_id, resp_data)

        elif cmd_id == 0x503:  # BOOT模式
            if len(data) >= 7 and data[3:7] == b'BOOT':
                resp_id = 0x513
                return (resp_id, bytes([board_type, device_addr, 0x53, 0x54, 0x41, 0x52, 0x54, 0x00]))

        elif cmd_id == 0x504:  # 升级确认
            if len(data) >= 4 and data[3:5] == b'OK':
                resp_id = 0x514
                return (resp_id, bytes([board_type, device_addr, 0x4F, 0x4B, 0x00, 0x00, 0x00, 0x00]))

        return None

    def get_batch_responses(self) -> List[Tuple[int, bytes]]:
        """生成批量读取的多帧响应"""
        responses = []

        # 模拟量输入 (0x0200-0x0202)
        for i in range(3):
            value = self.analog_inputs[i]
            value_bytes = struct.pack('>I', value)
            frame_id = 0x0200 | i
            data = bytes([0x10]) + value_bytes[:3] + bytes([0x00, 0x00, 0x00, 0x00])
            responses.append((frame_id, data))

        # 开关量输入 (0x0100)
        digital_state = self.digital_inputs[0] | (self.digital_inputs[1] << 1)
        responses.append((0x0100, bytes([0x10, digital_state, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00])))

        # NTC (0x0400-0x0407)
        for i in range(8):
            value = self.ntc_values[i]
            value_bytes = struct.pack('>H', value)
            frame_id = 0x0400 | i
            data = bytes([0x10]) + value_bytes + bytes([0x00, 0x00, 0x00, 0x00, 0x00])
            responses.append((frame_id, data))

        return responses

    # ========== UI设置接口 ==========

    def set_digital_input(self, channel: int, state: int):
        """设置开关量输入 (UI调用)"""
        if 0 <= channel < 2:
            old_state = self.digital_inputs[channel]
            self.digital_inputs[channel] = 1 if state else 0
            # 上升沿触发脉冲计数
            if old_state == 0 and state == 1:
                self.pulse_counters[channel] += 1
            self._notify_change()

    def set_analog_input(self, channel: int, voltage_uv: int):
        """设置模拟量输入 (UI调用)"""
        if 0 <= channel < 3:
            self.analog_inputs[channel] = voltage_uv
            self._notify_change()

    def set_analog_output(self, channel: int, voltage_mv: int):
        """设置模拟量输出 (UI调用)"""
        if 0 <= channel < 2:
            self.analog_outputs[channel] = voltage_mv
            self._notify_change()

    def set_ntc(self, channel: int, voltage_mv: int):
        """设置NTC值 (UI调用)"""
        if 0 <= channel < 8:
            self.ntc_values[channel] = voltage_mv
            self._notify_change()

    def clear_pulse(self, channel: int):
        """清零脉冲计数"""
        if 0 <= channel < 2:
            self.pulse_counters[channel] = 0
            self._notify_change()


class BoardManager:
    """扩展板管理器"""

    def __init__(self):
        self.boards: List[BaseBoard] = []

    def add_board(self, board: BaseBoard):
        """添加扩展板"""
        self.boards.append(board)

    def remove_board(self, channel: int):
        """移除扩展板"""
        self.boards = [b for b in self.boards if b.config.channel != channel]

    def handle_message(self, arbitration_id: int, data: bytes) -> List[Tuple[int, bytes]]:
        """
        处理消息，返回所有匹配的响应
        """
        responses = []

        for board in self.boards:
            result = board.handle_message(arbitration_id, data)
            if result:
                resp_id, resp_data = result

                # 批量读取特殊处理
                if resp_id == -1 and isinstance(board, IOBoard):
                    batch_responses = board.get_batch_responses()
                    responses.extend(batch_responses)
                else:
                    responses.append((resp_id, resp_data))

        return responses

    def get_boards_by_type(self, board_type: int) -> List[BaseBoard]:
        """按类型获取板卡"""
        return [b for b in self.boards if b.config.board_type == board_type]

    def get_board_by_channel(self, channel: int) -> Optional[BaseBoard]:
        """按通道号获取板卡"""
        for board in self.boards:
            if board.config.channel == channel:
                return board
        return None
