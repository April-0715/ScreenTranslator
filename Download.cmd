@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" || exit /b 1
set "hf=https://huggingface.co"
set "release=https://github.com/ggml-org/llama.cpp/releases/download/b13743"
set "model=plamo-3-translate-0.8b-Q4_K_M.gguf"
set "mode=cpu"
where nvidia-smi.exe >nul 2>&1 && set "mode=cuda"
if /i "%~1"=="cpu" set "mode=cpu"
if /i "%~1"=="cuda" set "mode=cuda"
echo ScreenTranslator - Windows x64 - %mode%
echo Models: PaddlePaddle PP-OCRv5 and pfnet PLaMo 3 Translate 0.8B
echo https://huggingface.co/pfnet/plamo-3-translate-0.8b-GGUF
for %%D in (models\ocr\det models\ocr\rec downloads llama.cpp) do if not exist "%%D\" mkdir "%%D" || goto failed

call :fetch models\ocr\det\inference.onnx "%hf%/PaddlePaddle/PP-OCRv5_mobile_det_onnx/resolve/main/inference.onnx" A431985659DC921974177A95ADCFBB90FD9E51989A5E04D70D0B75F597B6E61D || goto failed
call :fetch models\ocr\det\inference.yml "%hf%/PaddlePaddle/PP-OCRv5_mobile_det_onnx/resolve/main/inference.yml" 98069072E1B6B37D727FD9D9F11725FAA46D6EA0DE012F2ED26CAEA011C37699 || goto failed
call :fetch models\ocr\rec\inference.onnx "%hf%/PaddlePaddle/PP-OCRv5_mobile_rec_onnx/resolve/main/inference.onnx" DA72DC72CA4DC220DF0DFDE68C1DEDC31C58D3E76A25871122E5056227D50092 || goto failed
call :fetch models\ocr\rec\inference.yml "%hf%/PaddlePaddle/PP-OCRv5_mobile_rec_onnx/resolve/main/inference.yml" 5DFEB2777F6D0DB8177D8128A8ACFCF6E6276DC4AC73EA3BF0DC06D6A5E85D8E || goto failed
call :fetch models\%model% "%hf%/pfnet/plamo-3-translate-0.8b-GGUF/resolve/main/%model%" 70891EC70DC7AB4205745A38307867C2881B99239F20327927633ABFE4BC9EC6 || goto failed
if "%mode%"=="cpu" goto cpu
set "runtime=llama-b13743-bin-win-cuda-12.4-x64.zip"
set "cuda=cudart-llama-bin-win-cuda-12.4-x64.zip"
call :fetch downloads\%runtime% "%release%/%runtime%" 11530FCF1CED1C991FA627B16AB8610B7F0EA3397DE97006119A53535F707716 || goto failed
call :fetch downloads\%cuda% "%release%/%cuda%" 8C79A9B226DE4B3CACFD1F83D24F962D0773BE79F1E7B75C6AF4DED7E32AE1D6 || goto failed
tar.exe -xf "downloads\%cuda%" -C llama.cpp || goto failed
goto unpack
:cpu
set "runtime=llama-b13743-bin-win-cpu-x64.zip"
call :fetch downloads\%runtime% "%release%/%runtime%" D354478FFD7E390A97D56469E6D039CB6A3F83FEE4152F612CD6C8AFB0F153CB || goto failed
:unpack
tar.exe -xf "downloads\%runtime%" -C llama.cpp || goto failed
if not exist "llama.cpp\llama-server.exe" goto failed
echo Ready. Start ScreenTranslator.exe. You can now remove the downloads folder.
popd
if /i not "%~2"=="quiet" pause
exit /b 0

:fetch
set "target=%~1"
set "url=%~2"
set "digest=%~3"
echo Checking %target%
call :verify "%target%" && exit /b 0
call :verify "%target%.part" && goto install
call :transfer
if not errorlevel 1 goto install
if not "%url:~0,22%"=="https://huggingface.co" exit /b 1
set "url=%url:https://huggingface.co=https://hf-mirror.com%"
echo Retrying via hf-mirror.com with the same SHA-256 check.
call :transfer || exit /b 1
:install
move /y "%target%.part" "%target%" >nul || exit /b 1
exit /b 0

:transfer
curl.exe -fL --retry 2 --connect-timeout 15 --speed-limit 1024 --speed-time 45 -C - -o "%target%.part" "%url%"
if not errorlevel 1 call :verify "%target%.part"
if not errorlevel 1 exit /b 0
if not exist "%target%.part" exit /b 1
echo Retrying without resume ...
curl.exe -fL --retry 1 --connect-timeout 15 --speed-limit 1024 --speed-time 45 -o "%target%.part" "%url%" || exit /b 1
call :verify "%target%.part"
exit /b %errorlevel%

:verify
if not exist "%~1" exit /b 1
set "candidate=%~1"
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $s=[IO.File]::OpenRead((Join-Path $pwd $env:candidate)); try { $sha=[Security.Cryptography.SHA256]::Create(); if ([BitConverter]::ToString($sha.ComputeHash($s)).Replace('-','') -ne $env:digest) {exit 1} } finally { $s.Dispose() }"
exit /b %errorlevel%

:failed
echo Setup failed. Check your connection, disk space and file hashes. Close ScreenTranslator before retrying.
popd
if /i not "%~2"=="quiet" pause
exit /b 1
