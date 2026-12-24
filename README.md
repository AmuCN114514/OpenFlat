# OpenFlat

> [!NOTE]
> **README 作者说明**：本文件由 AI 助手 **DeepSeek Harness** 撰写和整理，不是项目所有者手写的。功能方向与真机测试由仓库维护者提供；内容依据当前代码和构建记录整理，若与实现不一致，以代码为准。

OpenFlat 是基于 [vocoder712/OpenUtauMobile](https://github.com/vocoder712/OpenUtauMobile) 的修改版（源项目）。
它把 SynthV 声库（`.svpk` 与 Flat `.sfpk`）和 RVC 歌手接入原有的移动端编辑、播放流程，同时保留源项目的钢琴卷帘、工程编辑和歌手管理能力。

- 应用名：OpenFlat
- Android 包名：`org.amucn.openflat.utau`
- 当前主要发布目标：Android arm64
- 许可：沿用源项目的 Apache-2.0，见 [`LICENSE`](LICENSE) 和 [`licenses/`](licenses/)

## 主要功能

### 编辑与播放

- 导入、编辑和试听 `.ustx` 工程。
- 钢琴卷帘、歌词/音素编辑、歌手/音素器/渲染器选择。
- 多轨工程与内置播放。

### SynthV 声库

- 支持 `.svpk`（SV1 容器）和 `.sfpk`（Flat 包）导入。
- `.sfpk` 中的 `.dnni` 是 Flat 的 AES-256-CBC 信封；导入时自动解密为引擎可读的 DNNI v1/v2。
- 模型角色从 `voice.nofs` 的配置读取，而不是按文件大小猜测：
  `base_model` → acoustic，`pitch_model` → vocoder，`timing_model` → duration，`f0_model` → f0。
- 内置 SynthV 音素器（日语、中文、英文），随主程序加载；拆分后的音素会在声库带有 `phonesets/` 时按该声库的 `.data`/`.txt` 音素表映射。
- 歌词语言前缀与 DiffSinger 一致：没有前缀的音符使用轨道所选音素器的语言，不会自动猜测切换；单独给音符加前缀（如 `ja/きょう`、`zh/你好`、`en/hello`）只在该音符临时切换到该语言。
- `.sfpk` 歌手类型显示为 `SV Flat`，`.svpk` 歌手类型显示为 `SynthV`。
- 支持声库头像和立绘。头像查找 `profile.*`、`icon.*`，立绘查找 `background.*`、`portrait.*`；扩展名支持 `.png`、`.jpg`、`.bmp`、`.webp`。
- 导入 `.svpk` / `.sfpk` 时会一并提取上述图片文件和可选的 `phonesets/` 音素表。
- 已安装的 `.sfpk` 声库在发现歌手时会自动重新解密并按角色整理一次，用于修复旧版导入留下的错误布局。
- SynthV 歌手使用哑 OTO，避免宿主把所有音素判为 `Oto not found`，从而恢复正常音素显示和渲染。
- SynthV 歌手发现只走内置 provider，避免同一文件夹被重复识别。

### RVC 歌手

- 支持 RVC 声库包（`.zip` / `.rvc.zip`）导入。
- 支持在设备上把 `.pth` 转换为 ONNX 并安装为歌手；需要同目录下的特征编码器、索引等配套文件。
- RVC 支持随主程序提供，不依赖独立插件 DLL。

### 构建与签名

- Android 构建由 [`.github/workflows/plusopsv-apk.yml`](.github/workflows/plusopsv-apk.yml) 触发，实际构建流程在 [`.github/workflows/build-android.yml`](.github/workflows/build-android.yml)。
- 当前工作流产物为 Android arm64 APK。
- 发布签名使用仓库 Actions Secrets：`ANDROID_KEYSTORE_BASE64`、`ANDROID_KEYSTORE_PASSWORD`、`ANDROID_KEY_ALIAS`、`ANDROID_KEY_PASSWORD`。keystore 不提交进仓库。
- 启用发布签名后的 APK 使用固定发布密钥签名。设备上如果装过 debug 签名版本或旧密钥版本，需要先卸载再安装。

## 已知限制

- Flat 加密封装和配置解析依赖当前实现；不同版本的 `.sfpk` 可能失败，导入时会返回错误。
- 解密后仍需引擎支持对应的 DNNI 架构；不能保证所有 SynthV 声库都可用。
- `.pth` 转换需要配套模型文件，耗时取决于设备和模型大小。
- 目前主要验证环境为 Android 14 arm64；其他 Android 版本和 ABI 未完整验证。
- 本 README 由 AI 撰写；实际行为以仓库代码、构建日志和真机测试为准。

## 来源与许可

- 源项目：[vocoder712/OpenUtauMobile](https://github.com/vocoder712/OpenUtauMobile)
- 本仓库保留源项目的 Apache-2.0 许可及第三方声明；详见 [`LICENSE`](LICENSE) 和 [`licenses/`](licenses/)。
