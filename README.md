# NetCmdQuery · 网络设备命令离线查询工具

> 一个 Windows 下可双击运行的**离线**网络命令速查工具。内置华为、H3C、锐捷、思科四大厂商交换机/路由器常用命令，支持搜索、筛选、收藏、一键复制和离线翻译，不联网、不需要 Python / Node / 数据库 / Web 服务。

## 功能特性

- **纯离线单 exe**：所有逻辑打进一个 `NetCmdQuery.exe`，双击即用；不需要安装运行时（依赖系统自带的 .NET Framework 4.8）。
- **命令库外置**：同目录 `cmdlib.json` 可用记事本直接编辑；文件不存在时程序会自动用内置模板生成。
- **快速检索**：顶部搜索框匹配命令、用途、注意事项、选项、示例、标签、厂商、设备类型。
- **多维筛选**：厂商（华为 / H3C / 锐捷 / 思科）、设备（交换机 / 路由器）、功能标签（40 类）、仅看收藏。
- **收藏与复制**：收藏写入 `favorite.txt` 持久保存；一键复制命令到剪贴板。
- **离线翻译**：「翻译说明」按钮可把思科命令的用途说明、注意事项、常用选项即时译为中文，再点还原；词典内置，不联网。
- **高 DPI 适配**：在 Windows 10/11 高缩放比例下无字体遮挡、下拉菜单重叠问题。
- **平滑升级**：命令库带版本号；版本升级时自动备份为 `cmdlib.json.bak`，并保留用户自定义命令。

## 快速开始

### 直接运行（推荐）

1. 从 Releases 下载 `NetCmdQuery.exe`（可选同时下载 `cmdlib.json`）。
2. 放到任意目录，双击运行。
3. 首次启动时若同目录没有 `cmdlib.json`，程序会自动生成一份完整命令库（约 1 秒）。

> exe 完全自包含；即使目录里只有 exe 也能正常使用。把 `cmdlib.json` 放在同目录只是为了便于自行编辑命令库。

### 使用提示

| 操作 | 说明 |
|---|---|
| 搜索 | 顶部输入框支持模糊匹配，命令、用途、选项、说明、标签均可搜 |
| 筛选 | 厂商 / 设备 / 功能三个下拉框 + 「仅看收藏」组合筛选 |
| 翻译 | 选中含英文的命令（主要是思科），点「翻译说明」；再点变「还原原文」 |
| 收藏 | 点「☆ 收藏」，写入 exe 同目录 `favorite.txt` |
| 复制 | 点「复制命令」，直接复制到剪贴板 |
| 自定义 | 用记事本编辑同目录 `cmdlib.json`，重启程序生效 |

## 命令库说明

`cmdlib.json` 结构：

```json
{
  "Version": 9,
  "Commands": [
    {
      "Vendor": "思科",
      "DeviceType": "交换机,路由器",
      "Tag": "ACL",
      "Command": "access-list 1 permit 192.168.1.0 0.0.0.255",
      "Purpose": "允许指定网段的流量通过",
      "Notes": "注意事项……",
      "Options": "常用选项……",
      "Example": "配置示例……"
    }
  ]
}
```

- `DeviceType` 支持多值，用英文逗号分隔，例如 `"交换机,路由器"`。
- `Version` 必须与程序内置版本一致；低于内置版本时会自动升级并备份原文件为 `cmdlib.json.bak`，自定义命令会保留。
- 字段内不要出现制表符或换行符；模板文件为 TAB 分隔文本，压缩后作为嵌入资源打包进 exe。

当前库规模（v9）：

| 厂商 | 命令数 |
|---|---:|
| 华为 | 6097 |
| H3C | 2963 |
| 思科 | 2180 |
| 锐捷 | 158 |
| **合计** | **11398** |

## 数据来源

命令整理自各厂商公开官方文档，仅用于个人学习与速查：

- 华为 CloudEngine 16800 / CloudEngine 系列命令参考
- H3C S12500 等系列命令参考（R1828P04）
- Cisco IOS XE 17.18.x（Catalyst 9600 Switches）命令参考
- 锐捷交换机/路由器常用命令

其中明确只适用于框式/高端设备的命令，在【注意事项】前标注 `【高端设备专属·类别】`，搜索“高端”即可筛出。

> 命令语法与参数以设备实际运行的版本和厂商最新官方文档为准。本项目不承担因命令使用不当造成的任何责任。华为、H3C、锐捷、思科及相关产品名称归各自权利人所有。

## 从源码构建

### 环境

- Windows 10 / 11
- .NET Framework 4.8 SDK（Visual Studio 2022 或 `dotnet build`）
- [ILRepack](https://www.nuget.org/packages/ILRepack) 2.0.48（用于把 9 个依赖 DLL 合并进 exe）

### 构建步骤

```bash
# 0. 先由 cmdlib.json 和词典源生成压缩嵌入资源（Python 3，无第三方依赖）
python build_resources.py

# 1. 编译（生成 bin/Release/net48/NetCmdQuery.exe 及依赖 DLL）
dotnet build NetCmdQuery.csproj -c Release

# 2. 合并为单 exe（注意 /target:winexe，否则会出现 cmd 黑窗口）
dotnet ILRepack.exe /target:winexe /out:publish/NetCmdQuery.exe \
  bin/Release/net48/NetCmdQuery.exe \
  bin/Release/net48/Microsoft.Bcl.AsyncInterfaces.dll \
  bin/Release/net48/System.Buffers.dll \
  bin/Release/net48/System.Memory.dll \
  bin/Release/net48/System.Numerics.Vectors.dll \
  bin/Release/net48/System.Runtime.CompilerServices.Unsafe.dll \
  bin/Release/net48/System.Text.Encodings.Web.dll \
  bin/Release/net48/System.Text.Json.dll \
  bin/Release/net48/System.Threading.Tasks.Extensions.dll \
  bin/Release/net48/System.ValueTuple.dll

# 3. 把命令库复制到发布目录（可选，exe 自身能生成）
copy cmdlib.json publish\cmdlib.json
```

### 源码结构

```
NetCmdQuery/
├── Form1.cs                 主界面、筛选/收藏/详情/翻译按钮
├── Program.cs               入口、DPI 感知
├── Translator.cs            离线翻译引擎（词典 + 句式规则）
├── build_resources.py       从 JSON/TSV 生成压缩嵌入资源
├── NetCmdQuery.csproj       项目配置、嵌入资源、NuGet 依赖
├── cisco_dict.tsv           离线翻译词典源（文本，可编辑）
├── cmdlib.json              运行时命令库（可编辑）
├── cmdlib.template.dat      压缩内置命令模板（构建生成，不入库）
├── cisco_dict.dat           压缩离线词典（构建生成，不入库）
└── publish/                 发布产物（单 exe + 命令库）
```

## 许可

本项目使用 [MIT License](LICENSE) 开源。命令数据来源于厂商公开文档，相关商标与版权归原权利人所有。

## 致谢

感谢各厂商公开的命令参考文档，让离线速查工具成为可能。
