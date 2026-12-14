# Pad2Wheel · Matrix 1.3.1-matrix.2 使用指南

基于 https://github.com/SunnyDay00/Pad2Wheel 的 stage4-pit-refine，提交 2e2441ff0ec16b521bfbdfb6c5352d61acd0745a。本地开发预览版，未经签名。建议 Windows 11 x64，构建目标最低 Windows 10 2004（19041）x64。请在可信环境使用，BLE 通知未加密认证。

**普通用户**请使用单独分发的 Windows x64 完整试用 ZIP，解压即可运行，无需安装主程序或编译。上游尚未正式发布此集成版。GitHub 源码 ZIP 不能直接运行。

## 1　准备电脑

1. 退出旧版，备份原有配置和开发板 Flash。解压整个 Windows 包，保留 Matrix 子目录和所有 DLL。双击 Pad2Wheel.exe，普通权限即可。桌面程序自带 .NET 10.0.16、蓝牙接收和 esptool，无需 Python。另一个 G7Pro.Motion.exe 是旧 G7 专用服务，不要单独运行。
2. 游戏输出另需安装 https://github.com/BrunnerInnovation/vJoy/releases/tag/v2.2.2.0 的 vJoy，同版驱动和接口 DLL。配置设备 1，启用 X/Y/Z 和 16 个按键。只接一只标准 Xbox 手柄，按 Win+R 输入 joy.cpl 检查。无须改手柄。
3. 在首页「通用体感底座」左下点「ESP32 · 蓝牙与刷写」。先配置板卡再启动底座。默认的 G7 手柄启动按钮会走原版服务，标准 Xbox 请先按下文分配。

## 2　USB 刷写（已刷 MatrixGyro 14 字节版可跳过）

- 只支持微雪 ESP32-S3-Matrix、QMI8658C、4 MB。不要刷到其他 S3 同容量板。若已启用安全启动、Flash 加密或无法确认板型，停止操作。镜像会覆盖引导、分区表、NVS 和应用区域，未做全片擦除。备份示例（PowerShell 在程序根目录，COM5 替换成实际值，文件名不要重复）：
  `.\Matrix\esptool.exe --chip esp32s3 --port COM5 read_flash 0 0x400000 backup.bin`
- 用 USB 数据线，拔插对照设备管理器确认端口。按住 BOOT，点按 RESET，松 BOOT。下载模式可能换端口。关闭串口监视器。点「刷新 COM」，选择刚确认的端口。不要同时接其他开发板。
- 点「检查板卡并刷写固件」。首次确认后检查工具与镜像 SHA-256，并执行 flash_id。仅 ESP32-S3 / 4 MB 通过。它无法辨认 PCB，核实日志和实物，保持设备不变，再确认写入。合并镜像从 0x0 开始，非 OTA。等待进度和校验成功，期间勿拔线。取消探测后或完成后点 RESET。未识别检查线材、端口占用、BOOT 和供电。校验错误时重新解压，勿跳过校验。
- 固件 SHA-256 为 4e359aa3ca0754021bfbc6e4827cf1e4c2acb773d75bff2b401bd8dd26602b8e。esptool 4.8.1 未修改，许可证在 Matrix/LICENSE，源码 https://github.com/espressif/esptool/tree/v4.8.1 ，Windows 二进制取自该版本官方 Release。

## 3　蓝牙、轴向与回中

1. 给板供电，电脑打开 BLE，关闭此前的 Python 接收器。点「扫描」，等 5 秒，按地址选择 MatrixGyro，点「连接」。无需经典蓝牙配对。订阅成功后应看到连续 XYZ °/s。若没有读数，先断开、复位开发板、再扫描。检查 Windows 蓝牙权限及是否被其他客户端占用。
2. 把板固定在手柄外侧，避免晃动。正面朝向自己、板面与手柄转动平面平行时先试 Z。模拟转方向盘，选变化最大的轴。摆正静止，点「静止校准」，100 帧约 2 秒。右转应为正，反了就勾反向，摆正后重做校准。检查停住时角度能保持。
3. 点「分配转向 + Xbox」并确认。会保存转向为 MatrixGyro、踏板和按键为 XInput，覆盖这些通道旧分配。若曾用手机仪表或其他辅助设备，请在「设备与通道」检查并移除不用的分配。无需再登记串口或桥接。每次程序重开需重新连接和校准。
4. 摆正点「摆正归零」，关闭面板，BLE 保持连接。首页点「启动外设转向」，松开全部按键和扳机并点「一键回中」（Ctrl+Alt+C）。首页回中要求虚拟角在 ±3° 内。偏远时先安全停止，进面板摆正归零后重新启动。断开连接、开发板掉电或断流 200 ms 会让转向失效并停止输出。请停车后测试断电，确认无最后一帧持续输出。恢复时安全停止、重新连接、静止校准、启动、手动回中。
5. 采用原版 14 字节协议，目标 50 Hz。单轴减零偏、0.35°/s 死区、按板上时间积分、限制 ±90°，映射虚拟 ±180°。没有加速度纠偏，纯陀螺仪会漂移，超范围后返回也可能偏心。不要转过实体限位，漂移时重新校准。

## 4　游戏验收

先看首页预览，向右角度为正，RT 油门、LT 刹车及按键单独变化。游戏配置选 360° 和线性曲线，检查进程及前台白名单。让游戏处于前台，松开扳机，确认底座进入「方向盘输出中」。在游戏选择 vJoy 设备 1，绑定 X 转向、Y 油门、Z 刹车和按键。优先在静止的游戏设置页测试左右极限和断流，不要仅凭首页预览认定输出正常。双重输入先检查 Steam Input 和游戏的实体手柄绑定。结束时安全停止并退出。

## 5　源码和验证

- 源码包的 firmware/README.md 描述原始固件构建。桌面运行不需要 receive.py。更换固件须重新核对协议与 SHA-256，并同步更新 desktop-v1/Matrix 和 MatrixCore.cs，重新发布。
- Git 工作副本需先按 firmware/README.md 准备刷写文件。Windows 安装 .NET 10 SDK，在源码根目录执行 `powershell -NoProfile -File .\desktop-v1\Publish-Windows.ps1`，保留 Matrix 目录。云端采用 SDK 10.0.100，先按 Service/Build.ps1 的文件列表和替换规则用 Roslyn + .NET Framework 4.8 引用程序集构建服务，再用 `dotnet publish desktop-v1/G7Pro.csproj -c Release -r win-x64 --self-contained true -p:EnableWindowsTargeting=true -o release`。
- 自动测试命令为 `dotnet run --project tests/Phone -- --matrix desktop-v1/Matrix` 和 `dotnet run --project tests/Phone`。已在 Linux 交叉发布 Windows x64，运行协议、模拟通道、校准、断流、刷机参数及校验测试。未实测 Windows UI、蓝牙、COM、刷写、实板传感器、Xbox、vJoy 或游戏。

## Matrix.2 升级说明

请安全退出旧版并解压至新目录，运行根目录 Pad2Wheel.exe。请勿覆盖安装或单独改名。重新创建桌面快捷方式，将第三方启动器、开机启动项及按路径放行的系统规则指向这个新入口。HidHide 用户先在 Applications 中确认允许新程序的完整路径读取手柄，再启用隐藏。验证新版本后按需移除旧路径。游戏白名单仍指向游戏本身，不要添加底座。新旧底座及体感服务进程均排除在游戏匹配之外。

保留原配置目录 %LOCALAPPDATA%\OpenBot\G7ProWheel\V1 和 G7Pro.Motion.exe，后者供旧 G7 专用服务按既有安装名称查找和清理。Matrix + Xbox 模式无需手动启动该服务。本次固件未变，已刷此前 MatrixGyro 的设备不用重刷。

### 新版入口自检
Windows 可在解压的程序目录用 PowerShell 执行 `Start-Process .\Pad2Wheel.exe -ArgumentList '--pit-preview', 'C:\Temp\P2WPreview' -Wait`，请先建立空的输出目录。该命令检查合成预览，不操作开发板。源码中的 G7Pro.csproj 和 G7Pro 命名空间保留以兼容原有工程引用，Windows 启动器和程序集都已改为 Pad2Wheel。
