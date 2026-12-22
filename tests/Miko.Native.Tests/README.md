# Miko.Native 1.0 接口审查

ISSUE-178 的同步化建议已否决。18 组服务保留 102 个异步方法和 25 个事件，另有 `INativeListener.RemoveAsync()`。Browser 的 Promise、系统 UI 和跨线程回调均可异步完成。调用方继续使用 `await`，不需要迁移签名。

按源码和注册表核对 Desktop、Simulator、Android、iOS、Browser、HarmonyOS 六种宿主。下表记录契约和支持边界，具体平台见[能力矩阵](../../docs/Miko.Docs.Web/Content/native/index.md#capability-support)。方法和事件的数量仅统计服务接口。

| 服务 | 方法 / 事件 | 1.0 行为与限制 |
| --- | ---: | --- |
| App | 7 / 6 | Browser 可见性事件随上下文释放。深链、返回键和恢复事件依赖宿主接线。 |
| Browser | 2 / 2 | 浏览器弹窗受用户手势限制。外部浏览器不保证加载或关闭事件。 |
| Camera | 10 / 0 | 区分取消、缺少设备和拒绝。Android 可能只有缩略图，iOS 等待相册写入结果。仅请求照片权限时 Browser 不启动摄像头。 |
| Clipboard | 2 / 0 | String、Image、Url 依次优先。高优先级格式不受支持时报告错误。 |
| Device | 5 / 0 | 设备标识、型号和电量依赖平台可见范围，Simulator 返回模拟设备。 |
| FilePicker | 1 / 0 | 返回列表，取消抛 OperationCanceledException。选择后再次校验扩展名。Browser 流需异步读取。 |
| Filesystem | 15 / 1 | 分块解码跨字节边界，结束回调为两个 null。保留已弃用的下载和进度接口。Browser 储存刷新后丢失。 |
| Geolocation | 5 / 0 | 单次请求和持续监听分开。按 ID 清理监听。HarmonyOS 11.0.2 不为单独粗略定位扩大授权。 |
| Haptics | 6 / 0 | 任务表示提交请求。Browser 依赖振动能力和策略。 |
| Keyboard | 7 / 4 | 显隐依赖焦点和输入控件。Browser 监听视口变化，HarmonyOS 只提供显隐请求。 |
| LocalNotification | 20 / 2 | Browser 和 HarmonyOS 只支持即时通知。批次中有定时请求时整批拒绝。 |
| Motion | 0 / 2 | 按需订阅，最后一个处理器移除后停止采样。桌面和 Simulator 无真实数据。 |
| Network | 1 / 1 | Browser 多实例共享底层事件。HarmonyOS 轮询时遇到临时 I/O 错误继续重试。 |
| PushNotification | 10 / 4 | 客户端需接入推送提供方。注册任务完成不代表收到令牌。 |
| ScreenReader | 2 / 1 | 播报、检测和状态事件分别支持。语音合成可用不代表能检测读屏状态。 |
| SplashScreen | 2 / 0 | 运行时显隐仅 Simulator 模拟，系统启动屏仍由宿主管理。 |
| StatusBar | 6 / 2 | 部分宿主只允许写入，不支持读取和变化通知。 |
| Toast | 1 / 0 | 移动端发起显示请求，Simulator 模拟。桌面及 Browser 无系统实现。 |

### API 冻结与验证

- [PublicAPI.Shipped.txt](../../src/Miko.Native/PublicAPI.Shipped.txt) 是 1.0 基线，包含接口、模型、枚举和公开辅助类型。后续兼容增量进入 `PublicAPI.Unshipped.txt`，发布时合并。给现有接口新增必实现成员会破坏第三方实现，需要单独做兼容性审查。
- `dotnet build src/Miko.Native -c Release` 启用 PublicApiAnalyzers。在隔离副本移除 PickAsync 的默认参数，构建触发 RS0016、RS0017。1.0.0 本地候选包只依赖同版本 Miko。

### 回归测试

在仓库根目录运行以下命令。HarmonyOS 测试需使用已安装 HarmonyOS 工作负载的 SDK。

```sh
dotnet test tests/Miko.Native.Tests -c Release
dotnet test tests/Miko.Browser.Tests -c Release
dotnet test tests/Miko.HarmonyOS.Tests -c Release
```

服务注册和异常映射可以在桌面测试。系统 UI、授权及实际回调需用 [IonicDemo 的 Native 页面](../../examples/Ionic/IonicDemo/Pages/NativePage.razor) 和目标设备复测。

| 环境 | 手动验收 |
| --- | --- |
| Android | 打开文档后取消、单选及多选。撤销定位权限后重试，验证粗略授权。相机仅返回缩略图时也应能显示结果。 |
| iOS | 无相机时返回不支持。用真机验证有限照片库调整、相册保存失败和定位超时后停止更新。 |
| Browser | 通过 HTTPS 或 localhost 从点击事件选择文件。重复读取含中文的文件，分别测试取消、拒绝和超时。仅请求 photos 时不得打开摄像头。 |
| HarmonyOS | 从系统文件选择器导入并读取，取消时不返回空成功。验证剪贴板只写、定位拒绝与清理、运动和通知。 |
| Desktop | 分别在 macOS、Windows、Linux 检查原生文件对话框、文本剪贴板、网络变化和缺少辅助工具时的错误。 |
| Simulator | 反复进入、退出页面，确认停止定位监听后不再收到模拟数据。 |

移动端另外验证切后台与恢复、读屏、通知点击和由应用接入的推送回调。权限配置见[宿主配置](../../docs/Miko.Docs.Web/Content/native/index.md#platform-configuration)。
