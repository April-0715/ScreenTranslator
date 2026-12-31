# 屏译 · ScreenTranslator

Windows 托盘工具。框选一块屏幕区域，持续识别横排英文和日文，在可拖动的玻璃小窗中显示简体中文译文。模型就绪后可离线使用。

## 使用

便携包只有 `ScreenTranslator.exe` 和 `Download.cmd`。首次使用请把它们放在同一个可写目录中，先双击 **Download.cmd**，等到显示 **Ready** 后再启动程序。无需另装 .NET。模型和运行库会保存在同级的 `models` 和 `llama.cpp` 目录，之后可以离线使用。移动时请连同这两个目录一起移动。

脚本在 PATH 中找到 `nvidia-smi.exe` 时下载 CUDA 12.4 版，否则下载 CPU 版。也可以在空目录中运行 `.\Download.cmd cpu` 或 `.\Download.cmd cuda` 手动指定。脚本从 Hugging Face 和 GitHub 下载，Hugging Face 连接失败时尝试 hf-mirror.com，每个文件都校验 SHA-256。下载中断后可重新运行。安装完成后可删除 `downloads` 中的压缩包。更新前请退出屏译。

1. 启动 ScreenTranslator.exe，按默认热键 **Ctrl + Alt + S** 或双击托盘图标。
2. 拖动鼠标框选文字区域，松开后开始翻译。按 Esc 或右键取消框选。
3. **拖动边框移动选区，拖动圆点缩放**。鼠标移到边框上会显示四角和四边中点的八个控制点。调整时暂缓识别，松手后按新区域刷新，按 Esc 撤销。原本暂停的选区会保持暂停。
4. 拖动顶部空白区域移动小窗，拖动边缘调整大小。在译文上用 **Ctrl + 鼠标滚轮** 调整字号。小窗获得焦点后按 **Ctrl + C** 复制选中文字，未选中时复制全文。
5. 在小窗或托盘里暂停和继续。暂停时保留译文与已加载的模型。重选时按 Esc 或右键可回到此前的区域和暂停状态。
6. 关闭小窗或从托盘选择“停止监控”会释放模型并清空译文缓存。点击托盘菜单的“上次区域”可重新监控同一个矩形。退出程序后清除区域记录。

选区内部始终允许点击下方应用。监控时边框为实线，暂停时为虚线。点击小窗右上角的 **锁**，边框也允许点击穿透，再次点击即可解锁。左下角的 **选区标记** 可隐藏边框，隐藏期间继续按原范围监控。锁定和显示状态分别保存。

## 设置

点击译文窗口右上角的齿轮，或右键托盘图标选择 **设置**。偏好即时应用并保存在 `%LOCALAPPDATA%\ScreenTranslator\settings.json`，可一键恢复默认。

| 设置 | 操作 |
| --- | --- |
| 选区标记 | 切换显示，选择薄荷绿、紫罗兰或杏橙色 |
| 锁定选区 | 保留标记并禁止移动和缩放，也可以通过译文小窗和托盘菜单切换 |
| 框选热键 | 点击当前组合键，按 Ctrl 或 Alt 搭配字母、数字或 F1–F12，可加 Shift。Esc 取消，冲突时保留原组合 |
| 译文显示 | 默认 12 pt，可调范围 10–24 pt，左对齐或居中，可切换置顶 |
| 智能排版 | 清理汉字与中文标点间的多余空格，在长段落的句末分行。关闭后可查看原始译文 |
| 动态术语表 | 默认关闭。开启后使用内置词条或同目录的自定义词表 |
| 上下文记忆 | 默认关闭。开启或关闭都会清空上下文缓存。监控中切换会重新翻译当前选区 |
| 采样速度 | 均衡为默认，省电将采样间隔加倍，流畅将目标间隔缩短至 120 ms。实际频率取决于 OCR 耗时 |

译文小窗、设置、托盘菜单和提示框使用深色磨砂玻璃、白色文字和薄荷绿控件。按钮和开关即时切换状态，无过渡动画。磨砂背景由 Windows 桌面合成器绘制，程序只为 OCR 截取选区画面。磨砂效果受系统版本、透明效果和高对比度设置影响。

## 工作方式

- 框选后立即识别。后台复用截图和 OCR 输入缓冲区。均衡模式下，正常采样间隔为 180 ms。静止画面降至约 300 ms 一次，背景持续变化且文字重复时降至约 360 ms 一次。推理繁忙时直接采样下一张最新画面。
- PP-OCRv5 使用 CPU。通过画面差分跳过静止帧，字幕消失时再确认一次。原文变化时取消旧翻译，保留上一条译文直到新结果就绪。
- 首次需要推理时启动本机 PLaMo，冷启动可能需要数秒。按原文、裁切状态和上下文缓存最近 64 条结果。程序不会把截图或译文写入历史文件。
- 一次监控一个区域，按横排处理。菜单、列表等默认分行翻译。结合对齐、间距、标点、英文断词和日语引号等线索判断是否合并续行。识别到字幕在上一帧基础上逐字增长时，省电、均衡、流畅三档分别暂缓 240、200、150 ms，新文字到来时取消旧请求。完整短句立即处理。
- 启用上下文记忆后，短句中的代词、问答等可参考最近两句原文，让模型根据语境选择中文表达。多行列表、语言切换、超过 12 秒未更新上下文、重选区域或重新开始监控时清空历史。场景和句子关系由启发式规则判断，可能误判。
- 左右裁切的残句用省略号标记，被切开的英文单词保留可见片段。纯数字、独立网址和快捷键等直接显示。若译文丢失关键数字或快捷键、异常重复、过长或为空，该行回退到原文。裁切识别会受背景和留白影响。

### 自定义术语

开启动态术语表后，默认使用内置词条。可在程序旁新建 `glossary.json` 替换内置词表，用 UTF-8 JSON 对象保存原文和译文，例如 `{ "Load Game": "读取存档", "Inventory": "物品栏" }`。暂停再继续或重新框选即可重新加载。词条不区分英文大小写，每项原文和译文各限 80 个字符。完整匹配时直接使用译文，句内最多传入 8 个匹配词条供模型参考。多义词建议用完整短语，避免在其他场景误用。

### 验证

运行 `dotnet run -c Release --project tests` 检查分行、历史、取消和译文校验。配好本地模型且 8081 端口空闲时，运行 `dotnet run -c Release --project tests -- --live` 追加真实模型和合成截图 OCR 测试。测试不读取桌面内容。

## 发布版本

发布目录以版本号结尾，程序名固定为 `ScreenTranslator.exe`。下表按本地发布顺序整理。本地 v1.0.0 对应 GitHub v0.1.0 的源码。GitHub 的 v1.1.0 和 v1.2.0 为历史源码重新构建的轻量版，需要安装 .NET 10 桌面运行时。

| 目录 | 主要变化 |
| --- | --- |
| `ScreenTranslator-v1.0.0` | 磨砂界面、选区编辑和锁定 |
| `ScreenTranslator-12pt-v1.1.0` | 默认 12 pt、去黑边、分行和裁切处理 |
| `ScreenTranslator-Smart-v1.2.0` | 上下文记忆、术语表、译文校验 |
| `ScreenTranslator-Portable-v1.3.0` | 术语表和上下文独立开关、白底托盘图标、单文件与下载脚本 |
| `ScreenTranslator-Portable-v1.3.1` | 明示开关清空上下文缓存，修复日文词中换行、边缘误判和译文遇换行被截断 |

## 从源码构建

发布新版本前更新 `ScreenTranslator.csproj` 的 `Version`，或在构建命令中传入 `-p:Version=1.3.2`。默认输出到仓库同级的 `release` 目录下，目录后缀与程序版本由同一个值生成。同版本重复发布会更新原目录。

使用 .NET 10 SDK 在仓库根目录运行 `dotnet publish -c Release -r win-x64 -p:Portable=true` 可生成上面的双文件便携包。请使用独立的空输出目录，避免混入旧版文件。便携包不会包含本机的 `paths.local.json`。安装模型后，可在 8081 空闲时运行 `.\ScreenTranslator.exe --check | Out-Host`，加载 OCR 并用固定短句测试翻译，退出码 0 表示成功。

### 常规多文件构建

准备 Windows x64 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10)。在仓库根目录运行以下 PowerShell 命令，下载官方 OCR 权重和配置。两个目录里的文件同名，识别字典包含在 rec/inference.yml 中。

~~~powershell
foreach ($kind in 'det', 'rec') {
    $dir = "models/ocr/$kind"
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    foreach ($file in 'inference.onnx', 'inference.yml') {
        curl.exe -fL --retry 3 "https://huggingface.co/PaddlePaddle/PP-OCRv5_mobile_${kind}_onnx/resolve/main/$file" -o "$dir/$file"
        if ($LASTEXITCODE -ne 0) { throw "下载失败 $dir/$file" }
    }
}
dotnet publish -c Release -r win-x64 --self-contained true
~~~

构建会自动复制 OCR 文件。再从下表下载 PLaMo 和 llama.cpp，按以下目录放置，最后运行 ../release/ScreenTranslator-v1.3.1/ScreenTranslator.exe。

~~~text
../release/ScreenTranslator-v1.3.1/
├── ScreenTranslator.exe
├── glossary.json
├── llama.cpp/
│   ├── llama-server.exe
│   └── 同版本运行库及 DLL
└── models/
    ├── plamo-3-translate-0.8b-Q4_K_M.gguf
    └── ocr/
        ├── det/
        │   ├── inference.onnx
        │   └── inference.yml
        └── rec/
            ├── inference.onnx
            └── inference.yml
~~~

## 模型与运行时来源

仓库只包含源码和说明。使用模型前请查看各自的许可条款。

| 用途 | 官方下载 | 文件或版本 |
| --- | --- | --- |
| 文字检测 | [PP-OCRv5 Mobile Det](https://huggingface.co/PaddlePaddle/PP-OCRv5_mobile_det_onnx/tree/main) | inference.onnx、inference.yml |
| 文字识别 | [PP-OCRv5 Mobile Rec](https://huggingface.co/PaddlePaddle/PP-OCRv5_mobile_rec_onnx/tree/main) | inference.onnx、inference.yml |
| 简中翻译 | [Preferred Networks PLaMo 3 Translate 0.8B](https://huggingface.co/pfnet/plamo-3-translate-0.8b-GGUF/blob/main/plamo-3-translate-0.8b-Q4_K_M.gguf) | plamo-3-translate-0.8b-Q4_K_M.gguf，573126848 字节 |
| 翻译服务 | [llama.cpp b13743](https://github.com/ggml-org/llama.cpp/releases/tag/b13743) | 实测 Windows x64 CUDA 12.4 版，配套 cudart 解压到同一目录 |
| OCR 运行时 | [Microsoft.ML.OnnxRuntime](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime/1.23.2) | NuGet 自动还原 |

PLaMo 文件 SHA-256 为 `70891ec70dc7ab4205745a38307867c2881b99239f20327927633abfe4bc9ec6`。程序会检查该版本的文件大小。

## 复用已有模型和服务程序

本地开发可在项目根目录创建 paths.local.json，常规构建时自动复制到输出目录。此文件由 Git 忽略，便携构建不会复制它。也可直接在 exe 旁创建该文件。相对路径从 exe 所在目录解析。

~~~json
{
  "Model": "D:/models/plamo-3-translate-0.8b-Q4_K_M.gguf",
  "Server": "D:/tools/llama.cpp/llama-server.exe"
}
~~~

程序按需启动独立的 llama-server，使用 127.0.0.1:8081、4096 token 上下文和 zh-hans 目标语言。内置 Web 界面已关闭。若 8081 已占用，程序会暂停并提示，释放端口后点击“重试”。其他端口上的服务可独立运行。
