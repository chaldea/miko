using Miko.Common;
using Miko.Core.DomElements;
using Miko.Graphics.Default;
using Miko.Layout;
using Miko.Rendering;

namespace Miko.Graphics;

// Resolve the display size on the layout thread. Workers only touch immutable
// packaged image data, never the DOM, the drawing context or the GL device.
internal static class FirstFrameImages
{
    private readonly record struct Job(SKImage Image, float Width, float Height, SKFilterMode Filter)
    {
        internal void Run() => Image.GetScaled(Width, Height, Filter, null);
    }

    internal static void Prepare(LayoutBox root, float width, float height, float density)
    {
        if (Environment.ProcessorCount < 2) return;
        var viewport = new RectF(0, 0, width, height);
        var jobs = new List<Job>();
        int budget = 2 * 1024 * 1024;
        long sourceBudget = 4 * 1024 * 1024;
        Collect(root, 0, 0);
        if (jobs.Count < 2) return;
        // Start the large hero image first so smaller thumbnails can run alongside it.
        jobs.Sort(static (a, b) => (b.Image.Width * b.Image.Height).CompareTo(a.Image.Width * a.Image.Height));
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(3, Environment.ProcessorCount) },
            static job => job.Run());

        void Collect(LayoutBox box, float dx, float dy)
        {
            if (budget == 0 || jobs.Count >= 16) return;
            if (box.ComputedStyle.Opacity <= 0) return;
            if (box.Element is ImageElement { Image: DefaultImage { Bitmap: { IsDeferred: true } bitmap } })
            {
                var r = box.BoxModel.Content;
                r.X -= dx;
                r.Y -= dy;
                float w = r.Width * density, h = r.Height * density;
                float area = MathF.Round(w) * MathF.Round(h);
                long sourceArea = (long)bitmap.Width * bitmap.Height;
                if (r.IntersectsWith(viewport) && w >= 1 && h >= 1 && area <= budget &&
                    sourceArea <= Math.Min(sourceBudget, 2 * 1024 * 1024) &&
                    Painter.ImageFor(bitmap) is { } image && !jobs.Exists(job => ReferenceEquals(job.Image, image)))
                {
                    jobs.Add(new(image, w, h, Painter.SamplingFor(w / bitmap.Width, h / bitmap.Height).Filter));
                    budget -= (int)area;
                    sourceBudget -= sourceArea;
                }
            }
            foreach (var child in box.Children)
                Collect(child, dx + box.ScrollLeft, dy + box.ScrollTop);
        }
    }
}
