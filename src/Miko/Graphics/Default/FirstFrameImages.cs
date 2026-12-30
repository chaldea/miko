using Miko.Common;
using Miko.Core.DomElements;
using Miko.Graphics.Default;
using Miko.Layout;
using Miko.Rendering;

namespace Miko.Graphics;

// Resolve the display size on the layout thread. Workers only touch immutable
// packaged data and SVG pictures, never the DOM or the GL device.
internal static class FirstFrameImages
{
    private static readonly ParallelOptions Workers = new() { MaxDegreeOfParallelism = Math.Min(3, Environment.ProcessorCount) };

    private readonly record struct Job(SKImage Image, float Width, float Height, SKFilterMode Filter)
    {
        internal void Run() => Image.GetScaled(Width, Height, Filter, null);
    }

    private sealed class Batch
    {
        internal readonly List<Job> Jobs = [];
        private int budget = 2 * 1024 * 1024;
        private long sourceBudget = 4 * 1024 * 1024;
        internal bool Full => Jobs.Count >= 16 || budget == 0 || sourceBudget == 0;

        internal void Add(SKBitmap bitmap, float w, float h)
        {
            float area = MathF.Round(w) * MathF.Round(h);
            long sourceArea = (long)bitmap.Width * bitmap.Height;
            if (Full || !(w >= 1 && h >= 1 && area <= budget) ||
                sourceArea > Math.Min(sourceBudget, 2 * 1024 * 1024) ||
                Painter.ImageFor(bitmap) is not { } image || Jobs.Exists(job => ReferenceEquals(job.Image, image)))
                return;

            Jobs.Add(new(image, w, h, Painter.SamplingFor(w / bitmap.Width, h / bitmap.Height).Filter));
            budget -= (int)area;
            sourceBudget -= sourceArea;
        }

        internal void RunAfterPaint()
        {
            // One worker, in layout order, with no references to the layout tree.
            foreach (var job in Jobs)
                job.Image.PrepareIfUnused(job.Width, job.Height, job.Filter);
        }
    }

    internal static Action? Prepare(LayoutBox root, float width, float height, float density, bool gpu = false)
    {
        if (Environment.ProcessorCount < 2) return null;
        var viewport = new RectF(0, 0, width, height);
        var below = new RectF(0, height, width, height);
        var visible = new Batch();
        var next = new Batch();
        List<(BackgroundImage Image, int Width, int Height)>? icons = null;
        Collect(root, 0, 0, false);
        if (icons is { Count: >= 2 })
        {
            // Workers only rasterize independent pictures. Publish all cache
            // entries on the layout thread before any GL upload.
            var bitmaps = new SKBitmap[icons.Count];
            Parallel.For(0, icons.Count, Workers,
                i =>
                {
                    var (icon, w, h) = icons[i];
                    bitmaps[i] = icon.RenderPictureToBitmap(w, h);
                });
            for (int i = 0; i < icons.Count; i++)
            {
                var (icon, w, h) = icons[i];
                icon.CacheRaster((w, h), bitmaps[i]);
            }
        }

        var jobs = visible.Jobs;
        if (jobs.Count >= 2)
        {
            // Start the large hero image first so smaller thumbnails can run alongside it.
            jobs.Sort(static (a, b) => (b.Image.Width * b.Image.Height).CompareTo(a.Image.Width * a.Image.Height));
            Parallel.ForEach(jobs, Workers,
                job =>
                {
                    if (gpu) job.Image.Bitmap.DecodeForDisplay(job.Width, job.Height);
                    else job.Run();
                });
        }
        return next.Jobs.Count == 0 ? null : gpu ? () =>
        {
            foreach (var job in next.Jobs) job.Image.Bitmap.DecodeForDisplay(job.Width, job.Height);
        } : next.RunAfterPaint;

        void Collect(LayoutBox box, float dx, float dy, bool scrollable)
        {
            if ((visible.Full && next.Full) || box.ComputedStyle.Opacity <= 0) return;
            if (box.Element is ImageElement { Image: DefaultImage { Bitmap: { IsDeferred: true } bitmap } } &&
                box.ComputedStyle.Visibility == Visibility.Visible)
            {
                var r = box.BoxModel.Content;
                r.X -= dx;
                r.Y -= dy;
                if (r.IntersectsWith(viewport))
                    visible.Add(bitmap, r.Width * density, r.Height * density);
                else if (scrollable && r.IntersectsWith(below))
                    next.Add(bitmap, r.Width * density, r.Height * density);
            }
            // Bound the extra icon batch to 16 small, visible templates.
            if (gpu && icons is not { Count: >= 16 } &&
                box.ComputedStyle is { BackgroundImage: { IsTemplate: true } icon, Visibility: Visibility.Visible } style)
            {
                var area = box.BoxModel.PaddingBox;
                area.X -= dx;
                area.Y -= dy;
                if (area.IntersectsWith(viewport))
                {
                    var size = RenderEngine.BackgroundDrawSize(style, area);
                    float scale = RenderEngine.QuantizeRasterScale(density);
                    int w = (int)MathF.Ceiling(size.Width * scale), h = (int)MathF.Ceiling(size.Height * scale);
                    if (w is > 0 and <= 128 && h is > 0 and <= 128 && icon.NeedsRaster(w, h))
                    {
                        icons ??= [];
                        if (!icons.Exists(item => item.Image == icon)) icons.Add((icon, w, h));
                    }
                }
            }
            scrollable = scrollable || box.HasVerticalScrollbar;
            foreach (var child in box.Children)
                Collect(child, dx + box.ScrollLeft, dy + box.ScrollTop, scrollable);
        }
    }
}
