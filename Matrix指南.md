# Pad2Wheel · Matrix 1.3.1-matrix.3 使用指南

基于 [jieliyyds/Pad2Wheel](https://github.com/jieliyyds/Pad2Wheel) 的 stage4-pit-refine 分支，起点为 2e2441f。Matrix 版本由 SunnyDay00 维护，Windows 程序未经签名。建议 Windows 11 x64，构建目标最低 Windows 10 2004（19041）x64。请在可信环境使用，BLE 通知未加密认证。

**普通用户**请下载 [Matrix.3 Windows x64 完整包](https://github.com/SunnyDay00/Pad2Wheel/releases/tag/v1.3.1-matrix.3)，完整解压后运行 Pad2Wheel.exe。GitHub 源码 ZIP 需要自行构建。

## 1　准备电脑

1. 退出旧版，备份原有配置和开发板 Flash。解压整个 Windows 包，保留 Matrix 子目录和所有 DLL。双击 Pad2Wheel.exe，普通权限即可。桌面程序自带 .NET 10.0.16、蓝牙接收和 esptool，无需 Python。另一个 G7Pro.Motion.exe 是旧 G7 专用服务，不要单独运行。
2. 游戏输出另需安装 https://github.com/BrunnerInnovation/vJoy/releases/tag/v2.2.2.0 的 vJoy，同版驱动和接口 DLL。配置设备 1，启用 X/Y/Z 和 16 个按键。只接一只标准 Xbox 手柄，按 Win+R 输入 joy.cpl 检查。无须改手柄。
3. 打开「设备与通道 → 转向 → ＋ 开发板转向」，或在「连线编辑」点「＋ 添加开发板」，将 MatrixGyro 连到转向。离线时也能分配和保存。连接板卡请点「开发板设置」或首页「开发板 · 串口与蓝牙」。

## 2　USB 刷写（已刷双路固件可跳过）

- 只支持微雪 ESP32-S3-Matrix、QMI8658C、4 MB。不要刷到其他 S3 同容量板。若已启用安全启动、Flash 加密或无法确认板型，停止操作。镜像会覆盖引导、分区表、NVS 和应用区域，未做全片擦除。备份示例（PowerShell 在程序根目录，COM5 替换成实际值，文件名不要重复）：
  `.\Matrix\esptool.exe --chip esp32s3 --port COM5 read_flash 0 0x400000 backup.bin`
- 在「开发板设置」点「固件维护」。用 USB 数据线，拔插对照设备管理器确认端口。按住 BOOT，点按 RESET，松 BOOT。下载模式可能换端口。关闭串口监视器，点「刷新端口」，选择刚确认的下载端口。不要同时接其他开发板。
- 点「检查板卡」。程序先核对工具和镜像 SHA-256，确认后读取芯片和容量。仅 ESP32-S3 / 4 MB 通过。工具无法辨认 PCB，请核实实物和端口后再点「确认刷写」。合并镜像从 0x0 写入，期间勿拔线。等待校验成功后点 RESET。
- 固件 SHA-256 为 226def0c528a0c4101cf5283cb380b264e866f87d30662be52aaa3cd55a2fa1c。esptool 4.8.1 未修改，许可证在 Matrix/LICENSE，源码 https://github.com/espressif/esptool/tree/v4.8.1 ，Windows 二进制取自该版本官方 Release。

## 3　串口、蓝牙、轴向与回中

- **USB 串口**　连接数据线，选 COM 端口并点「连接串口」。收到有效的 MGY1 帧即显示在线和实时角度，无需等待。下次会尝试重开保存的开发板串口。端口被占用时请先关闭串口监视器。
- **蓝牙**　点「扫描蓝牙」，选择附近的开发板再点「连接蓝牙」。有多块板时请核对地址。连接过的板卡可以按已保存的标识重连。
- **双路**　两路发送相同的采样，先收到有效数据的一路负责转向，另一路备用。主用通道失效后，从备用通道的新帧恢复显示，游戏输出需手动重新启用。

1. 首页和「设备与通道」均可点「扫描设备」。已登记的手柄、串口和开发板会刷新状态，已保存的连接会尝试恢复，无需重新添加。未接收到有效数据时显示等待或离线。
2. 点 X、Y、Z 轴即可预览。转动方向相反时切换「转向反向」。斜装可选用下方的「学习转轴」，游戏转向输出固定为 vJoy X。
3. 点「保存设置」应用。默认保留原油刹和按键，需要更改时再勾选「同时分配手柄油刹和按键」。从设备页进入时点「加入草稿」，再点「保存分配 → 确认保存」。
4. 点「当前位置归零」或按回中快捷键（默认 Ctrl+Alt+C），按下瞬间的位置就是 0°。移动中、偏离原中心或按着扳机都可归零。断流时归零，恢复后以首帧为起点。归零与游戏输出分开，输入无效时不会发送游戏控制。
5. 目标 50 Hz。BLE 每帧 14 字节，USB 串口每帧 20 字节，含 MGY1 帧头、相同的 14 字节载荷和 CRC 校验。默认实体 ±90° 对应虚拟 ±180°。纯陀螺仪会积累误差，随时可以归零修正。

### 斜装与三轴合成

1. 仅在需要三轴合成时做一次。固定开发板，首页点「斜装 · 学习转轴」。按日常握持角度摆正，点「开始学习」。
2. 缓慢向右转约 45°，停稳，等提示后转回原来的正中。不要同时抬起、俯仰或左右摇晃。软件会核对往返方向和运动路径，动作不一致时请重试。
3. 点「保存并使用三轴合成」。若从设备页进入，点「应用到草稿」后再保存分配。重新安装或改变安装角度后需重新学习，平常回中无需重学。

设学习得到的单位转轴为 n，三轴角速度扣除静止零偏并经过噪声过滤后为 ω。每帧累加 (nₓωₓ + nᵧωᵧ + n_zω_z) × 时间差，使用板上时间戳，向右为正。刚性转动时，轮心和轮缘的角速度相同，无需测量安装半径。安装座松动、板子相对方向盘弯折，或手持时绕其他轴一起转动，都可能带来误差。

## 4　游戏验收

先看首页预览，向右角度为正，RT 油门、LT 刹车及按键单独变化。游戏配置选 360° 和线性曲线，检查进程及前台白名单。让游戏处于前台，松开扳机，确认底座进入「方向盘输出中」。在游戏选择 vJoy 设备 1，绑定 X 转向、Y 油门、Z 刹车和按键。优先在静止的游戏设置页测试左右极限和断流，不要仅凭首页预览认定输出正常。双重输入先检查 Steam Input 和游戏的实体手柄绑定。结束时安全停止并退出。

## 5　源码和验证

- 源码包的 firmware/README.md 描述原始固件构建。桌面运行不需要 receive.py。更换固件须重新核对协议与 SHA-256，并同步更新 desktop-v1/Matrix 和 MatrixCore.cs，重新发布。
- 仓库自带预编译镜像。构建离线发布包前，按 firmware/README.md 准备刷写工具。Windows 安装 .NET 10 SDK，在源码根目录执行 `powershell -NoProfile -File .\desktop-v1\Publish-Windows.ps1`，保留 Matrix 目录。云端采用 SDK 10.0.100，先按 Service/Build.ps1 的文件列表和替换规则用 Roslyn + .NET Framework 4.8 引用程序集构建服务，再用 `dotnet publish desktop-v1/G7Pro.csproj -c Release -r win-x64 --self-contained true -p:EnableWindowsTargeting=true -o release`。
- 定向测试命令为 `dotnet run --project tests/Phone -- --matrix desktop-v1/Matrix` 和 `dotnet run --project tests/Phone -- --gamepads`。已验证 USB 和蓝牙单独接收、双路帧内容一致、主用通道切换和扫描恢复。Xbox、vJoy 和游戏联动尚待验证。

## Matrix.3 升级说明

请安全退出旧版并解压至新目录，运行根目录 Pad2Wheel.exe。请勿覆盖安装或单独改名。重新创建桌面快捷方式，将第三方启动器、开机启动项及按路径放行的系统规则指向这个新入口。HidHide 用户先在 Applications 中确认允许新程序的完整路径读取手柄，再启用隐藏。验证新版本后按需移除旧路径。游戏白名单仍指向游戏本身，不要添加底座。新旧底座及体感服务进程均排除在游戏匹配之外。

保留原配置目录 %LOCALAPPDATA%\OpenBot\G7ProWheel\V1 和 G7Pro.Motion.exe，后者供旧 G7 专用服务按既有安装名称查找和清理。Matrix + Xbox 模式无需手动启动该服务。仅使用蓝牙时，原 14 字节版固件仍可用。要通过 USB 接收陀螺仪数据，需使用支持 MGY1 的双路固件。

### 新版入口自检
Windows 可在解压的程序目录用 PowerShell 执行 `Start-Process .\Pad2Wheel.exe -ArgumentList '--pit-preview', 'C:\Temp\P2WPreview' -Wait`，请先建立空的输出目录。该命令检查合成预览，不操作开发板。源码中的 G7Pro.csproj 和 G7Pro 命名空间保留以兼容原有工程引用，Windows 启动器和程序集都已改为 Pad2Wheel。
