# 阶段三浏览器验证

在本机 Chromium 的两种像素密度下，内置渲染器的默认 Release 配置都达到了 Skia 的交互性能目标。2× 屏幕的菜单点击延迟中位数从 1005.1 ms 降到 31.8 ms，滚动从 1.13 FPS 提高到 72.83 FPS。同一宿主下，Skia 分别为 110.0 ms 和 23.34 FPS。

## 测试方法

在 macOS 27.2.1、Apple M6、.NET SDK 11.0.100 和 Chromium 141.0.7390.37 上，使用本地 HTTP 服务加载 `docs/Miko.Docs.Demo.Browser` 的 Release 发布目录。Chromium 报告 WebGL 2 由 ANGLE Metal 驱动。视口固定为 1440 × 960 CSS 像素，分别测试 1 倍与 2 倍像素密度，不降低画布分辨率。

以 `89508219` 为基线。原宿主的 Skia 对照仅补齐包引用和渲染器注册，保留原有软件绘制与呈现流程。每组使用三个独立的浏览器上下文。每轮依次点击 Card、Checkbox、Accordion 和 Button，循环三次，接着在菜单内逐帧派发 20 次向下和 20 次向上滚轮事件。脚本检查每次点击的路由和实际画布提交，排除空闲回调。每组共采样 36 次点击、120 个滚动帧。表内时间单位为毫秒，除点击 P95 外取中位数。

- 首帧从页面导航开始，到第一次提交画面的动画帧回调结束。包含本地资源加载和运行时初始化，公网加载时间会随带宽和缓存变化。
- 点击从网页收到 `pointerup` 开始，到新路由首次提交画面。滚动帧耗时统计绘制回调。FPS 按各轮首尾提交时间间隔计算，受到浏览器刷新调度影响。WebGL 命令异步执行，测量截至提交，不包含 GPU 完成和屏幕扫描时间。
- 测量后检查合成截图中预览按钮的背景与文字、窗口缩放、WebGL 上下文丢失和恢复。正常交互期间要求 WebGL 的 `readPixels` 调用次数为零。另行禁用 WebGL 验证 Canvas 2D 回退。

## 实测结果

| 像素密度 | Release 配置 | 首帧 | 点击 | 点击 P95 | 滚动帧耗时 | 滚动 FPS |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 1× | 原内置软件 | 941.0 | 200.0 | 343.8 | 122.8 | 7.97 |
| 1× | 原内置软件，仅开启 AOT | 473.7 | 37.0 | 53.6 | 6.2 | 71.15 |
| 1× | 原宿主 + Skia | 545.4 | 79.4 | 131.4 | 12.9 | 68.81 |
| 1× | 新宿主 + Skia | 521.4 | 77.8 | 125.8 | 11.8 | 74.48 |
| 1× | 内置 WebGL 2，关闭 AOT | 493.6 | 80.7 | 127.4 | 4.7 | 79.08 |
| 1× | 内置软件回退 + AOT | 397.3 | 32.3 | 47.8 | 2.6 | 78.85 |
| 1× | **内置 WebGL 2 + AOT** | 391.9 | 27.0 | 52.1 | 2.4 | 79.82 |
| 2× | 原内置软件 | 2149.2 | 1005.1 | 1376.2 | 884.4 | 1.13 |
| 2× | 原内置软件，仅开启 AOT | 703.8 | 136.1 | 228.6 | 108.1 | 8.76 |
| 2× | 原宿主 + Skia | 681.2 | 133.0 | 197.8 | 49.5 | 19.28 |
| 2× | 新宿主 + Skia | 569.0 | 110.0 | 165.6 | 41.5 | 23.34 |
| 2× | 内置 WebGL 2，关闭 AOT | 513.5 | 84.7 | 128.2 | 6.5 | 82.64 |
| 2× | 内置软件回退 + AOT | 462.8 | 35.3 | 66.2 | 6.8 | 75.09 |
| 2× | **内置 WebGL 2 + AOT** | 397.7 | 31.8 | 55.3 | 3.2 | 72.83 |

只给原软件渲染器开启 AOT，2× 时每个滚动帧仍需 108.1 ms。改用 WebGL 2 后，即使关闭 AOT，每个滚动帧也只需 6.5 ms。开启 AOT 进一步降低了首帧和点击延迟。达到浏览器刷新上限后，短时间窗口内的 FPS 会波动，可结合回调耗时判断主线程余量。

普通 `dotnet run --project docs/Miko.Docs.Demo.Browser` 的 Debug 模式也进行了三轮测试。1× 和 2× 的点击延迟中位数分别为 85.0 ms 和 90.6 ms，滚动帧耗时分别为 5.6 ms 和 7.3 ms。

### 发布体积

统计独立发布目录 `wwwroot/_framework` 下所有 `*.wasm` 及其 `*.wasm.br` 文件，不包含 JS、字体等其他资源。表中的首帧测试使用本机 HTTP 服务直接返回未压缩文件。带宽有限时，AOT 增加的下载量可能抵消运行时初始化的收益。

| 配置 | 未压缩 MiB | Brotli MiB |
| --- | ---: | ---: |
| 内置 WebGL 2，关闭 AOT | 20.69 | 5.78 |
| Skia | 30.84 | 8.88 |
| 内置 WebGL 2 + AOT | 60.61 | 12.81 |

## 卡顿原因与修改

原宿主给两种渲染器都指定了软件设备。Skia 的光栅化和读回使用预编译的原生 Wasm。默认 .NET Wasm 在解释器和热点编译器上执行 C# 绘制与逐像素反预乘。项目中的 `WasmBuildNative=true` 用于重新链接运行时，并不会自动提前编译这些 C# 方法。2 倍像素密度下，每帧有 553 万个像素、约 21 MiB 的 RGBA 数据，读回后 JavaScript 还需要分配缓冲并复制到 Canvas 2D。输入处理与绘制共用主线程。

- 内置引擎复用 C# 的 GPU 批处理、字形图集和 OpenGL ES 着色器。浏览器通过 WebGL 2 上传顶点与纹理。主场景、组件预览和属性面板在同一设备上合成，最后一次翻转输出到画布。显式导出才需要读回。上下文恢复时，宿主和子引擎都重建表面。
- 初始化时只进行一次实际绘制。修正 .NET 11 Wasm 热点编译后顶点纹理坐标被位置覆盖的问题。软件路径复用 `ImageData`，整行不透明时直接复制。2× 时预览框的圆角阴影超过原来的 1024 × 1024 像素缓存上限，滚动时会重复模糊。现在压缩阴影中间的等色区域后再判断缓存大小，测试逐像素比对了完整模糊结果。
- Demo 的内置渲染器在 Release 发布时默认启用 .NET Wasm AOT。调试器会抑制热点优化，命令行 Debug 构建默认关闭托管调试，包括 `dotnet watch`。需要断点时指定 `--property:WasmDebugLevel=-1`。这些设置仅作用于 Demo。其他使用 `Miko.Browser` 的应用自行选择编译方式。
- 对照版本在外壳与各子引擎中全部注册 `AddSkiaGraphics()`。保留 Skia 的原有编译方式。另测强制启用 AOT 时，.NET 11 的 `mono-aot-cross` 在编译 SkiaSharp 和 HarfBuzzSharp 时触发 `sgen-alloc.c:409` 断言，因此没有 Skia 全 AOT 数据。

## NetWasm 0.18.1

在独立的 `NetWasm.Sdk/0.18.1` 项目中选择 `net11.0-netwasm`、`JsModule` 和 `page`。引用 Demo 与 Miko.Browser，链接现有 Program.cs，补入浏览器输出中的 Microsoft.Extensions 程序集。通过 `[JSExport("start")]` 调用原始 `Program.Main()`，用生成的页面模块 `open({ modules })` 绑定宿主导入与回调。

优化前和接入 WebGL 之后均可生成并加载 Wasm。两次均在调用入口时抛出 `System.PlatformNotSupportedException`，提示 `Runtime member lookup is unavailable because reflection metadata is not deployed.`。应用未进入第一帧，无法给出整页加速比。

[NetWasm 0.18.1 的支持说明](https://github.com/zion-sati/netwasm/blob/ca638802858b3ca5a0b087a8270df2ccb597f7a6/docs/support-status.md#L353-L361) 列出了运行时成员查找限制。即使切换到它提供的无反射依赖注入包，[组件参数缓存](../src/Miko/Components/ComponentParameterCache.cs) 和 [Demo 属性面板](./Miko.Docs.Demo/DemoDescriptor.cs) 仍使用 `Type.GetProperties`，需要改为编译时生成属性列表和访问器。这些是源码中已确认的兼容性障碍，启动日志未定位首次抛出异常的具体方法。

单独提取原版 `RasterBitmap.Read` 的 RGBA 循环、`GetPixel` 和 `RasterColor.Unpack`，三个编译配置使用相同 C# 源码。输入为 1440 × 960 不透明像素，预分配源和目标数组。页面同步调用导出方法，校验返回像素，预热 5 次后计时 30 次。

| 单次像素转换 | 中位数 | P95 |
| --- | ---: | ---: |
| .NET Wasm 默认 | 89.3 | 90.4 |
| NetWasm | 3.3 | 3.8 |
| .NET Wasm AOT | 3.0 | 3.2 |

NetWasm 在这个独立循环上约为原运行时的 27 倍，与 .NET Wasm AOT 接近。WebGL 的常规呈现已经移除了整个循环。

## 回归验证

- Chromium 通过实际画布像素、缩放、上下文恢复和软件回退检查，常规交互中没有 WebGL 读回。另检查了 Thumbnail、Cartesian Chart、Spinner、Toggle、Pie Chart 和 Button 页面及按钮换色，WebGL 错误码均为零。
- 文档站以 `/miko/` 为部署前缀发布，通过 `Verify-Publish.ps1` 和 `Verify-Browser.mjs`。切换编译配置后验证了旧运行时文件不会混入发布目录，并用截断的 Brotli 文件验证了发布检查能发现不完整的运行时。
- 解决方案和 Demo 测试共通过 6,222 项，跳过一项仅适用于 Windows 或 X11 的桌面 OpenGL 测试。BenchmarkDotNet 0.15.8 的默认工具链无法识别 .NET 11，使用 `--job short --inProcess --filter '*RenderBenchmarks.*'` 完成了 5 项渲染基准。上表的数据全部来自浏览器。

## 复现

在仓库根目录执行，依次发布以避免不同配置共用中间产物。设置 `PW` 指向已安装的 playwright-core/index.mjs，`CHROME` 指向 Chromium 可执行文件。

```sh
dotnet publish docs/Miko.Docs.Demo.Browser -c Release -o artifacts/browser-managed
dotnet publish docs/Miko.Docs.Demo.Browser -c Release -p:RunAOTCompilation=false -o artifacts/browser-no-aot
dotnet publish docs/Miko.Docs.Demo.Browser -c Release -p:MikoBackend=Skia -o artifacts/browser-skia
for dpr in 1 2; do
    node docs/Benchmark-Browser.mjs artifacts/browser-managed/wwwroot "$PW" "$CHROME" "$dpr" 3 webgl
    node docs/Benchmark-Browser.mjs artifacts/browser-managed/wwwroot "$PW" "$CHROME" "$dpr" 3 fallback
    node docs/Benchmark-Browser.mjs artifacts/browser-no-aot/wwwroot "$PW" "$CHROME" "$dpr" 3 webgl
    node docs/Benchmark-Browser.mjs artifacts/browser-skia/wwwroot "$PW" "$CHROME" "$dpr" 3 software
done
```
