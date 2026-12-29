// Compile the shared painter and the benchmark fixtures against the same set of primitives.
// Aliases are internal to this compilation. The managed build has no Skia assembly reference.
#if MIKO_MANAGED
global using SKAlphaType = Miko.Graphics.Default.RasterAlphaType;
global using SKBitmap = Miko.Graphics.Default.RasterBitmap;
global using SKBlendMode = Miko.Graphics.Default.RasterBlendMode;
global using SKBlurStyle = Miko.Graphics.Default.RasterBlurStyle;
global using SKCanvas = Miko.Graphics.Default.RasterCanvas;
global using SKCanvasSaveLayerRec = Miko.Graphics.Default.RasterCanvasSaveLayerRec;
global using SKCanvasSaveLayerRecFlags = Miko.Graphics.Default.RasterCanvasSaveLayerRecFlags;
global using SKClipOperation = Miko.Graphics.Default.RasterClipOperation;
global using SKColor = Miko.Graphics.Default.RasterColor;
global using SKColorFilter = Miko.Graphics.Default.RasterColorFilter;
global using SKColorType = Miko.Graphics.Default.RasterColorType;
global using SKColors = Miko.Graphics.Default.RasterColors;
global using SKCubicResampler = Miko.Graphics.Default.RasterCubicResampler;
global using SKEncodedOrigin = Miko.Graphics.Default.RasterEncodedOrigin;
global using SKFilterMode = Miko.Graphics.Default.RasterFilterMode;
global using SKFont = Miko.Graphics.Default.RasterFont;
global using SKFontEdging = Miko.Graphics.Default.RasterFontEdging;
global using SKFontHinting = Miko.Graphics.Default.RasterFontHinting;
global using SKFontManager = Miko.Graphics.Default.RasterFontManager;
global using SKFontStyle = Miko.Graphics.Default.RasterFontStyle;
global using SKFontStyleSlant = Miko.Graphics.Default.RasterFontStyleSlant;
global using SKFontStyleWeight = Miko.Graphics.Default.RasterFontStyleWeight;
global using SKFontStyleWidth = Miko.Graphics.Default.RasterFontStyleWidth;
global using SKImage = Miko.Graphics.Default.RasterImage;
global using SKImageFilter = Miko.Graphics.Default.RasterImageFilter;
global using SKImageInfo = Miko.Graphics.Default.RasterImageInfo;
global using SKMaskFilter = Miko.Graphics.Default.RasterMaskFilter;
global using SKMatrix = Miko.Graphics.Default.RasterMatrix;
global using SKMipmapMode = Miko.Graphics.Default.RasterMipmapMode;
global using SKPaint = Miko.Graphics.Default.RasterPaint;
global using SKPaintStyle = Miko.Graphics.Default.RasterPaintStyle;
global using SKPath = Miko.Graphics.Default.RasterPath;
global using SKPathArcSize = Miko.Graphics.Default.RasterPathArcSize;
global using SKPathDirection = Miko.Graphics.Default.RasterPathDirection;
global using SKPathEffect = Miko.Graphics.Default.RasterPathEffect;
global using SKPicture = Miko.Graphics.Default.RasterPicture;
global using SKPoint = Miko.Graphics.Default.RasterPoint;
global using SKRect = Miko.Graphics.Default.RasterRect;
global using SKRoundRect = Miko.Graphics.Default.RasterRoundRect;
global using SKSamplingOptions = Miko.Graphics.Default.RasterSamplingOptions;
global using SKShader = Miko.Graphics.Default.RasterShader;
global using SKShaderTileMode = Miko.Graphics.Default.RasterShaderTileMode;
global using SKStrokeCap = Miko.Graphics.Default.RasterStrokeCap;
global using SKStrokeJoin = Miko.Graphics.Default.RasterStrokeJoin;
global using SKSurface = Miko.Graphics.Default.RasterSurface;
global using SKSvg = Miko.Graphics.Default.RasterSvg;
global using SKTextAlign = Miko.Graphics.Default.RasterTextAlign;
global using SKTextBlob = Miko.Graphics.Default.RasterTextBlob;
global using SKTextBlobBuilder = Miko.Graphics.Default.RasterTextBlobBuilder;
global using SKTypeface = Miko.Graphics.Default.RasterTypeface;
#else
global using SkiaSharp;
#endif
