# 浮点桌面版 2.3.1 · 云端配置参考（给接收电脑的 Agent）

请在我这台 Windows x64 电脑上配置并验收浮点云端聊天。以下仅为参考，不包含 API Key。保留本地模型、旧连接、聊天和录音。云端请求可能计费，先取得授权，缺少凭证时请我在本机填写。不要从日志、配置文件或其他账户提取密钥。

## 软件
已有本版直接使用。否则从 https://github.com/w2697134/FloatingPoint/releases/tag/desktop-v2.3.1 下载 FloatingPoint-Desktop-2.3.1-win-x64.zip 和 SHA256SUMS.txt，校验并完整解压，保留 native。需要 .NET Framework 4.8、WebView2 和管理员启动。浮点可自动运行模型生成的代码，请只连接可信服务。

## 先确认供应商和协议
按接收方指定的服务商、模型和分组选择接口，以下 DeepSeek 只作参考。使用官方 HTTPS API 地址，不填管理后台，不把密钥发给其他域名。只在用户授权后点击获取模型；返回列表不代表每项都能调用。支持搜索、多选和手填。模型管理中的每个服务只需配置一次密钥。已保存的连接在本机使用 Windows 当前用户加密。
- OpenAI Chat Completions / 兼容服务：基址通常到 /v1，POST /v1/chat/completions，Bearer 鉴权，图片用 image_url.url。OpenAI Responses 选独立协议，POST /v1/responses，图片用 input_image。
- Anthropic：基址 https://api.anthropic.com/v1，POST /v1/messages，x-api-key 与 anthropic-version。Gemini 原生：基址 https://generativelanguage.googleapis.com/v1beta，模型 ID 不含 models/ 前缀，x-goog-api-key，走 streamGenerateContent。
- Sub2API 和其他中转必须核对上游分组和实际路径；保留代理前缀，避免重复拼接 /v1。不要向其他兼容模型照搬 DeepSeek 的 thinking 字段。
- 私有服务器用受信任 HTTPS 接口。远端模型加载、卸载、显存和常驻时间由服务端负责。即使是自建远程 Ollama，也不要在客户端启动另一份 Ollama 或修改本机系统设置。
- 聊天设置默认 16K 仅用于历史预算，模型实际容量以服务商为准。思考、视觉、图片大小、流式输出和代码验证分别检查。不支持的能力要写明；普通聊天无需授予任何外部 Agent 完全访问。

## 云端参考示例（以 DeepSeek 为例）
- 首次启动直接配置，已有连接时在聊天模型菜单点本地或云端，或右键 → 其他 → 模型管理 → 添加供应商。选择 DeepSeek，API URL 填 https://api.deepseek.com/v1，程序调用 /chat/completions。用户在本机 API Key 输入框填写自己的密钥，仅发给指定服务。
- 点击获取模型，选择该账号实际可用的 ID。不要按产品显示名猜测 ID，不要依赖他人电脑的环境变量。可用模型由提供方和账号决定。若需要图像，先确认模型支持视觉。
- 思考默认关。此接口使用流式输出，支持时传递思考参数。不要假定所有服务都支持相同档位或上下文上限。
- 只有用户指定其他供应商时才使用对应协议与地址。Sub2API 需核对分组入口，Chat Completions 走 /v1/chat/completions，Responses 走 /v1/responses；Anthropic 走 /v1/messages，Gemini 走 /v1beta。不要跨服务复用密钥。
- 云端不需要 Ollama 自启、keep_alive 或下载本地模型。用户要求本地推理时请改用 LOCAL.md。

## 验收
使用新会话发送“只回 OK”，检查流式输出和思考开关。只有确认所选模型支持图片且获准后才用「测试识图」或无隐私数字图验证。纯文字模型请明确标注不支持图片。
401/403 查密钥或分组，404 查入口和模型，429 查限流，400/422 查图片格式、思考字段及上下文。请返回版本、服务商、接口路径、模型 ID、脱敏状态和实际结果，未完成的项目标注“未验证”。

首次打开会并行探测本机服务。设置保存后，下次直接进入。聊天模型菜单的本地与云端各自记住上次点选的模型，启动默认模型在模型管理中独立设置。本机地址实际转发云端时务必勾选「本机代理转发至云端」。禁止自动跨服务回退。验证时分别检查切换、冷启动和空闲释放，不能把释放模型误作关闭服务。
