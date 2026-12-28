# 屏译 · ScreenTranslator

Windows 托盘工具。框选一块屏幕区域，持续识别横排英文和日文，在可拖动的置顶窗口显示简体中文译文。模型就绪后可离线使用。

## 使用

1. 启动 ScreenTranslator.exe，按 **Ctrl + Alt + S** 或双击托盘图标。
2. 拖动鼠标框选文字区域，松开后开始翻译。按 Esc 或右键取消框选。
3. 在小窗中选中译文可复制，点击“暂停”保留当前译文，点击“继续”恢复识别。点击“重选区域”更换监控范围。
4. 关闭小窗或从托盘选择“停止监控”可释放模型。托盘菜单中的“退出”会关闭程序。

程序每 250 ms 采样一次。画面变化时用 ONNX Runtime 在 CPU 上运行 PP-OCRv5，识别文字变化后才发送到本机 PLaMo。首次翻译会启动 llama-server 并加载模型，请预留启动时间。当前一次监控一个区域，每次独立翻译，适合横排界面和字幕。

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

程序按需启动独立的 llama-server，使用 127.0.0.1:8081、4096 token 上下文和 zh-hans 目标语言。启动前请确保 8081 空闲。其他端口上的服务可独立运行。
