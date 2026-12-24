// Compile the shared painter and the benchmark fixtures against the same set of primitives.
// Aliases are internal to this compilation. The managed build has no Skia assembly reference.
#if MIKO_MANAGED
global using SKAlphaType = Miko.Engine.RasterAlphaType;
global using SKBitmap = Miko.Engine.RasterBitmap;
global using SKBlendMode = Miko.Engine.RasterBlendMode;
global using SKBlurStyle = Miko.Engine.RasterBlurStyle;
global using SKCanvas = Miko.Engine.RasterCanvas;
global using SKCanvasSaveLayerRec = Miko.Engine.RasterCanvasSaveLayerRec;
global using SKCanvasSaveLayerRecFlags = Miko.Engine.RasterCanvasSaveLayerRecFlags;
global using SKClipOperation = Miko.Engine.RasterClipOperation;
global using SKColor = Miko.Engine.RasterColor;
global using SKColorFilter = Miko.Engine.RasterColorFilter;
global using SKColorType = Miko.Engine.RasterColorType;
global using SKColors = Miko.Engine.RasterColors;
global using SKCubicResampler = Miko.Engine.RasterCubicResampler;
global using SKEncodedOrigin = Miko.Engine.RasterEncodedOrigin;
global using SKFilterMode = Miko.Engine.RasterFilterMode;
global using SKFont = Miko.Engine.RasterFont;
global using SKFontEdging = Miko.Engine.RasterFontEdging;
global using SKFontHinting = Miko.Engine.RasterFontHinting;
global using SKFontManager = Miko.Engine.RasterFontManager;
global using SKFontStyle = Miko.Engine.RasterFontStyle;
global using SKFontStyleSlant = Miko.Engine.RasterFontStyleSlant;
global using SKFontStyleWeight = Miko.Engine.RasterFontStyleWeight;
global using SKFontStyleWidth = Miko.Engine.RasterFontStyleWidth;
global using SKImage = Miko.Engine.RasterImage;
global using SKImageFilter = Miko.Engine.RasterImageFilter;
global using SKImageInfo = Miko.Engine.RasterImageInfo;
global using SKMaskFilter = Miko.Engine.RasterMaskFilter;
global using SKMatrix = Miko.Engine.RasterMatrix;
global using SKMipmapMode = Miko.Engine.RasterMipmapMode;
global using SKPaint = Miko.Engine.RasterPaint;
global using SKPaintStyle = Miko.Engine.RasterPaintStyle;
global using SKPath = Miko.Engine.RasterPath;
global using SKPathArcSize = Miko.Engine.RasterPathArcSize;
global using SKPathDirection = Miko.Engine.RasterPathDirection;
global using SKPathEffect = Miko.Engine.RasterPathEffect;
global using SKPicture = Miko.Engine.RasterPicture;
global using SKPoint = Miko.Engine.RasterPoint;
global using SKRect = Miko.Engine.RasterRect;
global using SKRoundRect = Miko.Engine.RasterRoundRect;
global using SKSamplingOptions = Miko.Engine.RasterSamplingOptions;
global using SKShader = Miko.Engine.RasterShader;
global using SKShaderTileMode = Miko.Engine.RasterShaderTileMode;
global using SKStrokeCap = Miko.Engine.RasterStrokeCap;
global using SKStrokeJoin = Miko.Engine.RasterStrokeJoin;
global using SKSurface = Miko.Engine.RasterSurface;
global using SKSvg = Miko.Engine.RasterSvg;
global using SKTextAlign = Miko.Engine.RasterTextAlign;
global using SKTextBlob = Miko.Engine.RasterTextBlob;
global using SKTextBlobBuilder = Miko.Engine.RasterTextBlobBuilder;
global using SKTypeface = Miko.Engine.RasterTypeface;
#else
global using SkiaSharp;
#endif
