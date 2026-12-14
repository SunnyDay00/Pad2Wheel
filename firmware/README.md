# MatrixGyro | 微雪 ESP32-S3-Matrix → Windows 10/11

只发送传感器原生 XYZ 三轴角速度（°/s）。不控制鼠标、手柄或游戏。使用 BLE GATT Notify，无需蓝牙串口。未做身份验证或加密，请在可信环境使用，一次只开一块同名板。

## 独立接收脚本（可选）

普通用户请先看 [桌面版指南](../Matrix指南.md)。以下命令仅供开发者独立验证。Git 中不含 MatrixGyro.bin，请先按下文构建或使用已校验的试用包镜像。

安装 Python 3.12 和 Windows Python 启动器。解压，在此目录打开 PowerShell。先离线验证，预期 X=1、Y=-2、Z=-512 并显示 PASS。

```
py -3.12 -m pip install esptool==4.8.1 bleak==3.1.0
py -3.12 receive.py --test
Get-FileHash .\MatrixGyro.bin
```

对照 SHA256SUMS。使用 USB 数据线，设备管理器确认端口，将下方 COM5 换成实际值。只用于普通未启用安全启动或 Flash 加密的该型号板。刷写会覆盖原程序、分区表及部分数据，先备份。若无法连接，按住 BOOT，点按 RESET，再松 BOOT，重新查看端口。

```
py -3.12 -m esptool --chip esp32s3 --port COM5 read_flash 0 0x400000 backup.bin
py -3.12 -m esptool --chip esp32s3 --port COM5 write_flash 0x0 MatrixGyro.bin
```

确认备份成功后再执行第二行。合并镜像从 0x0 写入。完成后点按 RESET。电脑开启蓝牙，使用支持 BLE 的适配器，无需先在系统中配对。运行以下一条命令，Ctrl+C 停止。记录时请用新文件名。

```
py -3.12 receive.py
py -3.12 receive.py --csv run01.csv
```

## 验收

- 平放静止 10 秒，三轴应在零附近波动，允许零偏。没有自动校零。
- 绕板面法线转动，观察 Z，再分别绕两条板边转动，观察 X、Y 哪一轴占主导。反转应变号，停下应回到零附近。避免超过 ±512 °/s。
- 断电再上电，脚本应重扫并恢复，序号从小值开始。关闭脚本再运行也应能连接。若无广播，检查供电和其他客户端占用。传感器初始化失败时固件会重试，USB 诊断显示 QMI8658 init failed。
- 传感器标称 112.1 Hz，每约 20 ms 读取最新一组数据，目标发送 50 Hz。RX 是电脑每秒实际收到的包数，首秒显示 0，终端约 10 Hz 刷新。CSV 记录全部有效通知和电脑 Unix 时间。跳号可能丢包，BLE 不保证实时性。
- 服务 c8440200-8bed-4a25-a955-7c5d82553f12，通知 c8440201-8bed-4a25-a955-7c5d82553f12。14 字节小端 <IIhhh，依次为 uint32 序号、uint32 板上毫秒（会回绕）、int16 XYZ 原始值，各除以 64 得 °/s。

## 源码构建

Linux x86_64，Python 3.12，在空目录解压本包后执行。编译器和 Arduino-ESP32 来自 Espressif 官方索引 https://espressif.github.io/arduino-esp32/package_esp32_index.json 。构建会重新生成同名 bin。不同路径或时间可能影响哈希。

```bash
python3 -m pip install esptool==4.8.1
curl -fLO https://github.com/espressif/arduino-esp32/releases/download/2.0.17/esp32-2.0.17.zip
curl -fLO https://github.com/espressif/crosstool-NG/releases/download/esp-2021r2-patch5/xtensa-esp32s3-elf-gcc8_4_0-esp-2021r2-patch5-linux-amd64.tar.gz
sha256sum -c toolchains.sha256
unzip -q esp32-2.0.17.zip
tar xzf xtensa-esp32s3-elf-gcc8_4_0-esp-2021r2-patch5-linux-amd64.tar.gz
python3 build.py >build.log
python3 -m esptool --chip esp32s3 image_info --version 2 out/app.bin
```

ESP32-S3FH4R2，4 MB Flash，构建选择 DIO 80 MHz，不启用 PSRAM。引导、分区、OTA 初始数据、应用分别位于 0、0x8000、0xe000、0x10000。已验证编译、合并及模拟解析，未在实板或 Windows 蓝牙环境测试。

[微雪官方规格](https://docs.waveshare.com/ESP32-S3-Matrix) · [原理图](https://files.waveshare.com/wiki/ESP32-S3-Matrix/ESP32-S3-Matrix-Sch.pdf) · [示例 Game/WS_QMI8658.cpp](https://files.waveshare.com/wiki/ESP32-S3-Matrix/ESP32-S3-Matrix-Demo.zip)。QMI8658C SDA GPIO11、SCL GPIO12，先查 0x6A 再查 0x6B，核对 WHO_AM_I=5。

## 本地准备刷写文件

桌面版直接订阅 MatrixGyro 的 BLE 通知。普通用户使用完整包即可。开发者从 Git 发布完整包前，请从 [Espressif 4.8.1](https://github.com/espressif/esptool/releases/tag/v4.8.1) 获取 esptool-v4.8.1-win64.zip，并准备已审核的合并镜像。可使用 Matrix.2 完整包中 Matrix/MatrixGyro.bin。仓库根目录执行：

```sh
python firmware/stage.py /path/to/esptool-v4.8.1-win64.zip /path/to/MatrixGyro.bin
```

脚本根据 desktop-v1/MatrixCore.cs 的 SHA-256 检查工具和镜像，校验成功才写入本地 desktop-v1/Matrix，并保留工具许可证。新构建的固件若哈希改变，请先核对板型、协议、引导和分区偏移并验证镜像，再同步更新 Firmware 常量与 firmware/SHA256SUMS。不要为未知文件关闭校验。此目录及构建产物不入库。随后按根目录说明发布 Windows 包。
