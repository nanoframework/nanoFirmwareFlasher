[![#yourfirstpr](https://img.shields.io/badge/first--timers--only-friendly-blue.svg)](https://github.com/nanoframework/Home/blob/main/CONTRIBUTING.md) [![Build Status](https://dev.azure.com/nanoframework/nanoFirmwareFlasher/_apis/build/status/nanoFirmwareFlasher?repoName=nanoframework%2FnanoFirmwareFlasher&branchName=main)](https://dev.azure.com/nanoframework/nanoFirmwareFlasher/_build/latest?definitionId=45&repoName=nanoframework%2FnanoFirmwareFlasher&branchName=main) [![NuGet](https://img.shields.io/nuget/v/nanoff.svg?label=NuGet&style=flat&logo=nuget)](https://www.nuget.org/packages/nanoff/) [![Discord](https://img.shields.io/discord/478725473862549535.svg?logo=discord&logoColor=white&label=Discord&color=7289DA)](https://discord.gg/gCyBu8T)

![nanoFramework logo](https://raw.githubusercontent.com/nanoframework/Home/main/resources/logo/nanoFramework-repo-logo.png)

-----
切换语言: [English](README.md) | [简体中文](README.zh-cn.md)

### 欢迎来到.NET **nanoFramework** 固件刷写工具存储库

这个存储库包含.NET nanoFramework固件刷写工具。  
这是一个[.NET Core 工具](https://docs.microsoft.com/en-us/dotnet/core/tools/global-tools)，它能够将固件映像 (nanoBooter和nanoCLR) 刷写进一个.NET **nanoFramework** 支持的设备，部署应用程序（运行.NET应用程序所需的所有程序集）并恢复先前保存的部署映像。 
它是.NET **nanoFramework**工具集的一部分，与其他用于.NET **nanoFramework**开发、使用或仓库管理的各种工具一起使用。  

它使用了几个第三方工具:

- STM32 Cube Programmer
   您可以找到源代码、许可信息和文档  [链接](https://www.st.com/en/development-tools/stm32cubeprog.html).
- Texas Instruments Uniflash
  您可以找到Uniflash工具和许可信息 [链接](http://www.ti.com/tool/download/UNIFLASH).

我们还将此工具作为 .NET 库分发，以便它可以集成到第三方应用程序中。请查看“Samples”文件夹中的 [README](Samples\README.md) 以获取更多详细信息以及示例应用程序。

## 安装.NET **nanoFramework** 固件刷写工具

使用以下.NET Core CLI命令一键安装.NET **nanoFramework** 固件刷写工具:  

```shell
dotnet tool install -g nanoff
```

成功安装后，将显示一条消息，显示将用于调用工具和所安装的版本的命令。 类似于下面的例子:  

```shell
You can invoke the tool using the following command: nanoff
Tool 'nanoff' (version '9.9.9') was successfully installed.
```

### 安装路径相关的问题

> [!CAUTION]
> 已知在安装路径中包含变音符号（例如：法语中的重音符号（acute accent）用于表示元音应该发/ay/的音）时，使用nanoff为STM32设备运行命令会出现问题。这是由于STM32 Cube Programmer中的一个已知错误引起的。如果您的路径中存在这种情况，您必须将其安装在没有这些字符的位置。为了实现这一点，可以使用以下.NET Core CLI命令，在其中指定工具将安装的路径：

```shell
dotnet tool install nanoff --tool-path c:\a-plain-simple-path-to-install-the-tool
```

请注意，如果您没有在STM32设备中使用'nanoff'，则此限制不适用。  

### 对于MacOS

您需要将nanoff添加到您的路径中。安装完成后，运行以下命令：

```shell
export PATH=$PATH:~/.dotnet/tools
```

## 更新.NET **nanoFramework**固件flash  

要更新.NET **nanoFramework** 固件刷写工具，请使用.NET Core CLI命令:  

```shell
dotnet tool update -g nanoff
```

如果工具安装在特定的路径下，请使用以下.NET Core CLI命令:  

```shell
dotnet tool update nanoff --tool-path c:\path-where-the-tool-was-installed
```

## 使用方法

一旦安装了该工具，你就可以通过命令“nanoff”来调用它，这是该程序名称的简称，以方便输入。  

```shell
nanoff [command] [args]
```

该工具包括所有可用命令的帮助，您可以通过输入以下命令来查看:  

```shell
nanoff --help
```

各平台的使用示例和常用选项列表：

- [ESP32](#esp32-使用示例)
- [STM32](#stm32-使用示例)
- [TI CC13x2](#ti-cc13x2-使用示例)
- [Silabs Giant Gecko](#silabs-giant-gecko-使用示例)
- [Raspberry Pi Pico](#raspberry-pi-pico-使用示例)
- [MCUboot / SMP 固件更新](#mcuboot-使用示例)
- [普通连接使用示例](#普通连接使用示例)
- [常用选项](#常用选项)

请注意，如果平台支持这些操作，可以组合多个选项，例如在同一次执行中更新 CLR 并部署托管应用程序。

## ESP32 使用示例

有多种可用的 ESP32 映像，有些是专门为特定目标构建的。请查看[列表](https://github.com/nanoframework/nf-interpreter#firmware-for-reference-boards)。您还需要知道设备使用的 COM 端口。请查看[如何在 Windows 上找到设备的 COM 端口](#finding-the-device-com-port-on-windows)。或者，您也可以列出可用的 COM 端口。如果先在没有设备的情况下列出端口，然后插入设备，显示的新增端口就是要刷写的设备的端口。此方法适用于所有操作系统：

```console
nanoff --listports
```

ESP32_PSRAM_REV0 映像适用于任何变体的 ESP32 系列，无论是否带有 PSRAM，并且适用于所有硅片版本。
您可以在[这里](https://docs.nanoframework.net/content/reference-targets/esp32.html)阅读有关各种映像之间差异的更多信息。

ESP32_S2 映像是 ESP32-S2 系列的通用目标，涵盖所有 S2 变体。
您可以在[这里](https://docs.nanoframework.net/content/reference-targets/esp32.html)阅读有关各种映像之间差异的更多信息。

使用 `nanoff` 时，您可以添加 `--target MY_TARGET_NAME_HERE` 以使用特定映像。或者，您只需指定平台 `--platform esp32`，`nanoff` 将根据连接设备的功能选择最合适的映像。输出将类似于以下内容，以告知即将使用的映像：

```console
未提供目标名称！根据设备特性使用 'ESP32_REV0'。
```

> 注意：对于 ESP32-S3 目标，`nanoff` 默认使用 `ESP32_S3_OCTAL`（早期硅片版本使用 `ESP32_S3_QUAD`），因为无法自动检测 PSRAM 类型。如有需要，将打印警告并建议使用替代目标。

一些 ESP32 开发板在进入引导加载程序模式时有问题。通常可以通过按住开发板上的 BOOT/FLASH 按钮来解决此问题。
如果 `nanoff` 检测到这种情况，将显示以下警告：

```console
*** 按住 ESP32 开发板上的 BOOT/FLASH 按钮 ***
```

> **警告：**
> 要更新 FeatherS2、TinyS2 和一些 S3 模块，开发板需要通过按住 [BOOT]、点击 [RESET] 然后释放 [BOOT] 进入下载模式。  

### 更新ESP32版本的设备器固件

更新连接到COM31的ESP32设备器的固件到最新可用的开发版本。  

```shell
nanoff --update --target ESP32_PSRAM_REV0 --serialport COM31
```

### 使用本地CLR文件更新ESP32-S2的固件  

使用本地CLR文件(例如来自一个构建文件)更新连接到COM31的ESP32-S2设备的固件。  
只更新设备现有的 CLR 分区，不下载固件包，也不需要指定目标名称。分区表提供地址和容量；工具会验证 ESP 镜像头、芯片 ID、数据段、校验和及可选的 SHA-256 摘要。

```shell
nanoff flash platform esp32 serialport COM31 image "C:\nf-interpreter\build\nanoCLR.bin"
```

引导加载程序、分区表、配置及托管应用程序分区保持不变。此操作需要运行中的 stub loader 和有效的未加密 factory 应用程序分区；镜像必须为适用于该开发板的 `.bin` 文件并能放入 CLR 分区。不能同时使用 `hex`、`address`、`masserase`、`preview`、`fwversion`、`fromarchive`、`archivepath`、`partitiontablesize` 或 `restore`。可用 `backup` 在更新前备份整个 Flash。首次刷写或需要更新完整固件时，请省略 `image`；使用 MCUboot 的设备应走 `mcuboot` 流程。

### 显示所连接的ESP32设备的详细信息

查看与COM31相连的ESP32设备的详细信息。  

```shell
nanoff --platform esp32 --serialport COM31 --devicedetails 
```

可选地，可以传递额外的参数 `--checkpsram`，它会强制检测PSRAM的可用性。

### 将托管应用程序部署到ESP32设备  

将托管应用程序部署到连接到COM31的ESP32_PSRAM_REV0设备上。  

>Note: 在成功构建之后，可以在Visual Studio项目的Release或Debug文件夹中找到包含部署映像的二进制文件。 此文件包含将托管应用程序部署到设备所需的所有内容(即应用程序可执行文件和所有引用的库和程序集)。  

```shell
nanoff deploy platform esp32 serialport COM31 image "E:\GitHub\nf-Samples\samples\Blinky\Blinky\bin\Debug\Blinky.bin"
```

### 更新ESP32设备和托管应用程序的固件  

直接部署会读取设备分区表中的部署地址和容量，不需要目标名称或固件包。读取分区表需要运行中的 stub loader。可用 `address` 指定设备实际的部署地址以跳过自动检测。保留 `platform esp32`；仅指定串口而不指定平台或目标名称会选择 wire protocol。完整固件更新和应用程序部署现在使用两个命令：
本示例使用的是在构建应用程序时可以找到的二进制格式文件。 注意，因为只有应用程序可以运行，所以在构建库时，不会自动创建bin文件，这只针对应用程序。  

```shell
nanoff flash target ESP32_PSRAM_REV0 serialport COM31
nanoff deploy platform esp32 serialport COM31 image "c:\esp32-backups\my_awesome_app.bin"
```

### 固件更新时保留配置

完整固件更新会从设备当前的二进制分区表读取配置分区，先备份，再按新固件包的二进制分区表恢复。只有类型、子类型、容量和标志一致且未加密的配置分区才能自动保留；地址可以改变。不兼容的布局会在刷写前报错。`masserase` 明确跳过配置保留；本地 CLR 更新不会修改配置。

原有的 `flash ... backup [路径]` 仍在刷写前保存整个 Flash；`flash ... restore <路径>` 仍表示额外保留配置备份文件，并不是从该文件恢复设备。

### 按分区备份和恢复 ESP32

独立的 `backup` 和 `restore` 命令不需要 `target` 或固件包，默认平台为 ESP32。备份目录包含 `manifest.json` 和每个所选分区的完整二进制文件。清单记录芯片、分区标签、类型、地址、容量、标志及 SHA-256。目标目录必须为空或不存在，已有备份不会被覆盖。读取失败时不会生成完成清单。

```shell
nanoff backup platform esp32 serialport COM31 path C:\backups\settings partition config
nanoff backup platform esp32 serialport COM31 path C:\backups\app partition clr deployment
nanoff backup platform esp32 serialport COM31 path C:\backups\partitions
nanoff restore platform esp32 serialport COM31 path C:\backups\partitions partition config
```

`partition` 支持实际分区标签，以及 `clr`、`deploy`/`deployment` 别名。不指定时默认为全部分区；恢复时表示备份中保存的全部分区。`all` 仅包含分区表中的分区，不包含引导加载程序和分区表本身。备份和分区表读取需要运行中的 stub loader。

恢复会先验证所有所选文件的大小和 SHA-256，以及当前设备的芯片和分区布局，再开始写入。分区标签、类型、子类型、地址、容量和标志必须匹配；不支持单独恢复加密分区。工具使用验证后的临时快照逐字节恢复，不修改镜像头。

需要连同引导加载程序和分区表一起备份时，明确使用 `wholeflash`。恢复完整 Flash 也必须明确提供此关键字，且设备 MAC、芯片类型和 Flash 容量必须与备份一致：

```shell
nanoff backup serialport COM31 path C:\backups\device wholeflash
nanoff restore serialport COM31 path C:\backups\device wholeflash
```

`wholeflash` 不能与 `partition` 同时使用。备份可能包含网络凭据、证书等敏感配置，请妥善保护备份目录。

## STM32用法示例

### 更新指定STM32设备的固件

使用JTAG连接将ST_STM32F769I_DISCOVERY设备的固件更新到最新可用的稳定版本。  

```shell
nanoff --update --target ST_STM32F769I_DISCOVERY --jtag
```

### 将托管应用程序部署到ST_STM32F769I_DISCOVERY设备  

将托管应用程序部署到ST_STM32F769I_DISCOVERY设备，该设备的部署区域位于0x08080000 Flash地址，并在刷写后复位MCU。  

>Note: 在成功构建之后，可以在Visual Studio项目的Release或Debug文件夹中找到包含部署映像的二进制文件。 此文件包含将托管应用程序部署到设备所需的所有内容(即应用程序可执行文件和所有引用的库和程序集)。  

```shell
nanoff --target ST_STM32F769I_DISCOVERY --deploy --image "E:\GitHub\nf-Samples\samples\Blinky\Blinky\bin\Debug\Blinky.bin" --address 0x08040000 --reset
```

### 更新ST_STM32F769I_DISCOVERY和托管应用程序的固件  

使用JTAG连接和托管应用程序，将ST_STM32F769I_DISCOVERY设备的固件更新到最新可用的预览版本。  
您必须指定托管应用程序的路径。  
本例使用了Visual Studio在构建任何nanoFramework c#应用程序时生成的二进制格式文件。 因为它是一个二进制文件，所以您还必须指定部署区域的flash地址(这里是0x08000000，注意十六进制格式)。  

```shell
nanoff --update --target ST_STM32F769I_DISCOVERY --jtag --binfile "c:\dev\my awesome app\bin\debug\my_awesome_app.bin" --address 0x08000000
```

### 列出JTAG连接中可用的所有STM32设备  

这将列出通过JTAG连接的所有STM32设备。  

```shell
nanoff --listjtag
```

### 列出所有可用的STM32设备与DFU连接  

这将列出所有通过DFU连接的STM32设备。  

```shell
nanoff --listdfu
```

### 安装STM32 JTAG驱动程序

为STM32 JTAG连接的设备安装驱动程序。  

```shell
nanoff --installjtagdrivers
```

## TI CC13x2使用示例

### 更新指定TI CC13x2设备的固件  

将TI_CC1352R1_LAUNCHXL设备的固件更新到最新的预览版本。  

```shell
nanoff --update --target TI_CC1352R1_LAUNCHXL --preview
```

### 安装TI LaunchPad设备所需的XDS110 USB驱动程序  

安装XDS110 USB驱动。

```shell
nanoff --installxdsdrivers
```

## Silabs Giant Gecko 使用示例

### 更新特定 Silabs 目标的固件

将 SL_STK3701A 目标的固件更新到最新版本。

```console
nanoff --update --target SL_STK3701A
```

### 从本地文件更新 Silabs 目标的固件

使用本地固件文件（例如从构建中生成的文件）更新 Silabs 目标的固件。
该文件必须是包含有效 Booter 和 CLR 的二进制文件。不会对文件内容进行任何检查或验证。

```console
nanoff --update --platform efm32 --binfile "C:\nf-interpreter\build\nanobooter-nanoclr.bin" --address 0x0
```

### 向 SL_STK3701A 目标部署托管应用程序

向 SL_STK3701A 目标部署托管应用程序，该目标的部署区域位于 0x000EE000 闪存地址，并在刷写后重置 MCU。

> 注意：部署映像的二进制文件可以在 Visual Studio 项目成功构建后的 Release 或 Debug 文件夹中找到。该文件包含部署托管应用程序到目标所需的一切（即应用程序可执行文件和所有引用的库和程序集）。

```console
nanoff --target SL_STK3701A --deploy --image "E:\GitHub\nf-Samples\samples\Blinky\Blinky\bin\Debug\Blinky.bin" --address 0x000EE000
```

### 更新 SL_STK3701A 的固件并部署托管应用程序

使用 J-Link 连接将 SL_STK3701A 目标的固件更新到最新可用版本，并部署托管应用程序。
您必须指定托管应用程序的路径。
此示例使用 Visual Studio 构建任何 nanoFramework C# 应用程序时生成的二进制格式文件。由于它是二进制文件，您还必须指定部署区域的闪存地址（此处为 0x000EE000，请注意十六进制格式）。

```console
nanoff --update --target SL_STK3701A --binfile "c:\dev\my awesome app\bin\debug\my_awesome_app.bin" --address 0x000EE000
```

### 列出所有通过 J-Link 连接的 Silabs 设备

这对于列出所有通过 J-Link 连接的 Silabs 设备非常有用。

```console
nanoff --listjlink
```

## Raspberry Pi Pico 使用示例

Raspberry Pi Pico 开发板（RP2040 和 RP2350）使用 UF2 大容量存储进行固件部署。设备必须处于 **BOOTSEL 模式** —— 在连接 USB 线缆时按住 BOOTSEL 按钮。开发板将显示为 USB 驱动器（标签为 `RPI-RP2` 或 `RP2350`）。

无需外部工具或驱动程序。nanoff 会自动处理 UF2 转换。

对于 Pico 固件更新/擦除这类 UF2 刷写命令，如果未检测到设备，nanoff 将等待最多 30 秒以等待 Pico 进入 BOOTSEL 模式。如果同时有多个 Pico 设备处于 BOOTSEL 模式，nanoff 将使用第一个找到的设备并显示警告。

### 更新 Raspberry Pi Pico 的固件

将 Raspberry Pi Pico（RP2040）的固件更新到最新可用的稳定版本。

```console
nanoff --update --target PICO_RP2040
```

### 更新 Raspberry Pi Pico 2 的固件

将 Raspberry Pi Pico 2（RP2350）的固件更新到最新可用的预览版本。

```console
nanoff --update --target PICO2_RP2350 --preview
```

### 显示已连接的 Pico 设备详情

显示处于 BOOTSEL 模式的 Pico 设备的详细信息（芯片类型、板卡 ID、引导加载程序版本）。

```console
nanoff --platform rpi_pico --devicedetails
```

### 列出可用的 Raspberry Pi Pico 目标

列出 Raspberry Pi Pico 平台的所有可用固件目标。

```console
nanoff --listtargets --platform rpi_pico
```

## MCUboot 使用示例

[MCUboot](https://docs.mcuboot.com/) 是一个开源安全 bootloader，提供带有镜像签名、回滚保护和双镜像槽（主槽 + 次槽）的固件更新功能。当 .NET nanoFramework 目标设备运行 MCUboot 时，镜像通过 **SMP（简单管理协议）** 串行传输上传，而不是使用平台专用的烧录协议。

在 `flash`、`deploy` 和 `list images` 命令中添加 `mcuboot` 关键字即切换到 MCUboot 模式，且必须指定 `serialport`。

### 镜像签名

签名功能内置于 nanoff（使用 [McuImageSigner](https://github.com/josesimoes/McuImageSigner) 库），无需安装其他任何工具。签名密钥必须是未加密的 ECDSA P-256 PEM 密钥。

### 密钥管理（`keys`）

签名镜像之前需要一个 ECDSA P-256 签名密钥对。公钥必须编译进 MCUboot bootloader；私钥在主机上安全保存。

#### 生成签名密钥

```console
nanoff keys generate my-signing-key.pem
```

已存在的文件永远不会被覆盖：请使用其他文件名，或先删除该文件。

#### 将公钥提取为 C 源文件

```console
nanoff keys getpub root-pub-key.c signkey my-signing-key.pem
```

将生成的 `root-pub-key.c` 包含在您的 MCUboot bootloader 构建中。

### ESP32 首次烧录

首次为 ESP32 设备烧录 MCUboot 时，会下载 MCUboot 固件包（bootloader、分区表和 nanoCLR 镜像），并通过标准 ESP32 串行 bootloader 烧录。当使用 `target` 并指定 `mcuboot`，且设备尚未运行 MCUboot 时自动完成；如果设备已运行 MCUboot，则改为通过 SMP 更新：使用下载的固件，或 `image` 指定的 CLR 镜像。

```console
nanoff flash target ESP32_GENERIC serialport COM31 mcuboot
```

### 通过 SMP 进行现场更新

设备运行 MCUboot 后，后续更新使用 SMP 串行传输。设备可以正在运行 nanoCLR，也可以已经处于 MCUboot 串行恢复模式（bootloader 已启用串行 SMP）；正在运行的设备由 `nanoff` 切换到串行恢复模式。

nanoFramework MCUboot 目标设备使用**双镜像布局**，由命令（verb）决定上传到哪个镜像：

| MCUboot 镜像 | 内容 | 命令 |
| --- | --- | --- |
| **Image 0** | nanoCLR 二进制 | `nanoff flash ... image <路径> mcuboot` |
| **Image 1** | 托管部署程序集 | `nanoff deploy ... image <路径> mcuboot` |

#### 更新正在运行设备的 CLR

不指定 `image` 时，`nanoff` 下载为所连接设备发布的固件，并上传其中已签名的 nanoCLR 镜像：

```console
nanoff flash serialport COM31 mcuboot
```

执行过程：

1. 设备报告其目标名称，用于选择固件包。如果同时指定了 `target` 且两者不一致，则不执行任何操作。如果处于串行恢复模式的旧版 bootloader 未报告名称，请用 `target` 指定。
2. 固件包来自在线仓库或本地缓存。`fwversion`、`preview` 和 `fromarchive`/`archivepath` 与其他更新方式相同。
3. 如果设备已在运行该版本，则保持不变。处于串行恢复模式的设备总是会更新。
4. 设备重启进入串行恢复模式。`nanoff` 在原串行端口以及期间新出现且目标名称相同的端口上查找设备。
5. 上传镜像并复位设备。

使用 `image` 上传本地文件时，第 1 步和第 4 步同样适用。

普通的 `nanoff flash serialport COM31` 只更新使用 nanoBooter 的设备；对于使用 MCUboot 的设备，它会停止并要求添加 `mcuboot`。

#### 上传预签名 CLR 镜像

```console
nanoff flash serialport COM31 image "C:\fw\nanoCLR-signed.bin" mcuboot
```

#### 上传部署镜像

上传已签名的托管部署镜像（MCUboot Image 1）：

```console
nanoff deploy serialport COM31 image "C:\fw\deployment-signed.bin" mcuboot
```

#### 上传到次槽（仅用于开发）

> ⚠️ **仅用于开发/预发布。** 默认情况下镜像写入**主槽**，常规更新应使用主槽。添加 `secondaryslot` 会将镜像写入**次槽**并标记为待定（test），MCUboot 会在下次重启时将其换入。镜像必须已签名。`nanoff` 不会确认此次交换：确认由运行中的固件负责，否则 MCUboot 会回退到之前的镜像。

```console
nanoff flash serialport COM31 image "C:\fw\nanoCLR-signed.bin" mcuboot secondaryslot
```

#### 镜像激活与确认

镜像写入**主槽**，设备在下次重启时启动该镜像——`nanoff` 不会发出 test/confirm 步骤。新镜像是否永久生效（以及如何处理回滚）由运行中的固件通过 MCUboot 运行时接口管理。

### 签名选项

提供 `signkey` 时，nanoff 在上传前对镜像签名。当您的 MCUboot 分区布局与标准 nanoFramework 配置不同时，请覆盖默认值。数值可以是十进制或十六进制（`0x` 前缀），且仅在指定 `signkey` 时有效：

| 关键字 | 默认值 | 描述 |
| --- | --- | --- |
| `slotsize` | `0x100000`（1 MB） | 镜像槽大小（字节）。必须与 MCUboot 分区表中所签名镜像的槽大小一致。 |
| `headersize` | `0x200`（512 B） | MCUboot 镜像头大小。必须与 MCUboot 构建配置一致。 |
| `writealign` | `4` | Flash 写入对齐（字节）。大多数 MCU flash 通常为 4。 |

使用自定义槽大小签名 CLR 镜像的示例：

```console
nanoff flash serialport COM31 image nanoCLR.bin mcuboot signkey key.pem slotsize 0xE8000
```

签名部署镜像的示例：

```console
nanoff deploy serialport COM31 image deployment.bin mcuboot signkey key.pem slotsize 0x100000
```

### 槽管理

#### 列出两个槽中的镜像

```console
nanoff list images mcuboot serialport COM31
```

输出示例：

```text
Image 0 Slot 0  version=1.2.3.4  hash=abcd1234...  [active, confirmed, bootable]
Image 0 Slot 1  version=1.3.0.0  hash=ef567890...  [pending, bootable]
```

### 串行端口

所有 MCUboot SMP 操作都使用 `serialport` 作为 SMP 传输端口。SMP 波特率固定为 **115200**——MCUboot 串行 SMP 的标准默认值。注意这与 ESP32 烧录波特率（默认 1,500,000）不同。

### 更新路径决策表

| 设备 | 命令 | 使用的更新路径 |
| --- | --- | --- |
| ESP32，未安装 MCUboot | `flash target ... mcuboot` | 通过 ESP32 串行 bootloader 首次烧录 |
| 任何运行 MCUboot 的目标 | `flash ... mcuboot` | 下载的固件，通过 SMP |
| 任何运行 MCUboot 的目标 | `flash ... image <路径> mcuboot` | 本地镜像，通过 SMP |

### MCUboot / SMP 关键字参考

| 关键字 | 命令 | 描述 |
| --- | --- | --- |
| `mcuboot` | `flash`、`deploy`、`list` | 目标设备运行 MCUboot，通过 SMP 传输上传镜像。需要 `serialport`。 |
| `image <路径>` | `flash` / `deploy` | `flash`：作为 MCUboot Image 0（CLR）上传；`deploy`：作为 MCUboot Image 1（部署程序集）上传。 |
| `signkey <路径>` | `flash`、`deploy`、`keys` | PEM 签名密钥路径。上传前签名镜像；`keys getpub` 时为要提取公钥的密钥。 |
| `secondaryslot` | `flash`、`deploy` | 仅用于开发。将镜像上传到次槽而非主槽。 |
| `slotsize <字节>` | `flash`、`deploy` | 镜像槽大小（默认 `0x100000`）。 |
| `headersize <字节>` | `flash`、`deploy` | MCUboot 镜像头大小（默认 `0x200`）。 |
| `writealign <字节>` | `flash`、`deploy` | Flash 写入对齐（默认 `4`）。 |
| `images` | `list` | 通过 SMP 列出 MCUboot 主槽和次槽中的镜像。需要 `mcuboot` 和 `serialport`。 |
| `generate <路径>` | `keys` | 生成新的 ECDSA P-256 签名密钥并写入路径。 |
| `getpub <路径>` | `keys` | 从 `signkey` 提取公钥为 C 源文件。 |

### 供其他工具使用的进度输出

当其他工具运行 `nanoff` 时，可在 `flash` 或 `deploy` 中添加 `progress json`。此时 stdout 只输出 JSON（每行一个对象），常规文本输出到 stderr。

```console
nanoff flash serialport COM31 mcuboot progress json
```

```json
{"v":1,"event":"stage","stage":"download","target":"ORGPAL_PALTHREE"}
{"v":1,"event":"progress","stage":"upload","percent":42,"bytesSent":1000,"totalBytes":2400}
{"v":1,"event":"result","exitCode":0,"code":"OK","message":"","serialPort":"COM11"}
```

| 字段 | 描述 |
| --- | --- |
| `v` | 此格式的版本。 |
| `event` | 步骤开始时为 `stage`，步骤进行中为 `progress`，结束时为 `result`。 |
| `stage` | `detect`、`download`、`reboot`、`findPort`、`upload` 或 `reset`。并非每个命令都经历全部步骤。 |
| `percent`、`bytesSent`、`totalBytes` | MCUboot 镜像的上传进度。 |
| `message` | 在 `progress` 中为 nanoBooter 设备更新时的文本（没有百分比）；在 `result` 中为失败详情。 |
| `exitCode`、`code` | 退出代码的数值和名称。 |
| `serialPort` | MCUboot 操作的 `result` 中，指定的端口，或在串行恢复模式下找到设备的端口。不表示该端口上有设备应答。 |

MCUboot 上传和 nanoBooter 设备的 CLR 更新会报告步骤与进度。`result` 总是最后一行（失败时也一样），包括关键字组合无效的情况（例如缺少 `serialport`），此时 `exitCode` 为 9000。无法解析的命令行（例如未知关键字），或 `progress` 的值不是 `json` 时，不会输出任何 JSON：请检查进程退出代码。

## 普通连接使用示例

可以使用与 Visual Studio 连接相同的连接来更新 nano 设备，这意味着不需要专门的连接（如 JTAG 或 JLink）。这仅在设备之前已刷写了工作 nanoFramework 固件的情况下才可能。

### 更新 nano 设备的 CLR

将连接到串行端口的 nano 设备的 CLR 更新到最新可用版本。
这将找到连接设备的最新可用固件并更新 CLR。

```console
nanoff --nanodevice --update --serialport COM9
```

### 部署托管应用程序

要部署（或更新）托管应用程序，必须提供托管应用程序的路径。
此示例使用 Visual Studio 构建任何 nanoFramework C# 应用程序时生成的二进制格式文件。由于可以从连接的设备中检索所有必需的详细信息，因此不需要其他配置。

```console
nanoff --nanodevice --deploy --serialport COM9 --image "c:\dev\my awesome app\bin\debug\my_awesome_app.bin"
```

### 从本地文件更新 nano 设备的 CLR

使用本地固件文件（例如从构建中生成的文件）更新 nano 设备的固件。
该文件必须是包含有效 nanoCLR 的二进制文件。不会对文件内容进行任何检查或验证。

```console
nanoff --nanodevice --update --serialport COM9 --clrfile "C:\nf-interpreter\build\nanoclr.bin"
```

### 获取 nano 设备的详细信息

获取连接到串行端口的 nano 设备的详细信息。

```console
nanoff --nanodevice --devicedetails --serialport COM9
```

## 常用选项

### 预先检查设备是否与连接的设备相匹配

该工具会尽最大努力检查所请求的设备是否符合已连接的设备。  
有时这是不可能的，因为设备名称的差异和变化，或者缺乏所连接设备提供的详细信息，甚至(像DFU所连接的设备)，因为根本不可能确切地确定所连接的设备。  
这并不一定意味着固件不能工作，所以这只是一个建议。  

要禁用此验证，请在命令行中添加'——nofitcheck'选项。  

### 工具输出详细

可以通过' v|verbosity '选项设置工具输出详细。  

例如，如果在一个自动化流程中使用该工具，该流程需要最小的输出以简化对执行返回结果的处理，那么这是很方便的。 它可以设置为:  

- q[uiet]
- m[inimal]
- n[ormal]
- d[etailed]
- diag[nostic]

```shell
nanoff -v q
```

## 列出已连接的 nano 设备

获取已连接的 nano 设备列表，并显示每个设备正在运行的 nanoCLR（或 nanoBooter）版本。如需更多详细信息，请将 `verbosity` 关键字设置为高于 normal 的级别。

```console
nanoff list devices
```

```console
nanoff list devices verbosity d
```

输出示例：

```text
-- nanoCLR / nanoBooter --
SKY_EEVB_Debug @ COM7
  nanoCLR:     1.8.1.124

```

带详细信息的输出示例：

```text
-- nanoCLR / nanoBooter --
SKY_EEVB_Debug @ COM7
  nanoCLR:     1.8.1.124
  Platform:    GGECKO_S1
  Date:        May 31 2023
  Type:        MinSizeRel build with Azure RTOS v6.2.0

```

### 处于 MCUboot 串行恢复模式的设备

`list devices` 还会查找处于 MCUboot 串行恢复模式的设备（复位时按住恢复按钮，或没有有效镜像）。这些设备不响应 Wire Protocol，因此会先用一个简短的 SMP（mcumgr）请求探测每个 COM 端口；有响应的端口随后会从 Wire Protocol 扫描中排除。有响应的设备会在单独的部分中列出，并显示 bootloader 报告的目标名称、MCUboot 和 nanoMCUboot 版本以及镜像版本（较旧的 bootloader 只报告镜像）。添加 `serialport` 可以只探测一个端口。

```console
nanoff list devices serialport COM9
```

```text
-- MCUboot serial recovery --
ORGPAL_PALTHREE @ COM9
  MCUboot:     2.5.0-rc1
  nanoMCUboot: 1.0.2.2
  Image 0 slot 0: 1.8.1.124  active confirmed bootable
  Image 1 slot 0: 1.0.0.0  active confirmed bootable

```

使用 `verbosity d` 时还会显示镜像哈希值。

## 设备列表

翻译结果
您可以列出支持的设备及其版本，用于稳定版本或预览。 `--platform` 允许您过滤平台。 

在预览版本中列出可用于ESP32设备的软件包。  

```shell
nanoff --listboards --platform esp32
```

列出可用于STM32设备的包(稳定版本)。  

```shell
nanoff --listboards --platform stm32
```

如果你只使用'——listtargets'开关，你会得到所有设备的所有稳定包的列表。  

## 部署文件到设备存储

一些设备如 ESP32、Orgpal 和其他一些设备有可用的存储空间。文件可以部署到这个存储空间中。你需要使用 `filedeployment` 参数指向一个 JSON 文件，在刷写设备时部署文件：

```console
nanoff --target ESP32_C3 --update --masserase --serialport COM21 --filedeployment C:\path\deploy.json
```

JSON 文件中可以包含一个可选的 `SerialPort`，以防上传文件的端口与刷写设备的端口不同或未在主命令行中指定，并且必须包含一个 `Files` 条目的列表。每个条目必须包含 `DestinationFilePath`，即目标完整路径文件名，以及 `SourceFilePath`，即要部署的内容的源文件路径；否则，要删除文件时，必须包含要部署的源文件的完整路径和文件名：

```json
{
   "serialport":"COM42",
   "files": [
      {         
         "DestinationFilePath": "I:\\TestFile.txt",
         "SourceFilePath": "C:\\tmp\\NFApp3\\NFApp3\\TestFile.txt"
      },
      {
         "DestinationFilePath": "I:\\NoneFile.txt"
      },
      {
         "DestinationFilePath": "I:\\wilnotexist.txt",
         "SourceFilePath": "C:\\WRONGPATH\\TestFile.txt"
      }
   ]
}
```

如果你只想部署文件而不进行其他操作，你可以只指定：

```console
nanoff --filedeployment C:\path\deploy.json
```

在这种情况下，`SerialPort` 必须在 JSON 文件中存在。

> **注意：**
> 如果存储中已经存在文件，它将被新文件替换。
>
> 如果文件不存在且请求删除，则不会发生任何事情，会显示警告。
>
> 如果由于某种问题无法上传文件，其他文件的部署将继续，并会显示错误。

## 清除缓存位置

如果需要，可以清除存储在本地缓存中的固件包。
另外，缓存位置是用户文件夹中的目录 `-nanoFramework\fw_cache`。

当命令中包含此选项时，不会处理其他选项。

```console
nanoff --clearcache
```

## 固件存档

默认情况下，_nanoff_ 使用在线仓库来查找固件包。也可以使用本地目录作为固件的来源。可以通过 _--updatearchive_ 选项来填充固件存档：

```console
nanoff --updatearchive --target ESP32_S3_OCTAL --archivepath c:\...\firmware 
nanoff --updatearchive --platform esp32 --archivepath c:\...\firmware
```

查看已存档的固件列表：

```console
nanoff --listtargets --fromarchive --archivepath c:\...\firmware
```

要在设备上安装固件，使用与平常相同的命令行参数，但添加 _--fromarchive_ 和 _--archivepath_：

```console
nanoff --nanodevice --update --serialport COM9 --fromarchive --archivepath c:\...\firmware
```

## 跳过版本检查

默认情况下，nanoff 会检查是否发布了新版本的工具。如果不需要，可以添加选项 _--suppressnanoffversioncheck_ 来跳过检查。

## Exit codes

可以查看签入代码 [这个源文件](https://github.com/nanoframework/nanoFirmwareFlasher/blob/develop/nanoFirmwareFlasher/ExitCodes.cs).

## 反馈和文档

如欲提供反馈、报告问题及了解如何作出贡献，请参阅 [主储库](https://github.com/nanoframework/Home).

加入我们的Discord社区 [这里](https://discord.gg/gCyBu8T).

## 贡献者

此项目的贡献者列表可在以下网站找到  [贡献者](https://github.com/nanoframework/Home/blob/main/CONTRIBUTORS.md).

## 许可证

**nanoFramework** firmware flash工具使用 [MIT许可证](LICENSE).

## 规范

这个项目采用了贡献者契约所定义的行为准则，以澄清我们社区的预期行为。  
知识产权[.NET Foundation Code of Conduct](https://dotnetfoundation.org/code-of-conduct).

### .NET Foundation

这个项目由[.NET Foundation](https://dotnetfoundation.org)提供支持.
