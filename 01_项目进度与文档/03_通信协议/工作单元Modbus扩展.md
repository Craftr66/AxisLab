# Modbus v1 扩展级别 2：仪器与工作单元

2.1 保留旧寄存器布局、功能码 03/06/16、Unit ID 1、零基 PDU 和 Float32 ABCD。寄存器 2 为 0x0201，123 为扩展级别 2。

## 设备类型与状态

新增类型 30=传送带、31=夹爪、32=光电、33=可抓取工件。目录仍在 128—191，每页 16 行；200 选择设备编号，201 选择目录页。配置能力 bit0；仪器新增 bit10=数字输入、bit11=数字输出。

仅当所选设备为仪器时，下列地址使用仪器含义。相机仍使用旧版内参/分辨率含义。

| PDU 地址 | 类型 | 含义 |
| --- | --- | --- |
| 108 | UInt16 | bit0 传送带运行，bit1 光电 DI，bit2 夹爪闭合，bit3 有关联工件 |
| 109 | UInt16 | 保留 |
| 110—111 | UInt32 | 光电上升沿计数 |
| 112—113 | Float32 | 传送带实际设定速度，mm/s |
| 114 | UInt16 | 关联工件设备编号，无则 0 |
| 124 | UInt16，全局 | 0 待机、1 运行、2 完成、3 取消、4 故障 |
| 125 / 126 | UInt16，全局 | 当前步骤 / 总步骤 |
| 127 | UInt16，全局 | 流程错误码 |

仪器的 DI 是仿真物品遮挡产生的只读信号，不能通过写寄存器强制改变。相机与机械臂原字段不改，读取前先判断设备类型。

## 新增命令

仍先将 202—229 的 28 个寄存器作为一个命令暂存区写入，再用 FC16 精确写 232—233 的新 UInt32 序号提交。会话字段 220—223、配置修订 224—225 必须匹配。未使用字段为零，204 轴数字段为 0。

| 202 操作码 | 所选设备 | 206—207，Float32 参数 |
| --- | --- | --- |
| 10 | 传送带 | 0=停止；大于 0 且不超过 1000=速度 mm/s |
| 11 | 夹爪 | 0=打开，1=闭合 |
| 12 | 取放流程对应机器人 | 不使用，零；启动 AxisLab 内部动作表 |
| 13 | 任意有效选择的设备 | 不使用，零；停止内部工作单元 |

命令 12 的完成表示“启动请求已接受”，不是全部动作完成。后续轮询 124—127 获取流程状态，不要把命令成功当成工件已放下。

外部启动的传送带需要每秒递增并写入 230—231 的心跳，5 秒未变化或连接断开会停带；夹爪保持其夹持状态，不因断线自动松开。内部流程由 AxisLab 自己维护心跳；发起启动的外部客户端离线不会代替其执行步骤。其他客户端不能在内部流程运行时抢写设备，操作员仍可停止。

错误码新增：41 CellActive、42 InvalidInstrument、43 InvalidCellSequence、44 CellTimeout、45 GripEmpty、46 CellCancelled。旧错误码和机器人指令保持。

## C# 示例

samples/ModbusClient 无第三方 NuGet 依赖，支持 io、conveyor、grip、cell-start、cell-stop。HTTP 地址用于发现实际 Modbus 端口及查询详情；仪器命令与状态仍走 Modbus。

- io 4：读取演示光电状态。
- conveyor 2 80 5：以 80 mm/s 运转 5 秒，期间维护心跳，结束停止。
- grip 5 open / close：开合演示夹爪。
- cell-start 1：启动内部流程，不接管后续步骤。
- cell-stop 1：停止内部流程。

完整机器可读映射：GET /api/v1/communication/map。

---

## v2.2 扩展级别 3：视觉抓放握手协议

2.2 在保持全部既有寄存器不变的前提下，将寄存器 `2` 升级为 `0x0202`，寄存器 `123` 升级为扩展级别 `3`：

### 只读握手寄存器（`192–197`）
| PDU 地址 | 类型 | 含义 |
| --- | --- | --- |
| `192–193` | UInt32 | 当前等待中的视觉请求号 `VisionRequestId`（0 表示空闲） |
| `194–195` | UInt32 | 关联的光电触发曝光序号 `VisionTriggerSequence` |
| `196` | UInt16 | 视觉状态：`0=待机`、`1=等待结果`、`2=已收到OK`、`3=判定NG`、`4=超时`、`5=已拒收` |
| `197` | UInt16 | 视觉错误码 |

### 新增命令 Opcode `14`（提交视觉定位结果）
- 选择流程对应的机器人；`202=14`、`203=flags`（`bit0`: 1=OK/0=NG，`bits1..2`: 0=base/1=world/2=work）、`204–205=0`
- `206–207` Float32 `X` (mm)、`208–209` Float32 `Y` (mm)、`210–211` Float32 `Rz` (deg，绝对目标旋转角)
- `212–213` UInt32 `RequestId`（必填，须匹配 `192–193`）、`214–215` UInt32 `TriggerSequence`（非 0 时须匹配 `194–195`）
- 新增错误码：`47 VisionNotWaiting`、`48 VisionStaleRequest`、`49 VisionFrameMismatch`、`50 VisionDuplicateResult`、`51 VisionNg`、`52 VisionTimeout`、`53 InvalidVisionResult`、`54 VisionNoExposure`
- 等价 HTTP 接口：`GET /api/v1/cell/vision-request` 与 `POST /api/v1/cell/vision-result`
- `ModbusClient` 调试命令：`vision-status` 与 `vision-send <机器人编号> <请求号> ok <X,Y,Rz> [触发序号]` / `ng`

---

## v2.3 扩展级别 4：暂停、单步、故障复位与循环计数

2.3 将寄存器 `2` 升级为 `0x0203`，寄存器 `123` 升级为扩展级别 `4`，保持全部既有寄存器零破坏兼容：

### 状态与计数扩展
| PDU 地址 | 类型 | 含义 |
| --- | --- | --- |
| `124` | UInt16 | 工作单元状态新增 `5 = Paused`（0待机 / 1运行 / 2完成 / 3取消 / 4故障 / 5暂停） |
| `198` | UInt16 | 已完成循环次数 `CycleCount` |
| `199` | UInt16 | 低 8 位 `OkCount`（0–255 饱和），高 8 位 `NgCount`（0–255 饱和） |

### 新增命令操作码（`202`）
- `15`：`PauseCell`（暂停工作单元；等待态立即停带暂停，移动态安全完成当前步后暂停）
- `16`：`ResumeCell`（从暂停恢复执行与传送带）
- `17`：`StepCell`（单步执行一步，所选设备须为流程对应机器人）
- `18`：`ClearCellFault`（故障复位回到待机，不移动物料；故障状态下必须先复位才允许再次 `StartCell`/`StepCell`）
- 新增错误码：`55 CellFaulted`、`56 CellNotRunning`、`57 CellNotPaused`、`58 CellLoopLimit`
- 等价 HTTP 接口：`POST /api/v1/cell/pause`、`resume`、`step`、`clear-fault`、`generate-vision-branch`
- `ModbusClient` 调试命令：`cell-pause`、`cell-resume`、`cell-step`、`cell-clear`

---

## v2.4 扩展级别 5：多工件自动供料与多工位码垛

2.4 将寄存器 `2` 升级为 `0x0204`，寄存器 `123` 升级为扩展级别 `5`，保持全部既有寄存器零破坏兼容：
- 新增错误码：`59 StationFull`（料盘工位已满）、`60 FeederBlocked`（传送带入口堵塞无法供料）
- 新增 HTTP 接口：
  - `GET /api/v1/examples` 与 `GET /api/v1/examples/{id}`（支持 `workcell`、`palletizing`、`vision-sorting` 三套内置演示）
  - `POST /api/v1/cell/spawn`（传送带入口手动供料一件）
  - `POST /api/v1/cell/clear-station`（清空工位占用与已码放工件）
  - `POST /api/v1/cell/generate-palletizing`（生成 2×2 连续码垛或视觉分拣码垛流程）
