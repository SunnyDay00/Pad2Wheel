# MatrixGyro | 微雪 ESP32-S3-Matrix → Windows 10/11

发送传感器原生 XYZ 三轴角速度（°/s）。USB CDC 串口和 BLE GATT Notify 均可独立使用，同时连接时两路发送同一份采样。蓝牙未做身份验证或加密，请在可信环境使用。

## 双路数据格式

- 目标 50 Hz，每次读取一组 XYZ。蓝牙断开后重启广播，串口继续发送。USB 写缓冲区放不下一帧时跳过该路本次发送，不等待串口腾出空间。
- BLE 保留 14 字节小端载荷 `<IIhhh`。USB 使用 115200 8N1，按顺序发送 4 字节 ASCII `MGY1`、同一份 14 字节载荷和 2 字节小端 CRC。校验仅覆盖载荷，使用 CRC-16/CCITT-FALSE，初值 0xFFFF，多项式 0x1021，不反射，结果不异或。
- 串口接收端搜索帧头，收满 20 字节后验算 CRC。遇到启动日志、半帧或校验错误时继续搜索下一帧头。两路同时接收时可按序号和板上时间核对同一帧。
- Pad2Wheel 的「开发板 · 串口与蓝牙」面板可直接读取两种格式。下方独立脚本仅用于 BLE 测试。

## 独立接收脚本（可选）

普通用户请先看 [桌面版指南](../Matrix指南.md)。仓库已包含[预编译镜像](../desktop-v1/Matrix/MatrixGyro.bin)。以下命令在 `firmware` 目录执行，仅供开发者独立验证。

安装 Python 3.12 和 Windows Python 启动器。解压，在此目录打开 PowerShell。先离线验证，预期 X=1、Y=-2、Z=-512 并显示 PASS。

```
py -3.12 -m pip install esptool==4.8.1 bleak==3.1.0
py -3.12 receive.py --test
Get-FileHash ..\desktop-v1\Matrix\MatrixGyro.bin
```

对照 SHA256SUMS。使用 USB 数据线，设备管理器确认端口，将下方 COM5 换成实际值。只用于普通未启用安全启动或 Flash 加密的该型号板。刷写会覆盖原程序、分区表及部分数据，先备份。若无法连接，按住 BOOT，点按 RESET，再松 BOOT，重新查看端口。

```
py -3.12 -m esptool --chip esp32s3 --port COM5 read_flash 0 0x400000 backup.bin
py -3.12 -m esptool --chip esp32s3 --port COM5 write_flash 0x0 ..\desktop-v1\Matrix\MatrixGyro.bin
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

ESP32-S3FH4R2，4 MB Flash，构建选择 DIO 80 MHz，启用原生 USB Serial/JTAG CDC，不启用 PSRAM。引导、分区、OTA 初始数据、应用分别位于 0、0x8000、0xe000、0x10000。已在 4 MB 实板上写入并校验，Windows 已验证 USB、BLE 和双路同时接收。

[微雪官方规格](https://docs.waveshare.com/ESP32-S3-Matrix) · [原理图](https://files.waveshare.com/wiki/ESP32-S3-Matrix/ESP32-S3-Matrix-Sch.pdf) · [示例 Game/WS_QMI8658.cpp](https://files.waveshare.com/wiki/ESP32-S3-Matrix/ESP32-S3-Matrix-Demo.zip)。QMI8658C SDA GPIO11、SCL GPIO12，先查 0x6A 再查 0x6B，核对 WHO_AM_I=5。

## 本地准备刷写文件

桌面端会把 `desktop-v1/Matrix/MatrixGyro.bin` 复制到输出目录。缺少刷写工具时，首次 USB 刷写经确认后会自动从 Espressif 下载并校验，缓存在 `%LOCALAPPDATA%\Pad2Wheel\Tools\esptool-4.8.1`。使用蓝牙不触发下载。

发布离线包前，从 [Espressif 4.8.1](https://github.com/espressif/esptool/releases/tag/v4.8.1) 获取 esptool-v4.8.1-win64.zip，在仓库根目录执行：

```sh
python firmware/stage.py /path/to/esptool-v4.8.1-win64.zip
```

脚本按 `desktop-v1/MatrixCore.cs` 的 SHA-256 校验固件和刷写工具，再把工具和许可证放入本机的 `desktop-v1/Matrix`。该目录只提交正式的 `MatrixGyro.bin`，工具链、下载包和编译中间文件留在本地。

更新固件时，先核对板型、协议、引导和分区偏移，验证镜像后同步更新 `MatrixCore.cs` 的 `Firmware`、`firmware/SHA256SUMS` 和《Matrix 指南》中的校验值。再将新镜像路径作为第二个参数传给 `stage.py`，用通过校验的镜像替换仓库中的版本。
