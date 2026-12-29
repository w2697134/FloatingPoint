# 浮点 · Windows 桌面助手

[下载 2.3.2 便携 ZIP](https://github.com/w2697134/FloatingPoint/releases/download/desktop-v2.3.2/FloatingPoint-Desktop-2.3.2-win-x64.zip) · [校验值](https://github.com/w2697134/FloatingPoint/releases/download/desktop-v2.3.2/SHA256SUMS.txt) · [交给外部 Agent 的安装说明](AGENTS.md)

保留桌面浮点的普通 AI 聊天、图片问答、Markdown 和公式、样例验证、截图、系统录音、模拟打字和自定义快捷键。没有内置 Agent、转写引擎、模型权重或账号。

## 第一次使用

1. 在 Windows x64 上完整解压 ZIP，保留 native 目录，退出旧版再打开浮点.exe。需 .NET Framework 4.8。程序未签名，启动会请求管理员权限。只在可信环境中使用。程序可能在本机编译、运行模型生成的代码。
2. 首次打开会检测本机 Ollama、LM Studio 和已下载的模型。未运行的服务可选对应协议后点「获取模型」。本地模型报告的文本、识图、思考能力会显示在首选模型下方，未报告时可手动测试。已有可用配置的用户跳过首次设置。
3. 选实际使用的服务，核对地址，点「获取模型」。也可以手填 ID，搜索、多选，再选首选模型。点「测试并保存」。需要看图时再点「测试识图」。云端测试可能计费。
4. 点「测试并保存」一次，之后从聊天框切换「本地 / 云端」。两个入口分别记住上一次手动选择的模型。未配置的一类会打开对应的设置页，取消不切换。切换会保留原会话和草稿，不转发历史。右键浮点 → 其他 → 模型管理，可管理多个供应商和模型，单独设定下次启动默认值。

## 模型加载和卸载

按连接地址区分本机回环和远程接口。使用本机代理访问云端时勾选「本机代理转发至云端」。Ollama 的 :cloud、-cloud 以及模型列表中标有 remote_host 或 remote_model 的别名按云端处理。默认本机端口会先核对服务响应；原本地模型变成远端别名时，程序停止发送，需重新获取模型确认。程序不会把本地请求自动改投其他服务。

| 使用场景 | 选择 | 地址与驻留 |
| --- | --- | --- |
| 本机 Ollama | Ollama | http://127.0.0.1:11434/api · 自启服务、按需加载，空闲 10 分钟卸载模型 |
| 本机 LM Studio | LM Studio | http://127.0.0.1:1234/v1 · 开启 JIT，浮点尝试通过签名有效的 lms.exe 启动服务并请求 600 秒 TTL |
| 其他本地服务 | 对应原生或兼容协议 | 由服务端配置启动、加载和卸载 |
| 云端或网关 | 对应服务、Chat Completions、Responses、Anthropic 或 Gemini | 使用服务商提供的 HTTPS 基址和本人密钥，客户端不控制显存 |

已安装且签名可验证的默认本机服务，在点击获取模型、测试或发消息时按需启动。服务已开启则复用。非默认端口和其他服务请自行启动。空闲计时由后端执行，卸载模型不等于退出服务。LM Studio 需启用 JIT，手动加载或不支持 TTL 的版本请在服务端设置。应用不强杀服务，不自动下载模型。

[本地详细参考](src/reference/LOCAL.md) · [云端详细参考](src/reference/CLOUD.md)

首次没有预选供应商或指定模型。配置参考中的参数只作示例。模型管理和编辑页均可点「复制本地参考」或「复制云端参考」，将不含个人信息的内置说明发给外部助手。

## 2.3.2 聊天显示修复

- 消息、输入框、欢迎文字和等待状态均在同一个原生 WPF 窗口中绘制，去除 WebView2 和网页图像层。
- 逐字显示正文，完成后在原消息内排版。Markdown 使用 Markdig，公式使用 WpfMath。支持原文切换、代码复制、表格和测试详情。部分复杂公式或不支持的语法保留原文。
- 可单独运行渲染测试。在仓库根目录用 PowerShell 设置 `$env:FLOAT_RENDER_ONLY='1'`，运行 `./src/Build.ps1 -TestBuild` 和 `./tests/ProductTests.exe`。该测试使用临时目录与本机模拟服务，不读用户聊天记录。

## 2.3.1 兼容性修复

- 识别断流与长度上限，保留已收到的内容。未完成的代码不交给编译器，也不进入后续对话。
- 同一供应商的不同模型分别记录可用参数，避免一个模型影响其他模型。不会因一次关闭思考失败而丢弃后续开启请求。
- 读取连接配置失败后，重新保存前会保留原加密文件。启动默认模型与本地、云端快捷入口独立记录。

## 快捷键

右键 → 其他 → 快捷键可修改、禁用或恢复默认值。

| 默认按键 | 功能 |
| --- | --- |
| Ctrl + Alt + Y | 聊天 |
| Ctrl + Alt + J / K | 手动截图 / 居中框选 |
| Ctrl + Alt + V | 录音控制条 |
| Ctrl + Alt + P | 模拟打字 |

## 数据与兼容

桌面版设置、历史和录音位于 %LOCALAPPDATA%\WinHelper。已有的桌面版自定义连接继续可用。此前固定的 Qwen 和 Flash 入口已移除，按实际环境添加一次即可。旧预设会话可查看，重新选模型后再提问。2.0.0 安装版的数据目录独立，不会自动导入。请备份后升级。Windows 窗口捕获保护不能保证拦截所有录屏方式。

密钥由当前 Windows 用户加密保存。开启本机 Ollama 思考时，本地加密日志可记录返回的思考片段。代码验证会使用本机 Java、Python、C、C++ 工具链，资源限制不能替代安全隔离，不要用不可信内容触发执行。

## 构建

在 Windows x64 用 PowerShell 7 运行 ./Package.ps1。直接从 C# 源码构建，无需 npm。第三方声明见 src/lib 和 src/native。

## 致谢

本地与云端分别记忆、按接口地址分类的思路参考了 [HarperCA 的兼容性提交](https://github.com/HarperCA/FloatingPoint/commit/c791396)。当前版本保留多供应商管理与独立的启动默认值。模型发现参考 [OpenClaw](https://github.com/openclaw/openclaw/tree/main/extensions/ollama) 和 [Cherry Studio](https://github.com/CherryHQ/cherry-studio/tree/main/src/main/ai/provider) 的接口设计。
