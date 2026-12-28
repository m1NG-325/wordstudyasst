# 词学助手 · WordStudyAsst

Windows 电脑版 1.0.0，适用于电脑微信中的词达人自学练习。无需登录词学助手。

## 功能

- 识别练习窗口中的题目，支持词义选择、搭配、填词和听力。
- 听力优先免播放匹配。开启静默听力或播放备用后，软件启动时在后台预热本地语音模型。
- 遇到安全验证时等待本人完成。返回任务首页时，请进入正在练习的题目，助手确认页面后会继续。
- 本地保存练习记录，可导出诊断。按 Esc 可暂停。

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

## 使用

在电脑微信中打开自学练习，进入题目后在助手内选择目标窗口并点击“开始答题”。静默听力需要先将 Windows 总输出静音，保留微信小程序音量。普通播放备用可能发声。答案不确定时请自行核对。

## 数据和隐私

程序读取所选窗口文字和图像，尝试从本机微信小程序存储匹配当前听力题。启用音频备用时可能采集微信进程音频或系统输出。记录、截图和诊断保存在 %LOCALAPPDATA%\WordStudyDesktop，分享前请检查并脱敏。公告、更新检查和模型下载需要联网。

仅在允许使用辅助工具的个人练习中使用。请遵守课程要求和平台规则。

## 测试

~~~powershell
.\.venv\Scripts\python.exe -m unittest test_silent_audio test_process_audio
.\bin\Release\net10.0-windows\WordStudyDesktop.exe --answer-retry-probe retry.json
.\bin\Release\net10.0-windows\WordStudyDesktop.exe --listening-recovery-probe listening.json
~~~

## 许可证

本项目源码采用 [GPL-3.0](LICENSE)。第三方依赖和模型遵循各自许可证。
