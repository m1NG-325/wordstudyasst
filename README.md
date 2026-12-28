# 词学助手 · Windows 电脑版

在电脑微信里练习词汇时，词学助手可以帮你做选词、搭配、填空和听力题。无需注册，练习记录保存在自己的电脑上。

## 下载安装

打开 [下载页面](https://github.com/m1NG-325/wordstudyasst/releases)，在 **Assets（附件）** 里下载名字带 **Portable** 的 ZIP 文件。首次使用请不要下载 Source code（源码）。如果页面还没有安装包，请等首个版本发布。

适用于 Windows 10 / 11 的 64 位 Intel 或 AMD 电脑。建议有 8 GB 以上内存，预留 5 GB 磁盘空间。没有独立显卡也可以使用，速度会因电脑配置而异。

## 第一次使用

1. **解压并打开**　右键点击下载的 ZIP 文件，选择“全部解压”。打开解压后的文件夹，双击 **WordStudyDesktop.exe**。不要单独移出这个文件。
2. **下载语言模型**　点击“模型设置” → “下载语言模型”，约 2.1 GB。下载失败时，可以试试“语言模型备用站”。这一步通常只需做一次。
3. **开始练习**　在电脑微信中打开词达人，进入具体题目。回到词学助手，选中对应的微信窗口，点击“开始答题”。

按 **Esc** 可以随时暂停。遇到安全验证时，请自己完成验证。如果微信回到任务首页，重新进入刚才的练习即可继续。

## 听力怎么设置？

默认优先免播放识别。想在匹配不到答案时使用音频，请在“模型设置”里下载听力模型（约 41 MB），再选择一种模式。

- **静默听力**　将 Windows 总音量静音，保留微信小程序的音量。只把微信静音会导致助手听不到声音。
- **播放录音备用**　允许正常播放声音。识别时请尽量避免其他程序同时播放音乐或视频。

## 常见问题

- **找不到微信窗口？** 保持练习窗口打开，不要最小化，再点击“刷新”。
- **模型下载失败？** 除了使用备用站，也可以手动下载[语言模型](https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/main/qwen2.5-3b-instruct-q4_k_m.gguf?download=true)或[听力模型](https://alphacephei.com/vosk/models/vosk-model-small-en-us-0.15.zip)，然后点击“导入模型”。听力模型的 ZIP 不用解压。
- **答题暂停了？** 先查看提示，确认当前题目和上次提交结果，再继续。识别可能出错，请以练习页面的反馈为准。

仅在课程和平台允许的个人练习中使用。软件会读取练习窗口和本机小程序中的题目信息，开启听力备用时可能采集微信或电脑播放的声音。记录、截图和诊断保存在本机，分享前请检查个人信息。

<details>
<summary>开发者选读 · 从源码运行和测试</summary>

## 从源码运行

需要 Windows 11 x64、.NET 10 SDK 和 Python 3.12 x64。在项目根目录打开 PowerShell。

~~~powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
$env:WORDSTUDY_PYTHON = (Resolve-Path .\.venv\Scripts\python.exe).Path
dotnet build -c Release
~~~

将 [llama.cpp](https://github.com/ggml-org/llama.cpp/releases) 的 Windows x64 版本解压到 bin\Release\net10.0-windows\llama，确保其中包含 llama-server.exe 和所需的动态库。然后在同一个 PowerShell 窗口运行以下命令。

~~~powershell
.\bin\Release\net10.0-windows\WordStudyDesktop.exe
~~~

在设置中下载或导入语言模型和听力模型。模型、推理运行库及私人题库不随源码提供。重新打开终端后，请先重新设置 WORDSTUDY_PYTHON。

## 测试

~~~powershell
.\.venv\Scripts\python.exe -m unittest test_silent_audio test_process_audio
.\bin\Release\net10.0-windows\WordStudyDesktop.exe --answer-retry-probe retry.json
.\bin\Release\net10.0-windows\WordStudyDesktop.exe --listening-recovery-probe listening.json
~~~

</details>

## 许可证

本项目源码采用 [GPL-3.0](LICENSE)。第三方依赖和模型遵循各自许可证。
