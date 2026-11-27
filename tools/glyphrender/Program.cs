using System.IO;
using Wub_Runic.Core.Vfx;

// Usage: glyphrender <out.rgba> <cellPx>   -> writes the 5x5 atlas, top row first, and prints "w h".
internal static class Program
{
    private static void Main(string[] args)
    {
        int cell = args.Length > 1 ? int.Parse(args[1]) : 256;
        byte[] rgba = RuneRaster.RenderAtlas(cell, out int w, out int h);
        File.WriteAllBytes(args[0], rgba);
        System.Console.WriteLine($"{w} {h}");
    }
}
