# Pad2Wheel

## 普通用户快速开始 · Windows x64

**[下载 Windows x64 完整包](https://github.com/SunnyDay00/Pad2Wheel/releases/download/v1.3.1-matrix.3/Pad2Wheel-Matrix-1.3.1-matrix.3-win-x64.zip)**。完整解压到新目录，双击 `Pad2Wheel.exe`。包内含 .NET 运行库和 Matrix 固件，保留全部 DLL 和 Matrix 子目录。vJoy 驱动需要单独安装。

[Matrix.3 发行说明和校验值](https://github.com/SunnyDay00/Pad2Wheel/releases/tag/v1.3.1-matrix.3)由 SunnyDay00 分支发布。GitHub 的 **Code → Download ZIP** 包含[预编译的 MatrixGyro 固件](desktop-v1/Matrix/MatrixGyro.bin)，桌面程序需要自行构建。

1. 单独安装 [vJoy 2.2.2.0](https://github.com/BrunnerInnovation/vJoy/releases/tag/v2.2.2.0)，设备 1 启用 X/Y/Z 和 16 个按钮。连接一只标准 Xbox 手柄。
2. 在首页点「开发板 · 串口与蓝牙」。首次使用微雪 ESP32-S3-Matrix（4 MB）时先备份，通过 USB 进入下载模式，确认 COM 端口和板型后刷写。已刷同版双路固件可跳过。
3. 固定好开发板，无需放平。用数据线时选 COM 端口并点「连接串口」，无线使用时扫描并连接蓝牙。首帧即可预览。选择转向输入轴，按需勾选手柄油刹和按键并保存。启动后点「当前位置归零」。游戏设为 360°，绑定 vJoy 的 X 转向、Y 油门和 Z 刹车。
4. 在首页点「扫描设备」可恢复已保存的连接。点「当前位置归零」可立即把当前姿势设为 0°。纯陀螺仪存在漂移。详见 [刷机、连接、迁移与排障](Matrix指南.md)。

已在微雪 ESP32-S3-Matrix（4 MB）实板上验证 USB、BLE 单独接收及双路同时接收，桌面端对同一采样只计算一次。Xbox、vJoy 和游戏联动仍需实机验证。

**把手柄、手机和自制外设，组合成一只 Windows 虚拟方向盘。**

可以用 Xbox 等 XInput 手柄的左摇杆转向，也可以转动 GameSir G7 Pro 用体感转向。把手机固定在转盘中央，还可以让手机负责转向和仪表，手柄继续管油刹与按键。接上独立踏板后只换油刹来源。

*Mix phone motion, gamepad controls and DIY inputs into one virtual racing wheel on Windows via vJoy.*

[Windows 初次使用与配置恢复](docs/WINDOWS-SETUP.md) · [手机配对与排障](docs/STAGE1-PHONE.md) · [外设接入与示例](docs/INPUT-PROVIDERS.md) · [握把反馈](docs/GRIP.md)

## 第一次使用

**「设备与通道」决定谁负责什么，「通用体感底座」负责连接、校准和回中。** 设备分配跨游戏共用；每款游戏可单独设置转向范围（360° / 540° / 720° / 900°）、死区、曲线和前台白名单。

### 1. 准备 Windows 电脑

若已有可信的自包含包，完整解压后运行 Pad2Wheel.exe，按首次指引只读检查驱动，不需要 SDK。以下 SDK 和构建命令只针对源码用户。

- Windows 11 x64、PowerShell 和 [.NET 10 x64 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。首次构建需联网还原 NuGet 依赖。
- 单独安装 [vJoy 2.2.2.0](https://github.com/BrunnerInnovation/vJoy/releases/tag/v2.2.2.0)，驱动和接口 DLL 要同版。启用**设备 1**，勾选 X、Y、Z 三轴，按钮建议设为 16 个（至少 14 个）。
- [HidHide](https://github.com/nefarius/HidHide/releases) 仅在需要防止实体手柄与虚拟方向盘同时抢输入时使用，不是启动前提。换目录后检查程序路径是否仍获准读取手柄。

### 2. 仅开发者需要 · 从源码编译并启动

构建桌面程序时会自动复制预编译固件，无需安装 ESP32 编译工具链。源码构建版首次 USB 刷写时，若缺少 esptool，程序会在确认后下载并校验，再缓存到本机。离线发布前请按[本地准备刷写文件](firmware/README.md#本地准备刷写文件)放入刷写工具。

下载并完整解压源码，或克隆仓库。退出旧版，在含有本文件的仓库根目录打开 PowerShell。先编译配套体感服务，再编译主程序：

```powershell
powershell -NoProfile -File .\desktop-v1\Service\Build.ps1
if ($LASTEXITCODE -ne 0) { throw '体感服务编译失败' }
dotnet build .\desktop-v1\G7Pro.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw '主程序编译失败' }
Start-Process .\desktop-v1\bin\Release\net10.0-windows10.0.19041.0\Pad2Wheel.exe
```

启动入口为 `Pad2Wheel.exe`。请保留同目录的 `G7Pro.Motion.exe` 和依赖文件。升级前备份原程序与设备配置；登记外设后会使用新版 `devices.json`，旧程序不能直接读取。

### 3. 选择一种开法

[设备与通道：按用途编辑、已登记设备与连线](docs/PIT-UI.md)共用一个草稿，**保存分配 → 确认保存** 后才会生效。运行中也可编辑草稿，保存前请回底座安全停止并关闭手机配对。体感、踏板和仪表可以分别选择。

**Xbox 等普通手柄**

先通过蓝牙、接收器或 USB 在 Windows 中连接手柄。点「添加设备」，在扫描结果中选择手柄。勾选左摇杆转向、RT / LT 油刹和按键，点「加入草稿 → 保存分配 → 确认保存」。回底座点「启动摇杆转向」，松开摇杆、扳机和按键后点「一键回中」。已有手机或 Matrix 转向时，可以只让手柄负责油刹和按键。

**MatrixGyro 转向 + Xbox 油刹和按键**

在「设备与通道 → 转向」点「＋ 开发板转向」，或在「连线编辑」点「＋ 添加开发板」，把 MatrixGyro 连到转向。保存后保留当前 Xbox 的 RT、LT 和按键。设备离线时也能编辑，重新上线后点「扫描设备」即可尝试恢复。

开发板贴在弧形背面或轮缘时，可点「斜装 · 学习转轴」使用三轴合成。单轴、归零和正常连接均不需要这一步。详见[斜装与偏心安装](Matrix指南.md#斜装与三轴合成)。

**G7 Pro 专用体感**

连接 G7 Pro 2.4 GHz 接收器，选「常用预设 → G7 Pro 专用体感转向」并保存。到底座点「启动 G7 Pro 体感」，按 Windows 提示授权临时体感服务。按「60° 手持快速校准」的提示操作，再点「一键回中」。

**手机转向 + 手柄油刹**：手机端用浏览器，**无需下载 App**。

1. 在「设备与通道 → 添加设备 → 手动配置」选择手机，勾选「转向」。需要在手机看仪表或点回中，就一起选「仪表盘」。保留原手柄的油刹和按键分配，保存并核对。
2. 电脑和手机接入同一可信局域网，电脑可用网线。回底座扫码，在手机网页点「连接电脑」并允许运动传感器权限，再在电脑点「启动手机转向」。
3. 手机屏幕朝自己，固定在转盘轴心附近，不要平放朝天。摆正、静止半秒，松开扳机和按键，再点「一键回中」（默认快捷键 `Ctrl + Alt + C`）。手机不用做手柄的 60° 校准。
4. 检查右转角度为正、左转为负。保持手机网页在前台。若只想用手机看仪表，不换转向来源，只将「仪表盘」分给手机，先启动手柄再扫码。

> 手机配对使用本机 HTTPS，自签证书告警需核对电脑显示的地址和 SHA-256 指纹；无法核对就不要继续。只允许可信专用网络，不做公网端口转发。二维码、配对链接和配对码含临时凭据，不要分享或公开截图。网页能打开不代表浏览器一定支持运动传感器。详见[网卡、证书与连接排障](docs/STAGE1-PHONE.md)。

### 4. 进入游戏

切到已允许的前台游戏，松开油刹，确认底座显示「方向盘输出中」。在游戏里选择虚拟方向盘，核对 **X 转向、Y 油门、Z 刹车** 和按键。Steam 版《极限竞速：地平线 4》和《欧洲卡车模拟 2》可按轴预览变更、逐次备份与还原。添加自定义游戏可选 FH5 或 BeamNG.drive 的 PC 参考向导（未实测，不写游戏文件），新游戏需另行勾选白名单。已有自定义键位时先核对，不必为了试转向而重新导入。

**模型能转不等于游戏在收输入。** 「等待手动回中」时只能预览。手机转向中断会停止输出；同一连接恢复后即使还能看到原角度，也要摆正并手动回中。换来源前先安全停止并关闭配对，结束时点「安全停止并退出」。

## 可选功能与边界

| 功能 | 怎么用 | 限制 |
| --- | --- | --- |
| 手机仪表 | 显示转角、油刹、连接与输出状态；「保持仪表水平」只改变画面 | 同时一部手机；FH4 以外不提供车速、挡位或转速 |
| FH4 实时数据 | 在游戏打开 Data Out，发往电脑本机 `127.0.0.1:31364`。在手机配对页勾选「接收 FH4 实时仪表」 | 仅接收本机数据；暂停或过期不显示旧读数 |
| [握把反馈](docs/GRIP.md) | 全局默认开，每款游戏可沿用全局或单独开关。与手机仪表可同时使用 | 目前仅 FH4 遥测触发左握把换挡和打滑短震。需唯一已绑定、可确认的实体 XInput 手柄，不是力反馈 |
| [外设库](docs/INPUT-PROVIDERS.md) | 登记 USB 串口、游戏 HID 或可信本机桥接，在首页读取能力，再按控件分配 | 支持协议 1 的串口 JSON，以及单报告、周期上报的部分标准游戏 HID；不支持任意 USB 设备 |
| 换挡与辅助 | 默认沿用主按键；有独立踏板后，可将 LT / RT 映射为降挡和升挡对应的 vJoy 键 | 可设按下、释放阈值。手刹映射为数字键，不是额外模拟轴 |

自制设备可自行描述轴、量程和按钮，无需为每个型号修改主程序。非标准协议可通过自行运行的可信桥接转换；本版本另内置 MatrixGyro 串口和 BLE 接收，以及 USB 刷写。已分配设备断流时停止输出，不会悄悄切回另一台。没有硬件也可用[独立模拟器](examples/Bridge/)验证协议。

## 验证范围

手机连接和纯手柄游戏驾驶已有实测，手机配合手柄在 FH4 内驾驶也曾验证。握把设置调整后已做 Windows 构建、浏览器与本机 HTTPS/WSS 测试、模拟输入断流与重连、双进程外设替换、HID 描述符和 FH4 回环数据测试。**握把短震使用模拟写入端，外设使用模拟数据；实际震感、USB 插拔、具体设备和游戏兼容性仍需实机确认。** 首次使用建议先在停车状态检查方向、松开输入、切出游戏和安全停止。

<details>
<summary>开发者：本机自测与自包含发布</summary>

在仓库根目录完成上方 Release 构建后，可运行 Windows 本机自测。报告和界面截图写入临时目录：

```powershell
$checkDir = Join-Path ([IO.Path]::GetTempPath()) ('Pad2Wheel-check-' + [guid]::NewGuid().ToString('N'))
$check = Start-Process -FilePath .\desktop-v1\bin\Release\net10.0-windows10.0.19041.0\Pad2Wheel.exe -ArgumentList ('--verify "' + $checkDir + '"') -PassThru -Wait -WindowStyle Hidden
Get-Content -LiteralPath (Join-Path $checkDir '本机验收.txt') -Encoding UTF8
if ($check.ExitCode -ne 0) { throw 'Pad2Wheel 自测失败' }
```

若要把 .NET 运行库一起打包，可在 Windows x64 的源码根目录执行以下脚本。它先构建配套服务，再发布到全新目录并生成 ZIP 和 SHA-256。不会签名、上传或安装驱动。

```powershell
powershell -NoProfile -File .\desktop-v1\Publish-Windows.ps1
```

更多测试命令见[手机与浏览器回归](docs/STAGE1-PHONE.md)和[外设模拟器与程序程序集验证](docs/INPUT-PROVIDERS.md)。

</details>

<details>
<summary>历史版本与独立震动试验</summary>

[开发交接与回测基线](docs/HANDOFF.md)和[第一阶段手机文档](docs/STAGE1-PHONE.md)保留当时的范围说明。现有外设与震动功能以[外设协议](docs/INPUT-PROVIDERS.md)及[集成短震说明](docs/GRIP.md)为准。

[旧版独立 Xbox 握把试验](m1-wheel/FH4-震动试验-Xbox/README.md)仅用于回溯，不是运行主程序的必需步骤。独立构建与自测：

```powershell
powershell -NoProfile -File .\m1-wheel\FH4-震动试验-Xbox\Build.ps1
& '.\m1-wheel\FH4-震动试验-Xbox\bin\地平线4握把震动试验.exe' --self-test
```

</details>

## Matrix.3 升级说明

请安全退出旧版并解压至新目录，运行根目录 Pad2Wheel.exe。请勿覆盖安装或单独改名。重新创建桌面快捷方式，将第三方启动器、开机启动项及按路径放行的系统规则指向这个新入口。HidHide 用户先在 Applications 中确认允许新程序的完整路径读取手柄，再启用隐藏。验证新版本后按需移除旧路径。游戏白名单仍指向游戏本身，不要添加底座。新旧底座及体感服务进程均排除在游戏匹配之外。

保留原配置目录 %LOCALAPPDATA%\OpenBot\G7ProWheel\V1 和 G7Pro.Motion.exe，后者供旧 G7 专用服务按既有安装名称查找和清理。Matrix + Xbox 模式无需手动启动该服务。仅使用蓝牙时，原 14 字节版固件仍可用。要通过 USB 接收陀螺仪数据，需使用支持 MGY1 的双路固件。
