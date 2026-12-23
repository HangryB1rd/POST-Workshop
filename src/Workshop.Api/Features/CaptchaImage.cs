// SPDX-License-Identifier: MIT
using System.Numerics;

namespace Workshop.Api.Features;

// Render directly to a 4-colour bitmap without system fonts or native libraries.
internal static class CaptchaImage
{
    private static readonly Vector2[][] Glyphs = [
        [new(0,3),new(1,1),new(3,0),new(5,1),new(6,3),new(6,7),new(5,9),new(3,10),new(1,9),new(0,7),new(0,3)],
        [new(0,3),new(3,0),new(3,10),new(1,10),new(5,10)],
        [new(0,2),new(1,0.5f),new(3,0),new(5,0.5f),new(6,2),new(6,3),new(5,5),new(0,10),new(6,10)],
        [new(0,1),new(2,0),new(4,0),new(6,1.5f),new(6,3),new(5,4),new(3,5),new(5,5.5f),new(6,7),new(6,8),new(4,10),new(2,10),new(0,9)],
        [new(5,10),new(5,0),new(0,7),new(7,7)],
        [new(6,0),new(1,0),new(0,5),new(2,4),new(4,4),new(6,6),new(6,8),new(4,10),new(2,10),new(0,9)],
        [new(5,0),new(3,0.5f),new(1,3),new(0,6),new(0,8),new(2,10),new(4,10),new(6,8),new(6,6),new(4,4.5f),new(2,4.5f),new(0,6)],
        [new(0,0),new(6,0),new(2,10)],
        [new(3,5),new(0,3),new(0,1.5f),new(2,0),new(4,0),new(6,1.5f),new(6,3),new(3,5),new(0,7),new(0,8.5f),new(2,10),new(4,10),new(6,8.5f),new(6,7),new(3,5)],
        [new(1,10),new(4,9),new(6,5),new(6,2),new(4,0),new(2,0),new(0,2),new(0,4),new(2,6),new(4,6),new(6,4)]
    ];

    public static string Render(string code)
    {
        const int width = 300, height = 100;
        var pixels = new byte[width * height];
        var random = Random.Shared;
        void Stroke(Vector2 a, Vector2 b, float radius, byte color)
        {
            var steps = (int)Vector2.Distance(a,b) + 1;
            for (int step = 0; step <= steps; step++)
            {
                var point = Vector2.Lerp(a, b, (float)step / steps);
                for (int y = (int)(point.Y-radius); y <= point.Y+radius; y++)
                for (int x = (int)(point.X-radius); x <= point.X+radius; x++)
                    if ((uint)x < width && (uint)y < height && Vector2.DistanceSquared(point,new(x,y)) <= radius*radius)
                        pixels[(height-1-y)*width+x] = color;
            }
        }

        for (int i = 0; i < 700; i++) pixels[random.Next(pixels.Length)] = 1;
        for (int i = 0; i < 6; i++)
            Stroke(new(0,random.Next(height)),new(width,random.Next(height)),1,1);

        for (int i = 0; i < code.Length; i++)
        {
            var glyph = Glyphs[code[i]-'0'];
            var transform = Matrix3x2.CreateTranslation(-3,-5)
                * Matrix3x2.CreateScale(random.Next(5,7),random.Next(5,7))
                * Matrix3x2.CreateRotation(random.NextSingle() * .42f - .21f)
                * Matrix3x2.CreateTranslation(38+i*56,random.Next(41,60));
            byte ink = (byte)random.Next(2,4);
            for (int j = 1; j < glyph.Length; j++)
                Stroke(Vector2.Transform(glyph[j-1],transform),Vector2.Transform(glyph[j],transform),4,ink);
        }

        // Indexed BMP, bottom-up rows. Width is a multiple of four bytes.
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        const int offset = 14 + 40 + 4*4;
        writer.Write((ushort)0x4d42);
        foreach (int field in new[] { offset+pixels.Length, 0, offset, 40, width, height,
            (8 << 16) | 1, 0, pixels.Length, 0, 0, 4, 4, 0xe9decc, 0xc5ac99, 0x692432, 0x352321 })
            writer.Write(field);
        writer.Write(pixels);
        return "data:image/bmp;base64," + Convert.ToBase64String(buffer.ToArray());
    }
}
