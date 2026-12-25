using System.Numerics;

namespace Miko.Graphics.Default;

internal sealed partial class CompactFont
{
    internal void Draw(RasterPath path, int glyph, float scale)
    {
        var face = faces[selection?[glyph] ?? 0];
        Span<float> storage = stackalloc float[(version2 ? 513 : 48) + 32];
        storage[..32].Clear();
        var pen = new Pen(this, path, face, scale, storage);
        pen.Run(chars[glyph].Span, 0);
        path.Close();
    }

    // Subroutines share the operand stack, cursor, and hint count. Emit curves
    // straight into device space so we flatten them at the requested glyph size.
    private ref struct Pen
    {
        private readonly CompactFont font;
        private readonly Face face;
        private readonly Matrix3x2 matrix;
        private readonly RasterPath path;
        private readonly Span<float> stack, scratch;
        private int count, stems, budget, variation;
        private Vector2 cursor;

        internal Pen(CompactFont font, RasterPath path, Face face, float scale, Span<float> storage)
        {
            this.font = font;
            this.face = face;
            this.path = path;
            matrix = face.Transform * Matrix3x2.CreateScale(scale, -scale);
            scratch = storage[..32];
            stack = storage[32..];
            budget = 65536;
        }

        private Vector2 Step(float dx, float dy)
        {
            cursor += new Vector2(dx, dy);
            Check(float.IsFinite(cursor.X) && float.IsFinite(cursor.Y));
            return Vector2.Transform(cursor, matrix);
        }

        private void Line(float x, float y)
        {
            var point = Step(x, y);
            path.LineTo(point.X, point.Y);
        }

        private void Curve(float a, float b, float c, float d, float e, float f)
        {
            var first = Step(a, b);
            var second = Step(c, d);
            var last = Step(e, f);
            path.CubicTo(first.X, first.Y, second.X, second.Y, last.X, last.Y);
        }

        private void Curves(int n)
        {
            Check(n > 0 && n % 6 == 0);
            for (int i = 0; i < n; i += 6)
                Curve(stack[i], stack[i + 1], stack[i + 2], stack[i + 3], stack[i + 4], stack[i + 5]);
        }

        private float Pop() => stack[--count];
        private void Push(float v) => stack[count++] = v;

        internal bool Run(scoped ReadOnlySpan<byte> bytes, int depth)
        {
            Check(depth <= 16);
            int p = 0;
            while (p < bytes.Length)
            {
                Check(--budget >= 0);
                int op = bytes[p++];
                if (op >= 32 || op == 28)
                {
                    Push((float)Number(op, bytes, ref p));
                    continue;
                }
                int n = count;
                var args = stack[..n];
                switch (op)
                {
                    case 1 or 3 or 18 or 23 or 19 or 20:
                        stems += n / 2;
                        if (op is 19 or 20) p += (stems + 7) / 8;
                        Check(p <= bytes.Length);
                        break;
                    case 4 or 21 or 22:
                        path.Close();
                        var start = Step(op == 4 ? 0 : op == 21 ? args[^2] : args[^1], op == 22 ? 0 : args[^1]);
                        path.MoveTo(start.X, start.Y);
                        break;
                    case 5:
                        for (int i = 0; i < n; i += 2) Line(args[i], args[i + 1]);
                        break;
                    case 6 or 7:
                        bool horizontal = op == 6;
                        foreach (float delta in args)
                        {
                            if (horizontal) Line(delta, 0);
                            else Line(0, delta);
                            horizontal = !horizontal;
                        }
                        break;
                    case 8:
                        Curves(n);
                        break;
                    case 10 or 29:
                        var subrs = op == 10 ? face.Locals : font.globals;
                        if (Run(subrs.Subroutine(checked((int)Pop())).Span, depth + 1)) return true;
                        continue;
                    case 11: return false;
                    case 12:
                        Escape(bytes[p++]);
                        continue;
                    case 14: return true;
                    case 15 when font.version2:
                        variation = checked((int)Pop());
                        continue;
                    case 16 when font.version2:
                        // The default design location uses the base values of each blend.
                        int bases = checked((int)Pop());
                        int deltas = checked(bases * font.Regions(variation));
                        Check(bases > 0 && count - deltas >= bases);
                        count -= deltas;
                        continue;
                    case 24:
                        Curves(n - 2);
                        Line(args[^2], args[^1]);
                        break;
                    case 25:
                        for (int i = 0; i < n - 6; i += 2) Line(args[i], args[i + 1]);
                        Curve(args[^6], args[^5], args[^4], args[^3], args[^2], args[^1]);
                        break;
                    case 26 or 27:
                        int skip = n & 1;
                        float extra = skip == 1 ? args[0] : 0;
                        for (int i = skip; i < n; i += 4)
                        {
                            if (op == 26) Curve(extra, args[i], args[i + 1], args[i + 2], 0, args[i + 3]);
                            else Curve(args[i], extra, args[i + 1], args[i + 2], args[i + 3], 0);
                            extra = 0;
                        }
                        break;
                    case 30 or 31:
                        bool hv = op == 31;
                        Check(n % 4 <= 1);
                        for (int i = 0; i + 3 < n; i += 4)
                        {
                            float last = i + 5 == n ? args[^1] : 0;
                            if (hv) Curve(args[i], 0, args[i + 1], args[i + 2], last, args[i + 3]);
                            else Curve(0, args[i], args[i + 1], args[i + 2], args[i + 3], last);
                            hv = !hv;
                        }
                        break;
                    default: throw new InvalidDataException();
                }
                count = 0;
            }
            return false;
        }

        private void Escape(int op)
        {
            var a = stack[..count];
            switch (op)
            {
                case 0: break;
                case 3: Push(Pop() != 0 & Pop() != 0 ? 1 : 0); return;
                case 4: Push(Pop() != 0 | Pop() != 0 ? 1 : 0); return;
                case 5: Push(Pop() == 0 ? 1 : 0); return;
                case 9: Push(MathF.Abs(Pop())); return;
                case 10: Push(Pop() + Pop()); return;
                case 11: { float b = Pop(); Push(Pop() - b); return; }
                case 12: { float b = Pop(); Push(Pop() / b); return; }
                case 14: Push(-Pop()); return;
                case 15: Push(Pop() == Pop() ? 1 : 0); return;
                case 18: Pop(); return;
                case 20: scratch[(int)Pop()] = Pop(); return;
                case 21: Push(scratch[(int)Pop()]); return;
                case 22:
                    count -= 4;
                    Push(a[^2] <= a[^1] ? a[^4] : a[^3]);
                    return;
                case 23: Push(0.5f); return;
                case 24: Push(Pop() * Pop()); return;
                case 26: Push(MathF.Sqrt(Pop())); return;
                case 27: Push(a[^1]); return;
                case 28: (a[^2], a[^1]) = (a[^1], a[^2]); return;
                case 29:
                    int index = (int)Pop();
                    Push(stack[count - 1 - Math.Clamp(index, 0, count - 1)]);
                    return;
                case 30:
                    int shift = (int)Pop(), length = (int)Pop();
                    Check(length > 0 && length <= count);
                    shift = (shift % length + length) % length;
                    var tail = stack.Slice(count - length, length);
                    tail.Reverse();
                    tail[..shift].Reverse();
                    tail[shift..].Reverse();
                    return;
                case 34:
                    Curve(a[0], 0, a[1], a[2], a[3], 0);
                    Curve(a[4], 0, a[5], -a[2], a[6], 0);
                    break;
                case 35: Curves(12); break;
                case 36:
                    Curve(a[0], a[1], a[2], a[3], a[4], 0);
                    Curve(a[5], 0, a[6], a[7], a[8], -a[1] - a[3] - a[7]);
                    break;
                case 37:
                    float dx = a[0] + a[2] + a[4] + a[6] + a[8];
                    float dy = a[1] + a[3] + a[5] + a[7] + a[9];
                    bool x = Math.Abs(dx) > Math.Abs(dy);
                    Curve(a[0], a[1], a[2], a[3], a[4], a[5]);
                    Curve(a[6], a[7], a[8], a[9], x ? a[10] : -dx, x ? -dy : a[10]);
                    break;
                default: throw new InvalidDataException();
            }
            count = 0;
        }
    }
}
