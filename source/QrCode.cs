// Generateur de QR code minimal : version 4, correction L, mode octets (78 caracteres maximum).
using System;
using System.Drawing;
using System.Text;

static class QrCode
{
    const int Size = 33, DataWords = 80, EccWords = 20;

    static int Mul(int a, int b)
    {
        int r = 0;
        for (; b != 0; b >>= 1) { if ((b & 1) != 0) r ^= a; a <<= 1; if (a > 255) a ^= 0x11D; }
        return r;
    }

    static byte[] Codewords(string text)
    {
        byte[] input = Encoding.ASCII.GetBytes(text);
        if (input.Length > 78) throw new ArgumentException("Texte trop long pour le QR code.");
        StringBuilder bits = new StringBuilder("0100");
        bits.Append(Convert.ToString(input.Length, 2).PadLeft(8, '0'));
        foreach (byte b in input) bits.Append(Convert.ToString(b, 2).PadLeft(8, '0'));
        bits.Append("0000");
        byte[] all = new byte[DataWords + EccWords];
        int n = bits.Length / 8;
        for (int i = 0; i < n; i++) all[i] = Convert.ToByte(bits.ToString(i * 8, 8), 2);
        for (int i = n; i < DataWords; i++) all[i] = (byte)((i - n) % 2 == 0 ? 236 : 17);

        // Correction d'erreurs Reed-Solomon.
        int[] gen = new int[EccWords + 1];
        gen[0] = 1;
        for (int d = 0, root = 1; d < EccWords; d++, root = Mul(root, 2))
            for (int j = d + 1; j > 0; j--) gen[j] ^= Mul(gen[j - 1], root);
        int[] rem = new int[DataWords + EccWords];
        Array.Copy(all, rem, DataWords);
        for (int i = 0; i < DataWords; i++)
        {
            int f = rem[i];
            for (int j = 0; j <= EccWords; j++) rem[i + j] ^= Mul(gen[j], f);
        }
        for (int i = 0; i < EccWords; i++) all[DataWords + i] = (byte)rem[DataWords + i];
        return all;
    }

    static bool[,] Matrix(string text)
    {
        bool[,] m = new bool[Size, Size], used = new bool[Size, Size]; // [ligne, colonne]
        Action<int, int, bool> set = delegate(int r, int c, bool v)
        {
            if (r < 0 || c < 0 || r >= Size || c >= Size) return;
            m[r, c] = v;
            used[r, c] = true;
        };
        for (int i = 0; i < Size; i++) { set(6, i, i % 2 == 0); set(i, 6, i % 2 == 0); }
        foreach (Point p in new[] { new Point(3, 3), new Point(Size - 4, 3), new Point(3, Size - 4) })
            for (int y = -4; y <= 4; y++)
                for (int x = -4; x <= 4; x++)
                {
                    int d = Math.Max(Math.Abs(x), Math.Abs(y));
                    set(p.Y + y, p.X + x, d != 2 && d != 4);
                }
        for (int y = -2; y <= 2; y++)
            for (int x = -2; x <= 2; x++) set(26 + y, 26 + x, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);

        // Informations de format : correction L, masque 0.
        int data = 1 << 3, bch = data;
        for (int i = 0; i < 10; i++) bch = (bch << 1) ^ ((bch >> 9) * 0x537);
        int format = ((data << 10) | bch) ^ 0x5412;
        for (int i = 0; i < 15; i++)
        {
            bool v = ((format >> i) & 1) != 0;
            if (i < 6) set(i, 8, v); else if (i < 8) set(i + 1, 8, v); else if (i == 8) set(8, 7, v); else set(8, 14 - i, v);
            if (i < 8) set(8, Size - 1 - i, v); else set(Size - 15 + i, 8, v);
        }
        set(Size - 8, 8, true);

        byte[] words = Codewords(text);
        int bit = 0;
        for (int right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            bool up = ((right + 1) & 2) == 0;
            for (int k = 0; k < Size; k++)
                for (int j = 0; j < 2; j++)
                {
                    int c = right - j, r = up ? Size - 1 - k : k;
                    if (used[r, c]) continue;
                    bool v = bit < words.Length * 8 && ((words[bit >> 3] >> (7 - (bit & 7))) & 1) != 0;
                    bit++;
                    m[r, c] = v ^ ((r + c) % 2 == 0);
                }
        }
        return m;
    }

    public static Bitmap Draw(string text, int pixels)
    {
        bool[,] m = Matrix(text);
        int cell = Math.Max(2, pixels / (Size + 8)), side = cell * (Size + 8);
        Bitmap b = new Bitmap(side, side);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.Clear(Color.White);
            for (int r = 0; r < Size; r++)
                for (int c = 0; c < Size; c++)
                    if (m[r, c]) g.FillRectangle(Brushes.Black, (c + 4) * cell, (r + 4) * cell, cell, cell);
        }
        return b;
    }
}
