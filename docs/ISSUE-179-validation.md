# ISSUE-179 无障碍树与系统验证

## 使用方式

Razor 示例位于 [IonicDemo 的无障碍页面](../examples/Ionic/IonicDemo/Pages/Accessibility.razor)，路由为 `/accessibility`。可在元素上写 `role`、`aria-*`、`alt`、`title`、`hidden` 和 `tabindex`。C# 可使用 `Role`、`AriaLabel`、`AriaHidden` 或 `SetAccessibilityAttribute(name, value)`，传入 null 会移除属性。动态布尔值 false 会保留。

在引擎线程通过 DI 获取 `Miko.Core.IAccessibilityManager`，或访问 `engine.Accessibility`。平台回调使用 `controller.GetAccessibilityTree()` 取得与渲染同步的快照。快照不持有 DOM，节点 ID 在同一个元素存活期间稳定。使用 `Find(id)` 或 `HitTest(x, y)` 查询，坐标以视口逻辑单位表示。平台可调用 `PostAccessibilityAction` 投递点击和聚焦，执行前会重新检查目标及禁用状态。

首次查询才创建索引和快照。重复查询复用快照。DOM、交互状态、布局或滚动变化会清空缓存并触发一次 `Invalidated`，下一次查询前的其他变更合并处理。通知处理器应安排后续刷新，避免在 DOM 写入过程中同步重入。无语义容器会展开，隐藏子树和装饰图会省略，按钮等控件将子文本合并为名称。显式 ID 引用可使用隐藏的标签或说明，密码字段不输出值。所有 ARIA 标记都能保存，平台映射覆盖常用角色与状态，未实现完整的 WAI-ARIA 和 Accessible Name 规范。

## 构建条件

- 桌面无障碍适配器使用 C# 实现。macOS 调用 AppKit，Windows 调用 UI Automation，Linux 通过托管的 Tmds.DBus.Protocol 连接 AT-SPI。无需额外下载或打包桌面无障碍原生库。
- HarmonyOS 需要同时包含托管无障碍 API 和 XComponent 原生导出的 Framework 包。参考 [Miko.HarmonyOS 构建说明](../src/Miko.HarmonyOS/README.md#accessibility)。验证使用 arm64 模拟器和 11.0.1 工作负载，额外编译了 x86_64 原生库。
- 移动模拟器逐个启动和关闭。验证时临时将示例页设为启动路由，结束后恢复原首页。

## 2026-12-15 验证记录

公共检查包括标题、保存按钮、复选框、取值为 Miko 的文本框、禁用按钮和隐藏的装饰文本。保存后再次查询，按钮名称应从 Save document 更新为 Saved。

| 环境 | 查询与交互 | 结果 |
| --- | --- | --- |
| macOS arm64 | AXUIElement 读取窗口并执行 AXPress | 读取角色、边界、值及禁用状态，按钮名称更新 |
| Windows x64 | 交互桌面会话中通过 UI Automation 枚举控件并执行 InvokePattern | 读取控件类型和边界，禁用按钮 IsEnabled 为 false，按钮名称更新 |
| Ubuntu 26.04 x64 | GNOME 会话中用 AT-SPI 查询并执行 do_action | 按钮名称更新，禁用按钮无操作且没有 enabled 和 sensitive 状态 |
| Android Pixel 7 API 36 | uiautomator dump 和 UiAutomation 的 ACTION_CLICK | 控件和边界可见，隐藏文本无匹配，按钮名称更新，复选框切换为选中 |
| iPhone 18 Pro 模拟器，iOS 27.0 | XCUITest 获取系统层级并点击 | 查到独立元素，禁用与隐藏断言通过，名称和选中状态更新 |
| HarmonyOS 7.0 API 26 arm64 | hdc shell uitest dumpLayout 和 uiInput click | XComponent 下显示虚拟子树，禁用按钮不可点击，名称和选中状态更新 |

以上验证覆盖系统读取和交互。iOS 和 HarmonyOS 的点击使用系统 UI 自动化，未逐项测试读屏软件的语音输出。

执行 `dotnet build miko.slnx`、`dotnet test miko.slnx --no-build -m:1` 和 IonicDemo.Desktop 构建。12 个测试项目共 5,768 项通过。第一次并行运行有两个 Ionic 定时用例超时，串行全量复跑通过。


## HarmonyOS Framework 封装后复验

本次使用 11.0.1 工作负载和本地构建的 `Chaldea.OpenHarmony.Framework`、`Chaldea.OpenHarmony.NDK.Bindings` 11.0.4-preview.179.2。未发布 NuGet 包。两个 ABI 的原生库均使用 SDK 的 clang++ 按 `tools/build-framework-native.ps1` 的参数重新编译。模拟器运行的是 HarmonyOS 7.0 API 26 arm64。

- Framework 测试 29 项、NDK 绑定测试 11 项、Miko.HarmonyOS 测试 16 项通过。用旧版 11.0.1 构建 Miko.HarmonyOS 的两个目标也通过，旧版本不启用虚拟节点。
- 独立的 NativeAOT 测试应用仅引用 Framework 和其依赖，继承 `SurfaceView` 并实现 `AccessibilityNodeProvider`。系统查询读到中文按钮名称。触摸更新状态并调用 `NotifyContentChanged()` 后，名称变为 Framework OK。两次查询都没有输出密码原文。
- IonicDemo 通过 Want 参数进入 `/accessibility`，未修改首页。通过 `uitest dumpLayout` 读取 XComponent 下的虚拟节点，用 `uitest uiInput click` 点击后重新查询。检查了标题、按钮名称更新、复选框选中、文本框值、禁用状态和隐藏内容。重复查询及切换复选框保留本地节点 ID。系统每次转储的高位前缀会变，Razor 保存后重建的 DOM 元素也会获得新 ID。
- 额外使用临时原生测试宿主直接调用已注册的 ArkUI 回调，获取、查询和清除无障碍焦点均成功。禁用按钮拒绝点击，复选框切换，保存按钮名称更新。该项模拟系统调用，未使用读屏软件验证语音。
- 在切换回普通宿主时发现旧的增量复制策略会保留时间戳较新的原生库。更新复制策略后重新构建并运行两个应用，核对了原生库和签名 HAP，确认最终包不含测试宿主。

重新构建 Miko 解决方案后，12 个测试项目串行复跑共 5,770 项通过。首次复验时 Ionic 的 `Autoplay_AdvancesAfterTheDelay` 失败一次，未修改该用例或轮播组件。Miko.HarmonyOS 打包成功，两个目标框架均依赖上述本地 Framework 版本。

在已安装 IonicDemo 的模拟器上，可用以下命令打开示例并读取系统树。

```sh
hdc shell 'aa start -a EntryAbility -b org.miko.ionicdemo --ps openharmonyRoute /accessibility'
hdc shell 'uitest dumpLayout -b org.miko.ionicdemo -p /data/local/tmp/miko-ax.json'
hdc file recv /data/local/tmp/miko-ax.json .
```

## 桌面 C# 适配器复验

三端共用按需生成的引擎快照。桌面无障碍实现不再下载、编译或加载第三方原生库。Linux 使用 `Tmds.DBus.Protocol` 0.95.2 传输 D-Bus 消息，AT-SPI 节点、缓存、通知和操作由 Miko 实现。检查了该依赖的 NuGet 包、Miko.Windowing 的打包内容以及 Windows 和 Linux 发布清单，新增依赖只有托管程序集。现有图形与窗口库保持不变。

| 环境 | 复验结果 |
| --- | --- |
| macOS arm64，Debug 和 Release NativeAOT | 外部 AXUIElement 客户端两次执行 AXPress，均返回成功。读回 Saved、复选框值 1、文本值 Miko 和禁用按钮。 |
| Windows x64，Release，依赖已安装的 .NET 运行时 | UI Automation 的 InvokePattern 触发保存，TogglePattern 将 Off 切换为 On，ValuePattern 读回 Miko。检查了边界和 IsEnabled。ValuePattern 仅支持读取。 |
| Ubuntu x64，GNOME Wayland 远程会话，Release，依赖已安装的 .NET 运行时 | AT-SPI 客户端执行保存、选中、文本框聚焦和取消选中，读取名称、文本、边界、焦点与禁用状态。收到两次 checked 事件，清除客户端缓存后再查，结果一致。 |

Linux 验证机没有连接物理显示器。默认垂直同步下，保存成功后渲染线程停在等待中，下一次操作未生效。仅对示例进程设置 `vblank_mode=0` 后，连续操作通过。强制 X11 启动时，示例在 SkiaSharp 的 OpenGL 初始化阶段崩溃，未验证 X11 无障碍交互。未更改项目的图形默认配置。验证后恢复了 GNOME 无障碍开关，移除了远程测试程序与计划任务。

新增 12 个桌面测试用例，覆盖三端角色映射、UIA 导航与 VARIANT 布局、AT-SPI 状态、密码隐藏及 Unicode 文本偏移。解决方案构建与 Miko.Windowing 打包成功。第一次全量运行中，Ionic 的 `ConsecutiveScrolls_ShareOneSelection_AndTickPerOption` 失败一次。未修改此组件或测试，串行复跑 12 个项目共 5,782 项全部通过。
