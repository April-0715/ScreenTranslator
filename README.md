# 屏译 · ScreenTranslator

Windows 托盘工具。框选一块屏幕区域，持续识别横排英文和日文，在可拖动的玻璃小窗中显示简体中文译文。模型就绪后可离线使用。

## 使用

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
| 译文显示 | 10–24 pt 字号，左对齐或居中，可切换置顶 |
| 智能排版 | 清理汉字与中文标点间的多余空格，在长段落的句末分行。关闭后可查看原始译文 |
| 采样速度 | 均衡为默认，省电将采样间隔加倍，流畅将目标间隔缩短至 120 ms。实际频率取决于 OCR 耗时 |
| 局部折射 | 鼠标与按钮或窗口上沿交互时，短暂采样控件背后的桌面，模拟玻璃边缘弯折。关闭后停用这类额外采样 |
| 减少动效 | 停用按钮回弹、开关拉伸、跟随光效和动态折射 |

界面参考 [Lens](https://ruiqichenbiec.github.io/design-systems/lens/lens-showcase.html)，使用 WinForms、Windows 桌面合成器和局部像素变形。静止时没有持续运行的动画循环。玻璃效果取决于系统版本、透明效果和高对比度设置。

折射采样可能位于翻译选区之外，每次最多 64,000 像素，同一控件连续采样间隔至少 64 毫秒。采样只用于本地绘制，独立于 OCR 和翻译，不写入磁盘。在系统无法排除自身窗口时自动跳过折射。

## 工作方式

- 框选后立即识别。后台复用截图和 OCR 输入缓冲区。均衡模式下，正常采样间隔为 180 ms。静止画面降至约 300 ms 一次，背景持续变化且文字重复时降至约 360 ms 一次。推理繁忙时直接采样下一张最新画面。
- PP-OCRv5 使用 CPU。通过画面差分跳过静止帧，字幕消失时再确认一次。原文变化时取消旧翻译，保留上一条译文直到新结果就绪。
- 首次遇到文字时启动本机 PLaMo，冷启动可能需要数秒。最近 64 条不同原文的译文仅在内存中缓存，命中后直接显示。程序不会把截图或译文写入历史文件。
- 一次监控一个区域，按横排处理，每条原文独立翻译。小字、复杂背景下可缩小框选区域，尽量只包含需要翻译的文字。

## 从源码构建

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
dotnet publish -c Release -r win-x64 --self-contained true -o bin/publish
~~~

构建会自动复制 OCR 文件。再从下表下载 PLaMo 和 llama.cpp，按以下目录放置，最后运行 bin/publish/ScreenTranslator.exe。

~~~text
bin/publish/
├── ScreenTranslator.exe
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

可在项目根目录创建 paths.local.json，构建时自动复制到输出目录。也可直接在 exe 旁创建该文件。相对路径从 exe 所在目录解析。

~~~json
{
  "Model": "D:/models/plamo-3-translate-0.8b-Q4_K_M.gguf",
  "Server": "D:/tools/llama.cpp/llama-server.exe"
}
~~~

程序按需启动独立的 llama-server，使用 127.0.0.1:8081、4096 token 上下文和 zh-hans 目标语言。内置 Web 界面已关闭。若 8081 已占用，程序会暂停并提示，释放端口后点击“重试”。其他端口上的服务可独立运行。
