// Lossless compression tuned for application windows: flat colour, repeated rows, little noise.
using System;
using System.IO;

namespace DeskFlip
{
    static unsafe class Pixels
    {
        // ops: 0 = same as the row above, 1 = same as the pixel before, 2 = literal; then a length.
        public static int Encode(uint* src, int stride, int x, int y, int w, int h, byte[] dst)
        {
            fixed (byte* d0 = dst)
            {
                byte* d = d0;
                uint* origin = src + (long)y * stride + x;
                for (int row = 0; row < h; row++)
                {
                    uint* p = origin + (long)row * stride, up = p - stride;
                    int i = 0, lit = 0;
                    while (i < w)
                    {
                        int a = 0, b = 0;
                        if (row > 0) while (i + a < w && ((p[i + a] ^ up[i + a]) & 0xFFFFFF) == 0) a++;
                        if (a < w - i && i > 0) { uint v = p[i - 1]; while (i + b < w && ((p[i + b] ^ v) & 0xFFFFFF) == 0) b++; }
                        int run = Math.Max(a, b);
                        if (run < 3 && !(run > 0 && i + run == w)) { i++; lit++; continue; }
                        if (lit > 0) { d = Literal(d, p + i - lit, lit); lit = 0; }
                        d = Op(d, a >= b ? 0 : 1, run);
                        i += run;
                    }
                    if (lit > 0) d = Literal(d, p + w - lit, lit);
                }
                return (int)(d - d0);
            }
        }
        // Worst case: every pixel literal, plus one header per literal run.
        public static int Bound(int w, int h) { return w * h * 5 + h * 8 + 16; }

        static byte* Op(byte* d, int op, int n)
        {
            // 2 bits op, 6 bits length, extended by 7-bit groups
            n--;
            if (n < 63) { *d++ = (byte)(op << 6 | n); return d; }
            *d++ = (byte)(op << 6 | 63); n -= 63;
            while (n >= 128) { *d++ = (byte)(n & 127 | 128); n >>= 7; }
            *d++ = (byte)n;
            return d;
        }
        static byte* Literal(byte* d, uint* p, int n)
        {
            d = Op(d, 2, n);
            for (int i = 0; i < n; i++) { uint v = p[i]; *d++ = (byte)v; *d++ = (byte)(v >> 8); *d++ = (byte)(v >> 16); }
            return d;
        }

        public static void Decode(byte[] src, int off, int len, uint* dst, int stride, int x, int y, int w, int h)
        {
            fixed (byte* s0 = src)
            {
                byte* s = s0 + off, end = s + len;
                uint* origin = dst + (long)y * stride + x;
                for (int row = 0; row < h; row++)
                {
                    uint* p = origin + (long)row * stride, up = p - stride;
                    int i = 0;
                    while (i < w)
                    {
                        if (s >= end) throw new InvalidDataException("short tile");
                        int b = *s++, op = b >> 6, n = b & 63;
                        if (n == 63)
                        {
                            int sh = 0, c;
                            do { if (s >= end || sh > 21) throw new InvalidDataException("bad length"); c = *s++; n += (c & 127) << sh; sh += 7; } while (c >= 128);
                        }
                        n++;
                        if (n > w - i) throw new InvalidDataException("run too long");
                        if (op == 0) { if (row == 0) throw new InvalidDataException("no row above"); for (int k = 0; k < n; k++) p[i + k] = up[i + k]; }
                        else if (op == 1) { if (i == 0) throw new InvalidDataException("no pixel before"); uint v = p[i - 1]; for (int k = 0; k < n; k++) p[i + k] = v; }
                        else
                        {
                            if (op != 2 || end - s < 3L * n) throw new InvalidDataException("bad literal");
                            for (int k = 0; k < n; k++, s += 3) p[i + k] = 0xFF000000u | s[0] | (uint)s[1] << 8 | (uint)s[2] << 16;
                        }
                        i += n;
                    }
                }
            }
        }

        // ---- scrolling: most of what "changed" is the same picture a few rows up or down

        static ulong Row(uint* p, int w) { ulong h = 14695981039346656037; for (int i = 0; i < w; i++) h = (h ^ (p[i] & 0xFFFFFF)) * 1099511628211; return h; }

        // How many rows the picture moved up (positive) or down between old and cur, or 0.
        public static int FindScroll(uint* cur, uint* old, int stride, int x, int y, int w, int h)
        {
            System.Collections.Generic.Dictionary<ulong, int> at = new System.Collections.Generic.Dictionary<ulong, int>(h);
            for (int r = 0; r < h; r++) { ulong k = Row(old + (long)(y + r) * stride + x, w); at[k] = at.ContainsKey(k) ? -1 : r; }     // blank rows say nothing
            int[] votes = new int[2 * h + 1]; int best = 0, told = 0;
            for (int r = 0; r < h; r++) { int o; if (!at.TryGetValue(Row(cur + (long)(y + r) * stride + x, w), out o) || o < 0) continue; told++; int d = o - r + h; if (++votes[d] > votes[best]) best = d; }
            return best != h && votes[best] >= 24 && votes[best] * 2 > told ? best - h : 0;
        }
        // Moves the picture by d rows inside the box. The rows left uncovered keep their old content.
        public static void Shift(uint* p, int stride, int x, int y, int w, int h, int d)
        {
            int n = h - Math.Abs(d);
            for (int i = 0; i < n; i++)
            {
                int r = d > 0 ? i : h - 1 - i; uint* to = p + (long)(y + r) * stride + x, from = to + (long)d * stride;
                for (int k = 0; k < w; k++) to[k] = from[k];
            }
        }

        public static void Move(byte* from, byte* to, int n) { long* a = (long*)from, b = (long*)to; int k = n >> 3, i = 0; for (; i + 3 < k; i += 4) { b[i] = a[i]; b[i + 1] = a[i + 1]; b[i + 2] = a[i + 2]; b[i + 3] = a[i + 3]; } for (i <<= 3; i < n; i++) to[i] = from[i]; }
        // Makes a part of a picture fit a screen of another size, blending neighbours. to is where the whole picture would start.
        public static void Fit(uint* from, int fw, int fh, uint* to, int tw, int th, int x0, int y0, int x1, int y1)
        {
            if (x1 <= x0 || y1 <= y0) return; int[] sx = new int[x1 - x0], ax = new int[x1 - x0]; double kx = fw / (double)tw, ky = fh / (double)th;
            for (int x = x0; x < x1; x++) { double u = Math.Max(0, Math.Min(fw - 1.001, (x + .5) * kx - .5)); sx[x - x0] = (int)u; ax[x - x0] = (int)((u - (int)u) * 256); }
            System.Threading.Tasks.Parallel.For(y0, y1, delegate(int y)
            {
                double v = Math.Max(0, Math.Min(fh - 1.001, (y + .5) * ky - .5)); int sy = (int)v; uint b = (uint)((v - sy) * 256), nb = 256 - b; uint* p = from + (long)sy * fw, q = sy + 1 < fh ? p + fw : p, o = to + (long)y * tw;
                fixed (int* s0 = sx, a0 = ax) for (int x = x0; x < x1; x++)
                {
                    int s = s0[x - x0]; uint a = (uint)a0[x - x0], na = 256 - a; int t = s + 1 < fw ? s + 1 : s; uint A = p[s], B = p[t], C = q[s], D = q[t];
                    uint rb = (((A & 0xFF00FF) * na + (B & 0xFF00FF) * a) >> 8 & 0xFF00FF) * nb + (((C & 0xFF00FF) * na + (D & 0xFF00FF) * a) >> 8 & 0xFF00FF) * b >> 8 & 0xFF00FF, g = (((A >> 8 & 255) * na + (B >> 8 & 255) * a >> 8) * nb + ((C >> 8 & 255) * na + (D >> 8 & 255) * a >> 8) * b) & 0xFF00; o[x] = 0xFF000000 | rb | g;
                }
            });
        }
        public static bool SameTile(uint* a, uint* b, int stride, int x, int y, int w, int h)
        {
            for (int r = 0; r < h; r++)
            {
                uint* p = a + (long)(y + r) * stride + x, q = b + (long)(y + r) * stride + x;
                int i = 0;
                for (; i + 1 < w; i += 2) if (*(ulong*)(p + i) != *(ulong*)(q + i)) return false;
                if (i < w && p[i] != q[i]) return false;
            }
            return true;
        }
        public static void CopyTile(uint* from, uint* to, int stride, int x, int y, int w, int h)
        {
            for (int r = 0; r < h; r++)
            {
                uint* p = from + (long)(y + r) * stride + x, q = to + (long)(y + r) * stride + x;
                for (int i = 0; i < w; i++) q[i] = p[i];
            }
        }
    }
}
