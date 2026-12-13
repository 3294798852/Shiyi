# 拾译

Windows 托盘翻译工具。可以翻译选中文字、剪贴板和截图，也支持文件翻译、录音转写和朗读。默认调用免密 MyMemory 翻译，图片识别和语音使用本机 Windows 语言包。

**[下载 Windows x64 便携版（0.1.7 ZIP）](https://github.com/3294798852/Shiyi/releases/download/v0.1.7/Shiyi-0.1.7-win-x64.zip)** · [全部版本](https://github.com/3294798852/Shiyi/releases)

右键 ZIP 选择「全部解压」，双击解压目录中的 `Shiyi.exe`，同目录保留 `Shiyi.exe.config`。在左栏输入一句话并按 Ctrl+Enter 即可翻译。已在 Windows 11 x64 实测，依赖系统的 .NET Framework 4.8。Windows 10 22H2 x64 为兼容目标，待实机验收。

![拾译的原文与译文双栏对照](docs/界面/0.1.7-段落对照.png)

## 日常使用

拾译运行时，全局快捷键在其他应用中生效。下表列出初始组合。右键托盘图标可查看本机当前按键，悬停图标即可看到选区快捷键。

| 操作 | 使用方法 |
| --- | --- |
| 输入或粘贴文本 | 打开窗口，在左栏输入或粘贴，按 Ctrl+Enter。右栏显示译文，可复制或朗读 |
| 翻译选区 | 在来源应用选中文字，按 Ctrl+Alt+S。优先从辅助功能接口取选区；只支持复制的程序会临时复制并还原剪贴板 |
| 翻译剪贴板 | 按 Ctrl+Alt+V，或点原文栏下方的「粘贴」。支持文字、位图和已复制的文件 |
| 截图翻译 | 点原文栏下方的「截图」或按 Ctrl+Alt+A。拾译会先隐藏窗口，再让你框选区域。按 Esc 可取消。图片文件也可打开、拖入或直接粘贴到原文栏 |
| 重新打开窗口 | 按本机的打开快捷键（初始为 Ctrl+Alt+T）、左键单击托盘图标、右键选「打开拾译」，或再次启动程序。双击也可打开 |
| 收起与退出 | 关闭窗口、最小化或空闲时按 Esc 可收起。托盘菜单「退出拾译」或窗口内 Ctrl+Q 完全退出。用 `Shiyi.exe --tray` 启动可直接驻留托盘 |
| 文件翻译 | 点原文栏下方的「文件」或按 Ctrl+O，选择 TXT、SRT 或 DOCX，再指定译文路径。可在处理中取消 |
| 语音翻译 | 点「录音」，说完点「结束录音」开始识别和翻译。点「取消」或按 Esc 可放弃本次录音。也可打开 WAV 文件，在设置中选择译后自动朗读 |
| 朗读与停止 | 点原文或译文左下角的「朗读」，空白时会提示如何开始。有文字时按钮变为「停止朗读」。再点一次、点「取消」或按 Esc 都可停止。语音翻译后的自动朗读用译文栏的按钮停止 |

源语言默认自动识别。「中英互译」把中文译为英语，把英语及其他语言译为简体中文。直接选择目标语种即可改变方向。「互换」交换语言，有译文时同时交换两栏文本。短词、专名或中日共用汉字可手动指定源语言。

右键托盘图标选「查看快捷键」，或进入「设置 → 快捷键」。其他软件已占用某个组合时，拾译会注册一个空闲组合并保存，尽量保留原字母。例如 Ctrl+Alt+S 已被占用时，先尝试 Ctrl+Alt+Shift+S。可修改各项按键，留空可停用。窗口内 Esc 可取消正在执行的任务。

在同一页勾选「登录 Windows 时在托盘启动拾译」后点「保存」，下次登录即可自动驻留。手动完全退出会立即释放快捷键，再次打开拾译即可恢复。

若已有设置或文件对话框在等待输入，再次唤起拾译会带回该对话框。完成或关闭后即可继续操作原来的翻译窗口。

朗读中可以直接编辑原文、开始另一项翻译或收起窗口，当前朗读会停止。在设置中下载模型或清理存储时，点「取消操作」或按 Esc 可中止。

## 术语、上下文与文档

在「设置 → 术语」逐行填写两个语种和对应词语，例如 `en / sensor / zh-CN / 传感器`。两个方向均生效。整条命中直接使用词条。MyMemory 和 LibreTranslate 保留命中的指定译法并翻译其余片段；LLM 和自定义 JSON 会收到整句与匹配词条。

LLM、本机 Ollama 和自定义 JSON 支持「衔接上下文」。开启后发送同一语言方向最近三次成功翻译，每栏每次最多取末尾 800 个 UTF-16 代码单元。「清空前文」开启新会话。每份文件有自己的会话，正文、录音、图片与会话历史默认不落盘。

TXT、SRT 读取 UTF-8 或带 BOM 的 Unicode 文本，输出 UTF-8。保留换行方式和末尾换行。SRT 保留序号及时间轴。DOCX 翻译正文、表格、页眉页脚和脚注尾注中的文字，同一连续段落文字使用首个文字片段的字符样式；段内颜色或强调若横跨多个片段可能合并。超链接与域分开处理，内嵌图片保留。另存完成前可随时取消，原件始终保留。

## 配置服务

点主窗口右上角的「设置」，可从左栏切换翻译、图像与语音、术语、快捷键、存储与模型。Ctrl+Tab 切换到下一类，Ctrl+Shift+Tab 返回上一类。长表单可以滚动，右下角的「保存」应用表单修改，「关闭」放弃尚未保存的填写内容。配置本机引擎时可点「浏览」选择程序、模型或语言数据目录。

在「设置 → 翻译」选择后端。接口地址应包含具体操作路径。外部服务接收你主动提交的相应内容。MyMemory 有共享额度，适合短文本；高频或大文件可选择自己的服务。匿名额度和请求上限由服务方公布。[MyMemory 说明](https://mymemory.translated.net/doc/usagelimits.php)

| 翻译服务 | 配置及请求 |
| --- | --- |
| MyMemory | 开箱可用。应用在本地判定语种，按每次 500 个 UTF-8 字节的限制拆分 |
| LibreTranslate | 填完整 `/translate` 地址和可选 API Key，支持自托管。提交 `q/source/target/format`，读取 `translatedText` |
| 自定义翻译 API | 向指定地址 POST UTF-8 JSON，字段为 `text`、`source`、`target`、`terms` 和 `context`。`terms` 是原词到译法的对象，`context` 是含 `source/translation` 的历史数组，返回 `{"translation":"译文"}` |
| 兼容 Chat Completions 的模型 | 填完整接口、模型名称和可选 Bearer 密钥。发送 `model/messages/stream=false`，读取 `choices[0].message.content`。内置翻译指令可查看，可添加领域、语气等补充要求 |
| 本机 Ollama | 安装 Windows 版 Ollama，在「存储与模型」填写模型标签，点击「下载模型」。首次需要联网，已有权重可离线推理。选择「Ollama · 本机模型」并保存；程序使用自己的服务端口与模型目录。[Ollama](https://ollama.com/download/windows) |

「设置 → 图像与语音」分别选择 OCR、转写和朗读引擎。「查看已装语言能力」显示本机可用的识别器和声音。需要额外语种时可安装 Windows 语言包、Tesseract traineddata 或更换多语言模型。翻译下拉框可在设置里添加语言代码，例如 sv 或 fi。

| 图像或语音能力 | 配置及请求 |
| --- | --- |
| Windows OCR、语音识别、朗读 | 默认本地执行。OCR 语言 `auto` 跟随指定源语言或系统 OCR 配置。口语语言留空时，系统识别器使用指定源语言或系统语言。朗读按译文语言选择已安装声音 |
| 本机 Tesseract | 指定 `tesseract.exe`，填写可选 tessdata 目录和语言组合，例如 `chi_sim+eng`。程序按次调用并释放。[Tesseract](https://github.com/tesseract-ocr/tesseract) |
| 本机 whisper.cpp | 指定 `whisper-cli.exe` 和实际模型文件。默认可让多语言模型判定口语语种；音频建议使用 16 kHz 单声道 PCM WAV。[whisper.cpp](https://github.com/ggml-org/whisper.cpp) |
| 自定义 OCR 与转写 | 完整地址接收 `multipart/form-data`，图像或 WAV 使用 `file` 字段，指定语种时传 `language`；转写传 `model`。返回 `{"text":"识别内容"}` |
| 自定义朗读 | 向完整语音合成地址 POST `model/input/voice/response_format`，其中 `response_format` 为 `wav`。返回 RIFF/WAV 音频 |
| Azure Speech | 填区域和 Speech 资源密钥，可使用 Azure 免费 F0 资源。短音频识别每次最多 60 秒，录音生成 16 kHz 单声道 PCM WAV；朗读自动按语言查询区域声音。[短音频识别](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/rest-speech-to-text-short) · [语音配额](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/speech-services-quotas-and-limits) |

外部服务的模型和语言资源由对应服务管理。拾译专用 Ollama 模型启用 60 秒空闲卸载；收起或退出时关闭整棵专用进程树。Tesseract 和 whisper.cpp 完成任务或取消后退出。远端模型、外部常驻服务和原有模型文件由它们的所有者管理。

## 数据与故障定位

默认目录为 `%LOCALAPPDATA%\Shiyi`。`settings.json` 存放语言、术语及配置，密钥使用当前 Windows 用户的 DPAPI 加密。`models` 为拾译托管的权重，`work` 为本次任务临时文件。「存储与模型」显示容量，支持删除选定的托管模型、清理临时文件和下载残片。文件导出在目标目录暂存，成功后原子提交；应用下次启动时可回收异常退出留下的暂存文件。

`Shiyi.exe --data-dir "D:\ShiyiData"` 可选择独立配置和模型目录。同一数据目录只运行一个实例。`hotkeys-status.txt` 记录当前注册结果、改用的组合和系统错误码。使用 `--diagnostics` 启动时，`last-hotkey.txt` 记录最近一次按键及处理阶段，`last-selection.txt` 记录复制型选区的剪贴板序号和恢复状态。主程序异常时保留最近一份 `last-error.txt`，记录阶段、异常类型和调用栈。

## 开发与验收

开发需要 .NET SDK、.NET Framework 4.8 Developer Pack 和 Windows 10/11 SDK。项目已配置 22621 或 26100 的 Windows 元数据，其他 SDK 可通过 MSBuild 属性 `WindowsMetadata` 指定 `Windows.winmd` 的完整路径。

`.\build.ps1` 生成发行目录，`.\build.ps1 -Check` 同时运行可离线复现的功能和协议回归。可选的真实网络、模型与桌面验收见工程记录。项目工作顺序和阶段证据保存在 [产品与架构](docs/产品与架构.md) 与 [开发与验收](docs/开发与验收.md)。

`.\build.ps1 -Check -Package` 在离线回归通过后将 Windows x64 便携 ZIP 写入 `dist`。可从该命令输出的压缩包解压启动并验收发行版。
